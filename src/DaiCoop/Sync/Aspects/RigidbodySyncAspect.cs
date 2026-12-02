using System;
using System.IO;
using UnityEngine;

namespace DaiCoop.Sync.Aspects;

internal sealed class RigidbodySyncAspect : ISyncAspect
{
    public const int MaxSyncedBodies = 24;
    private const byte FlagFrozen = 1 << 0;
    private const byte FlagHasChildBodies = 1 << 1;

    private readonly Rigidbody[] _bodies;
    private readonly bool[] _originalKinematic;
    private readonly bool _hasChildBodies;

    private bool _remotelyHeld;
    private bool _frozen;
    private Vector3 _lastVelocity;

    private readonly Vector3[] _lastSentPos;
    private readonly Quaternion[] _lastSentRot;
    private bool _hasSentBodies;

    private readonly Vector3[] _remoteTargetPos;
    private readonly Quaternion[] _remoteTargetRot;
    private bool _hasRemotePoses;
    private bool _dirtyFreeze;

    public SyncAspectMask Mask => SyncAspectMask.Physics;
    public bool HasChildBodies => _hasChildBodies;
    public bool IsFrozen => _frozen;

    public RigidbodySyncAspect(Rigidbody[] bodies, Transform rootTransform)
    {
        if (bodies == null || bodies.Length == 0)
        {
            _bodies = Array.Empty<Rigidbody>();
            _originalKinematic = Array.Empty<bool>();
            return;
        }

        int count = Math.Min(bodies.Length, MaxSyncedBodies);
        _bodies = new Rigidbody[count];
        _originalKinematic = new bool[count];
        bool hasChild = count > 1;
        for (int i = 0; i < count; i++)
        {
            _bodies[i] = bodies[i];
            _originalKinematic[i] = bodies[i] != null && bodies[i].isKinematic;
            if (!hasChild && bodies[i] != null && rootTransform != null && bodies[i].transform != rootTransform)
                hasChild = true;
        }

        _hasChildBodies = hasChild;
        if (_hasChildBodies)
        {
            _lastSentPos = new Vector3[count];
            _lastSentRot = new Quaternion[count];
            _remoteTargetPos = new Vector3[count];
            _remoteTargetRot = new Quaternion[count];
        }
    }

    public void SetFrozen(bool frozen, bool isLocalAuthoritative)
    {
        if (_frozen == frozen && _remotelyHeld == !isLocalAuthoritative) return;
        _frozen = frozen;
        _dirtyFreeze = true;
        ApplyKinematicState(isLocalAuthoritative);
    }

    public void SetRemotelyHeld(bool held)
    {
        _remotelyHeld = held;
        ApplyKinematicState(!held);
    }

    private void ApplyKinematicState(bool isLocalAuthoritative)
    {
        bool shouldBeKinematic = !isLocalAuthoritative || _frozen;
        for (int i = 0; i < _bodies.Length; i++)
        {
            var rb = _bodies[i];
            if (rb == null) continue;
            if (shouldBeKinematic)
            {
                if (!rb.isKinematic)
                {
                    rb.velocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                    rb.isKinematic = true;
                }
            }
            else
            {
                rb.isKinematic = _originalKinematic[i];
                if (!rb.isKinematic && i == 0 && float.IsFinite(_lastVelocity.x))
                    rb.velocity = _lastVelocity;
            }
        }
    }

    public void OnAttached(NetworkEntity entity, bool isLocalAuthoritative)
    {
        _remotelyHeld = !isLocalAuthoritative;
        ApplyKinematicState(isLocalAuthoritative);
    }

    public void OnAuthorityChanged(NetworkEntity entity, bool isLocalAuthoritative)
    {
        _remotelyHeld = !isLocalAuthoritative;
        _hasSentBodies = false;
        if (isLocalAuthoritative) _hasRemotePoses = false;
        ApplyKinematicState(isLocalAuthoritative);
    }

    public void OnDetached(NetworkEntity entity)
    {
        for (int i = 0; i < _bodies.Length; i++)
        {
            var rb = _bodies[i];
            if (rb != null)
                rb.isKinematic = _originalKinematic[i];
        }
        _remotelyHeld = false;
        _frozen = false;
    }

