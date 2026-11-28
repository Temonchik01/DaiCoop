using System;
using System.Collections.Generic;
using System.IO;
using DaiCoop.Core;
using DaiCoop.Enemies;
using DaiCoop.Networking;
using DaiCoop.Sync.Aspects;
using Daisen.Enemy;
using Daisen.Player;
using Daisen.Service;
using Daisen.Services;
using UnityEngine;

namespace DaiCoop.Sync;

internal enum EntityEventKind : byte
{
    GuestHit = 1,
    ProjectileSpawn = 2,
    Raycast = 3,
    MeleePlayerDamage = 4
}

// Single universal synchronization registry for ALL networked objects:
// Bloodstorm enemies, Training Sphere enemies, Sandbox enemies & props, MoveTool targets, and Hub NPCs (Maria).
internal sealed class NetworkEntityRegistry : ICoopModule
{
    private readonly CoopSession _session;
    private readonly Func<string> _getActiveSyncScene;
    private readonly Func<int> _getActiveWave;
    private readonly Func<PlayerController> _getLocalPlayer;
    private readonly Func<PlayerHealth> _getLocalHealth;
    private readonly Func<Transform> _getRemoteVisualRoot;
    private readonly Func<(bool Valid, Vector3 Position, Vector3 Velocity, float Time, bool Dead)> _getRemotePlayer;

    private readonly Dictionary<int, NetworkEntity> _entities = new();
    private readonly Dictionary<IntPtr, int> _rootToNetId = new();
    private readonly Dictionary<IntPtr, NetworkEntity> _animDriverToEntity = new();
    private readonly Dictionary<int, int> _guestLocalToNetId = new();

    private readonly Dictionary<int, SceneEnemyScanner.DiscoveredEnemy> _freeHostEnemies = new();
    private readonly Dictionary<IntPtr, int> _freeHostEnemyIds = new();
    private readonly Dictionary<int, SceneEnemyScanner.DiscoveredEnemy> _freeGuestEnemies = new();
    private readonly Dictionary<IntPtr, int> _freeGuestEnemyIds = new();
    private int _nextFreeHostId;
    private int _nextFreeGuestId;
    private int _nextDynamicNetId = 10000;

    private readonly Dictionary<IntPtr, (ProjectileShoot Shooter, ObjectPool Pool)> _preparedProjectiles = new();
    private GameObject _guestTargetProxy;
    private CharacterController _guestTargetBody;

    private string _boundScene;
    private float _snapshotTimer;
    private float _reliableTimer;
    private float _candidateTimer;
    private float _targetTimer;
    private uint _lastSnapshotSeq;
    private uint _lastDamageSeq;
    private int _droppedSnapshots;
    private int _lastUnboundGuestCount;

    public NetworkEntityRegistry(
        CoopSession session,
        Func<string> getActiveSyncScene,
        Func<int> getActiveWave,
        Func<PlayerController> getLocalPlayer,
        Func<PlayerHealth> getLocalHealth,
        Func<Transform> getRemoteVisualRoot,
        Func<(bool Valid, Vector3 Position, Vector3 Velocity, float Time, bool Dead)> getRemotePlayer)
    {
        _session = session;
        _getActiveSyncScene = getActiveSyncScene;
        _getActiveWave = getActiveWave;
        _getLocalPlayer = getLocalPlayer;
        _getLocalHealth = getLocalHealth;
        _getRemoteVisualRoot = getRemoteVisualRoot;
        _getRemotePlayer = getRemotePlayer;
    }

    public int AllocateDynamicNetId() => _nextDynamicNetId++;

    public bool TryGetEntity(int netId, out NetworkEntity entity) => _entities.TryGetValue(netId, out entity);

    public NetworkEntity FindEntityForTransform(Transform t)
    {
        for (var cur = t; cur != null; cur = cur.parent)
            if (_rootToNetId.TryGetValue(cur.gameObject.Pointer, out int id) && _entities.TryGetValue(id, out var e))
                return e;
        return null;
    }

    public NetworkEntity RegisterEntity(int netId, GameObject root, string kind, int wave, string scene, bool hostOwned = true, int localGuestId = -1)
    {
        if (root == null) return null;
        if (_entities.TryGetValue(netId, out var old))
        {
            if (!old.Dead && old.Root != null) return old;
            UnregisterEntity(netId);
        }

        var entity = new NetworkEntity
        {
            NetId = netId,
            LocalGuestId = localGuestId,
            Wave = wave,
            Scene = scene,
            Kind = kind,
            HierarchyKey = CoopSession.HierarchyPath(root.transform),
            Root = root,
            IsHostOwned = hostOwned
        };

        bool localAuth = entity.IsLocalAuthoritative(_session.IsHost);
        SyncAspectBuilder.AttachDefaultAspects(entity, localAuth);

        _entities[netId] = entity;
        _rootToNetId[root.Pointer] = netId;
        if (localGuestId >= 0) _guestLocalToNetId[localGuestId] = netId;

        if (!localAuth)
        {
            var profile = EnemyProfileRegistry.FindFor(root);
            var driver = profile?.GetAnimationDriver(root);
            if (driver != null) _animDriverToEntity[driver.Pointer] = entity;
        }

        return entity;
    }

