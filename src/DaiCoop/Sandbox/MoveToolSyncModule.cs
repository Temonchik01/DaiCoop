using System;
using System.Collections.Generic;
using DaiCoop.Core;
using DaiCoop.Enemies;
using DaiCoop.Networking;
using DaiCoop.Player;
using DaiCoop.Sync;
using DaiCoop.Sync.Aspects;
using Daisen.AI;
using Daisen.Enemy;
using Daisen.Level.MoveTool;
using Daisen.Player;
using Daisen.Service;
using Daisen.Services;
using Daisen.ToolPanel.SpawnMenu.Data;
using UnityEngine;

namespace DaiCoop.Sandbox;

// Syncs MoveTool by registering deterministic pre-existing Sandbox scene props, transferring
// EntityAuthority by OwnerSteamId on grab/release, and replicating FreezeAndRelease state.
internal sealed class MoveToolSyncModule : ICoopModule
{
    private const int ScenePropNetIdBase = 5000;
    private const int ScenePropNetIdMax = 8999;

    private readonly CoopSession _session;
    private readonly LocalPlayerTracker _local;
    private readonly NetworkEntityRegistry _entities;

    private MoveTool _moveTool;
    private float _searchAt;
    private int _grabbedNetId = -1;
    private string _scannedScene;

    public MoveToolSyncModule(CoopSession session, LocalPlayerTracker local, NetworkEntityRegistry entities)
    {
        _session = session;
        _local = local;
        _entities = entities;
    }

    public void RegisterPackets(PacketRouter router) { }

    public void OnTick(float dt)
    {
        if (!_session.PeerReady || !SandboxSpawnModule.IsSandboxScene(_session.CurrentSceneName) || _session.BloodstormManager != null)
            return;

        if (_scannedScene != _session.CurrentSceneName && _local.LocalPlayer != null)
            ScanSceneProps(_session.CurrentSceneName);

        var tool = ResolveMoveTool();
        int currentId = -1;
        if (tool != null && tool._isGrabbing && tool._grabbedRb != null)
        {
            var entity = _entities.FindEntityForTransform(tool._grabbedRb.transform);
            if (entity != null)
                currentId = entity.NetId;
            else
                CoopLog.ThrottledWarn("SANDBOX", "movetool_unregistered:" + tool._grabbedRb.gameObject.name, 3f,
                    $"MoveTool grabbed unregistered object '{tool._grabbedRb.gameObject.name}' (will not sync)");
        }

        if (_grabbedNetId >= 0 && _grabbedNetId != currentId)
        {
            CoopLog.Info("SANDBOX", $"MoveTool released netId={_grabbedNetId}; returning authority to host");
            _entities.SetEntityAuthority(_grabbedNetId, hostOwned: true, ownerSteamId: 0UL, broadcast: true);
            _grabbedNetId = -1;
        }

        if (currentId >= 0 && currentId != _grabbedNetId)
        {
            _grabbedNetId = currentId;
            ulong myId = _session.MySteamId.m_SteamID;
            CoopLog.Info("SANDBOX", $"MoveTool grabbed netId={_grabbedNetId}; claiming authority (hostOwned={_session.IsHost}, owner={myId})");
            _entities.SetEntityAuthority(_grabbedNetId, hostOwned: _session.IsHost, ownerSteamId: _session.IsHost ? 0UL : myId, broadcast: true);
            if (_entities.TryGetEntity(_grabbedNetId, out var grabbed)
                && (grabbed.GetAspect<RigidbodySyncAspect>()?.IsFrozen ?? false))
            {
                _entities.SetEntityFrozen(_grabbedNetId, frozen: false, broadcast: true);
            }
        }
    }

    public void OnLocalGrab(MoveTool tool)
    {
        if (!_session.PeerReady || tool == null || !tool._isGrabbing || tool._grabbedRb == null) return;
        if (!SandboxSpawnModule.IsSandboxScene(_session.CurrentSceneName)) return;

        var entity = _entities.FindEntityForTransform(tool._grabbedRb.transform);
        if (entity == null) return;

        _grabbedNetId = entity.NetId;
        ulong myId = _session.MySteamId.m_SteamID;
        _entities.SetEntityAuthority(entity.NetId, hostOwned: _session.IsHost, ownerSteamId: _session.IsHost ? 0UL : myId, broadcast: true);
        if (entity.GetAspect<RigidbodySyncAspect>()?.IsFrozen ?? false)
            _entities.SetEntityFrozen(entity.NetId, frozen: false, broadcast: true);
    }

