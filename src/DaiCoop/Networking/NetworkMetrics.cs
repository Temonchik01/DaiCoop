using System.IO;
using DaiCoop.Core;
using Steamworks;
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
        router.Register(CoopMessage.Ping, (sender, _, reader) =>
        {
            if (reader.BaseStream.Length - reader.BaseStream.Position >= sizeof(float))
            {
                float sentAt = reader.ReadSingle();
                _session.SendToPeer(sender, CoopMessage.Pong, false, w => w.Write(sentAt));
            }
        });

        router.Register(CoopMessage.Pong, (sender, _, reader) =>
        {
            if (reader.BaseStream.Length - reader.BaseStream.Position >= sizeof(float))
            {
                float sentAt = reader.ReadSingle();
                float ms = (Time.realtimeSinceStartup - sentAt) * 1000f;
                if (ms >= 0f && ms < 30000f)
                {
                    var peer = _session.GetPeer(sender);
                    if (peer != null)
                    {
                        peer.RttMilliseconds = ms;
                        peer.MaxRttMilliseconds = Mathf.Max(peer.MaxRttMilliseconds, ms);
                    }

                    // Aggregate RTT across active peers
                    float maxPeerRtt = ms;
                    for (int i = 0; i < _session.PeerList.Count; i++)
                    {
                        if (_session.PeerList[i].PeerReady)
                            maxPeerRtt = Mathf.Max(maxPeerRtt, _session.PeerList[i].RttMilliseconds);
                    }
                    _rttMilliseconds = maxPeerRtt;
                    _maxRttMilliseconds = Mathf.Max(_maxRttMilliseconds, maxPeerRtt);

                    if (Time.realtimeSinceStartup - _lastRttLogTime >= 10f)
                    {
                        _lastRttLogTime = Time.realtimeSinceStartup;
                        CoopLog.Info("NET", $"RTT={_rttMilliseconds:0}ms max={_maxRttMilliseconds:0}ms peers={_session.PeerList.Count} sent={CoopTransport.PacketsSent} recv={CoopTransport.PacketsReceived} drop={CoopTransport.DroppedPackets} fail={CoopTransport.SendFailures}");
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
        bool anyUnready = false;
        for (int i = 0; i < _session.PeerList.Count; i++)
        {
            if (!_session.PeerList[i].PeerReady) { anyUnready = true; break; }
        }

        if (_helloTimer >= (anyUnready ? 1f : 2f))
        {
            _helloTimer = 0f;
            float now = Time.realtimeSinceStartup;
            for (int i = 0; i < _session.PeerList.Count; i++)
            {
                var peer = _session.PeerList[i];
                if (peer.PeerReady)
                    _session.SendToPeer(peer, CoopMessage.Ping, false, w => w.Write(now));
                else
                    _session.SendToPeer(peer, CoopMessage.Hello, true);
            }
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
