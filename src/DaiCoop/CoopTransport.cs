using System;
using System.IO;
using System.Runtime.InteropServices;
using Steamworks;

namespace DaiCoop;

internal enum CoopMessage : byte
{
    Hello = 1,
    Transform = 2,
    Shot = 3,
    ScenePrepare = 4,
    SceneAck = 5,
    SceneLoaded = 6,
    WaveStart = 7,
    Ping = 9,
    PlayerState = 10,
    WaveProgress = 11,
    EventStart = 12,
    EventStop = 13,
    PlayerDeath = 14,
    EventState = 15,
    EnemyCandidates = 16,
    EnemyBind = 17,
    EnemyState = 18,
    EnemyProjectile = 19,
    EnemyHit = 20,
    EnemyPlayerDamage = 21,
    Pong = 22,
    EnemyProjectileSpawn = 23,
    TrainingScene = 24,
    HubState = 25,
    SandboxSpawn = 26,
    SandboxObjectState = 27
}

// Steam's legacy P2P entry points are present in the game's steam_api64.dll,
// while its generated IL2CPP Steamworks assembly omits the managed wrappers.
internal static class CoopTransport
{
    private const uint Magic = 0x44414943; // DAIC
    internal const byte Version = 23;
    private const int Channel = 7;
    private const int MaxPacketSize = 2048;
    private static readonly byte[] ReceiveBuffer = new byte[MaxPacketSize];
    private static IntPtr _networking;

    [DllImport("steam_api64", EntryPoint = "SteamAPI_SteamNetworking_v006", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr GetNetworking();

    [DllImport("steam_api64", EntryPoint = "SteamAPI_ISteamNetworking_SendP2PPacket", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SendNative(IntPtr networking, ulong peer, byte[] data, uint size, int sendType, int channel);

    [DllImport("steam_api64", EntryPoint = "SteamAPI_ISteamNetworking_IsP2PPacketAvailable", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool IsAvailableNative(IntPtr networking, out uint size, int channel);

    [DllImport("steam_api64", EntryPoint = "SteamAPI_ISteamNetworking_ReadP2PPacket", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool ReadNative(IntPtr networking, byte[] data, uint capacity, out uint size, out ulong sender, int channel);

    [DllImport("steam_api64", EntryPoint = "SteamAPI_ISteamNetworking_CloseP2PSessionWithUser", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool CloseNative(IntPtr networking, ulong peer);

    private static IntPtr Networking => _networking != IntPtr.Zero ? _networking : _networking = GetNetworking();

    internal static bool Send(CSteamID peer, CSteamID lobby, CoopMessage type, uint sequence, bool reliable, Action<BinaryWriter> payload = null)
    {
        if (peer == CSteamID.Nil || lobby == CSteamID.Nil) return false;
        using var stream = new MemoryStream(128);
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
        {
            writer.Write(Magic);
            writer.Write(Version);
            writer.Write(lobby.m_SteamID);
            writer.Write((byte)type);
            writer.Write(sequence);
            payload?.Invoke(writer);
        }
        byte[] bytes = stream.ToArray();
        if (bytes.Length > MaxPacketSize) return false;
        // 0 = unreliable, 2 = reliable in EP2PSend.
        return SendNative(Networking, peer.m_SteamID, bytes, (uint)bytes.Length, reliable ? 2 : 0, Channel);
    }

    internal static bool TryRead(CSteamID expectedPeer, CSteamID lobby, out CoopMessage type, out uint sequence, out BinaryReader payload)
    {
        type = default;
        sequence = 0;
        payload = null;
        if (Networking == IntPtr.Zero || !IsAvailableNative(Networking, out uint size, Channel)) return false;
        if (size > MaxPacketSize || size < 18)
        {
            // Do not leave an oversized packet at the head of this channel forever.
            if (size < 18)
                ReadNative(Networking, ReceiveBuffer, (uint)ReceiveBuffer.Length, out _, out _, Channel);
            else if (size < 65536)
                ReadNative(Networking, new byte[size], size, out _, out _, Channel);
            return false;
        }
        if (!ReadNative(Networking, ReceiveBuffer, (uint)ReceiveBuffer.Length, out uint read, out ulong sender, Channel)) return false;
        if (sender != expectedPeer.m_SteamID || read != size || lobby == CSteamID.Nil) return false;
        var stream = new MemoryStream(ReceiveBuffer, 0, (int)read, false);
        var reader = new BinaryReader(stream);
        if (reader.ReadUInt32() != Magic || reader.ReadByte() != Version || reader.ReadUInt64() != lobby.m_SteamID)
        {
            reader.Dispose();
            return false;
        }
        type = (CoopMessage)reader.ReadByte();
        sequence = reader.ReadUInt32();
        payload = reader;
        return true;
    }

    internal static void Close(CSteamID peer)
    {
        if (_networking != IntPtr.Zero && peer != CSteamID.Nil)
            CloseNative(_networking, peer.m_SteamID);
    }
}
