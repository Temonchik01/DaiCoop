using System;
using System.IO;
using DaiCoop.Networking;
using DaiCoop.Player;
using DaiCoop.Sandbox;
using DaiCoop.Training;
using Daisen.Level;
using Daisen.Services;
using Daisen.UI;
using UnityEngine;

namespace DaiCoop.Core;

internal sealed class SceneSyncModule : ICoopModule
{
    private readonly CoopSession _session;
    private readonly LocalPlayerTracker _local;
    private readonly TrainingSceneModule _training;
    private readonly Action _onResetSession;
    private readonly Action _onBothPlayersReady;
    private readonly Action<int> _onHostStartWaveReceived;
    private readonly Func<int> _readHostStartWave;

    private bool _hubTransitionPending;
    private bool _guestLoadStarted;
    private float _scenePrepareTimer;
    private float _sceneLoadedTimer;
    private int _hostStartWave = 1;

    public SceneSyncModule(
        CoopSession session,
        LocalPlayerTracker local,
        TrainingSceneModule training,
        Action onResetSession,
        Action onBothPlayersReady,
        Action<int> onHostStartWaveReceived,
        Func<int> readHostStartWave)
    {
        _session = session;
        _local = local;
        _training = training;
        _onResetSession = onResetSession;
        _onBothPlayersReady = onBothPlayersReady;
        _onHostStartWaveReceived = onHostStartWaveReceived;
        _readHostStartWave = readHostStartWave;
    }

    public void RegisterPackets(PacketRouter router)
    {
        router.Register(CoopMessage.ScenePrepare, (_, r) => HandleScenePrepare(r));
        router.Register(CoopMessage.SceneAck, (_, r) =>
        {
            if (_session.IsHost && r.ReadString() == _session.SessionScene)
                Plugin.Log.LogInfo($"[COOP SCENE] Guest loader started for {_session.SessionScene}");
        });
        router.Register(CoopMessage.SceneLoaded, (_, r) =>
        {
            if (r.ReadString() == _session.SessionScene)
            {
                if (!_session.RemoteSceneLoaded)
                    Plugin.Log.LogInfo($"[COOP SCENE] Peer loaded {_session.SessionScene}");
                _session.RemoteSceneLoaded = true;
            }
        });
    }

    public bool OnSceneLoaderRequested(string sceneName)
    {
        if (sceneName == "SceneLoader" && _session.CurrentSceneName == "BloodstormHUB" && _session.HasPartner)
        {
            if (!_session.IsHost && _session.SessionScene == null && _training.TargetScene == null)
            {
                _session.StatusText = "Bloodstorm запускає хост";
                return false;
            }
            _hubTransitionPending = true;
        }
        return true;
    }

    public bool MayStartScene(BasicSceneLoader loader)
    {
        string target = SceneLoading.sceneToLoad;
        if (_training.TryHandleSceneStart(target, out bool trainingAllowed))
            return trainingAllowed;

        if (!_hubTransitionPending || !_session.HasPartner) return true;
        if (string.IsNullOrWhiteSpace(target) || target == "BloodstormHUB") return true;

        if (_session.IsHost)
        {
            if (_session.SessionScene == null)
            {
                _session.SessionScene = target;
                _hostStartWave = _readHostStartWave();
                _session.StatusText = $"Завантаження {target}";
                Plugin.Log.LogInfo($"[COOP SCENE] Host starting {target}, startWave={_hostStartWave}");
                _session.SendPeer(CoopMessage.ScenePrepare, true, WriteScenePrepare);
            }
            return true;
        }

        if (_session.SessionScene == target)
        {
            if (_guestLoadStarted) return true;
            _guestLoadStarted = true;
            _session.StatusText = $"Завантаження {target}";
            _session.SendPeer(CoopMessage.SceneAck, true, w => w.Write(target));
            return true;
        }

        Plugin.Log.LogWarning($"[COOP SCENE] Guest target mismatch: expected {_session.SessionScene}, got {target}");
        return false;
    }

    public void OnTick(float dt)
    {
        if (!_session.HasPartner) return;
        if (_session.IsHost && _session.SessionScene != null && !_session.RemoteSceneLoaded)
        {
            _scenePrepareTimer += Time.unscaledDeltaTime;
            if (_scenePrepareTimer >= 2f)
            {
                _scenePrepareTimer = 0f;
                _session.SendPeer(CoopMessage.ScenePrepare, true, WriteScenePrepare);
            }
        }
        CheckSceneReady();
    }

    private void WriteScenePrepare(BinaryWriter w)
    {
        w.Write(_session.SessionScene ?? "");
        w.Write(_hostStartWave);
    }

    private void HandleScenePrepare(BinaryReader reader)
    {
        if (_session.IsHost) return;
        string scene = reader.ReadString();
        if (string.IsNullOrWhiteSpace(scene) || scene.Length > 128) return;
        int hostStartWave = reader.BaseStream.Length - reader.BaseStream.Position >= sizeof(int) ? reader.ReadInt32() : 1;
        if (_session.SessionScene == scene)
        {
            if (_guestLoadStarted) _session.SendPeer(CoopMessage.SceneAck, true, w => w.Write(scene));
            return;
        }
        if (_session.SessionScene != null) return;
        _onHostStartWaveReceived(hostStartWave);
        StartGuestScene(scene);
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
        _session.SessionScene = scene;
        SceneLoading.sceneToLoad = scene;
        _session.StatusText = $"Завантаження {scene}";
        ui.LoadSceneByString("SceneLoader");
    }

    private void CheckSceneReady()
    {
        if (_session.SessionScene == null || _session.MatchAborted) return;
        if (_session.LocalSceneLoaded && (_session.CurrentSceneName == "BloodstormHUB" || _session.CurrentSceneName == "MainMenu"))
        {
            Plugin.Log.LogInfo($"[COOP SCENE] Left {_session.SessionScene}; session reset");
            _onResetSession();
            return;
        }
        if (!_session.LocalSceneLoaded && _local.LocalPlayer != null && _local.RegisteredScene == _session.SessionScene
            && Time.frameCount >= _local.RegisteredFrame + 2)
        {
            _session.LocalSceneLoaded = true;
            Plugin.Log.LogInfo($"[COOP SCENE] Local player ready in {_session.SessionScene}");
            _session.SendPeer(CoopMessage.SceneLoaded, true, w => w.Write(_session.SessionScene));
        }
        if (_session.LocalSceneLoaded && !_session.RemoteSceneLoaded)
        {
            _sceneLoadedTimer += Time.unscaledDeltaTime;
            if (_sceneLoadedTimer >= 2f)
            {
                _sceneLoadedTimer = 0f;
                _session.SendPeer(CoopMessage.SceneLoaded, true, w => w.Write(_session.SessionScene));
            }
        }
        if (!_session.LocalSceneLoaded || !_session.RemoteSceneLoaded) return;
        _session.StatusText = $"Разом у {_session.SessionScene}";
        _onBothPlayersReady();
    }

    public void OnLateTick(float dt) { }
    public void OnSceneChanged(string oldScene, string newScene) { }

    public void OnSessionReset()
    {
        _hubTransitionPending = false;
        _guestLoadStarted = false;
        _scenePrepareTimer = 0f;
        _sceneLoadedTimer = 0f;
        _hostStartWave = 1;
    }
}
