using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using Daisen.Player;
using Daisen.Weapon;
using Daisen.Services;
using Daisen.UI;
using Daisen.Level;
using Daisen.Level.MoveTool;
using Daisen.Enemy;
using Daisen.AI;
using Daisen.Service;
using Daisen.DialogueSystem;
using Daisen.NPC;
using Daisen.ToolPanel.Core;
using Daisen.ToolPanel.SpawnMenu.Data;
using Daisen.ToolPanel.SpawnMenu.UI;
using CarletEcosystem.CarletOS;
using CarletEcosystem.CarletOS.Core;
using HonamiAnimationSystem.Runtime.Core;
using Steamworks;
using UnityEngine;
using UnityEngine.SceneManagement;
using Il2CppInterop.Runtime;
namespace DaiCoop;

[BepInPlugin("inter360.daisen.coop", "Daisen Coop", Version)]
public class Plugin : BasePlugin
{
    internal const string Version = "0.16.1";
    internal static new ManualLogSource Log;

    public override void Load()
    {
        Log = base.Log;
        Log.LogInfo($"DaiCoop v{Version} завантажено! (F1: Створити, F2: Знайти, F3: Вийти, F4: Тест, F5: Вхід з буфера, F10: HUD)");

        ClassInjector.RegisterTypeInIl2Cpp<CoopManager>();
        ClassInjector.RegisterTypeInIl2Cpp<TracerFade>();

        var go = new GameObject("DaiCoop_Manager");
        UnityEngine.Object.DontDestroyOnLoad(go);
        go.hideFlags = HideFlags.HideAndDontSave;
        go.AddComponent<CoopManager>();

        var harmony = new Harmony("inter360.dai.coop");
        harmony.PatchAll();
    }
}

[HarmonyPatch(typeof(PlayerController), nameof(PlayerController.Awake))]
public static class PlayerAwakePatch
{
    public static void Postfix(PlayerController __instance)
    {
        CoopManager.Instance?.RegisterLocalPlayer(__instance);
    }
}

[HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth.OnDie))]
public static class CoopPlayerDeathPatch
{
    public static void Postfix(PlayerHealth __instance)
    {
        CoopManager.Instance?.OnLocalPlayerDeath(__instance);
    }
}

[HarmonyPatch(typeof(BaseWeapon), nameof(BaseWeapon.ExecuteSingleShot))]
public static class WeaponShootPatch
{
    public static void Prefix(BaseWeapon __instance)
    {
        try { CoopManager.Instance?.CaptureLocalWeaponAim(__instance); }
        catch { }
    }

    public static void Postfix(BaseWeapon __instance)
    {
        try
        {
            CoopManager.Instance?.OnLocalWeaponShoot(__instance);
        }
        catch { }
    }
}

[HarmonyPatch(typeof(Health), nameof(Health.ApplyDamage))]
public static class CoopEnemyActualHitPatch
{
    public static void Prefix(Health __instance, int value, GameObject damagedBy,
        Vector3 hitPoint, Vector3 hitNormal, bool hasHitData, out int __state)
    {
        __state = -1;
        try { CoopManager.Instance?.OnGuestActualEnemyHit(__instance, value, damagedBy, hitPoint, hitNormal, hasHitData); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP HIT] Capture: {ex.Message}"); }
        try { __state = CoopManager.Instance?.CaptureLocalHealthBefore(__instance) ?? -1; }
        catch { }
    }

    public static void Postfix(Health __instance, int value, GameObject damagedBy, int __state)
    {
        try { CoopManager.Instance?.OnLocalPlayerDamage(__instance, value, damagedBy, __state); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP DAMAGE] Inspect: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(CorpseAnimation), nameof(CorpseAnimation.LateUpdate))]
public static class CoopCorpseAnimationPatch
{
    public static void Postfix(CorpseAnimation __instance)
    {
        try { CoopManager.Instance?.OnGuestAnimationLateUpdate(__instance); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP ANIM] Corpse: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(InfantrymanAnimation), nameof(InfantrymanAnimation.LateUpdate))]
public static class CoopInfantryAnimationPatch
{
    public static void Postfix(InfantrymanAnimation __instance)
    {
        try { CoopManager.Instance?.OnGuestAnimationLateUpdate(__instance); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP ANIM] Infantryman: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(HumanMannequinAnimation), nameof(HumanMannequinAnimation.LateUpdate))]
public static class CoopMannequinAnimationPatch
{
    public static void Postfix(HumanMannequinAnimation __instance)
    {
        try { CoopManager.Instance?.OnGuestAnimationLateUpdate(__instance); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP ANIM] Mannequin: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(RaycastShoot), nameof(RaycastShoot.UseRaycast))]
public static class CoopEnemyRaycastPatch
{
    public static void Postfix(RaycastShoot __instance)
    {
        try { CoopManager.Instance?.OnHostRaycast(__instance); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP PROJECTILE] Send raycast: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(BaseProjectTile), nameof(BaseProjectTile.OnLaunch))]
public static class CoopProjectileLaunchPatch
{
    public static void Postfix(BaseProjectTile __instance)
    {
        try { CoopManager.Instance?.OnHostProjectileLaunched(__instance); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP PROJECTILE] Launch capture: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(ProjectileShoot), nameof(ProjectileShoot.PrepareProjectile))]
public static class CoopProjectilePreparePatch
{
    public static void Postfix(ProjectileShoot __instance, GameObject projectileObj, ObjectPool pool)
    {
        try { CoopManager.Instance?.OnProjectilePrepared(__instance, projectileObj, pool); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP PROJECTILE] Prepare capture: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(AreaRaycastShoot), nameof(AreaRaycastShoot.UseAreaAttack))]
public static class CoopCorpseAreaAttackPatch
{
    public static void Postfix(AreaRaycastShoot __instance)
    {
        try { CoopManager.Instance?.OnHostAreaAttack(__instance); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP PROJECTILE] Send area: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(CorpsePunchState), nameof(CorpsePunchState.Enter))]
public static class CoopCorpseSwingPatch
{
    public static void Postfix(CorpsePunchState __instance)
    {
        try { CoopManager.Instance?.OnHostMeleeStateEntered(__instance.Owner); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP ATTACK] Corpse swing: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(InfantrymanPunchState), nameof(InfantrymanPunchState.Enter))]
public static class CoopInfantrySwingPatch
{
    public static void Postfix(InfantrymanPunchState __instance)
    {
        try { CoopManager.Instance?.OnHostMeleeStateEntered(__instance.Owner); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP ATTACK] Infantryman swing: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(LoadSceneUI), nameof(LoadSceneUI.LoadSceneData))]
public static class CoopSceneLoadPatch
{
    public static bool Prefix(LoadSceneUI __instance)
    {
        string scene = __instance.sceneLoadData?.SceneName;
        Plugin.Log.LogInfo($"[COOP TRACE] LoadSceneData: {scene ?? "<null>"}");
        return true;
    }
}

[HarmonyPatch(typeof(LoadSceneUI), nameof(LoadSceneUI.LoadSceneByString))]
public static class CoopSceneLoadByNamePatch
{
    public static bool Prefix(LoadSceneUI __instance, string sceneName)
    {
        Plugin.Log.LogInfo($"[COOP TRACE] LoadSceneByString: {sceneName ?? "<null>"}");
        return CoopManager.Instance?.OnSceneLoaderRequested(sceneName) ?? true;
    }

    public static void Postfix(string sceneName)
    {
        Plugin.Log.LogInfo($"[COOP TRACE] LoadSceneByString postfix: {sceneName ?? "<null>"}");
    }
}

[HarmonyPatch(typeof(BloodstormArenaUI), nameof(BloodstormArenaUI.SetScene), new[] { typeof(SceneLoadData) })]
public static class CoopArenaSelectionPatch
{
    public static void Postfix(SceneLoadData scene)
    {
        Plugin.Log.LogInfo($"[COOP TRACE] Bloodstorm arena selected: {scene?.SceneName ?? "<null>"}");
    }
}

[HarmonyPatch(typeof(BaseInteractDetect), nameof(BaseInteractDetect.OnInteract))]
public static class CoopHubComputerInteractPatch
{
    public static bool Prefix(BaseInteractDetect __instance)
    {
        try { return CoopManager.Instance?.CanUseHubComputer(__instance) ?? true; }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[COOP HUB] Computer access check: {ex.Message}");
            return true;
        }
    }
}

[HarmonyPatch(typeof(BasicSceneLoader), nameof(BasicSceneLoader.StartScene))]
public static class CoopStartSceneTracePatch
{
    public static bool Prefix(BasicSceneLoader __instance)
    {
        Plugin.Log.LogInfo($"[COOP TRACE] StartScene: {SceneLoading.sceneToLoad ?? "<null>"}");
        return CoopManager.Instance?.MayStartScene(__instance) ?? true;
    }
}

[HarmonyPatch(typeof(BloodstormManager), nameof(BloodstormManager.StartNextWave))]
public static class CoopWaveStartPatch
{
    public static bool Prefix(BloodstormManager __instance)
    {
        bool allowed = CoopManager.Instance?.MayStartWave(__instance) ?? true;
        if (allowed)
            Plugin.Log.LogInfo($"[COOP TRACE] StartNextWave: {SceneManager.GetActiveScene().name}, wave={__instance.CurrentWave}");
        return allowed;
    }
}

[HarmonyPatch(typeof(BloodstormManager), nameof(BloodstormManager.Awake))]
public static class CoopWaveSeedPatch
{
    public static void Prefix(BloodstormManager __instance)
    {
        CoopManager.Instance?.ConfigureBloodstormSeed(__instance);
    }
}

[HarmonyPatch(typeof(BloodstormManager), nameof(BloodstormManager.GetEnemyTargetForWave))]
public static class CoopEnemyTargetPatch
{
    public static void Postfix(BloodstormManager __instance, int wave, ref int __result)
    {
        CoopManager.Instance?.OverrideEnemyTarget(__instance, wave, ref __result);
    }
}

[HarmonyPatch(typeof(BloodstormEventManager), nameof(BloodstormEventManager.ActivateScheduledEvent))]
public static class CoopEventStartPatch
{
    public static bool Prefix(BloodstormEventManager __instance)
    {
        return CoopManager.Instance?.MayActivateEvent(__instance) ?? true;
    }
}

[HarmonyPatch(typeof(BloodstormEventManager), nameof(BloodstormEventManager.StopCurrentEvent))]
public static class CoopEventStopPatch
{
    public static bool Prefix(BloodstormEventManager __instance)
    {
        return CoopManager.Instance?.MayStopEvent(__instance) ?? true;
    }
}

[HarmonyPatch(typeof(SpawnItemButton), nameof(SpawnItemButton.OnItemClicked))]
public static class CoopSandboxSpawnPatch
{
    public static void Prefix(out int __state)
    {
        __state = SpawnedObjectsTracker._spawnedObjects != null ? SpawnedObjectsTracker._spawnedObjects.Count : 0;
    }

    public static void Postfix(SpawnItemButton __instance, int __state)
    {
        try { CoopManager.Instance?.OnSandboxItemSpawned(__instance, __state); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP SANDBOX] Spawn sync: {ex.Message}"); }
    }
}

public class TracerFade : MonoBehaviour
{
    public LineRenderer Line;
    public Light MuzzleLight;
    public float LifeTime = 0.14f;
    private float _timer;

    public TracerFade(IntPtr ptr) : base(ptr) { }

    private void Update()
    {
        _timer += Time.deltaTime;
        float t = Mathf.Clamp01(_timer / LifeTime);
        if (Line != null)
        {
            float w = Mathf.Lerp(0.045f, 0.002f, t);
            Line.startWidth = w;
            Line.endWidth = w * 0.5f;
        }
        if (MuzzleLight != null)
        {
            MuzzleLight.intensity = Mathf.Lerp(4f, 0f, t * 2f);
        }
        if (_timer >= LifeTime)
        {
            Destroy(gameObject);
        }
    }
}

