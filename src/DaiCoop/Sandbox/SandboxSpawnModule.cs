using System;
using System.Collections.Generic;
using System.IO;
using DaiCoop.Assets;
using DaiCoop.Core;
using DaiCoop.Enemies;
using DaiCoop.Networking;
using DaiCoop.Player;
using DaiCoop.Sync;
using DaiCoop.Sync.Aspects;
using Daisen.Level;
using Daisen.Player;
using Daisen.Services;
using Daisen.ToolPanel.Core;
using Daisen.ToolPanel.SpawnMenu.Data;
using Daisen.ToolPanel.SpawnMenu.UI;
using Daisen.Weapon;
using Steamworks;
using UnityEngine;

namespace DaiCoop.Sandbox;

// Hooks SpawnItemButton and WeaponInventory.ReplaceCurrentWeapon, tracks all Sandbox spawned
// entities even while solo, and syncs full spawned state to late-joining peers.
internal sealed class SandboxSpawnModule : ICoopModule
{
    private sealed class SpawnedRecord
    {
        public int NetId;
        public string PrefabName;
        public GameObject Root;
    }

    private readonly CoopSession _session;
    private readonly LocalPlayerTracker _local;
    private readonly NetworkEntityRegistry _entities;
    private readonly AssetManager _assets;

    private readonly Dictionary<int, SpawnedRecord> _spawnedRecords = new();
    private readonly HashSet<IntPtr> _spawnedPtrs = new();
    private readonly Dictionary<string, GameObject> _droppedWeaponPrefabs = new(StringComparer.Ordinal);
    private string _syncedGuestScene;

    private readonly HashSet<IntPtr> _preReplaceWeaponItems = new();
    private bool _inWeaponReplace;

    private static string _cachedSandboxScene;
    private static float _cachedSandboxCheckAt;
    private static bool _cachedSandboxResult;

    public SandboxSpawnModule(CoopSession session, LocalPlayerTracker local, NetworkEntityRegistry entities, AssetManager assets)
    {
        _session = session;
        _local = local;
        _entities = entities;
        _assets = assets;
    }

    public static bool IsSandboxScene(string scene)
    {
        if (string.IsNullOrWhiteSpace(scene)) return false;
        if (scene == "Sandbox" || scene == "SandboxTrainingSpheres") return true;
        if (scene == "BloodstormHUB" || scene == "MainMenu" || scene == "SceneLoader"
            || scene == "InitByStart" || scene == "Disclaimer" || scene == "SplashScreen"
            || scene == "TrainingSpheresMenu")
            return false;

        float now = Time.realtimeSinceStartup;
        if (_cachedSandboxScene == scene && now - _cachedSandboxCheckAt < 2f)
            return _cachedSandboxResult;

        _cachedSandboxScene = scene;
        _cachedSandboxCheckAt = now;
        var panel = UnityEngine.Object.FindObjectOfType<ToolPanelManager>();
        _cachedSandboxResult = panel != null && panel.gameObject.scene.name == scene;
        return _cachedSandboxResult;
    }

    private static bool IsExcludedPrefab(string name) =>
        !string.IsNullOrEmpty(name) && name.IndexOf("EssenceCrystal", StringComparison.OrdinalIgnoreCase) >= 0;

    public bool IsTrackedSpawned(GameObject go) => go != null && _spawnedPtrs.Contains(go.Pointer);

    public void ClearSpawnedRecords()
    {
        _spawnedRecords.Clear();
        _spawnedPtrs.Clear();
    }

    private GameObject FindSpawnPrefab(string prefabName)
    {
        var found = _assets.FindSpawnPrefab(prefabName);
        if (found != null) return found;

        if (_droppedWeaponPrefabs.TryGetValue(prefabName, out var cached) && cached != null)
            return cached;

        var weapons = Resources.FindObjectsOfTypeAll<BaseWeapon>();
        if (weapons != null)
        {
            for (int i = 0; i < weapons.Length; i++)
            {
                var dropped = weapons[i]?.DroppedWeaponRef;
                if (dropped != null)
                {
                    _droppedWeaponPrefabs[dropped.name] = dropped;
                    if (dropped.name == prefabName) return dropped;
                }
            }
        }

        var items = Resources.FindObjectsOfTypeAll<WeaponItemInteract>();
        if (items != null)
        {
            for (int i = 0; i < items.Length; i++)
            {
                var go = items[i]?.gameObject;
                if (go == null || go.scene.IsValid()) continue;
                _droppedWeaponPrefabs[go.name] = go;
                if (go.name == prefabName) return go;
            }
        }

        return null;
    }

