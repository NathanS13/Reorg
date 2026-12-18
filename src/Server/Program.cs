using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using Reorg.Cli;
using Reorg.Content;
using Reorg.Net;

namespace Reorg.Server;

/// <summary>
/// Headless lockstep server (M0 spec section 7). Orders player commands into ticks, broadcasts them and checks state hashes.
/// All the logic lives in <see cref="LockstepServer"/>; this file only reads options and runs the real-time loop.
/// </summary>
public static class Program
{
    private const string Usage = @"Reorg headless server

Usage: Server [options]
  --port N            TCP port to listen on (default 7777)
  --content FILE      game data file (default data/content.json)
  --chunks WxH        world size in 32x32-tile chunks (default 2x2)
  --seed N            world seed (default 1)
  --delay N           input delay in ticks (default 4)
  --max-players N     player slots, 1..5 (default 4)
  --replay FILE|none  where to record the session (default sessions/session-<time>.replay)
  --diag-dir DIR      where desync reports are written (default diag)
  --no-pause          keep ticking even when nobody is connected
  --quiet             no status line
  --help              this text

Stop with Ctrl+C: the replay is closed properly first.";

    public static int Main(string[] argv)
    {
        try
        {
            var args = new Args(argv, "help", "no-pause", "quiet");
            if (args.Has("help")) { Console.WriteLine(Usage); return 0; }
            return Run(args);
        }
        catch (ArgException e)
        {
            Console.Error.WriteLine("error: " + e.Message);
            Console.Error.WriteLine();
            Console.Error.WriteLine(Usage);
            return 1;
        }
        catch (ContentException e)
        {
            Console.Error.WriteLine("content error: " + e.Message);
            return 1;
        }
        catch (IOException e)
        {
            Console.Error.WriteLine("error: " + e.Message);
            return 1;
        }
        catch (SocketException e)
        {
            Console.Error.WriteLine("error: cannot listen on that port: " + e.Message);
            return 1;
        }
    }

    private static int Run(Args args)
    {
        int port = args.GetInt("port", 7777, 0, 65535);
        string contentPath = args.GetString("content", "data/content.json");
        var (chunksX, chunksY) = args.GetSize("chunks", 2, 2, 32);
        ulong seed = args.GetUlong("seed", 1);
        int delay = args.GetInt("delay", 4, 0, 600);
        int maxPlayers = args.GetInt("max-players", 4, 1, 5);
        string replayArg = args.GetString("replay", "");
        string diagDir = args.GetString("diag-dir", "diag");
        bool pause = !args.Has("no-pause");
        bool quiet = args.Has("quiet");
        args.RejectUnused();
        if (args.Positional.Count > 0) throw new ArgException("unexpected argument '" + args.Positional[0] + "'");

        ContentData content = ContentLoader.LoadFile(contentPath);
        var listener = new TcpListenerTransport(port); // first, so a busy port fails before any file is created

        Stream? replayStream = null;
        string? replayPath = null;
        if (!string.Equals(replayArg, "none", StringComparison.OrdinalIgnoreCase))
        {
            replayPath = replayArg.Length > 0 ? replayArg : Path.Combine("sessions", "session-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".replay");
            string? dir = Path.GetDirectoryName(Path.GetFullPath(replayPath));
            if (dir != null) Directory.CreateDirectory(dir);
            replayStream = new FileStream(replayPath, FileMode.Create, FileAccess.Write, FileShare.Read);
        }

        var options = new ServerOptions
        {
            ChunksX = chunksX, ChunksY = chunksY, Seed = seed,
            Defs = content.Buildings, Recipes = content.Recipes, Unlocks = content.Unlocks, ContentHash = content.Hash,
            InputDelay = delay, MaxPlayers = maxPlayers, PauseWhenEmpty = pause, StartingCash = content.StartingCash,
            ReplayStream = replayStream,
            Log = text => Console.WriteLine(DateTime.Now.ToString("HH:mm:ss") + "  " + text),
            DiagnosticSink = (name, body) =>
            {
                Directory.CreateDirectory(diagDir);
                string path = Path.Combine(diagDir, name);
                File.WriteAllText(path, body);
                Console.WriteLine("desync report written to " + Path.GetFullPath(path));
            },
        };

        using var server = new LockstepServer(options);
        server.AddListener(listener); // the server closes it

        Console.WriteLine("Reorg server on port " + listener.Port + ", world " + chunksX + "x" + chunksY + " chunks, seed " + seed
            + ", input delay " + delay + ", content hash " + content.Hash.ToString("X16"));
        Console.WriteLine(replayPath != null ? "Recording to " + Path.GetFullPath(replayPath) : "Not recording a replay.");
        Console.WriteLine("Press Ctrl+C to stop.");

        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };

        RunLoop(server, options, cancel.Token, quiet);
        Console.WriteLine("Shutting down at tick " + server.World.Tick + ".");
        return server.Halted ? 2 : 0;
    }

    /// <summary>Tick the server at its tick rate until asked to stop. Ticks that are late are run back to back, up to a cap.</summary>
    private static void RunLoop(LockstepServer server, ServerOptions options, CancellationToken stop, bool quiet)
    {
        var clock = Stopwatch.StartNew();
        var step = new FixedStep(options.TickRate);
        double last = 0, nextStatus = 10, nextFlush = 1, lastStatusAt = 0;
        uint ticksAtLastStatus = 0;

        while (!stop.IsCancellationRequested)
        {
            double now = clock.Elapsed.TotalSeconds;
            int due = step.Advance(now - last, 10);
            last = now;

            server.Poll();
            for (int i = 0; i < due; i++) server.Tick();

            if (now >= nextFlush) { server.FlushReplay(); nextFlush = now + 1; }
            if (!quiet && now >= nextStatus)
            {
                uint t = server.World.Tick;
                double rate = (t - ticksAtLastStatus) / (now - lastStatusAt);
                Console.WriteLine("tick " + t + "  players " + server.LiveClientCount + "  hashes checked " + server.HashesChecked
                    + "  (" + rate.ToString("F1") + " ticks/s)" + (server.Halted ? "  HALTED: " + server.HaltReason : ""));
                ticksAtLastStatus = t;
                lastStatusAt = now;
                nextStatus = now + 10;
            }
            Thread.Sleep(1);
        }
    }
}
