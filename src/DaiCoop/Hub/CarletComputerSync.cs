using System;
using System.Collections.Generic;
using System.IO;
using CarletEcosystem.CarletOS;
using CarletEcosystem.CarletOS.Core;
using DaiCoop.Core;
using DaiCoop.Networking;
using Daisen.Services;
using UnityEngine;

namespace DaiCoop.Hub;

internal sealed class CarletComputerSync
{
    private const bool GuestMayUseHubComputers = true;
    private readonly CoopSession _session;
    private readonly Dictionary<string, float> _powerRequestAt = new();
    private readonly Dictionary<string, CarletMotherboard> _computerCache = new();
    private readonly List<(string Path, CarletMotherboard Pc)> _computerList = new();
    private readonly Dictionary<string, (byte State, string Account)> _lastSentState = new();
    private CarletPlayerInteract[] _interactCache;
    private string _cachedScene;
    private float _cacheRetryAt;
    private float _syncTimer;
    private float _fullResyncTimer;
    private bool _forceFullSync = true;
    private uint _lastSeq;
    private float _lastBlockedAt;

    public CarletComputerSync(CoopSession session)
    {
        _session = session;
    }

    public void MarkDirty()
    {
        _forceFullSync = true;
    }

    public bool CanUseHubComputer(BaseInteractDetect interactable)
    {
        if (GuestMayUseHubComputers || _session.IsHost || !_session.PeerReady
            || _session.CurrentSceneName != "BloodstormHUB" || interactable == null)
            return true;
        var computer = interactable.GetComponent<CarletPlayerInteract>();
        if (computer == null || computer.Pointer != interactable.Pointer) return true;
        _session.StatusText = "Комп’ютерами керує хост";
        if (Time.realtimeSinceStartup - _lastBlockedAt > 2f)
            _lastBlockedAt = Time.realtimeSinceStartup;
        return false;
    }

    public void TickHost()
    {
        float dt = Time.unscaledDeltaTime;
        _syncTimer += dt;
        _fullResyncTimer += dt;
        if (!_forceFullSync && _syncTimer < 0.75f) return;
        _syncTimer = 0f;

        EnsureCache();
        if (_computerList.Count == 0) return;

        bool sendAll = _forceFullSync || _fullResyncTimer >= 6f;
        if (sendAll)
        {
            _forceFullSync = false;
            _fullResyncTimer = 0f;
        }

        for (int i = 0; i < _computerList.Count; i++)
        {
            var entry = _computerList[i];
            var pc = entry.Pc;
            if (pc == null) continue;
            byte state = (byte)pc.CurrentState;
            string account = pc.ActiveUser?.AccountName ?? "";
            if (account.Length > 64) account = account.Substring(0, 64);

            if (!sendAll && _lastSentState.TryGetValue(entry.Path, out var prev)
                && prev.State == state && prev.Account == account)
            {
                continue;
            }

            _lastSentState[entry.Path] = (state, account);
            string path = entry.Path;
            _session.SendPeer(CoopMessage.CarletState, false, w =>
            {
                w.Write(_session.CurrentSceneName);
                w.Write(path);
                w.Write(state);
                w.Write(account);
            });
        }
    }

