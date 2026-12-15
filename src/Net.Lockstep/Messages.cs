using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Syndicate.Sim;

namespace Syndicate.Net;

public static class Protocol
{
    /// <summary>Bump when a message layout changes. Hello carries it and the server rejects a mismatch.</summary>
    public const int Version = 1;
    public const int MaxNameBytes = 32;
    public const int MaxCommandsPerBatch = 1024;
    public const int SnapshotChunkBytes = 32 * 1024;
    public const int MaxSnapshotChunks = 4096;
}

public enum MsgType : byte
{
    Hello = 1, Welcome = 2, Reject = 3, SnapshotChunk = 4, Submit = 5, TickBatch = 6,
    HashReport = 7, HashMismatch = 8, Ping = 9, Pong = 10,
}

/// <summary>One message on the wire: a type byte then the fields in the canonical format. Decode throws InvalidDataException for anything malformed.</summary>
public abstract class NetMessage
{
    public abstract MsgType Type { get; }
    protected abstract void WriteFields(CanonSink s);
    protected abstract void ReadFields(CanonReader r);

    public byte[] Encode()
    {
        var sink = new ByteSink(64);
        sink.WriteU8((byte)Type);
        WriteFields(sink);
        return sink.ToArray();
    }

    public static NetMessage Decode(byte[] data)
    {
        var r = new CanonReader(data);
        NetMessage m = (MsgType)r.ReadU8() switch
        {
            MsgType.Hello => new HelloMsg(),
            MsgType.Welcome => new WelcomeMsg(),
            MsgType.Reject => new RejectMsg(),
            MsgType.SnapshotChunk => new SnapshotChunkMsg(),
            MsgType.Submit => new SubmitMsg(),
            MsgType.TickBatch => new TickBatchMsg(),
            MsgType.HashReport => new HashReportMsg(),
            MsgType.HashMismatch => new HashMismatchMsg(),
            MsgType.Ping => new PingMsg(),
            MsgType.Pong => new PongMsg(),
            _ => throw new InvalidDataException("unknown message type " + data[0]),
        };
        m.ReadFields(r);
        if (r.Remaining != 0) throw new InvalidDataException("extra bytes after " + m.Type);
        return m;
    }

    protected static void WriteString(CanonSink s, string text, int maxBytes)
    {
        byte[] b = Encoding.UTF8.GetBytes(text);
        if (b.Length > maxBytes) b = b[..maxBytes];
        s.WriteU16((ushort)b.Length);
        s.WriteBytes(b);
    }

    protected static string ReadString(CanonReader r, int maxBytes)
    {
        int len = r.ReadU16();
        if (len > maxBytes) throw new InvalidDataException("string too long");
        return Encoding.UTF8.GetString(r.ReadBytes(len));
    }
}

/// <summary>Client to server, first message: protocol version, content hash, player name.</summary>
public sealed class HelloMsg : NetMessage
{
    public int ProtocolVersion = Protocol.Version;
    public ulong ContentHash;
    public string Name = "";
    public override MsgType Type => MsgType.Hello;
    protected override void WriteFields(CanonSink s) { s.WriteI32(ProtocolVersion); s.WriteU64(ContentHash); WriteString(s, Name, Protocol.MaxNameBytes); }
    protected override void ReadFields(CanonReader r) { ProtocolVersion = r.ReadI32(); ContentHash = r.ReadU64(); Name = ReadString(r, Protocol.MaxNameBytes); }
}

/// <summary>Server to client: your slot, the tick rate, the input delay, the hash interval and the server tick the snapshot was taken at.</summary>
public sealed class WelcomeMsg : NetMessage
{
    public byte Slot;
    public int TickRate, InputDelay, HashInterval;
    public uint ServerTick;
    public override MsgType Type => MsgType.Welcome;
    protected override void WriteFields(CanonSink s) { s.WriteU8(Slot); s.WriteI32(TickRate); s.WriteI32(InputDelay); s.WriteI32(HashInterval); s.WriteU32(ServerTick); }
    protected override void ReadFields(CanonReader r)
    {
        Slot = r.ReadU8(); TickRate = r.ReadI32(); InputDelay = r.ReadI32(); HashInterval = r.ReadI32(); ServerTick = r.ReadU32();
        if (TickRate <= 0 || InputDelay < 0 || InputDelay > 600 || HashInterval <= 0) throw new InvalidDataException("bad welcome values");
    }
}

public sealed class RejectMsg : NetMessage
{
    public string Reason = "";
    public override MsgType Type => MsgType.Reject;
    protected override void WriteFields(CanonSink s) => WriteString(s, Reason, 200);
    protected override void ReadFields(CanonReader r) => Reason = ReadString(r, 200);
}

