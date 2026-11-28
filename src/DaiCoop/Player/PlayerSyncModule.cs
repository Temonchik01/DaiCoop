using System;
using System.IO;
using DaiCoop.Assets;
using DaiCoop.Core;
using DaiCoop.Networking;
using DaiCoop.Visuals;
using Daisen.Player;
using Daisen.Weapon;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DaiCoop.Player;

internal sealed class PlayerSyncModule : ICoopModule
{
    private const float SendInterval = 0.033f; // 30 Hz
    private const float PartnerDeathDelay = 2.5f;

    private readonly CoopSession _session;
    private readonly LocalPlayerTracker _local;
    private readonly AssetManager _assets;

    public RemotePlayerVisual RemoteVisual { get; private set; }
    public int PartnerHealth { get; private set; } = -1;
    public int PartnerMaxHealth { get; private set; } = 100;
    public int PartnerCriticalHealth { get; private set; } = 30;
    public int PartnerEssence { get; private set; } = -1;
    public int PartnerMaxEssence { get; private set; } = 100;
    public bool PartnerDead { get; private set; }
    public bool PendingRemoteDeath { get; private set; }
    public float PartnerDeathAt { get; private set; }

    private Vector3 _remotePosition;
    private Vector3 _remoteVelocity;
    private float _remotePositionTime;
    private bool _hasRemotePosition;

    private float _sendTimer;
    private float _healthSendTimer;
    private uint _lastTransformSeq;
    private bool _deathSent;
    private bool _remoteDeathRequested;
    private string _lastSentWeapon = string.Empty;
    private string _remoteWeapon = string.Empty;
    private bool _dummyMode;
    private Vector3 _dummyPos;
    private float _dummyYaw;

    // Local & remote action transition trackers (state-change only, zero per-frame spam)
    private bool _localStateInit;
    private bool _prevLocalSit;
    private bool _prevLocalRun;
    private bool _prevLocalGrounded = true;
    private bool _prevLocalAim;
    private bool _prevLocalFlashlight;
    private int _prevLocalHp = -1;
    private bool _prevLocalDead;
    private string _prevLocalWeapon = string.Empty;
    private float _prevTimeScale = 1f;
    private float _localActionPollTimer;

    private bool _remoteStateInit;
    private bool _prevRemoteSit;
    private bool _prevRemoteRun;
    private bool _prevRemoteGrounded = true;
    private bool _prevRemoteAim;
    private bool _prevRemoteFlashlight;
    private int _prevRemoteHp = -1;
    private int _droppedTransformPackets;

    public bool IsDummyActive => _dummyMode && !_session.HasPartner && RemoteVisual != null;
    public int DroppedTransformPackets => _droppedTransformPackets;

    public PlayerSyncModule(CoopSession session, LocalPlayerTracker local, AssetManager assets)
    {
        _session = session;
        _local = local;
        _assets = assets;
    }

    public (bool Valid, Vector3 Position, Vector3 Velocity, float Time, bool Dead) GetRemotePlayerSnapshot() =>
        (_hasRemotePosition, _remotePosition, _remoteVelocity, _remotePositionTime, PartnerDead);

    public void RegisterPackets(PacketRouter router)
    {
        router.Register(CoopMessage.PlayerTransform, HandleTransform);
        router.Register(CoopMessage.PlayerState, HandleState);
        router.Register(CoopMessage.PlayerDeath, HandleDeath);
        router.Register(CoopMessage.PlayerWeapon, HandleWeapon);
    }

    public void SpawnRemoteVisual(string characterId = AssetManager.DefaultCharacterId)
    {
        DestroyRemoteVisual();
        if (_local.LocalPlayer == null) return;
        var clone = _assets.InstantiateCharacter(characterId, _local.GetGroundedPosition(), _local.LocalPlayer.transform.eulerAngles.y);
        if (clone == null) return;
        RemoteVisual = new RemotePlayerVisual(clone, _local.ResolveFlashlight(), _assets);
        if (!string.IsNullOrEmpty(_remoteWeapon))
            RemoteVisual.SetWeapon(_remoteWeapon);
        _lastSentWeapon = string.Empty;
        Plugin.Log.LogInfo($"[COOP] Заспавнено візуал '{characterId}' у сцені {SceneManager.GetActiveScene().name}.");
    }

    public void DestroyRemoteVisual()
    {
        _dummyMode = false;
        RemoteVisual?.Destroy();
        RemoteVisual = null;
    }

