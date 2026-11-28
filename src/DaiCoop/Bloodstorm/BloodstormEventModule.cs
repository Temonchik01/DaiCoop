using System;
using System.IO;
using DaiCoop.Core;
using DaiCoop.Networking;
using Daisen.Level;
using UnityEngine;

namespace DaiCoop.Bloodstorm;

internal sealed class BloodstormEventModule : ICoopModule
{
    private readonly CoopSession _session;

    private BloodstormEventManager _eventManager;
    private float _eventStateTimer;
    private string _hostEventName = "";
    private string _desiredEventName = "";
    private int _desiredEventWave;
    private bool _hasAuthoritativeEventState;
    private uint _lastEventStateSeq;
    private bool _allowEventActivation;
    private bool _allowEventStop;
    private string _pendingEventName;
    private bool _pendingEventStop;
    private string _pendingHostEventStart;
    private bool _pendingHostEventStop;
    private float _eventRetryTimer;

    public BloodstormEventModule(CoopSession session)
    {
        _session = session;
    }

    public void RegisterPackets(PacketRouter router)
    {
        router.Register(CoopMessage.EventStart, (seq, r) =>
        {
            if (_session.IsHost || _session.SessionScene == null) return;
            string name = r.ReadString();
            if (seq <= _lastEventStateSeq || name.Length > 128) return;
            _pendingEventName = name;
            _lastEventStateSeq = seq;
            _hasAuthoritativeEventState = true;
            _desiredEventName = name;
            _desiredEventWave = _session.BloodstormManager?.CurrentWave ?? 0;
        });

        router.Register(CoopMessage.EventStop, (seq, _) =>
        {
            if (_session.IsHost || _session.SessionScene == null || seq <= _lastEventStateSeq) return;
            _pendingEventStop = true;
            _lastEventStateSeq = seq;
            _hasAuthoritativeEventState = true;
            _desiredEventName = "";
        });

        router.Register(CoopMessage.EventState, (seq, r) =>
        {
            if (_session.IsHost || _session.SessionScene == null || r.ReadString() != _session.SessionScene || seq <= _lastEventStateSeq) return;
            int wave = r.ReadInt32();
            string active = r.ReadString();
            if (wave < 0 || wave > 100000 || active.Length > 128) return;
            _lastEventStateSeq = seq;
            _hasAuthoritativeEventState = true;
            _desiredEventWave = wave;
            _desiredEventName = active;
        });
    }

    public bool MayActivateEvent(BloodstormEventManager manager)
    {
        if (_session.SessionScene == null || _session.CurrentSceneName != _session.SessionScene) return true;
        _eventManager = manager;
        if (_session.IsHost)
        {
            string name = manager._scheduledEvent?.EventData?.name ?? "";
            _hostEventName = name;
            CoopLog.Info("EVENT", $"Host activating event '{name}'");
            if (!string.IsNullOrEmpty(name) && !_session.SendPeer(CoopMessage.EventStart, true, w => w.Write(name)))
                _pendingHostEventStart = name;
            return true;
        }
        return _allowEventActivation;
    }

    public bool MayStopEvent(BloodstormEventManager manager)
    {
        if (_session.SessionScene == null || _session.CurrentSceneName != _session.SessionScene || !manager.gameObject.activeInHierarchy) return true;
        _eventManager = manager;
        if (_session.IsHost)
        {
            CoopLog.Info("EVENT", $"Host stopping event '{_hostEventName}'");
            _hostEventName = "";
            if (!_session.SendPeer(CoopMessage.EventStop, true)) _pendingHostEventStop = true;
            return true;
        }
        return _allowEventStop;
    }

    public void OnTick(float dt)
    {
        if (!_session.LocalSceneLoaded || _session.SessionScene == null || _session.CurrentSceneName != _session.SessionScene) return;
        if (_eventManager == null) _eventManager = UnityEngine.Object.FindObjectOfType<BloodstormEventManager>();
        if (_eventManager == null) return;

        if (_session.IsHost)
        {
            if (_pendingHostEventStart != null || _pendingHostEventStop)
            {
                _eventRetryTimer += Time.unscaledDeltaTime;
                if (_eventRetryTimer >= 0.5f)
                {
                    _eventRetryTimer = 0f;
                    if (_pendingHostEventStart != null && _session.SendPeer(CoopMessage.EventStart, true, w => w.Write(_pendingHostEventStart)))
                        _pendingHostEventStart = null;
                    if (_pendingHostEventStop && _session.SendPeer(CoopMessage.EventStop, true))
                        _pendingHostEventStop = false;
                }
            }
            _eventStateTimer += Time.unscaledDeltaTime;
            if (_eventStateTimer >= 1f)
            {
                _eventStateTimer = 0f;
                string active = _eventManager._activeEvent?.EventData?.name ?? _hostEventName;
                int wave = _session.BloodstormManager?.CurrentWave ?? 0;
                _session.SendPeer(CoopMessage.EventState, false, w => { w.Write(_session.SessionScene); w.Write(wave); w.Write(active); });
            }
            return;
        }

        if (_hasAuthoritativeEventState && _pendingEventName == null && !_pendingEventStop)
        {
            string localActive = _eventManager._activeEvent?.EventData?.name ?? "";
            int localWave = _session.BloodstormManager?.CurrentWave ?? 0;
            if (localActive != _desiredEventName && (_desiredEventWave == 0 || localWave == _desiredEventWave))
            {
                if (string.IsNullOrEmpty(_desiredEventName)) _pendingEventStop = true;
                else _pendingEventName = _desiredEventName;
            }
        }

        if (!string.IsNullOrEmpty(_pendingEventName))
        {
            var events = _eventManager.foundEvents;
            if (events != null)
            {
                for (int i = 0; i < events.Count; i++)
                {
                    if (events[i]?.EventData?.name == _pendingEventName)
                    {
                        _eventManager._scheduledEvent = events[i];
                        _allowEventActivation = true;
                        try { _eventManager.ActivateScheduledEvent(); }
                        finally { _allowEventActivation = false; }
                        _pendingEventName = null;
                        break;
                    }
                }
            }
        }
        if (_pendingEventStop && _pendingEventName == null)
        {
            _pendingEventStop = false;
            _allowEventStop = true;
            try { _eventManager.StopCurrentEvent(); }
            finally { _allowEventStop = false; }
        }
    }

    public void OnLateTick(float dt) { }
    public void OnSceneChanged(string oldScene, string newScene) { _eventManager = null; }

    public void OnSessionReset()
    {
        _eventManager = null;
        _eventStateTimer = 0f;
        _hostEventName = "";
        _desiredEventName = "";
        _desiredEventWave = 0;
        _hasAuthoritativeEventState = false;
        _lastEventStateSeq = 0;
        _allowEventActivation = false;
        _allowEventStop = false;
        _pendingEventName = null;
        _pendingEventStop = false;
        _pendingHostEventStart = null;
        _pendingHostEventStop = false;
        _eventRetryTimer = 0f;
    }
}
