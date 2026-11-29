using System.IO;
using Daisen.AI;
using UnityEngine;

namespace DaiCoop.Sync.Aspects;

// Peers that do not own an entity stop its movers so TransformSync alone places the body;
// a FlyingAIHandler pushing its Rigidbody with forces otherwise fights every snapshot.
internal sealed class RemoteBodyAspect : ISyncAspect
{
    private readonly FlyingAIHandler _flying;
    private readonly PhysicalNavAgent _nav;
    private readonly Rigidbody _rb;

    private bool _tookOver;
    private bool _rbWasKinematic;
    private RigidbodyInterpolation _rbInterpolation;

    public SyncAspectMask Mask => SyncAspectMask.None;
    public bool IsValid => _flying != null || _nav != null;

    public RemoteBodyAspect(GameObject root)
    {
        _flying = root.GetComponentInChildren<FlyingAIHandler>(true);
        _nav = root.GetComponentInChildren<PhysicalNavAgent>(true);
        _rb = _flying != null ? _flying.Rigidbody : null;
    }

    public void OnAttached(NetworkEntity entity, bool isLocalAuthoritative)
    {
        if (!isLocalAuthoritative) TakeOver();
    }

    public void OnAuthorityChanged(NetworkEntity entity, bool isLocalAuthoritative)
    {
        if (isLocalAuthoritative) Release();
        else TakeOver();
    }

    public void OnDetached(NetworkEntity entity)
    {
        if (!entity.Dead && entity.Root != null) Release();
    }

    private void TakeOver()
    {
        if (_tookOver) return;
        _tookOver = true;
        if (_flying != null) _flying.enabled = false;
        if (_nav != null)
        {
            _nav.Stop();
            _nav.enabled = false;
        }
        if (_rb == null) return;
        _rbWasKinematic = _rb.isKinematic;
        _rbInterpolation = _rb.interpolation;
        if (!_rb.isKinematic)
        {
            _rb.linearVelocity = Vector3.zero;
            _rb.angularVelocity = Vector3.zero;
        }
        _rb.isKinematic = true;
        _rb.interpolation = RigidbodyInterpolation.None;
    }

    private void Release()
    {
        if (!_tookOver) return;
        _tookOver = false;
        if (_rb != null)
        {
            _rb.isKinematic = _rbWasKinematic;
            _rb.interpolation = _rbInterpolation;
        }
        if (_nav != null) _nav.enabled = true;
        if (_flying != null) _flying.enabled = true;
    }

    public bool HasDirtyState(NetworkEntity entity, bool forceFull) => false;
    public void WriteState(NetworkEntity entity, BinaryWriter writer) { }
    public void ReadState(NetworkEntity entity, BinaryReader reader) { }
    public void TickLocal(NetworkEntity entity, float dt) { }
    public void TickRemote(NetworkEntity entity, float dt) { }
}
