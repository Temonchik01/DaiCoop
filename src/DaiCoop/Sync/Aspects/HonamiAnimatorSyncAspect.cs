using System.Collections.Generic;
using System.IO;
using DaiCoop.Core;
using DaiCoop.Enemies;
using Daisen.AI;
using HonamiAnimationSystem.Runtime.Core;
using UnityEngine;

namespace DaiCoop.Sync.Aspects;

// Universal HonamiAnimator sync: works for any enemy, HumanMannequin, or NPC (e.g. Maria)
// without writing dedicated per-component animation sync logic.
internal sealed class HonamiAnimatorSyncAspect : ISyncAspect
{
    private const int MaxLayers = 4;
    // Animators whose AI state is replicated reach the host's state through their own graph; give that time before a hard PlayState.
    private const float ReplicatedStateCorrectionGrace = 0.3f;
    private const float CorrectionGrace = 0.1f;
    private const float MaxLatencyCompensation = 0.3f;
    private const float SpeedSmoothing = 12f;

    public HonamiAnimator Animator { get; }
    private readonly IEnemyProfile _profile;
    private readonly HonamiNPCStaticAction _npcAction;
    private readonly bool _stateReplicated;
    private readonly Dictionary<int, int> _hashByIndex = new();

    // Cached values written once in HasDirtyState and consumed in WriteState (same tick, no double-read)
    private float _cachedSpeed;
    private int _cachedLayers;
    private readonly int[] _cachedHash = new int[MaxLayers];
    private readonly float[] _cachedProgress = new float[MaxLayers];
    private string _cachedIntParam = "";
    private int _cachedIntVal;

    // Received remote values
    private float _speed;
    private float _smoothedSpeed;
    private int _smoothFrame = -1;
    private int _layers;
    private readonly int[] _hostHash = new int[MaxLayers];
    private readonly float[] _hostProgress = new float[MaxLayers];
    private readonly float[] _mismatchSince = { -1f, -1f, -1f, -1f };
    private float _receivedAt;
    private string _intParam = "";
    private int _intVal;
    private bool _hasState;

    public SyncAspectMask Mask => SyncAspectMask.Animator;

    public HonamiAnimatorSyncAspect(HonamiAnimator animator, IEnemyProfile profile, HonamiNPCStaticAction npcAction, bool stateReplicated)
    {
        Animator = animator;
        _profile = profile;
        _npcAction = npcAction;
        _stateReplicated = stateReplicated;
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
        if (Animator == null || !Animator.isActiveAndEnabled) return false;

        _cachedSpeed = 0f;
        _cachedIntParam = "";
        _cachedIntVal = 0;

        _cachedLayers = Mathf.Min(Animator.LayerCount, MaxLayers);
        for (int layer = 0; layer < _cachedLayers; layer++)
        {
            _cachedHash[layer] = HashOfIndex(Animator.GetActiveStateIndex(layer));
            _cachedProgress[layer] = _cachedHash[layer] != 0 ? Animator.GetCurrentStateProgress(layer) : 0f;
        }

        if (_profile != null)
        {
            _profile.ReadAnimation(Animator, out _cachedSpeed);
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
        writer.Write(_cachedSpeed);
        writer.Write((byte)_cachedLayers);
        for (int layer = 0; layer < _cachedLayers; layer++)
        {
            writer.Write(_cachedHash[layer]);
            writer.Write(_cachedProgress[layer]);
        }
        writer.Write(_cachedIntParam.Length <= 64 ? _cachedIntParam : _cachedIntParam.Substring(0, 64));
        writer.Write(_cachedIntVal);
    }

    public void ReadState(NetworkEntity entity, BinaryReader reader)
    {
        _speed = reader.ReadSingle();
        int layers = reader.ReadByte();
        _layers = Mathf.Min(layers, MaxLayers);
        for (int layer = 0; layer < layers; layer++)
        {
            int hash = reader.ReadInt32();
            float progress = reader.ReadSingle();
            if (layer >= MaxLayers) continue;
            if (hash != _hostHash[layer]) _mismatchSince[layer] = -1f;
            _hostHash[layer] = hash;
            _hostProgress[layer] = progress;
        }
        _intParam = reader.ReadString();
        _intVal = reader.ReadInt32();
        _receivedAt = Time.time;
        if (!_hasState) _smoothedSpeed = _speed;
        _hasState = true;
    }

    public static void SkipState(BinaryReader reader)
    {
        reader.ReadSingle();
        int layers = reader.ReadByte();
        for (int layer = 0; layer < layers; layer++) { reader.ReadInt32(); reader.ReadSingle(); }
        reader.ReadString();
        reader.ReadInt32();
    }

    public void ApplyNow(NetworkEntity entity)
    {
        if (!_hasState || Animator == null || entity.Dead) return;
        if (!Animator.isActiveAndEnabled) return;

        // ApplyNow runs from both TickRemote and the animation LateUpdate patch; smooth once per frame.
        if (_smoothFrame != Time.frameCount)
        {
            _smoothFrame = Time.frameCount;
            _smoothedSpeed = Mathf.Lerp(_smoothedSpeed, _speed, 1f - Mathf.Exp(-SpeedSmoothing * Time.deltaTime));
        }

        if (_profile != null)
            _profile.ApplyAnimation(Animator, _smoothedSpeed);
        else if (!string.IsNullOrEmpty(_intParam))
            Animator.SetInteger(_intParam, _intVal);

        int layers = Mathf.Min(_layers, Animator.LayerCount);
        for (int layer = 0; layer < layers; layer++)
            CorrectLayer(layer);
    }

    private void CorrectLayer(int layer)
    {
        int hostHash = _hostHash[layer];
        if (hostHash == 0 || HashOfIndex(Animator.GetActiveStateIndex(layer)) == hostHash)
        {
            _mismatchSince[layer] = -1f;
            return;
        }

        float now = Time.time;
        if (_mismatchSince[layer] < 0f) _mismatchSince[layer] = now;
        if (now - _mismatchSince[layer] < (_stateReplicated ? ReplicatedStateCorrectionGrace : CorrectionGrace)) return;
        _mismatchSince[layer] = now;

        if (!Animator.TryResolveState(hostHash, out int index)) return;
        float duration = Animator.GetStateDurationAt(index);
        float startTime = 0f;
        if (duration > 0f)
        {
            startTime = _hostProgress[layer] * duration + Mathf.Min(now - _receivedAt + HalfRttSeconds(), MaxLatencyCompensation);
            var state = Animator.GetStateAt(index);
            if (state != null && !state.loop) startTime = Mathf.Min(startTime, duration);
        }
        Animator.PlayState(hostHash, 0.1f, layer, false, null, startTime);
    }

    private int HashOfIndex(int index)
    {
        if (index < 0) return 0;
        if (_hashByIndex.TryGetValue(index, out int hash)) return hash;
        var state = Animator.GetStateAt(index);
        if (state == null) return 0;
        hash = HonamiAnimator.StringToHash(state.stateName);
        _hashByIndex[index] = hash;
        return hash;
    }

    private static float HalfRttSeconds()
    {
        var manager = CoopManager.Instance;
        return manager != null && manager.Metrics != null ? manager.Metrics.RttMilliseconds * 0.0005f : 0f;
    }

    public void TickLocal(NetworkEntity entity, float dt) { }
    public void TickRemote(NetworkEntity entity, float dt) => ApplyNow(entity);
}