    public void TestSpawnDummy()
    {
        if (_local.LocalPlayer == null) return;
        SpawnRemoteVisual();
        if (RemoteVisual != null)
        {
            Vector3 frontPos = _local.GetGroundedPosition() + _local.LocalPlayer.transform.forward * 2.0f;
            float yaw = _local.LocalPlayer.transform.eulerAngles.y + 180f;
            _dummyPos = frontPos;
            _dummyYaw = yaw;
            _dummyMode = !_session.HasPartner;
            RemoteVisual.Teleport(frontPos, yaw);
            RemoteVisual.SetWeapon(GetLocalWeaponName());
            Plugin.Log.LogInfo("[COOP] Тестового двійника заспавнено на підлозі перед вами (F4) - копіює вашу зброю, приціл і постріли.");
        }
    }

    public void OnLocalPlayerDeath(PlayerHealth health)
    {
        if (_deathSent || _remoteDeathRequested || !_session.PeerReady || !_session.LocalSceneLoaded
            || _session.SessionScene == null || _session.CurrentSceneName != _session.SessionScene
            || health == null || _local.LocalHealth == null || health.Pointer != _local.LocalHealth.Pointer) return;
        _deathSent = true;
        _session.SendPeer(CoopMessage.PlayerDeath, true, w => w.Write(_session.SessionScene));
        CoopLog.Warn("PLAYER", $"Local player died in {_session.SessionScene}; notified partner");
    }

    public void TrackLocalActions()
    {
        float scale = Time.timeScale;
        if (Mathf.Abs(scale - _prevTimeScale) > 0.05f)
        {
            CoopLog.Info("PLAYER", $"Time.timeScale changed: {_prevTimeScale:0.00} -> {scale:0.00}");
            _prevTimeScale = scale;
        }

        var p = _local.LocalPlayer;
        if (p == null)
        {
            _localStateInit = false;
            return;
        }

        _localActionPollTimer += Time.unscaledDeltaTime;
        if (_localStateInit && _localActionPollTimer < 0.1f) return;
        _localActionPollTimer = 0f;

        bool sit = p.IsSit;
        bool run = p.IsRunning;
        bool grounded = p.IsGrounded;
        bool aim = IsLocalAiming();
        bool flashlight = _local.IsFlashlightOn(RemoteVisual);
        string weapon = GetLocalWeaponName();
        int hp = _local.LocalHealth != null ? _local.LocalHealth.CurrentHealth : -1;
        bool dead = _local.LocalHealth != null && _local.LocalHealth.IsDead;

        if (!_localStateInit)
        {
            _localStateInit = true;
            _prevLocalSit = sit;
            _prevLocalRun = run;
            _prevLocalGrounded = grounded;
            _prevLocalAim = aim;
            _prevLocalFlashlight = flashlight;
            _prevLocalWeapon = weapon;
            _prevLocalHp = hp;
            _prevLocalDead = dead;
            CoopLog.Info("PLAYER", $"Local active at {_local.GetGroundedPosition():F1}, HP={hp}, weapon='{(string.IsNullOrEmpty(weapon) ? "none" : weapon)}'");
            return;
        }

        if (weapon != _prevLocalWeapon)
        {
            CoopLog.Info("WEAPON", $"Local switched weapon: '{(string.IsNullOrEmpty(_prevLocalWeapon) ? "none" : _prevLocalWeapon)}' -> '{(string.IsNullOrEmpty(weapon) ? "none" : weapon)}'");
            _prevLocalWeapon = weapon;
        }
        if (hp != _prevLocalHp && hp >= 0)
        {
            int delta = _prevLocalHp >= 0 ? hp - _prevLocalHp : 0;
            string sign = delta > 0 ? $"+{delta}" : delta.ToString();
            CoopLog.Info("PLAYER", $"Local HP: {_prevLocalHp} -> {hp} ({sign})");
            _prevLocalHp = hp;
        }
        if (dead != _prevLocalDead)
        {
            CoopLog.Warn("PLAYER", dead ? "Local player died" : "Local player revived");
            _prevLocalDead = dead;
        }
        if (sit != _prevLocalSit)
        {
            CoopLog.Info("PLAYER", sit ? "Local crouch" : "Local stand");
            _prevLocalSit = sit;
        }
        if (run != _prevLocalRun)
        {
            CoopLog.ThrottledInfo("PLAYER", "local_run", 1.5f, run ? "Local sprint start" : "Local sprint stop");
            _prevLocalRun = run;
        }
        if (grounded != _prevLocalGrounded)
        {
            CoopLog.ThrottledInfo("PLAYER", "local_air", 0.5f, grounded ? "Local landed" : "Local jumped/airborne");
            _prevLocalGrounded = grounded;
        }
        if (aim != _prevLocalAim)
        {
            CoopLog.ThrottledInfo("PLAYER", "local_aim", 0.5f, aim ? "Local ADS start" : "Local ADS stop");
            _prevLocalAim = aim;
        }
        if (flashlight != _prevLocalFlashlight)
        {
            CoopLog.Info("PLAYER", flashlight ? "Local flashlight ON" : "Local flashlight OFF");
            _prevLocalFlashlight = flashlight;
        }
    }

