using System;
using System.IO;
using DaiCoop.Core;
using DaiCoop.Networking;
using DaiCoop.Sync;
using Daisen.Level;
using Steamworks;
using UnityEngine;

namespace DaiCoop.Bloodstorm;

internal sealed class BloodstormWaveModule : ICoopModule
{
    private readonly CoopSession _session;
    private readonly NetworkEntityRegistry _entities;

    private bool _allowWaveStart;
    private bool _firstWaveCountdownArmed;
    private bool _pendingRemoteWave;
    private int _pendingRemoteWaveNumber;
    private int _remoteEnemyTargetWave;
    private int _remoteEnemyTarget;
    private int _loggedEnemyTargetWave;
    private bool _pendingHostWave;
    private bool _guestWaveBlocked;
    private int _blockedHostWave = -1;
    private float _waveProgressTimer;
    private int _reportedWave;
    private bool _waveSawEnemies;
    private bool _waveBlockedLogged;
    private bool _guestWaveStarted;
    private int _guestOriginalStartWave = -1;

    // Last values sent in WaveProgress - skip send when nothing changed
    private int _lastProgressWave = -1;
    private int _lastProgressAlive = -1;
    private int _lastProgressPending = -1;
    private bool _lastProgressClear;

    public bool ShouldRetryHeldWave(BloodstormManager manager) =>
        manager != null && (_pendingHostWave || _guestWaveBlocked || (_waveBlockedLogged && manager.CurrentWave < manager.StartWave))
        && manager.CurrentAliveEnemiesCount == 0 && manager._pendingSpawns == 0 && !manager._isSpawning;

    public BloodstormWaveModule(CoopSession session, NetworkEntityRegistry entities)
    {
        _session = session;
        _entities = entities;
    }

    public static int ReadLocalStartWave()
    {
        try { return Math.Clamp(BloodstormStaticData.StartWave, 1, 100000); }
        catch { return 1; }
    }

