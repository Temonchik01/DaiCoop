using System;
using System.Collections.Generic;
using DaiCoop.Core;
using Steamworks;
using UnityEngine;

namespace DaiCoop.Networking;

internal readonly struct LobbyBrowserEntry
{
    public readonly ulong LobbyId;
    public readonly string HostName;
    public readonly int MemberCount;
    public readonly int MaxMembers;

    public LobbyBrowserEntry(ulong lobbyId, string hostName, int memberCount, int maxMembers)
    {
        LobbyId = lobbyId;
        HostName = hostName;
        MemberCount = memberCount;
        MaxMembers = maxMembers;
    }
}

internal sealed class SteamLobbyService
{
    private readonly CoopSession _session;
    private readonly Action<PeerState> _onPeerJoined;
    private readonly Action<PeerState, string> _onPeerLeft;
    private readonly Action<string> _onContinueSolo;

    private Callback<LobbyCreated_t> _lobbyCreatedCb;
    private Callback<LobbyMatchList_t> _lobbyListCb;
    private Callback<LobbyEnter_t> _lobbyEnterCb;
    private Callback<LobbyChatUpdate_t> _lobbyChatUpdateCb;

    private const int MaxLobbySearchResults = 20;

    private readonly List<LobbyBrowserEntry> _foundLobbies = new();
    private bool _autoJoinFirstFound;

    public bool CallbacksInitialized { get; private set; }
    public bool SteamInitFailed { get; private set; }
    public bool IsRefreshingList { get; private set; }
    public int LobbyListVersion { get; private set; }
    public IReadOnlyList<LobbyBrowserEntry> FoundLobbies => _foundLobbies;

    public SteamLobbyService(
        CoopSession session,
        Action<PeerState> onPeerJoined,
        Action<PeerState, string> onPeerLeft,
        Action<string> onContinueSolo)
    {
        _session = session;
        _onPeerJoined = onPeerJoined;
        _onPeerLeft = onPeerLeft;
        _onContinueSolo = onContinueSolo;
    }

    public bool EnsureInitialized()
    {
        if (SteamInitFailed || !SteamManager.Initialized) return false;
        if (!CallbacksInitialized)
        {
            try
            {
                _lobbyCreatedCb = Callback<LobbyCreated_t>.Create((Action<LobbyCreated_t>)OnLobbyCreated);
                _lobbyListCb = Callback<LobbyMatchList_t>.Create((Action<LobbyMatchList_t>)OnLobbyMatchList);
                _lobbyEnterCb = Callback<LobbyEnter_t>.Create((Action<LobbyEnter_t>)OnLobbyEnter);
                _lobbyChatUpdateCb = Callback<LobbyChatUpdate_t>.Create((Action<LobbyChatUpdate_t>)OnLobbyChatUpdate);
                CallbacksInitialized = true;
                _session.MySteamId = SteamUser.GetSteamID();
                Plugin.Log.LogInfo($"Steamworks готовий! Ваш SteamID: {_session.MySteamId}");
            }
            catch (Exception ex)
            {
                SteamInitFailed = true;
                Plugin.Log.LogError($"[COOP] Помилка ініціалізації Steam колбеків: {ex}");
                return false;
            }
        }
        return true;
    }

    public void CreateLobby(ELobbyType lobbyType = ELobbyType.k_ELobbyTypePublic, int maxPlayers = CoopSession.DefaultMaxPlayers)
    {
        if (_session.HasLobby || _session.IsConnecting) return;
        int clampedMax = Math.Clamp(maxPlayers, 2, 8);
        _session.MaxLobbyPlayers = clampedMax;
        _session.IsConnecting = true;
        _session.StatusText = "Створення лобі...";
        Plugin.Log.LogInfo($"[COOP] Створення Steam Lobby ({lobbyType}, max={clampedMax})...");
        SteamMatchmaking.CreateLobby(lobbyType, clampedMax);
    }

    public void FindLobby()
    {
        if (_session.HasLobby || _session.IsConnecting) return;
        _session.IsConnecting = true;
        _autoJoinFirstFound = true;
        IsRefreshingList = true;
        _session.StatusText = "Пошук відкритих лобі...";
        Plugin.Log.LogInfo("[COOP] Пошук лобі DaiCoop (Worldwide)...");
        RequestLobbyListInternal();
    }

    public void RefreshLobbyList()
    {
        if (_session.HasLobby || _session.IsConnecting || IsRefreshingList) return;
        _autoJoinFirstFound = false;
        IsRefreshingList = true;
        _foundLobbies.Clear();
        LobbyListVersion++;
        _session.StatusText = "Оновлення списку лобі...";
        RequestLobbyListInternal();
    }

