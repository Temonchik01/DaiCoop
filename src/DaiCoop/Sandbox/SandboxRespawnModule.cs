using System.IO;
using DaiCoop.Core;
using DaiCoop.Networking;
using DaiCoop.Player;
using Daisen.Level.DeathEffect;
using Daisen.Managers;
using Daisen.Player;
using Daisen.UI;
using Steamworks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace DaiCoop.Sandbox;

// Intercepts Sandbox "Try Again" scene restarts in co-op, revives only the dead player at the
// recorded Sandbox spawn pose (including PhysicalCameraFallDeath, InputManager cursor, Crouch/Jump/Slide,
// and death UI/VFX), and broadcasts PlayerRespawn.
internal sealed class SandboxRespawnModule : ICoopModule
{
    private readonly CoopSession _session;
    private readonly LocalPlayerTracker _local;
    private readonly PlayerSyncModule _playerSync;

    private string _recordedScene;
    private Vector3 _spawnPos;
    private Quaternion _spawnRot = Quaternion.identity;
    private float _spawnYaw;

    public SandboxRespawnModule(CoopSession session, LocalPlayerTracker local, PlayerSyncModule playerSync)
    {
        _session = session;
        _local = local;
        _playerSync = playerSync;
    }

    public void RegisterPackets(PacketRouter router)
    {
        router.Register(CoopMessage.PlayerRespawn, (sender, _, r) => HandlePlayerRespawn(sender, r));
    }

    public void CaptureSpawnPoseIfNeeded()
    {
        string scene = SceneManager.GetActiveScene().name;
        if (!SandboxSpawnModule.IsSandboxScene(scene) || _session.BloodstormManager != null) return;
        if (_recordedScene == scene || _local.LocalPlayer == null) return;

        _recordedScene = scene;
        var t = _local.LocalPlayer.transform;
        _spawnPos = t.position;
        _spawnRot = t.rotation;
        _spawnYaw = t.eulerAngles.y;

        var camFall = _local.LocalPlayer.GetComponentInChildren<PhysicalCameraFallDeath>(true)
            ?? UnityEngine.Object.FindObjectOfType<PhysicalCameraFallDeath>(true);
        camFall?.CaptureCheckpointState();

        CoopLog.Info("SANDBOX", $"Recorded Sandbox spawn pose in '{scene}' at {_spawnPos:F1} yaw={_spawnYaw:0}");
    }

    public void OnTick(float dt)
    {
        CaptureSpawnPoseIfNeeded();
    }

    public bool TryInterceptGameOver(ChangeSceneGameOverUI ui)
    {
        if (!_session.HasPartner || _session.BloodstormManager != null) return false;
        string scene = _session.CurrentSceneName;
        if (!SandboxSpawnModule.IsSandboxScene(scene)) return false;

        RespawnLocalPlayer(ui);
        return true;
    }

