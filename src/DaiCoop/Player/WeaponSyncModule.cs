using System;
using System.IO;
using DaiCoop.Core;
using DaiCoop.Networking;
using DaiCoop.Visuals;
using Daisen.Managers;
using Daisen.Weapon;
using Steamworks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DaiCoop.Player;

internal sealed class WeaponSyncModule : ICoopModule
{
    private readonly CoopSession _session;
    private readonly LocalPlayerTracker _local;
    private readonly Func<CSteamID, RemotePlayerVisual> _getRemoteVisual;
    private readonly Func<Rigidbody, bool> _canApplyImpulse;

    private IntPtr _capturedWeapon;
    private Vector3 _capturedAimOrigin;
    private Vector3 _capturedAimDirection;
    private IntPtr _trackedOverheatWeapon;
    private bool _wasOverheated;

    public WeaponSyncModule(CoopSession session, LocalPlayerTracker local, Func<CSteamID, RemotePlayerVisual> getRemoteVisual, Func<Rigidbody, bool> canApplyImpulse)
    {
        _session = session;
        _local = local;
        _getRemoteVisual = getRemoteVisual;
        _canApplyImpulse = canApplyImpulse;
    }

    public void RegisterPackets(PacketRouter router)
    {
        router.Register(CoopMessage.PlayerShot, (sender, _, r) => HandleRemoteShot(sender, r));
        router.Register(CoopMessage.PlayerOverheat, (sender, _, r) => HandleRemoteOverheat(sender, r));
        router.Register(CoopMessage.PlayerInspect, (sender, _, r) => HandleRemoteInspect(sender, r));
    }

    public void CaptureLocalWeaponAim(BaseWeapon weapon)
    {
        if (weapon == null || _local.LocalPlayer == null) return;
        if (!_session.PeerReady) return;
        Camera cam = Camera.main;
        _capturedWeapon = weapon.Pointer;
        _capturedAimOrigin = cam != null ? cam.transform.position : _local.LocalPlayer.transform.position + Vector3.up * 1.5f;
        _capturedAimDirection = cam != null ? cam.transform.forward : _local.LocalPlayer.transform.forward;
    }

    public void OnLocalWeaponShoot(BaseWeapon weapon)
    {
        if (!_session.PeerReady)
        {
            if (CoopManager.Instance != null && CoopManager.Instance.PlayerSync.IsDummyActive)
                _getRemoteVisual(CSteamID.Nil)?.PlayShot();
            return;
        }
        if (_local.LocalPlayer == null) return;
        Camera cam = Camera.main;
        bool captured = weapon != null && _capturedWeapon == weapon.Pointer;
        Vector3 origin = captured ? _capturedAimOrigin
            : cam != null ? cam.transform.position : _local.LocalPlayer.transform.position + Vector3.up * 1.5f;
        Vector3 dir = captured ? _capturedAimDirection
            : cam != null ? cam.transform.forward : _local.LocalPlayer.transform.forward;
        _capturedWeapon = IntPtr.Zero;

        bool didHit = Physics.Raycast(origin, dir, out RaycastHit hit, 120f);
        Vector3 hitPoint = didHit ? hit.point : origin + dir * 60f;
        string weaponName = weapon != null ? weapon.gameObject.name : "unknown";
        string hitDesc = didHit && hit.collider != null ? $"{hit.collider.gameObject.name} ({hit.distance:F1}m)" : "miss";
        CoopLog.ThrottledInfo("WEAPON", "local_shot", 0.5f, $"Local shot '{weaponName}' -> {hitDesc}");

        _session.SendPeer(CoopMessage.PlayerShot, true, w =>
        {
            w.Write(SceneManager.GetActiveScene().name);
            w.Write(hitPoint.x); w.Write(hitPoint.y); w.Write(hitPoint.z);
        });
    }

    public void OnLocalWeaponOverheat(WeaponTemperature temperature)
    {
        if (temperature == null) return;
        CoopLog.Info("WEAPON", $"Local weapon overheat ({temperature.gameObject.name})");
        if (!_session.PeerReady)
        {
            if (CoopManager.Instance != null && CoopManager.Instance.PlayerSync.IsDummyActive)
                _getRemoteVisual(CSteamID.Nil)?.PlayOverheat();
            return;
        }
        _session.SendPeer(CoopMessage.PlayerOverheat, true, w => w.Write(SceneManager.GetActiveScene().name));
    }

    private void HandleRemoteOverheat(CSteamID sender, BinaryReader reader)
    {
        if (reader.ReadString() != SceneManager.GetActiveScene().name) return;
        var peer = _session.GetPeer(sender);
        CoopLog.Info("PARTNER", $"{peer?.Name ?? "Partner"} weapon overheat");
        _getRemoteVisual(sender)?.PlayOverheat();
    }

