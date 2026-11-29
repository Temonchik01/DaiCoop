using System;
using System.IO;
using System.Text;
using DaiCoop.Assets;
using DaiCoop.Core;
using DaiCoop.Networking;
using DaiCoop.Visuals;
using Daisen.Player;
using Daisen.Weapon;
using Steamworks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DaiCoop.Player;

internal sealed class PlayerSyncModule : ICoopModule
{
    private const float SendInterval = 0.033f; // 30 Hz
    private const float BleedTickInterval = 1.0f;

    private readonly CoopSession _session;
    private readonly LocalPlayerTracker _local;
    private readonly AssetManager _assets;

    private RemotePlayerVisual _dummyVisual;

    public RemotePlayerVisual RemoteVisual => _dummyVisual ?? _session.PrimaryPeer?.Visual;
    public int PartnerHealth => _session.PrimaryPeer != null ? _session.PrimaryPeer.Health : -1;
    public int PartnerMaxHealth => _session.PrimaryPeer != null ? _session.PrimaryPeer.MaxHealth : 100;
    public int PartnerCriticalHealth => _session.PrimaryPeer != null ? _session.PrimaryPeer.CriticalHealth : 30;
    public int PartnerEssence => _session.PrimaryPeer != null ? _session.PrimaryPeer.Essence : -1;
    public int PartnerMaxEssence => _session.PrimaryPeer != null ? _session.PrimaryPeer.MaxEssence : 100;
    public bool PartnerDead => _session.PrimaryPeer != null && _session.PrimaryPeer.Dead;

    public bool PendingRemoteDeath { get; private set; }
    public string DeadPartnerName { get; private set; } = "";
    private float _nextBleedTickAt;
    private int _bleedTicksApplied;

    private float _sendTimer;
    private float _healthSendTimer;
    private bool _deathSent;
    private Vector3 _lastSentPos;
    private float _lastSentYaw;
    private float _lastSentPitch;
    private bool _lastSentSit;
    private bool _lastSentRun;
    private bool _lastSentGrounded;
    private bool _lastSentAim;
    private bool _lastSentFlashlight;
    private float _idleTimer;
    private const float IdlePosSqThreshold = 0.0004f; // 2cm
    private const float IdleAngleThreshold = 1.0f;    // 1 degree
    private const float ForceResendInterval = 0.5f;
    private bool _remoteDeathRequested;
    private string _lastSentWeapon = string.Empty;
    private bool _dummyMode;
    private Vector3 _dummyPos;
    private float _dummyYaw;

    // Local action transition trackers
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
    private int _droppedTransformPackets;

    public bool IsDummyActive => _dummyMode && !_session.HasPartner && _dummyVisual != null;
    public int DroppedTransformPackets => _droppedTransformPackets;

    public PlayerSyncModule(CoopSession session, LocalPlayerTracker local, AssetManager assets)
    {
        _session = session;
        _local = local;
        _assets = assets;
    }

    public RemotePlayerVisual GetVisualForPeer(CSteamID peerId)
    {
        if (peerId == CSteamID.Nil) return RemoteVisual;
        return _session.GetPeer(peerId)?.Visual;
    }

    public void RegisterPackets(PacketRouter router)
    {
        router.Register(CoopMessage.PlayerTransform, HandleTransform);
        router.Register(CoopMessage.PlayerState, HandleState);
        router.Register(CoopMessage.PlayerDeath, HandleDeath);
        router.Register(CoopMessage.PlayerWeapon, HandleWeapon);
    }

    public void SpawnRemoteVisualForPeer(PeerState peer, string characterId = AssetManager.DefaultCharacterId)
    {
        if (peer == null || _local.LocalPlayer == null) return;
        peer.DestroyVisual();
        Vector3 spawnPos = peer.HasPosition ? peer.Position : _local.GetGroundedPosition();
        var clone = _assets.InstantiateCharacter(characterId, spawnPos, _local.LocalPlayer.transform.eulerAngles.y);
        if (clone == null) return;
        peer.Visual = new RemotePlayerVisual(clone, _local.ResolveFlashlight(), _assets);
        if (!string.IsNullOrEmpty(peer.Weapon))
            peer.Visual.SetWeapon(peer.Weapon);
        _lastSentWeapon = null;
        Plugin.Log.LogInfo($"[COOP] Заспавнено візуал '{characterId}' для {peer.Name} у сцені {SceneManager.GetActiveScene().name}.");
    }

