using System;
using System.Collections.Generic;
using System.IO;
using Syndicate.Content;
using Syndicate.Sim;

namespace Syndicate.Determinism.Tests;

internal static class Helpers
{
    /// <summary>The shipped content: belts, source, sink, splitter and processor with real behaviour.</summary>
    public static readonly ContentData Content = ContentLoader.LoadFile(Path.Combine(AppContext.BaseDirectory, "data", "content.json"));

    public const int Players = 3;
    public const int BuildingTypes = 5;

    public static World NewWorld(ulong seed = 1234) => Content.CreateWorld(2, 2, seed);

    /// <summary>
    /// A seeded bot script: a random mix of valid and invalid commands from several players, one command list per tick.
    /// The bot RNG is separate from the world RNG. Command ticks match the world tick when run from a fresh world.
    /// </summary>
    public static List<Command[]> MakeScript(ulong botSeed, int ticks)
    {
        var rng = Pcg32.Create(botSeed, 99);
        var script = new List<Command[]>();
        var seq = new uint[Avatars.MaxPlayers + 1];
        for (uint t = 0; t < ticks; t++)
        {
            var cmds = new List<Command>();
            if (t == 1)
            {
                // A fixed factory for player 0 so belts, a processor and a sink always run: source -> processor -> belts -> sink.
                // Random removes and rotates never target entity indices 0..9, so it survives the whole script.
                void Fixed(ushort type, int x, int y) => cmds.Add(Command.Place(t, 0, ++seq[0], type, x, y, 0));
                Fixed(Content.BuildingId("source"), 2, 5);
                Fixed(Content.BuildingId("processor"), 3, 5);
                for (int x = 5; x <= 9; x++) Fixed(Content.BuildingId("belt"), x, 5);
                Fixed(Content.BuildingId("sink"), 10, 5);
            }
            if (t == 0)
            {
                for (byte p = 0; p < Players; p++) cmds.Add(new Command(0, World.ServerPlayer, ++seq[Avatars.MaxPlayers], CommandType.PlayerJoin, p));
            }
            else
            {
                int n = (int)rng.NextBounded(4);
                for (int i = 0; i < n; i++)
                {
                    byte p = (byte)rng.NextBounded(Players);
                    uint s = ++seq[p];
                    ushort type = (ushort)(1 + rng.NextBounded(BuildingTypes));
                    switch (rng.NextBounded(5))
                    {
                        case 0:
                        case 1: cmds.Add(Command.Place(t, p, s, type, (int)rng.NextBounded(70), (int)rng.NextBounded(70), (int)rng.NextBounded(4))); break;
                        case 2: cmds.Add(Command.Remove(t, p, s, new EntityId(10 + (int)rng.NextBounded(60), 1))); break;
                        case 3: cmds.Add(Command.Rotate(t, p, s, new EntityId(10 + (int)rng.NextBounded(60), 1), (int)rng.NextBounded(4))); break;
                        default: cmds.Add(Command.Move(t, p, s, (int)rng.NextBounded(5) - 2, (int)rng.NextBounded(5) - 2)); break;
                    }
                }
            }
            script.Add(cmds.ToArray());
        }
        return script;
    }

    /// <summary>Run script[from..to) on the world, one batch per tick.</summary>
    public static void Run(World w, List<Command[]> script, int from, int to)
    {
        for (int t = from; t < to; t++) w.Step(script[t]);
    }

    /// <summary>Record a session the way the server does: every batch, plus the state hash every 60 ticks.</summary>
    public static byte[] Record(List<Command[]> script, int ticks, int snapshotAt = -1)
    {
        var w = NewWorld();
        var header = new ReplayHeader { ContentHash = Content.Hash, Seed = 1234, ChunksX = 2, ChunksY = 2 };
        int start = 0;
        if (snapshotAt >= 0)
        {
            Run(w, script, 0, snapshotAt);
            header.Snapshot = w.SnapshotBytes();
            header.StartTick = w.Tick;
            start = snapshotAt;
        }
        var ms = new MemoryStream();
        using (var rw = new ReplayWriter(ms, header, leaveOpen: true))
        {
            if (w.Tick % 60 == 0) rw.WriteHash(w.Tick, w.ComputeHash());
            for (int t = start; t < ticks; t++)
            {
                rw.WriteBatch(w.Tick, script[t]);
                w.Step(script[t]);
                if (w.Tick % 60 == 0) rw.WriteHash(w.Tick, w.ComputeHash());
            }
        }
        return ms.ToArray();
    }
}
