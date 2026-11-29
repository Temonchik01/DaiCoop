using System;
using System.IO;

namespace DaiCoop.Sync;

[Flags]
internal enum SyncAspectMask : byte
{
    None = 0,
    Transform = 1 << 0,
    Physics = 1 << 1,
    Health = 1 << 2,
    Animator = 1 << 3,
    Combat = 1 << 4,
    AI = 1 << 5,
    AiState = 1 << 6
}

internal interface ISyncAspect
{
    SyncAspectMask Mask { get; }
    void OnAttached(NetworkEntity entity, bool isLocalAuthoritative);
    void OnAuthorityChanged(NetworkEntity entity, bool isLocalAuthoritative);
    void OnDetached(NetworkEntity entity);
    bool HasDirtyState(NetworkEntity entity, bool forceFull);
    void WriteState(NetworkEntity entity, BinaryWriter writer);
    void ReadState(NetworkEntity entity, BinaryReader reader);
    void TickLocal(NetworkEntity entity, float dt);
    void TickRemote(NetworkEntity entity, float dt);
}
