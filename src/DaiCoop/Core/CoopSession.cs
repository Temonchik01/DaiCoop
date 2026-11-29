using System;
using System.Collections.Generic;
using System.IO;
using DaiCoop.Networking;
using Daisen.Level;
using Steamworks;
using UnityEngine;

namespace DaiCoop.Core;

internal sealed class CoopSession
{
    public const string HostKey = "daicoop_host";
    public const string SceneKey = "daicoop_scene";
    public const string HostNameKey = "daicoop_host_name";
    public const string LobbyFilterKey = "daicoop_v24";
    public const string LobbyFilterVal = "active";
    public const int DefaultMaxPlayers = 4;

    public CSteamID CurrentLobby = CSteamID.Nil;
    public CSteamID MySteamId = CSteamID.Nil;
    public CSteamID HostSteamId = CSteamID.Nil;
    public int MaxLobbyPlayers = DefaultMaxPlayers;

    public readonly Dictionary<ulong, PeerState> Peers = new();
    private readonly List<PeerState> _peerList = new();
    public IReadOnlyList<PeerState> PeerList => _peerList;

    public string CurrentSceneName = "";
    public string SessionScene;
    public bool IsConnecting;
    public bool LocalSceneLoaded;
    public bool MatchAborted;
    public string StatusText = "Офлайн (F1 - Створити, F2 - Знайти)";

    public BloodstormManager BloodstormManager;

    public bool HasLobby => CurrentLobby != CSteamID.Nil;
    public bool HasPartner => CurrentLobby != CSteamID.Nil && _peerList.Count > 0;
    public bool IsHost => HostSteamId != CSteamID.Nil && HostSteamId == MySteamId;

    // Backwards-compatible convenience accessors (primary/first peer)
    public PeerState PrimaryPeer => _peerList.Count > 0 ? _peerList[0] : null;
    public CSteamID PartnerSteamId => PrimaryPeer != null ? PrimaryPeer.SteamId : CSteamID.Nil;
    public string PartnerName => PrimaryPeer != null ? PrimaryPeer.Name : "";

    public bool PeerReady
    {
        get
        {
            for (int i = 0; i < _peerList.Count; i++)
                if (_peerList[i].PeerReady) return true;
            return false;
        }
    }

    public bool RemoteSceneLoaded
    {
        get
        {
            if (_peerList.Count == 0) return false;
            if (IsHost)
            {
                for (int i = 0; i < _peerList.Count; i++)
                    if (!_peerList[i].SceneLoaded) return false;
                return true;
            }
            var host = GetHostPeer();
            return host != null && host.SceneLoaded;
        }
    }

    public PeerState GetPeer(CSteamID id) => Peers.TryGetValue(id.m_SteamID, out var p) ? p : null;

    public PeerState GetHostPeer()
    {
        if (HostSteamId == CSteamID.Nil) return PrimaryPeer;
        return Peers.TryGetValue(HostSteamId.m_SteamID, out var host) ? host : PrimaryPeer;
    }

    public PeerState AddOrGetPeer(CSteamID id, string name)
    {
        if (id == CSteamID.Nil || id == MySteamId) return null;
        if (Peers.TryGetValue(id.m_SteamID, out var existing))
        {
            if (!string.IsNullOrWhiteSpace(name)) existing.Name = name;
            return existing;
        }
        var peer = new PeerState(id, name);
        Peers[id.m_SteamID] = peer;
        _peerList.Add(peer);
        return peer;
    }

    public bool RemovePeer(CSteamID id, out PeerState removed)
    {
        if (Peers.TryGetValue(id.m_SteamID, out removed))
        {
            Peers.Remove(id.m_SteamID);
            _peerList.Remove(removed);
            return true;
        }
        return false;
    }

    public void ClearPeers()
    {
        for (int i = 0; i < _peerList.Count; i++)
        {
            _peerList[i].DestroyVisual();
            _peerList[i].DestroyTargetProxy();
        }
        Peers.Clear();
        _peerList.Clear();
    }

    // Broadcast to all connected peers in the lobby (serializes payload once)
    public bool SendPeer(CoopMessage type, bool reliable, Action<BinaryWriter> payload = null)
    {
        if (!HasPartner) return false;
        try
        {
            return CoopTransport.SendBatch(_peerList, CurrentLobby, type, reliable, payload);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[COOP P2P] Broadcast {type}: {ex.Message}");
            return false;
        }
    }

    public bool SendToHost(CoopMessage type, bool reliable, Action<BinaryWriter> payload = null)
    {
        if (IsHost) return false;
        var host = GetHostPeer();
        return host != null && SendToPeer(host, type, reliable, payload);
    }

    public bool SendToPeer(CSteamID targetId, CoopMessage type, bool reliable, Action<BinaryWriter> payload = null)
    {
        var peer = GetPeer(targetId);
        return peer != null && SendToPeer(peer, type, reliable, payload);
    }

    public bool SendToPeer(PeerState peer, CoopMessage type, bool reliable, Action<BinaryWriter> payload = null)
    {
        if (peer == null || !HasLobby) return false;
        try
        {
            return CoopTransport.Send(peer.SteamId, CurrentLobby, type, ++peer.SendSequence, reliable, payload);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[COOP P2P] Send {type} to {peer.SteamId.m_SteamID}: {ex.Message}");
            return false;
        }
    }

    public void Reset()
    {
        // Keep active P2P handshake (PeerReady, SendSequence, Visual, RTT) intact across scene/run resets.
        ResetRunStateOnly();
    }

    public void ResetRunStateOnly()
    {
        LocalSceneLoaded = false;
        SessionScene = null;
        BloodstormManager = null;
        for (int i = 0; i < _peerList.Count; i++)
        {
            var p = _peerList[i];
            p.SceneLoaded = false;
            p.Wave = 0;
            p.WaveClear = false;
            p.WaveAlive = 0;
            p.WavePending = 0;
            p.Dead = false;
            p.Health = -1;
            p.Essence = -1;
            p.DestroyTargetProxy();
        }
    }

    public static string HierarchyPath(Transform node)
    {
        var parts = new Stack<string>();
        for (var item = node; item != null; item = item.parent)
            parts.Push(item.name + "#" + item.GetSiblingIndex());
        return string.Join("/", parts);
    }
}