    public void UnregisterEntity(int netId)
    {
        if (!_entities.TryGetValue(netId, out var entity)) return;
        entity.DetachAll();
        _entities.Remove(netId);
        if (entity.Root != null) _rootToNetId.Remove(entity.Root.Pointer);
        if (entity.LocalGuestId >= 0) _guestLocalToNetId.Remove(entity.LocalGuestId);
    }

    public void SetEntityAuthority(int netId, bool hostOwned, bool broadcast)
    {
        if (!_entities.TryGetValue(netId, out var entity)) return;
        entity.SetHostOwned(hostOwned, _session.IsHost);
        if (broadcast && _session.PeerReady)
        {
            string scene = _getActiveSyncScene() ?? _session.CurrentSceneName;
            _session.SendPeer(CoopMessage.EntityAuthority, true, w =>
            {
                w.Write(scene);
                w.Write(netId);
                w.Write(hostOwned);
            });
        }
    }

    public void DespawnEntity(int netId, bool broadcast)
    {
        if (!_entities.TryGetValue(netId, out var entity)) return;
        string scene = entity.Scene ?? _session.CurrentSceneName;
        UnregisterEntity(netId);
        if (broadcast && _session.PeerReady)
        {
            _session.SendPeer(CoopMessage.EntityDespawn, true, w => { w.Write(scene); w.Write(netId); });
        }
    }

    public void ClearAll()
    {
        foreach (var entity in _entities.Values)
            entity.DetachAll();
        _entities.Clear();
        _rootToNetId.Clear();
        _animDriverToEntity.Clear();
        _guestLocalToNetId.Clear();
        _freeHostEnemies.Clear();
        _freeHostEnemyIds.Clear();
        _freeGuestEnemies.Clear();
        _freeGuestEnemyIds.Clear();
        _preparedProjectiles.Clear();
        _nextFreeHostId = 0;
        _nextFreeGuestId = 0;
        _lastSnapshotSeq = 0;
        _droppedSnapshots = 0;
        _lastUnboundGuestCount = 0;
    }

    public string FormatDiagnostics(bool verbose)
    {
        int total = _entities.Count;
        int alive = 0, dead = 0, hostOwned = 0, targetGuest = 0;
        foreach (var e in _entities.Values)
        {
            if (e.Dead || e.Root == null) dead++;
            else alive++;
            if (e.IsHostOwned) hostOwned++;
            if (e.TargetGuest) targetGuest++;
        }

        string summary = $"Entities: total={total} (alive={alive}, dead={dead}, hostOwned={hostOwned}, targetingGuest={targetGuest}) droppedSnap={_droppedSnapshots}";
        if (!verbose || total == 0) return summary;

        var sb = new System.Text.StringBuilder(512);
        sb.AppendLine(summary);
        int shown = 0;
        foreach (var e in _entities.Values)
        {
            if (shown++ >= 24) { sb.AppendLine($"  ... (+{total - 24} more)"); break; }
            string pos = e.Root != null ? e.Root.transform.position.ToString("F1") : "DESTROYED";
            var hpAspect = e.GetAspect<HealthSyncAspect>();
            string hp = hpAspect?.Health != null ? hpAspect.Health.CurrentHealth.ToString() : "-";
            sb.AppendLine($"  #{e.NetId} {e.Kind} wave={e.Wave} owner={(e.IsHostOwned ? "H" : "G")} dead={e.Dead} hp={hp} target={(e.TargetGuest ? "G" : "H")} pos={pos} mask={e.AspectMask}");
        }
        return sb.ToString().TrimEnd();
    }

    public void RegisterPackets(PacketRouter router)
    {
        router.Register(CoopMessage.EntityCandidates, (_, r) => { if (_session.IsHost) HandleCandidates(r); });
        router.Register(CoopMessage.EntityBind, (_, r) => { if (!_session.IsHost) HandleBind(r); });
        router.Register(CoopMessage.EntityDespawn, (_, r) => HandleDespawn(r));
        router.Register(CoopMessage.EntityAuthority, (_, r) => HandleAuthority(r));
        router.Register(CoopMessage.EntitySnapshot, (seq, r) => HandleSnapshot(seq, r));
        router.Register(CoopMessage.EntityEvent, (seq, r) => HandleEntityEvent(seq, r));
    }

