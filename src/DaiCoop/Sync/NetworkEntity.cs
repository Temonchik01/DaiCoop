using System.Collections.Generic;
using DaiCoop.Enemies;
using UnityEngine;

namespace DaiCoop.Sync;

internal sealed class NetworkEntity
{
    public int NetId;
    public int LocalGuestId = -1;
    public readonly Dictionary<ulong, int> GuestLocalIds = new();
    public int Wave;
    public string Scene;
    public string Kind;
    public IEnemyProfile Profile;
    public string HierarchyKey;
    public GameObject Root;
    public bool IsHostOwned = true;
    public ulong OwnerSteamId;
    public bool Dead;
    public bool TargetGuest;
    public ulong TargetPeerId;
    public ulong LastSnapshotSender;
    public uint LastSnapshotSeq;
    public float LastSnapshotSentAt;

    public SyncAspectMask AspectMask { get; private set; }
    public List<ISyncAspect> Aspects { get; } = new();

    public bool IsLocalAuthoritative(bool localIsHost, ulong localSteamId = 0)
    {
        if (IsHostOwned) return localIsHost;
        if (localIsHost) return false;
        return OwnerSteamId == 0 || localSteamId == 0 || OwnerSteamId == localSteamId;
    }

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

    public void SetAuthority(bool hostOwned, ulong ownerSteamId, bool localIsHost, ulong localSteamId)
    {
        ulong normalizedOwner = hostOwned ? 0UL : ownerSteamId;
        bool wasAuth = IsLocalAuthoritative(localIsHost, localSteamId);
        if (IsHostOwned == hostOwned && OwnerSteamId == normalizedOwner) return;
        IsHostOwned = hostOwned;
        OwnerSteamId = normalizedOwner;
        bool nowAuth = IsLocalAuthoritative(localIsHost, localSteamId);
        if (wasAuth != nowAuth)
        {
            for (int i = 0; i < Aspects.Count; i++)
                Aspects[i].OnAuthorityChanged(this, nowAuth);
        }
    }

    public void DetachAll()
    {
        for (int i = 0; i < Aspects.Count; i++)
            Aspects[i].OnDetached(this);
        Aspects.Clear();
        AspectMask = SyncAspectMask.None;
    }
}
