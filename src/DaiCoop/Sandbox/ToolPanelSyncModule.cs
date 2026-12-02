using System.IO;
using DaiCoop.Core;
using DaiCoop.Networking;
using DaiCoop.Player;
using Daisen.Managers;
using Daisen.ToolPanel.Core;
using Daisen.ToolPanel.Settings;
using Steamworks;
using UnityEngine;

namespace DaiCoop.Sandbox;

internal enum ToolPanelActionKind : byte
{
    SetTimeScale = 1,
    SetAIActive = 2,
    SetAIMovementBlocked = 3,
    KillAllEnemies = 4,
    KillAllSpawnedObjects = 5,
    RebuildNavMesh = 6,
    RequestSync = 7
}

// Allows guests to open ToolPanel (SpawnMenu + personal toggles) while hiding and blocking
// host-only world-level modules, and broadcasts host world actions to all peers.
internal sealed class ToolPanelSyncModule : ICoopModule
{
    private readonly CoopSession _session;
    private readonly LocalPlayerTracker _local;
    private readonly BuilderSyncModule _builder;

    private bool _applyingRemote;
    private string _syncedGuestScene;
    private bool _hidGuestModules;

    private bool _hasCustomTimeScale;
    private float _currentTimeScale = 1f;
    private bool _hasCustomAI;
    private bool _aiActive = true;
    private bool _hasCustomAIMovement;
    private bool _aiMovementBlocked;

    public ToolPanelSyncModule(CoopSession session, LocalPlayerTracker local, BuilderSyncModule builder)
    {
        _session = session;
        _local = local;
        _builder = builder;
    }

    public void RegisterPackets(PacketRouter router)
    {
        router.Register(CoopMessage.ToolPanelAction, (sender, _, r) => HandleAction(sender, r));
    }

    public void ApplyPanelPermissions(ToolPanelManager manager, bool panelActive)
    {
        if (manager == null || !panelActive) return;
        bool restrictGuest = _session.HasPartner && !_session.IsHost && SandboxSpawnModule.IsSandboxScene(_session.CurrentSceneName);
        if (!restrictGuest && !_hidGuestModules) return;

        bool visible = !restrictGuest;
        SetModuleVisible<TimeScaleModule>(manager, visible);
        SetModuleVisible<AIToggleModule>(manager, visible);
        SetModuleVisible<BlockAIMovementModule>(manager, visible);
        SetModuleVisible<KillEnemiesModule>(manager, visible);
        SetModuleVisible<KillSpawnedObjectsModule>(manager, visible);
        SetModuleVisible<RebuildNavMeshModule>(manager, visible);
        _hidGuestModules = restrictGuest;
    }

    private static void SetModuleVisible<T>(ToolPanelManager manager, bool visible) where T : Component
    {
        var comps = manager.GetComponentsInChildren<T>(true);
        if (comps == null) return;
        for (int i = 0; i < comps.Length; i++)
        {
            var c = comps[i];
            if (c != null && c.gameObject != manager.gameObject && c.gameObject.activeSelf != visible)
                c.gameObject.SetActive(visible);
        }
    }

    public bool AllowLocalWorldAction()
    {
        if (_applyingRemote) return true;
        if (!_session.HasPartner || _session.IsHost) return true;
        if (!SandboxSpawnModule.IsSandboxScene(_session.CurrentSceneName)) return true;

        CoopLog.ThrottledInfo("SANDBOX", "toolpanel_world_blocked", 2f, "Blocked guest from executing host-only ToolPanel world action");
        return false;
    }

    public void OnHostTimeScaleChanged(float scale)
    {
        if (_applyingRemote || !_session.PeerReady || !_session.IsHost) return;
        if (!SandboxSpawnModule.IsSandboxScene(_session.CurrentSceneName) || !float.IsFinite(scale)) return;

        float clamped = Mathf.Clamp(scale, 0.05f, 10f);
        if (Mathf.Abs(_currentTimeScale - clamped) < 0.005f) return;

        _hasCustomTimeScale = true;
        _currentTimeScale = clamped;
        BroadcastAction(ToolPanelActionKind.SetTimeScale, w => w.Write(_currentTimeScale));
    }