    public void OnTick(float dt)
    {
        if (!_session.PeerReady) return;
        string activeScene = _getActiveSyncScene();
        if (activeScene != _boundScene)
        {
            ClearAll();
            _boundScene = activeScene;
        }
        if (activeScene == null) return;
        if (_session.BloodstormManager != null && (!_session.LocalSceneLoaded || _session.BloodstormManager.CurrentWave < 1))
            return;

        if (!_session.IsHost)
        {
            _candidateTimer += Time.unscaledDeltaTime;
            if (_candidateTimer >= 1f) { _candidateTimer = 0f; SendCandidates(activeScene); }
        }
        else
        {
            UpdateHostTargets();
        }

        SendAuthoritativeSnapshots(activeScene);
    }

    public void OnLateTick(float dt)
    {
        foreach (var entity in _entities.Values)
        {
            if (entity.Dead || entity.Root == null) continue;
            bool localAuth = entity.IsLocalAuthoritative(_session.IsHost);
            for (int i = 0; i < entity.Aspects.Count; i++)
            {
                if (localAuth) entity.Aspects[i].TickLocal(entity, dt);
                else entity.Aspects[i].TickRemote(entity, dt);
            }
        }
    }

    public void OnSceneChanged(string oldScene, string newScene)
    {
        ClearAll();
        _boundScene = null;
    }

    public void OnSessionReset()
    {
        if (_guestTargetProxy != null) UnityEngine.Object.Destroy(_guestTargetProxy);
        _guestTargetProxy = null;
        _guestTargetBody = null;
        ClearAll();
        _boundScene = null;
        _lastDamageSeq = 0;
    }

    public void OnGuestAnimationLateUpdate(Component driver)
    {
        if (_session.IsHost || driver == null || !_animDriverToEntity.TryGetValue(driver.Pointer, out var entity)
            || entity.Dead || entity.Root == null) return;
        entity.GetAspect<HonamiAnimatorSyncAspect>()?.ApplyNow(entity);
    }

    private void SendCandidates(string scene)
    {
        var candidates = new List<(int LocalIdx, string Kind, string Path)>();
        if (_session.BloodstormManager != null)
        {
            foreach (var e in SceneEnemyScanner.CollectBloodstormEnemies(_session.BloodstormManager))
            {
                if (candidates.Count >= 48 || _guestLocalToNetId.ContainsKey(e.LocalIndex)) continue;
                candidates.Add((e.LocalIndex, e.Kind, ""));
            }
        }
        else
        {
            SceneEnemyScanner.CollectFreeSceneEnemies(scene, _freeGuestEnemies, _freeGuestEnemyIds, ref _nextFreeGuestId);
            foreach (var kvp in _freeGuestEnemies)
            {
                if (candidates.Count >= 48 || _guestLocalToNetId.ContainsKey(kvp.Key)) continue;
                var e = kvp.Value;
                if (e.Root == null || e.Health == null || !e.Root.activeInHierarchy || e.Health.CurrentHealth <= 0) continue;
                candidates.Add((kvp.Key, e.Kind, e.HierarchyPath.Length <= 160 ? e.HierarchyPath : ""));
            }
        }
        if (candidates.Count == 0)
        {
            _lastUnboundGuestCount = 0;
            return;
        }
        if (candidates.Count != _lastUnboundGuestCount)
        {
            _lastUnboundGuestCount = candidates.Count;
            CoopLog.Info("SYNC", $"Guest sending {candidates.Count} unbound entity candidate(s) (wave={_getActiveWave()})");
        }
        else
        {
            CoopLog.ThrottledWarn("SYNC", "guest_still_unbound", 4f, $"Guest still has {candidates.Count} unbound entity candidate(s) waiting for host bind");
        }
        int wave = _getActiveWave();
        _session.SendPeer(CoopMessage.EntityCandidates, true, w =>
        {
            w.Write(scene); w.Write(wave); w.Write((byte)candidates.Count);
            foreach (var c in candidates) { w.Write(c.LocalIdx); w.Write(c.Kind); w.Write(c.Path); }
        });
    }

