using DaiCoop.Visuals;
using Steamworks;
using UnityEngine;

namespace DaiCoop.Core;

internal sealed class PeerState
{
    public CSteamID SteamId { get; }
    public string Name { get; set; }
    public bool PeerReady { get; set; }
    public float LastPacketTime { get; set; }
    public uint SendSequence;

    // Network metrics
    public float RttMilliseconds { get; set; }
    public float MaxRttMilliseconds { get; set; }

    // Scene & wave sync
    public bool SceneLoaded { get; set; }
    public int Wave { get; set; }
    public bool WaveClear { get; set; }
    public int WaveAlive { get; set; }
    public int WavePending { get; set; }

    // Player visual & vitals sync
    public RemotePlayerVisual Visual { get; set; }
    public Vector3 Position { get; set; }
    public Vector3 Velocity { get; set; }
    public float PositionTime { get; set; }
    public bool HasPosition { get; set; }
    public uint LastTransformSeq { get; set; }
    public string Weapon { get; set; } = string.Empty;

    public int Health { get; set; } = -1;
    public int MaxHealth { get; set; } = 100;
    public int CriticalHealth { get; set; } = 30;
    public int Essence { get; set; } = -1;
    public int MaxEssence { get; set; } = 100;
    public bool Dead { get; set; }

    // State-change log trackers
    public bool StateInit { get; set; }
    public bool PrevSit { get; set; }
    public bool PrevRun { get; set; }
    public bool PrevGrounded { get; set; } = true;
    public bool PrevAim { get; set; }
    public bool PrevFlashlight { get; set; }
    public int PrevHp { get; set; } = -1;

    // Host AI target proxy
    public GameObject TargetProxy { get; set; }
    public CharacterController TargetBody { get; set; }

    public PeerState(CSteamID steamId, string name)
    {
        SteamId = steamId;
        Name = string.IsNullOrWhiteSpace(name) ? steamId.m_SteamID.ToString() : name;
        LastPacketTime = Time.realtimeSinceStartup;
    }

    public void ResetSessionState()
    {
        PeerReady = false;
        SendSequence = 0;
        LastPacketTime = Time.realtimeSinceStartup;
        RttMilliseconds = 0f;
        MaxRttMilliseconds = 0f;
        SceneLoaded = false;
        Wave = 0;
        WaveClear = false;
        WaveAlive = 0;
        WavePending = 0;
        HasPosition = false;
        Velocity = Vector3.zero;
        LastTransformSeq = 0;
        Weapon = string.Empty;
        Health = -1;
        MaxHealth = 100;
        CriticalHealth = 30;
        Essence = -1;
        MaxEssence = 100;
        Dead = false;
        StateInit = false;
        PrevHp = -1;
        DestroyTargetProxy();
    }

    public void DestroyVisual()
    {
        Visual?.Destroy();
        Visual = null;
    }

    public void DestroyTargetProxy()
    {
        if (TargetProxy != null) UnityEngine.Object.Destroy(TargetProxy);
        TargetProxy = null;
        TargetBody = null;
    }
}
