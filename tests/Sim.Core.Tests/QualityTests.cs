using Reorg.Sim;
using Xunit;

namespace Reorg.Sim.Tests;

/// <summary>M1 step 3: items carry a quality grade, belts and splitters keep it, processors blend it, sinks add it up.</summary>
public class QualityTests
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

    private static uint seq = 20000;

    private static World NewWorld()
    {
        seq = 20000;
        var w = new World(1, 1, 9, Defs, Recipes);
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

    /// <summary>Keeps trying until the tile takes the item (a belt only takes one when its first slot is free).</summary>
    private static void Feed(World w, int x, int y, int quality)
    {
        int item = Item.Make(Item.Raw, quality);
        for (int guard = 0; !w.PutItem(x, y, 0, 0, item); guard++)
        {
            Assert.True(guard < 200, "the tile never took the item");
            w.Step(default);
        }
    }

    /// <summary>processor (3..4, 5..6) facing +x -> belts (5..9, 5) -> sink (10, 5)</summary>
    private static void Factory(World w)
    {
        Put(w, Processor, 3, 5);
        for (int x = 5; x <= 9; x++) Put(w, Belt, x, 5);
        Put(w, Sink, 10, 5);
    }

    [Fact]
    public void ItemsPackATypeAndAQualityIntoOneInt()
    {
        Assert.Equal(Item.Raw, Item.Make(Item.Raw, Item.Ungraded));   // ungraded is exactly what M0 made
        int gold = Item.Make(Item.Product, 5);
        Assert.Equal(Item.Product, Item.TypeOf(gold));
        Assert.Equal(5, Item.QualityOf(gold));
        Assert.Equal(5, Item.VariantOf(gold));                        // the old name for the same byte
        Assert.NotEqual(0, gold);
        Assert.Equal(3, Item.GradeOf(Item.Make(Item.Raw, 3)));
        Assert.Equal(Item.MaxQuality, Item.GradeOf(Item.Make(Item.Raw, 200)));
    }

    [Fact]
    public void BeltsCarryTheGradeUnchanged()
    {
        var w = NewWorld();
        for (int x = 3; x <= 9; x++) Put(w, Belt, x, 5);
        Put(w, Sink, 10, 5);
        int[] grades = { 1, 2, 3, 4, 5, 5, 4, 3, 2, 1 };
        foreach (int g in grades) Feed(w, 3, 5, g);
        Run(w, 600);
        int sink = w.EntityAt(10, 5);
        Assert.Equal(10, w.SinkCount(sink));
        Assert.Equal(30, w.SinkQualitySum(sink));
        Assert.Equal(0, w.CountItems());
    }

    [Fact]
    public void SplittersKeepTheGradeToo()
    {
        var w = NewWorld();
        Put(w, Belt, 3, 5, 0);
        Put(w, Splitter, 4, 5, 0);   // covers (4,5) and (4,6)
        Put(w, Belt, 5, 5, 0);
        Put(w, Belt, 5, 6, 0);
        Put(w, Sink, 6, 5);
        Put(w, Sink, 6, 6);
        int total = 0;
        for (int i = 0; i < 20; i++) { int g = 1 + i % 5; total += g; Feed(w, 3, 5, g); }
        Run(w, 800);
        int a = w.EntityAt(6, 5), b = w.EntityAt(6, 6);
        Assert.Equal(20, w.SinkCount(a) + w.SinkCount(b));
        Assert.Equal(total, w.SinkQualitySum(a) + w.SinkQualitySum(b));
        Assert.True(w.SinkCount(a) > 0 && w.SinkCount(b) > 0);
    }

    [Theory]
    [InlineData(2, 4, 3)]
    [InlineData(5, 5, 5)]
    [InlineData(1, 1, 1)]
    [InlineData(0, 0, 0)]    // ungraded in, ungraded out
    [InlineData(1, 2, 2)]    // 1.5 rounds up
    [InlineData(2, 3, 3)]
    [InlineData(4, 5, 5)]
    [InlineData(0, 3, 2)]
    public void AProcessorBlendsTheGradesOfItsInputs(int first, int second, int expected)
    {
        var w = NewWorld();
        Put(w, Processor, 3, 5);
        int pe = w.EntityAt(3, 5);
        Feed(w, 3, 5, first);
        Feed(w, 3, 5, second);
        Run(w, 200);
        Assert.Equal(1, w.MachineOutput(pe));
        Assert.Equal(expected, w.MachineOutputQualitySum(pe));
        Assert.Equal(0, w.MachineInput(pe));
        Assert.Equal(0, w.MachineInputQualitySum(pe));
        Assert.Equal(0, w.MachineBatchQuality(pe));
    }

    [Fact]
    public void AMixedBufferSharesItsGradeBetweenBatches()
    {
        var w = NewWorld();
        Put(w, Processor, 3, 5);
        int pe = w.EntityAt(3, 5);
        foreach (int g in new[] { 1, 1, 5, 5 }) Feed(w, 3, 5, g);
        Run(w, 5);
        Assert.Equal(3, w.MachineBatchQuality(pe));       // the first batch takes half of the sum 12
        Assert.Equal(6, w.MachineInputQualitySum(pe));    // and leaves the other half behind
        Run(w, 400);
        Assert.Equal(2, w.MachineOutput(pe));
        Assert.Equal(6, w.MachineOutputQualitySum(pe));   // two items of grade 3
    }

    [Fact]
    public void TheGradeReachesTheSinkThroughAMachine()
    {
        var w = NewWorld();
        Factory(w);
        for (int i = 0; i < 6; i++) Feed(w, 3, 5, 4);
        Run(w, 2000);
        int sink = w.EntityAt(10, 5);
        Assert.Equal(3, w.SinkCount(sink));
        Assert.Equal(12, w.SinkQualitySum(sink));        // three products, each grade 4
        Assert.Equal(0, w.CountItems());
    }

    [Fact]
    public void UngradedItemsStayUngraded()
    {
        var w = NewWorld();
        Factory(w);
        for (int i = 0; i < 6; i++) Feed(w, 3, 5, Item.Ungraded);
        Run(w, 2000);
        int sink = w.EntityAt(10, 5);
        Assert.Equal(3, w.SinkCount(sink));
        Assert.Equal(0, w.SinkQualitySum(sink));
    }

    [Fact]
    public void GradeSumsNeverLeaveTheirBitFieldsWhateverIsFedIn()
    {
        var w = NewWorld();
        Factory(w);
        Pcg32 rng = Pcg32.ForSystem(123, 0);
        int pe = w.EntityAt(3, 5);
        for (int t = 0; t < 30_000; t++)
        {
            if (rng.NextBounded(3) == 0) w.PutItem(3, 5, 0, 0, Item.Make(Item.Raw, (int)rng.NextBounded(6)));
            if (rng.NextBounded(500) == 0) w.PutItem(3, 5, 0, 0, Item.Make(Item.Raw, 200)); // out-of-range grades count as the top tier
            w.Step(default);

            int inn = w.MachineInput(pe), outn = w.MachineOutput(pe);
            Assert.InRange(inn, 0, World.MachineBuffer);
            Assert.InRange(outn, 0, World.MachineBuffer);
            Assert.InRange(w.MachineInputQualitySum(pe), 0, Item.MaxQuality * inn);
            Assert.InRange(w.MachineOutputQualitySum(pe), 0, Item.MaxQuality * outn);
            Assert.InRange(w.MachineBatchQuality(pe), 0, Item.MaxQuality);
            if (w.MachineProgress(pe) == 0) Assert.Equal(0, w.MachineBatchQuality(pe));
            Assert.Equal(1, w.MachineRecipe(pe));
        }
        int sink = w.EntityAt(10, 5);
        Assert.True(w.SinkCount(sink) > 100);
        Assert.InRange(w.SinkQualitySum(sink), 0, Item.MaxQuality * w.SinkCount(sink));
    }

    [Fact]
    public void ChangingTheRecipeClearsTheGradeSums()
    {
        var w = NewWorld();
        Put(w, Processor, 3, 5);
        int pe = w.EntityAt(3, 5);
        Feed(w, 3, 5, 4);
        Assert.Equal(4, w.MachineInputQualitySum(pe));
        EntityId id = w.Entities.IdOf(pe);
        w.Step(new[] { new Command(w.Tick, 0, ++seq, CommandType.ConfigureMachine, id.Index, id.Generation, 1) });
        Assert.Equal(0, w.MachineInputQualitySum(pe));
        Assert.Equal(0, w.MachineInput(pe));
    }

    [Fact]
    public void GradesSurviveSaveAndLoad()
    {
        var w = NewWorld();
        Factory(w);
        for (int i = 0; i < 6; i++) Feed(w, 3, 5, 1 + i % 5);
        Run(w, 150);   // part way through a batch, items on the belt

        World loaded = World.ReadSnapshot(w.SnapshotBytes(), Defs, Recipes);
        int pe = w.EntityAt(3, 5);
        Assert.Equal(w.MachineInputQualitySum(pe), loaded.MachineInputQualitySum(pe));
        Assert.Equal(w.MachineBatchQuality(pe), loaded.MachineBatchQuality(pe));
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());

        for (int i = 0; i < 2000; i++)
        {
            w.Step(default);
            loaded.Step(default);
            if (i % 100 == 0) Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
        }
        int sink = w.EntityAt(10, 5);
        Assert.Equal(w.SinkQualitySum(sink), loaded.SinkQualitySum(sink));
        Assert.Equal(3, w.SinkCount(sink));
    }
}
