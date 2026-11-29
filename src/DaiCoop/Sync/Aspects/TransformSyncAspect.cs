using System.IO;
using UnityEngine;

namespace DaiCoop.Sync.Aspects;

// Remote entities replay a short buffer of timestamped snapshots a fixed delay behind the sender,
// so motion stays smooth at the send rate (fast spins, dashes) instead of chasing the newest packet.
internal sealed class TransformSyncAspect : ISyncAspect
{
    private const int BufferSize = 8;
    private const float InterpolationDelay = 0.1f;
    private const float SendInterval = 0.05f;
    private const float TeleportDistance = 4f;

    private struct Sample
    {
        public float Time;
        public Vector3 Pos;
        public Quaternion Rot;
    }

    private Vector3 _lastSentPos;
    private Quaternion _lastSentRot = Quaternion.identity;
    private bool _hasSent;
    private float _lastSampleTime;
    private Vector3 _lastSamplePos;
    private bool _hasSample;

    private readonly Sample[] _buffer = new Sample[BufferSize];
    private int _count;
    private float _clockOffset;
    private bool _hasClockOffset;

    public float EstimatedHorizontalSpeed { get; private set; }
    public SyncAspectMask Mask => SyncAspectMask.Transform;

    public void OnAttached(NetworkEntity entity, bool isLocalAuthoritative) { }

    public void OnAuthorityChanged(NetworkEntity entity, bool isLocalAuthoritative)
    {
        _hasSent = false;
        if (isLocalAuthoritative) _count = 0;
    }

    public void OnDetached(NetworkEntity entity) { }

    // A new owner's snapshots carry its own clock, so the old samples and offset no longer line up.
    public void ResetInterpolation()
    {
        _count = 0;
        _hasClockOffset = false;
    }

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

        // Samples stay on the sender's clock; the offset only maps render time, so re-estimating it never reorders samples.
        // The smallest arrival-minus-send offset belongs to the least delayed packet; drift up slowly for clock drift.
        float time = entity.LastSnapshotSentAt;
        float offset = Time.realtimeSinceStartup - time;
        _clockOffset = !_hasClockOffset || offset < _clockOffset ? offset : Mathf.Lerp(_clockOffset, offset, 0.02f);
        _hasClockOffset = true;

        if (_count > 0)
        {
            var last = _buffer[_count - 1];
            if (time <= last.Time) return;
            if ((pos - last.Pos).sqrMagnitude > TeleportDistance * TeleportDistance)
                _count = 0;
            // Stationary entities stop sending; hold the old pose until one interval before the new one
            // so a start after a long pause does not get smeared across the whole gap.
            else if (time - last.Time > SendInterval * 2f)
                Push(time - SendInterval, last.Pos, last.Rot);
        }
        Push(time, pos, rot);
    }

    private void Push(float time, Vector3 pos, Quaternion rot)
    {
        if (_count == BufferSize)
        {
            for (int i = 1; i < BufferSize; i++) _buffer[i - 1] = _buffer[i];
            _count--;
        }
        _buffer[_count++] = new Sample { Time = time, Pos = pos, Rot = rot };
    }

    public void TickLocal(NetworkEntity entity, float dt) { }

    public void TickRemote(NetworkEntity entity, float dt)
    {
        if (_count == 0 || entity.Dead || entity.Root == null) return;

        float renderTime = Time.realtimeSinceStartup - _clockOffset - InterpolationDelay;
        int drop = 0;
        while (_count - drop >= 2 && _buffer[drop + 1].Time <= renderTime) drop++;
        if (drop > 0)
        {
            for (int i = drop; i < _count; i++) _buffer[i - drop] = _buffer[i];
            _count -= drop;
        }

        var from = _buffer[0];
        if (_count < 2 || renderTime <= from.Time)
        {
            entity.Root.transform.SetPositionAndRotation(from.Pos, from.Rot);
            return;
        }

        var to = _buffer[1];
        float f = Mathf.InverseLerp(from.Time, to.Time, renderTime);
        entity.Root.transform.SetPositionAndRotation(Vector3.Lerp(from.Pos, to.Pos, f), Quaternion.Slerp(from.Rot, to.Rot, f));
    }
}
