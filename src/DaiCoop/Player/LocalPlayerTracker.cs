using System;
using DaiCoop.Visuals;
using Daisen.Player;
using Daisen.Weapon;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DaiCoop.Player;

internal sealed class LocalPlayerTracker
{
    public PlayerController LocalPlayer { get; private set; }
    public PlayerHealth LocalHealth { get; private set; }
    public HealController LocalHeal { get; private set; }
    public string RegisteredScene { get; private set; }
    public int RegisteredFrame { get; private set; }

    private PlayerFlashlight _localFlashlight;
    private WeaponInventory _localInventory;
    private Transform _localNeck;
    private float _footOffsetY;
    private float _flashlightSearchAt;

    public void Register(PlayerController player)
    {
        LocalPlayer = player;
        RegisteredScene = SceneManager.GetActiveScene().name;
        RegisteredFrame = Time.frameCount;
        LocalHealth = player.GetComponentInChildren<PlayerHealth>();
        LocalHeal = player.GetComponentInChildren<HealController>(true)
            ?? PlayerDependencies.Instance?.HealController;
        _localFlashlight = player.GetComponentInChildren<PlayerFlashlight>(true);
        _localInventory = player.GetComponentInChildren<WeaponInventory>(true);
        _flashlightSearchAt = 0f;
        _localNeck = player.transform.Find("Neck");

        var cc = player.GetComponent<CharacterController>();
        if (cc != null)
            _footOffsetY = cc.center.y - (cc.height * 0.5f);
        else
        {
            var col = player.GetComponent<Collider>();
            _footOffsetY = col != null ? (col.bounds.min.y - player.transform.position.y) : -0.9f;
        }
        Plugin.Log.LogInfo($"Локального гравця зареєстровано: active={RegisteredScene}, object={player.gameObject.scene.name} (footOffsetY={_footOffsetY:F2})");
    }

    public Vector3 GetGroundedPosition()
    {
        if (LocalPlayer == null) return Vector3.zero;
        Vector3 pos = LocalPlayer.transform.position;
        pos.y += _footOffsetY;
        return pos;
    }

    public void GetViewAngles(out float yaw, out float pitch)
    {
        Camera view = Camera.main;
        yaw = view != null ? view.transform.eulerAngles.y : (LocalPlayer != null ? LocalPlayer.transform.eulerAngles.y : 0f);
        pitch = view != null ? view.transform.eulerAngles.x : (_localNeck != null ? _localNeck.localEulerAngles.x : 0f);
    }

    public HealController ResolveHealController()
    {
        if (LocalHeal != null) return LocalHeal;
        LocalHeal = PlayerDependencies.Instance?.HealController
            ?? (LocalPlayer != null ? LocalPlayer.GetComponentInChildren<HealController>(true) : null);
        return LocalHeal;
    }

    public WeaponInventory ResolveWeaponInventory()
    {
        if (_localInventory != null) return _localInventory;
        if (LocalPlayer == null) return null;
        _localInventory = LocalPlayer.GetComponentInChildren<WeaponInventory>(true);
        return _localInventory;
    }

    public PlayerFlashlight ResolveFlashlight(RemotePlayerVisual remoteVisual = null)
    {
        if (_localFlashlight != null) return _localFlashlight;
        if (LocalPlayer == null || Time.realtimeSinceStartup < _flashlightSearchAt) return null;
        _flashlightSearchAt = Time.realtimeSinceStartup + 2f;
        _localFlashlight = LocalPlayer.GetComponentInChildren<PlayerFlashlight>(true)
            ?? UnityEngine.Object.FindObjectOfType<PlayerFlashlight>();
        if (_localFlashlight != null)
        {
            Plugin.Log.LogInfo($"[COOP LIGHT] Local flashlight found: {_localFlashlight.gameObject.name}");
            remoteVisual?.ConfigureFlashlight(_localFlashlight);
        }
        return _localFlashlight;
    }

    public bool IsFlashlightOn(RemotePlayerVisual remoteVisual)
    {
        var fl = ResolveFlashlight(remoteVisual);
        if (fl == null) return false;
        try { return fl.IsOn || fl._isOn; }
        catch
        {
            var light = fl.spotLight;
            return light != null && light.enabled && light.intensity > 0.01f && light.gameObject.activeInHierarchy;
        }
    }
}
