using System.IO;
using DaiCoop.Core;
using UnityEngine;

namespace DaiCoop.Sync.Aspects;

internal sealed class TransformSyncAspect : ISyncAspect
{
    private Vector3 _lastSentPos;
    private Quaternion _lastSentRot = Quaternion.identity;
    private bool _hasSent;

    private Vector3 _targetPos;
    private Quaternion _targetRot = Quaternion.identity;
    private Vector3 _receivedVel;   // estimated velocity between last two received snapshots
    private Vector3 _lastRawPos;    // raw received pos (not extrapolated) - used for velocity estimate
    private float _receivedAt;
    private bool _hasTarget;
    private float _lastSampleTime;
    private Vector3 _lastSamplePos;
    private bool _hasSample;

    public float EstimatedHorizontalSpeed { get; private set; }
    public SyncAspectMask Mask => SyncAspectMask.Transform;

    public void OnAttached(NetworkEntity entity, bool isLocalAuthoritative)
    {
        if (entity.Root != null)
        {
            _targetPos = entity.Root.transform.position;
            _targetRot = entity.Root.transform.rotation;
        }
    }

    public void OnAuthorityChanged(NetworkEntity entity, bool isLocalAuthoritative)
    {
        _hasSent = false;
        if (isLocalAuthoritative) _hasTarget = false;
    }

    public void OnDetached(NetworkEntity entity) { }

    public bool HasDirtyState(NetworkEntity entity, bool forceFull)
    {
        if (entity.Root == null) return false;
        if (forceFull || !_hasSent) return true;
        var t = entity.Root.transform;
        return (t.position - _lastSentPos).sqrMagnitude >= 0.0004f
            || Quaternion.Angle(t.rotation, _lastSentRot) >= 0.5f;
    }

    public void WriteState(NetworkEntity entity, BinaryWriter writer)
    {
        var t = entity.Root.transform;
        Vector3 pos = t.position;
        Quaternion rot = t.rotation;
        float now = Time.realtimeSinceStartup;
        if (_hasSample)
        {
            float elapsed = now - _lastSampleTime;
            if (elapsed > 0.001f)
            {
                Vector3 delta = pos - _lastSamplePos;
                delta.y = 0f;
                EstimatedHorizontalSpeed = Mathf.Clamp(delta.magnitude / elapsed, 0f, 8f);
            }
        }
        _lastSamplePos = pos;
        _lastSampleTime = now;
        _hasSample = true;

        _lastSentPos = pos;
        _lastSentRot = rot;
        _hasSent = true;

        writer.Write(pos.x); writer.Write(pos.y); writer.Write(pos.z);
        writer.Write(rot.x); writer.Write(rot.y); writer.Write(rot.z); writer.Write(rot.w);
    }

    public void ReadState(NetworkEntity entity, BinaryReader reader)
    {
        var pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        var rot = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        if (!float.IsFinite(pos.x) || !float.IsFinite(pos.y) || !float.IsFinite(pos.z)) return;

        float now = Time.realtimeSinceStartup;
        if (_hasTarget)
        {
            // Use _lastRawPos (not extrapolated _targetPos) so velocity estimate stays accurate.
            // Using _targetPos would cause delta=0 jitter when pos catches up to the extrapolated target.
            float elapsed = now - _receivedAt;
            if (elapsed > 0.005f && elapsed < 0.5f)
            {
                Vector3 delta = pos - _lastRawPos;
                delta.y = 0f;
                _receivedVel = delta / elapsed;
            }
            else if (elapsed >= 0.5f)
            {
                _receivedVel = Vector3.zero; // stale - entity stopped or teleported
            }
        }
        _lastRawPos = pos;
        _receivedAt = now;

        // Apply dead-reckoning: shift target ahead by half RTT to compensate for network latency.
        // Clamped to 150ms max so a momentarily spiked RTT doesn't overshoot into walls.
        float halfRttSec = Mathf.Clamp(CoopManager.Instance?.Metrics?.RttMilliseconds ?? 0f, 0f, 300f) * 0.0005f;
        _targetPos = pos + _receivedVel * halfRttSec;
        _targetPos.y = pos.y; // keep Y authoritative; horizontal extrapolation only
        _targetRot = rot;
        _hasTarget = true;
    }

    public void TickLocal(NetworkEntity entity, float dt) { }

    public void TickRemote(NetworkEntity entity, float dt)
    {
        if (!_hasTarget || entity.Dead || entity.Root == null || dt <= 0f) return;
        var t = entity.Root.transform;
        float blend = Mathf.Clamp01(dt * 16f);
        t.position = Vector3.Distance(t.position, _targetPos) > 4f
            ? _targetPos : Vector3.Lerp(t.position, _targetPos, blend);
        t.rotation = Quaternion.Slerp(t.rotation, _targetRot, blend);
    }
}