    public void ApplyHostStartWave(int hostStartWave)
    {
        hostStartWave = Math.Clamp(hostStartWave, 1, 100000);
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
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP WAVE] Apply start wave: {ex.Message}"); }
    }

    public void RestoreGuestStartWave()
    {
        if (_guestOriginalStartWave < 0) return;
        int original = _guestOriginalStartWave;
        _guestOriginalStartWave = -1;
        try { BloodstormStaticData.SetStartWave(original); }
        catch (Exception ex) { CoopLog.ThrottledWarn("WAVE", "restore_start_wave", 5f, $"RestoreGuestStartWave failed: {ex.Message}"); }
    }

    public void RegisterPackets(PacketRouter router)
    {
        router.Register(CoopMessage.WaveStart, (_, _, r) => HandleWaveStart(r));
        router.Register(CoopMessage.WaveProgress, (sender, _, r) => HandleWaveProgress(sender, r));
    }

    public void OnBothPlayersReady()
    {
        // Daisen's own Update starts the first wave when this countdown ends; MayStartWave held it until everyone loaded.
        var manager = _session.BloodstormManager;
        if (!_firstWaveCountdownArmed && manager != null)
        {
            _firstWaveCountdownArmed = true;
            manager.ReduceTimeToNextWave(manager.bloodstormData.WaitTime);
        }
        if (_pendingRemoteWave && !_session.IsHost)
        {
            StartRemoteWave();
        }
    }

    public void ConfigureSeed(BloodstormManager manager)
    {
        if (_session.SessionScene == null || !_session.HasLobby) return;
        _session.BloodstormManager = manager;
        ulong id = _session.CurrentLobby.m_SteamID;
        int seed = unchecked((int)((id ^ (id >> 32)) & 0x7fffffff));
        manager.useRandomSeed = false;
        manager.customSeed = seed;
        manager.useDynamicScaling = false;
        Plugin.Log.LogInfo($"[COOP WAVE] Shared seed {seed}, fixed scaling for {_session.SessionScene}");
    }

    public void OverrideEnemyTarget(BloodstormManager manager, int wave, ref int target)
    {
        if (_session.IsHost || _session.SessionScene == null || manager == null || _session.BloodstormManager == null
            || manager.Pointer != _session.BloodstormManager.Pointer || wave != _remoteEnemyTargetWave) return;
        target = _remoteEnemyTarget;
        if (_loggedEnemyTargetWave != wave)
        {
            _loggedEnemyTargetWave = wave;
            Plugin.Log.LogInfo($"[COOP WAVE] Guest wave {wave} target from host: {target}");
        }
    }

    public bool MayStartWave(BloodstormManager manager)
    {
        if (_session.MatchAborted) return false;
        if (_session.SessionScene == null) return true;
        if (!_session.LocalSceneLoaded || !_session.RemoteSceneLoaded)
        {
            if (!_waveBlockedLogged)
            {
                _waveBlockedLogged = true;
                Plugin.Log.LogInfo("[COOP SCENE] Wave held until both players load");
            }
            return false;
        }
        if (_session.IsHost)
        {
            // A run started at wave N sits at CurrentWave = N - 1 before its first wave, which no peer ever played.
            if (manager.CurrentWave >= manager.StartWave && !AreAllPeersClearForWave(manager.CurrentWave, out var blockingPeer))
            {
                _pendingHostWave = true;
                if (_blockedHostWave != manager.CurrentWave)
                {
                    _blockedHostWave = manager.CurrentWave;
                    if (blockingPeer != null)
                        Plugin.Log.LogInfo($"[COOP WAVE] Waiting for guest {blockingPeer.Name} wave {manager.CurrentWave}: remote={blockingPeer.Wave}, alive={blockingPeer.WaveAlive}, pending={blockingPeer.WavePending}");
                }
                return false;
            }
            int nextWave = manager.CurrentWave + 1;
            if (nextWave > 1) _entities.ClearAll();
            int target = manager.GetEnemyTargetForWave(nextWave);
            if (target < 0 || target > 1000) return false;
            if (!_session.SendPeer(CoopMessage.WaveStart, true, w => { w.Write(nextWave); w.Write(target); })) return false;
            _pendingHostWave = false;
            for (int i = 0; i < _session.PeerList.Count; i++)
                _session.PeerList[i].WaveClear = false;
            _firstWaveCountdownArmed = true;
            SetWaveRandomState(nextWave);
            Plugin.Log.LogInfo($"[COOP WAVE] Host started wave {nextWave}, target={target}");
            return true;
        }
        if (!_allowWaveStart) _guestWaveBlocked = true;
        return _allowWaveStart;
    }

    private void HandleWaveStart(BinaryReader reader)
    {
        if (_session.IsHost || _session.SessionScene == null) return;
        int requestedWave = reader.ReadInt32();
        int target = reader.ReadInt32();
        if (requestedWave < 1 || requestedWave > 100000 || target < 0 || target > 1000) return;
        _pendingRemoteWaveNumber = requestedWave;
        _remoteEnemyTargetWave = requestedWave;
        _remoteEnemyTarget = target;
        _pendingRemoteWave = true;
        if (_session.LocalSceneLoaded && _session.RemoteSceneLoaded)
            StartRemoteWave();
    }

    private void StartRemoteWave()
    {
        var manager = _session.BloodstormManager;
        if (manager == null) return;
        if (!_guestWaveStarted && _pendingRemoteWaveNumber != manager.CurrentWave + 1)
        {
            int previous = manager.CurrentWave;
            manager._startWave = _pendingRemoteWaveNumber;
            manager._currentWave = _pendingRemoteWaveNumber - 1;
            Plugin.Log.LogInfo($"[COOP WAVE] Guest aligned starting wave {previous + 1} -> {_pendingRemoteWaveNumber}");
        }
        if (_pendingRemoteWaveNumber <= manager.CurrentWave) { _pendingRemoteWave = false; return; }
        if (_pendingRemoteWaveNumber != manager.CurrentWave + 1) return;
        _pendingRemoteWave = false;
        if (_pendingRemoteWaveNumber > 1) _entities.ClearAll();
        _allowWaveStart = true;
        _guestWaveBlocked = false;
        _guestWaveStarted = true;
        SetWaveRandomState(_pendingRemoteWaveNumber);
        try { manager.StartNextWave(); }
        finally { _allowWaveStart = false; }
    }

    private bool AreAllPeersClearForWave(int wave, out PeerState blockingPeer)
    {
        blockingPeer = null;
        for (int i = 0; i < _session.PeerList.Count; i++)
        {
            var peer = _session.PeerList[i];
            if (!peer.PeerReady || !peer.SceneLoaded) continue;
            if (peer.Wave != wave || !peer.WaveClear)
            {
                blockingPeer = peer;
                return false;
            }
        }
        return true;
    }

    private void HandleWaveProgress(CSteamID sender, BinaryReader reader)
    {
        if (!_session.IsHost || _session.SessionScene == null) return;
        int wave = reader.ReadInt32();
        bool clear = reader.ReadBoolean();
        int alive = reader.ReadInt32();
        int pending = reader.ReadInt32();
        var peer = _session.GetPeer(sender);
        if (peer != null && wave >= peer.Wave && wave <= 100000)
        {
            peer.Wave = wave;
            peer.WaveClear = clear;
            peer.WaveAlive = alive;
            peer.WavePending = pending;
        }
    }

    private void SetWaveRandomState(int wave)
    {
        ulong lobby = _session.CurrentLobby.m_SteamID;
        int seed = unchecked((int)((lobby ^ (lobby >> 32)) + (uint)wave * 73856093u));
        UnityEngine.Random.InitState(seed);
    }

    public void OnTick(float dt)
    {
        if (!_session.HasPartner || !_session.LocalSceneLoaded || _session.SessionScene == null) return;
        var manager = _session.BloodstormManager;
        if (manager == null) return;

        if (!_session.IsHost)
        {
            int wave = manager.CurrentWave;
            if (wave != _reportedWave) { _reportedWave = wave; _waveSawEnemies = false; }
            if (manager.CurrentWaveEnemiesCount > 0 || manager.CurrentAliveEnemiesCount > 0 || manager._pendingSpawns > 0)
                _waveSawEnemies = true;
            bool clear = wave > 0 && _waveSawEnemies && manager.CurrentAliveEnemiesCount == 0
                && manager._pendingSpawns == 0 && !manager._isSpawning;
            _waveProgressTimer += Time.unscaledDeltaTime;
            if (_waveProgressTimer >= 0.5f)
            {
                _waveProgressTimer = 0f;
                int alive = manager.CurrentAliveEnemiesCount;
                int pending = manager._pendingSpawns;
                // Skip send when nothing changed since last report
                if (wave != _lastProgressWave || alive != _lastProgressAlive || pending != _lastProgressPending || clear != _lastProgressClear)
                {
                    _lastProgressWave = wave;
                    _lastProgressAlive = alive;
                    _lastProgressPending = pending;
                    _lastProgressClear = clear;
                    _session.SendToHost(CoopMessage.WaveProgress, true, w => { w.Write(wave); w.Write(clear); w.Write(alive); w.Write(pending); });
                }
            }
        }
        else if (_pendingHostWave && _session.RemoteSceneLoaded && AreAllPeersClearForWave(manager.CurrentWave, out _))
        {
            manager.StartNextWave();
        }
    }

    public void OnLateTick(float dt) { }
    public void OnSceneChanged(string oldScene, string newScene) { }

    public void OnSessionReset()
    {
        _allowWaveStart = false;
        _firstWaveCountdownArmed = false;
        _pendingRemoteWave = false;
        _pendingRemoteWaveNumber = 0;
        _remoteEnemyTargetWave = 0;
        _remoteEnemyTarget = 0;
        _loggedEnemyTargetWave = 0;
        _pendingHostWave = false;
        _guestWaveBlocked = false;
        _blockedHostWave = -1;
        _waveProgressTimer = 0f;
        _reportedWave = 0;
        _waveSawEnemies = false;
        _waveBlockedLogged = false;
        _guestWaveStarted = false;
        _lastProgressWave = -1;
        _lastProgressAlive = -1;
        _lastProgressPending = -1;
        _lastProgressClear = false;
        RestoreGuestStartWave();
    }
}
