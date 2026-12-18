using System;
using System.Diagnostics;
using System.Threading;
using Reorg.Cli;
using Reorg.Content;
using Reorg.Net;

namespace Reorg.Tools.Commands;

/// <summary>One real-time bot player for a running server: the same bot the soak uses, over a real TCP connection.</summary>
internal static class BotCommand
{
    public static int Run(Args a)
    {
        string host = a.GetString("host", "127.0.0.1");
        int port = a.GetInt("port", 7777, 1, 65535);
        ulong seed = a.GetUlong("seed", 1);
        string name = a.GetString("name", "bot");
        double minutes = a.GetDouble("minutes", 0, 0, 100_000);
        string kind = a.GetString("kind", "random");
        ContentData content = Common.LoadContent(a);
        a.RejectUnused();

        BotKit kit = Common.KitFor(content);
        IBot bot = kind switch
        {
            "random" => new BotPlayer(seed, kit),
            "farm" when kit.CanFarm => new FarmBot(seed, kit),
            "farm" => throw new ArgException("this content has no farm buildings"),
            _ => throw new ArgException("--kind must be random or farm"),
        };
        Console.WriteLine($"bot '{name}' (seed {seed}) connecting to {host}:{port}");
        using var client = new LockstepClient(TcpConnection.Connect(host, port), content.Buildings, content.Recipes, content.Hash, name, content.Unlocks);
        var pacer = new ClientPacer();

        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };

        var clock = Stopwatch.StartNew();
        double last = 0, nextStatus = 10;
        bool announced = false;
        while (!cancel.IsCancellationRequested && (minutes <= 0 || clock.Elapsed.TotalMinutes < minutes))
        {
            double now = clock.Elapsed.TotalSeconds;
            int due = pacer.Advance(client, now - last);
            last = now;
            for (int i = 0; i < due; i++) bot.Think(client);

            if (client.Phase is ClientPhase.Rejected or ClientPhase.Desynced or ClientPhase.Closed) break;
            if (!announced && client.IsJoined) { Console.WriteLine($"joined as slot {client.Slot} at tick {client.Tick}"); announced = true; }
            if (now >= nextStatus)
            {
                Console.WriteLine($"tick {client.Tick}  sent {bot.Submitted}  stalls {client.StallCount}  buffered {client.BufferedTicks}  last hash {client.LastHashTick}:{client.LastHash}");
                nextStatus = now + 10;
            }
            Thread.Sleep(1);
        }

        switch (client.Phase)
        {
            case ClientPhase.Rejected:
                Console.WriteLine("the server turned this bot away: " + client.RejectReason);
                return 2;
            case ClientPhase.Desynced:
                Console.WriteLine("DESYNC: the server reported a hash mismatch at tick " + client.Mismatch?.Tick + ". The session is over.");
                return 2;
            case ClientPhase.Closed:
                Console.WriteLine("disconnected: " + client.Error);
                return 2;
            default:
                Console.WriteLine($"stopped at tick {client.Tick} after sending {bot.Submitted} commands.");
                return 0;
        }
    }
}
