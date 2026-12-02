namespace DaiCoop.Networking;

internal enum CoopMessage : byte
{
    Hello = 1,
    Ping = 2,
    Pong = 3,

    // Player
    PlayerTransform = 10,
    PlayerState = 11,
    PlayerDeath = 12,
    PlayerShot = 13,
    PlayerWeapon = 14,
    PlayerOverheat = 15,
    PlayerInspect = 16,
    PlayerRespawn = 17,

    // Scene & Modes
    ScenePrepare = 20,
    SceneAck = 21,
    SceneLoaded = 22,
    TrainingScene = 23,
    HostScene = 24,

    // Bloodstorm Waves & Events
    WaveStart = 30,
    WaveProgress = 31,
    EventStart = 32,
    EventStop = 33,
    EventState = 34,

    // Hub CarletOS (Maria uses universal Entity sync)
    CarletState = 40,

    // Universal NetworkEntity Sync
    EntityCandidates = 50,
    EntityBind = 51,
    EntitySpawn = 52,
    EntityDespawn = 53,
    EntitySnapshot = 54,
    EntityEvent = 55,
    EntityAuthority = 56,

    // Sandbox Builder & ToolPanel
    BlockSpawn = 60,
    BlockUpdate = 61,
    BlockDelete = 62,
    ToolPanelAction = 63
}
