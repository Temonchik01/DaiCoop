using System;
using DaiCoop.Assets;
using Daisen.Player;
using UnityEngine;

namespace DaiCoop.Visuals;

public sealed class RemotePlayerVisual
{
    public GameObject Root { get; private set; }
    private Vector3 _targetPos;
    private float _targetYaw;
    private float _targetPitch;
    private bool _isSit;
    private bool _isRun;
    private bool _isGrounded = true;
    private bool _isAiming;
    private float _shotPulse;
    private Vector3 _lastPos;
    private float _walkCycle;
    private Vector3 _meshOffsetLocal;
    private Light _flashlight;
    private bool _flashlightOn;
    private float _flashlightIntensity = 3f;
    private readonly RemoteWeaponRig _weaponRig;

    private Transform _rootBone, _spine01, _headBone;
    private Transform _armL, _armR, _forearmL, _forearmR;
    private Transform _thighL, _thighR, _legL, _legR;

    private Vector3 _baseRootLocalPos;
    private Quaternion _baseSpineRot, _baseHeadRot;
    private Quaternion _baseArmLRot, _baseArmRRot, _baseForearmLRot, _baseForearmRRot;
    private Quaternion _baseThighLRot, _baseThighRRot, _baseLegLRot, _baseLegRRot;
    private bool _armsNeedIdleDrop;

    internal RemotePlayerVisual(GameObject root, PlayerFlashlight sourceFlashlight, AssetManager assets)
    {
        Root = root;
        _targetPos = root.transform.position;
        _lastPos = _targetPos;
        _targetYaw = root.transform.eulerAngles.y;

        CacheBones(root.transform);
        CalibrateBodyPivot(root.transform);
        if (assets != null)
            _weaponRig = new RemoteWeaponRig(root.transform, _headBone, assets);

        var flashlightObject = new GameObject("RemotePartner_Flashlight");
        flashlightObject.transform.SetParent(root.transform, false);
        flashlightObject.transform.localPosition = new Vector3(0f, 1.5f, 0f);
        _flashlight = flashlightObject.AddComponent<Light>();
        _flashlight.type = LightType.Spot;
        _flashlight.range = 25f;
        _flashlight.spotAngle = 60f;
        _flashlight.color = Color.white;
        _flashlight.shadows = LightShadows.None;
        _flashlight.renderMode = LightRenderMode.ForcePixel;
        _flashlight.intensity = 0f;
        _flashlight.enabled = false;
        ConfigureFlashlight(sourceFlashlight);
    }

    public void ConfigureFlashlight(PlayerFlashlight source)
    {
        if (_flashlight == null || source == null) return;
        try
        {
            var light = source.spotLight;
            float baseIntensity = 0f;
            try { baseIntensity = source._baseIntensity; } catch { }
            if (light != null)
            {
                _flashlight.range = light.range > 0f ? light.range : _flashlight.range;
                _flashlight.spotAngle = light.spotAngle > 0f ? light.spotAngle : _flashlight.spotAngle;
                _flashlight.innerSpotAngle = light.innerSpotAngle;
                _flashlight.color = light.color;
                _flashlight.cookie = light.cookie;
                _flashlight.cullingMask = light.cullingMask;
                if (baseIntensity <= 0.01f) baseIntensity = light.intensity;
            }
            _flashlightIntensity = baseIntensity > 0.01f ? baseIntensity : _flashlightIntensity;
            Plugin.Log.LogInfo($"[COOP LIGHT] Partner flashlight configured: intensity={_flashlightIntensity:0.##}, range={_flashlight.range:0.#}, angle={_flashlight.spotAngle:0.#}");
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP LIGHT] Configure: {ex.Message}"); }
    }