    public void OnHostAIActiveChanged(bool isActive)
    {
        if (_applyingRemote || !_session.PeerReady || !_session.IsHost) return;
        if (!SandboxSpawnModule.IsSandboxScene(_session.CurrentSceneName)) return;
        if (_aiActive == isActive) return;

        _hasCustomAI = true;
        _aiActive = isActive;
        BroadcastAction(ToolPanelActionKind.SetAIActive, w => w.Write(isActive));
        CoopLog.Info("SANDBOX", $"Host set AI active={isActive}");
    }

    public void OnHostAIMovementBlockedChanged(bool isBlocked)
    {
        if (_applyingRemote || !_session.PeerReady || !_session.IsHost) return;
        if (!SandboxSpawnModule.IsSandboxScene(_session.CurrentSceneName)) return;
        if (_aiMovementBlocked == isBlocked) return;

        _hasCustomAIMovement = true;
        _aiMovementBlocked = isBlocked;
        BroadcastAction(ToolPanelActionKind.SetAIMovementBlocked, w => w.Write(isBlocked));
        CoopLog.Info("SANDBOX", $"Host set AI movementBlocked={isBlocked}");
    }

    public void OnHostKillAllEnemies()
    {
        if (_applyingRemote || !_session.PeerReady || !_session.IsHost) return;
        if (!SandboxSpawnModule.IsSandboxScene(_session.CurrentSceneName)) return;

        BroadcastAction(ToolPanelActionKind.KillAllEnemies);
        CoopLog.Info("SANDBOX", "Host triggered KillAllEnemies");
    }

    public void OnHostKillAllSpawnedObjects()
    {
        if (_applyingRemote || !_session.PeerReady || !_session.IsHost) return;
        if (!SandboxSpawnModule.IsSandboxScene(_session.CurrentSceneName)) return;

        _builder.ClearTrackedBlocks();
        CoopManager.Instance?.SandboxSpawn.ClearSpawnedRecords();
        BroadcastAction(ToolPanelActionKind.KillAllSpawnedObjects);
        CoopLog.Info("SANDBOX", "Host triggered KillAllSpawnedObjects");
    }

    public void OnHostRebuildNavMesh()
    {
        if (_applyingRemote || !_session.PeerReady || !_session.IsHost) return;
        if (!SandboxSpawnModule.IsSandboxScene(_session.CurrentSceneName)) return;

        BroadcastAction(ToolPanelActionKind.RebuildNavMesh);
        CoopLog.Info("SANDBOX", "Host triggered RebuildNavMesh");
    }

    public void SendWorldStateToPeer(PeerState peer)
    {
        if (!_session.IsHost || peer == null || !SandboxSpawnModule.IsSandboxScene(_session.CurrentSceneName)) return;
        string scene = _session.CurrentSceneName;

        if (_hasCustomTimeScale)
            _session.SendToPeer(peer, CoopMessage.ToolPanelAction, true, w => { w.Write(scene); w.Write((byte)ToolPanelActionKind.SetTimeScale); w.Write(_currentTimeScale); });
        if (_hasCustomAI)
            _session.SendToPeer(peer, CoopMessage.ToolPanelAction, true, w => { w.Write(scene); w.Write((byte)ToolPanelActionKind.SetAIActive); w.Write(_aiActive); });
        if (_hasCustomAIMovement)
            _session.SendToPeer(peer, CoopMessage.ToolPanelAction, true, w => { w.Write(scene); w.Write((byte)ToolPanelActionKind.SetAIMovementBlocked); w.Write(_aiMovementBlocked); });
    }

    private void BroadcastAction(ToolPanelActionKind kind, System.Action<BinaryWriter> extra = null)
    {
        string scene = _session.CurrentSceneName;
        _session.SendPeer(CoopMessage.ToolPanelAction, true, w =>
        {
            w.Write(scene);
            w.Write((byte)kind);
            extra?.Invoke(w);
        });
    }