    public void RegisterPackets(PacketRouter router)
    {
        router.Register(CoopMessage.EntitySpawn, (sender, _, r) => HandleEntitySpawn(sender, r));
    }

    public void OnPeerConnected(PeerState peer)
    {
        if (!_session.IsHost || peer == null || !IsSandboxScene(_session.CurrentSceneName) || _session.BloodstormManager != null)
            return;
        SendFullStateToPeer(peer);
    }

    public void SendFullStateToPeer(PeerState peer)
    {
        if (!_session.IsHost || peer == null || _spawnedRecords.Count == 0) return;
        string scene = _session.CurrentSceneName;
        List<int> deadKeys = null;
        int sent = 0;

        foreach (var kvp in _spawnedRecords)
        {
            var rec = kvp.Value;
            if (rec.Root == null)
            {
                deadKeys ??= new List<int>();
                deadKeys.Add(kvp.Key);
                continue;
            }

            if (!_entities.TryGetEntity(rec.NetId, out var entity))
            {
                string kind = EnemyProfileRegistry.FindFor(rec.Root)?.Kind ?? rec.PrefabName;
                entity = _entities.RegisterEntity(rec.NetId, rec.Root, kind, 0, scene, hostOwned: true);
            }
            if (entity == null || entity.Dead) continue;

            Vector3 pos = rec.Root.transform.position;
            Quaternion rot = rec.Root.transform.rotation;
            _session.SendToPeer(peer, CoopMessage.EntitySpawn, true, w =>
            {
                w.Write(scene); w.Write(rec.PrefabName); w.Write(rec.NetId);
                w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                w.Write(rot.x); w.Write(rot.y); w.Write(rot.z); w.Write(rot.w);
            });

            if (entity.GetAspect<RigidbodySyncAspect>()?.IsFrozen ?? false)
            {
                _session.SendToPeer(peer, CoopMessage.EntityEvent, true, w =>
                {
                    w.Write(scene);
                    w.Write((byte)EntityEventKind.PhysicsFreeze);
                    w.Write(rec.NetId);
                    w.Write(true);
                });
            }
            sent++;
        }

        if (deadKeys != null)
            for (int i = 0; i < deadKeys.Count; i++) _spawnedRecords.Remove(deadKeys[i]);

        if (sent > 0)
            CoopLog.Info("SANDBOX", $"Synced {sent} existing spawned Sandbox object(s) to {peer.Name}");
    }

    public void OnSandboxItemSpawned(SpawnItemButton button, int beforeCount)
    {
        string scene = _session.CurrentSceneName;
        if (!IsSandboxScene(scene) || _session.BloodstormManager != null) return;
        string prefabName = button?.itemData?.Prefab?.name;
        var list = SpawnedObjectsTracker._spawnedObjects;
        if (string.IsNullOrEmpty(prefabName) || list == null || list.Count <= beforeCount) return;

        for (int i = list.Count - 1; i >= beforeCount; i--)
        {
            var go = list[i];
            if (go == null) continue;
            HandleLocalSpawnedObject(scene, prefabName, go, removeFromTrackerOnGuest: true, list, i);
        }
    }

    public void BeginItemInteract(BaseInteractDetect interactable, out string droppedPrefabName)
    {
        droppedPrefabName = null;
        _inWeaponReplace = false;
        _preReplaceWeaponItems.Clear();
        if (interactable == null || !IsSandboxScene(_session.CurrentSceneName) || _session.BloodstormManager != null) return;
        if (interactable.TryCast<WeaponItemInteract>() == null) return;

        var inv = PlayerDependencies.Instance?.WeaponInventory;
        var droppedRef = inv?.CurrentSelectBaseWeapon?.DroppedWeaponRef;
        if (droppedRef != null)
        {
            droppedPrefabName = droppedRef.name;
            _droppedWeaponPrefabs[droppedPrefabName] = droppedRef;
        }

        var existing = UnityEngine.Object.FindObjectsOfType<DroppedItemInteract>();
        if (existing != null)
        {
            for (int i = 0; i < existing.Length; i++)
                if (existing[i] != null) _preReplaceWeaponItems.Add(existing[i].gameObject.Pointer);
        }
        _inWeaponReplace = true;
    }

