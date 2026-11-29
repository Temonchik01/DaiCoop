using System;
using System.Collections.Generic;
using System.IO;
using Steamworks;

namespace DaiCoop.Networking;

internal sealed class PacketRouter
{
    private readonly Dictionary<CoopMessage, Action<CSteamID, uint, BinaryReader>> _handlers = new();

    public void Register(CoopMessage type, Action<CSteamID, uint, BinaryReader> handler)
    {
        _handlers[type] = handler;
    }

    public void Register(CoopMessage type, Action<uint, BinaryReader> handler)
    {
        _handlers[type] = (_, seq, reader) => handler(seq, reader);
    }

    public bool Dispatch(CSteamID sender, CoopMessage type, uint sequence, BinaryReader reader)
    {
        if (_handlers.TryGetValue(type, out var handler))
        {
            handler(sender, sequence, reader);
            return true;
        }
        return false;
    }
}