    public string FormatDiagnostics()
    {
        string localPos = _local.LocalPlayer != null ? _local.GetGroundedPosition().ToString("F1") : "null";
        string localHp = _local.LocalHealth != null ? $"{_local.LocalHealth.CurrentHealth}{( _local.LocalHealth.IsDead ? " DEAD" : "")}" : "null";
        string remotePos = _hasRemotePosition ? $"{_remotePosition:F1} (age={Time.realtimeSinceStartup - _remotePositionTime:0.00}s)" : "none";
        return $"Local: pos={localPos} hp={localHp} weapon='{_prevLocalWeapon}' | Partner: pos={remotePos} hp={PartnerHealth} dead={PartnerDead} weapon='{_remoteWeapon}' droppedTransform={_droppedTransformPackets}";
    }

    public void OnTick(float dt)
    {
        if (_local.LocalPlayer != null && _session.PeerReady && _session.HasPartner)
        {
            _sendTimer += Time.deltaTime;
            if (_sendTimer >= SendInterval)
            {
                _sendTimer = 0f;
                SendTransform();
            }
            _healthSendTimer += Time.unscaledDeltaTime;
            if (_healthSendTimer >= 0.2f)
            {
                _healthSendTimer = 0f;
                SendLocalState();
            }
            SyncLocalWeaponIfChanged();
        }
        if (PendingRemoteDeath) ApplyPartnerDeath();
    }

    public void UpdateDummyMirror()
    {
        if (!IsDummyActive || _local.LocalPlayer == null) return;
        _local.GetViewAngles(out _, out float pitch);
        var p = _local.LocalPlayer;
        RemoteVisual.SetWeapon(GetLocalWeaponName());
        RemoteVisual.SetTargetState(
            _dummyPos,
            _dummyYaw,
            pitch,
            p.IsSit,
            p.IsRunning,
            p.IsGrounded,
            _local.IsFlashlightOn(RemoteVisual),
            IsLocalAiming());
    }

    public void OnLateTick(float dt) => RemoteVisual?.UpdateInterpolation(dt);
    public void OnSceneChanged(string oldScene, string newScene) { }

    public void OnSessionReset()
    {
        _hasRemotePosition = false;
        _remoteVelocity = Vector3.zero;
        _lastTransformSeq = 0;
        _healthSendTimer = 0f;
        PartnerHealth = -1;
        PartnerMaxHealth = 100;
        PartnerCriticalHealth = 30;
        PartnerEssence = -1;
        PartnerMaxEssence = 100;
        PartnerDead = false;
        _deathSent = false;
        _remoteDeathRequested = false;
        PendingRemoteDeath = false;
        PartnerDeathAt = 0f;
        _lastSentWeapon = string.Empty;
        _remoteWeapon = string.Empty;
        _remoteStateInit = false;
        _prevRemoteHp = -1;
        _droppedTransformPackets = 0;
    }

    private string GetLocalWeaponName()
    {
        if (_local.LocalPlayer == null) return string.Empty;
        var inv = _local.ResolveWeaponInventory();
        var weapon = inv != null ? inv.CurrentSelectBaseWeapon : null;
        if (weapon == null)
        {
            var handManager = FPSHandManager.Instance;
            if (handManager != null && handManager.CurrentWeaponSetup != null)
                weapon = handManager.CurrentWeaponSetup.GetComponentInParent<BaseWeapon>();
        }
        return weapon != null ? AssetManager.NormalizeAssetName(weapon.gameObject.name) : string.Empty;
    }

    private bool IsLocalAiming()
    {
        if (_local.LocalPlayer == null) return false;
        var inv = _local.ResolveWeaponInventory();
        var weapon = inv != null ? inv.CurrentSelectBaseWeapon : null;
        if (weapon == null) return false;
        var aim = weapon.GetModule<WeaponAim>();
        return aim != null && aim.IsAiming;
    }