    public void SpawnAllRemoteVisuals(string characterId = AssetManager.DefaultCharacterId)
    {
        if (_local.LocalPlayer == null) return;
        for (int i = 0; i < _session.PeerList.Count; i++)
            SpawnRemoteVisualForPeer(_session.PeerList[i], characterId);
    }

    public void DestroyAllRemoteVisuals()
    {
        _dummyMode = false;
        _dummyVisual?.Destroy();
        _dummyVisual = null;
        for (int i = 0; i < _session.PeerList.Count; i++)
            _session.PeerList[i].DestroyVisual();
    }

    public void TestSpawnDummy()
    {
        if (_local.LocalPlayer == null) return;
        _dummyVisual?.Destroy();
        _dummyVisual = null;
        var clone = _assets.InstantiateCharacter(AssetManager.DefaultCharacterId, _local.GetGroundedPosition(), _local.LocalPlayer.transform.eulerAngles.y);
        if (clone == null) return;
        _dummyVisual = new RemotePlayerVisual(clone, _local.ResolveFlashlight(), _assets);

        Vector3 frontPos = _local.GetGroundedPosition() + _local.LocalPlayer.transform.forward * 2.0f;
        float yaw = _local.LocalPlayer.transform.eulerAngles.y + 180f;
        _dummyPos = frontPos;
        _dummyYaw = yaw;
        _dummyMode = !_session.HasPartner;
        _dummyVisual.Teleport(frontPos, yaw);
        _dummyVisual.SetWeapon(GetLocalWeaponName());
        Plugin.Log.LogInfo("[COOP] Тестового двійника заспавнено на підлозі перед вами (F4) - копіює вашу зброю, приціл і постріли.");
    }

    public void OnLocalPlayerDeath(PlayerHealth health)
    {
        if (_deathSent || _remoteDeathRequested || !_session.PeerReady || !_session.LocalSceneLoaded
            || _session.SessionScene == null || _session.CurrentSceneName != _session.SessionScene
            || health == null || _local.LocalHealth == null || health.Pointer != _local.LocalHealth.Pointer) return;
        _deathSent = true;
        _session.SendPeer(CoopMessage.PlayerDeath, true, w => w.Write(_session.SessionScene));
        CoopLog.Warn("PLAYER", $"Local player died in {_session.SessionScene}; notified {_session.PeerList.Count} peer(s)");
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
        string localHp = _local.LocalHealth != null ? $"{_local.LocalHealth.CurrentHealth}{(_local.LocalHealth.IsDead ? " DEAD" : "")}" : "null";
        var sb = new StringBuilder(256);
        sb.Append($"Local: pos={localPos} hp={localHp} weapon='{_prevLocalWeapon}' | Peers={_session.PeerList.Count} droppedTransform={_droppedTransformPackets}");
        for (int i = 0; i < _session.PeerList.Count; i++)
        {
            var peer = _session.PeerList[i];
            string rPos = peer.HasPosition ? $"{peer.Position:F1} (age={Time.realtimeSinceStartup - peer.PositionTime:0.00}s)" : "none";
            sb.Append($" | [{peer.Name}: pos={rPos} hp={peer.Health}/{peer.MaxHealth} ess={peer.Essence}/{peer.MaxEssence} dead={peer.Dead} rtt={peer.RttMilliseconds:0}ms]");
        }
        return sb.ToString();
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
        if (PendingRemoteDeath) ApplyPartnerDeathBleed();
    }

