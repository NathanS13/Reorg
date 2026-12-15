using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Syndicate.Sim;

namespace Syndicate.Net;

/// <summary>
/// A reliable, ordered, message-based connection (M0 spec 7.1). The lockstep code only ever sees this interface, so TCP can be
/// replaced later by a UDP reliable layer or Steam sockets without touching the protocol or the simulation.
/// Nothing here blocks: hosts call <see cref="TryReceive"/> from their own loop.
/// </summary>
public interface IConnection : IDisposable
{
    /// <summary>False once the peer is gone and every message it sent has been read.</summary>
    bool IsOpen { get; }

    /// <summary>Queue a message for the peer. Does nothing if the connection is closed.</summary>
    void Send(byte[] message);

    /// <summary>Take the next received message, if any.</summary>
    bool TryReceive(out byte[] message);
}

/// <summary>Accepts incoming connections without blocking.</summary>
public interface IListener : IDisposable
{
    IConnection? Accept();
}

/// <summary>Shared receive queue and close handling for the concrete connections.</summary>
public abstract class QueueConnection : IConnection
{
    private readonly ConcurrentQueue<byte[]> _in = new();
    private volatile bool _closed;

    public bool IsOpen => !(_closed && _in.IsEmpty);

    protected bool IsClosed => _closed;
    protected void Enqueue(byte[] message) => _in.Enqueue(message);
    protected void MarkClosed() => _closed = true;

    public bool TryReceive(out byte[] message)
    {
        if (_in.TryDequeue(out var m)) { message = m; return true; }
        message = Array.Empty<byte>();
        return false;
    }

    public abstract void Send(byte[] message);
    public abstract void Dispose();
}

/// <summary>
/// In-process connections for tests, soak runs and the offline game mode. An optional virtual clock plus latency and jitter
/// reproduce a slow link: a message becomes readable once the clock reaches its delivery time, and order is always kept.
/// </summary>
public sealed class MemoryConnection : QueueConnection
{
    private sealed class Shared
    {
        public readonly Func<long> Clock;
        public readonly int Latency, Jitter;
        public Pcg32 Rng; // mutable struct: must not be readonly
        public bool Closed;
        public Shared(Func<long> clock, int latency, int jitter, ulong seed)
        {
            Clock = clock; Latency = latency; Jitter = jitter; Rng = Pcg32.Create(seed, 7);
        }
    }

    private struct Delayed { public long DeliverAt; public byte[] Data; }

    private readonly Shared _shared;
    private MemoryConnection _peer = null!;
    private readonly Queue<Delayed> _wire = new(); // messages sent to us that have not arrived yet
    private long _lastDelivery;

    private MemoryConnection(Shared shared) { _shared = shared; }

    /// <summary>Make a connected pair. Latency and jitter are in clock units (the harness uses ticks).</summary>
    public static void CreatePair(out MemoryConnection a, out MemoryConnection b, Func<long>? clock = null, int latency = 0, int jitter = 0, ulong seed = 1)
    {
        var shared = new Shared(clock ?? (() => 0), latency, jitter, seed);
        a = new MemoryConnection(shared);
        b = new MemoryConnection(shared);
        a._peer = b; b._peer = a;
    }

    public override void Send(byte[] message)
    {
        if (_shared.Closed) return;
        _peer.Receive(message);
    }

    private void Receive(byte[] message)
    {
        long now = _shared.Clock();
        long at = now + _shared.Latency + (_shared.Jitter > 0 ? (long)_shared.Rng.NextBounded((uint)_shared.Jitter + 1) : 0);
        if (at < _lastDelivery) at = _lastDelivery; // never reorder
        _lastDelivery = at;
        _wire.Enqueue(new Delayed { DeliverAt = at, Data = (byte[])message.Clone() });
        Flush();
    }

    /// <summary>Move messages whose delivery time has come into the readable queue. Called by the harness every clock step.</summary>
    public void Pump()
    {
        Flush();
        if (_shared.Closed) { MarkClosed(); }
    }

    private void Flush()
    {
        long now = _shared.Clock();
        while (_wire.Count > 0 && _wire.Peek().DeliverAt <= now) Enqueue(_wire.Dequeue().Data);
    }

    /// <summary>True when messages are still in flight to this end (not yet readable).</summary>
    public bool HasInFlight => _wire.Count > 0;

    public override void Dispose()
    {
        _shared.Closed = true;
        MarkClosed();
        _peer.MarkClosedFromPeer();
    }

    private void MarkClosedFromPeer()
    {
        // Anything still in flight is delivered immediately so the reader sees every message before the close.
        while (_wire.Count > 0) Enqueue(_wire.Dequeue().Data);
        MarkClosed();
    }
}

/// <summary>Collects connections made by <see cref="MemoryConnection"/> clients so a server can accept them like a socket listener.</summary>
public sealed class MemoryListener : IListener
{
    private readonly ConcurrentQueue<IConnection> _pending = new();
    private readonly List<MemoryConnection> _serverEnds = new();

    public IConnection? Accept() => _pending.TryDequeue(out var c) ? c : null;

    /// <summary>Create the client end of a new connection; the server end is queued for Accept.</summary>
    public MemoryConnection Connect(Func<long>? clock = null, int latency = 0, int jitter = 0, ulong seed = 1)
    {
        MemoryConnection.CreatePair(out var client, out var server, clock, latency, jitter, seed);
        _serverEnds.Add(server);
        _pending.Enqueue(server);
        return client;
    }

    /// <summary>Deliver delayed messages on every server-side end. Only needed when a latency was given to <see cref="Connect"/>.</summary>
    public void PumpServerEnds()
    {
        foreach (var end in _serverEnds) end.Pump();
    }

    public void Dispose() { }
}
