using System;
using System.IO;
using DaiCoop.Assets;
using DaiCoop.Core;
using DaiCoop.Enemies;
using DaiCoop.Networking;
using DaiCoop.Sync;
using Daisen.Level;
using Daisen.Services;
using Daisen.ToolPanel.Core;
using Daisen.ToolPanel.SpawnMenu.Data;
using Daisen.ToolPanel.SpawnMenu.UI;
using Steamworks;
using UnityEngine;

namespace DaiCoop.Sandbox;

// Hooks SpawnItemButton and registers ALL spawned enemies & props (excluding EssenceCrystal*)
// into the universal NetworkEntityRegistry so Transform/Physics/Health/Animator/AI sync automatically.
internal sealed class SandboxSpawnModule : ICoopModule
{
    private readonly CoopSession _session;
    private readonly NetworkEntityRegistry _entities;
    private readonly AssetManager _assets;

    private static string _cachedSandboxScene;
    private static float _cachedSandboxCheckAt;
    private static bool _cachedSandboxResult;

    public SandboxSpawnModule(CoopSession session, NetworkEntityRegistry entities, AssetManager assets)
    {
        _session = session;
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

    private GameObject FindSpawnPrefab(string prefabName) => _assets.FindSpawnPrefab(prefabName);

    public void RegisterPackets(PacketRouter router)
    {
        router.Register(CoopMessage.EntitySpawn, (sender, _, r) => HandleEntitySpawn(sender, r));
    }

    public void OnSandboxItemSpawned(SpawnItemButton button, int beforeCount)
    {
        if (!_session.PeerReady || !IsSandboxScene(_session.CurrentSceneName) || _session.BloodstormManager != null) return;
        string prefabName = button?.itemData?.Prefab?.name;
        var list = SpawnedObjectsTracker._spawnedObjects;
        if (string.IsNullOrEmpty(prefabName) || list == null || list.Count <= beforeCount) return;

        string scene = _session.CurrentSceneName;
        for (int i = list.Count - 1; i >= beforeCount; i--)
        {
            var go = list[i];
            if (go == null) continue;
            Vector3 pos = go.transform.position;
            Quaternion rot = go.transform.rotation;

            if (_session.IsHost)
            {
                int netId = IsExcludedPrefab(prefabName) ? -1 : _entities.AllocateDynamicNetId();
                if (netId >= 0)
                {
                    string kind = EnemyProfileRegistry.FindFor(go)?.Kind ?? prefabName;
                    _entities.RegisterEntity(netId, go, kind, 0, scene, hostOwned: true);
                }
                _session.SendPeer(CoopMessage.EntitySpawn, true, w =>
                {
                    w.Write(scene); w.Write(prefabName); w.Write(netId);
                    w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                    w.Write(rot.x); w.Write(rot.y); w.Write(rot.z); w.Write(rot.w);
                });
                Plugin.Log.LogInfo($"[COOP SANDBOX] Host spawned {prefabName} netId={netId}");
            }
            else
            {
                list.RemoveAt(i);
                UnityEngine.Object.Destroy(go);
                _session.SendToHost(CoopMessage.EntitySpawn, true, w =>
                {
                    w.Write(scene); w.Write(prefabName); w.Write(-1);
                    w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                    w.Write(rot.x); w.Write(rot.y); w.Write(rot.z); w.Write(rot.w);
                });
                Plugin.Log.LogInfo($"[COOP SANDBOX] Guest requested spawn {prefabName}");
            }
        }
    }

    private void HandleEntitySpawn(CSteamID sender, BinaryReader reader)
    {
        string scene = reader.ReadString();
        string prefabName = reader.ReadString();
        int netId = reader.ReadInt32();
        var pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        var rot = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        if (scene != _session.CurrentSceneName || !IsSandboxScene(_session.CurrentSceneName) || _session.BloodstormManager != null
            || string.IsNullOrEmpty(prefabName) || prefabName.Length > 128
            || !float.IsFinite(pos.x) || !float.IsFinite(pos.y) || !float.IsFinite(pos.z)) return;
        // Guests only accept authoritative spawns from the host (never duplicate requests from other guests).
        if (!_session.IsHost && sender != _session.HostSteamId) return;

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
            string kind = EnemyProfileRegistry.FindFor(spawned)?.Kind ?? prefabName;
            _entities.RegisterEntity(netId, spawned, kind, 0, scene, hostOwned: true);
        }
        Plugin.Log.LogInfo($"[COOP SANDBOX] Guest spawned {prefabName} netId={netId}");
    }

    public void OnItemPickedUp(BaseInteractDetect interactable)
    {
        if (!_session.PeerReady || interactable == null) return;
        if (interactable.TryCast<DroppedItemInteract>() == null) return;

        var entity = _entities.FindEntityForTransform(interactable.transform);
        if (entity == null || entity.Dead) return;

        CoopLog.Info("SANDBOX", $"Despawning picked-up entity {entity.Kind} netId={entity.NetId}");
        _entities.DespawnEntity(entity.NetId, broadcast: true);
    }

    public void OnTick(float dt) { }
    public void OnLateTick(float dt) { }
    public void OnSceneChanged(string oldScene, string newScene) { }
    public void OnSessionReset() { }
}
