using System;
using System.Collections.Generic;
using DaiCoop.Assets;
using HonamiAnimationSystem.Runtime.Core;
using UnityEngine;

namespace DaiCoop.Visuals;

internal sealed class RemoteWeaponRig
{
    private struct BoneCopyPair
    {
        public Transform Source;
        public Transform Target;
    }

    private static readonly int VelocityParam = HonamiAnimator.StringToHash("Velocity");
    private static readonly int ShootParam = HonamiAnimator.StringToHash("Shoot");
    private static readonly int OverheatParam = HonamiAnimator.StringToHash("Overheat");
    private static readonly int InspectionParam = HonamiAnimator.StringToHash("Inspection");
    private static readonly int AimParam = HonamiAnimator.StringToHash("IsAim");

    private readonly Transform _bodyRoot;
    private readonly Transform _headBone;
    private readonly AssetManager _assets;
    private readonly Dictionary<string, Transform> _bodyBones = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<BoneCopyPair> _bonePairs = new();

    private GameObject _anchor;
    private GameObject _handsRig;
    private HonamiAnimator _handsAnimator;
    private HonamiLinkedAnimator _brain;
    private Transform _weaponAttachPoint;

    private GameObject _currentWeaponGo;
    private HonamiAnimator _currentWeaponAnimator;
    private string _currentWeaponName = string.Empty;
    private float _nextWeaponRetryAt;
    private bool _rigInitialized;
    private Transform _srcHandR;
    private Transform _dstHandR;
    private Transform _srcHandL;
    private Transform _dstHandL;
    private Transform _dstArmL;
    private Transform _dstForearmL;

    public bool IsActive => _rigInitialized && _handsAnimator != null && _handsRig != null && _handsRig.activeInHierarchy;
    public bool HasWeapon => !string.IsNullOrEmpty(_currentWeaponName) && _currentWeaponGo != null;

    public RemoteWeaponRig(Transform bodyRoot, Transform headBone, AssetManager assets)
    {
        _bodyRoot = bodyRoot;
        _headBone = headBone;
        _assets = assets;
        CacheBodyBones();
    }

    private void CacheBodyBones()
    {
        if (_bodyRoot == null) return;
        foreach (var t in _bodyRoot.GetComponentsInChildren<Transform>(true))
        {
            if (t == null || string.IsNullOrEmpty(t.name)) continue;
            if (!_bodyBones.ContainsKey(t.name))
                _bodyBones[t.name] = t;
        }
    }

    private bool EnsureRig()
    {
        if (_rigInitialized) return _handsAnimator != null;

        _assets.CacheFpsHandsRig();
        if (_assets.HandsAvatar == null) return false;

        _anchor = new GameObject("RemoteHandsAnchor");
        _anchor.transform.SetParent(_bodyRoot, false);
        _anchor.transform.localPosition = new Vector3(0f, 1.48f, 0.04f);
        _anchor.transform.localRotation = Quaternion.identity;

        _handsRig = _assets.InstantiateFpsHandsRig(_anchor.transform, out _handsAnimator, out _weaponAttachPoint);
        if (_handsRig == null || _handsAnimator == null)
        {
            UnityEngine.Object.Destroy(_anchor);
            _anchor = null;
            return false;
        }

        _handsRig.SetActive(false);

        var sourceBones = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in _handsRig.GetComponentsInChildren<Transform>(true))
        {
            if (t == null || string.IsNullOrEmpty(t.name)) continue;
            if (!sourceBones.ContainsKey(t.name))
                sourceBones[t.name] = t;
        }

        _bonePairs.Clear();
        var avatarBones = _assets.HandsAvatar.bones;
        if (avatarBones != null)
        {
            for (int i = 0; i < avatarBones.Count; i++)
            {
                var entry = avatarBones[i];
                if (entry == null || !entry.enabled || string.IsNullOrEmpty(entry.boneName)) continue;
                if (IsRigOnlyBone(entry.boneName)) continue;
                if (sourceBones.TryGetValue(entry.boneName, out var src) && src != null
                    && _bodyBones.TryGetValue(entry.boneName, out var dst) && dst != null)
                {
                    _bonePairs.Add(new BoneCopyPair { Source = src, Target = dst });
                }
            }
        }

        _brain = _anchor.AddComponent<HonamiLinkedAnimator>();
        _brain.linkMode = HonamiBrainLinkMode.Manual;

        _handsRig.SetActive(true);
        _brain.Link(_handsAnimator);

