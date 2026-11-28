using System;
using System.Collections.Generic;
using DaiCoop.Assets;
using DaiCoop.Bloodstorm;
using DaiCoop.Hub;
using DaiCoop.Networking;
using DaiCoop.Player;
using DaiCoop.Sandbox;
using DaiCoop.Sync;
using DaiCoop.Training;
using DaiCoop.UI;
using Daisen.Player;
using Steamworks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DaiCoop.Core;

public sealed class CoopManager : MonoBehaviour
{
    public static CoopManager Instance { get; private set; }

    internal AssetManager Assets { get; private set; }
    internal CoopSession Session { get; private set; }
    internal LocalPlayerTracker LocalPlayer { get; private set; }
    internal PlayerSyncModule PlayerSync { get; private set; }
    internal WeaponSyncModule WeaponSync { get; private set; }
    internal NetworkEntityRegistry Entities { get; private set; }
    internal SceneSyncModule SceneSync { get; private set; }
    internal TrainingSceneModule Training { get; private set; }
    internal BloodstormWaveModule Waves { get; private set; }
    internal BloodstormEventModule Events { get; private set; }
    internal HubSyncModule Hub { get; private set; }
    internal SandboxSpawnModule SandboxSpawn { get; private set; }
    internal MoveToolSyncModule MoveToolSync { get; private set; }

    private readonly List<ICoopModule> _modules = new();
    private PacketRouter _router;
    private SteamLobbyService _lobby;
    private NetworkMetrics _metrics;
    private PartnerNativeHud _partnerNativeHud;
    private CoopHud _hud;

    private string _lastScene = "";
    private string _cachedFreeSceneName;
    private bool _cachedFreeSceneResult;
    private float _cachedFreeSceneAt;
    private string _lastUpdateError;
    private float _lastUpdateErrorTime;
    private float _heartbeatTimer;

    public CoopManager(IntPtr ptr) : base(ptr) { }

    private void Awake()
    {
        Instance = this;
        Assets = new AssetManager();
        Assets.PreloadKnownCharacters();
        Session = new CoopSession();
        _router = new PacketRouter();
        LocalPlayer = new LocalPlayerTracker();

        _metrics = new NetworkMetrics(Session);
        PlayerSync = new PlayerSyncModule(Session, LocalPlayer, Assets);
        WeaponSync = new WeaponSyncModule(Session, LocalPlayer, () => PlayerSync.RemoteVisual);
        Entities = new NetworkEntityRegistry(
            Session,
            GetActiveEntitySyncScene,
            () => Session.BloodstormManager != null ? Session.BloodstormManager.CurrentWave : 0,
            () => LocalPlayer.LocalPlayer,
            () => LocalPlayer.LocalHealth,
            () => PlayerSync.RemoteVisual?.Root?.transform,
            () => PlayerSync.GetRemotePlayerSnapshot());
        Training = new TrainingSceneModule(Session);
        Waves = new BloodstormWaveModule(Session, Entities);
        Events = new BloodstormEventModule(Session);
        SceneSync = new SceneSyncModule(
            Session,
            LocalPlayer,
            Training,
            ResetSession,
            () => Waves.OnBothPlayersReady(),
            w => Waves.ApplyHostStartWave(w),
            BloodstormWaveModule.ReadLocalStartWave);
        Hub = new HubSyncModule(Session, Entities);
        SandboxSpawn = new SandboxSpawnModule(Session, Entities, Assets);
        MoveToolSync = new MoveToolSyncModule(Session, LocalPlayer, Entities);

        _modules.AddRange(new ICoopModule[]
        {
            _metrics, PlayerSync, WeaponSync, Entities, SceneSync,
            Training, Waves, Events, Hub, SandboxSpawn, MoveToolSync
        });

        foreach (var m in _modules) m.RegisterPackets(_router);
        _lobby = new SteamLobbyService(Session, OnPartnerJoined, ContinueSolo);
        _partnerNativeHud = new PartnerNativeHud(Session, PlayerSync, LocalPlayer, _metrics);
        _hud = new CoopHud(Session, _lobby, _metrics, _partnerNativeHud, ContinueSolo, () => PlayerSync.TestSpawnDummy());

        CoopLog.BindContext(
            () => !Session.HasPartner ? "SOLO" : (Session.IsHost ? "HOST" : "GUEST"),
            () => Session.CurrentSceneName,
            () => BuildStateSnapshot(verbose: true));
    }