    private void SyncLocalWeaponIfChanged()
    {
        string current = GetLocalWeaponName();
        if (string.Equals(current, _lastSentWeapon, StringComparison.OrdinalIgnoreCase)) return;
        _lastSentWeapon = current;
        _session.SendPeer(CoopMessage.PlayerWeapon, true, w =>
        {
            w.Write(SceneManager.GetActiveScene().name);
            w.Write(current);
        });
    }

    private void SendTransform()
    {
        Vector3 pos = _local.GetGroundedPosition();
        _local.GetViewAngles(out float yaw, out float pitch);
        var p = _local.LocalPlayer;
        bool isAiming = IsLocalAiming();
        _session.SendPeer(CoopMessage.PlayerTransform, false, w =>
        {
            w.Write(SceneManager.GetActiveScene().name);
            w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
            w.Write(yaw); w.Write(pitch);
            w.Write(p.IsSit); w.Write(p.IsRunning); w.Write(p.IsGrounded);
            w.Write(_local.IsFlashlightOn(RemoteVisual));
            w.Write(isAiming);
        });
    }

    private void SendLocalState()
    {
        if (_local.LocalHealth == null) return;
        int hp = _local.LocalHealth.CurrentHealth;
        int maxHp = Math.Max(1, _local.LocalHealth.maximumHealth);
        int critHp = Math.Max(0, _local.LocalHealth.CryticalHealth);
        bool dead = _local.LocalHealth.IsDead;
        var heal = _local.ResolveHealController();
        int essence = heal != null ? heal.HealCount : -1;
        int maxEssence = heal != null ? Math.Max(1, heal.MaxHeal) : 100;
        if (dead) OnLocalPlayerDeath(_local.LocalHealth);
        string scene = SceneManager.GetActiveScene().name;
        _session.SendPeer(CoopMessage.PlayerState, false, w =>
        {
            w.Write(scene);
            w.Write(hp);
            w.Write(dead);
            w.Write(maxHp);
            w.Write(critHp);
            w.Write(essence);
            w.Write(maxEssence);
        });
    }

    private void HandleTransform(uint sequence, BinaryReader reader)
    {
        if (sequence <= _lastTransformSeq)
        {
            _droppedTransformPackets++;
            CoopLog.ThrottledWarn("NET", "drop_player_transform", 5f, $"Dropped out-of-order PlayerTransform seq={sequence} <= {_lastTransformSeq}");
            return;
        }
        string pktScene = reader.ReadString();
        string activeScene = SceneManager.GetActiveScene().name;
        if (pktScene != activeScene || reader.BaseStream.Length - reader.BaseStream.Position < 24)
        {
            if (pktScene != activeScene)
                CoopLog.ThrottledWarn("SCENE", "partner_scene_mismatch", 3f, $"Partner is in scene '{pktScene}' while local is in '{activeScene}'");
            return;
        }
        _lastTransformSeq = sequence;
        var pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        float yaw = reader.ReadSingle();
        float pitch = reader.ReadSingle();
        bool sit = reader.ReadBoolean();
        bool run = reader.ReadBoolean();
        bool grounded = reader.ReadBoolean();
        bool flashlightOn = reader.ReadBoolean();
        bool isAiming = reader.BaseStream.Position < reader.BaseStream.Length && reader.ReadBoolean();

        float now = Time.realtimeSinceStartup;
        if (_hasRemotePosition && now > _remotePositionTime + 0.001f)
        {
            float jumpDist = Vector3.Distance(pos, _remotePosition);
            if (jumpDist > 4f)
                CoopLog.ThrottledWarn("PARTNER", "partner_snap", 2f, $"Partner position jump {jumpDist:F1}m ({_remotePosition:F1} -> {pos:F1})");
            _remoteVelocity = Vector3.ClampMagnitude((pos - _remotePosition) / (now - _remotePositionTime), 12f);
        }
        _remotePosition = pos;
        _remotePositionTime = now;
        _hasRemotePosition = true;
        RemoteVisual?.SetTargetState(pos, yaw, pitch, sit, run, grounded, flashlightOn, isAiming);

        if (!_remoteStateInit)
        {
            _remoteStateInit = true;
            _prevRemoteSit = sit;
            _prevRemoteRun = run;
            _prevRemoteGrounded = grounded;
            _prevRemoteAim = isAiming;
            _prevRemoteFlashlight = flashlightOn;
            CoopLog.Info("PARTNER", $"Partner synced at {pos:F1}");
        }
        else
        {
            if (sit != _prevRemoteSit) { CoopLog.Info("PARTNER", sit ? "Partner crouch" : "Partner stand"); _prevRemoteSit = sit; }
            if (run != _prevRemoteRun) { CoopLog.ThrottledInfo("PARTNER", "remote_run", 1.5f, run ? "Partner sprint start" : "Partner sprint stop"); _prevRemoteRun = run; }
            if (grounded != _prevRemoteGrounded) { CoopLog.ThrottledInfo("PARTNER", "remote_air", 0.5f, grounded ? "Partner landed" : "Partner jumped/airborne"); _prevRemoteGrounded = grounded; }
            if (isAiming != _prevRemoteAim) { CoopLog.ThrottledInfo("PARTNER", "remote_aim", 0.5f, isAiming ? "Partner ADS start" : "Partner ADS stop"); _prevRemoteAim = isAiming; }
            if (flashlightOn != _prevRemoteFlashlight) { CoopLog.Info("PARTNER", flashlightOn ? "Partner flashlight ON" : "Partner flashlight OFF"); _prevRemoteFlashlight = flashlightOn; }
        }
    }

