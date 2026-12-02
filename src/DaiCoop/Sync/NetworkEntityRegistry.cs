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
using Il2CppInterop.Runtime.InteropTypes;
using Steamworks;
using UnityEngine;

namespace DaiCoop.Sync;

internal enum EntityEventKind : byte
{
    GuestHit = 1,
    ProjectileSpawn = 2,
    Raycast = 3,
    MeleePlayerDamage = 4,
    AiState = 5,
    Death = 6,
    Hit = 7,
    PhysicsFreeze = 8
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
    private readonly Func<CSteamID, Transform> _getRemoteVisualRoot;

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

    private string _boundScene;
    private float _snapshotTimer;
    private bool _replaying;
    private ulong _hitSource;
    private float _reliableTimer;
    private float _candidateTimer;
    private float _targetTimer;
    private readonly Dictionary<ulong, uint> _lastSnapshotSeqByPeer = new();
    private uint _lastDamageSeq;
    private int _droppedSnapshots;
    private int _lastUnboundGuestCount;

    // Reusable buffers to avoid per-tick allocations in SendAuthoritativeSnapshots and UpdateHostTargets
    private readonly List<(NetworkEntity Entity, byte DirtyMask)> _dirtyBuf = new(32);
    private readonly List<int> _destroyedBuf = new(8);
    private readonly List<PeerState> _activePeersBuf = new(4);
    private readonly HashSet<IntPtr> _pausedGuestSpawns = new();
    private bool _pausingCopy;
    private readonly Func<Transform, bool> _isTracked;