    private static void RequestLobbyListInternal()
    {
        SteamMatchmaking.AddRequestLobbyListDistanceFilter(ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide);
        SteamMatchmaking.AddRequestLobbyListStringFilter(CoopSession.LobbyFilterKey, CoopSession.LobbyFilterVal, ELobbyComparison.k_ELobbyComparisonEqual);
        SteamMatchmaking.AddRequestLobbyListResultCountFilter(MaxLobbySearchResults);
        SteamMatchmaking.RequestLobbyList();
    }

    public void JoinLobbyById(ulong lobbyRawId)
    {
        if (_session.HasLobby || _session.IsConnecting) return;
        _session.IsConnecting = true;
        _session.StatusText = $"Підключення до {lobbyRawId}...";
        Plugin.Log.LogInfo($"[COOP] Підключення до лобі: {lobbyRawId}...");
        SteamMatchmaking.JoinLobby(new CSteamID(lobbyRawId));
    }

    public void UpdateHostScene(string scene)
    {
        if (!_session.HasLobby || !_session.IsHost) return;
        if (string.IsNullOrWhiteSpace(scene) || scene == "SceneLoader" || scene == "InitByStart"
            || scene == "Disclaimer" || scene == "SplashScreen") return;
        SteamMatchmaking.SetLobbyData(_session.CurrentLobby, CoopSession.SceneKey, scene);
    }

    public void RefreshHostId()
    {
        if (_session.HasLobby && _session.HostSteamId == CSteamID.Nil
            && ulong.TryParse(SteamMatchmaking.GetLobbyData(_session.CurrentLobby, CoopSession.HostKey), out ulong hostId))
        {
            _session.HostSteamId = new CSteamID(hostId);
        }
    }

    public void CheckTimeout()
    {
        if (!_session.HasPartner) return;
        float now = Time.realtimeSinceStartup;
        List<PeerState> timedOut = null;

        for (int i = 0; i < _session.PeerList.Count; i++)
        {
            var peer = _session.PeerList[i];
            if (!peer.PeerReady) continue;
            float timeout = _session.SessionScene != null && (!_session.LocalSceneLoaded || !peer.SceneLoaded) ? 60f : 20f;
            if (now - peer.LastPacketTime > timeout)
            {
                timedOut ??= new List<PeerState>();
                timedOut.Add(peer);
            }
        }

        if (timedOut == null) return;
        for (int i = 0; i < timedOut.Count; i++)
        {
            var peer = timedOut[i];
            CoopLog.Warn("NET", $"Peer {peer.Name} ({peer.SteamId.m_SteamID}) timed out");
            bool wasHost = !_session.IsHost && peer.SteamId == _session.HostSteamId;
            if (_session.RemovePeer(peer.SteamId, out _))
                _onPeerLeft(peer, "Зв'язок втрачено");

            if (wasHost)
            {
                _onContinueSolo("Зв'язок з хостом втрачено");
                return;
            }
        }
    }

    private void OnLobbyCreated(LobbyCreated_t callback)
    {
        _session.IsConnecting = false;
        _session.CurrentLobby = new CSteamID(callback.m_ulSteamIDLobby);
        if (_session.CurrentLobby.m_SteamID == 0)
        {
            _session.StatusText = "Помилка створення лобі";
            return;
        }
        SteamMatchmaking.SetLobbyData(_session.CurrentLobby, CoopSession.LobbyFilterKey, CoopSession.LobbyFilterVal);
        _session.HostSteamId = _session.MySteamId;
        SteamMatchmaking.SetLobbyData(_session.CurrentLobby, CoopSession.HostKey, _session.HostSteamId.m_SteamID.ToString());
        UpdateHostScene(_session.CurrentSceneName);
        string myName = SteamFriends.GetPersonaName();
        if (!string.IsNullOrWhiteSpace(myName))
            SteamMatchmaking.SetLobbyData(_session.CurrentLobby, CoopSession.HostNameKey, myName);
        int limit = SteamMatchmaking.GetLobbyMemberLimit(_session.CurrentLobby);
        if (limit > 0) _session.MaxLobbyPlayers = limit;
        _session.StatusText = $"Лобі створено (1/{_session.MaxLobbyPlayers})";
        Plugin.Log.LogInfo($"[COOP] Лобі створено! ID: {_session.CurrentLobby.m_SteamID} (max={_session.MaxLobbyPlayers})");
    }