    private void CalibrateBodyPivot(Transform root)
    {
        Renderer body = null;
        Renderer fallback = null;
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null) continue;
            if (fallback == null) fallback = renderer;
            if (renderer.gameObject.name == "Emilia_Vyshyvanka")
            {
                body = renderer;
                break;
            }
        }
        if (body == null) body = fallback;
        if (body == null) return;
        _meshOffsetLocal = root.InverseTransformPoint(body.bounds.center);
        _meshOffsetLocal.y = 0f;
        if (_meshOffsetLocal.magnitude > 5f) _meshOffsetLocal = Vector3.zero;
    }

    private void CacheBones(Transform root)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t == null) continue;
            switch (t.name)
            {
                case "root.x": _rootBone = t; _baseRootLocalPos = t.localPosition; break;
                case "spine_01.x": _spine01 = t; _baseSpineRot = t.localRotation; break;
                case "head.x": _headBone = t; _baseHeadRot = t.localRotation; break;
                case "arm_stretch.l": _armL = t; _baseArmLRot = t.localRotation; break;
                case "arm_stretch.r": _armR = t; _baseArmRRot = t.localRotation; break;
                case "forearm_stretch.l": _forearmL = t; _baseForearmLRot = t.localRotation; break;
                case "forearm_stretch.r": _forearmR = t; _baseForearmRRot = t.localRotation; break;
                case "thigh_stretch.l": _thighL = t; _baseThighLRot = t.localRotation; break;
                case "thigh_stretch.r": _thighR = t; _baseThighRRot = t.localRotation; break;
                case "leg_stretch.l": _legL = t; _baseLegLRot = t.localRotation; break;
                case "leg_stretch.r": _legR = t; _baseLegRRot = t.localRotation; break;
            }
        }

        if (_armL != null && _forearmL != null)
            _armsNeedIdleDrop = Mathf.Abs(_forearmL.position.y - _armL.position.y) < 0.12f;
    }

    public void Teleport(Vector3 pos, float yaw)
    {
        _targetPos = pos;
        _lastPos = pos;
        _targetYaw = yaw;
        if (Root != null)
        {
            Quaternion rotation = Quaternion.Euler(0f, yaw, 0f);
            Root.transform.rotation = rotation;
            Root.transform.position = pos - rotation * _meshOffsetLocal;
        }
    }

    public void SetTargetState(Vector3 pos, float yaw, float pitch, bool isSit, bool isRun, bool grounded, bool flashlightOn, bool isAiming = false)
    {
        _targetPos = pos;
        _targetYaw = yaw;
        _targetPitch = pitch > 180f ? pitch - 360f : pitch;
        _isSit = isSit;
        _isRun = isRun;
        _isGrounded = grounded;
        _flashlightOn = flashlightOn;
        _isAiming = isAiming;
    }

    public void SetWeapon(string weaponName) => _weaponRig?.SetWeapon(weaponName);

    public void PlayShot()
    {
        _shotPulse = 0.18f;
        _weaponRig?.TriggerShot();
    }

    public void PlayOverheat() => _weaponRig?.TriggerOverheat();
    public void PlayInspect() => _weaponRig?.TriggerInspect();

    public Vector3 GetNameplateWorldPosition()
    {
        if (_headBone != null) return _headBone.position + Vector3.up * 0.42f;
        return Root != null ? Root.transform.position + Vector3.up * 2.15f : Vector3.zero;
    }

    public void UpdateInterpolation(float dt)
    {
        if (Root == null || dt <= 0f) return;

        Quaternion targetRot = Quaternion.Euler(0f, _targetYaw, 0f);
        Vector3 targetRootPos = _targetPos - targetRot * _meshOffsetLocal;
        float blend = 1f - Mathf.Exp(-20f * dt);
        Root.transform.position = Vector3.Distance(Root.transform.position, targetRootPos) > 4f
            ? targetRootPos : Vector3.Lerp(Root.transform.position, targetRootPos, blend);
        Root.transform.rotation = Quaternion.Slerp(Root.transform.rotation, targetRot, blend);

        if (_flashlight != null)
        {
            Quaternion aim = Quaternion.Euler(_targetPitch, _targetYaw, 0f);
            Vector3 eye = _headBone != null ? _headBone.position : Root.transform.position + Vector3.up * 1.5f;
            _flashlight.transform.SetPositionAndRotation(eye + aim * new Vector3(0.12f, -0.05f, 0.3f), aim);
            float target = _flashlightOn ? _flashlightIntensity : 0f;
            _flashlight.intensity = Mathf.MoveTowards(_flashlight.intensity, target, _flashlightIntensity * dt / 0.15f);
            _flashlight.enabled = _flashlight.intensity > 0.001f;
        }

        Vector3 visualPos = Root.transform.position + Root.transform.rotation * _meshOffsetLocal;
        float speed = Vector3.Distance(visualPos, _lastPos) / dt;
        _lastPos = visualPos;

        float moveFactor = Mathf.Clamp01(speed / 4.5f);
        _shotPulse = Mathf.Max(0f, _shotPulse - dt);
        _walkCycle += moveFactor > 0.05f ? dt * Mathf.Lerp(5f, _isRun ? 14f : 9f, moveFactor) : dt * 2f;

        float swing = Mathf.Sin(_walkCycle) * (_isRun ? 40f : 25f) * moveFactor;
        float kneeBend = Mathf.Max(0f, Mathf.Sin(_walkCycle + Mathf.PI * 0.5f)) * 45f * moveFactor;
        float kneeBendOpp = Mathf.Max(0f, Mathf.Sin(_walkCycle - Mathf.PI * 0.5f)) * 45f * moveFactor;
        float breathe = Mathf.Sin(_walkCycle) * 2.0f * (1f - moveFactor);

        if (_rootBone != null)
        {
            Vector3 targetBonePos = _baseRootLocalPos + new Vector3(0f, _isSit ? -0.45f : 0f, 0f);
            _rootBone.localPosition = Vector3.Lerp(_rootBone.localPosition, targetBonePos, dt * 12f);
        }

        Vector3 charForward = Root.transform.forward;
        Vector3 charRight = Root.transform.right;

        if (_spine01 != null)
        {
            _spine01.localRotation = _baseSpineRot;
            _spine01.rotation = Quaternion.AngleAxis(breathe + moveFactor * 8f, charRight) * _spine01.rotation;
        }
        if (_headBone != null)
        {
            _headBone.localRotation = _baseHeadRot;
            _headBone.rotation = Quaternion.AngleAxis(Mathf.Clamp(_targetPitch * 0.6f, -35f, 35f), charRight) * _headBone.rotation;
        }

        bool driveArmsWithHonami = _weaponRig != null && _weaponRig.IsActive && _weaponRig.HasWeapon;

        if (driveArmsWithHonami)
        {
            if (_spine01 != null)
                _spine01.rotation = Quaternion.AngleAxis(18f, Root.transform.up) * _spine01.rotation;
            if (_headBone != null)
                _headBone.rotation = Quaternion.AngleAxis(-18f, Root.transform.up) * _headBone.rotation;
        }

        _weaponRig?.UpdateRig(_targetPitch, speed, _isAiming);

        if (!driveArmsWithHonami)
        {
            float idleDropL = _armsNeedIdleDrop ? 72f : 0f;
            float idleDropR = _armsNeedIdleDrop ? -72f : 0f;
            float elbowIdle = _armsNeedIdleDrop ? -12f : 0f;

            if (_armL != null)
            {
                _armL.localRotation = _baseArmLRot;
                _armL.rotation = Quaternion.AngleAxis(idleDropL - breathe, charForward) * Quaternion.AngleAxis(swing * 0.8f, charRight) * _armL.rotation;
            }
            if (_armR != null)
            {
                _armR.localRotation = _baseArmRRot;
                float recoil = (_shotPulse / 0.18f) * 18f;
                _armR.rotation = Quaternion.AngleAxis(idleDropR + breathe, charForward) * Quaternion.AngleAxis(-swing * 0.8f - recoil, charRight) * _armR.rotation;
            }
            if (_forearmL != null)
            {
                _forearmL.localRotation = _baseForearmLRot;
                _forearmL.rotation = Quaternion.AngleAxis(elbowIdle - Mathf.Max(0f, swing) * 0.4f, charRight) * _forearmL.rotation;
            }
            if (_forearmR != null)
            {
                _forearmR.localRotation = _baseForearmRRot;
                _forearmR.rotation = Quaternion.AngleAxis(elbowIdle - Mathf.Max(0f, -swing) * 0.4f, charRight) * _forearmR.rotation;
            }
        }

        float crouchHip = _isSit ? -55f : (!_isGrounded ? -12f : 0f);
        float crouchKnee = _isSit ? 95f : (!_isGrounded ? 25f : 0f);

        if (_thighL != null) { _thighL.localRotation = _baseThighLRot; _thighL.rotation = Quaternion.AngleAxis(swing + crouchHip, charRight) * _thighL.rotation; }
        if (_thighR != null) { _thighR.localRotation = _baseThighRRot; _thighR.rotation = Quaternion.AngleAxis(-swing + crouchHip, charRight) * _thighR.rotation; }
        if (_legL != null) { _legL.localRotation = _baseLegLRot; _legL.rotation = Quaternion.AngleAxis(kneeBend + crouchKnee, charRight) * _legL.rotation; }
        if (_legR != null) { _legR.localRotation = _baseLegRRot; _legR.rotation = Quaternion.AngleAxis(kneeBendOpp + crouchKnee, charRight) * _legR.rotation; }
    }

    public void Destroy()
    {
        _weaponRig?.Destroy();
        if (Root != null)
        {
            UnityEngine.Object.Destroy(Root);
            Root = null;
        }
    }
}
