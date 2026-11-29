using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using DaiCoop.Enemies;
using Daisen.Enemy.StateSystem;
using Il2CppInterop.Runtime.InteropTypes;
using UnityEngine;

namespace DaiCoop.Sync.Aspects;

// Replicates any Daisen EnemyBase<T> state machine. The authority reports state changes and remote peers run the
// game's own Exit/Enter on their paused copy, so animations, visuals and SFX come from Daisen code.
// Remote machines keep every state locked and unlock only the one the authority entered, which rejects the
// decisions their paused copy would otherwise take from animation events (EndPunch, StartAgression, EndShoot).
internal sealed class AiStateSyncAspect : ISyncAspect
{
    private const byte NoState = byte.MaxValue;

    private readonly Component _brain;
    private readonly IEnemyProfile _profile;
    private readonly Action<NetworkEntity, byte, bool> _send;
    private readonly object _machine;
    private readonly PropertyInfo _currentState;
    private readonly MethodInfo _changeState;
    private readonly MethodInfo _lockState;
    private readonly MethodInfo _unlockState;
    private readonly List<Il2CppObjectBase> _states = new();
    private readonly object[] _args = new object[1];

    private byte _current = NoState;
    private float _enteredAt;
    private bool _locked;

    public SyncAspectMask Mask => SyncAspectMask.AiState;
    public bool IsValid => _changeState != null && _states.Count > 0 && _states.Count < NoState;

    public AiStateSyncAspect(Component brain, IEnemyProfile profile, Action<NetworkEntity, byte, bool> send)
    {
        _brain = brain;
        _profile = profile;
        _send = send;
        if (brain == null) return;

        var brainType = brain.GetType();
        _machine = brainType.GetProperty("StateMachine", BindingFlags.Public | BindingFlags.Instance)?.GetValue(brain);
        if (_machine == null) return;
        var machineType = _machine.GetType();
        if (!machineType.IsGenericType) return;

        var stateType = typeof(EnemyState<>).MakeGenericType(machineType.GetGenericArguments()[0]);
        var stateArg = new[] { stateType };
        _currentState = machineType.GetProperty("CurrentState");
        _lockState = machineType.GetMethod("LockState", stateArg);
        _unlockState = machineType.GetMethod("UnlockState", stateArg);
        _changeState = machineType.GetMethod("ChangeState", stateArg);
        if (_currentState == null || _lockState == null || _unlockState == null) { _changeState = null; return; }

        // Ids are indices into the brain's state properties sorted by name, identical on every peer running this build.
        var properties = new List<PropertyInfo>();
        foreach (var p in brainType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            if (p.GetIndexParameters().Length == 0 && stateType.IsAssignableFrom(p.PropertyType)) properties.Add(p);
        properties.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        foreach (var p in properties)
            if (p.GetValue(brain) is Il2CppObjectBase state && IndexOf(state) == NoState) _states.Add(state);
    }

    public Component Brain => _brain;

    public void OnAttached(NetworkEntity entity, bool isLocalAuthoritative) => SetAuthority(isLocalAuthoritative);
    public void OnAuthorityChanged(NetworkEntity entity, bool isLocalAuthoritative) => SetAuthority(isLocalAuthoritative);

    public void OnDetached(NetworkEntity entity)
    {
        if (entity.Root != null) SetLocked(false);
    }

    private void SetAuthority(bool isLocalAuthoritative)
    {
        SetLocked(!isLocalAuthoritative);
        _current = isLocalAuthoritative ? NoState : IndexOf(ReadCurrent());
        _enteredAt = Time.time;
    }

    private void SetLocked(bool locked)
    {
        if (_locked == locked) return;
        _locked = locked;
        var method = locked ? _lockState : _unlockState;
        for (int i = 0; i < _states.Count; i++)
        {
            _args[0] = _states[i];
            method.Invoke(_machine, _args);
        }
    }

    public void TickLocal(NetworkEntity entity, float dt)
    {
        byte id = IndexOf(ReadCurrent());
        if (id == NoState || id == _current) return;
        _current = id;
        _enteredAt = Time.time;
        _send(entity, id, false);
    }

    // Daisen re-notifies some states without leaving them (Infantryman firing, ArcDrone shotgun refills).
    public void ReportRepeat(NetworkEntity entity)
    {
        byte id = IndexOf(ReadCurrent());
        if (id != NoState && id == _current) _send(entity, id, true);
    }

    public void ApplyRemote(NetworkEntity entity, byte id, bool repeat)
    {
        if (id >= _states.Count) return;
        var state = _states[id];
        if (repeat)
        {
            if (id == _current) _profile?.OnRemoteRepeat(_brain, state);
            return;
        }
        if (id == _current) return;

        // Held orbs belong to the state that created them; the authority's state cleaned them up in its Update.
        var combat = entity.GetAspect<CombatSyncAspect>();
        if (combat != null)
            for (int i = 0; i < combat.ProjectileShooters.Count; i++)
                if (combat.ProjectileShooters[i] != null) combat.ProjectileShooters[i].ReturnAllProjectiles();

        _args[0] = state;
        _unlockState.Invoke(_machine, _args);
        try { _changeState.Invoke(_machine, _args); }
        finally
        {
            _args[0] = state;
            _lockState.Invoke(_machine, _args);
        }
        _current = id;
        _enteredAt = Time.time;
    }

    public void OnRemoteRaycast(Vector3 origin, Quaternion rotation) => _profile?.OnRemoteRaycast(_brain, origin, rotation);

    public void OnRemoteProjectileLaunched()
    {
        if (_current != NoState) _profile?.OnRemoteProjectileLaunched(_brain, _states[_current]);
    }

    public void TickRemote(NetworkEntity entity, float dt)
    {
        if (_current != NoState) _profile?.TickRemote(_brain, _states[_current], Time.time - _enteredAt);
    }

    public bool HasDirtyState(NetworkEntity entity, bool forceFull) => forceFull && _current != NoState;
    public void WriteState(NetworkEntity entity, BinaryWriter writer) => writer.Write(_current);
    public void ReadState(NetworkEntity entity, BinaryReader reader)
    {
        byte id = reader.ReadByte();
        if (!entity.Dead && entity.Root != null) ApplyRemote(entity, id, false);
    }
    public static void SkipState(BinaryReader reader) => reader.ReadByte();

    private Il2CppObjectBase ReadCurrent() => _currentState.GetValue(_machine) as Il2CppObjectBase;

    private byte IndexOf(Il2CppObjectBase state)
    {
        if (state == null) return NoState;
        IntPtr pointer = state.Pointer;
        for (int i = 0; i < _states.Count; i++)
            if (_states[i].Pointer == pointer) return (byte)i;
        return NoState;
    }
}
