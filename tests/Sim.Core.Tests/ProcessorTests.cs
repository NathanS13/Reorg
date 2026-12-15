using System;
using Syndicate.Sim;
using Xunit;

namespace Syndicate.Sim.Tests;

public class ProcessorTests
{
    private const ushort Belt = 1, Source = 2, Sink = 3, Splitter = 4, Processor = 5;

    private static readonly BuildingDef[] Defs =
    {
        default,
        new BuildingDef(Belt, 1, 1, true, BuildingKind.Belt),
        new BuildingDef(Source, 1, 1, true, BuildingKind.Source, 8),
        new BuildingDef(Sink, 1, 1, true, BuildingKind.Sink),
        new BuildingDef(Splitter, 1, 2, true, BuildingKind.Splitter),
        new BuildingDef(Processor, 2, 2, true, BuildingKind.Processor, 1),
    };

    private static readonly RecipeDef[] Recipes =
    {
        default,
        new RecipeDef(1, Processor, Item.Raw, 2, Item.Product, 1, 120),
    };

    private static uint seq = 9000;

    private static World NewWorld()
    {
        seq = 9000;
        var w = new World(1, 1, 5, Defs, Recipes);
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, w.Tick + 1, CommandType.PlayerJoin, 0) });
        return w;
    }

    private static void Put(World w, ushort type, int x, int y, int rot = 0)
    {
        uint dropped = w.DroppedCommands;
        w.Step(new[] { Command.Place(w.Tick, 0, ++seq, type, x, y, rot) });
        Assert.Equal(dropped, w.DroppedCommands);
    }

    private static void Run(World w, int ticks)
    {
        for (int i = 0; i < ticks; i++) w.Step(default);
    }

    /// <summary>source (2,5) -> processor (3..4, 5..6) -> belts (5..9, 5) -> sink (10,5)</summary>
    private static void Factory(World w, bool withOutput = true)
    {
        Put(w, Source, 2, 5);
        Put(w, Processor, 3, 5);
        if (!withOutput) return;
        for (int x = 5; x <= 9; x++) Put(w, Belt, x, 5);
        Put(w, Sink, 10, 5);
    }

    [Fact]
    public void ProcessorTurnsRawIntoProductAndNothingIsLost()
    {
        var w = NewWorld();
        Factory(w);
        Run(w, 2400);
        int pe = w.EntityAt(3, 5);
        int delivered = w.Entities.GetA(w.EntityAt(10, 5));
        Assert.InRange(delivered, 12, 20);

        // every raw item the source emitted is still in the buffer, was consumed into a batch, or became product
        int batches = delivered + w.CountItems() + w.MachineOutput(pe) + (w.MachineProgress(pe) > 0 ? 1 : 0);
        Assert.Equal((int)w.TotalEmitted, w.MachineInput(pe) + 2 * batches);
    }

    [Fact]
    public void ABatchTakesExactlyTheRecipeTicks()
    {
        var w = NewWorld();
        Factory(w, withOutput: false);
        int pe = w.EntityAt(3, 5);

        int guard = 0;
        while (w.MachineProgress(pe) == 0) { w.Step(default); Assert.True(++guard < 200, "never started"); }
        Assert.Equal(1, w.MachineProgress(pe));

        Run(w, 119);
        Assert.Equal(120, w.MachineProgress(pe));
        Assert.Equal(0, w.MachineOutput(pe));

        Run(w, 1);
        Assert.Equal(1, w.MachineOutput(pe));  // finished on the 120th tick after starting
    }

    [Fact]
    public void WithoutInputTheMachineIsStarved()
    {
        var w = NewWorld();
        Put(w, Processor, 3, 5);
        Run(w, 50);
        Assert.Equal(MachineStatus.StarvedInput, w.GetMachineStatus(w.EntityAt(3, 5)));
        Assert.Equal(0, w.MachineInput(w.EntityAt(3, 5)));
    }

    [Fact]
    public void WithNoOutputTheMachineFillsUpAndReportsBlocked()
    {
        var w = NewWorld();
        Factory(w, withOutput: false);
        Run(w, 3000);
        int pe = w.EntityAt(3, 5);
        Assert.Equal(MachineStatus.BlockedOutput, w.GetMachineStatus(pe));
        Assert.Equal(World.MachineBuffer, w.MachineOutput(pe));
        Assert.Equal(0, w.MachineProgress(pe));
    }

    [Fact]
    public void ABlockedMachineResumesWhenAnOutputAppears()
    {
        var w = NewWorld();
        Factory(w, withOutput: false);
        Run(w, 3000);
        int pe = w.EntityAt(3, 5);
        Assert.Equal(MachineStatus.BlockedOutput, w.GetMachineStatus(pe));

        for (int x = 5; x <= 9; x++) Put(w, Belt, x, 5);
        Put(w, Sink, 10, 5);
        Run(w, 600);
        Assert.True(w.MachineOutput(pe) < World.MachineBuffer);
        Assert.True(w.Entities.GetA(w.EntityAt(10, 5)) > 0);
    }

    [Fact]
    public void SourcesCanFeedAnyTileOfTheMachine()
    {
        var w = NewWorld();
        Put(w, Processor, 3, 5);
        Put(w, Source, 2, 6);   // also faces the processor (tile 3,6 belongs to it)
        Run(w, 100);
        Assert.True(w.MachineInput(w.EntityAt(3, 5)) > 0);
    }

    [Fact]
    public void ConfigureMachineValidatesTheRecipe()
    {
        var w = NewWorld();
        Put(w, Processor, 3, 5);
        Put(w, Belt, 8, 8);
        var machine = w.Entities.IdOf(w.EntityAt(3, 5));
        var belt = w.Entities.IdOf(w.EntityAt(8, 8));

        uint dropped = w.DroppedCommands;
        w.Step(new[] { new Command(w.Tick, 0, ++seq, CommandType.ConfigureMachine, machine.Index, machine.Generation, 99) });
        Assert.Equal(dropped + 1, w.DroppedCommands);   // unknown recipe

        w.Step(new[] { new Command(w.Tick, 0, ++seq, CommandType.ConfigureMachine, belt.Index, belt.Generation, 1) });
        Assert.Equal(dropped + 2, w.DroppedCommands);   // not a processor

        uint applied = w.AppliedCommands;
        w.Step(new[] { new Command(w.Tick, 0, ++seq, CommandType.ConfigureMachine, machine.Index, machine.Generation, 1) });
        Assert.Equal(applied + 1, w.AppliedCommands);
        Assert.Equal(1, w.MachineRecipe(w.EntityAt(3, 5)));
    }

    [Fact]
    public void OverlappingFootprintsAreRejected()
    {
        var w = NewWorld();
        Put(w, Processor, 3, 5);
        Assert.False(w.CanPlace(Processor, 4, 6, 0));  // overlaps (4,6)
        Assert.False(w.CanPlace(Belt, 4, 5, 0));
        Assert.True(w.CanPlace(Belt, 5, 5, 0));
    }

    [Fact]
    public void RemovingAMachineFreesItsTiles()
    {
        var w = NewWorld();
        Put(w, Processor, 3, 5);
        var id = w.Entities.IdOf(w.EntityAt(3, 5));
        w.Step(new[] { Command.Remove(w.Tick, 0, ++seq, id) });
        Assert.Equal(-1, w.EntityAt(4, 6));
        Assert.True(w.CanPlace(Processor, 3, 5, 0));
    }

    [Fact]
    public void MachinesAreDeterministicAndShowUpInTheEntityHash()
    {
        var a = NewWorld();
        var b = NewWorld();
        Factory(a);
        seq = 9000; // same sequence numbers for the second world's script
        Factory(b);
        Assert.Equal(a.ComputeHash(), b.ComputeHash());

        ulong before = a.ComputeHash().Entities;
        Run(a, 300); Run(b, 300);
        Assert.Equal(a.ComputeHash(), b.ComputeHash());
        Assert.NotEqual(before, a.ComputeHash().Entities);
    }
}