    public void RegisterLocalPlayer(PlayerController player)
    {
        LocalPlayer.Register(player);
        Assets.PreloadKnownCharacters();
        if (Session.PartnerSteamId != CSteamID.Nil)
            PlayerSync.SpawnRemoteVisual();
    }

    private string GetActiveEntitySyncScene()
    {
        string scene = Session.CurrentSceneName;
        if (Session.BloodstormManager != null && Session.SessionScene != null) return Session.SessionScene;
        if (string.IsNullOrWhiteSpace(scene) || scene == "MainMenu" || scene == "SceneLoader" || scene == "TrainingSpheresMenu")
            return null;
        if (scene == "BloodstormHUB") return scene;

        float now = Time.realtimeSinceStartup;
        if (_cachedFreeSceneName == scene && now - _cachedFreeSceneAt < 1f)
            return _cachedFreeSceneResult ? scene : null;
        _cachedFreeSceneName = scene;
        _cachedFreeSceneAt = now;
        _cachedFreeSceneResult = TrainingSceneModule.IsTrainingLevel(scene) || SandboxSpawnModule.IsSandboxScene(scene);
        return _cachedFreeSceneResult ? scene : null;
    }

    private void Update()
    {
        try
        {
            string scene = SceneManager.GetActiveScene().name;
            if (scene != _lastScene)
            {
                string prev = _lastScene;
                _lastScene = scene;
                Session.CurrentSceneName = scene;
                CoopLog.Info("SCENE", $"Scene changed: '{(string.IsNullOrEmpty(prev) ? "<init>" : prev)}' -> '{scene}' (sessionScene='{Session.SessionScene ?? "none"}')");
                Assets.PreloadKnownCharacters();
                foreach (var m in _modules) m.OnSceneChanged(prev, scene);
                _lobby.UpdateHostScene(scene);
            }
            else
            {
                Session.CurrentSceneName = scene;
            }

            HandleHotkeys();
            PlayerSync.TrackLocalActions();
            _hud.Tick(PlayerSync.PendingRemoteDeath, PlayerSync.PartnerDeathAt, PlayerSync.PartnerHealth, PlayerSync.PartnerDead);
            PlayerSync.UpdateDummyMirror();
            if (PlayerSync.IsDummyActive) WeaponSync.PollLocalOverheat();

            if (_lobby.EnsureInitialized())
            {
                if (Session.HasPartner)
                {
                    _lobby.RefreshHostId();
                    PollPeerPackets();
                    _lobby.CheckTimeout();
                    foreach (var m in _modules) m.OnTick(Time.deltaTime);

                    _heartbeatTimer += Time.unscaledDeltaTime;
                    if (_heartbeatTimer >= 15f)
                    {
                        _heartbeatTimer = 0f;
                        CoopLog.Info("SYNC", BuildStateSnapshot(verbose: false));
                    }
                }
                if (Session.MatchAborted && scene == "BloodstormHUB")
                    Session.MatchAborted = false;
            }
        }
        catch (Exception ex)
        {
            string key = ex.GetType().FullName + ":" + ex.Message;
            if (key != _lastUpdateError || Time.realtimeSinceStartup - _lastUpdateErrorTime >= 10f)
            {
                _lastUpdateError = key;
                _lastUpdateErrorTime = Time.realtimeSinceStartup;
                CoopLog.Error("CRASH", $"Update error: {ex}");
            }
        }
    }