    private void HandleCandidates(BinaryReader reader)
    {
        string scene = reader.ReadString();
        int wave = reader.ReadInt32();
        int count = reader.ReadByte();
        if (scene != _getActiveSyncScene() || wave != _getActiveWave() || count > 48) return;

        var hostPool = new List<SceneEnemyScanner.DiscoveredEnemy>();
        if (_session.BloodstormManager != null)
            hostPool = SceneEnemyScanner.CollectBloodstormEnemies(_session.BloodstormManager);
        else
        {
            SceneEnemyScanner.CollectFreeSceneEnemies(scene, _freeHostEnemies, _freeHostEnemyIds, ref _nextFreeHostId);
            foreach (var e in _freeHostEnemies.Values)
                if (e.Root != null && e.Health != null && e.Root.activeInHierarchy && e.Health.CurrentHealth > 0)
                    hostPool.Add(e);
        }

        for (int i = 0; i < count; i++)
        {
            int guestIdx = reader.ReadInt32();
            string kind = reader.ReadString();
            string path = reader.ReadString();

            NetworkEntity bound = null;
            foreach (var existing in _entities.Values)
                if (existing.Wave == wave && existing.LocalGuestId == guestIdx) { bound = existing; break; }

            if (bound == null)
            {
                SceneEnemyScanner.DiscoveredEnemy? chosen = null;
                if (!string.IsNullOrEmpty(path))
                {
                    foreach (var h in hostPool)
                        if (!_entities.ContainsKey(h.LocalIndex) && h.Kind == kind && h.HierarchyPath == path)
                        { chosen = h; break; }
                }
                if (chosen == null)
                {
                    foreach (var h in hostPool)
                        if (!_entities.ContainsKey(h.LocalIndex) && h.Kind == kind)
                        { chosen = h; break; }
                }
                if (chosen.HasValue)
                {
                    var c = chosen.Value;
                    bound = RegisterEntity(c.LocalIndex, c.Root, c.Kind, wave, scene, hostOwned: true, localGuestId: guestIdx);
                    Plugin.Log.LogInfo($"[COOP SYNC] Bound wave={wave} netId={c.LocalIndex} guest={guestIdx} kind={c.Kind}");
                }
            }

            if (bound != null)
            {
                _session.SendPeer(CoopMessage.EntityBind, true, w =>
                {
                    w.Write(scene); w.Write(wave); w.Write(bound.NetId); w.Write(guestIdx); w.Write(bound.Kind);
                });
            }
        }
    }

    private void HandleBind(BinaryReader reader)
    {
        string scene = reader.ReadString();
        int wave = reader.ReadInt32();
        int netId = reader.ReadInt32();
        int guestIdx = reader.ReadInt32();
        string kind = reader.ReadString();
        if (scene != _getActiveSyncScene() || wave != _getActiveWave() || _guestLocalToNetId.ContainsKey(guestIdx)) return;

        GameObject root = null;
        if (_session.BloodstormManager != null)
        {
            var points = _session.BloodstormManager.spawnPoints;
            if (points != null && guestIdx >= 0 && guestIdx < points.Length)
                root = points[guestIdx]?.SpawnedEnemy;
        }
        else if (_freeGuestEnemies.TryGetValue(guestIdx, out var entry))
        {
            root = entry.Root;
        }

        if (root == null) return;
        RegisterEntity(netId, root, kind, wave, scene, hostOwned: true, localGuestId: guestIdx);
        Plugin.Log.LogInfo($"[COOP SYNC] Guest following wave={wave} netId={netId} local={guestIdx} kind={kind}");
    }

    private void HandleDespawn(BinaryReader reader)
    {
        string scene = reader.ReadString();
        int netId = reader.ReadInt32();
        if (scene != _session.CurrentSceneName) return;
        if (_entities.TryGetValue(netId, out var entity))
        {
            var go = entity.Root;
            UnregisterEntity(netId);
            if (go != null) UnityEngine.Object.Destroy(go);
        }
    }

    private void HandleAuthority(BinaryReader reader)
    {
        string scene = reader.ReadString();
        int netId = reader.ReadInt32();
        bool hostOwned = reader.ReadBoolean();
        if (scene != _session.CurrentSceneName) return;
        if (_entities.TryGetValue(netId, out var entity))
            entity.SetHostOwned(hostOwned, _session.IsHost);
    }

