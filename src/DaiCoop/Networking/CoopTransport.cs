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
    internal const byte Version = 28;
    private const int Channel = 7;
    private const int MaxPacketSize = 2048;
    private const int HeaderSize = 18;
    private static readonly byte[] ReceiveBuffer = new byte[MaxPacketSize];
    private static readonly byte[] SendBuffer = new byte[MaxPacketSize];
    private static bool _sendBufferBusy;
    private static IntPtr _networking;

    // Reusable reader for TryRead - avoids allocating MemoryStream + BinaryReader on every packet.
    // Safe because all handlers in PacketRouter.Dispatch are synchronous within a single PollPeerPackets frame.
    // writable:true required - SetLength is not supported on read-only MemoryStream backed by a fixed buffer.
    private static readonly MemoryStream _receiveStream = new(ReceiveBuffer, 0, MaxPacketSize, writable: true, publiclyVisible: true);
    private static readonly BinaryReader _sharedReader = new(_receiveStream, System.Text.Encoding.UTF8, leaveOpen: true);
    private static int _receiveReadLength;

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
        if (peer == CSteamID.Nil || lobby == CSteamID.Nil || Networking == IntPtr.Zero) return false;
        byte[] buffer = AcquireSendBuffer(out bool ownsShared);
        try
        {
            int totalLen = BuildPacket(buffer, lobby, type, sequence, payload);
            if (totalLen <= 0) return false;
            return SendBuiltPacket(buffer, peer, type, totalLen, reliable);
        }
        finally
        {
            if (ownsShared) _sendBufferBusy = false;
        }
    }

    internal static bool SendBatch(System.Collections.Generic.IReadOnlyList<PeerState> peers, CSteamID lobby, CoopMessage type, bool reliable, Action<BinaryWriter> payload = null)
    {
        if (peers == null || peers.Count == 0 || lobby == CSteamID.Nil || Networking == IntPtr.Zero) return false;
        byte[] buffer = AcquireSendBuffer(out bool ownsShared);
        try
        {
            // Serialize payload ONCE so stateful WriteState() aspects mutate dirty flags only once for all peers.
            int totalLen = BuildPacket(buffer, lobby, type, 0u, payload);
            if (totalLen <= 0) return false;

            bool anySent = false;
            for (int i = 0; i < peers.Count; i++)
            {
                var peer = peers[i];
                if (peer == null || peer.SteamId == CSteamID.Nil) continue;
                uint seq = ++peer.SendSequence;
                buffer[14] = (byte)seq;
                buffer[15] = (byte)(seq >> 8);
                buffer[16] = (byte)(seq >> 16);
                buffer[17] = (byte)(seq >> 24);
                if (SendBuiltPacket(buffer, peer.SteamId, type, totalLen, reliable))
                    anySent = true;
            }
            return anySent;
        }
        finally
        {
            if (ownsShared) _sendBufferBusy = false;
        }
    }

    private static byte[] AcquireSendBuffer(out bool ownsShared)
    {
        if (!_sendBufferBusy)
        {
            _sendBufferBusy = true;
            ownsShared = true;
            return SendBuffer;
        }
        ownsShared = false;
        return new byte[MaxPacketSize];
    }

    private static int BuildPacket(byte[] buffer, CSteamID lobby, CoopMessage type, uint sequence, Action<BinaryWriter> payload)
    {
        using var stream = new MemoryStream(buffer, 0, MaxPacketSize, writable: true, publiclyVisible: true);
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
        {
            writer.Write(Magic);
            writer.Write(Version);
            writer.Write(lobby.m_SteamID);
            writer.Write((byte)type);
            writer.Write(sequence);
            try
            {
                payload?.Invoke(writer);
            }
            catch (NotSupportedException)
            {
                SendFailures++;
                CoopLog.ThrottledError("NET", $"oversize_{type}", 3f, $"Packet {type} exceeded {MaxPacketSize} bytes - dropped!");
                return -1;
            }
        }
        int totalLen = (int)stream.Position;
        if (totalLen > MaxPacketSize)
        {
            SendFailures++;
            CoopLog.ThrottledError("NET", $"oversize_{type}", 3f, $"Packet {type} too large ({totalLen} > {MaxPacketSize} bytes) - dropped!");
            return -1;
        }
        return totalLen;
    }

    private static bool SendBuiltPacket(byte[] buffer, CSteamID peer, CoopMessage type, int totalLen, bool reliable)
    {
        if (Networking == IntPtr.Zero) return false;
        // 0 = unreliable, 2 = reliable in EP2PSend.
        bool ok = SendNative(Networking, peer.m_SteamID, buffer, (uint)totalLen, reliable ? 2 : 0, Channel);
        if (ok) PacketsSent++;
        else
        {
            SendFailures++;
            CoopLog.ThrottledWarn("NET", $"send_fail_{type}", 3f, $"SendP2PPacket failed for {type} ({totalLen}B, reliable={reliable})");
        }
        return ok;
    }

    internal static bool TryRead(CoopSession session, out CSteamID senderId, out CoopMessage type, out uint sequence, out BinaryReader payload)
    {
        senderId = CSteamID.Nil;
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
        var lobby = session.CurrentLobby;
        if (read != size || lobby == CSteamID.Nil || !session.Peers.ContainsKey(sender))
        {
            DroppedPackets++;
            CoopLog.ThrottledWarn("NET", "bad_sender", 3f, $"Dropped P2P packet: sender={sender} read={read}/{size} peers={session.Peers.Count}");
            return false;
        }

        // Reuse static reader - safe because all Dispatch handlers run synchronously in the same frame.
        // Do NOT call SetLength - MemoryStream backed by a fixed byte[] doesn't support it even when writable.
        // Instead track read length separately; handlers only read what the protocol dictates, so overread is not a risk.
        _receiveReadLength = (int)read;
        _receiveStream.Seek(0, System.IO.SeekOrigin.Begin);
        uint magic = _sharedReader.ReadUInt32();
        byte version = _sharedReader.ReadByte();
        ulong pktLobby = _sharedReader.ReadUInt64();
        if (magic != Magic || version != Version || pktLobby != lobby.m_SteamID)
        {
            DroppedPackets++;
            CoopLog.ThrottledWarn("NET", "bad_header", 3f, $"Dropped P2P packet: magic=0x{magic:X8} ver={version} (expected {Version}) lobby={pktLobby}");
            return false;
        }
        senderId = new CSteamID(sender);
        type = (CoopMessage)_sharedReader.ReadByte();
        sequence = _sharedReader.ReadUInt32();
        payload = _sharedReader;
        PacketsReceived++;
        return true;
    }

    internal static void Close(CSteamID peer)
    {
        if (_networking != IntPtr.Zero && peer != CSteamID.Nil)
            CloseNative(_networking, peer.m_SteamID);
    }
}