    private void RespawnLocalPlayer(ChangeSceneGameOverUI ui)
    {
        var deps = PlayerDependencies.Instance;
        var player = _local.LocalPlayer ?? deps?.PlayerController;
        var health = _local.LocalHealth ?? deps?.PlayerHealth;
        if (player == null || health == null) return;

        TimeManager.Instance?.Resume();
        if (Time.timeScale <= 0.01f) Time.timeScale = 1f;

        // Restore PhysicalCameraFallDeath BEFORE re-enabling FPSCamera so the camera is re-attached from the floor.
        var camFall = player.GetComponentInChildren<PhysicalCameraFallDeath>(true)
            ?? UnityEngine.Object.FindObjectOfType<PhysicalCameraFallDeath>(true);
        if (camFall != null)
        {
            camFall.RestoreCheckpointState();
            camFall._isActive = false;
            camFall._hasLanded = false;
        }

        var deathEffects = UnityEngine.Object.FindObjectsOfType<DeathEffectTrigger>(true);
        if (deathEffects != null)
        {
            for (int i = 0; i < deathEffects.Length; i++)
            {
                if (deathEffects[i] == null) continue;
                deathEffects[i].StopEffect();
                deathEffects[i].ResetEffect();
            }
        }

        health.ResetDeathState();
        int maxHp = health.maximumHealth > 0 ? health.maximumHealth : 100;
        if (health.CurrentHealth < maxHp)
            health.Heal(maxHp - health.CurrentHealth);

        var cc = player.CharacterController;
        if (cc != null) cc.enabled = false;
        if (_recordedScene == _session.CurrentSceneName)
            player.transform.SetPositionAndRotation(_spawnPos, _spawnRot);
        player.ResetAllVelocity(false);
        player.ClearForce();
        if (cc != null) cc.enabled = true;

        player._movementBlockers?.Clear();
        player._runBlockers?.Clear();
        player.RemoveBlocker(health);
        player.UnBlockMovement();
        player.UnblockRunning();
        player.FullEnable();
        player.SetModulesEnabled(true);

        if (deps != null)
        {
            if (deps.Slide != null)
            {
                deps.Slide.enabled = true;
                deps.Slide.SetEnabled(true);
                deps.Slide.UnblockSlide();
            }
            if (deps.crouch != null)
            {
                deps.crouch.enabled = true;
                deps.crouch.SetEnabled(true);
                deps.crouch.SetBlock(false);
            }
            if (deps.PlayerJump != null)
            {
                deps.PlayerJump.enabled = true;
                deps.PlayerJump.SetEnabled(true);
            }
        }

        var cam = deps?.FPSCamera ?? player.FPSCamera;
        if (cam != null)
        {
            cam._rotationBlockers?.Clear();
            cam.RemoveBlocker(health);
            cam.UnlockRotation();
            cam.ResetRotations();
            cam.SetRotation(0f, _spawnYaw);
        }

        PauseManager.Instance?.UnblockPause();

        var inv = deps?.WeaponInventory;
        if (inv != null)
        {
            inv.OnPlayerEnable();
            inv.EnableCurrentWeapon();
            inv.UnblockCurrentWeapon();
            if (inv.CurrentSelectBaseWeapon == null)
                inv.TryEquipNextAvailableWeapon();
        }

        // Fire OnReviveEvent FIRST so PlayerDeathToggle hides only its toggled DeathScreen targets
        // while keeping the PlayerDeathToggle host GameObject active for future deaths.
        health.OnReviveEvent?.Invoke();
        HideDeathScreenFallback(ui);

        EventSystem.current?.SetSelectedGameObject(null);
        InputManager.Instance?.HideCursor();
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        Vector3 pos = _local.GetGroundedPosition();
        float yaw = player.transform.eulerAngles.y;
        int hp = health.CurrentHealth;
        string scene = _session.CurrentSceneName;

        if (_session.PeerReady)
        {
            _session.SendPeer(CoopMessage.PlayerRespawn, true, w =>
            {
                w.Write(scene);
                w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
                w.Write(yaw);
                w.Write(hp);
                w.Write(maxHp);
            });
        }
        CoopLog.Info("SANDBOX", $"Respawned local player in place at {pos:F1} (HP={hp}/{maxHp})");
    }

    private static void HideDeathScreenFallback(ChangeSceneGameOverUI ui)
    {
        if (ui == null || !ui.gameObject.activeInHierarchy) return;
        // Walk up ONLY while the node does not host PlayerDeathToggle / PlayerDeathUnityEvents / PlayerController,
        // so we never disable the listener that re-opens the DeathScreen on subsequent deaths.
        Transform target = ui.transform;
        for (var cur = ui.transform; cur != null; cur = cur.parent)
        {
            if (cur.GetComponent<PlayerController>() != null
                || cur.GetComponent<PlayerDeathToggle>() != null
                || cur.GetComponent<PlayerDeathUnityEvents>() != null)
                break;
            target = cur;
            if (cur.name.IndexOf("DeathScreen", System.StringComparison.OrdinalIgnoreCase) >= 0)
                break;
        }
        if (target != null
            && target.GetComponent<PlayerController>() == null
            && target.GetComponent<PlayerDeathToggle>() == null
            && target.GetComponent<PlayerDeathUnityEvents>() == null)
        {
            target.gameObject.SetActive(false);
        }
    }

    private void HandlePlayerRespawn(CSteamID sender, BinaryReader reader)
    {
        string scene = reader.ReadString();
        var pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        float yaw = reader.ReadSingle();
        int hp = reader.ReadInt32();
        int maxHp = reader.ReadInt32();

        if (scene != _session.CurrentSceneName || !float.IsFinite(pos.x) || !float.IsFinite(pos.y) || !float.IsFinite(pos.z))
            return;

        var peer = _session.GetPeer(sender);
        if (peer == null) return;

        peer.Dead = false;
        peer.Health = hp;
        peer.MaxHealth = maxHp > 0 ? maxHp : 100;
        peer.Position = pos;
        peer.PositionTime = Time.realtimeSinceStartup;
        peer.HasPosition = true;
        peer.Velocity = Vector3.zero;

        if (peer.Visual == null && _local.LocalPlayer != null)
            _playerSync.SpawnRemoteVisualForPeer(peer);
        if (peer.Visual?.Root != null && !peer.Visual.Root.activeSelf)
            peer.Visual.Root.SetActive(true);
        peer.Visual?.Teleport(pos, yaw);

        CoopLog.Info("SANDBOX", $"Peer {peer.Name} respawned at {pos:F1}");
    }

    public void OnLateTick(float dt) { }
    public void OnSceneChanged(string oldScene, string newScene) { _recordedScene = null; }
    public void OnSessionReset() { }
}