    public bool HasDirtyState(NetworkEntity entity, bool forceFull)
    {
        if (_bodies.Length == 0) return false;
        if (forceFull || _dirtyFreeze) return true;
        var primary = _bodies[0];
        if (primary != null && !primary.isKinematic && primary.velocity.sqrMagnitude > 0.01f)
            return true;

        if (_hasChildBodies)
        {
            if (!_hasSentBodies) return true;
            for (int i = 0; i < _bodies.Length; i++)
            {
                var rb = _bodies[i];
                if (rb == null) continue;
                var t = rb.transform;
                if ((t.position - _lastSentPos[i]).sqrMagnitude >= 0.0004f
                    || Quaternion.Angle(t.rotation, _lastSentRot[i]) >= 1f)
                    return true;
            }
        }
        return false;
    }

    public void WriteState(NetworkEntity entity, BinaryWriter writer)
    {
        _dirtyFreeze = false;
        byte flags = 0;
        if (_frozen) flags |= FlagFrozen;
        if (_hasChildBodies && _bodies.Length > 0) flags |= FlagHasChildBodies;
        writer.Write(flags);

        var primary = _bodies.Length > 0 ? _bodies[0] : null;
        Vector3 vel = primary != null && !primary.isKinematic ? primary.velocity : Vector3.zero;
        writer.Write(vel.x); writer.Write(vel.y); writer.Write(vel.z);

        if ((flags & FlagHasChildBodies) != 0)
        {
            writer.Write((byte)_bodies.Length);
            for (int i = 0; i < _bodies.Length; i++)
            {
                var rb = _bodies[i];
                Vector3 pos = rb != null ? rb.transform.position : Vector3.zero;
                Quaternion rot = rb != null ? rb.transform.rotation : Quaternion.identity;
                _lastSentPos[i] = pos;
                _lastSentRot[i] = rot;
                writer.Write(pos.x); writer.Write(pos.y); writer.Write(pos.z);
                writer.Write(rot.x); writer.Write(rot.y); writer.Write(rot.z); writer.Write(rot.w);
            }
            _hasSentBodies = true;
        }
    }

    public void ReadState(NetworkEntity entity, BinaryReader reader)
    {
        byte flags = reader.ReadByte();
        _lastVelocity = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        bool remoteFrozen = (flags & FlagFrozen) != 0;
        if (_frozen != remoteFrozen)
        {
            _frozen = remoteFrozen;
            ApplyKinematicState(isLocalAuthoritative: false);
        }

        if ((flags & FlagHasChildBodies) != 0)
        {
            int count = reader.ReadByte();
            bool valid = _hasChildBodies && _remoteTargetPos != null;
            for (int i = 0; i < count; i++)
            {
                var pos = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                var rot = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                if (valid && i < _bodies.Length && float.IsFinite(pos.x) && float.IsFinite(pos.y) && float.IsFinite(pos.z))
                {
                    _remoteTargetPos[i] = pos;
                    _remoteTargetRot[i] = rot;
                }
            }
            if (valid && count > 0) _hasRemotePoses = true;
        }
    }

    public static void SkipState(BinaryReader reader)
    {
        byte flags = reader.ReadByte();
        reader.ReadSingle(); reader.ReadSingle(); reader.ReadSingle();
        if ((flags & FlagHasChildBodies) != 0)
        {
            int count = reader.ReadByte();
            for (int i = 0; i < count; i++)
                for (int k = 0; k < 7; k++) reader.ReadSingle();
        }
    }

    public void TickLocal(NetworkEntity entity, float dt) { }

    public void TickRemote(NetworkEntity entity, float dt)
    {
        if (!_hasChildBodies || !_hasRemotePoses || entity.Dead || entity.Root == null) return;
        float t = 1f - Mathf.Exp(-20f * Mathf.Clamp(dt, 0f, 0.1f));
        for (int i = 0; i < _bodies.Length; i++)
        {
            var rb = _bodies[i];
            if (rb == null) continue;
            var tr = rb.transform;
            Vector3 targetPos = _remoteTargetPos[i];
            Quaternion targetRot = _remoteTargetRot[i];
            if ((tr.position - targetPos).sqrMagnitude > 16f)
                tr.SetPositionAndRotation(targetPos, targetRot);
            else
                tr.SetPositionAndRotation(Vector3.Lerp(tr.position, targetPos, t), Quaternion.Slerp(tr.rotation, targetRot, t));
        }
    }
}
