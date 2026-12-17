using System;
using System.IO;
using Reorg.Cli;
using Reorg.Content;
using Reorg.Tools.Commands;

namespace Reorg.Tools;

/// <summary>Console tools for the simulation (M0 spec section 8). One word picks the tool; everything after it is that tool's options.</summary>
public static class Program
{
    private const string Usage = @"Reorg simulation tools

Usage: Sim.Tools <command> [options]

  factory [--ticks N]                  run a small source -> processor -> belts -> sink chain and print its progress
  replay <file> [--stop TICK]          re-run a recorded session and check every recorded hash
  hashdiff <fileA> <fileB>             find the first tick where two replays disagree, and the commands around it
  soak [--minutes 60] [--players 4] [--join-at-minute 10] [--latency 2] [--jitter 2] [--seed 1]
       [--farm-bots N] [--cash CENTS] [--replay FILE] [--diag-dir DIR]
                                       bot players against a server on a virtual clock; fails on any hash mismatch.
                                       N of the bots play the economy (default: half of them), the rest throw random
                                       commands; CENTS overrides the content file's startingCash
  bot [--host 127.0.0.1] [--port 7777] [--seed 1] [--name bot] [--minutes 0] [--kind random|farm]
                                       one real-time bot player for a running server
  bench [--ticks 1200] [--warmup 5000] [--cells 1000] [--loops 24] [--plots 125] [--budget-ms 8]
                                       build a large factory and time the simulation
  economy [--minutes 50] [--bots 1] [--cash CENTS] [--seed 1]
                                       farm bots build and run the whole chain; one table row per game day, for tuning
  exit-review [--minutes 60] [--quick] [--report FILE]
                                       measure every M1 exit criterion and print PASS or FAIL for each

Common options: --content FILE (default data/content.json), --help.
Exit code: 0 success, 1 bad command line or unreadable input, 2 the check failed.";

    // A copy of everything a run prints goes to sessions/last-run.txt (overwritten each time); the console is only a window onto it.
    private static void KeepCopyOfOutput()
    {
        try
        {
            Directory.CreateDirectory("sessions");
            var file = new StreamWriter(Path.Combine("sessions", "last-run.txt"), false) { AutoFlush = true };
            Console.SetOut(new TeeWriter(Console.Out, file));
        }
        catch (Exception)
        {
            // only a convenience: a read-only folder must not stop the tool
        }
    }

    public static int Main(string[] argv)
    {
        if (argv.Length == 0)
        {
            Console.Error.WriteLine(Usage);
            return 1;
        }
        if (argv[0] is "help" or "--help" or "-h")
        {
            Console.WriteLine(Usage);
            return 0;
        }

        KeepCopyOfOutput();
        string command = argv[0];
        string[] rest = new string[argv.Length - 1];
        Array.Copy(argv, 1, rest, 0, rest.Length);
        try
        {
            var args = new Args(rest, "help", "quick");
            if (args.Has("help")) { Console.WriteLine(Usage); return 0; }
            return command switch
            {
                "factory" => FactoryCommand.Run(args),
                "replay" => ReplayCommands.Replay(args),
                "hashdiff" => ReplayCommands.HashDiff(args),
                "soak" => SoakCommand.Run(args),
                "bot" => BotCommand.Run(args),
                "bench" => BenchCommand.Run(args),
                "economy" => EconomyCommand.Run(args),
                "exit-review" => ExitReviewCommand.Run(args),
                _ => throw new ArgException("unknown command '" + command + "'"),
            };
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
        catch (InvalidDataException e)
        {
            Console.Error.WriteLine("error: the file is not valid: " + e.Message);
            return 1;
        }
        catch (IOException e)
        {
            Console.Error.WriteLine("error: " + e.Message);
            return 1;
        }
    }
}