    private void SendAuthoritativeSnapshots(string scene)
    {
        if (_entities.Count == 0) return;
        _snapshotTimer += Time.unscaledDeltaTime;
        _reliableTimer += Time.unscaledDeltaTime;
        if (_snapshotTimer < 0.05f) return;
        _snapshotTimer = 0f;
        bool forceFull = _reliableTimer >= 0.5f;
        if (forceFull) _reliableTimer = 0f;

        var dirty = new List<NetworkEntity>();
        var destroyed = new List<int>();
        foreach (var e in _entities.Values)
        {
            if (!e.IsLocalAuthoritative(_session.IsHost)) continue;
            if (e.Root == null)
            {
                if (!e.Dead) destroyed.Add(e.NetId);
                continue;
            }
            if (e.Dead && !forceFull) continue;
            bool anyDirty = false;
            for (int i = 0; i < e.Aspects.Count; i++)
                if (e.Aspects[i].HasDirtyState(e, forceFull)) { anyDirty = true; break; }
            if (anyDirty) dirty.Add(e);
        }

        foreach (int id in destroyed) DespawnEntity(id, true);
        if (dirty.Count == 0) return;

        int wave = _getActiveWave();
        for (int offset = 0; offset < dirty.Count; offset += 12)
        {
            int start = offset;
            int count = Math.Min(12, dirty.Count - start);
            _session.SendPeer(CoopMessage.EntitySnapshot, forceFull, w =>
            {
                w.Write(scene); w.Write(wave); w.Write((byte)count);
                for (int i = start; i < start + count; i++)
                {
                    var e = dirty[i];
                    w.Write(e.NetId);
                    w.Write(e.TargetGuest);
                    byte mask = 0;
                    for (int a = 0; a < e.Aspects.Count; a++)
                        if (e.Aspects[a].HasDirtyState(e, forceFull)) mask |= (byte)e.Aspects[a].Mask;
                    w.Write(mask);
                    for (int a = 0; a < e.Aspects.Count; a++)
                        if ((mask & (byte)e.Aspects[a].Mask) != 0) e.Aspects[a].WriteState(e, w);
                }
            });
        }
    }

    private void HandleSnapshot(uint sequence, BinaryReader reader)
    {
        string scene = reader.ReadString();
        int wave = reader.ReadInt32();
        int count = reader.ReadByte();
        if (scene != _session.CurrentSceneName || wave != _getActiveWave() || count > 16)
        {
            CoopLog.ThrottledWarn("SYNC", "snap_mismatch", 3f,
                $"Ignored EntitySnapshot: pktScene='{scene}' curScene='{_session.CurrentSceneName}' pktWave={wave} curWave={_getActiveWave()} count={count}");
            return;
        }
        if (sequence <= _lastSnapshotSeq)
        {
            _droppedSnapshots++;
            CoopLog.ThrottledWarn("SYNC", "snap_ooo", 3f,
                $"Dropped out-of-order EntitySnapshot seq={sequence} <= {_lastSnapshotSeq} (count={count}, totalDropped={_droppedSnapshots})");
            return;
        }
        _lastSnapshotSeq = sequence;

        for (int i = 0; i < count; i++)
        {
            int netId = reader.ReadInt32();
            bool targetGuest = reader.ReadBoolean();
            var mask = (SyncAspectMask)reader.ReadByte();
            _entities.TryGetValue(netId, out var entity);
            if (entity != null && !entity.IsLocalAuthoritative(_session.IsHost))
                entity.TargetGuest = targetGuest;

            // Consume aspect payloads in deterministic enum bit order
            if ((mask & SyncAspectMask.Transform) != 0)
            {
                if (entity != null && !entity.IsLocalAuthoritative(_session.IsHost))
                    entity.GetAspect<TransformSyncAspect>()?.ReadState(entity, reader);
                else { for (int k = 0; k < 7; k++) reader.ReadSingle(); }
            }
            if ((mask & SyncAspectMask.Physics) != 0)
            {
                if (entity != null && !entity.IsLocalAuthoritative(_session.IsHost))
                    entity.GetAspect<RigidbodySyncAspect>()?.ReadState(entity, reader);
                else { for (int k = 0; k < 3; k++) reader.ReadSingle(); }
            }
            if ((mask & SyncAspectMask.Health) != 0)
            {
                if (entity != null && !entity.IsLocalAuthoritative(_session.IsHost))
                    entity.GetAspect<HealthSyncAspect>()?.ReadState(entity, reader);
                else { reader.ReadBoolean(); reader.ReadInt32(); }
            }
            if ((mask & SyncAspectMask.Animator) != 0)
            {
                if (entity != null && !entity.IsLocalAuthoritative(_session.IsHost))
                    entity.GetAspect<HonamiAnimatorSyncAspect>()?.ReadState(entity, reader);
                else { reader.ReadSingle(); reader.ReadBoolean(); reader.ReadString(); reader.ReadString(); reader.ReadInt32(); }
            }
        }
    }

