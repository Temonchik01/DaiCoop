using System;
using System.IO;
using DaiCoop.Core;
using DaiCoop.Networking;
using DaiCoop.Sandbox;
using Daisen.Level;
using Daisen.Services;
using Daisen.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DaiCoop.Training;

internal sealed class TrainingSceneModule : ICoopModule
{
    private readonly CoopSession _session;
    private string _targetScene;
    private string _lastSent;
    private float _nextAttemptAt;

    public string TargetScene => _targetScene;

    public TrainingSceneModule(CoopSession session)
    {
        _session = session;
    }

    public static bool IsTrainingContext(string scene)
    {
        if (scene == "TrainingSpheresMenu") return true;
        var manager = TrainingSphereManager.Instance ?? UnityEngine.Object.FindObjectOfType<TrainingSphereManager>();
        return manager != null && manager.gameObject.scene.name == scene;
    }

    public static bool IsTrainingLevel(string scene)
    {
        if (string.IsNullOrWhiteSpace(scene) || scene == "TrainingSpheresMenu") return false;
        var manager = TrainingSphereManager.Instance ?? UnityEngine.Object.FindObjectOfType<TrainingSphereManager>();
        return manager != null && manager.gameObject.scene.name == scene;
    }

    public void SetGuestTarget(string scene)
    {
        if (_session.IsHost || string.IsNullOrWhiteSpace(scene)) return;
        _targetScene = scene;
        _nextAttemptAt = 0f;
        Plugin.Log.LogInfo($"[COOP TRAINING] Guest syncing to host scene {scene}");
    }

    public void RegisterPackets(PacketRouter router)
    {
        router.Register(CoopMessage.TrainingScene, (_, r) => HandleTrainingScene(r));
    }

    public bool TryHandleSceneStart(string target, out bool allowed)
    {
        allowed = true;
        string cur = _session.CurrentSceneName;
        bool route = target == "TrainingSpheresMenu"
            || target == "Sandbox" || target == "SandboxTrainingSpheres"
            || (target == "MainMenu" && (cur == "BloodstormHUB" || _targetScene != null
                || IsTrainingContext(cur) || SandboxSpawnModule.IsSandboxScene(cur)))
            || ((_targetScene != null || IsTrainingContext(cur) || SandboxSpawnModule.IsSandboxScene(cur))
                && !string.IsNullOrWhiteSpace(target) && target != "SceneLoader" && target != "BloodstormHUB"
                && (cur == "SceneLoader" || cur == "MainMenu" || IsTrainingContext(cur) || SandboxSpawnModule.IsSandboxScene(cur)));

        if (!route || !_session.PeerReady || !_session.HasPartner) return false;

        if (_session.IsHost)
        {
            if (_lastSent != target || cur == "SceneLoader")
            {
                _lastSent = target;
                _targetScene = target;
                _session.SendPeer(CoopMessage.TrainingScene, true, w => w.Write(target));
                Plugin.Log.LogInfo($"[COOP TRAINING] Host starting {target}");
            }
            allowed = true;
            return true;
        }

        if (_targetScene != target)
        {
            Plugin.Log.LogInfo($"[COOP TRAINING] Guest waiting for host instead of {target}");
            allowed = false;
            return true;
        }
        allowed = true;
        return true;
    }

    private void HandleTrainingScene(BinaryReader reader)
    {
        if (_session.IsHost) return;
        string scene = reader.ReadString();
        if (string.IsNullOrWhiteSpace(scene) || scene.Length > 128 || scene == "SceneLoader") return;
        string cur = _session.CurrentSceneName;
        bool allowedStart = scene == "TrainingSpheresMenu" || scene == "Sandbox" || scene == "SandboxTrainingSpheres"
            || (scene == "MainMenu" && cur == "BloodstormHUB");
        if (_targetScene == null && !allowedStart && !IsTrainingContext(cur) && !SandboxSpawnModule.IsSandboxScene(cur)) return;

        // Always follow the host's latest scene immediately (prevents Sandbox -> Training black screen).
        if (_targetScene != scene || cur != scene)
        {
            _targetScene = scene;
            _nextAttemptAt = 0f;
            Plugin.Log.LogInfo($"[COOP TRAINING] Host selected {scene}");
        }
    }

    public void OnTick(float dt)
    {
        if (_targetScene == null || !_session.PeerReady) return;
        if (_session.CurrentSceneName == _targetScene)
        {
            _targetScene = null;
            _lastSent = null;
            return;
        }
        if (_session.IsHost || _session.CurrentSceneName == "SceneLoader") return;
        if (Time.realtimeSinceStartup < _nextAttemptAt) return;
        _nextAttemptAt = Time.realtimeSinceStartup + 6f;

        SceneSyncModule.EnsureProfileForScene(_targetScene);
        SceneLoading.sceneToLoad = _targetScene;
        try
        {
            var ui = UnityEngine.Object.FindObjectOfType<LoadSceneUI>();
            if (ui != null)
            {
                Plugin.Log.LogInfo($"[COOP TRAINING] Guest entering SceneLoader for {_targetScene}");
                ui.LoadSceneByString("SceneLoader");
                return;
            }
            Plugin.Log.LogInfo($"[COOP TRAINING] Guest loading SceneLoader directly for {_targetScene}");
            SceneManager.LoadScene("SceneLoader");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[COOP TRAINING] Transition to {_targetScene}: {ex.Message}");
        }
    }

    public void OnLateTick(float dt) { }
    public void OnSceneChanged(string oldScene, string newScene) { }

    public void OnSessionReset()
    {
        _targetScene = null;
        _lastSent = null;
        _nextAttemptAt = 0f;
    }
}
