using System.Collections.Generic;
using UnityEngine;

namespace DaiCoop.Sync;

internal sealed class NetworkEntity
{
    public int NetId;
    public int LocalGuestId = -1;
    public int Wave;
    public string Scene;
    public string Kind;
    public string HierarchyKey;
    public GameObject Root;
    public bool IsHostOwned = true;
    public bool Dead;
    public bool TargetGuest;

    public SyncAspectMask AspectMask { get; private set; }
    public List<ISyncAspect> Aspects { get; } = new();

    public bool IsLocalAuthoritative(bool localIsHost) => IsHostOwned == localIsHost;

    public void AddAspect(ISyncAspect aspect, bool isLocalAuthoritative)
    {
        if (aspect == null) return;
        Aspects.Add(aspect);
        AspectMask |= aspect.Mask;
        aspect.OnAttached(this, isLocalAuthoritative);
    }

    public T GetAspect<T>() where T : class, ISyncAspect
    {
        for (int i = 0; i < Aspects.Count; i++)
            if (Aspects[i] is T typed) return typed;
        return null;
    }

    public void SetHostOwned(bool hostOwned, bool localIsHost)
    {
        if (IsHostOwned == hostOwned) return;
        IsHostOwned = hostOwned;
        bool auth = IsLocalAuthoritative(localIsHost);
        for (int i = 0; i < Aspects.Count; i++)
            Aspects[i].OnAuthorityChanged(this, auth);
    }

    public void DetachAll()
    {
        for (int i = 0; i < Aspects.Count; i++)
            Aspects[i].OnDetached(this);
        Aspects.Clear();
        AspectMask = SyncAspectMask.None;
    }
}
