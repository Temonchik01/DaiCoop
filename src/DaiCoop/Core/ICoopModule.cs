using DaiCoop.Networking;

namespace DaiCoop.Core;

internal interface ICoopModule
{
    void RegisterPackets(PacketRouter router);
    void OnTick(float dt);
    void OnLateTick(float dt);
    void OnSceneChanged(string oldScene, string newScene);
    void OnSessionReset();
}
