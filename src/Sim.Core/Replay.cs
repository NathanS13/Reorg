using System;
using System.Collections.Generic;
using System.IO;

namespace Syndicate.Sim;

/// <summary>Writes canonical bytes to a stream through a buffer. The host owns the file; Sim.Core only sees a Stream.</summary>
public sealed class StreamSink : CanonSink, IDisposable
{
    private readonly Stream _stream;
    private readonly bool _leaveOpen;
    private readonly byte[] _buf = new byte[1 << 16];
    private int _n;

    public StreamSink(Stream stream, bool leaveOpen = false) { _stream = stream; _leaveOpen = leaveOpen; }

    public override void WriteByte(byte b)
    {
        if (_n == _buf.Length) Flush();
        _buf[_n++] = b;
    }

    public void Flush()
    {
        if (_n > 0) { _stream.Write(_buf, 0, _n); _n = 0; }
        _stream.Flush();
    }

    public void Dispose()
    {
        Flush();
        if (!_leaveOpen) _stream.Dispose();
    }
}

/// <summary>Everything needed to start a replay: which content, which seed, and the starting state (empty world or a snapshot).</summary>
public sealed class ReplayHeader
{
    public ulong ContentHash;
    public ulong Seed;
    public int ChunksX, ChunksY;
    public uint StartTick;
    public byte[]? Snapshot;   // null = start from an empty world at tick 0
}

public readonly struct ReplayHash
{
    public readonly uint Tick;       // world tick the hash was taken at (after that many steps)
    public readonly WorldHash Hash;
    public ReplayHash(uint tick, WorldHash hash) { Tick = tick; Hash = hash; }
}

/// <summary>A parsed replay. Batches[i] is the command list for tick StartTick + i.</summary>
public sealed class ReplayData
{
    public ReplayHeader Header = new();
    public readonly List<Command[]> Batches = new();
    public readonly List<ReplayHash> Hashes = new();
    public bool Complete;     // the End marker was present
    public bool Truncated;    // the file stopped in the middle of a record (crash), the complete part is still usable

    public uint EndTick => Header.StartTick + (uint)Batches.Count;
}

/// <summary>
/// Replay file format (M0 spec section 8): header, then one record per tick batch and one per recorded hash.
///   header : magic "SREP", version, content hash, seed, chunks x, chunks y, start tick, has-snapshot flag, [length, snapshot bytes]
///   record : 1 = batch (tick, count, commands), 2 = hash (tick, 7 sub-hashes), 255 = end
/// Batches must be consecutive from StartTick, and a hash record at tick T means "state after T steps".
/// </summary>
public sealed class ReplayWriter : IDisposable
{
    public const uint Magic = 0x50_45_52_53; // bytes "SREP"
    public const int Version = 1;
    private const byte RecBatch = 1, RecHash = 2, RecEnd = 255;
    public const int MaxBatchCommands = 100_000;

    private readonly StreamSink _sink;
    private bool _ended;
    private uint _nextTick;

    public ReplayWriter(Stream stream, ReplayHeader header, bool leaveOpen = false)
    {
        _sink = new StreamSink(stream, leaveOpen);
        _nextTick = header.StartTick;
        _sink.WriteU32(Magic);
        _sink.WriteI32(Version);
        _sink.WriteU64(header.ContentHash);
        _sink.WriteU64(header.Seed);
        _sink.WriteI32(header.ChunksX); _sink.WriteI32(header.ChunksY);
        _sink.WriteU32(header.StartTick);
        _sink.WriteBool(header.Snapshot != null);
        if (header.Snapshot != null) { _sink.WriteI32(header.Snapshot.Length); _sink.WriteBytes(header.Snapshot); }
        _sink.Flush();
    }

    public void WriteBatch(uint tick, ReadOnlySpan<Command> commands)
    {
        if (_ended) throw new InvalidOperationException("replay already ended");
        if (tick != _nextTick) throw new ArgumentException("batches must be written for consecutive ticks; expected " + _nextTick + ", got " + tick);
        _nextTick++;
        _sink.WriteU8(RecBatch);
        _sink.WriteU32(tick);
        _sink.WriteI32(commands.Length);
        for (int i = 0; i < commands.Length; i++) commands[i].WriteTo(_sink);
    }

    public void WriteHash(uint tick, in WorldHash hash)
    {
        if (_ended) throw new InvalidOperationException("replay already ended");
        _sink.WriteU8(RecHash);
        _sink.WriteU32(tick);
        hash.WriteTo(_sink);
    }

    public void Flush() => _sink.Flush();

    public void Dispose()
    {
        if (!_ended)
        {
            _ended = true;
            _sink.WriteU8(RecEnd);
        }
        _sink.Dispose();
    }

    /// <summary>Parse a replay. A file cut off mid-record (server crash) is accepted up to its last complete record.</summary>
    public static ReplayData Read(byte[] data)
    {
        var r = new CanonReader(data);
        if (r.ReadU32() != Magic) throw new InvalidDataException("not a replay file");
        int version = r.ReadI32();
        if (version != Version) throw new InvalidDataException("unsupported replay version " + version);

        var rep = new ReplayData();
        var h = rep.Header;
        h.ContentHash = r.ReadU64(); h.Seed = r.ReadU64();
        h.ChunksX = r.ReadI32(); h.ChunksY = r.ReadI32();
        h.StartTick = r.ReadU32();
        if (r.ReadBool())
        {
            int len = r.ReadI32();
            h.Snapshot = r.ReadBytes(len);
        }
        if (h.ChunksX <= 0 || h.ChunksY <= 0 || h.ChunksX > World.MaxChunksPerSide || h.ChunksY > World.MaxChunksPerSide)
            throw new InvalidDataException("replay world size out of range");

        try
        {
            while (true)
            {
                if (r.Remaining == 0) { rep.Truncated = true; break; } // ended without the End marker
                byte rec = r.ReadU8();
                if (rec == RecEnd) { rep.Complete = true; break; }
                if (rec == RecBatch)
                {
                    uint tick = r.ReadU32();
                    int count = r.ReadI32();
                    if (tick != rep.EndTick) throw new InvalidDataException("batch for tick " + tick + " is out of order, expected " + rep.EndTick);
                    if (count < 0 || count > MaxBatchCommands) throw new InvalidDataException("bad command count");
                    var cmds = new Command[count];
                    for (int i = 0; i < count; i++) cmds[i] = Command.Read(r);
                    rep.Batches.Add(cmds);
                }
                else if (rec == RecHash)
                {
                    uint tick = r.ReadU32();
                    rep.Hashes.Add(new ReplayHash(tick, WorldHash.Read(r)));
                }
                else throw new InvalidDataException("unknown replay record " + rec);
            }
        }
        catch (InvalidDataException e) when (EndOfData.Is(e))
        {
            rep.Truncated = true; // the record being written when the process stopped is dropped
        }
        return rep;
    }
}
