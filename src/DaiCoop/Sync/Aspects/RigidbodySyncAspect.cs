using System.IO;
using UnityEngine;

namespace DaiCoop.Sync.Aspects;

internal sealed class RigidbodySyncAspect : ISyncAspect
{
    private readonly Rigidbody _rb;
    private bool _originalKinematic;
    private bool _remotelyHeld;
    private Vector3 _lastVelocity;

    public SyncAspectMask Mask => SyncAspectMask.Physics;

    public RigidbodySyncAspect(Rigidbody rb)
    {
        _rb = rb;
        _originalKinematic = rb != null && rb.isKinematic;
    }

    public void SetRemotelyHeld(bool held)
    {
        if (_rb == null) return;
        if (_remotelyHeld == held) return;
        _remotelyHeld = held;
        if (held)
        {
            _rb.isKinematic = true;
        }
        else
        {
            _rb.isKinematic = _originalKinematic;
            if (!_rb.isKinematic && float.IsFinite(_lastVelocity.x))
                _rb.velocity = _lastVelocity;
        }
    }

    public void OnAttached(NetworkEntity entity, bool isLocalAuthoritative) { }

    public void OnAuthorityChanged(NetworkEntity entity, bool isLocalAuthoritative)
    {
        SetRemotelyHeld(!isLocalAuthoritative);
    }

    public void OnDetached(NetworkEntity entity)
    {
        if (_remotelyHeld && _rb != null)
        {
            _rb.isKinematic = _originalKinematic;
            _remotelyHeld = false;
        }
    }

    public bool HasDirtyState(NetworkEntity entity, bool forceFull)
    {
        if (_rb == null) return false;
        return forceFull || _rb.velocity.sqrMagnitude > 0.01f;
    }

    public void WriteState(NetworkEntity entity, BinaryWriter writer)
    {
        Vector3 vel = _rb != null ? _rb.velocity : Vector3.zero;
        writer.Write(vel.x); writer.Write(vel.y); writer.Write(vel.z);
    }

    public void ReadState(NetworkEntity entity, BinaryReader reader)
    {
        _lastVelocity = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
    }

    public void TickLocal(NetworkEntity entity, float dt) { }
    public void TickRemote(NetworkEntity entity, float dt) { }
}
