using System;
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

    private float _speed;
    private bool _flag;
    private string _state = "";
    private string _appliedState = "";
    private string _intParam = "";
    private int _intVal;
    private bool _hasState;
    private bool _failed;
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

    public bool HasDirtyState(NetworkEntity entity, bool forceFull) => Animator != null && !_failed;

    public void WriteState(NetworkEntity entity, BinaryWriter writer)
    {
        float speed = 0f;
        bool flag = false;
        string state = "";
        string intParam = "";
        int intVal = 0;

        if (Animator != null && !_failed)
        {
            try
            {
                state = Animator.GetCurrentStateName(0) ?? "";
                if (_profile != null)
                {
                    _profile.ReadAnimation(Animator, out speed, out flag);
                }
                else if (_npcAction != null)
                {
                    intParam = _npcAction._parameterName ?? "";
                    if (intParam.Length > 0) intVal = Animator.GetInteger(intParam);
                }

                if (speed < 0.05f && entity.GetAspect<TransformSyncAspect>() is TransformSyncAspect tr)
                    speed = tr.EstimatedHorizontalSpeed;
            }
            catch (Exception ex)
            {
                _failed = true;
                Plugin.Log.LogWarning($"[COOP ANIM] Read failed for {entity.NetId}: {ex.Message}");
            }
        }

        writer.Write(speed);
        writer.Write(flag);
        writer.Write(state.Length <= 64 ? state : state.Substring(0, 64));
        writer.Write(intParam.Length <= 64 ? intParam : intParam.Substring(0, 64));
        writer.Write(intVal);
    }

    public void ReadState(NetworkEntity entity, BinaryReader reader)
    {
        _speed = reader.ReadSingle();
        _flag = reader.ReadBoolean();
        _state = reader.ReadString();
        _intParam = reader.ReadString();
        _intVal = reader.ReadInt32();
        _hasState = true;
    }

    public void ApplyNow(NetworkEntity entity)
    {
        if (!_hasState || _failed || Animator == null || entity.Dead) return;
        try
        {
            if (_profile != null)
                _profile.ApplyAnimation(Animator, _speed, _flag);
            else if (!string.IsNullOrEmpty(_intParam))
                Animator.SetInteger(_intParam, _intVal);

            if (!_stateReplayFailed && !string.IsNullOrEmpty(_state)
                && (_state != _appliedState || Animator.GetCurrentStateName(0) != _state))
            {
                try
                {
                    Animator.PlayState(_state, 0.1f, 0, false, null, 0f);
                    _appliedState = _state;
                }
                catch (Exception ex)
                {
                    _stateReplayFailed = true;
                    Plugin.Log.LogWarning($"[COOP ANIM] State replay failed for {entity.NetId}: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            _failed = true;
            Plugin.Log.LogWarning($"[COOP ANIM] Apply failed for {entity.NetId}: {ex.Message}");
        }
    }

    public void TickLocal(NetworkEntity entity, float dt) { }
    public void TickRemote(NetworkEntity entity, float dt) => ApplyNow(entity);
}