    private void HandleWeapon(uint sequence, BinaryReader reader)
    {
        if (reader.ReadString() != SceneManager.GetActiveScene().name) return;
        string weaponName = reader.ReadString();
        string normalized = AssetManager.NormalizeAssetName(weaponName);
        if (!string.Equals(_remoteWeapon, normalized, StringComparison.OrdinalIgnoreCase))
            CoopLog.Info("PARTNER", $"Partner switched weapon: '{(string.IsNullOrEmpty(_remoteWeapon) ? "none" : _remoteWeapon)}' -> '{(string.IsNullOrEmpty(normalized) ? "none" : normalized)}'");
        _remoteWeapon = normalized;
        RemoteVisual?.SetWeapon(_remoteWeapon);
    }

    private void HandleState(uint sequence, BinaryReader reader)
    {
        if (reader.ReadString() != SceneManager.GetActiveScene().name) return;
        int hp = reader.ReadInt32();
        bool dead = reader.ReadBoolean();
        if (hp != _prevRemoteHp)
        {
            int delta = _prevRemoteHp >= 0 ? hp - _prevRemoteHp : 0;
            string sign = delta > 0 ? $"+{delta}" : delta.ToString();
            CoopLog.Info("PARTNER", $"Partner HP: {_prevRemoteHp} -> {hp} ({sign})");
            _prevRemoteHp = hp;
        }
        PartnerHealth = hp;
        PartnerDead = dead;
        if (reader.BaseStream.Length - reader.BaseStream.Position >= 16)
        {
            PartnerMaxHealth = Math.Max(1, reader.ReadInt32());
            PartnerCriticalHealth = Math.Max(0, reader.ReadInt32());
            PartnerEssence = reader.ReadInt32();
            PartnerMaxEssence = Math.Max(1, reader.ReadInt32());
        }
        if (PartnerDead) QueuePartnerDeath();
    }

    private void HandleDeath(uint sequence, BinaryReader reader)
    {
        if (reader.ReadString() == _session.SessionScene && _session.SessionScene != null)
            QueuePartnerDeath();
    }

    private void QueuePartnerDeath()
    {
        if (PendingRemoteDeath || _remoteDeathRequested || _deathSent || _session.SessionScene == null) return;
        PendingRemoteDeath = true;
        PartnerDeathAt = Time.realtimeSinceStartup + PartnerDeathDelay;
        PartnerDead = true;
        Plugin.Log.LogInfo($"[COOP DEATH] Partner died; local death in {PartnerDeathDelay:0.0}s");
    }

    private void ApplyPartnerDeath()
    {
        if (Time.realtimeSinceStartup < PartnerDeathAt || _remoteDeathRequested || !_session.LocalSceneLoaded
            || _session.SessionScene == null || _session.CurrentSceneName != _session.SessionScene
            || _local.LocalHealth == null || _local.LocalHealth.IsDead) return;
        _remoteDeathRequested = true;
        PendingRemoteDeath = false;
        PartnerDead = true;
        try
        {
            var helper = _local.LocalPlayer != null ? _local.LocalPlayer.GetComponentInChildren<PlayerInstanceHelper>() : null;
            if (helper != null) helper.KillPlayer();
            else _local.LocalHealth.DamageBypassLastShoot(Math.Max(1, _local.LocalHealth.CurrentHealth + 1));
        }
        catch (Exception ex)
        {
            _remoteDeathRequested = false;
            Plugin.Log.LogError($"[COOP DEATH] Could not kill local player: {ex}");
        }
    }
}
