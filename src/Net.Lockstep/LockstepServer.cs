using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Reorg.Sim;

namespace Reorg.Net;

public sealed class ServerOptions
{
    public int ChunksX = 2, ChunksY = 2;
    public ulong Seed = 1;
    public BuildingDef[] Defs = Array.Empty<BuildingDef>();
    public RecipeDef[]? Recipes;
    public UnlockDef[]? Unlocks;
    public ulong ContentHash;

    public int TickRate = 60;
    /// <summary>Input delay D in ticks (M0 spec 7.3): a command received on server tick T runs on tick T + D.</summary>
    public int InputDelay = 4;
    /// <summary>Clients report their state hash every this many ticks (M0 spec 7.5).</summary>
    public int HashInterval = 60;
    /// <summary>A client whose hash report is this many ticks overdue is disconnected.</summary>
    public int MaxLagTicks = 600;
    public int MaxPlayers = Avatars.MaxPlayers;
    /// <summary>Cash in cents each wallet receives when its player first joins. Content files set this (<c>startingCash</c>); zero when a host does not.</summary>
    public int StartingCash;
    /// <summary>How many recent ticks of commands go into a desync diagnostic.</summary>
    public int DiagnosticTicks = 300;
    /// <summary>Do not advance the world while nobody is connected.</summary>
    public bool PauseWhenEmpty = true;
    /// <summary>Forward Cheat commands (free cash, free unlocks) from clients. For testing builds only.</summary>
    public bool AllowCheats;

    /// <summary>Where the session replay is written. The server closes it. Null = no recording.</summary>
    public Stream? ReplayStream;
    /// <summary>Receives (file name, text) when a desync is found. The host decides where it goes.</summary>
    public Action<string, string>? DiagnosticSink;
    public Action<string>? Log;
}

/// <summary>
/// The authoritative lockstep server (M0 spec section 7). It orders commands into ticks and broadcasts them, and it runs the same
/// simulation as the clients so it can hand out snapshots to joiners and act as the reference for hash checks.
/// Single-threaded and clock-free: the host calls <see cref="Poll"/> as often as it likes and <see cref="Tick"/> once per
/// 1/TickRate seconds (a real-time loop, or a virtual clock in tests).
/// </summary>
public sealed class LockstepServer : IDisposable
{
    private sealed class ClientState
    {
        public readonly IConnection Conn;
        public int Slot = -1;
        public bool Live, Dead;
        public uint JoinTick, NextSeq;
        public string Name = "";
        public ClientState(IConnection conn) { Conn = conn; }
    }

    private readonly ServerOptions _o;
    private readonly List<IListener> _listeners = new();
    private readonly List<ClientState> _clients = new();
    private readonly ClientState?[] _slots;
    private readonly Dictionary<uint, Command[]> _pending = new();    // batches closed but not yet simulated: ticks [World.Tick, World.Tick + D)
    private readonly List<Command> _incoming = new();                 // commands received since the last batch was closed; they go into the next one
    private readonly SortedDictionary<uint, Dictionary<int, WorldHash>> _reports = new();
    private readonly SortedDictionary<uint, WorldHash> _serverHashes = new();
    private readonly Queue<KeyValuePair<uint, Command[]>> _recent = new();
    private ReplayWriter? _replay;
    private uint _serverSeq;

    public World World { get; }
    public bool Halted { get; private set; }
    public string? HaltReason { get; private set; }
    public int HashesChecked { get; private set; }
    public int RejectedSubmits { get; private set; }
    public int InputDelay => _o.InputDelay;

    public int LiveClientCount
    {
        get { int n = 0; foreach (var c in _clients) if (c.Live) n++; return n; }
    }

    public LockstepServer(ServerOptions options)
    {
        if (options.InputDelay < 0 || options.InputDelay > 600) throw new ArgumentException("input delay must be 0..600");
        if (options.HashInterval <= 0 || options.TickRate <= 0) throw new ArgumentException("hash interval and tick rate must be positive");
        _o = options;
        _slots = new ClientState?[Math.Min(Math.Max(options.MaxPlayers, 1), Avatars.MaxPlayers)];
        World = new World(options.ChunksX, options.ChunksY, options.Seed, options.Defs, options.Recipes, options.Unlocks);

        // Batches for the first D ticks are empty: nobody can have asked for anything yet.
        for (uint t = 0; t < (uint)options.InputDelay; t++) _pending[t] = Array.Empty<Command>();

        if (options.ReplayStream != null)
        {
            var header = new ReplayHeader { ContentHash = options.ContentHash, Seed = options.Seed, ChunksX = options.ChunksX, ChunksY = options.ChunksY };
            _replay = new ReplayWriter(options.ReplayStream, header);
            _replay.WriteHash(0, World.ComputeHash());
        }
    }