    public void UpdateDummyMirror()
    {
        if (!IsDummyActive || _local.LocalPlayer == null) return;
        _local.GetViewAngles(out _, out float pitch);
        var p = _local.LocalPlayer;
        _dummyVisual.SetWeapon(GetLocalWeaponName());
        _dummyVisual.SetTargetState(
            _dummyPos,
            _dummyYaw,
            pitch,
            p.IsSit,
            p.IsRunning,
            p.IsGrounded,
            _local.IsFlashlightOn(_dummyVisual),
            IsLocalAiming());
    }

    public void OnLateTick(float dt)
    {
        _dummyVisual?.UpdateInterpolation(dt);
        for (int i = 0; i < _session.PeerList.Count; i++)
            _session.PeerList[i].Visual?.UpdateInterpolation(dt);
    }

    public void OnSceneChanged(string oldScene, string newScene)
    {
        // null forces a resend even when the new scene's weapon is "" (unarmed in the hub).
        _lastSentWeapon = null;
        for (int i = 0; i < _session.PeerList.Count; i++)
        {
            var peer = _session.PeerList[i];
            peer.Weapon = string.Empty;
            peer.Visual?.SetWeapon(string.Empty);
        }
    }

    public void OnSessionReset()
    {
        _healthSendTimer = 0f;
        _deathSent = false;
        _remoteDeathRequested = false;
        PendingRemoteDeath = false;
        DeadPartnerName = "";
        _nextBleedTickAt = 0f;
        _bleedTicksApplied = 0;
        _lastSentWeapon = string.Empty;
        _droppedTransformPackets = 0;
    }

