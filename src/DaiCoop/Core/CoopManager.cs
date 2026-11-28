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
    private Win32Input _input;
    private CoopHud _hud;

    private string _lastScene = "";
    private string _cachedFreeSceneName;
    private bool _cachedFreeSceneResult;
    private float _cachedFreeSceneAt;
    private string _lastUpdateError;
    private float _lastUpdateErrorTime;

    public CoopManager(IntPtr ptr) : base(ptr) { }

    private void Awake()
    {
        Instance = this;
        Assets = new AssetManager();
        Assets.PreloadKnownCharacters();
        Session = new CoopSession();
        _router = new PacketRouter();
        _input = new Win32Input();
        _hud = new CoopHud(Session);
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
                Assets.PreloadKnownCharacters();
                foreach (var m in _modules) m.OnSceneChanged(prev, scene);
                _lobby.UpdateHostScene(scene);
            }
            else
            {
                Session.CurrentSceneName = scene;
            }

            HandleHotkeys();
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
                Plugin.Log.LogError($"[COOP Update Error] {ex}");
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
        catch (Exception ex) { Plugin.Log.LogError($"[COOP LateUpdate Error] {ex.Message}"); }
    }

    private void OnGUI()
    {
        _hud.Draw(PlayerSync.PendingRemoteDeath, PlayerSync.PartnerDeathAt, PlayerSync.PartnerHealth, PlayerSync.PartnerDead);
    }

    private void HandleHotkeys()
    {
        if (_input.IsKeyJustPressed(Win32Input.VK_F10)) _hud.ShowHud = !_hud.ShowHud;
        if (_input.IsKeyJustPressed(Win32Input.VK_F1)) _lobby.CreateLobby();
        if (_input.IsKeyJustPressed(Win32Input.VK_F2)) _lobby.FindLobby();
        if (_input.IsKeyJustPressed(Win32Input.VK_F3)) ContinueSolo("Вийшли з лобі");
        if (_input.IsKeyJustPressed(Win32Input.VK_F4)) PlayerSync.TestSpawnDummy();
        if (_input.IsKeyJustPressed(Win32Input.VK_F5))
        {
            string clip = Win32Input.SafeGetClipboardText().Trim();
            if (ulong.TryParse(clip, out ulong lobbyRawId) && lobbyRawId > 0)
                _lobby.JoinLobbyById(lobbyRawId);
            else
                Session.StatusText = "У буфері немає ID лобі!";
        }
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
        _cachedFreeSceneName = null;
        _cachedFreeSceneResult = false;
        _cachedFreeSceneAt = 0f;
        foreach (var m in _modules) m.OnSessionReset();
    }

    private void PollPeerPackets()
    {
        try
        {
            for (int i = 0; i < 64 && CoopTransport.TryRead(Session.PartnerSteamId, Session.CurrentLobby, out var type, out uint seq, out var reader); i++)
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
                            Plugin.Log.LogInfo($"[COOP P2P] Connected to {Session.PartnerSteamId.m_SteamID}, protocol {CoopTransport.Version}");
                            if (Session.IsHost) SceneSync.SendHostCurrentScene();
                        }
                        continue;
                    }
                    if (!Session.PeerReady) continue;
                    try { _router.Dispatch(type, seq, reader); }
                    catch (Exception ex) { Plugin.Log.LogWarning($"[COOP P2P] Invalid {type}: {ex.Message}"); }
                }
            }
        }
        catch (Exception ex) { Plugin.Log.LogError($"[COOP P2P] Receive: {ex.Message}"); }
    }
}
