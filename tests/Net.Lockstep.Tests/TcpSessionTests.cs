using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Reorg.Net;
using Xunit;

namespace Reorg.Net.Tests;

/// <summary>The same protocol over real loopback sockets, driven by a real (if impatient) loop.</summary>
public class TcpSessionTests
{
    [Fact]
    public void Two_bots_stay_in_sync_over_real_sockets_and_a_third_joins_late()
    {
        var opts = NetKit.Options();
        var listener = new TcpListenerTransport(0, loopbackOnly: true);
        using var server = new LockstepServer(opts);
        server.AddListener(listener); // the server owns it and closes it

        var clients = new List<(string Name, LockstepClient Client, BotPlayer Bot)>();
        void Connect(string name, ulong botSeed)
        {
            var conn = TcpConnection.Connect("127.0.0.1", listener.Port);
            clients.Add((name, new LockstepClient(conn, opts.Defs, opts.Recipes, opts.ContentHash, name, opts.Unlocks), NetKit.Bot(botSeed)));
        }
        Connect("a", 100);
        Connect("b", 101);

        var sw = Stopwatch.StartNew();
        bool lateAdded = false, done = false;
        while (!done && sw.Elapsed.TotalSeconds < 90)
        {
            server.Poll();
            server.Tick();
            foreach (var (_, client, bot) in clients)
            {
                client.Poll();
                while (client.TryStep(countStall: false)) { }
                bot.Think(client);
            }
            if (!lateAdded && server.World.Tick >= 300) { Connect("late", 102); lateAdded = true; }
            done = lateAdded && server.World.Tick >= 700 && clients.All(c => c.Client.HashLog.Count >= 3);
            Thread.Sleep(1);
        }

        try
        {
            Assert.True(done, "session did not reach tick 700 in time (server tick " + server.World.Tick + ")");
            Assert.False(server.Halted);
            Assert.All(clients, c => Assert.True(c.Client.IsJoined, c.Name + " never joined"));
            Assert.Null(SimulatedSession.FindHashDisagreement(clients.Select(c => (c.Name, c.Client))));
            Assert.True(server.HashesChecked >= 5);
            Assert.Equal(3, server.LiveClientCount);
        }
        finally
        {
            foreach (var c in clients) c.Client.Dispose();
        }
    }

    [Fact]
    public void A_content_mismatch_is_reported_over_a_real_socket()
    {
        var opts = NetKit.Options();
        var listener = new TcpListenerTransport(0, loopbackOnly: true);
        using var server = new LockstepServer(opts);
        server.AddListener(listener);
        using var client = new LockstepClient(TcpConnection.Connect("127.0.0.1", listener.Port), opts.Defs, opts.Recipes, 1, "wrong", opts.Unlocks);

        var sw = Stopwatch.StartNew();
        while (client.Phase != ClientPhase.Rejected && sw.Elapsed.TotalSeconds < 20)
        {
            server.Poll();
            server.Tick();
            client.Poll();
            Thread.Sleep(1);
        }
        Assert.Equal(ClientPhase.Rejected, client.Phase);
        Assert.Contains("content", client.RejectReason);
    }
}
