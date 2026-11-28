using System;
using System.IO;
using DaiCoop.Assets;
using DaiCoop.Core;
using DaiCoop.Networking;
using DaiCoop.Visuals;
using Daisen.Player;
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
    }

    public void SpawnRemoteVisual(string characterId = AssetManager.DefaultCharacterId)
    {
        DestroyRemoteVisual();
        if (_local.LocalPlayer == null) return;
        var clone = _assets.InstantiateCharacter(characterId, _local.GetGroundedPosition(), _local.LocalPlayer.transform.eulerAngles.y);
        if (clone == null) return;
        RemoteVisual = new RemotePlayerVisual(clone, _local.ResolveFlashlight());
        Plugin.Log.LogInfo($"[COOP] Заспавнено візуал '{characterId}' у сцені {SceneManager.GetActiveScene().name}.");
    }

    public void DestroyRemoteVisual()
    {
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
            RemoteVisual.Teleport(frontPos, _local.LocalPlayer.transform.eulerAngles.y + 180f);
            Plugin.Log.LogInfo("[COOP] Тестового двійника заспавнено на підлозі перед вами (F4).");
        }
    }

    public void OnLocalPlayerDeath(PlayerHealth health)
    {
        if (_deathSent || _remoteDeathRequested || !_session.PeerReady || !_session.LocalSceneLoaded
            || _session.SessionScene == null || _session.CurrentSceneName != _session.SessionScene
            || health == null || _local.LocalHealth == null || health.Pointer != _local.LocalHealth.Pointer) return;
        _deathSent = true;
        _session.SendPeer(CoopMessage.PlayerDeath, true, w => w.Write(_session.SessionScene));
        Plugin.Log.LogInfo($"[COOP DEATH] Local player died in {_session.SessionScene}; notified partner");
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
        }
        if (PendingRemoteDeath) ApplyPartnerDeath();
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
        PartnerDead = false;
        _deathSent = false;
        _remoteDeathRequested = false;
        PendingRemoteDeath = false;
        PartnerDeathAt = 0f;
    }

    private void SendTransform()
    {
        Vector3 pos = _local.GetGroundedPosition();
        _local.GetViewAngles(out float yaw, out float pitch);
        var p = _local.LocalPlayer;
        _session.SendPeer(CoopMessage.PlayerTransform, false, w =>
        {
            w.Write(SceneManager.GetActiveScene().name);
            w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
            w.Write(yaw); w.Write(pitch);
            w.Write(p.IsSit); w.Write(p.IsRunning); w.Write(p.IsGrounded);
            w.Write(_local.IsFlashlightOn(RemoteVisual));
        });
    }

    private void SendLocalState()
    {
        if (_local.LocalHealth == null) return;
        int hp = _local.LocalHealth.CurrentHealth;
        bool dead = _local.LocalHealth.IsDead;
        if (dead) OnLocalPlayerDeath(_local.LocalHealth);
        string scene = SceneManager.GetActiveScene().name;
        _session.SendPeer(CoopMessage.PlayerState, false, w => { w.Write(scene); w.Write(hp); w.Write(dead); });
    }

    private void HandleTransform(uint sequence, BinaryReader reader)
    {
        if (sequence <= _lastTransformSeq) return;
        if (reader.ReadString() != SceneManager.GetActiveScene().name || reader.BaseStream.Length - reader.BaseStream.Position < 24) return;
        _lastTransformSeq = sequence;
        var pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        float yaw = reader.ReadSingle();
        float pitch = reader.ReadSingle();
        bool sit = reader.ReadBoolean();
        bool run = reader.ReadBoolean();
        bool grounded = reader.ReadBoolean();
        bool flashlightOn = reader.ReadBoolean();

        float now = Time.realtimeSinceStartup;
        if (_hasRemotePosition && now > _remotePositionTime + 0.001f)
            _remoteVelocity = Vector3.ClampMagnitude((pos - _remotePosition) / (now - _remotePositionTime), 12f);
        _remotePosition = pos;
        _remotePositionTime = now;
        _hasRemotePosition = true;
        RemoteVisual?.SetTargetState(pos, yaw, pitch, sit, run, grounded, flashlightOn);
    }

    private void HandleState(uint sequence, BinaryReader reader)
    {
        if (reader.ReadString() != SceneManager.GetActiveScene().name) return;
        PartnerHealth = reader.ReadInt32();
        PartnerDead = reader.ReadBoolean();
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
