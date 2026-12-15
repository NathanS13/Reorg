using System;
using System.Collections.Generic;
using Syndicate.Sim;
using Xunit;

namespace Syndicate.Determinism.Tests;

public class ShuffleTests
{
    private static List<Command[]> MakeScript(ulong botSeed, int ticks) => Helpers.MakeScript(botSeed, ticks);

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
