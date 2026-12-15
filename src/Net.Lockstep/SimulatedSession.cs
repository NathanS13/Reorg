using System;
using System.Collections.Generic;
using Syndicate.Sim;

namespace Syndicate.Net;

public sealed class SimClient
{
    public readonly string Name;
    public readonly LockstepClient Client;
    public readonly MemoryConnection Connection;
    public readonly BotPlayer? Bot;
    public SimClient(string name, LockstepClient client, MemoryConnection connection, BotPlayer? bot)
    {
        Name = name; Client = client; Connection = connection; Bot = bot;
    }
}

/// <summary>
/// A server and any number of clients in one process, driven by a virtual clock: one call to <see cref="Step"/> is one tick of
/// time for everyone, with optional latency and jitter on every link. Because no real time is involved, a 60-minute session
/// runs as fast as the simulations can step. Used by the networking tests, the soak tool and the exit review.
/// </summary>
public sealed class SimulatedSession : IDisposable
{
    private readonly MemoryListener _listener = new();
    private readonly int _latency, _jitter;
    private ulong _netSeed;
    private readonly ServerOptions _options;

    public LockstepServer Server { get; }
    public List<SimClient> Clients { get; } = new();
    public long Now { get; private set; }

    /// <summary>Most extra ticks a client may run in one step while catching up (joiners run at "maximum speed", capped).</summary>
    public int CatchUpCap { get; set; } = 64;

    public SimulatedSession(ServerOptions options, int latencyTicks = 0, int jitterTicks = 0, ulong netSeed = 1)
    {
        _options = options;
        _latency = latencyTicks; _jitter = jitterTicks; _netSeed = netSeed;
        Server = new LockstepServer(options);
        Server.AddListener(_listener);
    }

    /// <summary>Open a connection to the server without wrapping it in a client. Tests use it to play a misbehaving peer.</summary>
    public MemoryConnection ConnectRaw() => _listener.Connect(() => Now, _latency, _jitter, _netSeed++);

    public SimClient AddClient(string name, BotPlayer? bot = null, ulong? contentHash = null)
    {
        MemoryConnection conn = ConnectRaw();
        var client = new LockstepClient(conn, _options.Defs, _options.Recipes, contentHash ?? _options.ContentHash, name);
        var sim = new SimClient(name, client, conn, bot);
        Clients.Add(sim);
        return sim;
    }

    /// <summary>Simulate a dropped connection: the client end closes and the server notices on its next poll.</summary>
    public void Disconnect(SimClient c)
    {
        c.Connection.Dispose();
        Clients.Remove(c);
    }

    /// <summary>One tick of virtual time for the server and every client.</summary>
    public void Step()
    {
        Now++;
        _listener.PumpServerEnds();
        foreach (var c in Clients) c.Connection.Pump();

        Server.Poll();
        Server.Tick();

        foreach (var c in Clients)
        {
            c.Client.Poll();
            if (!c.Client.IsLive) continue;
            c.Client.TryStep();
            int extra = c.Client.CatchUpTicks(CatchUpCap);
            for (int i = 0; i < extra; i++) c.Client.TryStep(countStall: false);
            c.Bot?.Think(c.Client);
        }
    }

    public void Run(long ticks)
    {
        for (long i = 0; i < ticks; i++) Step();
    }

    /// <summary>
    /// Compare every hash each client reported with every hash the others reported at the same tick.
    /// Returns null if all agree, otherwise a description of the first disagreement.
    /// </summary>
    public string? FindHashDisagreement()
    {
        var list = new List<(string Name, LockstepClient Client)>();
        foreach (var c in Clients) list.Add((c.Name, c.Client));
        return FindHashDisagreement(list);
    }

    public static string? FindHashDisagreement(IEnumerable<(string Name, LockstepClient Client)> clients)
    {
        var seen = new Dictionary<uint, (WorldHash Hash, string Who)>();
        foreach (var (name, client) in clients)
            foreach (var h in client.HashLog)
            {
                if (seen.TryGetValue(h.Tick, out var prev))
                {
                    if (!prev.Hash.Equals(h.Hash))
                        return "tick " + h.Tick + ": " + prev.Who + " and " + name + " differ in " + (prev.Hash.FirstDifference(h.Hash) ?? "full");
                }
                else seen[h.Tick] = (h.Hash, name);
            }
        return null;
    }

    public void Dispose()
    {
        foreach (var c in Clients) c.Client.Dispose();
        Server.Dispose();
    }
}