    public void EndItemInteract(BaseInteractDetect interactable, bool runOriginal, string droppedPrefabName)
    {
        bool wasWeaponInteract = _inWeaponReplace;
        _inWeaponReplace = false;

        if (runOriginal && interactable != null && interactable.HasInteractedOnce)
            OnItemPickedUp(interactable);

        if (!wasWeaponInteract || !runOriginal)
        {
            _preReplaceWeaponItems.Clear();
            return;
        }

        string scene = _session.CurrentSceneName;
        if (!IsSandboxScene(scene) || _session.BloodstormManager != null)
        {
            _preReplaceWeaponItems.Clear();
            return;
        }

        GameObject droppedGo = null;
        var current = UnityEngine.Object.FindObjectsOfType<DroppedItemInteract>();
        if (current != null)
        {
            for (int i = 0; i < current.Length; i++)
            {
                var item = current[i];
                if (item != null && !_preReplaceWeaponItems.Contains(item.gameObject.Pointer))
                {
                    droppedGo = item.gameObject;
                    break;
                }
            }
        }
        _preReplaceWeaponItems.Clear();
        if (droppedGo == null) return;

        string prefabName = !string.IsNullOrEmpty(droppedPrefabName)
            ? droppedPrefabName
            : droppedGo.name.Replace("(Clone)", "", StringComparison.Ordinal).Trim();
        if (string.IsNullOrEmpty(prefabName)) return;

        SpawnedObjectsTracker.RegisterSpawnedObject(droppedGo);
        HandleLocalSpawnedObject(scene, prefabName, droppedGo, removeFromTrackerOnGuest: false, null, -1);
    }

    private void HandleLocalSpawnedObject(string scene, string prefabName, GameObject go, bool removeFromTrackerOnGuest, Il2CppSystem.Collections.Generic.List<GameObject> trackerList, int trackerIndex)
    {
        Vector3 pos = go.transform.position;
        Quaternion rot = go.transform.rotation;

        // Track locally when solo or host so everything placed before peers join syncs on late-join.
        if (!_session.PeerReady || _session.IsHost)
        {
            int netId = IsExcludedPrefab(prefabName) ? -1 : _entities.AllocateDynamicNetId();
            if (netId >= 0)
            {
                RecordSpawn(netId, prefabName, go);
                if (_session.PeerReady)
                {
                    string kind = EnemyProfileRegistry.FindFor(go)?.Kind ?? prefabName;
                    _entities.RegisterEntity(netId, go, kind, 0, scene, hostOwned: true);
                }
            }
            if (_session.PeerReady)
            {
                _session.SendPeer(CoopMessage.EntitySpawn, true, w =>
                {
                    w.Write(scene); w.Write(prefabName); w.Write(netId);
                    w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                    w.Write(rot.x); w.Write(rot.y); w.Write(rot.z); w.Write(rot.w);
                });
                Plugin.Log.LogInfo($"[COOP SANDBOX] Host spawned {prefabName} netId={netId}");
            }
            return;
        }

        if (removeFromTrackerOnGuest && trackerList != null && trackerIndex >= 0 && trackerIndex < trackerList.Count)
            trackerList.RemoveAt(trackerIndex);
        else
            RemoveFromSpawnTracker(go);

        UnityEngine.Object.Destroy(go);
        _session.SendToHost(CoopMessage.EntitySpawn, true, w =>
        {
            w.Write(scene); w.Write(prefabName); w.Write(-1);
            w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
            w.Write(rot.x); w.Write(rot.y); w.Write(rot.z); w.Write(rot.w);
        });
        Plugin.Log.LogInfo($"[COOP SANDBOX] Guest requested spawn {prefabName}");
    }

    private void RecordSpawn(int netId, string prefabName, GameObject go)
    {
        _spawnedRecords[netId] = new SpawnedRecord { NetId = netId, PrefabName = prefabName, Root = go };
        _spawnedPtrs.Add(go.Pointer);
    }