public class CoopManager : MonoBehaviour
{
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll")]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll")]
    private static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll")]
    private static extern bool GlobalUnlock(IntPtr hMem);

    private const uint CF_UNICODETEXT = 13;

    private const int VK_F1 = 0x70;
    private const int VK_F2 = 0x71;
    private const int VK_F3 = 0x72;
    private const int VK_F4 = 0x73;
    private const int VK_F5 = 0x74;
    private const int VK_F10 = 0x79;

    private readonly bool[] _prevKeyState = new bool[256];

    public static CoopManager Instance { get; private set; }

    private PlayerController _localPlayer;
    private string _registeredPlayerScene;
    private int _registeredPlayerFrame;
    private PlayerHealth _localHealth;
    private PlayerFlashlight _localFlashlight;
    private BloodstormManager _bloodstormManager;
    private Transform _localNeck;
    private float _footOffsetY;

    private CSteamID _currentLobby = CSteamID.Nil;
    private CSteamID _mySteamId = CSteamID.Nil;
    private CSteamID _partnerSteamId = CSteamID.Nil;
    private CSteamID _hostSteamId = CSteamID.Nil;
    private string _partnerName = "";
    private string _currentSceneName = "";
    private bool _isConnecting;
    private bool _showHud = true;
    private string _statusText = "Офлайн (F1 - Створити, F2 - Знайти)";

    private RemotePlayerVisual _remoteVisual;
    private GameObject _cachedEmiliaTemplate;
    private readonly Dictionary<string, Texture2D> _loadedTextures = new();

    private float _sendTimer;
    private float _healthSendTimer;
    private int _partnerHealth = -1;
    private bool _partnerDead;
    private bool _deathSent;
    private bool _remoteDeathRequested;
    private bool _pendingRemoteDeath;
    private float _partnerDeathAt;
    private const float PartnerDeathDelay = 2.5f;
    private const float SendInterval = 0.033f; // 30 Hz
    private const string HostKey = "daicoop_host";
    private uint _sendSequence;
    private uint _lastTransformSequence;
    private float _helloTimer;
    private float _lastRttLogTime;
    private float _rttMilliseconds;
    private float _maxRttMilliseconds;
    private float _scenePrepareTimer;
    private float _sceneLoadedTimer;
    private bool _peerReady;
    private bool _allowWaveStart;
    private bool _localSceneLoaded;
    private bool _remoteSceneLoaded;
    private bool _firstWaveTriggered;
    private bool _pendingRemoteWave;
    private int _pendingRemoteWaveNumber;
    private int _remoteEnemyTargetWave;
    private int _remoteEnemyTarget;
    private int _loggedEnemyTargetWave;
    private float _eventStateTimer;
    private string _hostEventName = "";
    private string _desiredEventName = "";
    private int _desiredEventWave;
    private bool _hasAuthoritativeEventState;
    private uint _lastEventStateSequence;
    private BloodstormEventManager _eventManager;
    private int _remoteWave;
    private bool _remoteWaveClear;
    private int _remoteAliveCount;
    private int _remotePendingSpawns;
    private bool _pendingHostWave;
    private bool _guestWaveBlocked;
    private int _blockedHostWave = -1;
    private float _waveProgressTimer;
    private int _reportedWave;
    private bool _waveSawEnemies;
    private bool _allowEventActivation;
    private bool _allowEventStop;
    private string _pendingEventName;
    private bool _pendingEventStop;
    private bool _eventMissingLogged;
    private string _pendingHostEventStart;
    private bool _pendingHostEventStop;
    private float _eventRetryTimer;
    private int _lastLoggedLayoutWave;
    private sealed class EnemyBinding
    {
        public int Wave;
        public int HostIndex;
        public int GuestIndex;
        public string Name;
        public GameObject HostEnemy;
        public Health HostHealth;
        public GameObject GuestEnemy;
        public Health GuestHealth;
        public HonamiAnimator HostAnimator;
        public HonamiAnimator GuestAnimator;
        public Vector3 TargetPosition;
        public float TargetYaw;
        public float AnimationSpeed;
        public bool AnimationFlag;
        public string AnimationState;
        public string AppliedAnimationState;
        public bool TargetGuest;
        public bool TargetAssigned;
        public bool TargetRejected;
        public int MeleeSwingGeneration;
        public int MeleeLastAppliedGeneration = -1;
        public float MeleeLastHitAt = -1000f;
        public float TargetChangedAt;
        public bool HasState;
        public bool Dead;
        public bool DamageUnblocked;
        public bool AnimationFailed;
        public bool StateReplayFailed;
        public Vector3 LastHostPosition;
        public float LastHostTime;
        public bool HasLastHostPosition;
    }

    private readonly Dictionary<int, EnemyBinding> _enemyBindings = new();
    private readonly Dictionary<IntPtr, EnemyBinding> _guestAnimationBindings = new();
    private readonly Dictionary<int, int> _guestEnemyToHost = new();
    private readonly Dictionary<int, (GameObject Enemy, Health Health, string Kind, string Path)> _freeHostEnemies = new();
    private readonly Dictionary<IntPtr, int> _freeHostEnemyIds = new();
    private readonly Dictionary<int, (GameObject Enemy, Health Health, string Kind, string Path)> _freeGuestEnemies = new();
    private readonly Dictionary<IntPtr, int> _freeGuestEnemyIds = new();
    private int _nextFreeHostEnemyId;
    private int _nextFreeGuestEnemyId;
    private string _enemySyncScene;
    private string _cachedFreeSceneName;
    private bool _cachedFreeSceneResult;
    private float _cachedFreeSceneAt;
    private float _enemyStateTimer;
    private float _enemyReliableTimer;
    private float _enemyCandidateTimer;
    private uint _lastEnemyStateSequence;
    private int _projectileLogCount;
    private int _projectileSpawnLogCount;
    private int _projectileCaptureMissCount;
    private sealed class PreparedProjectile
    {
        public ProjectileShoot Shooter;
        public ObjectPool Pool;
    }
    private readonly Dictionary<IntPtr, PreparedProjectile> _preparedProjectiles = new();
    private int _animationLogCount;
    private int _shotLogCount;
    private int _outgoingShotLogCount;
    private int _actualHitLogCount;
    private int _rejectedHitLogCount;
    private int _enemyPlayerHitLogCount;
    private int _suppressedMeleeLogCount;
    private int _playerDamageLogWave = -1;
    private int _playerDamageLogCount;
    private bool _applyingRemoteMeleeDamage;
    private uint _lastEnemyPlayerDamageSequence;
    private IntPtr _capturedWeapon;
    private Vector3 _capturedAimOrigin;
    private Vector3 _capturedAimDirection;
    private float _enemyTargetTimer;
    private GameObject _guestTargetProxy;
    private CharacterController _guestTargetBody;
    private Vector3 _remotePlayerPosition;
    private Vector3 _remotePlayerVelocity;
    private float _remotePositionTime;
    private bool _hasRemotePosition;
    private readonly HashSet<int> _loggedShotMismatches = new();
    private bool _waveBlockedLogged;
    private bool _matchAborted;
    private float _lastPeerPacketTime;
    private string _lastUpdateError;
    private float _lastUpdateErrorTime;
    private bool _hubTransitionPending;
    private bool _guestLoadStarted;
    private string _sessionScene;
    private string _trainingTarget;
    private string _lastTrainingSent;
    private readonly Queue<string> _trainingSceneQueue = new();
    private float _trainingNextAttemptAt;
    private float _hubStateTimer;
    private uint _lastHubStateSequence;
    private Vector3 _hubMariaPosition;
    private float _hubMariaYaw;
    private bool _hubMariaTargetValid;
    private Transform _hubMaria;
    private bool _hubLayoutLogged;
    private string _hubMariaAnimationState;
    private HonamiAnimator _hubMariaAnimator;
    private float _hubMariaAnimationRetryAt;
    private float _lastComputerBlockedAt;
    private string _hubMariaActionParameter;
    private int _hubMariaActionIndex;
    private string _loggedMariaAnimationState;
    private bool _guestWaveStarted;
    private int _hostStartWave = 1;
    private int _guestOriginalStartWave = -1;
    private float _flashlightSearchAt;
    private readonly Dictionary<string, float> _hubPowerRequestAt = new();
    private readonly Dictionary<int, GameObject> _sandboxObjects = new();
    private readonly Dictionary<IntPtr, int> _sandboxObjectIds = new();
    private readonly Dictionary<int, (Vector3 Pos, Quaternion Rot, Vector3 Vel, bool RemoteGrabbed, float UpdatedAt, bool WasKinematic)> _sandboxObjectTargets = new();
    private readonly Dictionary<int, (Vector3 Pos, Quaternion Rot)> _sandboxLastSentPose = new();
    private int _nextSandboxObjectId;
    private float _sandboxSyncTimer;
    private float _moveToolSyncTimer;
    private MoveTool _localMoveTool;
    private float _moveToolSearchAt;
    private int _lastGrabbedSandboxId = -1;

    // Guests run their own local copy of each hub computer; the host only mirrors power state.
    private static readonly bool GuestMayUseHubComputers = true;

    private const string LobbyFilterKey = "daicoop_v23";
    private const string LobbyFilterVal = "active";

    private Callback<LobbyCreated_t> _lobbyCreatedCb;
    private Callback<LobbyMatchList_t> _lobbyListCb;
    private Callback<LobbyEnter_t> _lobbyEnterCb;
    private Callback<LobbyChatUpdate_t> _lobbyChatUpdateCb;

    private bool _callbacksInitialized;
    private bool _steamInitFailed;

    public CoopManager(IntPtr ptr) : base(ptr) { }

    private void Awake()
    {
        Instance = this;
    }

    private static string SafeGetClipboardText()
    {
        try
        {
            if (!OpenClipboard(IntPtr.Zero)) return string.Empty;
            try
            {
                IntPtr handle = GetClipboardData(CF_UNICODETEXT);
                if (handle == IntPtr.Zero) return string.Empty;
                IntPtr ptr = GlobalLock(handle);
                if (ptr == IntPtr.Zero) return string.Empty;
                try
                {
                    return Marshal.PtrToStringUni(ptr) ?? string.Empty;
                }
                finally
                {
                    GlobalUnlock(handle);
                }
            }
            finally
            {
                CloseClipboard();
            }
        }
        catch
        {
            return string.Empty;
        }
    }

    private bool IsKeyJustPressed(int vKey)
    {
        bool isDown = (GetAsyncKeyState(vKey) & 0x8000) != 0;
        bool justPressed = isDown && !_prevKeyState[vKey];
        _prevKeyState[vKey] = isDown;
        return justPressed;
    }

    private void Update()
    {
        try
        {
            _currentSceneName = SceneManager.GetActiveScene().name;
            if (_cachedEmiliaTemplate == null)
            {
                FindBestCharacterTemplate();
            }

            HandleHotkeys();

            if (!_steamInitFailed && SteamManager.Initialized)
            {
                if (!_callbacksInitialized)
                {
                    InitSteamCallbacks();
                    _callbacksInitialized = true;
                    _mySteamId = SteamUser.GetSteamID();
                    Plugin.Log.LogInfo($"Steamworks готовий! Ваш SteamID: {_mySteamId}");
                }

                if (_currentLobby != CSteamID.Nil && _partnerSteamId != CSteamID.Nil)
                {
                    if (_hostSteamId == CSteamID.Nil && ulong.TryParse(SteamMatchmaking.GetLobbyData(_currentLobby, HostKey), out ulong hostId))
                        _hostSteamId = new CSteamID(hostId);
                    PollPeerPackets();
                    _helloTimer += Time.unscaledDeltaTime;
                    if (_helloTimer >= (_peerReady ? 2f : 1f))
                    {
                        _helloTimer = 0f;
                        if (_peerReady)
                            SendPeer(CoopMessage.Ping, false, w => w.Write(Time.realtimeSinceStartup));
                        else SendPeer(CoopMessage.Hello, true);
                    }
                    float peerTimeout = _sessionScene != null && (!_localSceneLoaded || !_remoteSceneLoaded) ? 60f : 20f;
                    if (_peerReady && Time.realtimeSinceStartup - _lastPeerPacketTime > peerTimeout)
                        OnPeerTimedOut();
                    if (IsHost && _sessionScene != null && !_remoteSceneLoaded)
                    {
                        _scenePrepareTimer += Time.unscaledDeltaTime;
                        if (_scenePrepareTimer >= 2f)
                        {
                            _scenePrepareTimer = 0f;
                            SendPeer(CoopMessage.ScenePrepare, true, WriteScenePrepare);
                        }
                    }
                    CheckSceneReady();
                    SendWaveProgress();
                    RetryHostWave();
                    ApplyPendingEvent();
                    RetryHostEventSignals();
                    SyncEventState();
                    LogEnemyLayout();
                    SendBoundEnemyState();
                    UpdateEnemyTargets();
                    SyncSandboxObjects();
                    UpdateTrainingTransition();
                    SyncHubState();
                }
                if (_matchAborted && SceneManager.GetActiveScene().name == "BloodstormHUB")
                    _matchAborted = false;

                if (_localPlayer != null && _peerReady && _currentLobby != CSteamID.Nil && _partnerSteamId != CSteamID.Nil)
                {
                    _sendTimer += Time.deltaTime;
                    if (_sendTimer >= SendInterval)
                    {
                        _sendTimer = 0f;
                        SendTransformPacket();
                    }
                    _healthSendTimer += Time.unscaledDeltaTime;
                    if (_healthSendTimer >= 0.2f)
                    {
                        _healthSendTimer = 0f;
                        SendLocalPlayerState();
                    }
                }
                if (_pendingRemoteDeath) ApplyPartnerDeath();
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
            _remoteVisual?.UpdateInterpolation(Time.deltaTime);
            if (!IsHost && _hubMariaTargetValid && IsHubScene(_currentSceneName))
            {
                var maria = _hubMaria != null ? _hubMaria : _hubMaria = FindMaria();
                if (maria != null)
                {
                    maria.position = Vector3.Lerp(maria.position, _hubMariaPosition, Mathf.Clamp01(Time.deltaTime * 12f));
                    maria.rotation = Quaternion.Slerp(maria.rotation, Quaternion.Euler(0f, _hubMariaYaw, 0f), Mathf.Clamp01(Time.deltaTime * 12f));
                    if ((!string.IsNullOrEmpty(_hubMariaAnimationState) || !string.IsNullOrEmpty(_hubMariaActionParameter))
                        && Time.realtimeSinceStartup >= _hubMariaAnimationRetryAt)
                    {
                        _hubMariaAnimator = _hubMariaAnimator != null ? _hubMariaAnimator
                            : maria.GetComponentInChildren<HonamiAnimator>(true);
                        if (_hubMariaAnimator != null)
                        {
                            try
                            {
                                if (!string.IsNullOrEmpty(_hubMariaActionParameter))
                                    _hubMariaAnimator.SetInteger(_hubMariaActionParameter, _hubMariaActionIndex);
                                if (!string.IsNullOrEmpty(_hubMariaAnimationState)
                                    && _hubMariaAnimator.GetCurrentStateName(0) != _hubMariaAnimationState)
                                    _hubMariaAnimator.PlayState(_hubMariaAnimationState, 0.1f, 0, false, null, 0f);
                            }
                            catch (Exception ex)
                            {
                                _hubMariaAnimationRetryAt = Time.realtimeSinceStartup + 2f;
                                Plugin.Log.LogWarning($"[COOP HUB] Maria animation {_hubMariaAnimationState}: {ex.Message}");
                            }
                        }
                    }
                }
            }
            if (!IsHost)
            {
                foreach (var binding in _enemyBindings.Values)
                {
                    if (!binding.HasState || binding.Dead || binding.GuestEnemy == null) continue;
                    var transform = binding.GuestEnemy.transform;
                    transform.position = Vector3.Lerp(transform.position, binding.TargetPosition, Mathf.Clamp01(Time.deltaTime * 16f));
                    transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.Euler(0f, binding.TargetYaw, 0f), Mathf.Clamp01(Time.deltaTime * 16f));
                }
            }
            InterpolateSandboxObjects(Time.deltaTime);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[COOP LateUpdate Error] {ex.Message}");
        }
    }

    private void OnGUI()
    {
        if (_pendingRemoteDeath && _localSceneLoaded && _sessionScene == _currentSceneName)
        {
            float remaining = Math.Max(0f, _partnerDeathAt - Time.realtimeSinceStartup);
            var box = new Rect(Screen.width * 0.5f - 250f, Screen.height * 0.5f - 70f, 500f, 140f);
            GUI.Box(box, "");
            var messageStyle = new GUIStyle()
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 30,
                fontStyle = FontStyle.Bold
            };
            messageStyle.normal.textColor = Color.red;
            GUI.Label(new Rect(box.x, box.y + 25f, box.width, 50f), "НАПАРНИК ПОМЕР", messageStyle);
            messageStyle.fontSize = 18;
            messageStyle.normal.textColor = Color.white;
            GUI.Label(new Rect(box.x, box.y + 80f, box.width, 30f), $"Ви загинете через {remaining:0.0} с", messageStyle);
        }
        if (!_showHud) return;

        GUI.skin.label.fontSize = 13;
        GUI.skin.label.normal.textColor = Color.white;

        GUI.Box(new Rect(14, 14, 340, 128), $"DaiCoop v{Plugin.Version} (F10 - приховати)");
        GUI.Label(new Rect(24, 38, 320, 22), $"Статус: {_statusText}");

        if (_currentLobby != CSteamID.Nil)
        {
            GUI.Label(new Rect(24, 60, 320, 22), $"Лобі ID: {_currentLobby.m_SteamID}");
            string partnerInfo = _partnerSteamId != CSteamID.Nil ? $"{_partnerName} (підключено)" : "Очікування напарника...";
            GUI.Label(new Rect(24, 82, 320, 22), $"Напарник: {partnerInfo}");
            if (_partnerHealth >= 0)
                GUI.Label(new Rect(24, 104, 320, 22), _partnerDead ? "Напарник: загинув" : $"Здоров'я напарника: {_partnerHealth}");
        }
        else
        {
            GUI.Label(new Rect(24, 60, 320, 22), "F1: Створити лобі | F2: Знайти лобі");
            GUI.Label(new Rect(24, 82, 320, 22), "F5: Вхід по ID з буфера | F4: Тест моделі");
        }
    }

    private void InitSteamCallbacks()
    {
        try
        {
            _lobbyCreatedCb = Callback<LobbyCreated_t>.Create((Action<LobbyCreated_t>)OnLobbyCreated);
            _lobbyListCb = Callback<LobbyMatchList_t>.Create((Action<LobbyMatchList_t>)OnLobbyMatchList);
            _lobbyEnterCb = Callback<LobbyEnter_t>.Create((Action<LobbyEnter_t>)OnLobbyEnter);
            _lobbyChatUpdateCb = Callback<LobbyChatUpdate_t>.Create((Action<LobbyChatUpdate_t>)OnLobbyChatUpdate);
        }
        catch (Exception ex)
        {
            _steamInitFailed = true;
            Plugin.Log.LogError($"[COOP] Помилка ініціалізації Steam колбеків: {ex}");
        }
    }

    private void HandleHotkeys()
    {
        if (IsKeyJustPressed(VK_F10))
        {
            _showHud = !_showHud;
        }

        if (IsKeyJustPressed(VK_F1))
        {
            if (_currentLobby != CSteamID.Nil || _isConnecting) return;
            _isConnecting = true;
            _statusText = "Створення лобі...";
            Plugin.Log.LogInfo("[COOP] Створення Steam Lobby...");
            SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypePublic, 2);
        }

        if (IsKeyJustPressed(VK_F2))
        {
            if (_currentLobby != CSteamID.Nil || _isConnecting) return;
            _isConnecting = true;
            _statusText = "Пошук відкритих лобі...";
            Plugin.Log.LogInfo("[COOP] Пошук лобі DaiCoop (Worldwide)...");
            SteamMatchmaking.AddRequestLobbyListDistanceFilter(ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide);
            SteamMatchmaking.AddRequestLobbyListStringFilter(LobbyFilterKey, LobbyFilterVal, ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListResultCountFilter(10);
            SteamMatchmaking.RequestLobbyList();
        }

        if (IsKeyJustPressed(VK_F3))
        {
            LeaveLobby();
        }

        if (IsKeyJustPressed(VK_F4))
        {
            TestSpawnDummy();
        }

        if (IsKeyJustPressed(VK_F5))
        {
            if (_currentLobby != CSteamID.Nil || _isConnecting) return;

            string clip = SafeGetClipboardText().Trim();
            if (ulong.TryParse(clip, out ulong lobbyRawId) && lobbyRawId > 0)
            {
                _isConnecting = true;
                _statusText = $"Підключення до {lobbyRawId}...";
                Plugin.Log.LogInfo($"[COOP] Підключення до лобі з буфера: {lobbyRawId}...");
                SteamMatchmaking.JoinLobby(new CSteamID(lobbyRawId));
            }
            else
            {
                _statusText = "У буфері немає ID лобі!";
            }
        }
    }

    public void RegisterLocalPlayer(PlayerController player)
    {
        _localPlayer = player;
        _registeredPlayerScene = SceneManager.GetActiveScene().name;
        _registeredPlayerFrame = Time.frameCount;
        _localHealth = player.GetComponentInChildren<PlayerHealth>();
        _localFlashlight = player.GetComponentInChildren<PlayerFlashlight>(true);
        _flashlightSearchAt = 0f;
        _localNeck = player.transform.Find("Neck");

        var cc = player.GetComponent<CharacterController>();
        if (cc != null)
        {
            _footOffsetY = cc.center.y - (cc.height * 0.5f);
        }
        else
        {
            var col = player.GetComponent<Collider>();
            _footOffsetY = col != null ? (col.bounds.min.y - player.transform.position.y) : -0.9f;
        }

        FindBestCharacterTemplate();

        Plugin.Log.LogInfo($"Локального гравця зареєстровано: active={_registeredPlayerScene}, object={player.gameObject.scene.name} (footOffsetY={_footOffsetY:F2})");

        if (_partnerSteamId != CSteamID.Nil)
        {
            SpawnRemoteVisual();
        }
    }

    private Vector3 GetGroundedPosition()
    {
        if (_localPlayer == null) return Vector3.zero;
        Vector3 pos = _localPlayer.transform.position;
        pos.y += _footOffsetY;
        return pos;
    }

    private void OnLobbyCreated(LobbyCreated_t callback)
    {
        _isConnecting = false;
        _currentLobby = new CSteamID(callback.m_ulSteamIDLobby);
        if (_currentLobby.m_SteamID == 0)
        {
            _statusText = "Помилка створення лобі";
            return;
        }

        SteamMatchmaking.SetLobbyData(_currentLobby, LobbyFilterKey, LobbyFilterVal);
        _hostSteamId = _mySteamId;
        SteamMatchmaking.SetLobbyData(_currentLobby, HostKey, _hostSteamId.m_SteamID.ToString());
        _statusText = "Лобі створено (Хост)";
        Plugin.Log.LogInfo($"[COOP] Лобі створено! ID: {_currentLobby.m_SteamID}");
    }

    private void OnLobbyMatchList(LobbyMatchList_t callback)
    {
        if (_currentLobby != CSteamID.Nil)
        {
            _isConnecting = false;
            return;
        }

        CSteamID lobbyId = SteamMatchmaking.GetLobbyByIndex(0);
        if (lobbyId.m_SteamID == 0)
        {
            _isConnecting = false;
            _statusText = "Лобі не знайдено (натисніть F1)";
            return;
        }

        _statusText = $"Вхід у лобі {lobbyId.m_SteamID}...";
        SteamMatchmaking.JoinLobby(lobbyId);
    }

    private void OnLobbyEnter(LobbyEnter_t callback)
    {
        _isConnecting = false;
        CSteamID entered = new CSteamID(callback.m_ulSteamIDLobby);
        if (entered.m_SteamID == 0) return;

        _currentLobby = entered;
        if (ulong.TryParse(SteamMatchmaking.GetLobbyData(_currentLobby, HostKey), out ulong hostId))
            _hostSteamId = new CSteamID(hostId);
        _statusText = "У лобі";
        RefreshLobbyMembers();
    }

    private void OnLobbyChatUpdate(LobbyChatUpdate_t callback)
    {
        RefreshLobbyMembers();
    }

    private void RefreshLobbyMembers()
    {
        if (_currentLobby == CSteamID.Nil) return;

        CSteamID myId = _mySteamId;
        int count = SteamMatchmaking.GetNumLobbyMembers(_currentLobby);
        CSteamID foundPartner = CSteamID.Nil;

        for (int i = 0; i < count; i++)
        {
            CSteamID member = SteamMatchmaking.GetLobbyMemberByIndex(_currentLobby, i);
            if (member != myId && member.m_SteamID != 0)
            {
                foundPartner = member;
                break;
            }
        }

        if (foundPartner != CSteamID.Nil && foundPartner != _partnerSteamId)
        {
            _partnerSteamId = foundPartner;
            ResetSession();
            if (ulong.TryParse(SteamMatchmaking.GetLobbyData(_currentLobby, HostKey), out ulong hostId))
                _hostSteamId = new CSteamID(hostId);
            _partnerName = SteamFriends.GetFriendPersonaName(_partnerSteamId);
            _statusText = $"Граєте з {_partnerName}";
            Plugin.Log.LogInfo($"[COOP] Напарник у лобі: {_partnerName} ({_partnerSteamId.m_SteamID})");
            SpawnRemoteVisual();
            SendPeer(CoopMessage.Hello, true);
        }
        else if (foundPartner == CSteamID.Nil && _partnerSteamId != CSteamID.Nil)
        {
            ContinueSolo("Напарник вийшов");
        }
    }

    private void LeaveLobby()
    {
        ContinueSolo("Вийшли з лобі");
    }

    private void ContinueSolo(string reason)
    {
        bool inRun = _sessionScene != null && _currentSceneName == _sessionScene && _localSceneLoaded;
        var manager = _bloodstormManager;
        bool retryWave = inRun && manager != null && (_pendingHostWave || _guestWaveBlocked
            || (_waveBlockedLogged && manager.CurrentWave == 0))
            && manager.CurrentAliveEnemiesCount == 0 && manager._pendingSpawns == 0 && !manager._isSpawning;
        _isConnecting = false;
        CoopTransport.Close(_partnerSteamId);
        if (_currentLobby != CSteamID.Nil)
            SteamMatchmaking.LeaveLobby(_currentLobby);
        _currentLobby = CSteamID.Nil;
        _partnerSteamId = CSteamID.Nil;
        _hostSteamId = CSteamID.Nil;
        ResetSession();
        _matchAborted = false;
        _partnerName = "";
        DestroyRemoteVisual();
        _statusText = inRun ? $"{reason} — продовжуєте самостійно" : "Офлайн (F1 - Створити, F2 - Знайти)";
        Plugin.Log.LogInfo($"[COOP SOLO] {reason}; continuing {(inRun ? _currentSceneName : "outside run")}"
            + (retryWave ? ", restarting held wave" : ""));
        if (retryWave)
        {
            try { manager.StartNextWave(); }
            catch (Exception ex) { Plugin.Log.LogError($"[COOP SOLO] Could not resume held wave: {ex}"); }
        }
    }

    private bool IsHost => _hostSteamId != CSteamID.Nil && _hostSteamId == _mySteamId;

    private void ResetSession()
    {
        if (_guestTargetProxy != null) Destroy(_guestTargetProxy);
        _guestTargetProxy = null;
        _guestTargetBody = null;
        _hasRemotePosition = false;
        _remotePlayerVelocity = Vector3.zero;
        ReleaseGuestEnemy();
        _enemyStateTimer = 0f;
        _enemyReliableTimer = 0f;
        _enemyCandidateTimer = 0f;
        _lastEnemyStateSequence = 0;
        _projectileLogCount = 0;
        _projectileSpawnLogCount = 0;
        _projectileCaptureMissCount = 0;
        _preparedProjectiles.Clear();
        _enemyPlayerHitLogCount = 0;
        _suppressedMeleeLogCount = 0;
        _playerDamageLogWave = -1;
        _playerDamageLogCount = 0;
        _applyingRemoteMeleeDamage = false;
        _lastEnemyPlayerDamageSequence = 0;
        _rttMilliseconds = 0f;
        _maxRttMilliseconds = 0f;
        _lastRttLogTime = 0f;
        _animationLogCount = 0;
        _shotLogCount = 0;
        _enemyTargetTimer = 0f;
        _peerReady = false;
        _sendSequence = 0;
        _lastTransformSequence = 0;
        _healthSendTimer = 0f;
        _partnerHealth = -1;
        _partnerDead = false;
        _deathSent = false;
        _remoteDeathRequested = false;
        _pendingRemoteDeath = false;
        _partnerDeathAt = 0f;
        _helloTimer = 0f;
        _lastPeerPacketTime = Time.realtimeSinceStartup;
        _scenePrepareTimer = 0f;
        _sceneLoadedTimer = 0f;
        _allowWaveStart = false;
        _localSceneLoaded = false;
        _remoteSceneLoaded = false;
        _firstWaveTriggered = false;
        _pendingRemoteWave = false;
        _pendingRemoteWaveNumber = 0;
        _remoteEnemyTargetWave = 0;
        _remoteEnemyTarget = 0;
        _loggedEnemyTargetWave = 0;
        _eventStateTimer = 0f;
        _hostEventName = "";
        _desiredEventName = "";
        _desiredEventWave = 0;
        _hasAuthoritativeEventState = false;
        _lastEventStateSequence = 0;
        _eventManager = null;
        _remoteWave = 0;
        _remoteWaveClear = false;
        _remoteAliveCount = 0;
        _remotePendingSpawns = 0;
        _pendingHostWave = false;
        _guestWaveBlocked = false;
        _blockedHostWave = -1;
        _waveProgressTimer = 0f;
        _reportedWave = 0;
        _waveSawEnemies = false;
        _bloodstormManager = null;
        _allowEventActivation = false;
        _allowEventStop = false;
        _pendingEventName = null;
        _pendingEventStop = false;
        _eventMissingLogged = false;
        _pendingHostEventStart = null;
        _pendingHostEventStop = false;
        _eventRetryTimer = 0f;
        _lastLoggedLayoutWave = 0;
        _loggedShotMismatches.Clear();
        _waveBlockedLogged = false;
        _sessionScene = null;
        _hubTransitionPending = false;
        _guestLoadStarted = false;
        _trainingTarget = null;
        _lastTrainingSent = null;
        _trainingSceneQueue.Clear();
        _trainingNextAttemptAt = 0f;
        _hubStateTimer = 0f;
        _lastHubStateSequence = 0;
        _hubMariaTargetValid = false;
        _hubMaria = null;
        _hubLayoutLogged = false;
        _hubMariaAnimationState = null;
        _hubMariaAnimator = null;
        _hubMariaAnimationRetryAt = 0f;
        _lastComputerBlockedAt = 0f;
        _hubMariaActionParameter = null;
        _hubMariaActionIndex = 0;
        _loggedMariaAnimationState = null;
        _guestWaveStarted = false;
        _hostStartWave = 1;
        _hubPowerRequestAt.Clear();
        _enemySyncScene = null;
        _cachedFreeSceneName = null;
        _cachedFreeSceneResult = false;
        _cachedFreeSceneAt = 0f;
        RestoreGuestStartWave();
    }

    private void OnPeerTimedOut()
    {
        Plugin.Log.LogWarning("[COOP P2P] Peer timed out; continuing solo");
        ContinueSolo("Зв'язок втрачено");
    }

    private bool SendPeer(CoopMessage type, bool reliable, Action<BinaryWriter> payload = null)
    {
        try
        {
            return CoopTransport.Send(_partnerSteamId, _currentLobby, type, ++_sendSequence, reliable, payload);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[COOP P2P] Send {type}: {ex.Message}");
            return false;
        }
    }

    private void PollPeerPackets()
    {
        try
        {
            for (int i = 0; i < 64 && CoopTransport.TryRead(_partnerSteamId, _currentLobby, out var type, out uint sequence, out var reader); i++)
            {
                using (reader)
                {
                    _lastPeerPacketTime = Time.realtimeSinceStartup;
                    try { HandlePeerPacket(type, sequence, reader); }
                    catch (Exception ex) { Plugin.Log.LogWarning($"[COOP P2P] Invalid {type}: {ex.Message}"); }
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[COOP P2P] Receive: {ex.Message}");
        }
    }

    private void HandlePeerPacket(CoopMessage type, uint sequence, BinaryReader reader)
    {
        if (type == CoopMessage.Hello)
        {
            if (!_peerReady)
            {
                _peerReady = true;
                if (_remoteVisual == null && _localPlayer != null)
                    SpawnRemoteVisual();
                SendPeer(CoopMessage.Hello, true);
                _statusText = $"P2P з {_partnerName} готовий";
                Plugin.Log.LogInfo($"[COOP P2P] Connected to {_partnerSteamId.m_SteamID}, protocol {CoopTransport.Version}");
            }
            return;
        }
        if (!_peerReady) return;

        switch (type)
        {
            case CoopMessage.Ping:
                if (reader.BaseStream.Length - reader.BaseStream.Position >= sizeof(float))
                {
                    float sentAt = reader.ReadSingle();
                    SendPeer(CoopMessage.Pong, false, w => w.Write(sentAt));
                }
                break;
            case CoopMessage.Pong:
                if (reader.BaseStream.Length - reader.BaseStream.Position >= sizeof(float))
                {
                    float sentAt = reader.ReadSingle();
                    float ms = (Time.realtimeSinceStartup - sentAt) * 1000f;
                    if (ms >= 0f && ms < 30000f)
                    {
                        _rttMilliseconds = ms;
                        _maxRttMilliseconds = Mathf.Max(_maxRttMilliseconds, ms);
                        if (Time.realtimeSinceStartup - _lastRttLogTime >= 10f)
                        {
                            _lastRttLogTime = Time.realtimeSinceStartup;
                            Plugin.Log.LogInfo($"[COOP NET] RTT={_rttMilliseconds:0}ms max={_maxRttMilliseconds:0}ms");
                            _maxRttMilliseconds = 0f;
                        }
                    }
                }
                break;
            case CoopMessage.PlayerState:
                if (reader.ReadString() != SceneManager.GetActiveScene().name) return;
                _partnerHealth = reader.ReadInt32();
                _partnerDead = reader.ReadBoolean();
                if (_partnerDead) QueuePartnerDeath();
                break;
            case CoopMessage.PlayerDeath:
                if (reader.ReadString() == _sessionScene && _sessionScene != null)
                {
                    QueuePartnerDeath();
                }
                break;
            case CoopMessage.Transform:
                if (sequence <= _lastTransformSequence) return;
                string movementScene = reader.ReadString();
                if (movementScene != SceneManager.GetActiveScene().name || reader.BaseStream.Length - reader.BaseStream.Position < 24) return;
                _lastTransformSequence = sequence;
                var pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                float yaw = reader.ReadSingle();
                float pitch = reader.ReadSingle();
                bool sit = reader.ReadBoolean();
                bool run = reader.ReadBoolean();
                bool grounded = reader.ReadBoolean();
                bool flashlightOn = reader.ReadBoolean();
                float now = Time.realtimeSinceStartup;
                if (_hasRemotePosition && now > _remotePositionTime + 0.001f)
                    _remotePlayerVelocity = Vector3.ClampMagnitude((pos - _remotePlayerPosition) / (now - _remotePositionTime), 12f);
                _remotePlayerPosition = pos;
                _remotePositionTime = now;
                _hasRemotePosition = true;
                _remoteVisual?.SetTargetState(pos, yaw, pitch, sit, run, grounded, flashlightOn);
                break;
            case CoopMessage.Shot:
                if (reader.ReadString() != SceneManager.GetActiveScene().name) return;
                if (reader.BaseStream.Length - reader.BaseStream.Position < 21) return;
                var hit = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                int targetIndex = reader.ReadInt32();
                string targetName = reader.ReadString();
                int damage = reader.ReadInt32();
                int bodyIndex = reader.ReadInt32();
                HandleRemoteShot(hit, targetIndex, targetName, damage, bodyIndex);
                break;
            case CoopMessage.EnemyHit:
                if (IsHost && ActiveEnemyScene() is string hitScene && reader.ReadString() == hitScene)
                    ApplyGuestEnemyHit(reader);
                break;
            case CoopMessage.EnemyPlayerDamage:
                if (!IsHost && ActiveEnemyScene() is string dmgScene && reader.ReadString() == dmgScene
                    && sequence > _lastEnemyPlayerDamageSequence)
                {
                    _lastEnemyPlayerDamageSequence = sequence;
                    ApplyHostEnemyDamage(reader);
                }
                break;
            case CoopMessage.ScenePrepare:
                if (IsHost) return;
                string scene = reader.ReadString();
                if (string.IsNullOrWhiteSpace(scene) || scene.Length > 128) return;
                int hostStartWave = reader.BaseStream.Length - reader.BaseStream.Position >= sizeof(int) ? reader.ReadInt32() : 1;
                if (_sessionScene == scene)
                {
                    if (_guestLoadStarted)
                        SendPeer(CoopMessage.SceneAck, true, w => w.Write(scene));
                    return;
                }
                if (_sessionScene != null) return;
                ApplyHostStartWave(hostStartWave);
                StartGuestScene(scene);
                break;
            case CoopMessage.TrainingScene:
                if (IsHost) break;
                string trainingScene = reader.ReadString();
                if (string.IsNullOrWhiteSpace(trainingScene) || trainingScene.Length > 128
                    || trainingScene == "SceneLoader") break;
                bool allowedFreeStart = trainingScene == "TrainingSpheresMenu"
                    || trainingScene == "Sandbox" || trainingScene == "SandboxTrainingSpheres"
                    || (trainingScene == "MainMenu" && _currentSceneName == "BloodstormHUB");
                if (_trainingTarget == null && !allowedFreeStart
                    && !IsTrainingContext(_currentSceneName) && !IsSandboxScene(_currentSceneName)) break;
                // Always follow the host's latest scene immediately instead of queuing stale intermediate menus.
                _trainingSceneQueue.Clear();
                if (_trainingTarget != trainingScene || _currentSceneName != trainingScene)
                {
                    _trainingTarget = trainingScene;
                    _trainingNextAttemptAt = 0f;
                    Plugin.Log.LogInfo($"[COOP TRAINING] Host selected {trainingScene}");
                }
                break;
            case CoopMessage.HubState:
                if (IsHost || sequence <= _lastHubStateSequence) break;
                _lastHubStateSequence = sequence;
                ApplyHubState(reader);
                break;
            case CoopMessage.SceneAck:
                if (IsHost && reader.ReadString() == _sessionScene)
                    Plugin.Log.LogInfo($"[COOP SCENE] Guest loader started for {_sessionScene}");
                break;
            case CoopMessage.SceneLoaded:
                if (reader.ReadString() == _sessionScene)
                {
                    if (!_remoteSceneLoaded)
                        Plugin.Log.LogInfo($"[COOP SCENE] Peer loaded {_sessionScene}");
                    _remoteSceneLoaded = true;
                }
                break;
            case CoopMessage.WaveStart:
                if (!IsHost && _sessionScene != null)
                {
                    int requestedWave = reader.ReadInt32();
                    if (requestedWave < 1 || requestedWave > 100000) return;
                    int target = reader.ReadInt32();
                    if (target < 0 || target > 1000) return;
                    _pendingRemoteWaveNumber = requestedWave;
                    _remoteEnemyTargetWave = requestedWave;
                    _remoteEnemyTarget = target;
                    _pendingRemoteWave = true;
                    if (_localSceneLoaded && _remoteSceneLoaded)
                        StartRemoteWave();
                }
                break;
            case CoopMessage.WaveProgress:
                if (IsHost && _sessionScene != null)
                {
                    int wave = reader.ReadInt32();
                    bool clear = reader.ReadBoolean();
                    int alive = reader.ReadInt32();
                    int pending = reader.ReadInt32();
                    if (wave >= _remoteWave && wave <= 100000)
                    {
                        _remoteWave = wave;
                        _remoteWaveClear = clear;
                        _remoteAliveCount = alive;
                        _remotePendingSpawns = pending;
                    }
                }
                break;
            case CoopMessage.EventStart:
                if (!IsHost && _sessionScene != null)
                {
                    string startName = reader.ReadString();
                    if (sequence <= _lastEventStateSequence || startName.Length > 128) break;
                    _pendingEventName = startName;
                    _eventMissingLogged = false;
                    _lastEventStateSequence = sequence;
                    _hasAuthoritativeEventState = true;
                    _desiredEventName = _pendingEventName;
                    _desiredEventWave = _bloodstormManager != null ? _bloodstormManager.CurrentWave : 0;
                }
                break;
            case CoopMessage.EventStop:
                if (!IsHost && _sessionScene != null)
                {
                    if (sequence <= _lastEventStateSequence) break;
                    _pendingEventStop = true;
                    _lastEventStateSequence = sequence;
                    _hasAuthoritativeEventState = true;
                    _desiredEventName = "";
                }
                break;
            case CoopMessage.EventState:
                if (IsHost || reader.ReadString() != _sessionScene || _sessionScene == null) break;
                if (sequence <= _lastEventStateSequence) break;
                int eventWave = reader.ReadInt32();
                string activeEvent = reader.ReadString();
                if (eventWave < 0 || eventWave > 100000 || activeEvent.Length > 128) break;
                _lastEventStateSequence = sequence;
                _hasAuthoritativeEventState = true;
                _desiredEventWave = eventWave;
                _desiredEventName = activeEvent;
                break;
            case CoopMessage.EnemyCandidates:
                if (IsHost && ActiveEnemyScene() is string candScene && reader.ReadString() == candScene)
                    BindWaveEnemies(reader);
                break;
            case CoopMessage.EnemyBind:
                if (!IsHost && ActiveEnemyScene() is string bindScene && reader.ReadString() == bindScene)
                    BindGuestEnemy(reader);
                break;
            case CoopMessage.EnemyState:
                if (!IsHost && ActiveEnemyScene() is string stateScene && reader.ReadString() == stateScene)
                {
                    if (sequence <= _lastEnemyStateSequence) break;
                    _lastEnemyStateSequence = sequence;
                    ApplyBoundEnemyState(reader);
                }
                break;
            case CoopMessage.EnemyProjectile:
                if (!IsHost && ActiveEnemyScene() is string projScene && reader.ReadString() == projScene)
                    HandleEnemyProjectile(reader);
                break;
            case CoopMessage.EnemyProjectileSpawn:
                if (!IsHost && ActiveEnemyScene() is string spawnScene && reader.ReadString() == spawnScene)
                    SpawnGuestProjectile(reader);
                break;
            case CoopMessage.SandboxSpawn:
                HandleSandboxSpawn(reader);
                break;
            case CoopMessage.SandboxObjectState:
                ApplySandboxObjectState(reader);
                break;
        }
    }

    private static bool IsTrainingContext(string scene)
    {
        if (scene == "TrainingSpheresMenu") return true;
        // Every sphere level owns this manager, regardless of its scene name.
        var manager = TrainingSphereManager.Instance ?? UnityEngine.Object.FindObjectOfType<TrainingSphereManager>();
        return manager != null && manager.gameObject.scene.name == scene;
    }

    private static bool IsSandboxScene(string scene)
    {
        if (string.IsNullOrWhiteSpace(scene)) return false;
        if (scene == "Sandbox" || scene == "SandboxTrainingSpheres") return true;
        var panel = UnityEngine.Object.FindObjectOfType<ToolPanelManager>();
        return panel != null && panel.gameObject.scene.name == scene;
    }

    private bool IsFreeEnemySyncScene(string scene)
    {
        if (_bloodstormManager != null || string.IsNullOrWhiteSpace(scene)) return false;
        if (scene == "MainMenu" || scene == "BloodstormHUB" || scene == "SceneLoader" || scene == "TrainingSpheresMenu")
            return false;
        float now = Time.realtimeSinceStartup;
        if (_cachedFreeSceneName == scene && now - _cachedFreeSceneAt < 1f)
            return _cachedFreeSceneResult;
        _cachedFreeSceneName = scene;
        _cachedFreeSceneAt = now;
        var training = TrainingSphereManager.Instance ?? UnityEngine.Object.FindObjectOfType<TrainingSphereManager>();
        bool isTrainingLevel = training != null && training.gameObject.scene.name == scene;
        _cachedFreeSceneResult = isTrainingLevel || IsSandboxScene(scene);
        return _cachedFreeSceneResult;
    }

    private string ActiveEnemyScene()
    {
        if (_bloodstormManager != null && _sessionScene != null) return _sessionScene;
        return IsFreeEnemySyncScene(_currentSceneName) ? _currentSceneName : null;
    }

    private int ActiveEnemyWave() => _bloodstormManager != null ? _bloodstormManager.CurrentWave : 0;

    private void UpdateTrainingTransition()
    {
        if (_trainingTarget == null || !_peerReady) return;
        if (_currentSceneName == _trainingTarget)
        {
            _trainingTarget = null;
            _lastTrainingSent = null;
            _hubTransitionPending = false;
            return;
        }
        if (IsHost) return;
        if (_currentSceneName == "SceneLoader") return;
        if (Time.realtimeSinceStartup < _trainingNextAttemptAt) return;
        _trainingNextAttemptAt = Time.realtimeSinceStartup + 6f;
        SceneLoading.sceneToLoad = _trainingTarget;
        try
        {
            var ui = UnityEngine.Object.FindObjectOfType<LoadSceneUI>();
            if (ui != null)
            {
                Plugin.Log.LogInfo($"[COOP TRAINING] Guest entering SceneLoader for {_trainingTarget}");
                ui.LoadSceneByString("SceneLoader");
                return;
            }
            Plugin.Log.LogInfo($"[COOP TRAINING] Guest loading SceneLoader directly for {_trainingTarget}");
            SceneManager.LoadScene("SceneLoader");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[COOP TRAINING] Transition to {_trainingTarget}: {ex.Message}");
        }
    }

    private static bool IsHubScene(string scene) => scene == "BloodstormHUB";

    public bool CanUseHubComputer(BaseInteractDetect interactable)
    {
        if (GuestMayUseHubComputers || IsHost || !_peerReady || !IsHubScene(_currentSceneName) || interactable == null)
            return true;
        var computer = interactable.GetComponent<CarletPlayerInteract>();
        if (computer == null || computer.Pointer != interactable.Pointer) return true;
        _statusText = "Комп’ютерами керує хост";
        if (Time.realtimeSinceStartup - _lastComputerBlockedAt > 2f)
        {
            _lastComputerBlockedAt = Time.realtimeSinceStartup;
            Plugin.Log.LogInfo($"[COOP HUB] Guest computer interaction blocked: {HierarchyPath(interactable.transform)}");
        }
        return false;
    }

    private static string HierarchyPath(Transform node)
    {
        var parts = new System.Collections.Generic.Stack<string>();
        for (var item = node; item != null; item = item.parent)
            parts.Push(item.name + "#" + item.GetSiblingIndex());
        return string.Join("/", parts);
    }

    private static Transform FindMaria()
    {
        foreach (var npc in UnityEngine.Object.FindObjectsOfType<DialogueNPC>())
            if (npc != null && MariaRoot(npc.transform) is Transform dialogueRoot)
                return dialogueRoot;
        foreach (var npc in UnityEngine.Object.FindObjectsOfType<NpcBase>())
            if (npc != null && MariaRoot(npc.transform) is Transform npcRoot)
                return npcRoot;
        return null;
    }

    private static Transform MariaRoot(Transform child)
    {
        for (int i = 0; child != null && i < 4; i++, child = child.parent)
            if (child.name.IndexOf("Maria", StringComparison.OrdinalIgnoreCase) >= 0
                || child.name.IndexOf("Мар", StringComparison.OrdinalIgnoreCase) >= 0)
                return child;
        return null;
    }

    private static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<CarletMotherboard> HubComputers()
    {
        return UnityEngine.Object.FindObjectsOfType<CarletMotherboard>();
    }

    private void SyncHubState()
    {
        if (!IsHost || !_peerReady || !IsHubScene(_currentSceneName)) return;
        _hubStateTimer += Time.unscaledDeltaTime;
        if (_hubStateTimer < 0.5f) return;
        _hubStateTimer = 0f;
        Transform maria = FindMaria();
        var computers = HubComputers();
        string mariaState = "", mariaParameter = "";
        int mariaAction = 0;
        if (maria != null)
        {
            try
            {
                var animator = maria.GetComponentInChildren<HonamiAnimator>(true);
                if (animator != null) mariaState = animator.GetCurrentStateName(0) ?? "";
                var action = maria.GetComponentInChildren<HonamiNPCStaticAction>(true);
                if (action != null) mariaParameter = action._parameterName ?? "";
                if (animator != null && mariaParameter.Length > 0)
                    mariaAction = animator.GetInteger(mariaParameter);
            }
            catch (Exception ex) { Plugin.Log.LogWarning($"[COOP HUB] Maria animation read: {ex.Message}"); }
        }
        if (_loggedMariaAnimationState != mariaState)
        {
            _loggedMariaAnimationState = mariaState;
            Plugin.Log.LogInfo($"[COOP HUB] Maria state={mariaState}, action={mariaParameter}:{mariaAction}");
        }
        if (!_hubLayoutLogged)
        {
            _hubLayoutLogged = true;
            Plugin.Log.LogInfo($"[COOP HUB] Maria={(maria != null ? HierarchyPath(maria) : "not found")}, computers={computers.Length}");
        }
        for (int start = 0; start < Math.Max(1, computers.Length); start++)
        {
            int batchStart = start;
            int count = Math.Min(1, computers.Length - batchStart);
            SendPeer(CoopMessage.HubState, false, w =>
            {
                w.Write(_currentSceneName);
                w.Write(maria != null);
                if (maria != null)
                {
                    w.Write(maria.position.x); w.Write(maria.position.y); w.Write(maria.position.z);
                    w.Write(maria.eulerAngles.y);
                    w.Write(mariaState.Length > 80 ? mariaState.Substring(0, 80) : mariaState);
                    w.Write(mariaParameter.Length > 80 ? mariaParameter.Substring(0, 80) : mariaParameter);
                    w.Write(mariaAction);
                }
                w.Write((byte)count);
                for (int i = batchStart; i < batchStart + count; i++)
                {
                    w.Write(HierarchyPath(computers[i].transform));
                    w.Write((byte)computers[i].CurrentState);
                    string user = computers[i].ActiveUser?.AccountName ?? "";
                    w.Write(user.Length > 64 ? user.Substring(0, 64) : user);
                }
            });
        }
    }

    private static bool IsLocalPlayerInsideComputer()
    {
        foreach (var interact in UnityEngine.Object.FindObjectsOfType<CarletPlayerInteract>())
        {
            try { if (interact != null && interact._isInComputer) return true; }
            catch { }
        }
        return false;
    }

    private static bool IsPoweredState(CarletSystemState state) =>
        state != CarletSystemState.PowerOff && state != CarletSystemState.ShuttingDown;

    private static CarletUser ResolveGuestComputerUser(CarletMotherboard computer, string accountName)
    {
        var um = computer?.UserManager;
        if (um == null) return null;
        if (!string.IsNullOrEmpty(accountName))
        {
            var exact = um.FindUser(accountName);
            if (exact != null) return exact;
        }
        if (um._users != null && um._users.Count > 0 && um._users[0] != null)
            return um._users[0];
        return um._fallbackUser;
    }

    private void ApplyHubState(BinaryReader reader)
    {
        if (reader.ReadString() != _currentSceneName || !IsHubScene(_currentSceneName)) return;
        if (reader.ReadBoolean())
        {
            var position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            float yaw = reader.ReadSingle();
            _hubMariaPosition = position;
            _hubMariaYaw = yaw;
            _hubMariaTargetValid = true;
            _hubMariaAnimationState = reader.ReadString();
            _hubMariaActionParameter = reader.ReadString();
            _hubMariaActionIndex = reader.ReadInt32();
            if (_loggedMariaAnimationState != _hubMariaAnimationState)
            {
                _loggedMariaAnimationState = _hubMariaAnimationState;
                Plugin.Log.LogInfo($"[COOP HUB] Guest Maria state={_hubMariaAnimationState}, action={_hubMariaActionParameter}:{_hubMariaActionIndex}");
            }
        }
        int count = reader.ReadByte();
        // Each player runs an independent CarletOS instance. While the guest is operating a
        // computer, the host must not override it.
        bool guestBusy = GuestMayUseHubComputers && IsLocalPlayerInsideComputer();
        var computers = HubComputers();
        var byPath = new Dictionary<string, CarletMotherboard>(computers.Length);
        foreach (var computer in computers) byPath[HierarchyPath(computer.transform)] = computer;
        for (int i = 0; i < count; i++)
        {
            string path = reader.ReadString();
            var state = (CarletSystemState)reader.ReadByte();
            string hostAccount = reader.ReadString();
            if (guestBusy || !byPath.TryGetValue(path, out var computer)) continue;
            bool shouldBeOn = IsPoweredState(state);
            bool isOn = IsPoweredState(computer.CurrentState);
            float now = Time.realtimeSinceStartup;
            if (shouldBeOn != isOn && !computer.IsBooting)
            {
                if (_hubPowerRequestAt.TryGetValue(path, out float last) && now - last < 8f) continue;
                _hubPowerRequestAt[path] = now;
                try
                {
                    if (shouldBeOn) computer.PowerOn(true);
                    else computer.PowerOff(true);
                    Plugin.Log.LogInfo($"[COOP HUB] Guest computer {(shouldBeOn ? "power on" : "power off")}: {path}");
                }
                catch (Exception ex) { Plugin.Log.LogWarning($"[COOP HUB] Computer power sync {path}: {ex.Message}"); }
                continue;
            }
            // When host logs in to desktop (Running), advance guest past LoginScreen so it doesn't stay stuck on the boot/login screen.
            if (state == CarletSystemState.Running && computer.CurrentState == CarletSystemState.LoginScreen && !computer.IsBooting)
            {
                string loginKey = path + "|login";
                if (_hubPowerRequestAt.TryGetValue(loginKey, out float lastLogin) && now - lastLogin < 5f) continue;
                _hubPowerRequestAt[loginKey] = now;
                try
                {
                    var user = ResolveGuestComputerUser(computer, hostAccount);
                    if (user != null)
                    {
                        if (!computer.IsUpdating) computer.SetUpdateCarlet(true);
                        computer.LoginSuccessful(user);
                        Plugin.Log.LogInfo($"[COOP HUB] Guest computer logged into desktop ({user.AccountName}): {path}");
                    }
                }
                catch (Exception ex) { Plugin.Log.LogWarning($"[COOP HUB] Computer login sync {path}: {ex.Message}"); }
            }
            else if (state == CarletSystemState.LoginScreen && computer.CurrentState == CarletSystemState.Running && !computer.IsBooting)
            {
                string logoutKey = path + "|logout";
                if (_hubPowerRequestAt.TryGetValue(logoutKey, out float lastLogout) && now - lastLogout < 5f) continue;
                _hubPowerRequestAt[logoutKey] = now;
                try
                {
                    computer.LogOut();
                    Plugin.Log.LogInfo($"[COOP HUB] Guest computer logged out: {path}");
                }
                catch (Exception ex) { Plugin.Log.LogWarning($"[COOP HUB] Computer logout sync {path}: {ex.Message}"); }
            }
            else if (state == CarletSystemState.Running && computer.CurrentState == CarletSystemState.Running && !computer.IsUpdating)
            {
                try { computer.SetUpdateCarlet(true); } catch { }
            }
        }
    }

    public bool OnSceneLoaderRequested(string sceneName)
    {
        if (sceneName == "SceneLoader" && _currentSceneName == "BloodstormHUB"
            && _partnerSteamId != CSteamID.Nil)
        {
            if (!IsHost && _sessionScene == null && _trainingTarget == null)
            {
                _statusText = "Bloodstorm запускає хост";
                Plugin.Log.LogInfo("[COOP SCENE] Guest launch blocked; waiting for host");
                return false;
            }
            _hubTransitionPending = true;
            Plugin.Log.LogInfo("[COOP SCENE] Entering SceneLoader from BloodstormHUB");
        }
        return true;
    }

    public bool MayStartScene(BasicSceneLoader loader)
    {
        string target = SceneLoading.sceneToLoad;
        bool trainingRoute = target == "TrainingSpheresMenu"
            || target == "Sandbox" || target == "SandboxTrainingSpheres"
            || (target == "MainMenu" && (_currentSceneName == "BloodstormHUB" || _trainingTarget != null
                || IsTrainingContext(_currentSceneName) || IsSandboxScene(_currentSceneName)))
            || ((_trainingTarget != null || IsTrainingContext(_currentSceneName) || IsSandboxScene(_currentSceneName))
                && !string.IsNullOrWhiteSpace(target) && target != "SceneLoader" && target != "BloodstormHUB"
                && (_currentSceneName == "SceneLoader" || _currentSceneName == "MainMenu"
                    || IsTrainingContext(_currentSceneName) || IsSandboxScene(_currentSceneName)));
        if (trainingRoute
            && _peerReady && _partnerSteamId != CSteamID.Nil)
        {
            if (IsHost)
            {
                if (_lastTrainingSent != target || _currentSceneName == "SceneLoader")
                {
                    _lastTrainingSent = target;
                    _trainingTarget = target;
                    SendPeer(CoopMessage.TrainingScene, true, w => w.Write(target));
                    Plugin.Log.LogInfo($"[COOP TRAINING] Host starting {target}");
                }
                return true;
            }
            if (_trainingTarget != target)
            {
                Plugin.Log.LogInfo($"[COOP TRAINING] Guest waiting for host instead of {target}");
                return false;
            }
            return true;
        }
        if (!_hubTransitionPending || _partnerSteamId == CSteamID.Nil)
            return true;
        if (string.IsNullOrWhiteSpace(target) || target == "BloodstormHUB")
            return true;
        if (IsHost)
        {
            if (_sessionScene == null)
            {
                _sessionScene = target;
                _hostStartWave = ReadLocalStartWave();
                _statusText = $"Завантаження {target}";
                Plugin.Log.LogInfo($"[COOP SCENE] Host starting original loader for {target}, start wave {_hostStartWave}");
                SendPeer(CoopMessage.ScenePrepare, true, WriteScenePrepare);
            }
            return true;
        }
        else if (_sessionScene == target)
        {
            if (_guestLoadStarted) return true;
            _guestLoadStarted = true;
            _statusText = $"Завантаження {target}";
            Plugin.Log.LogInfo($"[COOP SCENE] Guest starting original loader for {target}");
            SendPeer(CoopMessage.SceneAck, true, w => w.Write(target));
            return true;
        }
        Plugin.Log.LogWarning($"[COOP SCENE] Guest target mismatch: expected {_sessionScene}, got {target}");
        return false;
    }

    private void WriteScenePrepare(BinaryWriter writer)
    {
        writer.Write(_sessionScene ?? "");
        writer.Write(_hostStartWave);
    }

    private static int ReadLocalStartWave()
    {
        try { return Math.Clamp(BloodstormStaticData.StartWave, 1, 100000); }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[COOP WAVE] Could not read start wave: {ex.Message}");
            return 1;
        }
    }

    // The guest's own start wave (chosen in its hub) must not leak into a host-led run,
    // otherwise BloodstormManager.Start() begins at a different wave and the arena hangs.
    private void ApplyHostStartWave(int hostStartWave)
    {
        if (hostStartWave < 1 || hostStartWave > 100000) hostStartWave = 1;
        _hostStartWave = hostStartWave;
        try
        {
            int local = BloodstormStaticData.StartWave;
            if (_guestOriginalStartWave < 0) _guestOriginalStartWave = local;
            if (local != hostStartWave)
            {
                BloodstormStaticData.SetStartWave(hostStartWave);
                Plugin.Log.LogInfo($"[COOP WAVE] Guest start wave {local} -> host start wave {hostStartWave}");
            }
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP WAVE] Could not apply host start wave: {ex.Message}"); }
    }

    private void RestoreGuestStartWave()
    {
        if (_guestOriginalStartWave < 0) return;
        int original = _guestOriginalStartWave;
        _guestOriginalStartWave = -1;
        try { BloodstormStaticData.SetStartWave(original); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP WAVE] Could not restore start wave: {ex.Message}"); }
    }

    private void StartGuestScene(string scene)
    {
        var ui = UnityEngine.Object.FindObjectOfType<BloodstormArenaUI>()?.loadSceneUI
            ?? UnityEngine.Object.FindObjectOfType<LoadSceneUI>();
        if (ui == null)
        {
            Plugin.Log.LogError("[COOP SCENE] LoadSceneUI not found; guest cannot start");
            return;
        }
        _sessionScene = scene;
        SceneLoading.sceneToLoad = scene;
        _statusText = $"Завантаження {scene}";
        Plugin.Log.LogInfo($"[COOP SCENE] Guest entering SceneLoader for {scene}");
        ui.LoadSceneByString("SceneLoader");
    }

    private void CheckSceneReady()
    {
        if (_sessionScene == null) return;
        if (_matchAborted) return;
        if (_localSceneLoaded && (_currentSceneName == "BloodstormHUB" || _currentSceneName == "MainMenu"))
        {
            Plugin.Log.LogInfo($"[COOP SCENE] Left {_sessionScene}; session reset");
            ResetSession();
            return;
        }
        if (!_localSceneLoaded && _localPlayer != null && _registeredPlayerScene == _sessionScene
            && Time.frameCount >= _registeredPlayerFrame + 2)
        {
            _localSceneLoaded = true;
            Plugin.Log.LogInfo($"[COOP SCENE] Local player ready in {_sessionScene}");
            SendPeer(CoopMessage.SceneLoaded, true, w => w.Write(_sessionScene));
        }
        if (_pendingRemoteDeath) ApplyPartnerDeath();
        if (_localSceneLoaded && !_remoteSceneLoaded)
        {
            _sceneLoadedTimer += Time.unscaledDeltaTime;
            if (_sceneLoadedTimer >= 2f)
            {
                _sceneLoadedTimer = 0f;
                SendPeer(CoopMessage.SceneLoaded, true, w => w.Write(_sessionScene));
            }
        }
        if (!_localSceneLoaded || !_remoteSceneLoaded) return;
        _statusText = $"Разом у {_sessionScene}";
        if (IsHost && !_firstWaveTriggered)
        {
            var manager = _bloodstormManager;
            if (manager != null)
            {
                manager.StartNextWave();
            }
        }
        else if (_pendingRemoteWave && !IsHost)
            StartRemoteWave();
    }

    private void StartRemoteWave()
    {
        var manager = _bloodstormManager;
        if (manager == null) return;
        // Before the guest has run any wave, its own start wave (from its save/menu) is irrelevant:
        // always align the counter to whatever wave the host requested.
        if (!_guestWaveStarted && _pendingRemoteWaveNumber != manager.CurrentWave + 1)
        {
            int previous = manager.CurrentWave;
            manager._startWave = _pendingRemoteWaveNumber;
            manager._currentWave = _pendingRemoteWaveNumber - 1;
            Plugin.Log.LogInfo($"[COOP WAVE] Guest aligned starting wave {previous + 1} -> {_pendingRemoteWaveNumber}");
        }
        if (_pendingRemoteWaveNumber <= manager.CurrentWave)
        {
            _pendingRemoteWave = false;
            return;
        }
        if (_pendingRemoteWaveNumber != manager.CurrentWave + 1)
        {
            Plugin.Log.LogWarning($"[COOP WAVE] Expected wave {manager.CurrentWave + 1}, received {_pendingRemoteWaveNumber}");
            return;
        }
        _pendingRemoteWave = false;
        if (_pendingRemoteWaveNumber > 1) ReleaseGuestEnemy();
        _allowWaveStart = true;
        _guestWaveBlocked = false;
        _guestWaveStarted = true;
        SetWaveRandomState(_pendingRemoteWaveNumber);
        try { manager.StartNextWave(); }
        finally { _allowWaveStart = false; }
    }

    public bool MayStartWave(BloodstormManager manager)
    {
        if (_matchAborted) return false;
        if (_sessionScene == null) return true;
        if (!_localSceneLoaded || !_remoteSceneLoaded)
        {
            if (!_waveBlockedLogged)
            {
                _waveBlockedLogged = true;
                Plugin.Log.LogInfo("[COOP SCENE] Wave held until both players load");
            }
            return false;
        }
        if (IsHost)
        {
            if (manager.CurrentWave > 0 && (_remoteWave != manager.CurrentWave || !_remoteWaveClear))
            {
                _pendingHostWave = true;
                if (_blockedHostWave != manager.CurrentWave)
                {
                    _blockedHostWave = manager.CurrentWave;
                    Plugin.Log.LogInfo($"[COOP WAVE] Waiting for guest wave {manager.CurrentWave}: remote wave={_remoteWave}, alive={_remoteAliveCount}, pending={_remotePendingSpawns}");
                }
                return false;
            }
            int nextWave = manager.CurrentWave + 1;
            if (nextWave > 1) _enemyBindings.Clear();
            int target = manager.GetEnemyTargetForWave(nextWave);
            if (target < 0 || target > 1000) return false;
            if (!SendPeer(CoopMessage.WaveStart, true, w => { w.Write(nextWave); w.Write(target); })) return false;
            _pendingHostWave = false;
            _remoteWaveClear = false;
            _firstWaveTriggered = true;
            SetWaveRandomState(nextWave);
            Plugin.Log.LogInfo($"[COOP WAVE] Host started wave {nextWave}, target={target}");
            return true;
        }
        if (!_allowWaveStart) _guestWaveBlocked = true;
        return _allowWaveStart;
    }

    public void ConfigureBloodstormSeed(BloodstormManager manager)
    {
        if (_sessionScene == null || _currentLobby == CSteamID.Nil) return;
        _bloodstormManager = manager;
        ulong id = _currentLobby.m_SteamID;
        int seed = unchecked((int)((id ^ (id >> 32)) & 0x7fffffff));
        manager.useRandomSeed = false;
        manager.customSeed = seed;
        manager.useDynamicScaling = false;
        Plugin.Log.LogInfo($"[COOP WAVE] Shared seed {seed}, fixed scaling for {_sessionScene}");
    }

    private void SetWaveRandomState(int wave)
    {
        ulong lobby = _currentLobby.m_SteamID;
        int seed = unchecked((int)((lobby ^ (lobby >> 32)) + (uint)wave * 73856093u));
        UnityEngine.Random.InitState(seed);
    }

    public void OverrideEnemyTarget(BloodstormManager manager, int wave, ref int target)
    {
        if (IsHost || _sessionScene == null || manager == null || _bloodstormManager == null
            || manager.Pointer != _bloodstormManager.Pointer || wave != _remoteEnemyTargetWave) return;
        target = _remoteEnemyTarget;
        if (_loggedEnemyTargetWave != wave)
        {
            _loggedEnemyTargetWave = wave;
            Plugin.Log.LogInfo($"[COOP WAVE] Guest wave {wave} target from host: {target}");
        }
    }

    public void OnLocalPlayerDeath(PlayerHealth health)
    {
        if (_deathSent || _remoteDeathRequested || !_peerReady || !_localSceneLoaded
            || _sessionScene == null || _currentSceneName != _sessionScene || health == null
            || _localHealth == null || health.Pointer != _localHealth.Pointer) return;
        _deathSent = true;
        SendPeer(CoopMessage.PlayerDeath, true, w => w.Write(_sessionScene));
        Plugin.Log.LogInfo($"[COOP DEATH] Local player died in {_sessionScene}; notified partner");
    }

    private void QueuePartnerDeath()
    {
        if (_pendingRemoteDeath || _remoteDeathRequested || _deathSent || _sessionScene == null) return;
        _pendingRemoteDeath = true;
        _partnerDeathAt = Time.realtimeSinceStartup + PartnerDeathDelay;
        _partnerDead = true;
        Plugin.Log.LogInfo($"[COOP DEATH] Partner died; local death in {PartnerDeathDelay:0.0}s");
    }

    private void ApplyPartnerDeath()
    {
        if (Time.realtimeSinceStartup < _partnerDeathAt || _remoteDeathRequested || !_localSceneLoaded || _sessionScene == null
            || _currentSceneName != _sessionScene || _localHealth == null || _localHealth.IsDead) return;
        _remoteDeathRequested = true;
        _pendingRemoteDeath = false;
        _partnerDead = true;
        Plugin.Log.LogInfo($"[COOP DEATH] Partner died in {_sessionScene}; killing local player");
        try
        {
            var helper = _localPlayer != null ? _localPlayer.GetComponentInChildren<PlayerInstanceHelper>() : null;
            if (helper != null)
                helper.KillPlayer();
            else
                _localHealth.DamageBypassLastShoot(Math.Max(1, _localHealth.CurrentHealth + 1));
        }
        catch (Exception ex)
        {
            _remoteDeathRequested = false;
            Plugin.Log.LogError($"[COOP DEATH] Could not kill local player: {ex}");
        }
    }

    private void SendWaveProgress()
    {
        if (IsHost || !_localSceneLoaded || _sessionScene == null) return;
        var manager = _bloodstormManager;
        if (manager == null) return;
        int wave = manager.CurrentWave;
        if (wave != _reportedWave)
        {
            _reportedWave = wave;
            _waveSawEnemies = false;
        }
        if (manager.CurrentWaveEnemiesCount > 0 || manager.CurrentAliveEnemiesCount > 0 || manager._pendingSpawns > 0)
            _waveSawEnemies = true;
        bool clear = wave > 0 && _waveSawEnemies && manager.CurrentAliveEnemiesCount == 0
            && manager._pendingSpawns == 0 && !manager._isSpawning;
        _waveProgressTimer += Time.unscaledDeltaTime;
        if (_waveProgressTimer < 0.5f) return;
        _waveProgressTimer = 0f;
        int alive = manager.CurrentAliveEnemiesCount;
        int pending = manager._pendingSpawns;
        SendPeer(CoopMessage.WaveProgress, false, w => { w.Write(wave); w.Write(clear); w.Write(alive); w.Write(pending); });
    }

    private void RetryHostWave()
    {
        if (!IsHost || !_pendingHostWave || !_localSceneLoaded || !_remoteSceneLoaded || !_remoteWaveClear) return;
        var manager = _bloodstormManager;
        if (manager != null && manager.CurrentWave == _remoteWave)
            manager.StartNextWave();
    }

    private static string NormalizeEnemyKind(string name) => name switch
    {
        "Corpse (Clone)" or "Corpse" => "Corpse",
        "Infantryman (Clone)" or "Infantryman" => "Infantryman",
        "LineDronePatamorph (Clone)" or "LineDronePatamorph" => "LineDronePatamorph",
        "DronePatamorph (Clone)" or "DronePatamorph" or "ArcDronePatamorph" => "ArcDronePatamorph",
        "HumanMannequin (Clone)" or "HumanMannequin" => "HumanMannequin",
        _ => null
    };

    private static string GetEnemyKind(GameObject enemy)
    {
        if (enemy == null) return null;
        if (enemy.GetComponentInChildren<Corpse>() != null) return "Corpse";
        if (enemy.GetComponentInChildren<Infantryman>() != null) return "Infantryman";
        if (enemy.GetComponentInChildren<LineDronePatamorph>() != null) return "LineDronePatamorph";
        if (enemy.GetComponentInChildren<ArcDronePatamorph>() != null) return "ArcDronePatamorph";
        if (enemy.GetComponentInChildren<HumanMannequin>() != null) return "HumanMannequin";
        return null;
    }

    private static bool IsSupportedEnemy(string name) => NormalizeEnemyKind(name) != null;

    private static bool CanControlEnemy(GameObject enemy, string name)
    {
        if (enemy == null) return false;
        return NormalizeEnemyKind(name) switch
        {
            "Corpse" => enemy.GetComponentInChildren<Corpse>() != null,
            "Infantryman" => enemy.GetComponentInChildren<Infantryman>() != null,
            "LineDronePatamorph" => enemy.GetComponentInChildren<LineDronePatamorph>() != null,
            "ArcDronePatamorph" => enemy.GetComponentInChildren<ArcDronePatamorph>() != null,
            "HumanMannequin" => enemy.GetComponentInChildren<HumanMannequin>() != null,
            _ => false
        };
    }

    private static void PauseEnemyAI(GameObject enemy, string name, bool pause)
    {
        switch (NormalizeEnemyKind(name))
        {
            case "Corpse": enemy.GetComponentInChildren<Corpse>()?.SetAIPaused(pause); break;
            case "Infantryman": enemy.GetComponentInChildren<Infantryman>()?.SetAIPaused(pause); break;
            case "LineDronePatamorph": enemy.GetComponentInChildren<LineDronePatamorph>()?.SetAIPaused(pause); break;
            case "ArcDronePatamorph": enemy.GetComponentInChildren<ArcDronePatamorph>()?.SetAIPaused(pause); break;
            case "HumanMannequin":
                var mannequin = enemy.GetComponentInChildren<HumanMannequin>();
                if (mannequin != null)
                {
                    mannequin.enabled = !pause;
                    if (mannequin._configLifecycle != null) mannequin._configLifecycle.enabled = !pause;
                    if (mannequin._sensor != null) mannequin._sensor.enabled = !pause;
                    if (mannequin._hide != null) mannequin._hide.enabled = !pause;
                }
                var nav = enemy.GetComponentInChildren<PhysicalNavAgent>();
                if (nav != null)
                {
                    if (pause) nav.Stop();
                    nav.enabled = !pause;
                }
                break;
        }
    }

    private static HonamiAnimator GetEnemyAnimator(GameObject enemy, string name)
    {
        string kind = NormalizeEnemyKind(name);
        if (kind == "Corpse") return enemy.GetComponentInChildren<CorpseAnimation>()?.animator;
        if (kind == "Infantryman") return enemy.GetComponentInChildren<InfantrymanAnimation>()?.animator;
        if (kind == "HumanMannequin") return enemy.GetComponentInChildren<HumanMannequinAnimation>()?.animator;
        return null;
    }

    private bool TryGetHostEnemy(EnemyBinding binding, out GameObject enemy, out Health health, out bool alive)
    {
        enemy = null; health = null; alive = false;
        if (binding == null) return false;
        if (_bloodstormManager != null)
        {
            var points = _bloodstormManager.spawnPoints;
            if (points == null || binding.HostIndex < 0 || binding.HostIndex >= points.Length) return false;
            var point = points[binding.HostIndex];
            enemy = point?.SpawnedEnemy;
            health = point?.SpawnedEnemyHealth;
            alive = enemy != null && health != null && point.IsEnemyAlive && health.CurrentHealth > 0;
            return enemy != null;
        }
        enemy = binding.HostEnemy;
        health = binding.HostHealth;
        alive = enemy != null && health != null && enemy.activeInHierarchy && health.CurrentHealth > 0;
        return enemy != null;
    }

    private void EnsureEnemySyncScene(string activeScene)
    {
        if (_enemySyncScene == activeScene) return;
        ReleaseGuestEnemy();
        _enemySyncScene = activeScene;
    }

    private static void CollectFreeSceneEnemies(
        string scene,
        Dictionary<int, (GameObject Enemy, Health Health, string Kind, string Path)> table,
        Dictionary<IntPtr, int> ids,
        ref int nextId)
    {
        int idCursor = nextId;
        void Scan<T>(string kind) where T : Component
        {
            foreach (var comp in UnityEngine.Object.FindObjectsOfType<T>())
            {
                if (comp == null || !comp.gameObject.activeInHierarchy || comp.gameObject.scene.name != scene) continue;
                var health = comp.GetComponentInParent<Health>() ?? comp.GetComponentInChildren<Health>();
                if (health == null || health.TryCast<PlayerHealth>() != null || health.CurrentHealth <= 0) continue;
                var enemyGo = health.gameObject;
                if (ids.ContainsKey(enemyGo.Pointer)) continue;
                int id = idCursor++;
                ids[enemyGo.Pointer] = id;
                table[id] = (enemyGo, health, kind, HierarchyPath(enemyGo.transform));
            }
        }
        Scan<Corpse>("Corpse");
        Scan<Infantryman>("Infantryman");
        Scan<LineDronePatamorph>("LineDronePatamorph");
        Scan<ArcDronePatamorph>("ArcDronePatamorph");
        Scan<HumanMannequin>("HumanMannequin");
        nextId = idCursor;
    }

    private static GameObject FindSpawnPrefab(string prefabName)
    {
        if (string.IsNullOrEmpty(prefabName)) return null;
        foreach (var data in Resources.FindObjectsOfTypeAll<SpawnItemData>())
        {
            if (data != null && data.Prefab != null && data.Prefab.name == prefabName)
                return data.Prefab;
        }
        return null;
    }

    private int RegisterFreeHostEnemy(GameObject enemyGo, out string kind, out Health health)
    {
        kind = GetEnemyKind(enemyGo);
        health = enemyGo != null ? (enemyGo.GetComponentInParent<Health>() ?? enemyGo.GetComponentInChildren<Health>()) : null;
        if (enemyGo == null || kind == null || health == null || health.TryCast<PlayerHealth>() != null)
            return -1;
        var rootGo = health.gameObject;
        if (!_freeHostEnemyIds.TryGetValue(rootGo.Pointer, out int hostIndex))
        {
            hostIndex = _nextFreeHostEnemyId++;
            _freeHostEnemyIds[rootGo.Pointer] = hostIndex;
            _freeHostEnemies[hostIndex] = (rootGo, health, kind, HierarchyPath(rootGo.transform));
        }
        if (!_enemyBindings.ContainsKey(hostIndex))
        {
            _enemyBindings[hostIndex] = new EnemyBinding
            {
                Wave = 0,
                HostIndex = hostIndex,
                GuestIndex = hostIndex,
                Name = kind,
                HostEnemy = rootGo,
                HostHealth = health,
                HostAnimator = GetEnemyAnimator(rootGo, kind)
            };
        }
        return hostIndex;
    }

    private static bool IsExcludedSandboxSyncPrefab(string prefabName) =>
        !string.IsNullOrEmpty(prefabName) && prefabName.IndexOf("EssenceCrystal", StringComparison.OrdinalIgnoreCase) >= 0;

    private int RegisterSandboxObject(GameObject go, string prefabName, int assignedId = -1)
    {
        if (go == null || IsExcludedSandboxSyncPrefab(prefabName)) return -1;
        if (_sandboxObjectIds.TryGetValue(go.Pointer, out int existing)) return existing;
        int id = assignedId >= 0 ? assignedId : _nextSandboxObjectId++;
        if (id >= _nextSandboxObjectId) _nextSandboxObjectId = id + 1;
        _sandboxObjects[id] = go;
        _sandboxObjectIds[go.Pointer] = id;
        return id;
    }

    private int FindSandboxObjectId(Transform t)
    {
        for (var cur = t; cur != null; cur = cur.parent)
            if (_sandboxObjectIds.TryGetValue(cur.gameObject.Pointer, out int id))
                return id;
        return -1;
    }

    private MoveTool ResolveLocalMoveTool()
    {
        if (_localMoveTool != null) return _localMoveTool;
        if (_localPlayer == null || Time.realtimeSinceStartup < _moveToolSearchAt) return null;
        _moveToolSearchAt = Time.realtimeSinceStartup + 1f;
        _localMoveTool = _localPlayer.GetComponentInChildren<MoveTool>(true)
            ?? UnityEngine.Object.FindObjectOfType<MoveTool>();
        return _localMoveTool;
    }

    private void SyncSandboxObjects()
    {
        if (!_peerReady || !IsSandboxScene(_currentSceneName) || _bloodstormManager != null) return;
        string scene = _currentSceneName;
        var moveTool = ResolveLocalMoveTool();
        int grabbedId = -1;
        GameObject grabbedGo = null;
        if (moveTool != null && moveTool._isGrabbing && moveTool._grabbedRb != null)
        {
            grabbedId = FindSandboxObjectId(moveTool._grabbedRb.transform);
            if (grabbedId >= 0) _sandboxObjects.TryGetValue(grabbedId, out grabbedGo);
        }

        // Send release once when local player drops a MoveTool object.
        if (_lastGrabbedSandboxId >= 0 && _lastGrabbedSandboxId != grabbedId)
        {
            int droppedId = _lastGrabbedSandboxId;
            _lastGrabbedSandboxId = -1;
            if (_sandboxObjects.TryGetValue(droppedId, out var droppedGo) && droppedGo != null)
            {
                var rb = droppedGo.GetComponent<Rigidbody>() ?? droppedGo.GetComponentInChildren<Rigidbody>();
                Vector3 pos = droppedGo.transform.position;
                Quaternion rot = droppedGo.transform.rotation;
                Vector3 vel = rb != null ? rb.velocity : Vector3.zero;
                SendPeer(CoopMessage.SandboxObjectState, true, w =>
                {
                    w.Write(scene); w.Write(droppedId); w.Write(true); w.Write(false);
                    w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                    w.Write(rot.x); w.Write(rot.y); w.Write(rot.z); w.Write(rot.w);
                    w.Write(vel.x); w.Write(vel.y); w.Write(vel.z);
                });
            }
        }

        if (grabbedId >= 0 && grabbedGo != null)
        {
            _lastGrabbedSandboxId = grabbedId;
            _sandboxObjectTargets.Remove(grabbedId);
            _moveToolSyncTimer += Time.unscaledDeltaTime;
            if (_moveToolSyncTimer >= 0.05f)
            {
                _moveToolSyncTimer = 0f;
                var rb = grabbedGo.GetComponent<Rigidbody>() ?? grabbedGo.GetComponentInChildren<Rigidbody>();
                Vector3 pos = grabbedGo.transform.position;
                Quaternion rot = grabbedGo.transform.rotation;
                Vector3 vel = rb != null ? rb.velocity : Vector3.zero;
                SendPeer(CoopMessage.SandboxObjectState, false, w =>
                {
                    w.Write(scene); w.Write(grabbedId); w.Write(true); w.Write(true);
                    w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                    w.Write(rot.x); w.Write(rot.y); w.Write(rot.z); w.Write(rot.w);
                    w.Write(vel.x); w.Write(vel.y); w.Write(vel.z);
                });
            }
        }

        if (!IsHost || _sandboxObjects.Count == 0) return;
        _sandboxSyncTimer += Time.unscaledDeltaTime;
        if (_sandboxSyncTimer < 0.1f) return;
        _sandboxSyncTimer = 0f;
        var deadIds = new List<int>();
        float now = Time.realtimeSinceStartup;
        foreach (var kvp in _sandboxObjects)
        {
            int id = kvp.Key;
            var go = kvp.Value;
            if (go == null)
            {
                deadIds.Add(id);
                SendPeer(CoopMessage.SandboxObjectState, true, w =>
                {
                    w.Write(scene); w.Write(id); w.Write(false); w.Write(false);
                    w.Write(0f); w.Write(0f); w.Write(0f);
                    w.Write(0f); w.Write(0f); w.Write(0f); w.Write(1f);
                    w.Write(0f); w.Write(0f); w.Write(0f);
                });
                continue;
            }
            if (id == grabbedId) continue;
            if (_sandboxObjectTargets.TryGetValue(id, out var remoteTarget) && remoteTarget.RemoteGrabbed && now - remoteTarget.UpdatedAt < 0.5f)
                continue;
            Vector3 pos = go.transform.position;
            Quaternion rot = go.transform.rotation;
            if (_sandboxLastSentPose.TryGetValue(id, out var last)
                && (pos - last.Pos).sqrMagnitude < 0.0004f && Quaternion.Angle(rot, last.Rot) < 0.5f)
                continue;
            _sandboxLastSentPose[id] = (pos, rot);
            var rb = go.GetComponent<Rigidbody>() ?? go.GetComponentInChildren<Rigidbody>();
            Vector3 vel = rb != null ? rb.velocity : Vector3.zero;
            SendPeer(CoopMessage.SandboxObjectState, false, w =>
            {
                w.Write(scene); w.Write(id); w.Write(true); w.Write(false);
                w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                w.Write(rot.x); w.Write(rot.y); w.Write(rot.z); w.Write(rot.w);
                w.Write(vel.x); w.Write(vel.y); w.Write(vel.z);
            });
        }
        foreach (int deadId in deadIds)
        {
            _sandboxObjects.Remove(deadId);
            _sandboxObjectTargets.Remove(deadId);
            _sandboxLastSentPose.Remove(deadId);
        }
    }

    private void ApplySandboxObjectState(BinaryReader reader)
    {
        string scene = reader.ReadString();
        int id = reader.ReadInt32();
        bool alive = reader.ReadBoolean();
        bool grabbed = reader.ReadBoolean();
        Vector3 pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        Quaternion rot = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        Vector3 vel = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        if (scene != _currentSceneName || !IsSandboxScene(_currentSceneName)
            || !float.IsFinite(pos.x) || !float.IsFinite(pos.y) || !float.IsFinite(pos.z)) return;
        if (!_sandboxObjects.TryGetValue(id, out var go)) return;
        if (!alive)
        {
            _sandboxObjects.Remove(id);
            _sandboxObjectTargets.Remove(id);
            _sandboxLastSentPose.Remove(id);
            if (go != null)
            {
                _sandboxObjectIds.Remove(go.Pointer);
                UnityEngine.Object.Destroy(go);
            }
            return;
        }
        if (go == null) { _sandboxObjects.Remove(id); return; }
        if (id == _lastGrabbedSandboxId) return;
        var rb = go.GetComponent<Rigidbody>() ?? go.GetComponentInChildren<Rigidbody>();
        bool wasKinematic = _sandboxObjectTargets.TryGetValue(id, out var prev)
            ? prev.WasKinematic : (rb != null && rb.isKinematic);
        if (rb != null)
        {
            if (grabbed) rb.isKinematic = true;
            else if (prev.RemoteGrabbed && !grabbed)
            {
                rb.isKinematic = wasKinematic;
                if (!rb.isKinematic) rb.velocity = vel;
            }
        }
        _sandboxObjectTargets[id] = (pos, rot, vel, grabbed, Time.realtimeSinceStartup, wasKinematic);
    }

    private void InterpolateSandboxObjects(float dt)
    {
        if (dt <= 0f || _sandboxObjectTargets.Count == 0 || !IsSandboxScene(_currentSceneName)) return;
        float now = Time.realtimeSinceStartup;
        float blend = Mathf.Clamp01(dt * 18f);
        var stale = new List<int>();
        foreach (var kvp in _sandboxObjectTargets)
        {
            int id = kvp.Key;
            var target = kvp.Value;
            if (id == _lastGrabbedSandboxId || !_sandboxObjects.TryGetValue(id, out var go) || go == null)
            {
                stale.Add(id);
                continue;
            }
            if (now - target.UpdatedAt > 0.6f)
            {
                if (target.RemoteGrabbed)
                {
                    var rb = go.GetComponent<Rigidbody>() ?? go.GetComponentInChildren<Rigidbody>();
                    if (rb != null) rb.isKinematic = target.WasKinematic;
                }
                stale.Add(id);
                continue;
            }
            go.transform.position = Vector3.Distance(go.transform.position, target.Pos) > 4f
                ? target.Pos : Vector3.Lerp(go.transform.position, target.Pos, blend);
            go.transform.rotation = Quaternion.Slerp(go.transform.rotation, target.Rot, blend);
        }
        foreach (int id in stale) _sandboxObjectTargets.Remove(id);
    }

    public void OnSandboxItemSpawned(SpawnItemButton button, int beforeCount)
    {
        if (!_peerReady || !IsSandboxScene(_currentSceneName) || _bloodstormManager != null) return;
        string prefabName = button?.itemData?.Prefab?.name;
        var list = SpawnedObjectsTracker._spawnedObjects;
        if (string.IsNullOrEmpty(prefabName) || list == null || list.Count <= beforeCount) return;
        EnsureEnemySyncScene(_currentSceneName);
        for (int i = list.Count - 1; i >= beforeCount; i--)
        {
            var go = list[i];
            if (go == null) continue;
            Vector3 pos = go.transform.position;
            Quaternion rot = go.transform.rotation;
            if (IsHost)
            {
                int hostIndex = RegisterFreeHostEnemy(go, out _, out _);
                int sandboxObjId = hostIndex < 0 ? RegisterSandboxObject(go, prefabName) : -1;
                string scene = _currentSceneName;
                SendPeer(CoopMessage.SandboxSpawn, true, w =>
                {
                    w.Write(scene); w.Write(prefabName); w.Write(hostIndex); w.Write(sandboxObjId);
                    w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                    w.Write(rot.x); w.Write(rot.y); w.Write(rot.z); w.Write(rot.w);
                });
                Plugin.Log.LogInfo($"[COOP SANDBOX] Host spawned {prefabName} hostIndex={hostIndex} objId={sandboxObjId}");
            }
            else
            {
                list.RemoveAt(i);
                UnityEngine.Object.Destroy(go);
                string scene = _currentSceneName;
                SendPeer(CoopMessage.SandboxSpawn, true, w =>
                {
                    w.Write(scene); w.Write(prefabName); w.Write(-1); w.Write(-1);
                    w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                    w.Write(rot.x); w.Write(rot.y); w.Write(rot.z); w.Write(rot.w);
                });
                Plugin.Log.LogInfo($"[COOP SANDBOX] Guest requested spawn {prefabName}");
            }
        }
    }

    private void HandleSandboxSpawn(BinaryReader reader)
    {
        string scene = reader.ReadString();
        string prefabName = reader.ReadString();
        int hostIndex = reader.ReadInt32();
        int sandboxObjId = reader.ReadInt32();
        Vector3 pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        Quaternion rot = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        if (scene != _currentSceneName || !IsSandboxScene(_currentSceneName) || _bloodstormManager != null
            || string.IsNullOrEmpty(prefabName) || prefabName.Length > 128
            || !float.IsFinite(pos.x) || !float.IsFinite(pos.y) || !float.IsFinite(pos.z)) return;
        EnsureEnemySyncScene(scene);
        var prefab = FindSpawnPrefab(prefabName);
        if (prefab == null)
        {
            Plugin.Log.LogWarning($"[COOP SANDBOX] Prefab not found: {prefabName}");
            return;
        }
        var spawned = UnityEngine.Object.Instantiate(prefab, pos, rot);
        if (spawned == null) return;
        SpawnedObjectsTracker.RegisterSpawnedObject(spawned);
        if (IsHost)
        {
            int assignedIndex = RegisterFreeHostEnemy(spawned, out _, out _);
            int assignedObjId = assignedIndex < 0 ? RegisterSandboxObject(spawned, prefabName) : -1;
            SendPeer(CoopMessage.SandboxSpawn, true, w =>
            {
                w.Write(scene); w.Write(prefabName); w.Write(assignedIndex); w.Write(assignedObjId);
                w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                w.Write(rot.x); w.Write(rot.y); w.Write(rot.z); w.Write(rot.w);
            });
            Plugin.Log.LogInfo($"[COOP SANDBOX] Host fulfilled guest spawn {prefabName} hostIndex={assignedIndex} objId={assignedObjId}");
            return;
        }
        if (hostIndex >= 0)
        {
            string kind = GetEnemyKind(spawned);
            var health = spawned.GetComponentInParent<Health>() ?? spawned.GetComponentInChildren<Health>();
            if (kind != null && health != null && health.TryCast<PlayerHealth>() == null)
            {
                var rootGo = health.gameObject;
                int guestIndex = _nextFreeGuestEnemyId++;
                _freeGuestEnemyIds[rootGo.Pointer] = guestIndex;
                _freeGuestEnemies[guestIndex] = (rootGo, health, kind, HierarchyPath(rootGo.transform));
                AttachGuestEnemyBinding(0, hostIndex, guestIndex, kind, rootGo, health);
            }
        }
        else if (sandboxObjId >= 0)
        {
            RegisterSandboxObject(spawned, prefabName, sandboxObjId);
        }
        Plugin.Log.LogInfo($"[COOP SANDBOX] Guest spawned {prefabName} hostIndex={hostIndex} objId={sandboxObjId}");
    }

    private void AttachGuestEnemyBinding(int wave, int hostIndex, int guestIndex, string name, GameObject enemy, Health health)
    {
        if (enemy == null || health == null) return;
        if (_enemyBindings.TryGetValue(hostIndex, out var existing))
        {
            if (!existing.Dead && existing.GuestEnemy != null) return;
            _enemyBindings.Remove(hostIndex);
            _guestEnemyToHost.Remove(existing.GuestIndex);
        }
        if (_guestEnemyToHost.ContainsKey(guestIndex)) return;
        string kind = NormalizeEnemyKind(name);
        if (kind == null) return;
        PauseEnemyAI(enemy, kind, true);
        health.BlockDamage();
        var binding = new EnemyBinding
        {
            Wave = wave,
            HostIndex = hostIndex,
            GuestIndex = guestIndex,
            Name = name,
            GuestEnemy = enemy,
            GuestHealth = health,
            GuestAnimator = GetEnemyAnimator(enemy, kind)
        };
        _enemyBindings.Add(hostIndex, binding);
        _guestEnemyToHost.Add(guestIndex, hostIndex);
        var animation = kind == "Corpse" ? (Component)enemy.GetComponentInChildren<CorpseAnimation>()
            : kind == "Infantryman" ? (Component)enemy.GetComponentInChildren<InfantrymanAnimation>()
            : kind == "HumanMannequin" ? enemy.GetComponentInChildren<HumanMannequinAnimation>() : null;
        if (animation != null)
        {
            if (kind == "Corpse") enemy.GetComponentInChildren<CorpseAnimation>().enabled = true;
            else if (kind == "Infantryman") enemy.GetComponentInChildren<InfantrymanAnimation>().enabled = true;
            else if (kind == "HumanMannequin") enemy.GetComponentInChildren<HumanMannequinAnimation>().enabled = true;
            _guestAnimationBindings[animation.Pointer] = binding;
        }
        if (binding.GuestAnimator != null) binding.GuestAnimator.enabled = true;
        Plugin.Log.LogInfo($"[COOP ENEMY] Following wave={wave} host={hostIndex} local={guestIndex} type={name}");
    }

    private void SendWaveCandidates()
    {
        string activeScene = ActiveEnemyScene();
        if (activeScene == null) return;
        EnsureEnemySyncScene(activeScene);
        var candidates = new List<(int Index, string Name)>();
        if (_bloodstormManager != null)
        {
            var manager = _bloodstormManager;
            var points = manager.spawnPoints;
            if (points == null || manager._isSpawning || manager._pendingSpawns != 0) return;
            for (int i = 0; i < points.Length && candidates.Count < 48; i++)
            {
                if (_guestEnemyToHost.ContainsKey(i)) continue;
                var point = points[i];
                var enemy = point?.SpawnedEnemy;
                if (enemy != null && point.IsEnemyAlive && IsSupportedEnemy(enemy.name) && CanControlEnemy(enemy, enemy.name))
                    candidates.Add((i, enemy.name));
            }
        }
        else
        {
            CollectFreeSceneEnemies(activeScene, _freeGuestEnemies, _freeGuestEnemyIds, ref _nextFreeGuestEnemyId);
            foreach (var entry in _freeGuestEnemies)
            {
                if (candidates.Count >= 48) break;
                if (_guestEnemyToHost.ContainsKey(entry.Key)) continue;
                var (enemy, health, kind, path) = entry.Value;
                if (enemy == null || health == null || !enemy.activeInHierarchy || health.CurrentHealth <= 0) continue;
                string descriptor = path.Length <= 160 ? $"{kind}|{path}" : kind;
                candidates.Add((entry.Key, descriptor));
            }
        }
        if (candidates.Count == 0) return;
        int wave = ActiveEnemyWave();
        SendPeer(CoopMessage.EnemyCandidates, true, w =>
        {
            w.Write(activeScene); w.Write(wave); w.Write((byte)candidates.Count);
            foreach (var candidate in candidates) { w.Write(candidate.Index); w.Write(candidate.Name); }
        });
    }

    private void BindWaveEnemies(BinaryReader reader)
    {
        string activeScene = ActiveEnemyScene();
        int wave = reader.ReadInt32();
        int count = reader.ReadByte();
        if (activeScene == null || wave != ActiveEnemyWave() || count > 48) return;
        EnsureEnemySyncScene(activeScene);
        if (_bloodstormManager != null)
        {
            var manager = _bloodstormManager;
            var points = manager.spawnPoints;
            if (points == null || manager._isSpawning || manager._pendingSpawns != 0) return;
            for (int i = 0; i < count; i++)
            {
                int guestIndex = reader.ReadInt32();
                string name = reader.ReadString();
                if (guestIndex < 0 || guestIndex >= points.Length || !IsSupportedEnemy(name)) continue;
                EnemyBinding match = null;
                foreach (var existing in _enemyBindings.Values)
                    if (existing.Wave == wave && existing.GuestIndex == guestIndex) { match = existing; break; }
                if (match == null)
                {
                    for (int hostIndex = 0; hostIndex < points.Length; hostIndex++)
                    {
                        if (_enemyBindings.ContainsKey(hostIndex)) continue;
                        var point = points[hostIndex];
                        var enemy = point?.SpawnedEnemy;
                        if (enemy == null || !point.IsEnemyAlive || enemy.name != name || !CanControlEnemy(enemy, name)) continue;
                        match = new EnemyBinding { Wave = wave, HostIndex = hostIndex, GuestIndex = guestIndex,
                            Name = name, HostEnemy = enemy, HostHealth = point.SpawnedEnemyHealth, HostAnimator = GetEnemyAnimator(enemy, name) };
                        _enemyBindings.Add(hostIndex, match);
                        Plugin.Log.LogInfo($"[COOP ENEMY] Bound wave={wave} host={hostIndex} guest={guestIndex} type={name}");
                        break;
                    }
                }
                if (match != null)
                    SendPeer(CoopMessage.EnemyBind, true, w =>
                    {
                        w.Write(activeScene); w.Write(wave); w.Write(match.HostIndex); w.Write(match.GuestIndex); w.Write(match.Name);
                    });
            }
            return;
        }

        CollectFreeSceneEnemies(activeScene, _freeHostEnemies, _freeHostEnemyIds, ref _nextFreeHostEnemyId);
        for (int i = 0; i < count; i++)
        {
            int guestIndex = reader.ReadInt32();
            string descriptor = reader.ReadString();
            int sep = descriptor.IndexOf('|');
            string kind = NormalizeEnemyKind(sep >= 0 ? descriptor.Substring(0, sep) : descriptor);
            string path = sep >= 0 ? descriptor.Substring(sep + 1) : "";
            if (guestIndex < 0 || kind == null) continue;
            EnemyBinding match = null;
            foreach (var existing in _enemyBindings.Values)
                if (existing.Wave == 0 && existing.GuestIndex == guestIndex) { match = existing; break; }
            if (match == null)
            {
                int chosenHost = -1;
                if (!string.IsNullOrEmpty(path))
                {
                    foreach (var entry in _freeHostEnemies)
                    {
                        if (_enemyBindings.ContainsKey(entry.Key)) continue;
                        var (enemy, health, entryKind, entryPath) = entry.Value;
                        if (enemy == null || health == null || !enemy.activeInHierarchy || health.CurrentHealth <= 0) continue;
                        if (entryKind == kind && entryPath == path) { chosenHost = entry.Key; break; }
                    }
                }
                if (chosenHost < 0)
                {
                    foreach (var entry in _freeHostEnemies)
                    {
                        if (_enemyBindings.ContainsKey(entry.Key)) continue;
                        var (enemy, health, entryKind, _) = entry.Value;
                        if (enemy == null || health == null || !enemy.activeInHierarchy || health.CurrentHealth <= 0) continue;
                        if (entryKind == kind) { chosenHost = entry.Key; break; }
                    }
                }
                if (chosenHost >= 0)
                {
                    var (enemy, health, entryKind, _) = _freeHostEnemies[chosenHost];
                    match = new EnemyBinding
                    {
                        Wave = 0,
                        HostIndex = chosenHost,
                        GuestIndex = guestIndex,
                        Name = entryKind,
                        HostEnemy = enemy,
                        HostHealth = health,
                        HostAnimator = GetEnemyAnimator(enemy, entryKind)
                    };
                    _enemyBindings.Add(chosenHost, match);
                    Plugin.Log.LogInfo($"[COOP ENEMY] Bound scene={activeScene} host={chosenHost} guest={guestIndex} type={entryKind}");
                }
            }
            if (match != null)
                SendPeer(CoopMessage.EnemyBind, true, w =>
                {
                    w.Write(activeScene); w.Write(0); w.Write(match.HostIndex); w.Write(match.GuestIndex); w.Write(match.Name);
                });
        }
    }

    private void BindGuestEnemy(BinaryReader reader)
    {
        string activeScene = ActiveEnemyScene();
        int wave = reader.ReadInt32();
        int hostIndex = reader.ReadInt32();
        int guestIndex = reader.ReadInt32();
        string name = reader.ReadString();
        if (activeScene == null || wave != ActiveEnemyWave() || !IsSupportedEnemy(name)
            || _enemyBindings.ContainsKey(hostIndex) || _guestEnemyToHost.ContainsKey(guestIndex)) return;
        EnsureEnemySyncScene(activeScene);
        if (_bloodstormManager != null)
        {
            var points = _bloodstormManager.spawnPoints;
            if (points == null || hostIndex < 0 || hostIndex >= points.Length || guestIndex < 0 || guestIndex >= points.Length) return;
            var point = points[guestIndex];
            var enemy = point?.SpawnedEnemy;
            var health = point?.SpawnedEnemyHealth;
            if (enemy == null || health == null || enemy.name != name || !point.IsEnemyAlive || !CanControlEnemy(enemy, name)) return;
            AttachGuestEnemyBinding(wave, hostIndex, guestIndex, name, enemy, health);
            return;
        }
        if (!_freeGuestEnemies.TryGetValue(guestIndex, out var entry)) return;
        if (entry.Enemy == null || entry.Health == null || !entry.Enemy.activeInHierarchy
            || entry.Health.CurrentHealth <= 0 || NormalizeEnemyKind(entry.Kind) != NormalizeEnemyKind(name)) return;
        AttachGuestEnemyBinding(0, hostIndex, guestIndex, entry.Kind, entry.Enemy, entry.Health);
    }

    private static void ReadEnemyAnimation(EnemyBinding binding, out float speed, out bool flag, out string state)
    {
        speed = 0f; flag = false; state = "";
        if (binding.HostAnimator == null) return;
        try { state = binding.HostAnimator.GetCurrentStateName(0) ?? ""; }
        catch { state = ""; }
        string kind = NormalizeEnemyKind(binding.Name);
        if (kind == "Corpse")
        {
            speed = binding.HostAnimator.GetFloat(CorpseAnimation.VelocityHash);
            flag = binding.HostAnimator.GetBool(CorpseAnimation.IsAgressionHash);
        }
        else if (kind == "Infantryman")
        {
            speed = binding.HostAnimator.GetFloat(InfantrymanAnimation.VelocityHash);
            flag = binding.HostAnimator.GetBool(InfantrymanAnimation.IsShootsHash);
        }
        else if (kind == "HumanMannequin")
        {
            speed = binding.HostAnimator.GetFloat(HumanMannequinAnimation.MoveYHash);
        }
    }

    private void ApplyEnemyAnimation(EnemyBinding binding)
    {
        if (binding.GuestAnimator == null || binding.AnimationFailed) return;
        try
        {
            string kind = NormalizeEnemyKind(binding.Name);
            if (kind == "Corpse")
            {
                binding.GuestAnimator.SetFloat(CorpseAnimation.VelocityHash, binding.AnimationSpeed);
                binding.GuestAnimator.SetBool(CorpseAnimation.IsAgressionHash, binding.AnimationFlag);
            }
            else if (kind == "Infantryman")
            {
                binding.GuestAnimator.SetFloat(InfantrymanAnimation.VelocityHash, binding.AnimationSpeed);
                binding.GuestAnimator.SetBool(InfantrymanAnimation.IsShootsHash, binding.AnimationFlag);
            }
            else if (kind == "HumanMannequin")
            {
                binding.GuestAnimator.SetFloat(HumanMannequinAnimation.MoveYHash, binding.AnimationSpeed);
            }
            if (!binding.StateReplayFailed && !string.IsNullOrEmpty(binding.AnimationState)
                && (binding.AnimationState != binding.AppliedAnimationState
                    || binding.GuestAnimator.GetCurrentStateName(0) != binding.AnimationState))
            {
                try
                {
                    binding.GuestAnimator.PlayState(binding.AnimationState, 0.1f, 0, false, null, 0f);
                    binding.AppliedAnimationState = binding.AnimationState;
                    if (_animationLogCount++ < 8)
                        Plugin.Log.LogInfo($"[COOP ANIM] Enemy {binding.HostIndex} state={binding.AnimationState}");
                }
                catch (Exception ex)
                {
                    binding.StateReplayFailed = true;
                    Plugin.Log.LogWarning($"[COOP ANIM] State replay failed for {binding.HostIndex}: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            binding.AnimationFailed = true;
            Plugin.Log.LogWarning($"[COOP ENEMY] Animation apply failed for {binding.HostIndex}: {ex.Message}");
        }
    }

    public void OnGuestAnimationLateUpdate(Component animation)
    {
        if (IsHost || animation == null || !_guestAnimationBindings.TryGetValue(animation.Pointer, out var binding)
            || !binding.HasState || binding.Dead || binding.GuestEnemy == null) return;
        ApplyEnemyAnimation(binding);
    }

    public void OnProjectilePrepared(ProjectileShoot shooter, GameObject projectileObj, ObjectPool pool)
    {
        if (!IsHost || !_peerReady || shooter == null || projectileObj == null || pool == null) return;
        var projectile = projectileObj.GetComponentInChildren<BaseProjectTile>(true);
        if (projectile != null)
            _preparedProjectiles[projectile.Pointer] = new PreparedProjectile { Shooter = shooter, Pool = pool };
    }

    public void OnHostProjectileLaunched(BaseProjectTile projectile)
    {
        string activeScene = ActiveEnemyScene();
        if (!IsHost || !_peerReady || activeScene == null || projectile == null) return;
        int currentWave = ActiveEnemyWave();
        if (projectile._attacker != null
            && projectile._attacker.GetComponentInParent<PlayerController>() != null) return;
        _preparedProjectiles.TryGetValue(projectile.Pointer, out var prepared);
        _preparedProjectiles.Remove(projectile.Pointer);
        var sourcePool = projectile._myPool ?? prepared?.Pool;
        if (sourcePool == null)
        {
            if (_projectileCaptureMissCount++ < 8)
                Plugin.Log.LogWarning($"[COOP PROJECTILE] Launch without pool: {projectile.name}");
            return;
        }
        foreach (var binding in _enemyBindings.Values)
        {
            if (binding.Dead || binding.Wave != currentWave) continue;
            if (!TryGetHostEnemy(binding, out var enemy, out _, out _)) continue;
            var attacker = projectile._attacker;
            bool attackerMatches = attacker != null && attacker.transform.IsChildOf(enemy.transform);
            var shooters = GetEnemyProjectileShooters(enemy);
            for (int slot = 0; slot < shooters.Count; slot++)
            {
                var shooter = shooters[slot];
                if (shooter == null) continue;
                if (prepared?.Shooter != null && prepared.Shooter.Pointer != shooter.Pointer) continue;
                if (prepared?.Shooter == null && !attackerMatches)
                {
                    bool ownsProjectile = false;
                    var active = shooter._activeProjectiles;
                    if (active != null)
                        for (int i = 0; i < active.Count; i++)
                            if (active[i] != null && active[i].Pointer == projectile.gameObject.Pointer)
                            { ownsProjectile = true; break; }
                    if (!ownsProjectile) continue;
                }
                var prefabs = shooter.projectilePrefabs;
                if (prefabs == null || sourcePool.prefab == null) continue;
                int prefabIndex = -1;
                for (int i = 0; i < prefabs.Count; i++)
                    if (prefabs[i]?.Prefab?.Pointer == sourcePool.prefab.Pointer)
                    { prefabIndex = i; break; }
                if (prefabIndex < 0) continue;
                Vector3 pos = projectile.transform.position;
                Quaternion rot = projectile.transform.rotation;
                Vector3 velocity = projectile.rb != null ? projectile.rb.velocity : Vector3.zero;
                float force = projectile.StoredLaunchForce;
                bool homing = projectile._homingTarget != null;
                float turnSpeed = projectile._homingTurnSpeed;
                float acceleration = projectile._homingAcceleration;
                int wave = binding.Wave, hostIndex = binding.HostIndex, componentSlot = slot;
                bool targetGuest = binding.TargetGuest;
                bool sent = SendPeer(CoopMessage.EnemyProjectileSpawn, true, w =>
                {
                    w.Write(activeScene); w.Write(wave); w.Write(hostIndex);
                    w.Write(componentSlot); w.Write(prefabIndex); w.Write(targetGuest);
                    w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                    w.Write(rot.x); w.Write(rot.y); w.Write(rot.z); w.Write(rot.w);
                    w.Write(velocity.x); w.Write(velocity.y); w.Write(velocity.z);
                    w.Write(force); w.Write(homing); w.Write(turnSpeed); w.Write(acceleration);
                });
                if (_projectileSpawnLogCount++ < 24)
                    Plugin.Log.LogInfo($"[COOP PROJECTILE] Launched wave={wave} enemy={hostIndex} slot={slot} prefab={prefabIndex} speed={velocity.magnitude:0.0} homing={homing} sent={sent}");
                return;
            }
        }
        if (_projectileCaptureMissCount++ < 8)
            Plugin.Log.LogWarning($"[COOP PROJECTILE] Unmatched launch attacker={(projectile._attacker != null ? projectile._attacker.name : "null")} prefab={(sourcePool.prefab != null ? sourcePool.prefab.name : "null")} prepared={(prepared != null)}");
    }

    private void SpawnGuestProjectile(BinaryReader reader)
    {
        int wave = reader.ReadInt32(), hostIndex = reader.ReadInt32();
        int slot = reader.ReadInt32(), prefabIndex = reader.ReadInt32();
        bool targetGuest = reader.ReadBoolean();
        Vector3 pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        Quaternion rot = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        Vector3 velocity = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        float force = reader.ReadSingle();
        bool homing = reader.ReadBoolean();
        float turnSpeed = reader.ReadSingle(), acceleration = reader.ReadSingle();
        if (ActiveEnemyScene() == null || wave != ActiveEnemyWave()
            || !_enemyBindings.TryGetValue(hostIndex, out var binding) || binding.Dead || binding.GuestEnemy == null
            || slot < 0 || slot > 32 || prefabIndex < 0 || prefabIndex > 32
            || !float.IsFinite(pos.x) || !float.IsFinite(pos.y) || !float.IsFinite(pos.z)
            || !float.IsFinite(velocity.x) || !float.IsFinite(velocity.y) || !float.IsFinite(velocity.z)
            || !float.IsFinite(force) || force < 0f || force > 10000f) return;
        var shooters = GetEnemyProjectileShooters(binding.GuestEnemy);
        if (slot >= shooters.Count || shooters[slot] == null)
        {
            LogProjectileSpawnMiss(wave, hostIndex, "shooter slot");
            return;
        }
        var shooter = shooters[slot];
        var prefabs = shooter.projectilePrefabs;
        if (prefabs == null || prefabIndex >= prefabs.Count || prefabs[prefabIndex]?.Prefab == null)
        {
            LogProjectileSpawnMiss(wave, hostIndex, "prefab index");
            return;
        }
        var prefab = prefabs[prefabIndex].Prefab;
        var pool = shooter.GetPoolForPrefab(prefab);
        if (pool == null)
        {
            shooter.InitializePools();
            pool = shooter.GetPoolForPrefab(prefab);
        }
        if (pool == null)
        {
            LogProjectileSpawnMiss(wave, hostIndex, "pool unavailable");
            return;
        }
        var go = pool.Get(pos, rot);
        if (go == null)
        {
            LogProjectileSpawnMiss(wave, hostIndex, "pool empty");
            return;
        }
        shooter.PrepareProjectile(go, pool, force);
        var guestProjectile = go.GetComponentInChildren<BaseProjectTile>();
        if (guestProjectile == null)
        {
            pool.Return(go);
            LogProjectileSpawnMiss(wave, hostIndex, "projectile component missing");
            return;
        }
        guestProjectile.SetAttacker(binding.GuestEnemy);
        shooter.Launch(go);
        guestProjectile.SetAttacker(binding.GuestEnemy);
        guestProjectile.transform.SetPositionAndRotation(pos, rot);
        if (velocity.sqrMagnitude > 0.01f) guestProjectile.SetVelocity(velocity);
        if (homing)
        {
            Transform target = targetGuest ? _localPlayer?.transform : _remoteVisual?.Root?.transform;
            if (target != null) guestProjectile.SetHomingTarget(target, turnSpeed, acceleration);
        }
        if (_projectileSpawnLogCount++ < 24)
            Plugin.Log.LogInfo($"[COOP PROJECTILE] Spawned wave={wave} enemy={hostIndex} slot={slot} prefab={prefabIndex} speed={velocity.magnitude:0.0} homing={homing}");
    }

    private void LogProjectileSpawnMiss(int wave, int hostIndex, string reason)
    {
        if (_projectileCaptureMissCount++ < 16)
            Plugin.Log.LogWarning($"[COOP PROJECTILE] Spawn skipped wave={wave} enemy={hostIndex}: {reason}");
    }

    private static List<ProjectileShoot> GetEnemyProjectileShooters(GameObject enemy)
    {
        var shooters = new List<ProjectileShoot>();
        foreach (var shooter in enemy.GetComponentsInChildren<ProjectileShoot>(true))
            if (shooter != null) shooters.Add(shooter);
        void Add(ProjectileShoot shooter)
        {
            if (shooter == null) return;
            foreach (var existing in shooters)
                if (existing.Pointer == shooter.Pointer) return;
            shooters.Add(shooter);
        }
        Add(enemy.GetComponentInChildren<Infantryman>(true)?.projectileShoot);
        Add(enemy.GetComponentInChildren<ArcDronePatamorph>(true)?.ProjectileShoot);
        Add(enemy.GetComponentInChildren<LineDronePatamorph>(true)?.deathProjectileShoot);
        return shooters;
    }

    private static List<RaycastShoot> GetEnemyRaycastShooters(GameObject enemy)
    {
        var shooters = new List<RaycastShoot>();
        foreach (var shooter in enemy.GetComponentsInChildren<RaycastShoot>(true))
            if (shooter != null) shooters.Add(shooter);
        var line = enemy.GetComponentInChildren<LineDronePatamorph>(true)?.RaycastShoot;
        if (line != null)
        {
            bool found = false;
            foreach (var existing in shooters)
                if (existing.Pointer == line.Pointer) { found = true; break; }
            if (!found) shooters.Add(line);
        }
        return shooters;
    }

    public void OnHostRaycast(RaycastShoot shooter)
    {
        string activeScene = ActiveEnemyScene();
        if (!IsHost || !_peerReady || activeScene == null || shooter == null) return;
        int currentWave = ActiveEnemyWave();
        foreach (var binding in _enemyBindings.Values)
        {
            if (binding.Dead || binding.Wave != currentWave) continue;
            if (!TryGetHostEnemy(binding, out var enemy, out _, out _)) continue;
            var shooters = GetEnemyRaycastShooters(enemy);
            for (int slot = 0; slot < shooters.Count; slot++)
            {
                if (shooters[slot] == null || shooters[slot].Pointer != shooter.Pointer) continue;
                var spawn = shooter.RaycastPoint;
                if (spawn == null) return;
                Vector3 pos = spawn.position;
                Quaternion rot = spawn.rotation;
                int componentSlot = slot;
                SendPeer(CoopMessage.EnemyProjectile, true, w =>
                {
                    w.Write(activeScene); w.Write(binding.Wave); w.Write(binding.HostIndex);
                    w.Write(componentSlot); w.Write((byte)3); w.Write(binding.TargetGuest);
                    w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                    w.Write(rot.x); w.Write(rot.y); w.Write(rot.z); w.Write(rot.w);
                });
                if (_projectileLogCount++ < 8)
                    Plugin.Log.LogInfo($"[COOP PROJECTILE] Sent raycast wave={binding.Wave} enemy={binding.HostIndex} targetGuest={binding.TargetGuest}");
                return;
            }
        }
        if (_projectileCaptureMissCount++ < 8)
            Plugin.Log.LogWarning($"[COOP PROJECTILE] Unmatched raycast shooter={shooter.gameObject.name}");
    }

    public void OnHostMeleeStateEntered(Component owner)
    {
        if (!IsHost || !_peerReady || owner == null || ActiveEnemyScene() == null) return;
        int currentWave = ActiveEnemyWave();
        foreach (var binding in _enemyBindings.Values)
        {
            if (binding.Dead || binding.Wave != currentWave) continue;
            if (TryGetHostEnemy(binding, out var enemy, out _, out _) && owner.transform.IsChildOf(enemy.transform))
            {
                binding.MeleeSwingGeneration++;
                return;
            }
        }
    }

    public void OnHostAreaAttack(AreaRaycastShoot shooter)
    {
        string activeScene = ActiveEnemyScene();
        if (!IsHost || !_peerReady || activeScene == null || shooter == null) return;
        int currentWave = ActiveEnemyWave();
        foreach (var binding in _enemyBindings.Values)
        {
            if (binding.Dead || binding.Wave != currentWave) continue;
            if (!TryGetHostEnemy(binding, out var enemy, out _, out _)) continue;
            var shooters = enemy.GetComponentsInChildren<AreaRaycastShoot>();
            for (int slot = 0; slot < shooters.Length; slot++)
            {
                if (shooters[slot] == null || shooters[slot].Pointer != shooter.Pointer) continue;
                var spawn = shooter.RaycastPoint;
                if (spawn == null) return;
                Vector3 pos = spawn.position;
                bool guestInRange = binding.TargetGuest && _guestTargetProxy != null
                    && shooter.IsTargetInRange(_guestTargetProxy.transform);
                if (binding.TargetGuest && _enemyPlayerHitLogCount++ < 16)
                    Plugin.Log.LogInfo($"[COOP ATTACK] Host melee wave={binding.Wave} enemy={binding.HostIndex} inRange={guestInRange} distance={Vector3.Distance(pos, _remotePlayerPosition):0.0} range={shooter.attackRange:0.0}");
                if (guestInRange)
                {
                    var corpse = enemy.GetComponentInChildren<Corpse>();
                    var infantry = enemy.GetComponentInChildren<Infantryman>();
                    int damage = corpse?.Data?.PunchDamage ?? infantry?.Data?.PunchDamage ?? 0;
                    if (damage > 0 && damage <= 10000)
                    {
                        float now = Time.realtimeSinceStartup;
                        bool sameSwing = binding.MeleeLastAppliedGeneration == binding.MeleeSwingGeneration;
                        if (now - binding.MeleeLastHitAt < 0.15f
                            || (sameSwing && now - binding.MeleeLastHitAt < 0.9f))
                        {
                            if (_suppressedMeleeLogCount++ < 8)
                                Plugin.Log.LogInfo($"[COOP ATTACK] Suppressed repeat wave={binding.Wave} enemy={binding.HostIndex} swing={binding.MeleeSwingGeneration}");
                            return;
                        }
                        int wave = binding.Wave, hostIndex = binding.HostIndex;
                        bool sent = SendPeer(CoopMessage.EnemyPlayerDamage, true, w =>
                        {
                            w.Write(activeScene); w.Write(wave); w.Write(hostIndex); w.Write(damage);
                        });
                        if (!sent) return;
                        binding.MeleeLastHitAt = now;
                        binding.MeleeLastAppliedGeneration = binding.MeleeSwingGeneration;
                        if (_enemyPlayerHitLogCount++ < 16)
                            Plugin.Log.LogInfo($"[COOP ATTACK] Host melee hit guest wave={wave} enemy={hostIndex} damage={damage}");
                    }
                }
                return;
            }
        }
    }

    private void HandleEnemyProjectile(BinaryReader reader)
    {
        int wave = reader.ReadInt32();
        int hostIndex = reader.ReadInt32();
        int slot = reader.ReadInt32();
        byte kind = reader.ReadByte();
        bool targetGuest = reader.ReadBoolean();
        Vector3 pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        Quaternion rot = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        if (kind < 1 || kind > 8 || slot < 0 || slot > 32
            || !float.IsFinite(pos.x) || !float.IsFinite(pos.y) || !float.IsFinite(pos.z)
            || ActiveEnemyScene() == null || wave != ActiveEnemyWave()
            || !_enemyBindings.TryGetValue(hostIndex, out var binding) || binding.Dead || binding.GuestEnemy == null) return;
        var projectiles = kind == 3 || kind == 8 ? null : binding.GuestEnemy.GetComponentsInChildren<ProjectileShoot>();
        var raycasts = kind == 3 ? GetEnemyRaycastShooters(binding.GuestEnemy) : null;
        var areas = kind == 8 ? binding.GuestEnemy.GetComponentsInChildren<AreaRaycastShoot>() : null;
        if (slot < 0 || (kind == 3 ? slot >= raycasts.Count || raycasts[slot] == null
            : kind == 8 ? slot >= areas.Length || areas[slot] == null
            : slot >= projectiles.Length || projectiles[slot] == null))
        {
            LogProjectileSpawnMiss(wave, hostIndex, $"legacy kind={kind} slot={slot}");
            return;
        }
        var shooter = kind == 3 || kind == 8 ? null : projectiles[slot];
        var raycast = kind == 3 ? raycasts[slot] : null;
        var area = kind == 8 ? areas[slot] : null;
        var spawn = kind == 3 ? raycast.RaycastPoint : kind == 8 ? area.RaycastPoint : shooter.ShootPoint;
        if (spawn == null) return;
        Vector3 oldPos = spawn.position;
        Quaternion oldRot = spawn.rotation;
        try
        {
            spawn.position = pos;
            spawn.rotation = rot;
            if (kind == 1) shooter.ShootSingle();
            else if (kind == 2)
            {
                Transform target = targetGuest ? _localPlayer?.transform : _remoteVisual?.Root?.transform;
                if (target != null) shooter.ShootHoming(target);
            }
            else if (kind == 3) raycast.UseRaycast();
            else if (kind == 4) shooter.ShootCircle();
            else if (kind == 5) shooter.ShootSquare();
            else if (kind == 6) shooter.ShootCircleRadial();
            else if (kind == 7) shooter.ShootSquareRadial();
            // Melee damage is resolved by the host and delivered as EnemyPlayerDamage.
            if (_projectileLogCount++ < 8)
                Plugin.Log.LogInfo($"[COOP PROJECTILE] Replayed wave={wave} enemy={hostIndex} kind={kind} targetGuest={targetGuest}");
        }
        finally
        {
            spawn.position = oldPos;
            spawn.rotation = oldRot;
        }
    }

    private void ApplyHostEnemyDamage(BinaryReader reader)
    {
        int wave = reader.ReadInt32(), hostIndex = reader.ReadInt32(), damage = reader.ReadInt32();
        if (ActiveEnemyScene() == null || wave != ActiveEnemyWave()
            || damage <= 0 || damage > 10000 || _localHealth == null || _localHealth.IsDead
            || !_enemyBindings.TryGetValue(hostIndex, out var binding) || binding.Dead) return;
        int before = _localHealth.CurrentHealth;
        _applyingRemoteMeleeDamage = true;
        try { _localHealth.Damage(damage, binding.GuestEnemy); }
        finally { _applyingRemoteMeleeDamage = false; }
        if (_enemyPlayerHitLogCount++ < 16)
            Plugin.Log.LogInfo($"[COOP ATTACK] Guest melee damage wave={wave} enemy={hostIndex} base={damage} delta={before - _localHealth.CurrentHealth}");
    }

    public int CaptureLocalHealthBefore(Health health)
    {
        return _localHealth != null && health != null && health.Pointer == _localHealth.Pointer
            ? _localHealth.CurrentHealth : -1;
    }

    public void OnLocalPlayerDamage(Health health, int rawDamage, GameObject source, int before)
    {
        if (before < 0 || _localHealth == null || health == null || health.Pointer != _localHealth.Pointer
            || _sessionScene == null || _bloodstormManager == null) return;
        int delta = before - _localHealth.CurrentHealth;
        if (delta <= 0) return;
        int wave = _bloodstormManager.CurrentWave;
        if (_playerDamageLogWave != wave) { _playerDamageLogWave = wave; _playerDamageLogCount = 0; }
        if (_playerDamageLogCount++ < 40)
            Plugin.Log.LogInfo($"[COOP DAMAGE] wave={wave} frame={Time.frameCount} raw={rawDamage} delta={delta} source={(source != null ? source.name : "null")} coopMelee={_applyingRemoteMeleeDamage}");
    }

    private void UpdateEnemyTargets()
    {
        string activeScene = ActiveEnemyScene();
        if (!IsHost || !_peerReady || activeScene == null || _localPlayer == null
            || !_hasRemotePosition || Time.realtimeSinceStartup - _remotePositionTime > 0.5f
            || _partnerDead) return;
        int currentWave = ActiveEnemyWave();
        Transform host = _localPlayer.transform;
        if (_guestTargetProxy == null && _localHealth != null)
        {
            _guestTargetProxy = new GameObject("CoopGuestTargetProxy");
            _guestTargetProxy.layer = 2; // Keep the AI body out of weapon raycasts.
            _guestTargetProxy.transform.SetParent(_localHealth.transform, false);
            var body = _guestTargetProxy.AddComponent<CharacterController>();
            body.height = 1.8f;
            body.radius = 0.35f;
            body.center = Vector3.up * 0.9f;
            body.detectCollisions = false;
            _guestTargetBody = body;
        }
        if (_guestTargetProxy == null) return;
        float age = Mathf.Clamp(Time.realtimeSinceStartup - _remotePositionTime, 0f, 0.12f);
        Vector3 desiredPosition = _remotePlayerPosition + _remotePlayerVelocity * age;
        Vector3 movement = desiredPosition - _guestTargetProxy.transform.position;
        if (movement.sqrMagnitude > 16f || _guestTargetBody == null)
            _guestTargetProxy.transform.position = desiredPosition;
        else
        {
            _guestTargetBody.Move(movement);
            if (Vector3.Distance(_guestTargetProxy.transform.position, desiredPosition) > 0.75f)
                _guestTargetProxy.transform.position = desiredPosition;
        }
        Transform guest = _guestTargetProxy.transform;
        _enemyTargetTimer += Time.unscaledDeltaTime;
        if (_enemyTargetTimer < 0.15f) return;
        _enemyTargetTimer = 0f;
        foreach (var binding in _enemyBindings.Values)
        {
            if (binding.Dead || binding.Wave != currentWave) continue;
            if (!TryGetHostEnemy(binding, out var enemy, out _, out _)) continue;
            try
            {
                var corpse = enemy.GetComponentInChildren<Corpse>();
                var infantry = enemy.GetComponentInChildren<Infantryman>();
                var drone = enemy.GetComponentInChildren<ArcDronePatamorph>();
                var sniper = enemy.GetComponentInChildren<LineDronePatamorph>();
                var mannequin = enemy.GetComponentInChildren<HumanMannequin>();
                if (mannequin != null)
                {
                    float hDist = (enemy.transform.position - host.position).sqrMagnitude;
                    float gDist = (enemy.transform.position - guest.position).sqrMagnitude;
                    Transform nearest = gDist < hDist ? guest : host;
                    if (mannequin.Threat != null && mannequin.Threat.Pointer != nearest.Pointer)
                        mannequin._Threat_k__BackingField = nearest;
                    continue;
                }
                var vision = corpse != null ? corpse.Vision : infantry != null ? infantry.Vision
                    : drone != null ? drone.Vision : sniper != null ? sniper.Vision : null;
                if (vision == null || vision.VisionData == null) continue;
                float hostDistance = (enemy.transform.position - host.position).sqrMagnitude;
                float guestDistance = (enemy.transform.position - guest.position).sqrMagnitude;
                Transform eye = vision.eyePoint != null ? vision.eyePoint : enemy.transform;
                bool hostVisible = IsCoopTargetVisible(eye, host.position, vision.VisionData, vision.obstacleMask);
                bool guestVisible = IsCoopTargetVisible(eye, guest.position, vision.VisionData, vision.obstacleMask);
                if (!binding.TargetAssigned && !hostVisible && !guestVisible) continue;
                bool desiredGuest = guestVisible && (!hostVisible ||
                    (sniper != null ? guestDistance > hostDistance : guestDistance < hostDistance));
                if (corpse != null && binding.TargetAssigned) desiredGuest = binding.TargetGuest;
                if (binding.TargetAssigned && corpse == null && desiredGuest != binding.TargetGuest)
                {
                    bool currentVisible = binding.TargetGuest ? guestVisible : hostVisible;
                    float distanceDifference = Mathf.Abs(Mathf.Sqrt(guestDistance) - Mathf.Sqrt(hostDistance));
                    if (currentVisible && (Time.realtimeSinceStartup - binding.TargetChangedAt < 1.5f
                        || distanceDifference < 1.75f)) desiredGuest = binding.TargetGuest;
                }
                if (!binding.TargetAssigned || desiredGuest != binding.TargetGuest)
                {
                    binding.TargetAssigned = true;
                    binding.TargetGuest = desiredGuest;
                    binding.TargetChangedAt = Time.realtimeSinceStartup;
                    Plugin.Log.LogInfo($"[COOP TARGET] Wave {binding.Wave} enemy {binding.HostIndex} ({binding.Name}) chose {(desiredGuest ? "guest" : "host")} visible={hostVisible}/{guestVisible}");
                }
                Transform selected = binding.TargetGuest ? guest : host;
                if (vision.CurrentTarget == null || vision.CurrentTarget.Pointer != selected.Pointer)
                    vision.SetTarget(selected);
                if (binding.TargetGuest && (vision.CurrentTarget == null || vision.CurrentTarget.Pointer != guest.Pointer))
                {
                    binding.TargetGuest = false;
                    vision.SetTarget(host);
                    if (!binding.TargetRejected)
                    {
                        binding.TargetRejected = true;
                        Plugin.Log.LogWarning($"[COOP TARGET] Enemy {binding.HostIndex} rejected guest visual; using host");
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[COOP TARGET] Enemy {binding.HostIndex}: {ex.Message}");
            }
        }
    }

    private static bool IsCoopTargetVisible(Transform eye, Vector3 feet,
        EnemyVisionWithSuspicionData data, LayerMask obstacles)
    {
        Vector3 target = feet + Vector3.up;
        Vector3 offset = target - eye.position;
        if (offset.sqrMagnitude > data.ViewRadius * data.ViewRadius) return false;
        if (offset.sqrMagnitude > data.ProximityRadius * data.ProximityRadius)
        {
            Vector3 local = Quaternion.Inverse(eye.rotation) * offset;
            if (local.z <= 0f) return false;
            float horizontal = Mathf.Abs(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg);
            float vertical = Mathf.Abs(Mathf.Atan2(local.y, local.z) * Mathf.Rad2Deg);
            if ((data.HorizontalFOV > 0f && horizontal > data.HorizontalFOV * 0.5f)
                || (data.VerticalFOV > 0f && vertical > data.VerticalFOV * 0.5f)) return false;
        }
        return !Physics.Linecast(eye.position, target, obstacles.value);
    }

    private void SendBoundEnemyState()
    {
        string activeScene = ActiveEnemyScene();
        if (!_peerReady || activeScene == null)
        {
            if (_enemySyncScene != null && _bloodstormManager == null) EnsureEnemySyncScene(null);
            return;
        }
        if (_bloodstormManager != null && (!_localSceneLoaded || _bloodstormManager.CurrentWave < 1)) return;
        EnsureEnemySyncScene(activeScene);
        if (!IsHost)
        {
            _enemyCandidateTimer += Time.unscaledDeltaTime;
            if (_enemyCandidateTimer >= 1f) { _enemyCandidateTimer = 0f; SendWaveCandidates(); }
            return;
        }
        if (_enemyBindings.Count == 0) return;
        _enemyStateTimer += Time.unscaledDeltaTime;
        _enemyReliableTimer += Time.unscaledDeltaTime;
        if (_enemyStateTimer < 0.05f) return;
        _enemyStateTimer = 0f;
        bool reliable = _enemyReliableTimer >= 0.5f;
        if (reliable) _enemyReliableTimer = 0f;
        int currentWave = ActiveEnemyWave();
        var bindings = new List<EnemyBinding>(_enemyBindings.Values);
        for (int offset = 0; offset < bindings.Count; offset += 16)
        {
            int start = offset;
            int count = Math.Min(16, bindings.Count - start);
            SendPeer(CoopMessage.EnemyState, reliable, w =>
            {
                w.Write(activeScene); w.Write(currentWave); w.Write((byte)count);
                for (int i = start; i < start + count; i++)
                {
                    var binding = bindings[i];
                    TryGetHostEnemy(binding, out var enemy, out var health, out bool alive);
                    Vector3 pos = alive ? enemy.transform.position : Vector3.zero;
                    float yaw = alive ? enemy.transform.eulerAngles.y : 0f;
                    int hp = alive ? health.CurrentHealth : 0;
                    float speed = 0f; bool flag = false; string state = "";
                    if (alive && !binding.AnimationFailed)
                    {
                        try { ReadEnemyAnimation(binding, out speed, out flag, out state); }
                        catch (Exception ex)
                        {
                            binding.AnimationFailed = true;
                            Plugin.Log.LogWarning($"[COOP ENEMY] Animation read failed for {binding.HostIndex}: {ex.Message}");
                        }
                    }
                    if (alive)
                    {
                        float now = Time.realtimeSinceStartup;
                        if (binding.HasLastHostPosition && speed < 0.05f)
                        {
                            float seconds = now - binding.LastHostTime;
                            if (seconds > 0.001f)
                            {
                                Vector3 travel = pos - binding.LastHostPosition;
                                travel.y = 0f;
                                speed = Mathf.Clamp(travel.magnitude / seconds, 0f, 8f);
                            }
                        }
                        binding.LastHostPosition = pos;
                        binding.LastHostTime = now;
                        binding.HasLastHostPosition = true;
                    }
                    w.Write(binding.HostIndex); w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                    w.Write(yaw); w.Write(hp); w.Write(alive); w.Write(speed); w.Write(flag);
                    w.Write(binding.TargetGuest);
                    w.Write(state.Length <= 64 ? state : "");
                    if (!alive && !binding.Dead)
                    {
                        binding.Dead = true;
                        Plugin.Log.LogInfo($"[COOP ENEMY] Host enemy wave={binding.Wave} id={binding.HostIndex} died");
                    }
                }
            });
        }
    }

    private void ApplyBoundEnemyState(BinaryReader reader)
    {
        int wave = reader.ReadInt32();
        int count = reader.ReadByte();
        if (count > 16 || ActiveEnemyScene() == null || wave != ActiveEnemyWave()) return;
        for (int i = 0; i < count; i++)
        {
            int hostIndex = reader.ReadInt32();
            Vector3 pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            float yaw = reader.ReadSingle();
            int hp = reader.ReadInt32();
            bool alive = reader.ReadBoolean();
            float speed = reader.ReadSingle();
            bool flag = reader.ReadBoolean();
            bool targetGuest = reader.ReadBoolean();
            string state = reader.ReadString();
            if (state.Length > 64) return;
            if (!_enemyBindings.TryGetValue(hostIndex, out var binding) || binding.Dead) continue;
            if (binding.GuestEnemy == null || binding.GuestHealth == null) { binding.Dead = true; continue; }
            if (!alive)
            {
                if (!binding.DamageUnblocked) { binding.GuestHealth.UnblockDamage(); binding.DamageUnblocked = true; }
                binding.GuestHealth.Damage(Math.Max(10000, binding.GuestHealth.CurrentHealth + 1000), _localPlayer?.gameObject);
                if (binding.GuestHealth.CurrentHealth <= 0)
                {
                    binding.Dead = true;
                    Plugin.Log.LogInfo($"[COOP ENEMY] Local enemy wave={wave} id={hostIndex} died with host");
                }
                continue;
            }
            binding.TargetPosition = pos; binding.TargetYaw = yaw;
            binding.AnimationSpeed = speed; binding.AnimationFlag = flag;
            binding.TargetGuest = targetGuest;
            binding.AnimationState = state;
            binding.HasState = true;
            if (hp > 0) binding.GuestHealth.currentHealth = hp;
        }
    }

    private void ReleaseGuestEnemy()
    {
        foreach (var binding in _enemyBindings.Values)
        {
            if (binding.GuestEnemy == null || binding.Dead) continue;
            try
            {
                if (!binding.DamageUnblocked) binding.GuestHealth?.UnblockDamage();
                PauseEnemyAI(binding.GuestEnemy, binding.Name, false);
            }
            catch (Exception ex) { Plugin.Log.LogWarning($"[COOP ENEMY] Release {binding.HostIndex}: {ex.Message}"); }
        }
        _enemyBindings.Clear();
        _guestAnimationBindings.Clear();
        _guestEnemyToHost.Clear();
        _freeHostEnemies.Clear();
        _freeHostEnemyIds.Clear();
        _freeGuestEnemies.Clear();
        _freeGuestEnemyIds.Clear();
        _nextFreeHostEnemyId = 0;
        _nextFreeGuestEnemyId = 0;
        _sandboxObjects.Clear();
        _sandboxObjectIds.Clear();
        _sandboxObjectTargets.Clear();
        _sandboxLastSentPose.Clear();
        _nextSandboxObjectId = 0;
        _localMoveTool = null;
        _moveToolSearchAt = 0f;
        _lastGrabbedSandboxId = -1;
        _lastEnemyStateSequence = 0;
    }

    private void LogEnemyLayout()
    {
        if (!_localSceneLoaded || _sessionScene == null) return;
        var manager = _bloodstormManager;
        if (manager == null || manager.CurrentWave < 1 || manager.CurrentWave == _lastLoggedLayoutWave
            || manager._isSpawning || manager._pendingSpawns != 0 || manager.CurrentAliveEnemiesCount == 0) return;
        _lastLoggedLayoutWave = manager.CurrentWave;
        _loggedShotMismatches.Clear();
        try
        {
            var points = manager.spawnPoints;
            if (points == null) return;
            var layout = new StringBuilder();
            for (int i = 0; i < points.Length; i++)
            {
                var enemy = points[i]?.SpawnedEnemy;
                if (enemy != null)
                {
                    if (layout.Length > 0) layout.Append(", ");
                    layout.Append(i).Append(':').Append(enemy.name);
                }
            }
            Plugin.Log.LogInfo($"[COOP ENEMY] Wave {manager.CurrentWave}: {layout}");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[COOP ENEMY] Layout inspect failed: {ex.Message}");
        }
    }

    public bool MayActivateEvent(BloodstormEventManager manager)
    {
        if (_sessionScene == null || _currentSceneName != _sessionScene) return true;
        if (!IsHost) return _allowEventActivation;
        string eventName = manager._scheduledEvent?.EventData?.name;
        if (!string.IsNullOrEmpty(eventName))
        {
            if (!SendPeer(CoopMessage.EventStart, true, w => w.Write(eventName)))
                _pendingHostEventStart = eventName;
            Plugin.Log.LogInfo($"[COOP EVENT] Host activating {eventName}");
        }
        return true;
    }

    public bool MayStopEvent(BloodstormEventManager manager)
    {
        if (_sessionScene == null || _currentSceneName != _sessionScene || !manager.gameObject.activeInHierarchy) return true;
        if (!IsHost) return _allowEventStop;
        if (!SendPeer(CoopMessage.EventStop, true))
            _pendingHostEventStop = true;
        Plugin.Log.LogInfo("[COOP EVENT] Host stopping event");
        return true;
    }

    private void RetryHostEventSignals()
    {
        if (!IsHost || (_pendingHostEventStart == null && !_pendingHostEventStop)) return;
        _eventRetryTimer += Time.unscaledDeltaTime;
        if (_eventRetryTimer < 1f) return;
        _eventRetryTimer = 0f;
        if (_pendingHostEventStart != null && SendPeer(CoopMessage.EventStart, true, w => w.Write(_pendingHostEventStart)))
            _pendingHostEventStart = null;
        if (_pendingHostEventStart == null && _pendingHostEventStop && SendPeer(CoopMessage.EventStop, true))
            _pendingHostEventStop = false;
    }

    private void SyncEventState()
    {
        if (!_localSceneLoaded || _sessionScene == null || _currentSceneName != _sessionScene) return;
        if (_eventManager == null)
            _eventManager = UnityEngine.Object.FindObjectOfType<BloodstormEventManager>();
        if (_eventManager == null) return;

        _eventStateTimer += Time.unscaledDeltaTime;
        if (_eventStateTimer < 0.5f) return;
        _eventStateTimer = 0f;

        if (IsHost)
        {
            string active = _eventManager._activeEvent?.EventData?.name ?? "";
            if (_hostEventName != active)
            {
                _hostEventName = active;
                Plugin.Log.LogInfo($"[COOP EVENT] Host state: {(active.Length == 0 ? "none" : active)}");
            }
            int wave = _bloodstormManager != null ? _bloodstormManager.CurrentWave : 0;
            SendPeer(CoopMessage.EventState, false, w => { w.Write(_sessionScene); w.Write(wave); w.Write(active); });
            return;
        }

        if (!_hasAuthoritativeEventState || (_bloodstormManager != null && _bloodstormManager.CurrentWave < _desiredEventWave)) return;
        string local = _eventManager._activeEvent?.EventData?.name ?? "";
        if (local == _desiredEventName) return;
        if (local.Length != 0)
        {
            _pendingEventName = null;
            _pendingEventStop = true;
        }
        else if (_desiredEventName.Length != 0)
        {
            _pendingEventName = _desiredEventName;
            _eventMissingLogged = false;
        }
    }

    private void ApplyPendingEvent()
    {
        if (IsHost || !_localSceneLoaded || _sessionScene == null || (_pendingEventName == null && !_pendingEventStop)) return;
        var manager = _eventManager != null ? _eventManager : UnityEngine.Object.FindObjectOfType<BloodstormEventManager>();
        if (manager == null) return;
        if (_pendingEventName != null)
        {
            BloodstormEvent selected = null;
            var events = manager.foundEvents;
            if (events != null)
            {
                for (int i = 0; i < events.Count; i++)
                {
                    var candidate = events[i];
                    if (candidate?.EventData?.name == _pendingEventName)
                    {
                        selected = candidate;
                        break;
                    }
                }
            }
            if (selected == null)
            {
                if (!_eventMissingLogged)
                {
                    Plugin.Log.LogWarning($"[COOP EVENT] Event not found locally: {_pendingEventName}");
                    _eventMissingLogged = true;
                }
            }
            else
            {
                manager._scheduledEvent = selected;
                _allowEventActivation = true;
                try { manager.ActivateScheduledEvent(); }
                finally { _allowEventActivation = false; }
                Plugin.Log.LogInfo($"[COOP EVENT] Guest activated {_pendingEventName}");
                _pendingEventName = null;
            }
        }
        if (_pendingEventStop && _pendingEventName == null)
        {
            _pendingEventStop = false;
            _allowEventStop = true;
            try { manager.StopCurrentEvent(); }
            finally { _allowEventStop = false; }
            Plugin.Log.LogInfo("[COOP EVENT] Guest stopped event");
        }
    }

    private void SendTransformPacket()
    {
        Vector3 pos = GetGroundedPosition();
        Camera view = Camera.main;
        float yaw = view != null ? view.transform.eulerAngles.y : _localPlayer.transform.eulerAngles.y;
        float pitch = view != null ? view.transform.eulerAngles.x : (_localNeck != null ? _localNeck.localEulerAngles.x : 0f);
        SendPeer(CoopMessage.Transform, false, writer =>
        {
            writer.Write(SceneManager.GetActiveScene().name);
            writer.Write(pos.x); writer.Write(pos.y); writer.Write(pos.z);
            writer.Write(yaw); writer.Write(pitch);
            writer.Write(_localPlayer.IsSit); writer.Write(_localPlayer.IsRunning);
            writer.Write(_localPlayer.IsGrounded);
            writer.Write(IsLocalFlashlightOn());
        });
    }

    private PlayerFlashlight ResolveLocalFlashlight()
    {
        if (_localFlashlight != null) return _localFlashlight;
        if (_localPlayer == null || Time.realtimeSinceStartup < _flashlightSearchAt) return null;
        _flashlightSearchAt = Time.realtimeSinceStartup + 2f;
        // The flashlight can sit on an inactive camera/hands object, or outside the PlayerController hierarchy.
        _localFlashlight = _localPlayer.GetComponentInChildren<PlayerFlashlight>(true)
            ?? UnityEngine.Object.FindObjectOfType<PlayerFlashlight>();
        if (_localFlashlight != null)
        {
            Plugin.Log.LogInfo($"[COOP LIGHT] Local flashlight found: {_localFlashlight.gameObject.name}");
            _remoteVisual?.ConfigureFlashlight(_localFlashlight);
        }
        return _localFlashlight;
    }

    private bool IsLocalFlashlightOn()
    {
        var flashlight = ResolveLocalFlashlight();
        if (flashlight == null) return false;
        try { return flashlight.IsOn || flashlight._isOn; }
        catch
        {
            var light = flashlight.spotLight;
            return light != null && light.enabled && light.intensity > 0.01f && light.gameObject.activeInHierarchy;
        }
    }

    private void SendLocalPlayerState()
    {
        if (_localHealth == null) return;
        int health = _localHealth.CurrentHealth;
        bool dead = _localHealth.IsDead;
        if (dead) OnLocalPlayerDeath(_localHealth);
        string scene = SceneManager.GetActiveScene().name;
        SendPeer(CoopMessage.PlayerState, false, writer =>
        {
            writer.Write(scene);
            writer.Write(health);
            writer.Write(dead);
        });
    }

    public void CaptureLocalWeaponAim(BaseWeapon weapon)
    {
        if (!_peerReady || weapon == null || _localPlayer == null) return;
        Camera cam = Camera.main;
        _capturedWeapon = weapon.Pointer;
        _capturedAimOrigin = cam != null ? cam.transform.position : _localPlayer.transform.position + Vector3.up * 1.5f;
        _capturedAimDirection = cam != null ? cam.transform.forward : _localPlayer.transform.forward;
    }

    public void OnGuestActualEnemyHit(Health health, int damage, GameObject damagedBy,
        Vector3 hitPoint, Vector3 hitNormal, bool hasHitData)
    {
        string activeScene = ActiveEnemyScene();
        if (IsHost || !_peerReady || activeScene == null
            || _localPlayer == null || health == null || damage <= 0 || damage > 10000) return;
        int currentWave = ActiveEnemyWave();
        EnemyBinding match = null;
        foreach (var binding in _enemyBindings.Values)
        {
            if (binding.GuestHealth != null && binding.GuestHealth.Pointer == health.Pointer
                && binding.Wave == currentWave && !binding.Dead && !binding.DamageUnblocked)
            { match = binding; break; }
        }
        if (match == null) return;
        bool localSource = damagedBy != null && (damagedBy.transform == _localPlayer.transform
            || damagedBy.transform.IsChildOf(_localPlayer.transform));
        if (!localSource)
        {
            if (_rejectedHitLogCount++ < 8)
                Plugin.Log.LogWarning($"[COOP HIT] Ignored damage source={(damagedBy != null ? damagedBy.name : "null")} enemy={match.HostIndex}");
            return;
        }
        int wave = match.Wave, hostIndex = match.HostIndex, guestIndex = match.GuestIndex;
        SendPeer(CoopMessage.EnemyHit, true, w =>
        {
            w.Write(activeScene); w.Write(wave); w.Write(hostIndex); w.Write(guestIndex); w.Write(damage);
            w.Write(hasHitData);
            w.Write(hitPoint.x); w.Write(hitPoint.y); w.Write(hitPoint.z);
            w.Write(hitNormal.x); w.Write(hitNormal.y); w.Write(hitNormal.z);
        });
        if (_actualHitLogCount++ < 20)
            Plugin.Log.LogInfo($"[COOP HIT] Guest sent wave={wave} enemy={hostIndex} base={damage} source={damagedBy.name}");
    }

    private void ApplyGuestEnemyHit(BinaryReader reader)
    {
        int wave = reader.ReadInt32(), hostIndex = reader.ReadInt32(), guestIndex = reader.ReadInt32();
        int damage = reader.ReadInt32();
        bool hasHitData = reader.ReadBoolean();
        Vector3 hitPoint = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        Vector3 hitNormal = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        if (ActiveEnemyScene() == null || wave != ActiveEnemyWave()
            || damage <= 0 || damage > 10000 || !float.IsFinite(hitPoint.x) || !float.IsFinite(hitPoint.y)
            || !float.IsFinite(hitPoint.z) || !_enemyBindings.TryGetValue(hostIndex, out var binding)
            || binding.GuestIndex != guestIndex || binding.Dead) return;
        if (!TryGetHostEnemy(binding, out var enemy, out var health, out bool alive) || !alive) return;
        if (_bloodstormManager != null && enemy.name != binding.Name) return;
        int before = health.CurrentHealth;
        if (hasHitData) health.Damage(damage, _localPlayer?.gameObject, hitPoint, hitNormal);
        else health.Damage(damage, _localPlayer?.gameObject);
        if (_actualHitLogCount++ < 20)
            Plugin.Log.LogInfo($"[COOP HIT] Host applied wave={wave} enemy={hostIndex} base={damage} delta={before - health.CurrentHealth}");
    }

    public void OnLocalWeaponShoot(BaseWeapon weapon)
    {
        if (!_peerReady || _localPlayer == null) return;
        Camera cam = Camera.main;
        bool captured = weapon != null && _capturedWeapon == weapon.Pointer;
        Vector3 origin = captured ? _capturedAimOrigin
            : cam != null ? cam.transform.position : _localPlayer.transform.position + Vector3.up * 1.5f;
        Vector3 dir = captured ? _capturedAimDirection
            : cam != null ? cam.transform.forward : _localPlayer.transform.forward;
        _capturedWeapon = IntPtr.Zero;
        Vector3 hitPoint = origin + dir * 60f;
        int targetIndex = -1;
        int bodyIndex = -1;
        string targetName = "";
        int damage = weapon != null ? weapon.GetCurrentDamage() : 20;
        var healthType = typeof(PlayerHealth).BaseType;
        var il2CppType = healthType != null ? Il2CppType.From(healthType) : null;
        if (Physics.Raycast(origin, dir, out RaycastHit hit, 120f))
        {
            hitPoint = hit.point;
            if (hit.collider != null && il2CppType != null)
            {
                var body = hit.collider.GetComponentInParent<BodyHealth>();
                var health = body != null ? body.Health : hit.collider.GetComponentInParent(il2CppType);
                if (health != null && health.TryCast<PlayerHealth>() == null && _bloodstormManager != null)
                {
                    var points = _bloodstormManager.spawnPoints;
                    if (points != null)
                    {
                        for (int i = 0; i < points.Length; i++)
                        {
                            var point = points[i];
                            if (point?.SpawnedEnemyHealth != null && point.SpawnedEnemyHealth.Pointer == health.Pointer)
                            {
                                targetIndex = i;
                                targetName = point.SpawnedEnemy?.name ?? "";
                                if (body != null && point.SpawnedEnemy != null)
                                {
                                    var bodies = point.SpawnedEnemy.GetComponentsInChildren<BodyHealth>();
                                    for (int j = 0; j < bodies.Length; j++)
                                        if (bodies[j] != null && bodies[j].Pointer == body.Pointer) { bodyIndex = j; break; }
                                }
                                break;
                            }
                        }
                    }
                }
            }
        }
        if (!IsHost && _bloodstormManager != null && _guestEnemyToHost.TryGetValue(targetIndex, out int hostIndex))
            targetIndex = hostIndex;
        if (_outgoingShotLogCount++ < 12)
            Plugin.Log.LogInfo($"[COOP SHOT] Visual target={targetIndex} body={bodyIndex} aimBeforeRecoil={captured}");
        SendPeer(CoopMessage.Shot, true, writer =>
        {
            writer.Write(SceneManager.GetActiveScene().name);
            writer.Write(hitPoint.x); writer.Write(hitPoint.y); writer.Write(hitPoint.z);
            writer.Write(-1); writer.Write(""); writer.Write(0); writer.Write(-1);
        });
    }

    private void HandleRemoteShot(Vector3 hitPoint, int targetIndex, string targetName, int damage, int bodyIndex)
    {
        _remoteVisual?.PlayShot();
        Vector3 startPos = _remoteVisual != null && _remoteVisual.Root != null
            ? _remoteVisual.Root.transform.position + Vector3.up * 1.4f + _remoteVisual.Root.transform.forward * 0.4f
            : hitPoint - Vector3.forward;

        // 1. Візуальний трасер пострілу напарника + спалах
        var tracerGo = new GameObject("CoopRemoteTracer");
        var lr = tracerGo.AddComponent<LineRenderer>();
        lr.positionCount = 2;
        lr.SetPosition(0, startPos);
        lr.SetPosition(1, hitPoint);
        lr.startWidth = 0.045f;
        lr.endWidth = 0.02f;
        var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
        if (shader != null)
        {
            lr.material = new Material(shader);
            lr.material.color = new Color(1f, 0.78f, 0.2f, 1f);
        }

        var light = tracerGo.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(1f, 0.7f, 0.2f);
        light.range = 4f;
        light.intensity = 4f;
        tracerGo.transform.position = startPos;

        var fade = tracerGo.AddComponent<TracerFade>();
        fade.Line = lr;
        fade.MuzzleLight = light;

        // 2. Фізичний поштовх по об'єктах у точці влучання
        var cols = Physics.OverlapSphere(hitPoint, 0.4f);
        foreach (var col in cols)
        {
            if (col == null) continue;
            if (col.attachedRigidbody != null && !col.attachedRigidbody.isKinematic)
            {
                Vector3 impulseDir = (hitPoint - startPos).normalized;
                col.attachedRigidbody.AddForceAtPosition(impulseDir * 12f, hitPoint, ForceMode.Impulse);
            }
        }

        // Apply damage only to the matching spawn point and enemy identity.
        if (IsHost && targetIndex >= 0 && damage > 0 && damage <= 10000 && _bloodstormManager != null)
        {
            try
            {
                var points = _bloodstormManager.spawnPoints;
                if (points != null && targetIndex < points.Length)
                {
                    var point = points[targetIndex];
                    var enemy = point?.SpawnedEnemy;
                    var health = point?.SpawnedEnemyHealth;
                    if (enemy != null && health != null && enemy.name == targetName)
                    {
                        var source = _localPlayer != null ? _localPlayer.gameObject : null;
                        int before = health.CurrentHealth;
                        if (bodyIndex >= 0)
                        {
                            var bodies = enemy.GetComponentsInChildren<BodyHealth>();
                            if (bodyIndex < bodies.Length && bodies[bodyIndex] != null
                                && bodies[bodyIndex].Health != null && bodies[bodyIndex].Health.Pointer == health.Pointer)
                            {
                                bodies[bodyIndex].HitDamage(damage, source, hitPoint, Vector3.up);
                                if (_shotLogCount++ < 10)
                                    Plugin.Log.LogInfo($"[COOP SHOT] Body {bodyIndex} base={damage} applied={before - health.CurrentHealth} enemy={targetIndex}");
                                return;
                            }
                        }
                        health.Damage(damage, source, hitPoint, Vector3.up);
                        if (_shotLogCount++ < 10)
                            Plugin.Log.LogInfo($"[COOP SHOT] Health base={damage} applied={before - health.CurrentHealth} enemy={targetIndex}");
                        return;
                    }
                    if (_loggedShotMismatches.Add(targetIndex))
                        Plugin.Log.LogWarning($"[COOP ENEMY] Shot target mismatch at spawn {targetIndex}: remote={targetName}, local={(enemy != null ? enemy.name : "none")}");
                }
                else if (_loggedShotMismatches.Add(targetIndex))
                    Plugin.Log.LogWarning($"[COOP ENEMY] Shot target spawn index {targetIndex} is missing locally");
            }
            catch (NullReferenceException)
            {
                // Unity may destroy an enemy between reading a spawn point and its name.
            }
        }
    }

    private Texture2D LoadRawTexture(string fileName, bool linear = false)
    {
        if (_loadedTextures.TryGetValue(fileName, out var cached) && cached != null)
            return cached;

        try
        {
            byte[] allBytes = null;

            // 1. Спочатку читаємо вшитий ресурс із самої DLL (працює у друга без папки DaiCoop_Assets!)
            var asm = Assembly.GetExecutingAssembly();
            string resName = $"DaiCoop.Assets.{fileName}";
            using (Stream stream = asm.GetManifestResourceStream(resName))
            {
                if (stream != null)
                {
                    allBytes = new byte[stream.Length];
                    int offset = 0;
                    while (offset < allBytes.Length)
                    {
                        int read = stream.Read(allBytes, offset, allBytes.Length - offset);
                        if (read <= 0) break;
                        offset += read;
                    }
                }
            }

            // 2. Запасний варіант із зовнішньої папки DaiCoop_Assets
            if (allBytes == null)
            {
                string path = Path.Combine(Paths.PluginPath, "DaiCoop_Assets", fileName);
                if (File.Exists(path))
                    allBytes = File.ReadAllBytes(path);
            }

            if (allBytes == null || allBytes.Length <= 8)
            {
                Plugin.Log.LogWarning($"[COOP] Текстуру не знайдено ні в ресурсах DLL, ні на диску: {fileName}");
                return null;
            }

            int w = BitConverter.ToInt32(allBytes, 0);
            int h = BitConverter.ToInt32(allBytes, 4);
            int pixelBytesLen = allBytes.Length - 8;

            byte[] pixelData = new byte[pixelBytesLen];
            Buffer.BlockCopy(allBytes, 8, pixelData, 0, pixelBytesLen);

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, linear);
            tex.LoadRawTextureData(pixelData);
            tex.Apply(false, true);
            tex.hideFlags = HideFlags.HideAndDontSave;

            _loadedTextures[fileName] = tex;
            return tex;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[COOP] Помилка завантаження текстури {fileName}: {ex.Message}");
            return null;
        }
    }

    private void ApplyEmiliaTextures(GameObject clone)
    {
        Shader baseShader = Shader.Find("Universal Render Pipeline/Lit")
                         ?? Shader.Find("HDRP/Lit")
                         ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                         ?? Shader.Find("Standard");

        if (baseShader == null)
        {
            foreach (var r in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
            {
                if (r != null && r.sharedMaterial != null && r.sharedMaterial.shader != null)
                {
                    string sName = r.sharedMaterial.shader.name;
                    if (sName.Contains("Lit") || sName.Contains("Standard") || sName.Contains("Toon"))
                    {
                        baseShader = r.sharedMaterial.shader;
                        break;
                    }
                }
            }
        }

        var partTexMap = new Dictionary<string, (string mainTex, string normalTex, Color color)>
        {
            { "Emilia_Head", ("Emilia_Head__0___MainTex__Base_Color_Emilia_Face.rgba", "Emilia_Head__0___NormalMap__Emiliya_Head_normal.rgba", Color.white) },
            { "Emilia_Vyshyvanka", ("Emilia_Vyshyvanka__0___MainTex__Base_Color_Emilia_Vyshyvanka.rgba", null, Color.white) },
            { "Emilia_Hair", ("Emilia_Hair__0___MainTex__Base_Color_Emilia_Hair.rgba", null, Color.white) },
            { "Emilia_Pin", ("Emilia_Pin__0___MainTex__Base_Color_Emilia_Hair.rgba", null, Color.white) },
            { "Emilia_Shorts", ("Emilia_Shorts__0___MainTex__Base_Color_Emilia_Shorts.rgba", "Emilia_Shorts__0___NormalMap__Emiliya_Shorts_normal.rgba", Color.white) },
            { "Emilia_Cape", ("Emilia_Cape__0___MainTex__Base_Color_Emilia_Cape.rgba", "Emilia_Cape__0___NormalMap__Emiliya_Cape_normal.rgba", Color.white) },
            { "Emilia_Butterfly", ("Emilia_Butterfly__0___MainTex__Base_Color_Emilia_Cape.rgba", "Emilia_Butterfly__0___NormalMap__Emiliya_Cape_normal.rgba", Color.white) },
            { "Emilia_Eyes", ("Emilia_Eyes__0___MainTex__Base_Color_Emilia_Eye.rgba", null, Color.white) },
            { "Emilia_Eye_Shadow", (null, null, new Color(0f, 0f, 0f, 0.5f)) }
        };

        string[] texProps = { "_BaseMap", "_MainTex", "_BaseColorMap", "_Albedo" };
        string[] colorProps = { "_BaseColor", "_Color" };

        foreach (var smr in clone.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (smr == null) continue;
            if (!partTexMap.TryGetValue(smr.gameObject.name, out var info)) continue;

            Material mat = baseShader != null ? new Material(baseShader) : new Material(smr.sharedMaterial);

            foreach (var cp in colorProps)
            {
                if (mat.HasProperty(cp)) mat.SetColor(cp, info.color);
            }
            mat.color = info.color;

            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.25f);

            if (info.mainTex != null)
            {
                var tex = LoadRawTexture(info.mainTex, false);
                if (tex != null)
                {
                    mat.mainTexture = tex;
                    foreach (var tp in texProps)
                    {
                        if (mat.HasProperty(tp)) mat.SetTexture(tp, tex);
                    }
                }
            }

            if (info.normalTex != null)
            {
                var norm = LoadRawTexture(info.normalTex, true);
                if (norm != null)
                {
                    if (mat.HasProperty("_BumpMap")) mat.SetTexture("_BumpMap", norm);
                    if (mat.HasProperty("_NormalMap")) mat.SetTexture("_NormalMap", norm);
                    mat.EnableKeyword("_NORMALMAP");
                }
            }

            int matCount = smr.sharedMaterials != null ? smr.sharedMaterials.Length : 1;
            var newMats = new Material[Math.Max(1, matCount)];
            for (int i = 0; i < newMats.Length; i++)
                newMats[i] = mat;

            smr.sharedMaterials = newMats;
        }
    }

    private GameObject FindBestCharacterTemplate()
    {
        if (_cachedEmiliaTemplate != null)
            return _cachedEmiliaTemplate;

        string[] targetNames = { "Emilia_Model", "Emilia_Ragdoll" };
        var allObjects = Resources.FindObjectsOfTypeAll<GameObject>();
        GameObject found = null;

        foreach (string name in targetNames)
        {
            foreach (var go in allObjects)
            {
                if (go != null && go.name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    if (go.transform.Find("Emilia_Vyshyvanka") != null || go.transform.Find("Emilia_Head") != null)
                    {
                        found = go;
                        break;
                    }
                }
            }
            if (found != null) break;
        }

        if (found != null)
        {
            _cachedEmiliaTemplate = Instantiate(found);
            _cachedEmiliaTemplate.name = "DaiCoop_EmiliaTemplate";
            _cachedEmiliaTemplate.transform.SetParent(null);
            _cachedEmiliaTemplate.transform.localPosition = Vector3.zero;
            _cachedEmiliaTemplate.transform.localRotation = Quaternion.identity;
            _cachedEmiliaTemplate.transform.localScale = Vector3.one;
            _cachedEmiliaTemplate.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(_cachedEmiliaTemplate);
            Plugin.Log.LogInfo($"[COOP] Модель Емілії миттєво закешована з '{found.name}'!");
            return _cachedEmiliaTemplate;
        }

        return null;
    }

    private void SpawnRemoteVisual()
    {
        DestroyRemoteVisual();
        if (_localPlayer == null) return;

        GameObject template = FindBestCharacterTemplate();
        if (template == null) return;

        var clone = Instantiate(template);
        clone.name = "RemotePartner_Visual";
        clone.SetActive(true);

        foreach (var cam in clone.GetComponentsInChildren<Camera>(true))
            if (cam != null) Destroy(cam.gameObject);

        foreach (var listener in clone.GetComponentsInChildren<AudioListener>(true))
            if (listener != null) Destroy(listener);

        foreach (var joint in clone.GetComponentsInChildren<Joint>(true))
            if (joint != null) Destroy(joint);

        foreach (var rb in clone.GetComponentsInChildren<Rigidbody>(true))
            if (rb != null)
            {
                rb.isKinematic = true;
                Destroy(rb);
            }

        foreach (var col in clone.GetComponentsInChildren<Collider>(true))
            if (col != null) col.enabled = false;

        foreach (var anim in clone.GetComponentsInChildren<Animator>(true))
            if (anim != null) anim.enabled = false;

        foreach (var mb in clone.GetComponentsInChildren<MonoBehaviour>(true))
            if (mb != null) mb.enabled = false;

        foreach (var r in clone.GetComponentsInChildren<Renderer>(true))
        {
            if (r != null)
            {
                r.gameObject.SetActive(true);
                r.enabled = true;
            }
        }

        ApplyEmiliaTextures(clone);

        clone.transform.position = GetGroundedPosition();
        clone.transform.rotation = Quaternion.Euler(0f, _localPlayer.transform.eulerAngles.y, 0f);

        _remoteVisual = new RemotePlayerVisual(clone, ResolveLocalFlashlight());
        Plugin.Log.LogInfo($"[COOP] Текстуровану Емілію заспавнено у сцені {SceneManager.GetActiveScene().name}!");
    }

    private void DestroyRemoteVisual()
    {
        if (_remoteVisual != null)
        {
            _remoteVisual.Destroy();
            _remoteVisual = null;
        }
    }

    private void TestSpawnDummy()
    {
        if (_localPlayer == null) return;
        SpawnRemoteVisual();
        if (_remoteVisual != null)
        {
            Vector3 frontPos = GetGroundedPosition() + _localPlayer.transform.forward * 2.0f;
            float oppositeYaw = _localPlayer.transform.eulerAngles.y + 180f;
            _remoteVisual.Teleport(frontPos, oppositeYaw);
            Plugin.Log.LogInfo("[COOP] Тестового двійника заспавнено на підлозі перед вами (F4).");
        }
    }
}

public class RemotePlayerVisual
{
    public GameObject Root { get; private set; }
    private Vector3 _targetPos;
    private float _targetYaw;
    private float _targetPitch;
    private bool _isSit;
    private bool _isRun;
    private bool _isGrounded = true;
    private float _shotPulse;
    private Vector3 _lastPos;
    private float _walkCycle;
    private Vector3 _meshOffsetLocal;
    private Light _flashlight;
    private bool _flashlightOn;
    private float _flashlightIntensity = 3f;

    private Transform _rootBone;
    private Transform _spine01;
    private Transform _headBone;
    private Transform _armL;
    private Transform _armR;
    private Transform _forearmL;
    private Transform _forearmR;
    private Transform _thighL;
    private Transform _thighR;
    private Transform _legL;
    private Transform _legR;

    private Vector3 _baseRootLocalPos;
    private Quaternion _baseSpineRot;
    private Quaternion _baseHeadRot;
    private Quaternion _baseArmLRot;
    private Quaternion _baseArmRRot;
    private Quaternion _baseForearmLRot;
    private Quaternion _baseForearmRRot;
    private Quaternion _baseThighLRot;
    private Quaternion _baseThighRRot;
    private Quaternion _baseLegLRot;
    private Quaternion _baseLegRRot;

    public RemotePlayerVisual(GameObject root, PlayerFlashlight sourceFlashlight)
    {
        Root = root;
        _targetPos = root.transform.position;
        _lastPos = _targetPos;
        _targetYaw = root.transform.eulerAngles.y;

        CacheBones(root.transform);
        CalibrateBodyPivot(root.transform);
        var flashlightObject = new GameObject("RemotePartner_Flashlight");
        flashlightObject.transform.SetParent(root.transform, false);
        flashlightObject.transform.localPosition = new Vector3(0f, 1.5f, 0f);
        _flashlight = flashlightObject.AddComponent<Light>();
        _flashlight.type = LightType.Spot;
        _flashlight.range = 25f;
        _flashlight.spotAngle = 60f;
        _flashlight.color = Color.white;
        _flashlight.shadows = LightShadows.None;
        _flashlight.renderMode = LightRenderMode.ForcePixel;
        _flashlight.intensity = 0f;
        _flashlight.enabled = false;
        ConfigureFlashlight(sourceFlashlight);
    }

    // Copies the look of the local flashlight. Uses the configured base intensity, because the
    // live spotLight intensity is faded to 0 while the local flashlight is switched off.
    public void ConfigureFlashlight(PlayerFlashlight source)
    {
        if (_flashlight == null || source == null) return;
        try
        {
            var light = source.spotLight;
            float baseIntensity = 0f;
            try { baseIntensity = source._baseIntensity; } catch { }
            if (light != null)
            {
                _flashlight.range = light.range > 0f ? light.range : _flashlight.range;
                _flashlight.spotAngle = light.spotAngle > 0f ? light.spotAngle : _flashlight.spotAngle;
                _flashlight.innerSpotAngle = light.innerSpotAngle;
                _flashlight.color = light.color;
                _flashlight.cookie = light.cookie;
                _flashlight.cullingMask = light.cullingMask;
                if (baseIntensity <= 0.01f) baseIntensity = light.intensity;
            }
            _flashlightIntensity = baseIntensity > 0.01f ? baseIntensity : _flashlightIntensity;
            Plugin.Log.LogInfo($"[COOP LIGHT] Partner flashlight configured: intensity={_flashlightIntensity:0.##}, range={_flashlight.range:0.#}, angle={_flashlight.spotAngle:0.#}");
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP LIGHT] Configure: {ex.Message}"); }
    }

    private void CalibrateBodyPivot(Transform root)
    {
        Renderer body = null;
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer != null && renderer.gameObject.name == "Emilia_Vyshyvanka")
            {
                body = renderer;
                break;
            }
        }
        if (body == null)
        {
            Plugin.Log.LogWarning("[COOP MODEL] Emilia_Vyshyvanka renderer not found; pivot calibration skipped");
            return;
        }
        _meshOffsetLocal = root.InverseTransformPoint(body.bounds.center);
        _meshOffsetLocal.y = 0f;
        if (_meshOffsetLocal.magnitude > 5f)
        {
            Plugin.Log.LogWarning($"[COOP MODEL] Implausible pivot offset {_meshOffsetLocal}; calibration skipped");
            _meshOffsetLocal = Vector3.zero;
        }
        Plugin.Log.LogInfo($"[COOP MODEL] Body pivot offset X/Z: {_meshOffsetLocal.x:F2}, {_meshOffsetLocal.z:F2}");
    }

    private void CacheBones(Transform root)
    {
        var all = root.GetComponentsInChildren<Transform>(true);
        foreach (var t in all)
        {
            if (t == null) continue;
            switch (t.name)
            {
                case "root.x": _rootBone = t; _baseRootLocalPos = t.localPosition; break;
                case "spine_01.x": _spine01 = t; _baseSpineRot = t.localRotation; break;
                case "head.x": _headBone = t; _baseHeadRot = t.localRotation; break;
                case "arm_stretch.l": _armL = t; _baseArmLRot = t.localRotation; break;
                case "arm_stretch.r": _armR = t; _baseArmRRot = t.localRotation; break;
                case "forearm_stretch.l": _forearmL = t; _baseForearmLRot = t.localRotation; break;
                case "forearm_stretch.r": _forearmR = t; _baseForearmRRot = t.localRotation; break;
                case "thigh_stretch.l": _thighL = t; _baseThighLRot = t.localRotation; break;
                case "thigh_stretch.r": _thighR = t; _baseThighRRot = t.localRotation; break;
                case "leg_stretch.l": _legL = t; _baseLegLRot = t.localRotation; break;
                case "leg_stretch.r": _legR = t; _baseLegRRot = t.localRotation; break;
            }
        }
    }

    public void Teleport(Vector3 pos, float yaw)
    {
        _targetPos = pos;
        _lastPos = pos;
        _targetYaw = yaw;
        if (Root != null)
        {
            Quaternion rotation = Quaternion.Euler(0f, yaw, 0f);
            Root.transform.rotation = rotation;
            Root.transform.position = pos - rotation * _meshOffsetLocal;
        }
    }

    public void SetTargetState(Vector3 pos, float yaw, float pitch, bool isSit, bool isRun, bool grounded, bool flashlightOn)
    {
        _targetPos = pos;
        _targetYaw = yaw;
        _targetPitch = pitch > 180f ? pitch - 360f : pitch;
        _isSit = isSit;
        _isRun = isRun;
        _isGrounded = grounded;
        _flashlightOn = flashlightOn;
    }

    public void PlayShot() => _shotPulse = 0.18f;

    public void UpdateInterpolation(float dt)
    {
        if (Root == null || dt <= 0f) return;

        Quaternion targetRot = Quaternion.Euler(0f, _targetYaw, 0f);
        Vector3 targetRootPos = _targetPos - targetRot * _meshOffsetLocal;
        float blend = 1f - Mathf.Exp(-20f * dt);
        Root.transform.position = Vector3.Distance(Root.transform.position, targetRootPos) > 4f
            ? targetRootPos : Vector3.Lerp(Root.transform.position, targetRootPos, blend);
        Root.transform.rotation = Quaternion.Slerp(Root.transform.rotation, targetRot, blend);
        if (_flashlight != null)
        {
            Quaternion aim = Quaternion.Euler(_targetPitch, _targetYaw, 0f);
            Vector3 eye = _headBone != null ? _headBone.position : Root.transform.position + Vector3.up * 1.5f;
            // Slightly in front of the face, so the model never blocks or self-lights the cone.
            _flashlight.transform.SetPositionAndRotation(eye + aim * new Vector3(0.12f, -0.05f, 0.3f), aim);
            float target = _flashlightOn ? _flashlightIntensity : 0f;
            _flashlight.intensity = Mathf.MoveTowards(_flashlight.intensity, target, _flashlightIntensity * dt / 0.15f);
            _flashlight.enabled = _flashlight.intensity > 0.001f;
        }

        Vector3 visualPos = Root.transform.position + Root.transform.rotation * _meshOffsetLocal;
        float speed = Vector3.Distance(visualPos, _lastPos) / dt;
        _lastPos = visualPos;

        float moveFactor = Mathf.Clamp01(speed / 4.5f);
        _shotPulse = Mathf.Max(0f, _shotPulse - dt);
        if (moveFactor > 0.05f)
            _walkCycle += dt * Mathf.Lerp(5f, _isRun ? 14f : 9f, moveFactor);
        else
            _walkCycle += dt * 2f;

        float swing = Mathf.Sin(_walkCycle) * (_isRun ? 40f : 25f) * moveFactor;
        float kneeBend = Mathf.Max(0f, Mathf.Sin(_walkCycle + Mathf.PI * 0.5f)) * 45f * moveFactor;
        float kneeBendOpp = Mathf.Max(0f, Mathf.Sin(_walkCycle - Mathf.PI * 0.5f)) * 45f * moveFactor;
        float breathe = Mathf.Sin(_walkCycle) * 2.0f * (1f - moveFactor);

        if (_rootBone != null)
        {
            Vector3 targetBonePos = _baseRootLocalPos + new Vector3(0f, _isSit ? -0.45f : 0f, 0f);
            _rootBone.localPosition = Vector3.Lerp(_rootBone.localPosition, targetBonePos, dt * 12f);
        }

        Vector3 charForward = Root.transform.forward;
        Vector3 charRight = Root.transform.right;

        if (_spine01 != null)
        {
            _spine01.localRotation = _baseSpineRot;
            _spine01.rotation = Quaternion.AngleAxis(breathe + moveFactor * 8f, charRight) * _spine01.rotation;
        }

        if (_headBone != null)
        {
            _headBone.localRotation = _baseHeadRot;
            _headBone.rotation = Quaternion.AngleAxis(Mathf.Clamp(_targetPitch * 0.6f, -35f, 35f), charRight) * _headBone.rotation;
        }

        // Природна A-pose без залому рук вниз
        if (_armL != null)
        {
            _armL.localRotation = _baseArmLRot;
            _armL.rotation = Quaternion.AngleAxis(-breathe, charForward) * Quaternion.AngleAxis(swing * 0.8f, charRight) * _armL.rotation;
        }
        if (_armR != null)
        {
            _armR.localRotation = _baseArmRRot;
            float recoil = (_shotPulse / 0.18f) * 18f;
            _armR.rotation = Quaternion.AngleAxis(breathe, charForward) * Quaternion.AngleAxis(-swing * 0.8f - recoil, charRight) * _armR.rotation;
        }

        if (_forearmL != null)
        {
            _forearmL.localRotation = _baseForearmLRot;
            _forearmL.rotation = Quaternion.AngleAxis(-Mathf.Max(0f, swing) * 0.4f, charRight) * _forearmL.rotation;
        }
        if (_forearmR != null)
        {
            _forearmR.localRotation = _baseForearmRRot;
            _forearmR.rotation = Quaternion.AngleAxis(-Mathf.Max(0f, -swing) * 0.4f, charRight) * _forearmR.rotation;
        }

        float crouchHip = _isSit ? -55f : (!_isGrounded ? -12f : 0f);
        float crouchKnee = _isSit ? 95f : (!_isGrounded ? 25f : 0f);

        if (_thighL != null)
        {
            _thighL.localRotation = _baseThighLRot;
            _thighL.rotation = Quaternion.AngleAxis(swing + crouchHip, charRight) * _thighL.rotation;
        }
        if (_thighR != null)
        {
            _thighR.localRotation = _baseThighRRot;
            _thighR.rotation = Quaternion.AngleAxis(-swing + crouchHip, charRight) * _thighR.rotation;
        }

        if (_legL != null)
        {
            _legL.localRotation = _baseLegLRot;
            _legL.rotation = Quaternion.AngleAxis(kneeBend + crouchKnee, charRight) * _legL.rotation;
        }
        if (_legR != null)
        {
            _legR.localRotation = _baseLegRRot;
            _legR.rotation = Quaternion.AngleAxis(kneeBendOpp + crouchKnee, charRight) * _legR.rotation;
        }
    }

    public void Destroy()
    {
        if (Root != null)
        {
            UnityEngine.Object.Destroy(Root);
            Root = null;
        }
    }
}
