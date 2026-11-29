using System;
using System.IO;
using DaiCoop.Enemies;
using Daisen.AI;
using UnityEngine;

namespace DaiCoop.Sync.Aspects;

// Automatically pauses AI on non-authoritative peers and runs host-side multi-player target selection.
internal sealed class AIControlAspect : ISyncAspect
{
    private readonly IEnemyProfile _profile;
    private bool _targetAssigned;
    private bool _targetRejected;
    private float _targetChangedAt;

    // Visibility cache - recomputed at most once every 6 frames (~100ms @ 60fps)
    private bool _cachedHostVisible;
    private bool _cachedGuestVisible;
    private int _hostVisFrame = -100;
    private int _guestVisFrame = -100;

    public SyncAspectMask Mask => SyncAspectMask.AI;

    public AIControlAspect(IEnemyProfile profile)
    {
        _profile = profile;
    }

    public void OnAttached(NetworkEntity entity, bool isLocalAuthoritative)
    {
        if (!isLocalAuthoritative && entity.Root != null)
            SetPaused(entity.Root, true);
    }

    public void OnAuthorityChanged(NetworkEntity entity, bool isLocalAuthoritative)
    {
        if (entity.Root != null)
            SetPaused(entity.Root, !isLocalAuthoritative);
    }

    public void OnDetached(NetworkEntity entity)
    {
        if (!entity.Dead && entity.Root != null)
        {
            try { SetPaused(entity.Root, false); }
            catch (Exception ex) { Core.CoopLog.ThrottledWarn("SYNC", "ai_unpause", 5f, $"AI unpause failed on #{entity.NetId}: {ex.Message}"); }
        }
    }

    private void SetPaused(GameObject root, bool pause)
    {
        if (_profile != null)
        {
            _profile.SetAIPaused(root, pause);
            return;
        }
        var nav = root.GetComponentInChildren<PhysicalNavAgent>();
        if (nav != null)
        {
            if (pause) nav.Stop();
            nav.enabled = !pause;
        }
    }

    public void UpdateHostTarget(NetworkEntity entity, Transform host, Transform guest)
    {
        if (entity.Dead || entity.Root == null || host == null || guest == null) return;
        try
        {
            if (_profile != null && _profile.TryUpdateCustomTarget(entity.Root, host, guest, out bool customGuest))
            {
                entity.TargetGuest = customGuest;
                return;
            }
            var vision = _profile?.GetVision(entity.Root);
            if (vision == null || vision.VisionData == null) return;

            float hostDist = (entity.Root.transform.position - host.position).sqrMagnitude;
            float guestDist = (entity.Root.transform.position - guest.position).sqrMagnitude;
            Transform eye = vision.eyePoint != null ? vision.eyePoint : entity.Root.transform;

            // Recompute each player's visibility at most once every 6 frames.
            // StickyTarget enemies don't need visibility re-checks after assignment.
            bool sticky = _profile != null && _profile.StickyTarget;
            int frame = Time.frameCount;
            const int cacheFrames = 6;

            bool hostVisible, guestVisible;
            if (sticky && _targetAssigned)
            {
                hostVisible = _cachedHostVisible;
                guestVisible = _cachedGuestVisible;
            }
            else
            {
                if (frame - _hostVisFrame >= cacheFrames)
                {
                    _cachedHostVisible = IsVisible(eye, host.position, vision.VisionData, vision.obstacleMask);
                    _hostVisFrame = frame;
                }
                if (frame - _guestVisFrame >= cacheFrames)
                {
                    _cachedGuestVisible = IsVisible(eye, guest.position, vision.VisionData, vision.obstacleMask);
                    _guestVisFrame = frame;
                }
                hostVisible = _cachedHostVisible;
                guestVisible = _cachedGuestVisible;
            }

            if (!_targetAssigned && !hostVisible && !guestVisible) return;

            bool preferFar = _profile != null && _profile.PrefersFarTarget;
            bool desiredGuest = guestVisible && (!hostVisible || (preferFar ? guestDist > hostDist : guestDist < hostDist));
            if (sticky && _targetAssigned) desiredGuest = entity.TargetGuest;
            if (_targetAssigned && !sticky && desiredGuest != entity.TargetGuest)
            {
                bool currentVisible = entity.TargetGuest ? guestVisible : hostVisible;
                float diff = Mathf.Abs(Mathf.Sqrt(guestDist) - Mathf.Sqrt(hostDist));
                if (currentVisible && (Time.realtimeSinceStartup - _targetChangedAt < 1.5f || diff < 1.75f))
                    desiredGuest = entity.TargetGuest;
            }

            if (!_targetAssigned || desiredGuest != entity.TargetGuest)
            {
                _targetAssigned = true;
                entity.TargetGuest = desiredGuest;
                _targetChangedAt = Time.realtimeSinceStartup;
            }

            Transform selected = entity.TargetGuest ? guest : host;
            if (vision.CurrentTarget == null || vision.CurrentTarget.Pointer != selected.Pointer)
                vision.SetTarget(selected);
            if (entity.TargetGuest && (vision.CurrentTarget == null || vision.CurrentTarget.Pointer != guest.Pointer))
            {
                entity.TargetGuest = false;
                vision.SetTarget(host);
                if (!_targetRejected)
                {
                    _targetRejected = true;
                    Plugin.Log.LogWarning($"[COOP TARGET] Entity {entity.NetId} rejected guest proxy; using host");
                }
            }
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[COOP TARGET] Entity {entity.NetId}: {ex.Message}"); }
    }

    private static bool IsVisible(Transform eye, Vector3 feet, EnemyVisionWithSuspicionData data, LayerMask obstacles)
    {
        Vector3 target = feet + Vector3.up;
        Vector3 offset = target - eye.position;
        if (offset.sqrMagnitude > data.ViewRadius * data.ViewRadius) return false;
        if (offset.sqrMagnitude > data.ProximityRadius * data.ProximityRadius)
        {
            Vector3 local = Quaternion.Inverse(eye.rotation) * offset;
            if (local.z <= 0f) return false;
            float horizontal = Mathf.Abs(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg);
            float vertical = Mathf.Abs(Mathf.Atan2(local.y, local.z) * Mathf.Rad2Deg);
            if ((data.HorizontalFOV > 0f && horizontal > data.HorizontalFOV * 0.5f)
                || (data.VerticalFOV > 0f && vertical > data.VerticalFOV * 0.5f)) return false;
        }
        return !Physics.Linecast(eye.position, target, obstacles.value);
    }

    public bool HasDirtyState(NetworkEntity entity, bool forceFull) => false;
    public void WriteState(NetworkEntity entity, BinaryWriter writer) { }
    public void ReadState(NetworkEntity entity, BinaryReader reader) { }
    public void TickLocal(NetworkEntity entity, float dt) { }
    public void TickRemote(NetworkEntity entity, float dt) { }
}