    private void OnLobbyMatchList(LobbyMatchList_t callback)
    {
        IsRefreshingList = false;
        _foundLobbies.Clear();

        for (int i = 0; i < MaxLobbySearchResults; i++)
        {
            CSteamID id = SteamMatchmaking.GetLobbyByIndex(i);
            if (id.m_SteamID == 0) break;
            string hostName = SteamMatchmaking.GetLobbyData(id, CoopSession.HostNameKey);
            if (string.IsNullOrWhiteSpace(hostName)) hostName = $"Лобі #{id.m_SteamID % 10000}";
            int members = SteamMatchmaking.GetNumLobbyMembers(id);
            int maxMembers = SteamMatchmaking.GetLobbyMemberLimit(id);
            if (maxMembers <= 0) maxMembers = CoopSession.DefaultMaxPlayers;
            _foundLobbies.Add(new LobbyBrowserEntry(id.m_SteamID, hostName, members, maxMembers));
        }
        LobbyListVersion++;
        Plugin.Log.LogInfo($"[COOP] Знайдено відкритих лобі: {_foundLobbies.Count} (raw={callback.m_nLobbiesMatching})");

        if (_session.HasLobby) { _session.IsConnecting = false; _autoJoinFirstFound = false; return; }

        if (_autoJoinFirstFound)
        {
            _autoJoinFirstFound = false;
            ulong targetId = 0;
            for (int i = 0; i < _foundLobbies.Count; i++)
            {
                if (_foundLobbies[i].MemberCount < _foundLobbies[i].MaxMembers)
                {
                    targetId = _foundLobbies[i].LobbyId;
                    break;
                }
            }
            if (targetId == 0)
            {
                _session.IsConnecting = false;
                _session.StatusText = "Вільних лобі не знайдено";
                return;
            }
            _session.StatusText = $"Вхід у лобі {targetId}...";
            SteamMatchmaking.JoinLobby(new CSteamID(targetId));
            return;
        }

        _session.StatusText = _foundLobbies.Count > 0
            ? $"Знайдено лобі: {_foundLobbies.Count}"
            : "Відкритих лобі не знайдено";
    }

    private void OnLobbyEnter(LobbyEnter_t callback)
    {
        _session.IsConnecting = false;
        CSteamID entered = new CSteamID(callback.m_ulSteamIDLobby);
        if (entered.m_SteamID == 0) return;
        _session.CurrentLobby = entered;
        if (ulong.TryParse(SteamMatchmaking.GetLobbyData(_session.CurrentLobby, CoopSession.HostKey), out ulong hostId))
            _session.HostSteamId = new CSteamID(hostId);
        int limit = SteamMatchmaking.GetLobbyMemberLimit(_session.CurrentLobby);
        if (limit > 0) _session.MaxLobbyPlayers = limit;
        _session.StatusText = "У лобі";
        RefreshLobbyMembers();
    }

    private void OnLobbyChatUpdate(LobbyChatUpdate_t callback) => RefreshLobbyMembers();

    private void RefreshLobbyMembers()
    {
        if (!_session.HasLobby) return;
        int count = SteamMatchmaking.GetNumLobbyMembers(_session.CurrentLobby);
        var currentRemoteIds = new HashSet<ulong>();

        for (int i = 0; i < count; i++)
        {
            CSteamID member = SteamMatchmaking.GetLobbyMemberByIndex(_session.CurrentLobby, i);
            if (member == _session.MySteamId || member.m_SteamID == 0) continue;
            currentRemoteIds.Add(member.m_SteamID);

            if (!_session.Peers.ContainsKey(member.m_SteamID))
            {
                string name = SteamFriends.GetFriendPersonaName(member);
                var peer = _session.AddOrGetPeer(member, name);
                if (peer != null)
                    _onPeerJoined(peer);
            }
        }

        // Detect departed members
        List<CSteamID> departed = null;
        for (int i = 0; i < _session.PeerList.Count; i++)
        {
            var id = _session.PeerList[i].SteamId;
            if (!currentRemoteIds.Contains(id.m_SteamID))
            {
                departed ??= new List<CSteamID>();
                departed.Add(id);
            }
        }

        if (departed != null)
        {
            bool hostLeft = false;
            for (int i = 0; i < departed.Count; i++)
            {
                var id = departed[i];
                if (!_session.IsHost && id == _session.HostSteamId)
                    hostLeft = true;
                if (_session.RemovePeer(id, out var removed))
                    _onPeerLeft(removed, "Напарник вийшов");
            }

            if (hostLeft)
                _onContinueSolo("Хост покинув лобі");
            else if (!_session.HasPartner && _session.SessionScene != null)
                _onContinueSolo("Усі напарники вийшли");
        }
    }
}
