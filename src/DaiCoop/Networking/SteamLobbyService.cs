using System;
using DaiCoop.Core;
using Steamworks;
using UnityEngine;

namespace DaiCoop.Networking;

internal sealed class SteamLobbyService
{
    private readonly CoopSession _session;
    private readonly Action _onPartnerJoined;
    private readonly Action<string> _onContinueSolo;

    private Callback<LobbyCreated_t> _lobbyCreatedCb;
    private Callback<LobbyMatchList_t> _lobbyListCb;
    private Callback<LobbyEnter_t> _lobbyEnterCb;
    private Callback<LobbyChatUpdate_t> _lobbyChatUpdateCb;

    public bool CallbacksInitialized { get; private set; }
    public bool SteamInitFailed { get; private set; }

    public SteamLobbyService(CoopSession session, Action onPartnerJoined, Action<string> onContinueSolo)
    {
        _session = session;
        _onPartnerJoined = onPartnerJoined;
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

    public void CreateLobby()
    {
        if (_session.HasLobby || _session.IsConnecting) return;
        _session.IsConnecting = true;
        _session.StatusText = "Створення лобі...";
        Plugin.Log.LogInfo("[COOP] Створення Steam Lobby...");
        SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypePublic, 2);
    }

    public void FindLobby()
    {
        if (_session.HasLobby || _session.IsConnecting) return;
        _session.IsConnecting = true;
        _session.StatusText = "Пошук відкритих лобі...";
        Plugin.Log.LogInfo("[COOP] Пошук лобі DaiCoop (Worldwide)...");
        SteamMatchmaking.AddRequestLobbyListDistanceFilter(ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide);
        SteamMatchmaking.AddRequestLobbyListStringFilter(CoopSession.LobbyFilterKey, CoopSession.LobbyFilterVal, ELobbyComparison.k_ELobbyComparisonEqual);
        SteamMatchmaking.AddRequestLobbyListResultCountFilter(10);
        SteamMatchmaking.RequestLobbyList();
    }

    public void JoinLobbyById(ulong lobbyRawId)
    {
        if (_session.HasLobby || _session.IsConnecting) return;
        _session.IsConnecting = true;
        _session.StatusText = $"Підключення до {lobbyRawId}...";
        Plugin.Log.LogInfo($"[COOP] Підключення до лобі з буфера: {lobbyRawId}...");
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
        if (_session.HasPartner && _session.HostSteamId == CSteamID.Nil
            && ulong.TryParse(SteamMatchmaking.GetLobbyData(_session.CurrentLobby, CoopSession.HostKey), out ulong hostId))
        {
            _session.HostSteamId = new CSteamID(hostId);
        }
    }

    public void CheckTimeout()
    {
        if (!_session.PeerReady || !_session.HasPartner) return;
        float timeout = _session.SessionScene != null && (!_session.LocalSceneLoaded || !_session.RemoteSceneLoaded) ? 60f : 20f;
        if (Time.realtimeSinceStartup - _session.LastPeerPacketTime > timeout)
        {
            Plugin.Log.LogWarning("[COOP P2P] Peer timed out; continuing solo");
            _onContinueSolo("Зв'язок втрачено");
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
        _session.StatusText = "Лобі створено (Хост)";
        Plugin.Log.LogInfo($"[COOP] Лобі створено! ID: {_session.CurrentLobby.m_SteamID}");
    }

    private void OnLobbyMatchList(LobbyMatchList_t callback)
    {
        if (_session.HasLobby) { _session.IsConnecting = false; return; }
        CSteamID lobbyId = SteamMatchmaking.GetLobbyByIndex(0);
        if (lobbyId.m_SteamID == 0)
        {
            _session.IsConnecting = false;
            _session.StatusText = "Лобі не знайдено (натисніть F1)";
            return;
        }
        _session.StatusText = $"Вхід у лобі {lobbyId.m_SteamID}...";
        SteamMatchmaking.JoinLobby(lobbyId);
    }

    private void OnLobbyEnter(LobbyEnter_t callback)
    {
        _session.IsConnecting = false;
        CSteamID entered = new CSteamID(callback.m_ulSteamIDLobby);
        if (entered.m_SteamID == 0) return;
        _session.CurrentLobby = entered;
        if (ulong.TryParse(SteamMatchmaking.GetLobbyData(_session.CurrentLobby, CoopSession.HostKey), out ulong hostId))
            _session.HostSteamId = new CSteamID(hostId);
        _session.StatusText = "У лобі";
        RefreshLobbyMembers();
    }

    private void OnLobbyChatUpdate(LobbyChatUpdate_t callback) => RefreshLobbyMembers();

    private void RefreshLobbyMembers()
    {
        if (!_session.HasLobby) return;
        int count = SteamMatchmaking.GetNumLobbyMembers(_session.CurrentLobby);
        CSteamID foundPartner = CSteamID.Nil;
        for (int i = 0; i < count; i++)
        {
            CSteamID member = SteamMatchmaking.GetLobbyMemberByIndex(_session.CurrentLobby, i);
            if (member != _session.MySteamId && member.m_SteamID != 0) { foundPartner = member; break; }
        }
        if (foundPartner != CSteamID.Nil && foundPartner != _session.PartnerSteamId)
        {
            _session.PartnerSteamId = foundPartner;
            _onPartnerJoined();
        }
        else if (foundPartner == CSteamID.Nil && _session.PartnerSteamId != CSteamID.Nil)
        {
            _onContinueSolo("Напарник вийшов");
        }
    }
}