    private void UpdateHostTargets()
    {
        var localPlayer = _getLocalPlayer();
        var localHealth = _getLocalHealth();
        var remote = _getRemotePlayer();
        if (localPlayer == null || !remote.Valid || remote.Dead || Time.realtimeSinceStartup - remote.Time > 0.5f) return;

        if (_guestTargetProxy == null && localHealth != null)
        {
            _guestTargetProxy = new GameObject("CoopGuestTargetProxy");
            _guestTargetProxy.layer = 2;
            _guestTargetProxy.transform.SetParent(localHealth.transform, false);
            var body = _guestTargetProxy.AddComponent<CharacterController>();
            body.height = 1.8f; body.radius = 0.35f; body.center = Vector3.up * 0.9f; body.detectCollisions = false;
            _guestTargetBody = body;
        }
        if (_guestTargetProxy == null) return;

        float age = Mathf.Clamp(Time.realtimeSinceStartup - remote.Time, 0f, 0.12f);
        Vector3 desired = remote.Position + remote.Velocity * age;
        Vector3 move = desired - _guestTargetProxy.transform.position;
        if (move.sqrMagnitude > 16f || _guestTargetBody == null) _guestTargetProxy.transform.position = desired;
        else
        {
            _guestTargetBody.Move(move);
            if (Vector3.Distance(_guestTargetProxy.transform.position, desired) > 0.75f)
                _guestTargetProxy.transform.position = desired;
        }

        _targetTimer += Time.unscaledDeltaTime;
        if (_targetTimer < 0.15f) return;
        _targetTimer = 0f;

        foreach (var entity in _entities.Values)
            entity.GetAspect<AIControlAspect>()?.UpdateHostTarget(entity, localPlayer.transform, _guestTargetProxy.transform);
    }

    // --- Universal Combat & Damage Forwarding ---

    public void OnGuestActualEnemyHit(Health health, int damage, GameObject damagedBy, Vector3 hitPoint, Vector3 hitNormal, bool hasHitData)
    {
        var localPlayer = _getLocalPlayer();
        if (_session.IsHost || !_session.PeerReady || localPlayer == null || health == null || damage <= 0 || damage > 10000) return;
        var entity = FindEntityForTransform(health.transform);
        var healthAspect = entity?.GetAspect<HealthSyncAspect>();
        if (entity == null || healthAspect == null || entity.Dead || healthAspect.DamageUnblocked)
        {
            if (entity == null)
                CoopLog.ThrottledWarn("COMBAT", "guest_hit_unbound", 2f, $"Guest hit unbound enemy '{health.gameObject.name}' dmg={damage} (not synced to host)");
            return;
        }
        if (damagedBy == null || (damagedBy.transform != localPlayer.transform && !damagedBy.transform.IsChildOf(localPlayer.transform))) return;

        CoopLog.ThrottledInfo("COMBAT", $"guest_hit_{entity.NetId}", 0.4f, $"Guest hit #{entity.NetId} ({entity.Kind}) dmg={damage}");
        _session.SendPeer(CoopMessage.EntityEvent, true, w =>
        {
            w.Write(_session.CurrentSceneName); w.Write((byte)EntityEventKind.GuestHit);
            w.Write(entity.NetId); w.Write(damage); w.Write(hasHitData);
            w.Write(hitPoint.x); w.Write(hitPoint.y); w.Write(hitPoint.z);
            w.Write(hitNormal.x); w.Write(hitNormal.y); w.Write(hitNormal.z);
        });
    }

    public void OnProjectilePrepared(ProjectileShoot shooter, GameObject projectileObj, ObjectPool pool)
    {
        if (!_session.IsHost || !_session.PeerReady || shooter == null || projectileObj == null || pool == null) return;
        var proj = projectileObj.GetComponentInChildren<BaseProjectTile>(true);
        if (proj != null) _preparedProjectiles[proj.Pointer] = (shooter, pool);
    }

