using System;
using System.Collections.Generic;
using Syndicate.Sim;
using Xunit;

namespace Syndicate.Determinism.Tests;

public class ShuffleAndReplayTests
{
    /// <summary>A seeded bot: random mix of valid and invalid commands from several players. The bot RNG is separate from the world RNG.</summary>
    private static List<Command[]> MakeScript(ulong botSeed, int ticks)
    {
        var rng = Pcg32.Create(botSeed, 99);
        var script = new List<Command[]>();
        var seq = new uint[Avatars.MaxPlayers + 1];
        for (uint t = 0; t < ticks; t++)
        {
            var cmds = new List<Command>();
            if (t == 0)
                for (byte p = 0; p < 3; p++) cmds.Add(new Command(0, World.ServerPlayer, ++seq[Avatars.MaxPlayers], CommandType.PlayerJoin, p));
            else
            {
                int n = (int)rng.NextBounded(4);
                for (int i = 0; i < n; i++)
                {
                    byte p = (byte)rng.NextBounded(3);
                    uint s = ++seq[p];
                    switch (rng.NextBounded(4))
                    {
                        case 0: cmds.Add(Command.Place(t, p, s, (ushort)(1 + rng.NextBounded(3)), (int)rng.NextBounded(70), (int)rng.NextBounded(70), (int)rng.NextBounded(4))); break;
                        case 1: cmds.Add(Command.Remove(t, p, s, new EntityId((int)rng.NextBounded(20), 1))); break;
                        case 2: cmds.Add(Command.Rotate(t, p, s, new EntityId((int)rng.NextBounded(20), 1), (int)rng.NextBounded(4))); break;
                        default: cmds.Add(Command.Move(t, p, s, (int)rng.NextBounded(5) - 2, (int)rng.NextBounded(5) - 2)); break;
                    }
                }
            }
            script.Add(cmds.ToArray());
        }
        return script;
    }

    private static WorldHash Run(List<Command[]> script, Func<Command[], Command[]>? arrange = null)
    {
        var w = Helpers.NewWorld();
        foreach (var cmds in script) w.Step(arrange != null ? arrange(cmds) : cmds);
        return w.ComputeHash();
    }

    [Fact]
    public void SameScriptTwiceGivesSameHash()
    {
        var script = MakeScript(7, 2000);
        Assert.Equal(Run(script), Run(script));
    }

    [Fact]
    public void ArrivalOrderWithinATickDoesNotMatter()
    {
        var script = MakeScript(8, 2000);
        var shuffler = Pcg32.Create(555, 1);
        Command[] Shuffle(Command[] c)
        {
            var a = (Command[])c.Clone();
            for (int i = a.Length - 1; i > 0; i--)
            {
                int j = (int)shuffler.NextBounded((uint)(i + 1));
                (a[i], a[j]) = (a[j], a[i]);
            }
            return a;
        }
        Assert.Equal(Run(script), Run(script, Shuffle));
    }

    [Fact]
    public void DifferentScriptsGiveDifferentHashes()
    {
        Assert.NotEqual(Run(MakeScript(1, 500)).Full, Run(MakeScript(2, 500)).Full);
    }

    [Fact]
    public void ScriptActuallyExercisesTheWorld()
    {
        var w = Helpers.NewWorld();
        foreach (var cmds in MakeScript(7, 2000)) w.Step(cmds);
        Assert.True(w.Entities.AliveCount > 5, "bot should have placed buildings");
        Assert.True(w.DroppedCommands > 0, "bot should have issued some invalid commands");
        Assert.True(w.AppliedCommands > 100);
    }
}