    public NetworkEntityRegistry(
        CoopSession session,
        Func<string> getActiveSyncScene,
        Func<int> getActiveWave,
        Func<PlayerController> getLocalPlayer,
        Func<PlayerHealth> getLocalHealth,
        Func<CSteamID, Transform> getRemoteVisualRoot)
    {
        _session = session;
        _getActiveSyncScene = getActiveSyncScene;
        _getActiveWave = getActiveWave;
        _getLocalPlayer = getLocalPlayer;
        _getLocalHealth = getLocalHealth;
        _getRemoteVisualRoot = getRemoteVisualRoot;
        _isTracked = t => FindEntityForTransform(t) != null;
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

        bool localAuth = entity.IsLocalAuthoritative(_session.IsHost, _session.MySteamId.m_SteamID);
        _pausingCopy = !localAuth;
        try { SyncAspectBuilder.AttachDefaultAspects(entity, localAuth, SendAiState); }
        finally { _pausingCopy = false; }
        if (!localAuth) entity.GetAspect<CombatSyncAspect>()?.ReturnHeldProjectiles();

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

    public void SetEntityAuthority(int netId, bool hostOwned, bool broadcast) =>
        SetEntityAuthority(netId, hostOwned, hostOwned ? 0UL : _session.MySteamId.m_SteamID, broadcast);

    public void SetEntityAuthority(int netId, bool hostOwned, ulong ownerSteamId, bool broadcast)
    {
        if (!_entities.TryGetValue(netId, out var entity)) return;
        ulong effectiveOwner = hostOwned ? 0UL : ownerSteamId;
        entity.SetAuthority(hostOwned, effectiveOwner, _session.IsHost, _session.MySteamId.m_SteamID);
        if (broadcast && _session.PeerReady)
        {
            string scene = _getActiveSyncScene() ?? _session.CurrentSceneName;
            _session.SendPeer(CoopMessage.EntityAuthority, true, w =>
            {
                w.Write(scene);
                w.Write(netId);
                w.Write(hostOwned);
                w.Write(effectiveOwner);
            });
        }
    }

    public void ReleaseEntitiesOwnedBy(ulong steamId)
    {
        if (steamId == 0) return;
        foreach (var entity in _entities.Values)
        {
            if (!entity.IsHostOwned && entity.OwnerSteamId == steamId)
                entity.SetAuthority(hostOwned: true, 0UL, _session.IsHost, _session.MySteamId.m_SteamID);
        }
    }

    public void SetEntityFrozen(int netId, bool frozen, bool broadcast)
    {
        if (!_entities.TryGetValue(netId, out var entity)) return;
        bool localAuth = entity.IsLocalAuthoritative(_session.IsHost, _session.MySteamId.m_SteamID);
        entity.GetAspect<RigidbodySyncAspect>()?.SetFrozen(frozen, localAuth);
        if (broadcast && _session.PeerReady)
        {
            string scene = _getActiveSyncScene() ?? _session.CurrentSceneName;
            _session.SendPeer(CoopMessage.EntityEvent, true, w =>
            {
                w.Write(scene);
                w.Write((byte)EntityEventKind.PhysicsFreeze);
                w.Write(netId);
                w.Write(frozen);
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
        _lastSnapshotSeqByPeer.Clear();
        _droppedSnapshots = 0;
        _lastUnboundGuestCount = 0;
        _pausedGuestSpawns.Clear();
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
        router.Register(CoopMessage.EntityCandidates, (sender, _, r) => { if (_session.IsHost) HandleCandidates(sender, r); });
        router.Register(CoopMessage.EntityBind, (_, _, r) => { if (!_session.IsHost) HandleBind(r); });
        router.Register(CoopMessage.EntityDespawn, (_, _, r) => HandleDespawn(r));
        router.Register(CoopMessage.EntityAuthority, (sender, _, r) => HandleAuthority(sender, r));
        router.Register(CoopMessage.EntitySnapshot, (sender, seq, r) => HandleSnapshot(sender, seq, r));
        router.Register(CoopMessage.EntityEvent, (sender, seq, r) => HandleEntityEvent(sender, seq, r));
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
            if (_session.BloodstormManager != null) PauseUnboundGuestSpawns();
            float candidateInterval = _session.BloodstormManager != null ? 0.35f : 1f;
            _candidateTimer += Time.unscaledDeltaTime;
            if (_candidateTimer >= candidateInterval) { _candidateTimer = 0f; SendCandidates(activeScene); }
        }
        else
        {
            if (_session.BloodstormManager != null) RegisterHostWaveEnemies(activeScene);
            UpdateHostTargets();
        }

        SendAuthoritativeSnapshots(activeScene);
    }

    public void OnLateTick(float dt)
    {
        ulong myId = _session.MySteamId.m_SteamID;
        foreach (var entity in _entities.Values)
        {
            if (entity.Dead || entity.Root == null) continue;
            bool localAuth = entity.IsLocalAuthoritative(_session.IsHost, myId);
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
        for (int i = 0; i < _session.PeerList.Count; i++)
            _session.PeerList[i].DestroyTargetProxy();
        ClearAll();
        _boundScene = null;
        _lastDamageSeq = 0;
        _droppedSnapshots = 0;
        _lastUnboundGuestCount = 0;
    }

    public void OnGuestAnimationLateUpdate(Component driver)
    {
        if (_session.IsHost || driver == null || !_animDriverToEntity.TryGetValue(driver.Pointer, out var entity)
            || entity.Dead || entity.Root == null) return;
        entity.GetAspect<HonamiAnimatorSyncAspect>()?.ApplyNow(entity);
    }

    // A guest copy must never act on its own, so it is paused the moment Daisen activates it rather than when the host binds it.
    private void PauseUnboundGuestSpawns()
    {
        var points = _session.BloodstormManager.spawnPoints;
        if (points == null) return;
        for (int i = 0; i < points.Length; i++)
        {
            var point = points[i];
            if (point == null) continue;
            var enemy = point.SpawnedEnemy;
            if (enemy == null || !enemy.activeInHierarchy || _rootToNetId.ContainsKey(enemy.Pointer) || !_pausedGuestSpawns.Add(enemy.Pointer))
                continue;
            var profile = EnemyProfileRegistry.FindFor(enemy);
            if (profile == null) continue;
            _pausingCopy = true;
            try { profile.SetAIPaused(enemy, true); }
            finally { _pausingCopy = false; }
            var shooters = enemy.GetComponentsInChildren<ProjectileShoot>(true);
            for (int s = 0; s < shooters.Length; s++)
                if (shooters[s] != null) shooters[s].ReturnAllProjectiles();
        }
    }

    // Guests bind a full round trip after spawning, which at high ping is longer than many enemies live. Tracking every
    // activated enemy here means an early kill is still recorded as dead, and the late bind hands that death to the guest.
    private void RegisterHostWaveEnemies(string scene)
    {
        var points = _session.BloodstormManager.spawnPoints;
        if (points == null) return;
        int wave = _getActiveWave();
        for (int i = 0; i < points.Length; i++)
        {
            if (_entities.ContainsKey(i)) continue;
            var point = points[i];
            if (point == null) continue;
            var enemy = point.SpawnedEnemy;
            var health = point.SpawnedEnemyHealth;
            if (enemy == null || health == null || !enemy.activeInHierarchy || health.CurrentHealth <= 0) continue;
            var profile = EnemyProfileRegistry.FindFor(enemy);
            RegisterEntity(i, enemy, profile != null ? profile.Kind : EnemyProfileRegistry.NormalizeKind(enemy.name), wave, scene);
        }
    }

    private void SendCandidates(string scene)
    {
        // BloodstormHUB has no enemies (only Maria registered as fixed NetId #9000); skip expensive FindObjectsOfType<Health>().
        if (scene == "BloodstormHUB") return;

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
            SceneEnemyScanner.CollectFreeSceneEnemies(scene, _freeGuestEnemies, _freeGuestEnemyIds, ref _nextFreeGuestId, _isTracked);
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
        _session.SendToHost(CoopMessage.EntityCandidates, true, w =>
        {
            w.Write(scene); w.Write(wave); w.Write((byte)candidates.Count);
            foreach (var c in candidates) { w.Write(c.LocalIdx); w.Write(c.Kind); w.Write(c.Path); }
        });
    }

    private void HandleCandidates(CSteamID sender, BinaryReader reader)
    {
        string scene = reader.ReadString();
        int wave = reader.ReadInt32();
        int count = reader.ReadByte();
        if (scene != _getActiveSyncScene() || wave != _getActiveWave() || count > 48) return;

        ulong guestKey = sender.m_SteamID;
        // While the host is still spawning, the guest's spawn point may simply not be active here yet,
        // so only exact matches bind; the guest resends and falls back to kind matching once spawning ends.
        var manager = _session.BloodstormManager;
        bool exactOnly = manager != null && (manager._isSpawning || manager._pendingSpawns > 0);
        var hostPool = new List<SceneEnemyScanner.DiscoveredEnemy>();
        if (_session.BloodstormManager != null)
            hostPool = SceneEnemyScanner.CollectBloodstormEnemies(_session.BloodstormManager);
        else
        {
            SceneEnemyScanner.CollectFreeSceneEnemies(scene, _freeHostEnemies, _freeHostEnemyIds, ref _nextFreeHostId, _isTracked);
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
            // 1. Already bound for THIS guest?
            foreach (var existing in _entities.Values)
            {
                if (existing.Wave == wave && existing.GuestLocalIds.TryGetValue(guestKey, out int mappedIdx) && mappedIdx == guestIdx)
                { bound = existing; break; }
            }

            // 2. Existing host entity not yet mapped for THIS guest (multi-guest support!)
            if (bound == null)
            {
                NetworkEntity fallback = null;
                foreach (var existing in _entities.Values)
                {
                    if (existing.Dead || existing.Wave != wave || existing.Kind != kind || existing.GuestLocalIds.ContainsKey(guestKey))
                        continue;
                    if ((!string.IsNullOrEmpty(path) && existing.HierarchyKey == path) || existing.NetId == guestIdx)
                    {
                        bound = existing;
                        break;
                    }
                    if (!exactOnly) fallback ??= existing;
                }
                bound ??= fallback;
                if (bound != null)
                {
                    bound.GuestLocalIds[guestKey] = guestIdx;
                    Plugin.Log.LogInfo($"[COOP SYNC] Bound wave={wave} netId={bound.NetId} guest={guestIdx} ({_session.GetPeer(sender)?.Name}) kind={bound.Kind}");
                }
            }

            // 3. Register a brand new host entity from hostPool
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
                        if (!_entities.ContainsKey(h.LocalIndex) && h.Kind == kind && h.LocalIndex == guestIdx)
                        { chosen = h; break; }
                }
                if (chosen == null && !exactOnly)
                {
                    foreach (var h in hostPool)
                        if (!_entities.ContainsKey(h.LocalIndex) && h.Kind == kind)
                        { chosen = h; break; }
                }
                if (chosen.HasValue)
                {
                    var c = chosen.Value;
                    bound = RegisterEntity(c.LocalIndex, c.Root, c.Kind, wave, scene, hostOwned: true, localGuestId: guestIdx);
                    if (bound != null) bound.GuestLocalIds[guestKey] = guestIdx;
                    Plugin.Log.LogInfo($"[COOP SYNC] Bound wave={wave} netId={c.LocalIndex} guest={guestIdx} ({_session.GetPeer(sender)?.Name}) kind={c.Kind}");
                }
            }

            // 4. Late bind to a host entity that ALREADY died before this guest's candidates arrived!
            bool sendImmediateDead = false;
            if (bound == null)
            {
                NetworkEntity deadFallback = null;
                foreach (var existing in _entities.Values)
                {
                    if (!existing.Dead || existing.Wave != wave || existing.Kind != kind || existing.GuestLocalIds.ContainsKey(guestKey))
                        continue;
                    if ((!string.IsNullOrEmpty(path) && existing.HierarchyKey == path) || existing.NetId == guestIdx)
                    {
                        bound = existing;
                        break;
                    }
                    if (!exactOnly) deadFallback ??= existing;
                }
                bound ??= deadFallback;
                if (bound != null)
                {
                    bound.GuestLocalIds[guestKey] = guestIdx;
                    sendImmediateDead = true;
                    Plugin.Log.LogInfo($"[COOP SYNC] Late-bound already-dead wave={wave} netId={bound.NetId} guest={guestIdx} ({_session.GetPeer(sender)?.Name}) kind={bound.Kind}");
                }
            }

            if (bound != null)
            {
                _session.SendToPeer(sender, CoopMessage.EntityBind, true, w =>
                {
                    w.Write(scene); w.Write(wave); w.Write(bound.NetId); w.Write(guestIdx); w.Write(bound.Kind);
                });
                if (sendImmediateDead || bound.Dead)
                    SendDeadSnapshotToPeer(sender, scene, wave, bound.NetId);
            }
            else if (_session.BloodstormManager != null
                && _session.BloodstormManager.CurrentWave == wave
                && _session.BloodstormManager.CurrentAliveEnemiesCount == 0
                && _session.BloodstormManager._pendingSpawns == 0
                && !_session.BloodstormManager._isSpawning)
            {
                // Host already cleared this wave, so this guest enemy is an extra RNG-drift phantom — bind & kill cleanly!
                int phantomNetId = AllocateDynamicNetId();
                Plugin.Log.LogInfo($"[COOP SYNC] Clearing extra guest phantom wave={wave} guest={guestIdx} ({_session.GetPeer(sender)?.Name}) kind={kind} via phantomNetId={phantomNetId}");
                _session.SendToPeer(sender, CoopMessage.EntityBind, true, w =>
                {
                    w.Write(scene); w.Write(wave); w.Write(phantomNetId); w.Write(guestIdx); w.Write(kind);
                });
                SendDeadSnapshotToPeer(sender, scene, wave, phantomNetId);
            }
        }
    }

    private void SendDeadSnapshotToPeer(CSteamID peer, string scene, int wave, int netId)
    {
        _session.SendToPeer(peer, CoopMessage.EntitySnapshot, true, w =>
        {
            w.Write(scene); w.Write(wave); w.Write((byte)1); w.Write(Time.realtimeSinceStartup);
            w.Write(netId);
            w.Write(false); // targetGuest
            w.Write((byte)SyncAspectMask.Health);
            w.Write(false); // alive = false
            w.Write(0);     // hp = 0
        });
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
            bool dead = entity.Dead;
            UnregisterEntity(netId);
            // A dead entity is mid death effects (explosion, dissolve); Daisen destroys it when they finish.
            if (go != null && !dead) UnityEngine.Object.Destroy(go);
        }
    }

    private void HandleAuthority(CSteamID sender, BinaryReader reader)
    {
        string scene = reader.ReadString();
        int netId = reader.ReadInt32();
        bool hostOwned = reader.ReadBoolean();
        ulong ownerSteamId = reader.ReadUInt64();
        if (scene != _session.CurrentSceneName) return;
        if (_entities.TryGetValue(netId, out var entity))
        {
            ulong effectiveOwner = hostOwned ? 0UL : (ownerSteamId != 0 ? ownerSteamId : sender.m_SteamID);
            entity.SetAuthority(hostOwned, effectiveOwner, _session.IsHost, _session.MySteamId.m_SteamID);
        }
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

        ulong myId = _session.MySteamId.m_SteamID;
        _dirtyBuf.Clear();
        _destroyedBuf.Clear();
        bool hasNewDeath = false;
        foreach (var e in _entities.Values)
        {
            if (!e.IsLocalAuthoritative(_session.IsHost, myId)) continue;
            if (e.Root == null)
            {
                if (!e.Dead) _destroyedBuf.Add(e.NetId);
                continue;
            }
            if (e.Dead && !forceFull) continue;

            // Build the dirty mask once here - avoids calling HasDirtyState twice
            // (once to check anyDirty, once again inside the write lambda).
            byte dirtyMask = 0;
            for (int i = 0; i < e.Aspects.Count; i++)
                if (e.Aspects[i].HasDirtyState(e, forceFull)) dirtyMask |= (byte)e.Aspects[i].Mask;
            if (dirtyMask == 0) continue;

            if (!e.Dead)
            {
                var hp = e.GetAspect<HealthSyncAspect>();
                if (hp != null && !hp.IsAlive) hasNewDeath = true;
            }
            _dirtyBuf.Add((e, dirtyMask));
        }

        for (int id = 0; id < _destroyedBuf.Count; id++) DespawnEntity(_destroyedBuf[id], true);
        if (_dirtyBuf.Count == 0) return;

        bool reliable = forceFull || hasNewDeath;
        int wave = _getActiveWave();
        float sentAt = Time.realtimeSinceStartup;
        int offset = 0;
        while (offset < _dirtyBuf.Count)
        {
            int start = offset;
            int batchBytes = 64;
            int count = 0;
            while (offset < _dirtyBuf.Count && count < 12)
            {
                var (ent, mask) = _dirtyBuf[offset];
                bool multiBody = (mask & (byte)SyncAspectMask.Physics) != 0
                    && (ent.GetAspect<RigidbodySyncAspect>()?.HasChildBodies ?? false);
                int est = multiBody ? 760 : 120;
                if (count > 0 && batchBytes + est > 1800) break;
                batchBytes += est;
                count++;
                offset++;
            }
            _session.SendPeer(CoopMessage.EntitySnapshot, reliable, w =>
            {
                w.Write(scene); w.Write(wave); w.Write((byte)count); w.Write(sentAt);
                for (int i = start; i < start + count; i++)
                {
                    var (e, mask) = _dirtyBuf[i];
                    w.Write(e.NetId);
                    w.Write(e.TargetGuest);
                    w.Write(mask);
                    for (int a = 0; a < e.Aspects.Count; a++)
                        if ((mask & (byte)e.Aspects[a].Mask) != 0) e.Aspects[a].WriteState(e, w);
                }
            });
        }
    }

    private void HandleSnapshot(CSteamID sender, uint sequence, BinaryReader reader)
    {
        string scene = reader.ReadString();
        int wave = reader.ReadInt32();
        int count = reader.ReadByte();
        float sentAt = reader.ReadSingle();
        if (scene != _session.CurrentSceneName || wave != _getActiveWave() || count > 16)
        {
            CoopLog.ThrottledWarn("SYNC", "snap_mismatch", 3f,
                $"Ignored EntitySnapshot: pktScene='{scene}' curScene='{_session.CurrentSceneName}' pktWave={wave} curWave={_getActiveWave()} count={count}");
            return;
        }
        ulong senderKey = sender.m_SteamID;
        // Track highest seen sequence per peer only to reject genuinely ancient packets (>64 behind),
        // while allowing sibling batches sent in the same frame (e.g. 13+ enemies split across 2 packets) to arrive out of order.
        // A reliable snapshot Steam had to resend over a high-ping link lands far behind; its state is skipped but deaths still apply.
        bool stale = false;
        if (_lastSnapshotSeqByPeer.TryGetValue(senderKey, out uint maxSeq))
        {
            if (sequence + 64u < maxSeq)
            {
                stale = true;
                _droppedSnapshots++;
                CoopLog.ThrottledWarn("SYNC", "snap_ooo", 3f,
                    $"Stale EntitySnapshot seq={sequence} << {maxSeq}, applying deaths only (count={count}, totalStale={_droppedSnapshots})");
            }
            else if (sequence > maxSeq) _lastSnapshotSeqByPeer[senderKey] = sequence;
        }
        else
        {
            _lastSnapshotSeqByPeer[senderKey] = sequence;
        }

        ulong myId = _session.MySteamId.m_SteamID;
        for (int i = 0; i < count; i++)
        {
            int netId = reader.ReadInt32();
            bool targetGuest = reader.ReadBoolean();
            var mask = (SyncAspectMask)reader.ReadByte();
            _entities.TryGetValue(netId, out var entity);
            bool remoteCopy = entity != null && !entity.IsLocalAuthoritative(_session.IsHost, myId);
            bool remoteApply = remoteCopy && !stale;
            if (remoteApply)
            {
                // Per-entity sequence filter prevents out-of-order overwrites without dropping sibling batch packets!
                if (entity.LastSnapshotSender == senderKey && sequence <= entity.LastSnapshotSeq)
                {
                    remoteApply = false;
                }
                else
                {
                    if (entity.LastSnapshotSender != senderKey)
                        entity.GetAspect<TransformSyncAspect>()?.ResetInterpolation();
                    entity.LastSnapshotSender = senderKey;
                    entity.LastSnapshotSeq = sequence;
                    entity.LastSnapshotSentAt = sentAt;
                    entity.TargetGuest = targetGuest;
                }
            }

            // Consume aspect payloads in deterministic enum bit order
            if ((mask & SyncAspectMask.Transform) != 0)
            {
                if (remoteApply)
                    entity.GetAspect<TransformSyncAspect>()?.ReadState(entity, reader);
                else { for (int k = 0; k < 7; k++) reader.ReadSingle(); }
            }
            if ((mask & SyncAspectMask.Physics) != 0)
            {
                var physAspect = remoteApply ? entity.GetAspect<RigidbodySyncAspect>() : null;
                if (physAspect != null) physAspect.ReadState(entity, reader);
                else RigidbodySyncAspect.SkipState(reader);
            }
            if ((mask & SyncAspectMask.Health) != 0)
            {
                if (remoteApply)
                    entity.GetAspect<HealthSyncAspect>()?.ReadState(entity, reader);
                else
                {
                    bool alive = reader.ReadBoolean();
                    reader.ReadInt32();
                    // Death never goes stale: the owner sends it only a few times and an older packet still means dead.
                    if (!alive && remoteCopy) entity.GetAspect<HealthSyncAspect>()?.ApplyRemoteDeath(entity);
                }
            }
            if ((mask & SyncAspectMask.Animator) != 0)
            {
                var animAspect = remoteApply ? entity.GetAspect<HonamiAnimatorSyncAspect>() : null;
                if (animAspect != null) animAspect.ReadState(entity, reader);
                else HonamiAnimatorSyncAspect.SkipState(reader);
            }
            if ((mask & SyncAspectMask.AiState) != 0)
            {
                var aiAspect = remoteApply ? entity.GetAspect<AiStateSyncAspect>() : null;
                if (aiAspect != null) aiAspect.ReadState(entity, reader);
                else AiStateSyncAspect.SkipState(reader);
            }
        }
    }

    private void UpdateHostTargets()
    {
        var localPlayer = _getLocalPlayer();
        var localHealth = _getLocalHealth();
        if (localPlayer == null || localHealth == null) return;

        float now = Time.realtimeSinceStartup;
        _activePeersBuf.Clear();
        for (int i = 0; i < _session.PeerList.Count; i++)
        {
            var peer = _session.PeerList[i];
            if (!peer.HasPosition || peer.Dead || now - peer.PositionTime > 0.5f) continue;

            if (peer.TargetProxy == null)
            {
                var proxy = new GameObject($"CoopGuestTargetProxy_{peer.SteamId.m_SteamID}");
                proxy.layer = 2;
                proxy.transform.SetParent(localHealth.transform, false);
                var body = proxy.AddComponent<CharacterController>();
                body.height = 1.8f; body.radius = 0.35f; body.center = Vector3.up * 0.9f; body.detectCollisions = false;
                peer.TargetProxy = proxy;
                peer.TargetBody = body;
            }

            float age = Mathf.Clamp(now - peer.PositionTime, 0f, 0.12f);
            Vector3 desired = peer.Position + peer.Velocity * age;
            Vector3 move = desired - peer.TargetProxy.transform.position;
            if (move.sqrMagnitude > 16f || peer.TargetBody == null)
                peer.TargetProxy.transform.position = desired;
            else
            {
                peer.TargetBody.Move(move);
                if (Vector3.Distance(peer.TargetProxy.transform.position, desired) > 0.75f)
                    peer.TargetProxy.transform.position = desired;
            }
            _activePeersBuf.Add(peer);
        }

        if (_activePeersBuf.Count == 0) return;

        _targetTimer += Time.unscaledDeltaTime;
        if (_targetTimer < 0.15f) return;
        _targetTimer = 0f;

        foreach (var entity in _entities.Values)
        {
            if (entity.Dead || entity.Root == null) continue;
            PeerState bestPeer = _activePeersBuf[0];
            if (_activePeersBuf.Count > 1)
            {
                Vector3 ePos = entity.Root.transform.position;
                float bestDist = (ePos - bestPeer.TargetProxy.transform.position).sqrMagnitude;
                for (int i = 1; i < _activePeersBuf.Count; i++)
                {
                    float d = (ePos - _activePeersBuf[i].TargetProxy.transform.position).sqrMagnitude;
                    if (d < bestDist) { bestDist = d; bestPeer = _activePeersBuf[i]; }
                }
            }
            entity.GetAspect<AIControlAspect>()?.UpdateHostTarget(entity, localPlayer.transform, bestPeer.TargetProxy.transform);
            entity.TargetPeerId = entity.TargetGuest ? bestPeer.SteamId.m_SteamID : 0;
        }
    }

    // --- Universal Combat & Damage Forwarding ---

    // The local player hit a copy owned by another peer: the owner applies the damage, and Daisen presents
    // the hit here right away (blood, hit marker, this player's own essence) with death left to the owner.
    public bool ForwardLocalHit(Health health, int damage, GameObject damagedBy, Vector3 hitPoint, Vector3 hitNormal, bool hasHitData)
    {
        if (!_session.PeerReady || health == null || damage <= 0 || damage > 10000 || !IsLocalPlayer(damagedBy)) return false;
        var entity = FindEntityForTransform(health.transform);
        if (entity == null)
        {
            if (!_session.IsHost)
                CoopLog.ThrottledWarn("COMBAT", "guest_hit_unbound", 2f, $"Hit unbound enemy '{health.gameObject.name}' dmg={damage} (not synced)");
            return false;
        }
        var healthAspect = entity.GetAspect<HealthSyncAspect>();
        if (healthAspect == null || entity.Dead || entity.IsLocalAuthoritative(_session.IsHost, _session.MySteamId.m_SteamID)) return false;

        var owner = entity.IsHostOwned ? _session.HostSteamId : new CSteamID(entity.OwnerSteamId);
        CoopLog.ThrottledInfo("COMBAT", $"guest_hit_{entity.NetId}", 0.4f, $"Hit #{entity.NetId} ({entity.Kind}) dmg={damage} -> owner");
        _session.SendToPeer(owner, CoopMessage.EntityEvent, true, w =>
        {
            w.Write(_session.CurrentSceneName); w.Write((byte)EntityEventKind.GuestHit);
            w.Write(entity.NetId); w.Write(damage); w.Write(hasHitData);
            w.Write(hitPoint.x); w.Write(hitPoint.y); w.Write(hitPoint.z);
            w.Write(hitNormal.x); w.Write(hitNormal.y); w.Write(hitNormal.z);
        });
        healthAspect.BeginLocalHit();
        return true;
    }

    public void EndForwardedHit(Health health) =>
        FindEntityForTransform(health.transform)?.GetAspect<HealthSyncAspect>()?.EndLocalHit();

    // Every hit the owner applies is shown to the other peers, whoever dealt it.
    public void OnHealthDamaged(Health health, int damage, GameObject damagedBy, Vector3 hitPoint, Vector3 hitNormal, bool hasHitData)
    {
        var entity = FindAuthoritativeEntity(health);
        if (entity == null || damage <= 0) return;
        ulong source = _hitSource != 0 ? _hitSource : IsLocalPlayer(damagedBy) ? _session.MySteamId.m_SteamID : 0UL;
        _session.SendPeer(CoopMessage.EntityEvent, false, w =>
        {
            w.Write(_session.CurrentSceneName); w.Write((byte)EntityEventKind.Hit);
            w.Write(entity.NetId); w.Write(damage); w.Write(hasHitData);
            w.Write(hitPoint.x); w.Write(hitPoint.y); w.Write(hitPoint.z);
            w.Write(hitNormal.x); w.Write(hitNormal.y); w.Write(hitNormal.z);
            w.Write(source);
        });
    }

    private bool IsLocalPlayer(GameObject go)
    {
        var localPlayer = _getLocalPlayer();
        return go != null && localPlayer != null
            && (go.transform == localPlayer.transform || go.transform.IsChildOf(localPlayer.transform));
    }

    // Damage needs an attacker on this peer: the local player, else the other player's proxy or visual, so Daisen
    // credits the right player (essence only drops for the local player's own hits).
    private GameObject AttackerFor(ulong steamId)
    {
        if (steamId == 0) return null;
        if (steamId == _session.MySteamId.m_SteamID)
        {
            var localPlayer = _getLocalPlayer();
            return localPlayer != null ? localPlayer.gameObject : null;
        }
        var id = new CSteamID(steamId);
        var peer = _session.GetPeer(id);
        if (peer != null && peer.TargetProxy != null) return peer.TargetProxy;
        var visual = _getRemoteVisualRoot(id);
        return visual != null ? visual.gameObject : null;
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

    public void OnHostStateRepeated(Component c)
    {
        var entity = FindAuthoritativeEntity(c);
        if (entity != null) entity.GetAspect<AiStateSyncAspect>()?.ReportRepeat(entity);
    }

    private void SendAiState(NetworkEntity entity, byte id, bool repeat)
    {
        if (!_session.PeerReady) return;
        _session.SendPeer(CoopMessage.EntityEvent, true, w =>
        {
            w.Write(_session.CurrentSceneName); w.Write((byte)EntityEventKind.AiState);
            w.Write(entity.NetId); w.Write(id); w.Write(repeat);
        });
    }

    // Polling health at snapshot rate missed enemies that destroy themselves the frame after dying.
    public void OnHealthDied(Health health)
    {
        var entity = FindAuthoritativeEntity(health);
        if (entity == null) return;
        entity.Dead = true;
        _session.SendPeer(CoopMessage.EntityEvent, true, w =>
        {
            w.Write(_session.CurrentSceneName); w.Write((byte)EntityEventKind.Death); w.Write(entity.NetId);
        });
    }

    private NetworkEntity FindAuthoritativeEntity(Component c)
    {
        if (!_session.PeerReady || c == null) return null;
        var entity = FindEntityForTransform(c.transform);
        return entity != null && !entity.Dead && entity.Root != null
            && entity.IsLocalAuthoritative(_session.IsHost, _session.MySteamId.m_SteamID) ? entity : null;
    }

    // Attacks of a remote copy belong to its owner; only replays of the owner's attacks may pass.
    public bool ShouldBlockRemoteOutput(Component c)
    {
        if (_replaying || c == null) return false;
        // Pausing runs the brain's OnDisable, whose death shot (Infantryman.HandleDeathShot) would fire a real volley
        // before the copy is in _rootToNetId; whatever it was holding is returned right after instead.
        if (_pausingCopy) return true;
        var entity = FindEntityForTransform(c.transform);
        return entity != null && !entity.IsLocalAuthoritative(_session.IsHost, _session.MySteamId.m_SteamID);
    }

    // Shots from other players knock back only bodies this peer simulates, under Daisen's own rule (gravity bodies only).
    public bool CanApplyRemoteImpulse(Rigidbody rb)
    {
        if (rb == null || rb.isKinematic || !rb.useGravity) return false;
        var entity = FindEntityForTransform(rb.transform);
        return entity == null || entity.IsLocalAuthoritative(_session.IsHost, _session.MySteamId.m_SteamID);
    }

    public void OnHostMeleeStateEntered(Component owner)
    {
        if (!_session.IsHost || !_session.PeerReady || owner == null) return;
        var combat = FindEntityForTransform(owner.transform)?.GetAspect<CombatSyncAspect>();
        if (combat != null) combat.MeleeSwingGeneration++;
    }

    public void OnHostAreaAttack(AreaRaycastShoot shooter)
    {
        if (!_session.IsHost || !_session.PeerReady || shooter == null) return;
        var entity = FindEntityForTransform(shooter.transform);
        var combat = entity?.GetAspect<CombatSyncAspect>();
        if (entity == null || combat == null || entity.Dead) return;

        int damage = EnemyProfileRegistry.FindFor(entity.Root)?.GetMeleeDamage(entity.Root) ?? 0;
        if (damage <= 0 || damage > 10000) return;
        float now = Time.realtimeSinceStartup;
        bool sameSwing = combat.MeleeLastAppliedGeneration == combat.MeleeSwingGeneration;
        if (now - combat.MeleeLastHitAt < 0.15f || (sameSwing && now - combat.MeleeLastHitAt < 0.9f)) return;

        bool anySent = false;
        for (int i = 0; i < _session.PeerList.Count; i++)
        {
            var peer = _session.PeerList[i];
            if (peer.Dead || peer.TargetProxy == null) continue;
            if (!shooter.IsTargetInRange(peer.TargetProxy.transform)) continue;

            if (_session.SendToPeer(peer, CoopMessage.EntityEvent, true, w =>
            {
                w.Write(_session.CurrentSceneName); w.Write((byte)EntityEventKind.MeleePlayerDamage);
                w.Write(entity.NetId); w.Write(damage);
            }))
            {
                anySent = true;
            }
        }
        if (anySent) { combat.MeleeLastHitAt = now; combat.MeleeLastAppliedGeneration = combat.MeleeSwingGeneration; }
    }

    private void HandleEntityEvent(CSteamID sender, uint sequence, BinaryReader reader)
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
                if (!entity.IsLocalAuthoritative(_session.IsHost, _session.MySteamId.m_SteamID)) return;
                int dmg = reader.ReadInt32();
                bool hasHit = reader.ReadBoolean();
                var hitPt = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                var hitNorm = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                var health = entity.GetAspect<HealthSyncAspect>()?.Health;
                if (health == null || dmg <= 0 || dmg > 10000 || health.CurrentHealth <= 0) return;
                var src = AttackerFor(sender.m_SteamID);
                CoopLog.ThrottledInfo("COMBAT", $"host_apply_hit_{netId}", 0.4f, $"Applied hit from {sender.m_SteamID} on #{netId} ({entity.Kind}) dmg={dmg} hpBefore={health.CurrentHealth}");
                _hitSource = sender.m_SteamID;
                try
                {
                    if (hasHit) health.Damage(dmg, src, hitPt, hitNorm);
                    else health.Damage(dmg, src);
                }
                finally { _hitSource = 0; }
                break;

            case EntityEventKind.Hit:
                int hDmg = reader.ReadInt32();
                bool hHasData = reader.ReadBoolean();
                var hPt = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                var hNorm = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                ulong hSource = reader.ReadUInt64();
                // The shooter already presented this hit when it was dealt.
                if (hSource == _session.MySteamId.m_SteamID || entity.IsLocalAuthoritative(_session.IsHost, _session.MySteamId.m_SteamID)) return;
                entity.GetAspect<HealthSyncAspect>()?.PlayRemoteHit(entity, hDmg, AttackerFor(hSource), hPt, hNorm, hHasData);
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
                    try { _replaying = true; sp.SetPositionAndRotation(rPos, rRot); rcList[rSlot].UseRaycast(); }
                    finally { _replaying = false; sp.SetPositionAndRotation(oldPos, oldRot); }
                }
                entity.GetAspect<AiStateSyncAspect>()?.OnRemoteRaycast(rPos, rRot);
                break;

            case EntityEventKind.MeleePlayerDamage:
                if (_session.IsHost || sequence <= _lastDamageSeq) return;
                _lastDamageSeq = sequence;
                int meleeDmg = reader.ReadInt32();
                var localHealth = _getLocalHealth();
                if (localHealth == null || localHealth.IsDead || meleeDmg <= 0 || meleeDmg > 10000) return;
                localHealth.Damage(meleeDmg, entity.Root);
                break;

            case EntityEventKind.AiState:
                byte aiState = reader.ReadByte();
                bool aiRepeat = reader.ReadBoolean();
                if (entity.IsLocalAuthoritative(_session.IsHost, _session.MySteamId.m_SteamID)) return;
                entity.GetAspect<AiStateSyncAspect>()?.ApplyRemote(entity, aiState, aiRepeat);
                break;

            case EntityEventKind.Death:
                if (entity.IsLocalAuthoritative(_session.IsHost, _session.MySteamId.m_SteamID)) return;
                entity.GetAspect<HealthSyncAspect>()?.ApplyRemoteDeath(entity);
                break;

            case EntityEventKind.PhysicsFreeze:
                bool frozen = reader.ReadBoolean();
                bool localAuth = entity.IsLocalAuthoritative(_session.IsHost, _session.MySteamId.m_SteamID);
                entity.GetAspect<RigidbodySyncAspect>()?.SetFrozen(frozen, localAuth);
                break;
        }
    }

    private static GameObject TakeHeldProjectile(ProjectileShoot shooter, ObjectPool pool)
    {
        var held = shooter._activeProjectiles;
        if (held == null) return null;
        for (int i = 0; i < held.Count; i++)
        {
            var go = held[i];
            if (go == null) continue;
            var proj = go.GetComponent<BaseProjectTile>();
            if (proj != null && proj._myPool != null && proj._myPool.Pointer == pool.Pointer) return go;
        }
        return null;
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
        // Drones hold their orbs at the shoot point before firing; launch the held one so it leaves from where it was shown.
        var go = pool != null ? TakeHeldProjectile(shooter, pool) : null;
        bool fromHeld = go != null;
        if (!fromHeld)
        {
            go = pool?.Get(pos, rot);
            if (go == null) return;
            shooter.PrepareProjectile(go, pool, force);
        }
        var proj = go.GetComponentInChildren<BaseProjectTile>();
        if (proj == null) { pool.Return(go); return; }
        proj.SetAttacker(entity.Root);
        try { _replaying = true; shooter.Launch(go); }
        finally { _replaying = false; }
        proj.SetAttacker(entity.Root);
        // A held orb leaves from where this peer shows the drone, which trails the host by the interpolation delay.
        if (fromHeld) proj.transform.rotation = rot;
        else proj.transform.SetPositionAndRotation(pos, rot);
        if (vel.sqrMagnitude > 0.01f) proj.SetVelocity(vel);
        if (homing)
        {
            Transform target = targetGuest ? _getLocalPlayer()?.transform : _getRemoteVisualRoot(_session.HostSteamId);
            if (target != null) proj.SetHomingTarget(target, turn, accel);
        }
        entity.GetAspect<AiStateSyncAspect>()?.OnRemoteProjectileLaunched();
    }
}
