using System;
using DaiCoop.Core;
using DaiCoop.Networking;
using DaiCoop.Sync;
using Daisen.DialogueSystem;
using Daisen.Services;
using Daisen.NPC;
using UnityEngine;

namespace DaiCoop.Hub;

// Coordinates BloodstormHUB: Maria NPC is registered as a standard NetworkEntity
// (automatically synced via TransformSyncAspect + HonamiAnimatorSyncAspect), while
// CarletComputerSync handles CarletMotherboard power & login state.
internal sealed class HubSyncModule : ICoopModule
{
    private const int MariaNetId = 9000;

    private readonly CoopSession _session;
    private readonly NetworkEntityRegistry _entities;
    private readonly CarletComputerSync _computers;
    private bool _mariaRegistered;
    private float _nextMariaSearchAt;

    public HubSyncModule(CoopSession session, NetworkEntityRegistry entities)
    {
        _session = session;
        _entities = entities;
        _computers = new CarletComputerSync(session);
    }

    public void OnPeerConnected() => _computers.MarkDirty();

    public bool CanUseHubComputer(BaseInteractDetect interactable) => _computers.CanUseHubComputer(interactable);

    public void RegisterPackets(PacketRouter router)
    {
        router.Register(CoopMessage.CarletState, (seq, r) => _computers.ApplyState(seq, r));
    }

    public void OnTick(float dt)
    {
        if (!_session.PeerReady || _session.CurrentSceneName != "BloodstormHUB") return;
        if (!_mariaRegistered && Time.realtimeSinceStartup >= _nextMariaSearchAt)
        {
            _nextMariaSearchAt = Time.realtimeSinceStartup + 1f;
            var maria = FindMaria();
            if (maria != null)
            {
                _entities.RegisterEntity(MariaNetId, maria.gameObject, "MariaNPC", 0, "BloodstormHUB", hostOwned: true);
                _mariaRegistered = true;
                Plugin.Log.LogInfo($"[COOP HUB] Registered Maria as universal NetworkEntity #{MariaNetId}");
            }
        }
        if (_session.IsHost) _computers.TickHost();
    }

    public void OnLateTick(float dt) { }
    public void OnSceneChanged(string oldScene, string newScene)
    {
        _mariaRegistered = false;
        _nextMariaSearchAt = 0f;
        _computers.Reset();
    }

    public void OnSessionReset()
    {
        _mariaRegistered = false;
        _nextMariaSearchAt = 0f;
        _computers.Reset();
    }

    private static Transform FindMaria()
    {
        foreach (var npc in UnityEngine.Object.FindObjectsOfType<DialogueNPC>())
            if (npc != null && MariaRoot(npc.transform) is Transform root) return root;
        foreach (var npc in UnityEngine.Object.FindObjectsOfType<NpcBase>())
            if (npc != null && MariaRoot(npc.transform) is Transform root) return root;
        return null;
    }

    private static Transform MariaRoot(Transform child)
    {
        for (int i = 0; child != null && i < 4; i++, child = child.parent)
            if (child.name.IndexOf("Maria", StringComparison.OrdinalIgnoreCase) >= 0
                || child.name.IndexOf("Мар", StringComparison.OrdinalIgnoreCase) >= 0)
                return child;
        return null;
    }
}
