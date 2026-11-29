using System.IO;
using DaiCoop.Enemies;
using Daisen.AI;
using HonamiAnimationSystem.Runtime.Core;
using UnityEngine;

namespace DaiCoop.Sync.Aspects;

// Universal HonamiAnimator sync: works for any enemy, HumanMannequin, or NPC (e.g. Maria)
// without writing dedicated per-component animation sync logic.
internal sealed class HonamiAnimatorSyncAspect : ISyncAspect
{
    public HonamiAnimator Animator { get; }
    private readonly IEnemyProfile _profile;
    private readonly HonamiNPCStaticAction _npcAction;

    // Cached values written once in HasDirtyState and consumed in WriteState (same tick, no double-read)
    private float _cachedSpeed;
    private bool _cachedFlag;
    private string _cachedState = "";
    private string _cachedIntParam = "";
    private int _cachedIntVal;
    private string _lastSentState = "";

    // Received remote values
    private float _speed;
    private bool _flag;
    private string _state = "";
    private string _appliedState = "";
    private string _intParam = "";
    private int _intVal;
    private bool _hasState;
    private bool _stateReplayFailed;

    public SyncAspectMask Mask => SyncAspectMask.Animator;

    public HonamiAnimatorSyncAspect(HonamiAnimator animator, IEnemyProfile profile, HonamiNPCStaticAction npcAction)
    {
        Animator = animator;
        _profile = profile;
        _npcAction = npcAction;
    }

    public void OnAttached(NetworkEntity entity, bool isLocalAuthoritative)
    {
        if (!isLocalAuthoritative && Animator != null)
            Animator.enabled = true;
    }

    public void OnAuthorityChanged(NetworkEntity entity, bool isLocalAuthoritative) { }
    public void OnDetached(NetworkEntity entity) { }

    public bool HasDirtyState(NetworkEntity entity, bool forceFull)
    {
        if (Animator == null) return false;

        // Read animator state once here and cache - WriteState will consume the cache.
        // Avoids reading Animator twice per tick and avoids try/catch in hot path.
        if (!Animator.isActiveAndEnabled) return false;

        _cachedSpeed = 0f;
        _cachedFlag = false;
        _cachedState = Animator.GetCurrentStateName(0) ?? "";
        _cachedIntParam = "";
        _cachedIntVal = 0;

        // forceFull: force state string into the next WriteState even if it hasn't changed,
        // so a lost unreliable snapshot doesn't permanently desync animation state.
        if (forceFull) _lastSentState = "";

        if (_profile != null)
        {
            _profile.ReadAnimation(Animator, out _cachedSpeed, out _cachedFlag);
        }
        else if (_npcAction != null)
        {
            _cachedIntParam = _npcAction._parameterName ?? "";
            if (_cachedIntParam.Length > 0) _cachedIntVal = Animator.GetInteger(_cachedIntParam);
        }

        if (_cachedSpeed < 0.05f && entity.GetAspect<TransformSyncAspect>() is TransformSyncAspect tr)
            _cachedSpeed = tr.EstimatedHorizontalSpeed;

        return true;
    }

    public void WriteState(NetworkEntity entity, BinaryWriter writer)
    {
        bool stateChanged = _cachedState != _lastSentState;
        if (stateChanged) _lastSentState = _cachedState;

        writer.Write(_cachedSpeed);
        writer.Write(_cachedFlag);
        // Send state name only when it changed; flag saves ~20-60 bytes per entity per snapshot
        writer.Write(stateChanged);
        if (stateChanged)
            writer.Write(_cachedState.Length <= 64 ? _cachedState : _cachedState.Substring(0, 64));
        writer.Write(_cachedIntParam.Length <= 64 ? _cachedIntParam : _cachedIntParam.Substring(0, 64));
        writer.Write(_cachedIntVal);
    }

    public void ReadState(NetworkEntity entity, BinaryReader reader)
    {
        _speed = reader.ReadSingle();
        _flag = reader.ReadBoolean();
        bool stateChanged = reader.ReadBoolean();
        if (stateChanged) _state = reader.ReadString();
        _intParam = reader.ReadString();
        _intVal = reader.ReadInt32();
        _hasState = true;
    }

    public void ApplyNow(NetworkEntity entity)
    {
        if (!_hasState || Animator == null || entity.Dead) return;
        if (!Animator.isActiveAndEnabled) return;

        if (_profile != null)
            _profile.ApplyAnimation(Animator, _speed, _flag);
        else if (!string.IsNullOrEmpty(_intParam))
            Animator.SetInteger(_intParam, _intVal);

        if (!_stateReplayFailed && !string.IsNullOrEmpty(_state)
            && (_state != _appliedState || Animator.GetCurrentStateName(0) != _state))
        {
            // PlayState can still throw on invalid state names - guard with _stateReplayFailed flag
            // so we only pay exception cost once per entity, not every frame.
            var result = TryPlayState(entity);
            if (result) _appliedState = _state;
        }
    }

    private bool TryPlayState(NetworkEntity entity)
    {
        if (_stateReplayFailed) return false;
        // Defensive check: verify state exists before playing to avoid exception path
        if (Animator.GetCurrentStateName(0) == _state) return true;
        try
        {
            Animator.PlayState(_state, 0.1f, 0, false, null, 0f);
            return true;
        }
        catch
        {
            _stateReplayFailed = true;
            Plugin.Log.LogWarning($"[COOP ANIM] State replay failed for #{entity.NetId}, state='{_state}' (suppressed)");
            return false;
        }
    }

    public void TickLocal(NetworkEntity entity, float dt) { }
    public void TickRemote(NetworkEntity entity, float dt) => ApplyNow(entity);
}