    public void OnLocalFreeze(Rigidbody grabbedRb)
    {
        if (!_session.PeerReady || grabbedRb == null || !SandboxSpawnModule.IsSandboxScene(_session.CurrentSceneName)) return;
        var entity = _entities.FindEntityForTransform(grabbedRb.transform);
        if (entity == null) return;

        CoopLog.Info("SANDBOX", $"MoveTool froze netId={entity.NetId}; broadcasting frozen state");
        _entities.SetEntityFrozen(entity.NetId, frozen: true, broadcast: true);
        if (_grabbedNetId == entity.NetId)
        {
            _entities.SetEntityAuthority(entity.NetId, hostOwned: true, ownerSteamId: 0UL, broadcast: true);
            _grabbedNetId = -1;
        }
    }

    private void ScanSceneProps(string scene)
    {
        _scannedScene = scene;
        var allBodies = UnityEngine.Object.FindObjectsOfType<Rigidbody>(true);
        if (allBodies == null || allBodies.Length == 0) return;

        var spawnedPtrs = new HashSet<IntPtr>();
        var spawnedList = SpawnedObjectsTracker._spawnedObjects;
        if (spawnedList != null)
        {
            for (int i = 0; i < spawnedList.Count; i++)
                if (spawnedList[i] != null) spawnedPtrs.Add(spawnedList[i].Pointer);
        }

        var seenRoots = new HashSet<IntPtr>();
        var propRoots = new List<(string Path, GameObject Root)>();

        for (int i = 0; i < allBodies.Length; i++)
        {
            var rb = allBodies[i];
            if (rb == null || rb.gameObject.scene.name != scene) continue;
            if (rb.GetComponentInParent<MoveToolIgnore>() != null) continue;
            if (rb.GetComponentInParent<PlayerController>() != null) continue;
            if (rb.GetComponentInParent<BaseProjectTile>() != null) continue;

            var propRoot = ResolvePropRoot(rb.transform);
            if (propRoot == null || !seenRoots.Add(propRoot.Pointer)) continue;
            if (spawnedPtrs.Contains(propRoot.Pointer)) continue;
            if (CoopManager.Instance?.SandboxSpawn.IsTrackedSpawned(propRoot) == true) continue;
            if (propRoot.name.EndsWith("(Clone)", StringComparison.Ordinal)) continue;
            if (_entities.FindEntityForTransform(propRoot.transform) != null) continue;
            if (EnemyProfileRegistry.FindFor(propRoot) != null) continue;
            if (propRoot.GetComponentInChildren<PhysicalNavAgent>(true) != null) continue;
            if (propRoot.name.StartsWith("Coop", StringComparison.Ordinal)) continue;

            propRoots.Add((CoopSession.HierarchyPath(propRoot.transform), propRoot));
        }

        if (propRoots.Count == 0) return;
        propRoots.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.Ordinal));

        int registered = 0;
        for (int i = 0; i < propRoots.Count; i++)
        {
            int netId = ScenePropNetIdBase + i;
            if (netId > ScenePropNetIdMax) break;
            var root = propRoots[i].Root;
            _entities.RegisterEntity(netId, root, "SceneProp:" + root.name, 0, scene, hostOwned: true);
            registered++;
        }

        if (registered > 0)
            CoopLog.Info("SANDBOX", $"Registered {registered} deterministic pre-existing scene prop(s) in '{scene}'");
    }

    private static GameObject ResolvePropRoot(Transform t)
    {
        Transform highestRb = t;
        for (var cur = t.parent; cur != null; cur = cur.parent)
        {
            if (cur.GetComponent<Rigidbody>() != null)
                highestRb = cur;
        }
        // Ragdolls often have a parent container without a Rigidbody (e.g. Maria_Ragdoll -> Armature -> Hips).
        var joint = highestRb.GetComponentInChildren<Joint>(true);
        if (joint != null)
        {
            var anim = highestRb.GetComponentInParent<Animator>();
            if (anim != null && anim.transform.parent == null)
                return anim.gameObject;
        }
        return highestRb.gameObject;
    }

    private MoveTool ResolveMoveTool()
    {
        if (_moveTool != null) return _moveTool;
        if (_local.LocalPlayer == null || Time.realtimeSinceStartup < _searchAt) return null;
        _searchAt = Time.realtimeSinceStartup + 1f;
        _moveTool = _local.LocalPlayer.GetComponentInChildren<MoveTool>(true)
            ?? UnityEngine.Object.FindObjectOfType<MoveTool>();
        return _moveTool;
    }

    public void OnLateTick(float dt) { }
    public void OnSceneChanged(string oldScene, string newScene) { _moveTool = null; _grabbedNetId = -1; _scannedScene = null; }
    public void OnSessionReset() { _moveTool = null; _searchAt = 0f; _grabbedNetId = -1; _scannedScene = null; }
}
