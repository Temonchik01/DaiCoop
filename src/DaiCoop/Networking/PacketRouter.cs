using System;
using System.Collections.Generic;
using System.IO;

namespace DaiCoop.Networking;

internal sealed class PacketRouter
{
    private readonly Dictionary<CoopMessage, Action<uint, BinaryReader>> _handlers = new();

    public void Register(CoopMessage type, Action<uint, BinaryReader> handler)
    {
        _handlers[type] = handler;
    }

    public bool Dispatch(CoopMessage type, uint sequence, BinaryReader reader)
    {
        if (_handlers.TryGetValue(type, out var handler))
        {
            handler(sequence, reader);
            return true;
        }
        return false;
    }
}