    public void AddListener(IListener listener) => _listeners.Add(listener);
    public void AddConnection(IConnection connection) => _clients.Add(new ClientState(connection));

    private void Log(string text) => _o.Log?.Invoke(text);

    // ---- receiving ----------------------------------------------------------------------------------------

    /// <summary>Accept connections and handle every message that has arrived. Never blocks.</summary>
    public void Poll()
    {
        foreach (var l in _listeners)
        {
            IConnection? c;
            while ((c = l.Accept()) != null) _clients.Add(new ClientState(c));
        }

        foreach (var cl in _clients.ToArray())
        {
            while (!cl.Dead && cl.Conn.TryReceive(out var data))
            {
                try { Handle(cl, NetMessage.Decode(data)); }
                catch (InvalidDataException e) { Drop(cl, "bad message: " + e.Message); }
            }
            if (!cl.Dead && !cl.Conn.IsOpen) Drop(cl, "disconnected");
        }
    }

    private void Handle(ClientState cl, NetMessage msg)
    {
        switch (msg)
        {
            case HelloMsg hello: OnHello(cl, hello); break;
            case SubmitMsg submit: OnSubmit(cl, submit); break;
            case HashReportMsg report: OnHashReport(cl, report); break;
            case PingMsg ping: cl.Conn.Send(new PongMsg { Stamp = ping.Stamp }.Encode()); break;
            default: Drop(cl, "unexpected " + msg.Type); break;
        }
    }

    private void OnHello(ClientState cl, HelloMsg hello)
    {
        if (cl.Slot >= 0) { Drop(cl, "second Hello"); return; }
        if (hello.ProtocolVersion != Protocol.Version) { Reject(cl, "protocol version " + hello.ProtocolVersion + " does not match the server's " + Protocol.Version); return; }
        if (hello.ContentHash != _o.ContentHash) { Reject(cl, "game data does not match the server's (content hash differs)"); return; }
        if (Halted) { Reject(cl, "session halted: " + HaltReason); return; }
        int slot = Array.FindIndex(_slots, s => s == null);
        if (slot < 0) { Reject(cl, "server is full"); return; }

        cl.Slot = slot;
        cl.Name = hello.Name;
        cl.NextSeq = 0;
        _slots[slot] = cl;
        SendJoinPackage(cl);
        cl.Live = true;
        cl.JoinTick = World.Tick;
        _incoming.Add(new Command(0, World.ServerPlayer, ++_serverSeq, CommandType.PlayerJoin, slot, _o.StartingCash));
        Log("'" + cl.Name + "' joined as slot " + slot + " at tick " + World.Tick);
    }

    // M0 spec 7.4: Welcome, then the snapshot of the current tick, then every batch already closed for ticks that have not run yet.
    // Batches closed from now on are broadcast to this client like any other, so it sees an unbroken stream from the snapshot tick on.
    private void SendJoinPackage(ClientState cl)
    {
        uint s = World.Tick;
        cl.Conn.Send(new WelcomeMsg { Slot = (byte)cl.Slot, TickRate = _o.TickRate, InputDelay = _o.InputDelay, HashInterval = _o.HashInterval, ServerTick = s }.Encode());
        foreach (var chunk in SnapshotCodec.Split(s, SnapshotCodec.Compress(World.SnapshotBytes()))) cl.Conn.Send(chunk.Encode());
        for (uint t = s; t < s + (uint)_o.InputDelay; t++)
            cl.Conn.Send(new TickBatchMsg { Tick = t, Commands = _pending[t] }.Encode());
    }

    private void Reject(ClientState cl, string reason)
    {
        Log("rejected a connection: " + reason);
        cl.Conn.Send(new RejectMsg { Reason = reason }.Encode());
        Drop(cl, "rejected");
    }