    public void OnHostProjectileLaunched(BaseProjectTile projectile)
    {
        if (!_session.IsHost || !_session.PeerReady || projectile == null) return;
        if (projectile._attacker != null && projectile._attacker.GetComponentInParent<PlayerController>() != null) return;
        _preparedProjectiles.TryGetValue(projectile.Pointer, out var prepared);
        _preparedProjectiles.Remove(projectile.Pointer);
        var pool = projectile._myPool ?? prepared.Pool;
        if (pool == null || pool.prefab == null) return;

        foreach (var entity in _entities.Values)
        {
            var combat = entity.GetAspect<CombatSyncAspect>();
            if (entity.Dead || combat == null) continue;
            for (int slot = 0; slot < combat.ProjectileShooters.Count; slot++)
            {
                var shooter = combat.ProjectileShooters[slot];
                if (shooter == null) continue;
                if (prepared.Shooter != null && prepared.Shooter.Pointer != shooter.Pointer) continue;
                if (prepared.Shooter == null && (projectile._attacker == null || !projectile._attacker.transform.IsChildOf(entity.Root.transform))) continue;
                var prefabs = shooter.projectilePrefabs;
                if (prefabs == null) continue;
                int prefabIdx = -1;
                for (int i = 0; i < prefabs.Count; i++)
                    if (prefabs[i]?.Prefab?.Pointer == pool.prefab.Pointer) { prefabIdx = i; break; }
                if (prefabIdx < 0) continue;

                Vector3 pos = projectile.transform.position;
                Quaternion rot = projectile.transform.rotation;
                Vector3 vel = projectile.rb != null ? projectile.rb.velocity : Vector3.zero;
                float force = projectile.StoredLaunchForce;
                bool homing = projectile._homingTarget != null;
                float turn = projectile._homingTurnSpeed;
                float accel = projectile._homingAcceleration;

                _session.SendPeer(CoopMessage.EntityEvent, true, w =>
                {
                    w.Write(_session.CurrentSceneName); w.Write((byte)EntityEventKind.ProjectileSpawn);
                    w.Write(entity.NetId); w.Write(slot); w.Write(prefabIdx); w.Write(entity.TargetGuest);
                    w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                    w.Write(rot.x); w.Write(rot.y); w.Write(rot.z); w.Write(rot.w);
                    w.Write(vel.x); w.Write(vel.y); w.Write(vel.z);
                    w.Write(force); w.Write(homing); w.Write(turn); w.Write(accel);
                });
                return;
            }
        }
    }

    public void OnHostRaycast(RaycastShoot shooter)
    {
        if (!_session.IsHost || !_session.PeerReady || shooter == null) return;
        var entity = FindEntityForTransform(shooter.transform);
        var combat = entity?.GetAspect<CombatSyncAspect>();
        if (entity == null || combat == null || entity.Dead) return;
        for (int slot = 0; slot < combat.RaycastShooters.Count; slot++)
        {
            if (combat.RaycastShooters[slot]?.Pointer != shooter.Pointer) continue;
            var spawn = shooter.RaycastPoint;
            if (spawn == null) return;
            Vector3 pos = spawn.position; Quaternion rot = spawn.rotation;
            _session.SendPeer(CoopMessage.EntityEvent, true, w =>
            {
                w.Write(_session.CurrentSceneName); w.Write((byte)EntityEventKind.Raycast);
                w.Write(entity.NetId); w.Write(slot); w.Write(entity.TargetGuest);
                w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                w.Write(rot.x); w.Write(rot.y); w.Write(rot.z); w.Write(rot.w);
            });
            return;
        }
    }

    public void OnHostMeleeStateEntered(Component owner)
    {
        if (!_session.IsHost || !_session.PeerReady || owner == null) return;
        var combat = FindEntityForTransform(owner.transform)?.GetAspect<CombatSyncAspect>();
        if (combat != null) combat.MeleeSwingGeneration++;
    }

    public void OnHostAreaAttack(AreaRaycastShoot shooter)
    {
        if (!_session.IsHost || !_session.PeerReady || shooter == null || _guestTargetProxy == null) return;
        var entity = FindEntityForTransform(shooter.transform);
        var combat = entity?.GetAspect<CombatSyncAspect>();
        if (entity == null || combat == null || entity.Dead || !entity.TargetGuest) return;
        if (!shooter.IsTargetInRange(_guestTargetProxy.transform)) return;

        int damage = EnemyProfileRegistry.FindFor(entity.Root)?.GetMeleeDamage(entity.Root) ?? 0;
        if (damage <= 0 || damage > 10000) return;
        float now = Time.realtimeSinceStartup;
        bool sameSwing = combat.MeleeLastAppliedGeneration == combat.MeleeSwingGeneration;
        if (now - combat.MeleeLastHitAt < 0.15f || (sameSwing && now - combat.MeleeLastHitAt < 0.9f)) return;

        bool sent = _session.SendPeer(CoopMessage.EntityEvent, true, w =>
        {
            w.Write(_session.CurrentSceneName); w.Write((byte)EntityEventKind.MeleePlayerDamage);
            w.Write(entity.NetId); w.Write(damage);
        });
        if (sent) { combat.MeleeLastHitAt = now; combat.MeleeLastAppliedGeneration = combat.MeleeSwingGeneration; }
    }

