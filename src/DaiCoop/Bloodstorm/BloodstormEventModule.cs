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
    private string _lastMissingEventWarn;

    public BloodstormEventModule(CoopSession session)
    {
        _session = session;
    }

    public void RegisterPackets(PacketRouter router)
    {
        router.Register(CoopMessage.EventStart, (_, seq, r) =>
        {
            if (_session.IsHost || _session.SessionScene == null) return;
            string name = r.ReadString();
            if (seq <= _lastEventStateSeq || name.Length > 128) return;
            _pendingEventName = name;
            _pendingEventStop = false;
            _lastEventStateSeq = seq;
            _hasAuthoritativeEventState = true;
            _desiredEventName = name;
            _desiredEventWave = _session.BloodstormManager?.CurrentWave ?? 0;
            CoopLog.Info("EVENT", $"Guest received EventStart '{name}' (localWave={_desiredEventWave})");
        });

        router.Register(CoopMessage.EventStop, (_, seq, _) =>
        {
            if (_session.IsHost || _session.SessionScene == null || seq <= _lastEventStateSeq) return;
            _pendingEventStop = true;
            _pendingEventName = null;
            _lastEventStateSeq = seq;
            _hasAuthoritativeEventState = true;
            _desiredEventName = "";
            CoopLog.Info("EVENT", "Guest received EventStop");
        });

        router.Register(CoopMessage.EventState, (_, seq, r) =>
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
            string name = GetEventKey(manager._scheduledEvent);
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
            // Detect natural event completion on host even if StopCurrentEvent wasn't invoked
            string liveActive = GetEventKey(_eventManager._activeEvent);
            if (!string.IsNullOrEmpty(_hostEventName) && string.IsNullOrEmpty(liveActive))
            {
                CoopLog.Info("EVENT", $"Host active event '{_hostEventName}' ended naturally; broadcasting EventStop");
                _hostEventName = "";
                if (!_session.SendPeer(CoopMessage.EventStop, true))
                    _pendingHostEventStop = true;
            }
            else if (!string.IsNullOrEmpty(liveActive) && liveActive != _hostEventName)
            {
                _hostEventName = liveActive;
                CoopLog.Info("EVENT", $"Host detected active event '{liveActive}'; broadcasting EventStart");
                if (!_session.SendPeer(CoopMessage.EventStart, true, w => w.Write(liveActive)))
                    _pendingHostEventStart = liveActive;
            }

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
                int wave = _session.BloodstormManager?.CurrentWave ?? 0;
                _session.SendPeer(CoopMessage.EventState, false, w => { w.Write(_session.SessionScene); w.Write(wave); w.Write(liveActive); });
            }
            return;
        }

        // Guest reconciliation (allow +-1 wave drift during triggerLeadTime pre-wave activation)
        if (_hasAuthoritativeEventState && _pendingEventName == null && !_pendingEventStop)
        {
            string localActive = GetEventKey(_eventManager._activeEvent);
            int localWave = _session.BloodstormManager?.CurrentWave ?? 0;
            bool waveMatches = _desiredEventWave == 0 || Math.Abs(localWave - _desiredEventWave) <= 1;
            if (localActive != _desiredEventName && waveMatches)
            {
                if (string.IsNullOrEmpty(_desiredEventName))
                {
                    if (!string.IsNullOrEmpty(localActive))
                        _pendingEventStop = true;
                }
                else
                {
                    _pendingEventName = _desiredEventName;
                }
            }
        }

        if (!string.IsNullOrEmpty(_pendingEventName))
        {
            string localActive = GetEventKey(_eventManager._activeEvent);
            if (localActive == _pendingEventName)
            {
                _pendingEventName = null;
            }
            else
            {
                if (!string.IsNullOrEmpty(localActive))
                {
                    _allowEventStop = true;
                    try { _eventManager.StopCurrentEvent(); }
                    finally { _allowEventStop = false; }
                }

                var events = _eventManager.foundEvents;
                if (events == null || events.Count == 0)
                {
                    try { _eventManager.InitializeEvents(); }
                    catch { }
                    events = _eventManager.foundEvents;
                }

                BloodstormEvent match = null;
                if (events != null)
                {
                    for (int i = 0; i < events.Count; i++)
                    {
                        var ev = events[i];
                        if (ev == null) continue;
                        if (string.Equals(GetEventKey(ev), _pendingEventName, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(ev.gameObject?.name, _pendingEventName, StringComparison.OrdinalIgnoreCase))
                        {
                            match = ev;
                            break;
                        }
                    }
                }

                if (match != null)
                {
                    _eventManager._scheduledEvent = match;
                    _allowEventActivation = true;
                    try
                    {
                        _eventManager.ActivateScheduledEvent();
                        CoopLog.Info("EVENT", $"Guest activated event '{_pendingEventName}'");
                    }
                    catch (Exception ex)
                    {
                        CoopLog.Exception("EVENT", $"Guest ActivateScheduledEvent '{_pendingEventName}'", ex);
                    }
                    finally { _allowEventActivation = false; }
                    _pendingEventName = null;
                }
                else if (_lastMissingEventWarn != _pendingEventName)
                {
                    _lastMissingEventWarn = _pendingEventName;
                    CoopLog.Warn("EVENT", $"Guest could not find event '{_pendingEventName}' in foundEvents (count={events?.Count ?? 0})");
                }
            }
        }

        if (_pendingEventStop && _pendingEventName == null)
        {
            _pendingEventStop = false;
            string activeBefore = GetEventKey(_eventManager._activeEvent);
            if (!string.IsNullOrEmpty(activeBefore))
            {
                _allowEventStop = true;
                try
                {
                    _eventManager.StopCurrentEvent();
                    CoopLog.Info("EVENT", $"Guest stopped event '{activeBefore}'");
                }
                catch (Exception ex)
                {
                    CoopLog.Exception("EVENT", $"Guest StopCurrentEvent '{activeBefore}'", ex);
                }
                finally { _allowEventStop = false; }
            }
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
        _lastMissingEventWarn = null;
    }

    private static string GetEventKey(BloodstormEvent ev)
    {
        if (ev == null) return "";
        if (ev.EventData != null && !string.IsNullOrEmpty(ev.EventData.name))
            return ev.EventData.name;
        return ev.gameObject != null ? ev.gameObject.name : "";
    }
}
