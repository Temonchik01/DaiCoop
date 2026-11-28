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
    private float _syncTimer;
    private uint _lastSeq;
    private float _lastBlockedAt;

    public CarletComputerSync(CoopSession session)
    {
        _session = session;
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
        _syncTimer += Time.unscaledDeltaTime;
        if (_syncTimer < 0.5f) return;
        _syncTimer = 0f;
        var computers = UnityEngine.Object.FindObjectsOfType<CarletMotherboard>();
        if (computers == null || computers.Length == 0) return;

        for (int i = 0; i < computers.Length; i++)
        {
            var pc = computers[i];
            if (pc == null) continue;
            string path = CoopSession.HierarchyPath(pc.transform);
            byte state = (byte)pc.CurrentState;
            string account = pc.ActiveUser?.AccountName ?? "";
            if (account.Length > 64) account = account.Substring(0, 64);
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

        if (GuestMayUseHubComputers && IsLocalPlayerInsideComputer()) return;
        CarletMotherboard computer = null;
        foreach (var pc in UnityEngine.Object.FindObjectsOfType<CarletMotherboard>())
            if (pc != null && CoopSession.HierarchyPath(pc.transform) == path) { computer = pc; break; }
        if (computer == null) return;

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
        _syncTimer = 0f;
        _lastSeq = 0;
    }

    private static bool IsLocalPlayerInsideComputer()
    {
        foreach (var interact in UnityEngine.Object.FindObjectsOfType<CarletPlayerInteract>())
            try { if (interact != null && interact._isInComputer) return true; } catch { }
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
