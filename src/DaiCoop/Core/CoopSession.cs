using System;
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

    public CSteamID CurrentLobby = CSteamID.Nil;
    public CSteamID MySteamId = CSteamID.Nil;
    public CSteamID PartnerSteamId = CSteamID.Nil;
    public CSteamID HostSteamId = CSteamID.Nil;
    public string PartnerName = "";
    public string CurrentSceneName = "";
    public string SessionScene;
    public bool IsConnecting;
    public bool PeerReady;
    public bool LocalSceneLoaded;
    public bool RemoteSceneLoaded;
    public bool MatchAborted;
    public float LastPeerPacketTime;
    public string StatusText = "Офлайн (F1 - Створити, F2 - Знайти)";

    public BloodstormManager BloodstormManager;

    private uint _sendSequence;

    public bool HasLobby => CurrentLobby != CSteamID.Nil;
    public bool HasPartner => CurrentLobby != CSteamID.Nil && PartnerSteamId != CSteamID.Nil;
    public bool IsHost => HostSteamId != CSteamID.Nil && HostSteamId == MySteamId;

    public bool SendPeer(CoopMessage type, bool reliable, Action<BinaryWriter> payload = null)
    {
        if (!HasPartner) return false;
        try
        {
            return CoopTransport.Send(PartnerSteamId, CurrentLobby, type, ++_sendSequence, reliable, payload);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[COOP P2P] Send {type}: {ex.Message}");
            return false;
        }
    }

    public void Reset()
    {
        PeerReady = false;
        _sendSequence = 0;
        LastPeerPacketTime = Time.realtimeSinceStartup;
        LocalSceneLoaded = false;
        RemoteSceneLoaded = false;
        SessionScene = null;
        BloodstormManager = null;
    }

    public static string HierarchyPath(Transform node)
    {
        var parts = new System.Collections.Generic.Stack<string>();
        for (var item = node; item != null; item = item.parent)
            parts.Push(item.name + "#" + item.GetSiblingIndex());
        return string.Join("/", parts);
    }
}
