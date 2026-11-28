using System.IO;
using DaiCoop.Core;
using UnityEngine;

namespace DaiCoop.Networking;

internal sealed class NetworkMetrics : ICoopModule
{
    private readonly CoopSession _session;
    private float _helloTimer;
    private float _lastRttLogTime;
    private float _rttMilliseconds;
    private float _maxRttMilliseconds;

    public float RttMilliseconds => _rttMilliseconds;
    public float MaxRttMilliseconds => _maxRttMilliseconds;

    public NetworkMetrics(CoopSession session)
    {
        _session = session;
    }

    public void RegisterPackets(PacketRouter router)
    {
        router.Register(CoopMessage.Ping, (_, reader) =>
        {
            if (reader.BaseStream.Length - reader.BaseStream.Position >= sizeof(float))
            {
                float sentAt = reader.ReadSingle();
                _session.SendPeer(CoopMessage.Pong, false, w => w.Write(sentAt));
            }
        });

        router.Register(CoopMessage.Pong, (_, reader) =>
        {
            if (reader.BaseStream.Length - reader.BaseStream.Position >= sizeof(float))
            {
                float sentAt = reader.ReadSingle();
                float ms = (Time.realtimeSinceStartup - sentAt) * 1000f;
                if (ms >= 0f && ms < 30000f)
                {
                    _rttMilliseconds = ms;
                    _maxRttMilliseconds = Mathf.Max(_maxRttMilliseconds, ms);
                    if (Time.realtimeSinceStartup - _lastRttLogTime >= 10f)
                    {
                        _lastRttLogTime = Time.realtimeSinceStartup;
                        CoopLog.Info("NET", $"RTT={_rttMilliseconds:0}ms max={_maxRttMilliseconds:0}ms sent={CoopTransport.PacketsSent} recv={CoopTransport.PacketsReceived} drop={CoopTransport.DroppedPackets} fail={CoopTransport.SendFailures}");
                        _maxRttMilliseconds = 0f;
                    }
                }
            }
        });
    }

    public void OnTick(float dt)
    {
        if (!_session.HasPartner) return;
        _helloTimer += Time.unscaledDeltaTime;
        if (_helloTimer >= (_session.PeerReady ? 2f : 1f))
        {
            _helloTimer = 0f;
            if (_session.PeerReady)
                _session.SendPeer(CoopMessage.Ping, false, w => w.Write(Time.realtimeSinceStartup));
            else
                _session.SendPeer(CoopMessage.Hello, true);
        }
    }

    public void OnLateTick(float dt) { }
    public void OnSceneChanged(string oldScene, string newScene) { }

    public void OnSessionReset()
    {
        _helloTimer = 0f;
        _lastRttLogTime = 0f;
        _rttMilliseconds = 0f;
        _maxRttMilliseconds = 0f;
    }
}
