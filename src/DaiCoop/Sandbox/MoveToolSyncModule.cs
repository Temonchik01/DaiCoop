using DaiCoop.Core;
using DaiCoop.Networking;
using DaiCoop.Player;
using DaiCoop.Sync;
using Daisen.Level.MoveTool;
using UnityEngine;

namespace DaiCoop.Sandbox;

// Syncs MoveTool simply by transferring EntityAuthority of the grabbed NetworkEntity
// to the grabbing peer, and returning authority to the Host on release.
internal sealed class MoveToolSyncModule : ICoopModule
{
    private readonly CoopSession _session;
    private readonly LocalPlayerTracker _local;
    private readonly NetworkEntityRegistry _entities;

    private MoveTool _moveTool;
    private float _searchAt;
    private int _grabbedNetId = -1;

    public MoveToolSyncModule(CoopSession session, LocalPlayerTracker local, NetworkEntityRegistry entities)
    {
        _session = session;
        _local = local;
        _entities = entities;
    }

    public void RegisterPackets(PacketRouter router) { }

    public void OnTick(float dt)
    {
        if (!_session.PeerReady || !SandboxSpawnModule.IsSandboxScene(_session.CurrentSceneName)) return;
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
            _entities.SetEntityAuthority(_grabbedNetId, hostOwned: true, broadcast: true);
            _grabbedNetId = -1;
        }

        if (currentId >= 0 && currentId != _grabbedNetId)
        {
            _grabbedNetId = currentId;
            CoopLog.Info("SANDBOX", $"MoveTool grabbed netId={_grabbedNetId}; claiming authority (hostOwned={_session.IsHost})");
            _entities.SetEntityAuthority(_grabbedNetId, hostOwned: _session.IsHost, broadcast: true);
        }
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
    public void OnSceneChanged(string oldScene, string newScene) { _moveTool = null; _grabbedNetId = -1; }
    public void OnSessionReset() { _moveTool = null; _searchAt = 0f; _grabbedNetId = -1; }
}