    public void ResendWeaponTo(PeerState peer)
    {
        if (peer == null || _local.LocalPlayer == null) return;
        string current = GetLocalWeaponName();
        _session.SendToPeer(peer, CoopMessage.PlayerWeapon, true, w =>
        {
            w.Write(SceneManager.GetActiveScene().name);
            w.Write(current);
        });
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
        bool sit = p.IsSit;
        bool run = p.IsRunning;
        bool grounded = p.IsGrounded;
        bool flashlightOn = _local.IsFlashlightOn(RemoteVisual);

        bool changed = (pos - _lastSentPos).sqrMagnitude >= IdlePosSqThreshold
                    || Mathf.Abs(Mathf.DeltaAngle(yaw, _lastSentYaw)) >= IdleAngleThreshold
                    || Mathf.Abs(Mathf.DeltaAngle(pitch, _lastSentPitch)) >= IdleAngleThreshold
                    || sit != _lastSentSit
                    || run != _lastSentRun
                    || grounded != _lastSentGrounded
                    || isAiming != _lastSentAim
                    || flashlightOn != _lastSentFlashlight;

        // Use SendInterval (fixed 30Hz tick) for the idle accumulator - not Time.deltaTime which varies by framerate.
        _idleTimer += SendInterval;
        if (!changed && _idleTimer < ForceResendInterval) return;

        _idleTimer = 0f;
        _lastSentPos = pos;
        _lastSentYaw = yaw;
        _lastSentPitch = pitch;
        _lastSentSit = sit;
        _lastSentRun = run;
        _lastSentGrounded = grounded;
        _lastSentAim = isAiming;
        _lastSentFlashlight = flashlightOn;

        _session.SendPeer(CoopMessage.PlayerTransform, false, w =>
        {
            w.Write(SceneManager.GetActiveScene().name);
            w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
            w.Write(yaw); w.Write(pitch);
            w.Write(sit); w.Write(run); w.Write(grounded);
            w.Write(flashlightOn);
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

    private void HandleTransform(CSteamID sender, uint sequence, BinaryReader reader)
    {
        var peer = _session.GetPeer(sender);
        if (peer == null) return;

        if (sequence <= peer.LastTransformSeq)
        {
            _droppedTransformPackets++;
            CoopLog.ThrottledWarn("NET", $"drop_tx_{sender.m_SteamID}", 5f, $"Dropped out-of-order PlayerTransform from {peer.Name} seq={sequence} <= {peer.LastTransformSeq}");
            return;
        }
        string pktScene = reader.ReadString();
        string activeScene = SceneManager.GetActiveScene().name;
        if (pktScene != activeScene || reader.BaseStream.Length - reader.BaseStream.Position < 24)
        {
            if (pktScene != activeScene)
                CoopLog.ThrottledWarn("SCENE", $"scene_mismatch_{sender.m_SteamID}", 3f, $"{peer.Name} is in scene '{pktScene}' while local is in '{activeScene}'");
            return;
        }
        peer.LastTransformSeq = sequence;
        var pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        float yaw = reader.ReadSingle();
        float pitch = reader.ReadSingle();
        bool sit = reader.ReadBoolean();
        bool run = reader.ReadBoolean();
        bool grounded = reader.ReadBoolean();
        bool flashlightOn = reader.ReadBoolean();
        bool isAiming = reader.BaseStream.Position < reader.BaseStream.Length && reader.ReadBoolean();

        float now = Time.realtimeSinceStartup;
        if (peer.HasPosition && now > peer.PositionTime + 0.001f)
        {
            float jumpDist = Vector3.Distance(pos, peer.Position);
            if (jumpDist > 4f)
                CoopLog.ThrottledWarn("PARTNER", $"snap_{sender.m_SteamID}", 2f, $"{peer.Name} position jump {jumpDist:F1}m ({peer.Position:F1} -> {pos:F1})");
            peer.Velocity = Vector3.ClampMagnitude((pos - peer.Position) / (now - peer.PositionTime), 12f);
        }
        peer.Position = pos;
        peer.PositionTime = now;
        peer.HasPosition = true;

        if (peer.Visual == null && _local.LocalPlayer != null)
            SpawnRemoteVisualForPeer(peer);
        peer.Visual?.SetTargetState(pos, yaw, pitch, sit, run, grounded, flashlightOn, isAiming);

        if (!peer.StateInit)
        {
            peer.StateInit = true;
            peer.PrevSit = sit;
            peer.PrevRun = run;
            peer.PrevGrounded = grounded;
            peer.PrevAim = isAiming;
            peer.PrevFlashlight = flashlightOn;
            CoopLog.Info("PARTNER", $"{peer.Name} synced at {pos:F1}");
        }
        else
        {
            if (sit != peer.PrevSit) { CoopLog.Info("PARTNER", $"{peer.Name} {(sit ? "crouch" : "stand")}"); peer.PrevSit = sit; }
            if (run != peer.PrevRun) { CoopLog.ThrottledInfo("PARTNER", $"run_{sender.m_SteamID}", 1.5f, $"{peer.Name} {(run ? "sprint start" : "sprint stop")}"); peer.PrevRun = run; }
            if (grounded != peer.PrevGrounded) { CoopLog.ThrottledInfo("PARTNER", $"air_{sender.m_SteamID}", 0.5f, $"{peer.Name} {(grounded ? "landed" : "jumped/airborne")}"); peer.PrevGrounded = grounded; }
            if (isAiming != peer.PrevAim) { CoopLog.ThrottledInfo("PARTNER", $"aim_{sender.m_SteamID}", 0.5f, $"{peer.Name} {(isAiming ? "ADS start" : "ADS stop")}"); peer.PrevAim = isAiming; }
            if (flashlightOn != peer.PrevFlashlight) { CoopLog.Info("PARTNER", $"{peer.Name} flashlight {(flashlightOn ? "ON" : "OFF")}"); peer.PrevFlashlight = flashlightOn; }
        }
    }

    private void HandleWeapon(CSteamID sender, uint sequence, BinaryReader reader)
    {
        var peer = _session.GetPeer(sender);
        if (peer == null || reader.ReadString() != SceneManager.GetActiveScene().name) return;
        string weaponName = reader.ReadString();
        string normalized = AssetManager.NormalizeAssetName(weaponName);
        if (!string.Equals(peer.Weapon, normalized, StringComparison.OrdinalIgnoreCase))
            CoopLog.Info("PARTNER", $"{peer.Name} switched weapon: '{(string.IsNullOrEmpty(peer.Weapon) ? "none" : peer.Weapon)}' -> '{(string.IsNullOrEmpty(normalized) ? "none" : normalized)}'");
        peer.Weapon = normalized;
        peer.Visual?.SetWeapon(peer.Weapon);
    }

    private void HandleState(CSteamID sender, uint sequence, BinaryReader reader)
    {
        var peer = _session.GetPeer(sender);
        if (peer == null || reader.ReadString() != SceneManager.GetActiveScene().name) return;
        int hp = reader.ReadInt32();
        bool dead = reader.ReadBoolean();
        if (hp != peer.PrevHp)
        {
            int delta = peer.PrevHp >= 0 ? hp - peer.PrevHp : 0;
            string sign = delta > 0 ? $"+{delta}" : delta.ToString();
            CoopLog.Info("PARTNER", $"{peer.Name} HP: {peer.PrevHp} -> {hp} ({sign})");
            peer.PrevHp = hp;
        }
        peer.Health = hp;
        peer.Dead = dead;
        if (reader.BaseStream.Length - reader.BaseStream.Position >= 16)
        {
            peer.MaxHealth = Math.Max(1, reader.ReadInt32());
            peer.CriticalHealth = Math.Max(0, reader.ReadInt32());
            peer.Essence = reader.ReadInt32();
            peer.MaxEssence = Math.Max(1, reader.ReadInt32());
        }
        if (dead) QueuePartnerDeath(peer.Name);
    }

    private void HandleDeath(CSteamID sender, uint sequence, BinaryReader reader)
    {
        var peer = _session.GetPeer(sender);
        if (reader.ReadString() == _session.SessionScene && _session.SessionScene != null)
        {
            if (peer != null) peer.Dead = true;
            QueuePartnerDeath(peer?.Name ?? "Напарник");
        }
    }

    private void QueuePartnerDeath(string deadName)
    {
        if (PendingRemoteDeath || _remoteDeathRequested || _deathSent || _session.SessionScene == null) return;
        PendingRemoteDeath = true;
        DeadPartnerName = string.IsNullOrWhiteSpace(deadName) ? "НАПАРНИК" : deadName;
        _nextBleedTickAt = Time.realtimeSinceStartup + 0.5f;
        _bleedTicksApplied = 0;
        CoopLog.Warn("PLAYER", $"{DeadPartnerName} died; starting dramatic bleed damage on local player");
    }

    private void ApplyPartnerDeathBleed()
    {
        if (_remoteDeathRequested || !_session.LocalSceneLoaded
            || _session.SessionScene == null || _session.CurrentSceneName != _session.SessionScene
            || _local.LocalHealth == null) return;

        if (_local.LocalHealth.IsDead)
        {
            _remoteDeathRequested = true;
            PendingRemoteDeath = false;
            return;
        }

        float now = Time.realtimeSinceStartup;
        if (now < _nextBleedTickAt) return;
        _nextBleedTickAt = now + BleedTickInterval;
        _bleedTicksApplied++;

        try
        {
            int maxHp = Math.Max(100, _local.LocalHealth.maximumHealth);
            int curHp = _local.LocalHealth.CurrentHealth;
            int tickDmg = Math.Max(25, (int)Math.Ceiling(maxHp * 0.25f));

            // Dramatic hits while alive; final tick or failsafe tick bypasses LastShoot so death is guaranteed
            if (curHp > tickDmg && _bleedTicksApplied < 6)
            {
                _local.LocalHealth.Damage(tickDmg, null);
            }
            else
            {
                _local.LocalHealth.DamageBypassLastShoot(Math.Max(tickDmg, curHp + 10));
                if (_local.LocalHealth.IsDead || _bleedTicksApplied >= 8)
                {
                    if (!_local.LocalHealth.IsDead)
                    {
                        var helper = _local.LocalPlayer != null ? _local.LocalPlayer.GetComponentInChildren<PlayerInstanceHelper>() : null;
                        if (helper != null) helper.KillPlayer();
                    }
                    _remoteDeathRequested = true;
                    PendingRemoteDeath = false;
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[COOP DEATH] Could not apply bleed tick: {ex}");
        }
    }
}