    public void ApplyState(uint sequence, BinaryReader reader)
    {
        if (_session.IsHost || sequence <= _lastSeq) return;
        _lastSeq = sequence;
        if (reader.ReadString() != _session.CurrentSceneName || _session.CurrentSceneName != "BloodstormHUB") return;
        string path = reader.ReadString();
        var state = (CarletSystemState)reader.ReadByte();
        string hostAccount = reader.ReadString();

        EnsureCache();
        if (GuestMayUseHubComputers && IsLocalPlayerInsideComputer()) return;
        if (!_computerCache.TryGetValue(path, out var computer) || computer == null) return;

        bool shouldBeOn = state != CarletSystemState.PowerOff && state != CarletSystemState.ShuttingDown;
        bool isOn = computer.CurrentState != CarletSystemState.PowerOff && computer.CurrentState != CarletSystemState.ShuttingDown;
        float now = Time.realtimeSinceStartup;

        if (shouldBeOn != isOn && !computer.IsBooting)
        {
            if (_powerRequestAt.TryGetValue(path, out float last) && now - last < 8f) return;
            _powerRequestAt[path] = now;
            try
            {
                if (shouldBeOn) computer.PowerOn(true);
                else computer.PowerOff(true);
                Plugin.Log.LogInfo($"[COOP HUB] Guest computer {(shouldBeOn ? "power on" : "power off")}: {path}");
            }
            catch (Exception ex) { Plugin.Log.LogWarning($"[COOP HUB] Power sync: {ex.Message}"); }
            return;
        }

        if (state == CarletSystemState.Running && computer.CurrentState == CarletSystemState.LoginScreen && !computer.IsBooting)
        {
            string key = path + "|login";
            if (_powerRequestAt.TryGetValue(key, out float last) && now - last < 5f) return;
            _powerRequestAt[key] = now;
            try
            {
                var user = ResolveUser(computer, hostAccount);
                if (user != null)
                {
                    if (!computer.IsUpdating) computer.SetUpdateCarlet(true);
                    computer.LoginSuccessful(user);
                    Plugin.Log.LogInfo($"[COOP HUB] Guest computer logged into desktop ({user.AccountName}): {path}");
                }
            }
            catch (Exception ex) { Plugin.Log.LogWarning($"[COOP HUB] Login sync: {ex.Message}"); }
        }
        else if (state == CarletSystemState.LoginScreen && computer.CurrentState == CarletSystemState.Running && !computer.IsBooting)
        {
            string key = path + "|logout";
            if (_powerRequestAt.TryGetValue(key, out float last) && now - last < 5f) return;
            _powerRequestAt[key] = now;
            try
            {
                computer.LogOut();
                CoopLog.Info("HUB", $"Guest computer logged out: {path}");
            }
            catch (Exception ex) { CoopLog.ThrottledWarn("HUB", "logout_sync", 5f, $"Logout sync failed: {ex.Message}"); }
        }
        else if (state == CarletSystemState.Running && computer.CurrentState == CarletSystemState.Running && !computer.IsUpdating)
        {
            try { computer.SetUpdateCarlet(true); }
            catch (Exception ex) { CoopLog.ThrottledWarn("HUB", "update_carlet", 5f, $"SetUpdateCarlet failed: {ex.Message}"); }
        }
    }

    public void Reset()
    {
        _powerRequestAt.Clear();
        _computerCache.Clear();
        _computerList.Clear();
        _lastSentState.Clear();
        _interactCache = null;
        _cachedScene = null;
        _cacheRetryAt = 0f;
        _syncTimer = 0f;
        _fullResyncTimer = 0f;
        _forceFullSync = true;
        _lastSeq = 0;
    }

    private void EnsureCache()
    {
        string scene = _session.CurrentSceneName;
        if (_cachedScene == scene && _computerList.Count > 0) return;
        float now = Time.realtimeSinceStartup;
        if (_cachedScene == scene && now < _cacheRetryAt) return;

        _cachedScene = scene;
        _cacheRetryAt = now + 3f;
        _computerCache.Clear();
        _computerList.Clear();

        var computers = UnityEngine.Object.FindObjectsOfType<CarletMotherboard>();
        if (computers != null)
        {
            for (int i = 0; i < computers.Length; i++)
            {
                var pc = computers[i];
                if (pc == null) continue;
                string path = CoopSession.HierarchyPath(pc.transform);
                _computerCache[path] = pc;
                _computerList.Add((path, pc));
            }
        }
        _interactCache = UnityEngine.Object.FindObjectsOfType<CarletPlayerInteract>();
    }

    private bool IsLocalPlayerInsideComputer()
    {
        if (_interactCache == null) return false;
        for (int i = 0; i < _interactCache.Length; i++)
        {
            var interact = _interactCache[i];
            if (interact != null && interact._isInComputer) return true;
        }
        return false;
    }

    private static CarletUser ResolveUser(CarletMotherboard computer, string account)
    {
        var um = computer?.UserManager;
        if (um == null) return null;
        if (!string.IsNullOrEmpty(account) && um.FindUser(account) is CarletUser exact) return exact;
        if (um._users != null && um._users.Count > 0 && um._users[0] != null) return um._users[0];
        return um._fallbackUser;
    }
}