    public void OnLocalWeaponInspect()
    {
        CoopLog.Info("WEAPON", "Local weapon inspect");
        if (!_session.PeerReady)
        {
            if (CoopManager.Instance != null && CoopManager.Instance.PlayerSync.IsDummyActive)
                _getRemoteVisual(CSteamID.Nil)?.PlayInspect();
            return;
        }
        _session.SendPeer(CoopMessage.PlayerInspect, true, w => w.Write(SceneManager.GetActiveScene().name));
    }

    private void HandleRemoteInspect(CSteamID sender, BinaryReader reader)
    {
        if (reader.ReadString() != SceneManager.GetActiveScene().name) return;
        var peer = _session.GetPeer(sender);
        CoopLog.Info("PARTNER", $"{peer?.Name ?? "Partner"} weapon inspect");
        _getRemoteVisual(sender)?.PlayInspect();
    }

    private void HandleRemoteShot(CSteamID sender, BinaryReader reader)
    {
        if (reader.ReadString() != SceneManager.GetActiveScene().name) return;
        var hitPoint = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        var peer = _session.GetPeer(sender);
        CoopLog.ThrottledInfo("PARTNER", $"shot_{sender.m_SteamID}", 0.5f, $"{peer?.Name ?? "Partner"} shot -> {hitPoint:F1}");
        var visual = _getRemoteVisual(sender);
        visual?.PlayShot();

        Vector3 startPos = visual?.Root != null
            ? visual.Root.transform.position + Vector3.up * 1.4f + visual.Root.transform.forward * 0.4f
            : hitPoint - Vector3.forward;

        var tracerGo = new GameObject("CoopRemoteTracer");
        var lr = tracerGo.AddComponent<LineRenderer>();
        lr.positionCount = 2;
        lr.SetPosition(0, startPos);
        lr.SetPosition(1, hitPoint);
        lr.startWidth = 0.045f;
        lr.endWidth = 0.02f;
        var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
        if (shader != null)
        {
            lr.material = new Material(shader);
            lr.material.color = new Color(1f, 0.78f, 0.2f, 1f);
        }

        var light = tracerGo.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(1f, 0.7f, 0.2f);
        light.range = 4f;
        light.intensity = 4f;
        tracerGo.transform.position = startPos;

        var fade = tracerGo.AddComponent<TracerFade>();
        fade.Line = lr;
        fade.MuzzleLight = light;

        foreach (var col in Physics.OverlapSphere(hitPoint, 0.4f))
        {
            if (col != null && _canApplyImpulse(col.attachedRigidbody))
                col.attachedRigidbody.AddForceAtPosition((hitPoint - startPos).normalized * 12f, hitPoint, ForceMode.Impulse);
        }
    }

    public void OnTick(float dt) => PollLocalOverheat();
    public void OnLateTick(float dt) { }
    public void OnSceneChanged(string oldScene, string newScene) { }
    public void OnSessionReset()
    {
        _capturedWeapon = IntPtr.Zero;
        _trackedOverheatWeapon = IntPtr.Zero;
        _wasOverheated = false;
    }

    public void PollLocalOverheat()
    {
        if (_local.LocalPlayer == null) return;
        var inv = _local.ResolveWeaponInventory();
        var weapon = inv != null ? inv.CurrentSelectBaseWeapon : null;
        if (weapon == null)
        {
            _trackedOverheatWeapon = IntPtr.Zero;
            _wasOverheated = false;
            return;
        }

        if (_trackedOverheatWeapon != weapon.Pointer)
        {
            _trackedOverheatWeapon = weapon.Pointer;
            var initTemp = weapon.GetModule<WeaponTemperature>();
            _wasOverheated = initTemp != null && initTemp.IsOverheat;
            return;
        }

        var temp = weapon.GetModule<WeaponTemperature>();
        bool isOverheat = temp != null && temp.IsOverheat;
        if (isOverheat && !_wasOverheated)
            OnLocalWeaponOverheat(temp);
        _wasOverheated = isOverheat;

        if (!isOverheat && (PauseManager.Instance == null || !PauseManager.Instance.IsPaused))
        {
            var aim = weapon.GetModule<WeaponAim>();
            bool isAiming = aim != null && aim.IsAiming;
            if (!isAiming && InputManager.Instance != null && InputManager.Instance.Player.WeaponInspection.WasPressedThisFrame())
                OnLocalWeaponInspect();
        }
    }
}
