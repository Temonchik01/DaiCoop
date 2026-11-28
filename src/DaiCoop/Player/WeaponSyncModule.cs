using System;
using System.IO;
using DaiCoop.Core;
using DaiCoop.Networking;
using DaiCoop.Visuals;
using Daisen.Weapon;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DaiCoop.Player;

internal sealed class WeaponSyncModule : ICoopModule
{
    private readonly CoopSession _session;
    private readonly LocalPlayerTracker _local;
    private readonly Func<RemotePlayerVisual> _getRemoteVisual;

    private IntPtr _capturedWeapon;
    private Vector3 _capturedAimOrigin;
    private Vector3 _capturedAimDirection;

    public WeaponSyncModule(CoopSession session, LocalPlayerTracker local, Func<RemotePlayerVisual> getRemoteVisual)
    {
        _session = session;
        _local = local;
        _getRemoteVisual = getRemoteVisual;
    }

    public void RegisterPackets(PacketRouter router)
    {
        router.Register(CoopMessage.PlayerShot, (_, r) => HandleRemoteShot(r));
    }

    public void CaptureLocalWeaponAim(BaseWeapon weapon)
    {
        if (!_session.PeerReady || weapon == null || _local.LocalPlayer == null) return;
        Camera cam = Camera.main;
        _capturedWeapon = weapon.Pointer;
        _capturedAimOrigin = cam != null ? cam.transform.position : _local.LocalPlayer.transform.position + Vector3.up * 1.5f;
        _capturedAimDirection = cam != null ? cam.transform.forward : _local.LocalPlayer.transform.forward;
    }

    public void OnLocalWeaponShoot(BaseWeapon weapon)
    {
        if (!_session.PeerReady || _local.LocalPlayer == null) return;
        Camera cam = Camera.main;
        bool captured = weapon != null && _capturedWeapon == weapon.Pointer;
        Vector3 origin = captured ? _capturedAimOrigin
            : cam != null ? cam.transform.position : _local.LocalPlayer.transform.position + Vector3.up * 1.5f;
        Vector3 dir = captured ? _capturedAimDirection
            : cam != null ? cam.transform.forward : _local.LocalPlayer.transform.forward;
        _capturedWeapon = IntPtr.Zero;

        Vector3 hitPoint = Physics.Raycast(origin, dir, out RaycastHit hit, 120f) ? hit.point : origin + dir * 60f;
        _session.SendPeer(CoopMessage.PlayerShot, true, w =>
        {
            w.Write(SceneManager.GetActiveScene().name);
            w.Write(hitPoint.x); w.Write(hitPoint.y); w.Write(hitPoint.z);
        });
    }

    private void HandleRemoteShot(BinaryReader reader)
    {
        if (reader.ReadString() != SceneManager.GetActiveScene().name) return;
        var hitPoint = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        var visual = _getRemoteVisual();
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
            if (col?.attachedRigidbody != null && !col.attachedRigidbody.isKinematic)
                col.attachedRigidbody.AddForceAtPosition((hitPoint - startPos).normalized * 12f, hitPoint, ForceMode.Impulse);
        }
    }

    public void OnTick(float dt) { }
    public void OnLateTick(float dt) { }
    public void OnSceneChanged(string oldScene, string newScene) { }
    public void OnSessionReset() { _capturedWeapon = IntPtr.Zero; }
}
