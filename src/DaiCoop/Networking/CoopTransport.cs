using System;
using System.IO;
using System.Runtime.InteropServices;
using DaiCoop.Core;
using Steamworks;

namespace DaiCoop.Networking;

// Steam's legacy P2P entry points are present in the game's steam_api64.dll,
// while its generated IL2CPP Steamworks assembly omits the managed wrappers.
internal static class CoopTransport
{
    private const uint Magic = 0x44414943; // DAIC
    internal const byte Version = 24;
    private const int Channel = 7;
    private const int MaxPacketSize = 2048;
    private static readonly byte[] ReceiveBuffer = new byte[MaxPacketSize];
    private static IntPtr _networking;

    internal static long PacketsSent;
    internal static long PacketsReceived;
    internal static long SendFailures;
    internal static long DroppedPackets;

    internal static void ResetStats()
    {
        PacketsSent = 0;
        PacketsReceived = 0;
        SendFailures = 0;
        DroppedPackets = 0;
    }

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
        if (bytes.Length > MaxPacketSize)
        {
            SendFailures++;
            CoopLog.ThrottledError("NET", $"oversize_{type}", 3f, $"Packet {type} too large ({bytes.Length} > {MaxPacketSize} bytes) - dropped!");
            return false;
        }
        // 0 = unreliable, 2 = reliable in EP2PSend.
        bool ok = SendNative(Networking, peer.m_SteamID, bytes, (uint)bytes.Length, reliable ? 2 : 0, Channel);
        if (ok) PacketsSent++;
        else
        {
            SendFailures++;
            CoopLog.ThrottledWarn("NET", $"send_fail_{type}", 3f, $"SendP2PPacket failed for {type} ({bytes.Length}B, reliable={reliable})");
        }
        return ok;
    }

    internal static bool TryRead(CSteamID expectedPeer, CSteamID lobby, out CoopMessage type, out uint sequence, out BinaryReader payload)
    {
        type = default;
        sequence = 0;
        payload = null;
        if (Networking == IntPtr.Zero || !IsAvailableNative(Networking, out uint size, Channel)) return false;
        if (size > MaxPacketSize || size < 18)
        {
            DroppedPackets++;
            CoopLog.ThrottledWarn("NET", "bad_size", 3f, $"Dropped P2P packet with invalid size={size}");
            if (size < 18)
                ReadNative(Networking, ReceiveBuffer, (uint)ReceiveBuffer.Length, out _, out _, Channel);
            else if (size < 65536)
                ReadNative(Networking, new byte[size], size, out _, out _, Channel);
            return false;
        }
        if (!ReadNative(Networking, ReceiveBuffer, (uint)ReceiveBuffer.Length, out uint read, out ulong sender, Channel)) return false;
        if (sender != expectedPeer.m_SteamID || read != size || lobby == CSteamID.Nil)
        {
            DroppedPackets++;
            CoopLog.ThrottledWarn("NET", "bad_sender", 3f, $"Dropped P2P packet: sender={sender} expected={expectedPeer.m_SteamID} read={read}/{size}");
            return false;
        }
        var stream = new MemoryStream(ReceiveBuffer, 0, (int)read, false);
        var reader = new BinaryReader(stream);
        uint magic = reader.ReadUInt32();
        byte version = reader.ReadByte();
        ulong pktLobby = reader.ReadUInt64();
        if (magic != Magic || version != Version || pktLobby != lobby.m_SteamID)
        {
            DroppedPackets++;
            CoopLog.ThrottledWarn("NET", "bad_header", 3f, $"Dropped P2P packet: magic=0x{magic:X8} ver={version} (expected {Version}) lobby={pktLobby}");
            reader.Dispose();
            return false;
        }
        type = (CoopMessage)reader.ReadByte();
        sequence = reader.ReadUInt32();
        payload = reader;
        PacketsReceived++;
        return true;
    }

    internal static void Close(CSteamID peer)
    {
        if (_networking != IntPtr.Zero && peer != CSteamID.Nil)
            CloseNative(_networking, peer.m_SteamID);
    }
}