        sourceBones.TryGetValue("hand.r", out _srcHandR);
        _bodyBones.TryGetValue("hand.r", out _dstHandR);
        sourceBones.TryGetValue("hand.l", out _srcHandL);
        _bodyBones.TryGetValue("hand.l", out _dstHandL);
        _bodyBones.TryGetValue("arm_stretch.l", out _dstArmL);
        _bodyBones.TryGetValue("forearm_stretch.l", out _dstForearmL);

        _rigInitialized = true;
        Plugin.Log.LogInfo($"[COOP WEAPON] Initialized Honami FPS-to-3P rig ({_bonePairs.Count} bone pairs)");
        return true;
    }

    private static bool IsRigOnlyBone(string boneName) =>
        boneName.Equals("root", StringComparison.OrdinalIgnoreCase)
        || boneName.StartsWith("Socet_", StringComparison.OrdinalIgnoreCase);

    public void SetWeapon(string weaponName)
    {
        string normalized = AssetManager.NormalizeAssetName(weaponName);
        bool sameWeapon = string.Equals(_currentWeaponName, normalized, StringComparison.OrdinalIgnoreCase);
        if (sameWeapon)
        {
            if (string.IsNullOrEmpty(normalized) || _currentWeaponGo != null) return;
            if (Time.realtimeSinceStartup < _nextWeaponRetryAt) return;
        }
        else
        {
            _nextWeaponRetryAt = 0f;
        }

        _currentWeaponName = normalized;
        ClearCurrentWeapon();

        if (!EnsureRig())
        {
            _nextWeaponRetryAt = Time.realtimeSinceStartup + 2f;
            return;
        }

        if (string.IsNullOrEmpty(normalized))
        {
            if (_assets.DefaultHandController != null && _handsAnimator != null && _handsAnimator.controller != _assets.DefaultHandController)
                _handsAnimator.SetController(_assets.DefaultHandController);
            return;
        }

        _currentWeaponGo = _assets.InstantiateRemoteWeapon(
            normalized,
            _weaponAttachPoint,
            out var handController,
            out _currentWeaponAnimator);

        if (_currentWeaponGo == null)
        {
            _nextWeaponRetryAt = Time.realtimeSinceStartup + 2f;
            return;
        }

        var targetController = handController != null ? handController : _assets.DefaultHandController;
        if (targetController != null && _handsAnimator != null && _handsAnimator.controller != targetController)
        {
            try { _handsAnimator.SetController(targetController); }
            catch (Exception ex) { Plugin.Log.LogWarning($"[COOP WEAPON] SetController '{normalized}': {ex.Message}"); }
        }

        if (_currentWeaponAnimator != null && _brain != null)
        {
            try { _brain.Link(_currentWeaponAnimator); }
            catch (Exception ex) { Plugin.Log.LogWarning($"[COOP WEAPON] Brain.Link '{normalized}': {ex.Message}"); }
        }

        Plugin.Log.LogInfo($"[COOP WEAPON] Equipped '{normalized}' on remote player");
    }

    public void TriggerShot()
    {
        if (!IsActive) return;
        _handsAnimator?.SetBool(InspectionParam, false);
        _currentWeaponAnimator?.SetBool(InspectionParam, false);
        _handsAnimator?.SetFloat(VelocityParam, 0f);
        _handsAnimator?.SetTrigger(ShootParam);
        _currentWeaponAnimator?.SetFloat(VelocityParam, 0f);
        _currentWeaponAnimator?.SetTrigger(ShootParam);
    }

    public void TriggerOverheat()
    {
        if (!IsActive) return;
        _handsAnimator?.SetBool(InspectionParam, false);
        _currentWeaponAnimator?.SetBool(InspectionParam, false);
        _handsAnimator?.SetTrigger(OverheatParam);
        _currentWeaponAnimator?.SetTrigger(OverheatParam);
    }

    public void TriggerInspect()
    {
        if (!IsActive) return;
        _handsAnimator?.SetBool(InspectionParam, true);
        _currentWeaponAnimator?.SetBool(InspectionParam, true);
    }

    public void UpdateRig(float pitch, float moveSpeed, bool isAiming)
    {
        if (!string.IsNullOrEmpty(_currentWeaponName) && _currentWeaponGo == null
            && Time.realtimeSinceStartup >= _nextWeaponRetryAt)
            SetWeapon(_currentWeaponName);

        if (!IsActive) return;

        if (_anchor != null && _bodyRoot != null)
        {
            Vector3 eyePos = _headBone != null
                ? _headBone.position + _bodyRoot.forward * 0.04f
                : _bodyRoot.position + Vector3.up * 1.48f + _bodyRoot.forward * 0.04f;
            float clampedPitch = Mathf.Clamp(pitch, -65f, 65f);
            _anchor.transform.SetPositionAndRotation(eyePos, Quaternion.Euler(clampedPitch, _bodyRoot.eulerAngles.y, 0f));
        }

        _handsAnimator?.SetFloat(VelocityParam, moveSpeed);
        _handsAnimator?.SetBool(AimParam, isAiming);
        _currentWeaponAnimator?.SetFloat(VelocityParam, moveSpeed);
        _currentWeaponAnimator?.SetBool(AimParam, isAiming);
        if (isAiming)
        {
            _handsAnimator?.SetBool(InspectionParam, false);
            _currentWeaponAnimator?.SetBool(InspectionParam, false);
        }

        for (int i = 0; i < _bonePairs.Count; i++)
        {
            var pair = _bonePairs[i];
            if (pair.Source != null && pair.Target != null)
                pair.Target.rotation = pair.Source.rotation;
        }

        if (_anchor != null && _srcHandR != null && _dstHandR != null)
            _anchor.transform.position += _dstHandR.position - _srcHandR.position;

        if (_srcHandL != null && _dstHandL != null && _dstArmL != null && _dstForearmL != null)
            SolveTwoBoneIk(_dstArmL, _dstForearmL, _dstHandL, _srcHandL.position, _srcHandL.rotation);
    }

    private void SolveTwoBoneIk(Transform root, Transform mid, Transform tip, Vector3 targetPos, Quaternion targetRot)
    {
        float a = Vector3.Distance(root.position, mid.position);
        float b = Vector3.Distance(mid.position, tip.position);
        if (a < 0.01f || b < 0.01f) return;

        Vector3 toTarget = targetPos - root.position;
        float c = Mathf.Clamp(toTarget.magnitude, 0.05f, a + b - 0.005f);
        if (c < 0.01f) return;

        Vector3 dir = toTarget / toTarget.magnitude;
        Vector3 poleDir = (-_bodyRoot.right * 0.6f + Vector3.down * 0.7f - _bodyRoot.forward * 0.2f).normalized;
        Vector3 orthoPole = Vector3.ProjectOnPlane(poleDir, dir);
        if (orthoPole.sqrMagnitude < 0.0001f)
            orthoPole = Vector3.Cross(dir, _bodyRoot.up);
        orthoPole.Normalize();

        float cosAlpha = Mathf.Clamp((a * a + c * c - b * b) / (2f * a * c), -1f, 1f);
        float sinAlpha = Mathf.Sqrt(Mathf.Max(0f, 1f - cosAlpha * cosAlpha));
        Vector3 desiredMidPos = root.position + (dir * cosAlpha + orthoPole * sinAlpha) * a;

        Vector3 curUpper = mid.position - root.position;
        Vector3 newUpper = desiredMidPos - root.position;
        if (curUpper.sqrMagnitude > 0.0001f && newUpper.sqrMagnitude > 0.0001f)
            root.rotation = Quaternion.FromToRotation(curUpper, newUpper) * root.rotation;

        Vector3 curLower = tip.position - mid.position;
        Vector3 newLower = targetPos - mid.position;
        if (curLower.sqrMagnitude > 0.0001f && newLower.sqrMagnitude > 0.0001f)
            mid.rotation = Quaternion.FromToRotation(curLower, newLower) * mid.rotation;

        tip.rotation = targetRot;
    }

    private void ClearCurrentWeapon()
    {
        if (_brain != null && _currentWeaponAnimator != null)
        {
            try { _brain.Unlink(_currentWeaponAnimator); }
            catch (Exception ex) { Plugin.Log.LogWarning($"[COOP WEAPON] Brain.Unlink: {ex.Message}"); }
        }
        _currentWeaponAnimator = null;

        if (_currentWeaponGo != null)
        {
            var old = _currentWeaponGo;
            _currentWeaponGo = null;
            try
            {
                // Disable and detach immediately so old HonamiAnimator/processors don't run alongside the new weapon before end-of-frame Destroy.
                old.SetActive(false);
                old.transform.SetParent(null, false);
            }
            catch { }
            UnityEngine.Object.Destroy(old);
        }
    }

    public void Destroy()
    {
        ClearCurrentWeapon();
        _bonePairs.Clear();
        if (_anchor != null)
        {
            UnityEngine.Object.Destroy(_anchor);
            _anchor = null;
        }
        _handsRig = null;
        _handsAnimator = null;
        _brain = null;
        _rigInitialized = false;
    }
}