    private void LateUpdate()
    {
        try
        {
            float dt = Time.deltaTime;
            foreach (var m in _modules) m.OnLateTick(dt);
        }
        catch (Exception ex) { CoopLog.Exception("CRASH", "LateUpdate", ex); }
    }

    private void HandleHotkeys()
    {
        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (kb == null) return;

        if (kb[UnityEngine.InputSystem.Key.F10].wasPressedThisFrame)
        {
            _hud.ToggleMenu();
            CoopLog.Info("PLAYER", $"Hotkey F10: Menu {(_hud.MenuOpen ? "OPEN" : "CLOSE")}");
        }
        if (kb[UnityEngine.InputSystem.Key.F9].wasPressedThisFrame)
        {
            CoopLog.Info("PLAYER", "Hotkey F9: Manual diagnostic dump");
            CoopLog.DumpBreadcrumbs("Manual F9", 50);
        }
        if (kb[UnityEngine.InputSystem.Key.F1].wasPressedThisFrame)
        {
            CoopLog.Info("PLAYER", "Hotkey F1: CreateLobby");
            _lobby.CreateLobby();
        }
        if (kb[UnityEngine.InputSystem.Key.F2].wasPressedThisFrame)
        {
            CoopLog.Info("PLAYER", "Hotkey F2: FindLobby");
            _lobby.FindLobby();
        }
        if (kb[UnityEngine.InputSystem.Key.F3].wasPressedThisFrame)
        {
            CoopLog.Info("PLAYER", "Hotkey F3: LeaveLobby");
            ContinueSolo("Вийшли з лобі");
        }
        if (kb[UnityEngine.InputSystem.Key.F4].wasPressedThisFrame)
        {
            CoopLog.Info("PLAYER", "Hotkey F4: TestSpawnDummy");
            PlayerSync.TestSpawnDummy();
        }
        if (kb[UnityEngine.InputSystem.Key.F5].wasPressedThisFrame)
        {
            string clip = Win32Clipboard.SafeGetText().Trim();
            CoopLog.Info("PLAYER", $"Hotkey F5: JoinLobbyFromClipboard ('{clip}')");
            if (ulong.TryParse(clip, out ulong lobbyRawId) && lobbyRawId > 0)
                _lobby.JoinLobbyById(lobbyRawId);
            else
                Session.StatusText = "У буфері немає ID лобі!";
        }
    }

    private string BuildStateSnapshot(bool verbose)
    {
        int wave = Session.BloodstormManager != null ? Session.BloodstormManager.CurrentWave : 0;
        int aliveEnemies = Session.BloodstormManager != null ? Session.BloodstormManager.CurrentAliveEnemiesCount : -1;
        int pendingSpawns = Session.BloodstormManager != null ? Session.BloodstormManager._pendingSpawns : 0;
        string header = $"Scene={Session.CurrentSceneName} sessionScene={Session.SessionScene ?? "none"} localReady={Session.LocalSceneLoaded} remoteReady={Session.RemoteSceneLoaded} peerReady={Session.PeerReady} timeScale={Time.timeScale:0.00} RTT={_metrics.RttMilliseconds:0}ms";
        string net = $"Net: sent={CoopTransport.PacketsSent} recv={CoopTransport.PacketsReceived} drop={CoopTransport.DroppedPackets} fail={CoopTransport.SendFailures}";
        string waveInfo = Session.BloodstormManager != null ? $" | Wave={wave} alive={aliveEnemies} pending={pendingSpawns} spawning={Session.BloodstormManager._isSpawning}" : "";

        if (!verbose)
            return $"{header}{waveInfo} | {net} | {Entities.FormatDiagnostics(false)}";

        var sb = new System.Text.StringBuilder(1024);
        sb.AppendLine(header + waveInfo);
        sb.AppendLine($"Lobby={Session.CurrentLobby.m_SteamID} Host={Session.HostSteamId.m_SteamID} Partner={Session.PartnerName} ({Session.PartnerSteamId.m_SteamID})");
        sb.AppendLine(net);
        sb.AppendLine(PlayerSync.FormatDiagnostics());
        sb.AppendLine(Entities.FormatDiagnostics(true));
        return sb.ToString().TrimEnd();
    }

