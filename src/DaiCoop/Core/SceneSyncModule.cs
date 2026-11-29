using System;
using System.IO;
using DaiCoop.Networking;
using DaiCoop.Player;
using DaiCoop.Sandbox;
using DaiCoop.Training;
using Daisen.Level;
using Daisen.Service;
using Daisen.Services;
using Daisen.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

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
    private string _pendingGuestScene;
    private float _pendingGuestSceneAt;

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
        router.Register(CoopMessage.ScenePrepare, (_, _, r) => HandleScenePrepare(r));
        router.Register(CoopMessage.HostScene, (_, _, r) => HandleHostScene(r));
        router.Register(CoopMessage.SceneAck, (sender, _, r) =>
        {
            if (_session.IsHost && r.ReadString() == _session.SessionScene)
            {
                var peer = _session.GetPeer(sender);
                Plugin.Log.LogInfo($"[COOP SCENE] Guest {peer?.Name ?? sender.m_SteamID.ToString()} loader started for {_session.SessionScene}");
            }
        });
        router.Register(CoopMessage.SceneLoaded, (sender, _, r) =>
        {
            if (r.ReadString() == _session.SessionScene)
            {
                var peer = _session.GetPeer(sender);
                if (peer != null)
                {
                    if (!peer.SceneLoaded)
                        Plugin.Log.LogInfo($"[COOP SCENE] Peer {peer.Name} loaded {_session.SessionScene}");
                    peer.SceneLoaded = true;
                }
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

        if (target == "BloodstormHUB")
        {
            if (_session.IsHost && _session.PeerReady && _session.CurrentSceneName != "BloodstormHUB")
                _session.SendPeer(CoopMessage.HostScene, true, w => w.Write("BloodstormHUB"));
            return true;
        }
        if (!_hubTransitionPending || !_session.HasPartner) return true;
        if (string.IsNullOrWhiteSpace(target)) return true;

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
            _session.SendToHost(CoopMessage.SceneAck, true, w => w.Write(target));
            return true;
        }

        Plugin.Log.LogWarning($"[COOP SCENE] Guest target mismatch: expected {_session.SessionScene}, got {target}");
        return false;
    }

    public void OnTick(float dt)
    {
        if (!_session.HasPartner) return;
        TickPendingGuestScene();
        if (_session.IsHost && _session.SessionScene != null && !_session.RemoteSceneLoaded)
        {
            _scenePrepareTimer += Time.unscaledDeltaTime;
            if (_scenePrepareTimer >= 2f)
            {
                _scenePrepareTimer = 0f;
                for (int i = 0; i < _session.PeerList.Count; i++)
                {
                    var peer = _session.PeerList[i];
                    if (peer.PeerReady && !peer.SceneLoaded)
                        _session.SendToPeer(peer, CoopMessage.ScenePrepare, true, WriteScenePrepare);
                }
            }
        }
        CheckSceneReady();
    }

    public void SendHostCurrentScene(PeerState targetPeer = null)
    {
        if (!_session.IsHost || !_session.PeerReady) return;
        string scene = _session.CurrentSceneName;
        if (string.IsNullOrWhiteSpace(scene) || scene == "SceneLoader" || scene == "InitByStart"
            || scene == "Disclaimer" || scene == "SplashScreen" || scene == "TrainingSphereEndScreen")
            return;

        if (_session.BloodstormManager == null && scene != "BloodstormHUB")
            _session.BloodstormManager = UnityEngine.Object.FindObjectOfType<BloodstormManager>();

        if (_session.BloodstormManager != null && scene != "BloodstormHUB")
        {
            if (_session.SessionScene == null)
            {
                _session.SessionScene = scene;
                int currentWave = _session.BloodstormManager.CurrentWave;
                _hostStartWave = currentWave > 0 ? currentWave : _readHostStartWave();
            }
            CoopLog.Info("SCENE", $"Syncing joining guest {(targetPeer != null ? targetPeer.Name : "all")} to Bloodstorm {scene}, startWave={_hostStartWave}");
            if (targetPeer != null)
                _session.SendToPeer(targetPeer, CoopMessage.ScenePrepare, true, WriteScenePrepare);
            else
                _session.SendPeer(CoopMessage.ScenePrepare, true, WriteScenePrepare);
            return;
        }

        CoopLog.Info("SCENE", $"Syncing joining guest {(targetPeer != null ? targetPeer.Name : "all")} to host scene {scene}");
        if (targetPeer != null)
            _session.SendToPeer(targetPeer, CoopMessage.HostScene, true, w => w.Write(scene));
        else
            _session.SendPeer(CoopMessage.HostScene, true, w => w.Write(scene));
    }

    private void HandleHostScene(BinaryReader reader)
    {
        if (_session.IsHost) return;
        string scene = reader.ReadString();
        if (string.IsNullOrWhiteSpace(scene) || scene.Length > 128 || scene == "SceneLoader") return;
        if (_session.CurrentSceneName == scene || _session.SessionScene == scene) return;

        if (scene == "BloodstormHUB")
        {
            _pendingGuestScene = scene;
            _pendingGuestSceneAt = 0f;
            _session.StatusText = $"Завантаження {scene}";
            Plugin.Log.LogInfo($"[COOP SCENE] Host is in {scene}; guest transitioning");
            return;
        }

        _pendingGuestScene = null;
        _session.StatusText = $"Завантаження {scene}";
        _training.SetGuestTarget(scene);
    }

    private void TickPendingGuestScene()
    {
        if (_pendingGuestScene == null || !_session.PeerReady || _session.IsHost) return;
        string cur = _session.CurrentSceneName;
        if (cur == _pendingGuestScene)
        {
            _pendingGuestScene = null;
            return;
        }
        if (string.IsNullOrWhiteSpace(cur) || cur == "SceneLoader" || cur == "InitByStart"
            || cur == "Disclaimer" || cur == "SplashScreen")
            return;
        if (Time.realtimeSinceStartup < _pendingGuestSceneAt) return;
        _pendingGuestSceneAt = Time.realtimeSinceStartup + 6f;

        EnsureProfileForScene(_pendingGuestScene);
        SceneLoading.sceneToLoad = _pendingGuestScene;
        var ui = UnityEngine.Object.FindObjectOfType<LoadSceneUI>();
        if (ui != null)
        {
            Plugin.Log.LogInfo($"[COOP SCENE] Guest entering SceneLoader for {_pendingGuestScene}");
            ui.LoadSceneByString("SceneLoader");
        }
        else
        {
            Plugin.Log.LogInfo($"[COOP SCENE] Guest loading SceneLoader directly for {_pendingGuestScene}");
            SceneManager.LoadScene("SceneLoader");
        }
    }

    internal static void EnsureProfileForScene(string scene, bool forceBloodstorm = false)
    {
        if (string.IsNullOrWhiteSpace(scene)) return;
        string category = null;
        if (forceBloodstorm || scene == "BloodstormHUB" || scene == "Hospital" || scene == "TheLobbyBloodstorm"
            || scene == "ThePoolBloodstorm" || scene == "CrogisInstituteArena" || scene == "Arena1" || scene == "Arena2")
        {
            category = "Bloodstorm";
        }
        else if (scene == "TrainingSpheresMenu" || scene == "TheBulk"
            || scene.StartsWith("Tutorial", StringComparison.Ordinal)
            || scene.StartsWith("Ignis", StringComparison.Ordinal)
            || scene.StartsWith("Lumen", StringComparison.Ordinal)
            || scene.StartsWith("Arx", StringComparison.Ordinal))
        {
            category = "TrainingSpheres";
        }

        if (category == null) return;
        try
        {
            if (ProfileSystem.CurrentCategoryName == category && !string.IsNullOrWhiteSpace(ProfileSystem.CurrentProfileName))
                return;

            ProfileSystem.SetCategory(category);
            string profile = DifficultyStatic.CurrentDifficulty.ToString();
            if (string.IsNullOrWhiteSpace(profile)) profile = "Normal";
            ProfileSystem.SetProfile(profile);
            CoopLog.Info("SCENE", $"Active save profile set to {ProfileSystem.CurrentCategoryName}/{ProfileSystem.CurrentProfileName}");
        }
        catch (Exception ex)
        {
            CoopLog.Warn("SCENE", $"EnsureProfileForScene('{scene}') failed: {ex.Message}");
        }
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
            if (_guestLoadStarted) _session.SendToHost(CoopMessage.SceneAck, true, w => w.Write(scene));
            return;
        }
        if (_session.SessionScene != null) return;
        _onHostStartWaveReceived(hostStartWave);
        StartGuestScene(scene);
    }

    private void StartGuestScene(string scene)
    {
        _pendingGuestScene = null;
        _hubTransitionPending = true;
        EnsureProfileForScene(scene, forceBloodstorm: true);
        var ui = UnityEngine.Object.FindObjectOfType<BloodstormArenaUI>()?.loadSceneUI
            ?? UnityEngine.Object.FindObjectOfType<LoadSceneUI>();
        _session.SessionScene = scene;
        SceneLoading.sceneToLoad = scene;
        _session.StatusText = $"Завантаження {scene}";
        CoopLog.Info("SCENE", $"Guest starting Bloodstorm scene {scene} (via {(ui != null ? "LoadSceneUI" : "SceneManager")})");
        if (ui != null)
            ui.LoadSceneByString("SceneLoader");
        else
            SceneManager.LoadScene("SceneLoader");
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

    public void OnSceneChanged(string oldScene, string newScene)
    {
        if (newScene != "SceneLoader" && newScene != "BloodstormHUB")
            _hubTransitionPending = false;
    }

    public void OnSessionReset()
    {
        _hubTransitionPending = false;
        _guestLoadStarted = false;
        _scenePrepareTimer = 0f;
        _sceneLoadedTimer = 0f;
        _hostStartWave = 1;
        _pendingGuestScene = null;
        _pendingGuestSceneAt = 0f;
    }
}