    private void OnSubmit(ClientState cl, SubmitMsg m)
    {
        if (!cl.Live || Halted) return;
        // Clients may only send player commands. Joins and leaves are server-issued, so they stay inside the ordered stream.
        bool allowed = (m.CommandType >= CommandType.PlaceBuilding && m.CommandType <= CommandType.Unlock) || (m.CommandType == CommandType.Cheat && _o.AllowCheats);
        if (!allowed || _incoming.Count >= Protocol.MaxCommandsPerBatch) { RejectedSubmits++; return; }
        _incoming.Add(new Command(0, (byte)cl.Slot, ++cl.NextSeq, m.CommandType, m.P0, m.P1, m.P2, m.P3));
    }

    private void OnHashReport(ClientState cl, HashReportMsg m)
    {
        if (!cl.Live) return;
        if (m.Tick % (uint)_o.HashInterval != 0 || m.Tick > World.Tick + (uint)_o.InputDelay) { Drop(cl, "invalid hash report for tick " + m.Tick); return; }
        if (m.Tick <= cl.JoinTick) return; // a joiner reports only ticks it simulated itself, not the snapshot tick
        if (m.Tick <= World.Tick && !_serverHashes.ContainsKey(m.Tick)) return; // that tick was already checked (or never hashed)
        if (!_reports.TryGetValue(m.Tick, out var byClient)) _reports[m.Tick] = byClient = new Dictionary<int, WorldHash>();
        byClient[cl.Slot] = m.Hash;
        EvaluateReports();
    }

    // ---- the tick -----------------------------------------------------------------------------------------

    /// <summary>
    /// One server tick: close the batch for tick T + D from everything received since the last close, broadcast it, then
    /// simulate tick T from the batch closed D ticks ago.
    /// </summary>
    public void Tick()
    {
        if (Halted) return;
        if (_o.PauseWhenEmpty && LiveClientCount == 0 && _incoming.Count == 0) return;

        uint target = World.Tick + (uint)_o.InputDelay;
        int n = Math.Min(_incoming.Count, Protocol.MaxCommandsPerBatch);
        var batch = new Command[n];
        for (int i = 0; i < n; i++)
        {
            Command c = _incoming[i];
            batch[i] = new Command(target, c.Player, c.Seq, c.Type, c.P0, c.P1, c.P2, c.P3);
        }
        _incoming.RemoveRange(0, n);
        _pending[target] = batch;
        Broadcast(new TickBatchMsg { Tick = target, Commands = batch }.Encode());

        uint now = World.Tick;
        Command[] current = _pending[now];
        _pending.Remove(now);
        _replay?.WriteBatch(now, current);
        World.Step(current);

        _recent.Enqueue(new KeyValuePair<uint, Command[]>(now, current));
        while (_recent.Count > _o.DiagnosticTicks) _recent.Dequeue();

        if (World.Tick % (uint)_o.HashInterval == 0)
        {
            WorldHash h = World.ComputeHash();
            _serverHashes[World.Tick] = h;
            _replay?.WriteHash(World.Tick, h);
            EvaluateReports();
        }
        CheckLag();
    }

    private void Broadcast(byte[] message)
    {
        foreach (var cl in _clients) if (cl.Live) cl.Conn.Send(message);
    }

    // ---- hash checks (M0 spec 7.5) ------------------------------------------------------------------------

    // For each tick the server has hashed, once every client that should report has reported, compare them all.
    private void EvaluateReports()
    {
        if (Halted) return;
        foreach (uint tick in _serverHashes.Keys.ToList())
        {
            _reports.TryGetValue(tick, out var reports);
            bool complete = true;
            foreach (var cl in _clients)
            {
                if (!cl.Live || cl.JoinTick >= tick) continue;
                if (reports == null || !reports.ContainsKey(cl.Slot)) { complete = false; break; }
            }
            if (!complete) continue;

            WorldHash mine = _serverHashes[tick];
            if (reports != null)
                foreach (var kv in reports)
                    if (!kv.Value.Equals(mine)) { Mismatch(tick, mine, reports); return; }

            if (reports != null && reports.Count > 0) HashesChecked++;
            _serverHashes.Remove(tick);
            _reports.Remove(tick);
        }
    }