    private void OnPartnerJoined()
    {
        ResetSession();
        _lobby.RefreshHostId();
        Session.PartnerName = SteamFriends.GetFriendPersonaName(Session.PartnerSteamId);
        Session.StatusText = $"Граєте з {Session.PartnerName}";
        Plugin.Log.LogInfo($"[COOP] Напарник у лобі: {Session.PartnerName} ({Session.PartnerSteamId.m_SteamID})");
        PlayerSync.SpawnRemoteVisual();
        Session.SendPeer(CoopMessage.Hello, true);
    }

    private void ContinueSolo(string reason)
    {
        bool inRun = Session.SessionScene != null && Session.CurrentSceneName == Session.SessionScene && Session.LocalSceneLoaded;
        var manager = Session.BloodstormManager;
        bool retryWave = inRun && Waves.ShouldRetryHeldWave(manager);

        Session.IsConnecting = false;
        CoopTransport.Close(Session.PartnerSteamId);
        if (Session.HasLobby) SteamMatchmaking.LeaveLobby(Session.CurrentLobby);
        Session.CurrentLobby = CSteamID.Nil;
        Session.PartnerSteamId = CSteamID.Nil;
        Session.HostSteamId = CSteamID.Nil;
        ResetSession();
        Session.MatchAborted = false;
        Session.PartnerName = "";
        PlayerSync.DestroyRemoteVisual();
        Session.StatusText = inRun ? $"{reason} — продовжуєте самостійно" : "Офлайн (F1 - Створити, F2 - Знайти)";

        if (retryWave)
        {
            try { manager.StartNextWave(); }
            catch (Exception ex) { Plugin.Log.LogError($"[COOP SOLO] Could not resume held wave: {ex}"); }
        }
    }

    private void ResetSession()
    {
        Session.Reset();
        CoopTransport.ResetStats();
        _heartbeatTimer = 0f;
        _cachedFreeSceneName = null;
        _cachedFreeSceneResult = false;
        _cachedFreeSceneAt = 0f;
        _partnerNativeHud?.ResetState();
        foreach (var m in _modules) m.OnSessionReset();
    }

    private void PollPeerPackets()
    {
        try
        {
            int processed = 0;
            for (; processed < 64 && CoopTransport.TryRead(Session.PartnerSteamId, Session.CurrentLobby, out var type, out uint seq, out var reader); processed++)
            {
                using (reader)
                {
                    Session.LastPeerPacketTime = Time.realtimeSinceStartup;
                    if (type == CoopMessage.Hello)
                    {
                        if (!Session.PeerReady)
                        {
                            Session.PeerReady = true;
                            if (PlayerSync.RemoteVisual == null && LocalPlayer.LocalPlayer != null)
                                PlayerSync.SpawnRemoteVisual();
                            Session.SendPeer(CoopMessage.Hello, true);
                            Session.StatusText = $"P2P з {Session.PartnerName} готовий";
                            CoopLog.Info("SESSION", $"P2P connected to {Session.PartnerName} ({Session.PartnerSteamId.m_SteamID}), protocol v{CoopTransport.Version}");
                            if (Session.IsHost) SceneSync.SendHostCurrentScene();
                        }
                        continue;
                    }
                    if (!Session.PeerReady) continue;
                    try { _router.Dispatch(type, seq, reader); }
                    catch (Exception ex) { CoopLog.Exception("NET", $"Dispatch {type} seq={seq}", ex); }
                }
            }
            if (processed >= 64)
                CoopLog.ThrottledWarn("NET", "poll_cap_64", 2f, "PollPeerPackets hit 64 packets/frame cap (queue backlog)");
        }
        catch (Exception ex) { CoopLog.Exception("NET", "PollPeerPackets", ex); }
    }
}
