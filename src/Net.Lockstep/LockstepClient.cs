using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Reorg.Sim;

namespace Reorg.Net;

public enum ClientPhase
{
    WaitingForWelcome,
    Downloading,   // receiving the snapshot
    Live,          // has a world and runs the lockstep loop
    Rejected,      // the server refused the Hello (version, content or capacity)
    Desynced,      // the server reported a hash mismatch; the session is over
    Closed,        // the connection ended or the server sent something invalid
}

/// <summary>
/// One player's end of the lockstep protocol (M0 spec 7.3 and 7.4). It owns a world, but only ever advances it with
/// batches the server ordered, and never guesses: with no batch for the next tick it reports a stall and waits.
/// Like the server it is single-threaded and clock-free; the host decides when to call <see cref="TryStep"/>.
/// </summary>
public sealed class LockstepClient : IDisposable
{
    private const int MaxBufferedBatches = 100_000;

    private readonly IConnection _conn;
    private readonly BuildingDef[] _defs;
    private readonly RecipeDef[]? _recipes;
    private readonly UnlockDef[]? _unlocks;
    private readonly Dictionary<uint, Command[]> _batches = new();
    private readonly List<byte[]> _chunks = new();
    private int _chunkCount;
    private uint _snapshotTick;
    private int _hashInterval = 60;

    public ClientPhase Phase { get; private set; } = ClientPhase.WaitingForWelcome;
    public World? World { get; private set; }
    public int Slot { get; private set; } = -1;
    public int InputDelay { get; private set; }
    public int TickRate { get; private set; } = 60;
    public string? RejectReason { get; private set; }
    public string? Error { get; private set; }
    public HashMismatchMsg? Mismatch { get; private set; }

    /// <summary>Times the host wanted to simulate a tick and the batch had not arrived yet.</summary>
    public uint StallCount { get; private set; }
    /// <summary>Highest tick a batch has been received for.</summary>
    public uint LatestBatchTick { get; private set; }
    public uint LastHashTick { get; private set; }
    public WorldHash LastHash { get; private set; }
    public double LastRttMs { get; private set; }

    /// <summary>Every hash this client reported, in order. Tests and the soak tool compare these across clients.</summary>
    public readonly List<ReplayHash> HashLog = new();

    public LockstepClient(IConnection connection, BuildingDef[] defs, RecipeDef[]? recipes, ulong contentHash, string name, UnlockDef[]? unlocks = null)
    {
        _conn = connection;
        _defs = defs;
        _recipes = recipes;
        _unlocks = unlocks;
        _conn.Send(new HelloMsg { ContentHash = contentHash, Name = name }.Encode());
    }

    public uint Tick => World?.Tick ?? 0;
    public bool IsLive => Phase == ClientPhase.Live;

    /// <summary>True once this player's avatar exists in the world, which is when its commands start to count.</summary>
    public bool IsJoined => World != null && Slot >= 0 && World.Avatars.Active[Slot];

    /// <summary>Batches ready to simulate right now, counted from the current tick without a gap.</summary>
    public int BufferedTicks
    {
        get
        {
            if (World == null) return 0;
            int n = 0;
            while (_batches.ContainsKey(World.Tick + (uint)n)) n++;
            return n;
        }
    }

    /// <summary>How many extra ticks to run this frame to catch up. Zero when the buffer is at its normal depth.</summary>
    public int CatchUpTicks(int maxExtra) => Math.Max(0, Math.Min(maxExtra, BufferedTicks - (InputDelay + 1)));

    // ---- receiving ----------------------------------------------------------------------------------------

    /// <summary>Read everything the server has sent. Never blocks.</summary>
    public void Poll()
    {
        if (Phase == ClientPhase.Rejected || Phase == ClientPhase.Closed) return;
        while (_conn.TryReceive(out var data))
        {
            try { Handle(NetMessage.Decode(data)); }
            catch (InvalidDataException e) { Fail("invalid data from the server: " + e.Message); return; }
            if (Phase == ClientPhase.Rejected || Phase == ClientPhase.Closed) return;
        }
        if (!_conn.IsOpen && Phase != ClientPhase.Desynced) Fail(Error ?? "connection closed");
    }