    private void HandleEntityEvent(uint sequence, BinaryReader reader)
    {
        string scene = reader.ReadString();
        var kind = (EntityEventKind)reader.ReadByte();
        int netId = reader.ReadInt32();
        if (scene != _session.CurrentSceneName || !_entities.TryGetValue(netId, out var entity) || entity.Dead || entity.Root == null)
        {
            CoopLog.ThrottledWarn("COMBAT", $"ev_drop_{kind}", 3f, $"Ignored EntityEvent {kind} for #{netId} (scene='{scene}' vs '{_session.CurrentSceneName}')");
            return;
        }

        switch (kind)
        {
            case EntityEventKind.GuestHit:
                if (!_session.IsHost) return;
                int dmg = reader.ReadInt32();
                bool hasHit = reader.ReadBoolean();
                var hitPt = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                var hitNorm = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                var health = entity.GetAspect<HealthSyncAspect>()?.Health;
                if (health == null || dmg <= 0 || dmg > 10000 || health.CurrentHealth <= 0) return;
                var src = _getLocalPlayer()?.gameObject;
                CoopLog.ThrottledInfo("COMBAT", $"host_apply_hit_{netId}", 0.4f, $"Host applied GuestHit on #{netId} ({entity.Kind}) dmg={dmg} hpBefore={health.CurrentHealth}");
                if (hasHit) health.Damage(dmg, src, hitPt, hitNorm);
                else health.Damage(dmg, src);
                break;

            case EntityEventKind.ProjectileSpawn:
                if (_session.IsHost) return;
                int pSlot = reader.ReadInt32();
                int prefabIdx = reader.ReadInt32();
                bool pTargetGuest = reader.ReadBoolean();
                var pPos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                var pRot = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                var pVel = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                float force = reader.ReadSingle();
                bool homing = reader.ReadBoolean();
                float turn = reader.ReadSingle(), accel = reader.ReadSingle();
                ReplayGuestProjectile(entity, pSlot, prefabIdx, pTargetGuest, pPos, pRot, pVel, force, homing, turn, accel);
                break;

            case EntityEventKind.Raycast:
                if (_session.IsHost) return;
                int rSlot = reader.ReadInt32();
                reader.ReadBoolean(); // targetGuest
                var rPos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                var rRot = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                var rcList = entity.GetAspect<CombatSyncAspect>()?.RaycastShooters;
                if (rcList != null && rSlot >= 0 && rSlot < rcList.Count && rcList[rSlot]?.RaycastPoint != null)
                {
                    var sp = rcList[rSlot].RaycastPoint;
                    var oldPos = sp.position; var oldRot = sp.rotation;
                    try { sp.SetPositionAndRotation(rPos, rRot); rcList[rSlot].UseRaycast(); }
                    finally { sp.SetPositionAndRotation(oldPos, oldRot); }
                }
                break;

            case EntityEventKind.MeleePlayerDamage:
                if (_session.IsHost || sequence <= _lastDamageSeq) return;
                _lastDamageSeq = sequence;
                int meleeDmg = reader.ReadInt32();
                var localHealth = _getLocalHealth();
                if (localHealth == null || localHealth.IsDead || meleeDmg <= 0 || meleeDmg > 10000) return;
                localHealth.Damage(meleeDmg, entity.Root);
                break;
        }
    }

    private void ReplayGuestProjectile(NetworkEntity entity, int slot, int prefabIdx, bool targetGuest,
        Vector3 pos, Quaternion rot, Vector3 vel, float force, bool homing, float turn, float accel)
    {
        var shooters = entity.GetAspect<CombatSyncAspect>()?.ProjectileShooters;
        if (shooters == null || slot < 0 || slot >= shooters.Count || shooters[slot] == null) return;
        var shooter = shooters[slot];
        var prefabs = shooter.projectilePrefabs;
        if (prefabs == null || prefabIdx < 0 || prefabIdx >= prefabs.Count || prefabs[prefabIdx]?.Prefab == null) return;
        var prefab = prefabs[prefabIdx].Prefab;
        var pool = shooter.GetPoolForPrefab(prefab);
        if (pool == null) { shooter.InitializePools(); pool = shooter.GetPoolForPrefab(prefab); }
        var go = pool?.Get(pos, rot);
        if (go == null) return;
        shooter.PrepareProjectile(go, pool, force);
        var proj = go.GetComponentInChildren<BaseProjectTile>();
        if (proj == null) { pool.Return(go); return; }
        proj.SetAttacker(entity.Root);
        shooter.Launch(go);
        proj.SetAttacker(entity.Root);
        proj.transform.SetPositionAndRotation(pos, rot);
        if (vel.sqrMagnitude > 0.01f) proj.SetVelocity(vel);
        if (homing)
        {
            Transform target = targetGuest ? _getLocalPlayer()?.transform : _getRemoteVisualRoot();
            if (target != null) proj.SetHomingTarget(target, turn, accel);
        }
    }
}