/// <summary>One piece of the compressed world snapshot taken at <see cref="Tick"/>. Chunks arrive in order, Index 0 to Count-1.</summary>
public sealed class SnapshotChunkMsg : NetMessage
{
    public uint Tick;
    public int Index, Count;
    public byte[] Data = Array.Empty<byte>();
    public override MsgType Type => MsgType.SnapshotChunk;
    protected override void WriteFields(CanonSink s) { s.WriteU32(Tick); s.WriteI32(Index); s.WriteI32(Count); s.WriteI32(Data.Length); s.WriteBytes(Data); }
    protected override void ReadFields(CanonReader r)
    {
        Tick = r.ReadU32(); Index = r.ReadI32(); Count = r.ReadI32();
        int len = r.ReadI32();
        if (Count <= 0 || Count > Protocol.MaxSnapshotChunks || Index < 0 || Index >= Count || len < 0 || len > Protocol.SnapshotChunkBytes)
            throw new InvalidDataException("bad snapshot chunk");
        Data = r.ReadBytes(len);
    }
}

/// <summary>Client to server: one command, without tick, player or sequence. The server fills those in (never trusts the client for them).</summary>
public sealed class SubmitMsg : NetMessage
{
    public CommandType CommandType;
    public int P0, P1, P2, P3;
    public override MsgType Type => MsgType.Submit;
    protected override void WriteFields(CanonSink s) { s.WriteU8((byte)CommandType); s.WriteI32(P0); s.WriteI32(P1); s.WriteI32(P2); s.WriteI32(P3); }
    protected override void ReadFields(CanonReader r) { CommandType = (CommandType)r.ReadU8(); P0 = r.ReadI32(); P1 = r.ReadI32(); P2 = r.ReadI32(); P3 = r.ReadI32(); }
}

/// <summary>Server to clients: the ordered commands for one tick. Empty batches are sent too.</summary>
public sealed class TickBatchMsg : NetMessage
{
    public uint Tick;
    public Command[] Commands = Array.Empty<Command>();
    public override MsgType Type => MsgType.TickBatch;
    protected override void WriteFields(CanonSink s)
    {
        s.WriteU32(Tick);
        s.WriteU16((ushort)Commands.Length);
        for (int i = 0; i < Commands.Length; i++) Commands[i].WriteTo(s);
    }
    protected override void ReadFields(CanonReader r)
    {
        Tick = r.ReadU32();
        int n = r.ReadU16();
        if (n > Protocol.MaxCommandsPerBatch) throw new InvalidDataException("batch too large");
        Commands = new Command[n];
        for (int i = 0; i < n; i++) Commands[i] = Command.Read(r);
    }
}

/// <summary>Client to server: my state hash after <see cref="Tick"/> steps, with the per-system sub-hashes.</summary>
public sealed class HashReportMsg : NetMessage
{
    public uint Tick;
    public WorldHash Hash;
    public override MsgType Type => MsgType.HashReport;
    protected override void WriteFields(CanonSink s) { s.WriteU32(Tick); Hash.WriteTo(s); }
    protected override void ReadFields(CanonReader r) { Tick = r.ReadU32(); Hash = WorldHash.Read(r); }
}

public readonly struct HashEntry
{
    public readonly byte Slot;         // player slot, or World.ServerPlayer for the server's own hash
    public readonly WorldHash Hash;
    public HashEntry(byte slot, WorldHash hash) { Slot = slot; Hash = hash; }
}

/// <summary>Server to clients: the hashes that disagreed at <see cref="Tick"/>. The session halts after this.</summary>
public sealed class HashMismatchMsg : NetMessage
{
    public uint Tick;
    public HashEntry[] Entries = Array.Empty<HashEntry>();
    public override MsgType Type => MsgType.HashMismatch;
    protected override void WriteFields(CanonSink s)
    {
        s.WriteU32(Tick);
        s.WriteU8((byte)Entries.Length);
        for (int i = 0; i < Entries.Length; i++) { s.WriteU8(Entries[i].Slot); Entries[i].Hash.WriteTo(s); }
    }
    protected override void ReadFields(CanonReader r)
    {
        Tick = r.ReadU32();
        int n = r.ReadU8();
        Entries = new HashEntry[n];
        for (int i = 0; i < n; i++) Entries[i] = new HashEntry(r.ReadU8(), WorldHash.Read(r));
    }
}

/// <summary>Latency display only. Never used by the simulation.</summary>
public sealed class PingMsg : NetMessage
{
    public long Stamp;
    public override MsgType Type => MsgType.Ping;
    protected override void WriteFields(CanonSink s) => s.WriteI64(Stamp);
    protected override void ReadFields(CanonReader r) => Stamp = r.ReadI64();
}

public sealed class PongMsg : NetMessage
{
    public long Stamp;
    public override MsgType Type => MsgType.Pong;
    protected override void WriteFields(CanonSink s) => s.WriteI64(Stamp);
    protected override void ReadFields(CanonReader r) => Stamp = r.ReadI64();
}