    private void HandleAction(CSteamID sender, BinaryReader reader)
    {
        string scene = reader.ReadString();
        var kind = (ToolPanelActionKind)reader.ReadByte();
        if (scene != _session.CurrentSceneName || !SandboxSpawnModule.IsSandboxScene(scene)) return;

        if (kind == ToolPanelActionKind.RequestSync)
        {
            if (_session.IsHost)
                SendWorldStateToPeer(_session.GetPeer(sender));
            return;
        }

        if (_session.IsHost || sender != _session.HostSteamId) return;

        _applyingRemote = true;
        try
        {
            switch (kind)
            {
                case ToolPanelActionKind.SetTimeScale:
                    float scale = reader.ReadSingle();
                    if (!float.IsFinite(scale)) return;
                    scale = Mathf.Clamp(scale, 0.05f, 10f);
                    var tsMod = UnityEngine.Object.FindObjectOfType<TimeScaleModule>(true);
                    if (tsMod != null) tsMod.SetTimeScale(scale);
                    else if (TimeManager.Instance != null) TimeManager.Instance.SetTime(scale);
                    else Time.timeScale = scale;
                    CoopLog.Info("SANDBOX", $"Applied host TimeScale={scale:0.00}");
                    break;

                case ToolPanelActionKind.SetAIActive:
                    bool aiActive = reader.ReadBoolean();
                    var aiMod = UnityEngine.Object.FindObjectOfType<AIToggleModule>(true);
                    if (aiMod != null) aiMod.SetAIActive(aiActive);
                    CoopLog.Info("SANDBOX", $"Applied host AIActive={aiActive}");
                    break;

                case ToolPanelActionKind.SetAIMovementBlocked:
                    bool blocked = reader.ReadBoolean();
                    var moveMod = UnityEngine.Object.FindObjectOfType<BlockAIMovementModule>(true);
                    if (moveMod != null) moveMod.SetMovementBlocked(blocked);
                    CoopLog.Info("SANDBOX", $"Applied host AIMovementBlocked={blocked}");
                    break;

                case ToolPanelActionKind.KillAllEnemies:
                    var killEnemies = UnityEngine.Object.FindObjectOfType<KillEnemiesModule>(true);
                    if (killEnemies != null) killEnemies.KillAllEnemies();
                    CoopLog.Info("SANDBOX", "Applied host KillAllEnemies");
                    break;

                case ToolPanelActionKind.KillAllSpawnedObjects:
                    _builder.ClearTrackedBlocks();
                    CoopManager.Instance?.SandboxSpawn.ClearSpawnedRecords();
                    var killSpawned = UnityEngine.Object.FindObjectOfType<KillSpawnedObjectsModule>(true);
                    if (killSpawned != null) killSpawned.KillAllSpawnedObjects();
                    CoopLog.Info("SANDBOX", "Applied host KillAllSpawnedObjects");
                    break;

                case ToolPanelActionKind.RebuildNavMesh:
                    var navMod = UnityEngine.Object.FindObjectOfType<RebuildNavMeshModule>(true);
                    if (navMod != null) navMod.RebuildNavMesh();
                    CoopLog.Info("SANDBOX", "Applied host RebuildNavMesh");
                    break;
            }
        }
        finally
        {
            _applyingRemote = false;
        }
    }

    public void OnTick(float dt)
    {
        if (!_session.IsHost && _session.PeerReady && _local.LocalPlayer != null
            && SandboxSpawnModule.IsSandboxScene(_session.CurrentSceneName) && _session.BloodstormManager == null
            && _syncedGuestScene != _session.CurrentSceneName)
        {
            _syncedGuestScene = _session.CurrentSceneName;
            _session.SendToHost(CoopMessage.ToolPanelAction, true, w =>
            {
                w.Write(_syncedGuestScene);
                w.Write((byte)ToolPanelActionKind.RequestSync);
            });
        }
    }

    public void OnLateTick(float dt) { }

    public void OnSceneChanged(string oldScene, string newScene)
    {
        ResetWorldState();
    }

    public void OnSessionReset()
    {
        ResetWorldState();
    }

    private void ResetWorldState()
    {
        _syncedGuestScene = null;
        _hidGuestModules = false;
        _hasCustomTimeScale = false;
        _currentTimeScale = 1f;
        _hasCustomAI = false;
        _aiActive = true;
        _hasCustomAIMovement = false;
        _aiMovementBlocked = false;
    }
}