    private void CheckLag()
    {
        bool kicked = false;
        foreach (uint tick in _serverHashes.Keys.ToList())
        {
            if (tick + (uint)_o.MaxLagTicks >= World.Tick) break; // keys are ascending, so the rest are newer
            _reports.TryGetValue(tick, out var reports);
            foreach (var cl in _clients.ToArray())
            {
                if (!cl.Live || cl.JoinTick >= tick) continue;
                if (reports == null || !reports.ContainsKey(cl.Slot)) { Drop(cl, "fell behind (no hash report for tick " + tick + ")"); kicked = true; }
            }
        }
        if (kicked) EvaluateReports();
    }

    private void Mismatch(uint tick, WorldHash mine, Dictionary<int, WorldHash> reports)
    {
        var entries = new List<HashEntry> { new HashEntry(World.ServerPlayer, mine) };
        foreach (var kv in reports.OrderBy(k => k.Key)) entries.Add(new HashEntry((byte)kv.Key, kv.Value));
        Broadcast(new HashMismatchMsg { Tick = tick, Entries = entries.ToArray() }.Encode());

        string diagnostic = BuildDiagnostic(tick, entries);
        Halted = true;
        HaltReason = "state hash mismatch at tick " + tick;
        Log("DESYNC at tick " + tick + ". Session halted.");
        _o.DiagnosticSink?.Invoke("desync-tick" + tick + ".txt", diagnostic);
        CloseReplay();
    }

    private string BuildDiagnostic(uint tick, List<HashEntry> entries)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Desync at tick " + tick + " (server tick now " + World.Tick + ")");
        sb.AppendLine("Content hash " + _o.ContentHash.ToString("X16") + ", seed " + _o.Seed);
        WorldHash server = entries[0].Hash;
        foreach (var e in entries)
        {
            string who = e.Slot == World.ServerPlayer ? "server" : "slot " + e.Slot;
            string diff = e.Slot == World.ServerPlayer ? "" : "  first difference from server: " + (e.Hash.FirstDifference(server) ?? "none");
            sb.AppendLine(who + ": full " + e.Hash + " tiles " + e.Hash.Tiles.ToString("X16") + " entities " + e.Hash.Entities.ToString("X16")
                + " avatars " + e.Hash.Avatars.ToString("X16") + " belts " + e.Hash.Belts.ToString("X16") + " economy " + e.Hash.Economy.ToString("X16") + " rng " + e.Hash.Rng.ToString("X16")
                + " meta " + e.Hash.Meta.ToString("X16") + diff);
        }
        sb.AppendLine();
        sb.AppendLine("Commands for the last " + _recent.Count + " simulated ticks (tick: player/seq type p0 p1 p2 p3):");
        foreach (var kv in _recent)
            foreach (Command c in kv.Value)
                sb.AppendLine(kv.Key + ": " + c.Player + "/" + c.Seq + " " + c.Type + " " + c.P0 + " " + c.P1 + " " + c.P2 + " " + c.P3);
        return sb.ToString();
    }

    // ---- disconnects (M0 spec 7.6) ------------------------------------------------------------------------

    private void Drop(ClientState cl, string reason)
    {
        if (cl.Dead) return;
        cl.Dead = true;
        _clients.Remove(cl);
        if (cl.Slot >= 0)
        {
            _slots[cl.Slot] = null;
            foreach (var byClient in _reports.Values) byClient.Remove(cl.Slot);
            if (cl.Live)
            {
                // The avatar is removed by a server-issued command, so the removal is part of the ordered stream.
                _incoming.Add(new Command(0, World.ServerPlayer, ++_serverSeq, CommandType.PlayerLeave, cl.Slot));
                Log("'" + cl.Name + "' (slot " + cl.Slot + ") left: " + reason);
            }
        }
        cl.Live = false;
        cl.Conn.Dispose();
        EvaluateReports();
    }

    /// <summary>Write buffered replay data to the stream. Hosts call it about once a second so a crash loses very little.</summary>
    public void FlushReplay() => _replay?.Flush();

    private void CloseReplay()
    {
        _replay?.Dispose();
        _replay = null;
    }

    public void Dispose()
    {
        foreach (var cl in _clients.ToArray()) { cl.Dead = true; cl.Conn.Dispose(); }
        _clients.Clear();
        foreach (var l in _listeners) l.Dispose();
        _listeners.Clear();
        CloseReplay();
    }
}