    private void Handle(NetMessage msg)
    {
        switch (msg)
        {
            case WelcomeMsg w:
                if (Phase != ClientPhase.WaitingForWelcome) throw new InvalidDataException("unexpected Welcome");
                Slot = w.Slot; TickRate = w.TickRate; InputDelay = w.InputDelay; _hashInterval = w.HashInterval;
                Phase = ClientPhase.Downloading;
                break;
            case RejectMsg r:
                RejectReason = r.Reason;
                Phase = ClientPhase.Rejected;
                break;
            case SnapshotChunkMsg c:
                OnSnapshotChunk(c);
                break;
            case TickBatchMsg b:
                if (Phase != ClientPhase.Downloading && Phase != ClientPhase.Live) throw new InvalidDataException("tick batch before Welcome");
                if (World != null && b.Tick < World.Tick) break; // already simulated
                if (_batches.Count >= MaxBufferedBatches) throw new InvalidDataException("too many buffered batches");
                _batches[b.Tick] = b.Commands;
                if (b.Tick > LatestBatchTick) LatestBatchTick = b.Tick;
                break;
            case HashMismatchMsg m:
                Mismatch = m;
                Phase = ClientPhase.Desynced;
                break;
            case PongMsg p:
                LastRttMs = (Stopwatch.GetTimestamp() - p.Stamp) * 1000.0 / Stopwatch.Frequency;
                break;
            default:
                throw new InvalidDataException("unexpected " + msg.Type);
        }
    }

    private void OnSnapshotChunk(SnapshotChunkMsg c)
    {
        if (Phase != ClientPhase.Downloading) throw new InvalidDataException("unexpected snapshot chunk");
        if (_chunks.Count == 0) { _snapshotTick = c.Tick; _chunkCount = c.Count; }
        if (c.Tick != _snapshotTick || c.Count != _chunkCount || c.Index != _chunks.Count) throw new InvalidDataException("snapshot chunks out of order");
        _chunks.Add(c.Data);
        if (_chunks.Count < _chunkCount) return;

        int total = 0;
        foreach (var part in _chunks) total += part.Length;
        var compressed = new byte[total];
        int at = 0;
        foreach (var part in _chunks) { Array.Copy(part, 0, compressed, at, part.Length); at += part.Length; }
        _chunks.Clear();

        // The bytes come from the network: whatever goes wrong while reading them is a bad snapshot, never a crash.
        Reorg.Sim.World world;
        try { world = Reorg.Sim.World.ReadSnapshot(SnapshotCodec.Decompress(compressed), _defs, _recipes, _unlocks); }
        catch (Exception e) when (e is not InvalidDataException) { throw new InvalidDataException("bad snapshot: " + e.Message, e); }
        if (world.Tick != _snapshotTick) throw new InvalidDataException("snapshot tick does not match its header");
        World = world;
        foreach (uint t in new List<uint>(_batches.Keys)) if (t < world.Tick) _batches.Remove(t);
        Phase = ClientPhase.Live;
    }

    // ---- running ------------------------------------------------------------------------------------------

    /// <summary>
    /// Simulate the next tick if its batch has arrived. Returns false when stalled (or when the session cannot run).
    /// After a tick that falls on the hash interval, the client reports its state hash to the server.
    /// </summary>
    public bool TryStep(bool countStall = true)
    {
        if (Phase != ClientPhase.Live || World == null) return false;
        if (!_batches.TryGetValue(World.Tick, out var batch))
        {
            if (countStall) StallCount++;
            return false;
        }
        _batches.Remove(World.Tick);
        World.Step(batch);

        if (World.Tick % (uint)_hashInterval == 0)
        {
            WorldHash h = World.ComputeHash();
            LastHashTick = World.Tick; LastHash = h;
            HashLog.Add(new ReplayHash(World.Tick, h));
            if (HashLog.Count > 20000) HashLog.RemoveRange(0, 2000);
            _conn.Send(new HashReportMsg { Tick = World.Tick, Hash = h }.Encode());
        }
        return true;
    }

    /// <summary>Send one command. The server decides its tick, player and sequence. Returns false if not connected.</summary>
    public bool Submit(CommandType type, int p0 = 0, int p1 = 0, int p2 = 0, int p3 = 0)
    {
        if (Phase != ClientPhase.Live) return false;
        _conn.Send(new SubmitMsg { CommandType = type, P0 = p0, P1 = p1, P2 = p2, P3 = p3 }.Encode());
        return true;
    }

    public void SendPing() => _conn.Send(new PingMsg { Stamp = Stopwatch.GetTimestamp() }.Encode());

    private void Fail(string reason)
    {
        Error = reason;
        Phase = ClientPhase.Closed;
        _conn.Dispose();
    }

    public void Dispose() => _conn.Dispose();
}

/// <summary>Turns elapsed real (or virtual) time into a whole number of fixed steps and remembers the remainder.</summary>
public sealed class FixedStep
{
    private readonly double _step;
    private double _acc;

    public FixedStep(int ratePerSecond) { _step = 1.0 / ratePerSecond; }

    /// <summary>Steps due after <paramref name="seconds"/> more time. If more than <paramref name="maxSteps"/> are due the backlog is dropped.</summary>
    public int Advance(double seconds, int maxSteps)
    {
        _acc += seconds;
        int n = (int)(_acc / _step);
        if (n > maxSteps) { n = maxSteps; _acc = 0; }
        else _acc -= n * _step;
        return n;
    }

    /// <summary>How far into the next step we are, 0 to 1. Renderers use it to interpolate.</summary>
    public double Fraction => _acc / _step;

    public double StepSeconds => _step;
}