    private void HandleEntitySpawn(CSteamID sender, BinaryReader reader)
    {
        string scene = reader.ReadString();
        string prefabName = reader.ReadString();
        int netId = reader.ReadInt32();
        var pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        var rot = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        if (scene != _session.CurrentSceneName || !IsSandboxScene(_session.CurrentSceneName) || _session.BloodstormManager != null)
            return;

        // netId == -2 is a late-join full-state sync request from a guest that just entered this Sandbox scene.
        if (netId == -2)
        {
            if (_session.IsHost)
                SendFullStateToPeer(_session.GetPeer(sender));
            return;
        }

        if (string.IsNullOrEmpty(prefabName) || prefabName.Length > 128
            || !float.IsFinite(pos.x) || !float.IsFinite(pos.y) || !float.IsFinite(pos.z)) return;
        // Guests only accept authoritative spawns from the host (never duplicate requests from other guests).
        if (!_session.IsHost && sender != _session.HostSteamId) return;

        // Idempotent for late-join sync: skip if already spawned on guest.
        if (!_session.IsHost && netId >= 0 && _entities.TryGetEntity(netId, out var existing) && existing.Root != null)
            return;

        var prefab = FindSpawnPrefab(prefabName);
        if (prefab == null) { Plugin.Log.LogWarning($"[COOP SANDBOX] Prefab not found: {prefabName}"); return; }
        var spawned = UnityEngine.Object.Instantiate(prefab, pos, rot);
        if (spawned == null) return;
        SpawnedObjectsTracker.RegisterSpawnedObject(spawned);

        if (_session.IsHost)
        {
            int assignedId = IsExcludedPrefab(prefabName) ? -1 : _entities.AllocateDynamicNetId();
            if (assignedId >= 0)
            {
                RecordSpawn(assignedId, prefabName, spawned);
                string kind = EnemyProfileRegistry.FindFor(spawned)?.Kind ?? prefabName;
                _entities.RegisterEntity(assignedId, spawned, kind, 0, scene, hostOwned: true);
            }
            _session.SendPeer(CoopMessage.EntitySpawn, true, w =>
            {
                w.Write(scene); w.Write(prefabName); w.Write(assignedId);
                w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                w.Write(rot.x); w.Write(rot.y); w.Write(rot.z); w.Write(rot.w);
            });
            Plugin.Log.LogInfo($"[COOP SANDBOX] Host fulfilled guest spawn {prefabName} netId={assignedId}");
            return;
        }

        if (netId >= 0)
        {
            RecordSpawn(netId, prefabName, spawned);
            string kind = EnemyProfileRegistry.FindFor(spawned)?.Kind ?? prefabName;
            _entities.RegisterEntity(netId, spawned, kind, 0, scene, hostOwned: true);
        }
        Plugin.Log.LogInfo($"[COOP SANDBOX] Guest spawned {prefabName} netId={netId}");
    }

    public void OnItemPickedUp(BaseInteractDetect interactable)
    {
        if (interactable == null) return;
        if (interactable.TryCast<DroppedItemInteract>() == null) return;

        var entity = _entities.FindEntityForTransform(interactable.transform);
        if (entity != null && !entity.Dead)
        {
            _spawnedRecords.Remove(entity.NetId);
            if (_session.PeerReady)
            {
                CoopLog.Info("SANDBOX", $"Despawning picked-up entity {entity.Kind} netId={entity.NetId}");
                _entities.DespawnEntity(entity.NetId, broadcast: true);
            }
        }
    }

    private static void RemoveFromSpawnTracker(GameObject go)
    {
        var list = SpawnedObjectsTracker._spawnedObjects;
        if (list == null || go == null) return;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (list[i] != null && list[i].Pointer == go.Pointer)
            {
                list.RemoveAt(i);
                break;
            }
        }
    }

    public void OnTick(float dt)
    {
        if (!_session.IsHost && _session.PeerReady && _local.LocalPlayer != null
            && IsSandboxScene(_session.CurrentSceneName) && _session.BloodstormManager == null
            && _syncedGuestScene != _session.CurrentSceneName)
        {
            _syncedGuestScene = _session.CurrentSceneName;
            _session.SendToHost(CoopMessage.EntitySpawn, true, w =>
            {
                w.Write(_syncedGuestScene); w.Write(""); w.Write(-2);
                w.Write(0f); w.Write(0f); w.Write(0f);
                w.Write(0f); w.Write(0f); w.Write(0f); w.Write(1f);
            });
        }
    }

    public void OnLateTick(float dt) { }

    public void OnSceneChanged(string oldScene, string newScene)
    {
        ClearSpawnedRecords();
        _droppedWeaponPrefabs.Clear();
        _syncedGuestScene = null;
    }

    public void OnSessionReset()
    {
        // Keep _spawnedRecords intact across lobby resets in the same Sandbox scene so solo creations sync to future peers.
        _syncedGuestScene = null;
    }
}
