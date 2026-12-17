using Reorg.Sim;
using Xunit;

namespace Reorg.Sim.Tests;

/// <summary>M1 step 6: harvesters and planters work the plots with no avatar involved.</summary>
public class FarmMachineTests
{
    private const ushort Plot = 1, Sink = 2, Harvester = 3, Planter = 4, Well = 5, Sprinkler = 6, Plot2 = 7, HarvesterSmall = 8;

    // seed cost, seed hours, grow hours, yield min, yield max, output item, grade, wilt hours
    private static readonly CropDef Crop = new(200, 1, 3, 2, 4, Item.Raw, 3, 4);
    private static readonly CropDef Crop2 = new(100, 1, 3, 3, 3, Item.Product, 5);   // needs no water, always yields 3

    private static readonly BuildingDef[] Defs =
    {
        default,
        new BuildingDef(Plot, 4, 4, false, BuildingKind.Plot, 0, 5000, Crop),
        new BuildingDef(Sink, 1, 1, true, BuildingKind.Sink),
        new BuildingDef(Harvester, 1, 1, true, BuildingKind.Harvester, 6, 6000, default, 10),
        new BuildingDef(Planter, 1, 1, false, BuildingKind.Planter, 6, 3500, default, 10),
        new BuildingDef(Well, 1, 1, false, BuildingKind.Well, 10, 3000),
        new BuildingDef(Sprinkler, 1, 1, false, BuildingKind.Sprinkler, 5, 800),
        new BuildingDef(Plot2, 4, 4, false, BuildingKind.Plot, 0, 5000, Crop2),
        new BuildingDef(HarvesterSmall, 1, 1, true, BuildingKind.Harvester, 2, 1000, default, 10),
    };

    private static uint seq = 60000;

    private static bool Do(World w, Command c)
    {
        uint dropped = w.DroppedCommands;
        w.Step(new[] { c });
        return w.DroppedCommands == dropped;
    }

    private static bool Place(World w, ushort type, int x, int y, int rot = 0) => Do(w, Command.Place(w.Tick, 0, ++seq, type, x, y, rot));
    private static void Run(World w, int ticks) { for (int i = 0; i < ticks; i++) w.Step(default); }

    /// <summary>Player 0 with the given cash, a plot at (14..17, 14..17), a sprinkler at (13, 15) and a well at (10, 15) that feeds it.</summary>
    private static World Farm(long cash = 1_000_000)
    {
        seq = 60000;
        var w = new World(1, 1, 3, Defs);
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, 1, CommandType.PlayerJoin, 0, (int)cash) });
        Assert.True(Place(w, Plot, 14, 14));
        Assert.True(Place(w, Sprinkler, 13, 15));
        Assert.True(Place(w, Well, 10, 15));
        return w;
    }

    private static int CountStage(World w, PlantStage stage, int x0 = 14, int y0 = 14)
    {
        int n = 0;
        for (int y = y0; y < y0 + 4; y++)
            for (int x = x0; x < x0 + 4; x++) if (w.PlantAt(x, y) == stage) n++;
        return n;
    }

    /// <summary>Plants every cell for free and runs until they are all ripe.</summary>
    private static void Ripen(World w)
    {
        Assert.Equal(16, w.PlantEverything());
        Run(w, 1600);
        Assert.Equal(16, CountStage(w, PlantStage.Ripe));
    }

    private static int SinkCount(World w, int x, int y) => w.SinkCount(w.EntityAt(x, y));
    private static int SinkGrades(World w, int x, int y) => w.SinkQualitySum(w.EntityAt(x, y));

    [Fact]
    public void AHarvesterEmptiesRipeCellsOntoWhatIsInFront()
    {
        var w = Farm();
        Ripen(w);
        Assert.True(Place(w, Sink, 19, 15));
        Assert.True(Place(w, Harvester, 18, 15, 0));   // facing +x: the sink is its output tile
        ulong rng = w.Rng(SystemId.Farming).State;

        Run(w, 800);

        Assert.Equal(16, CountStage(w, PlantStage.Empty));
        int items = SinkCount(w, 19, 15);
        Assert.InRange(items, 16 * 2, 16 * 4);
        Assert.Equal(items * 3, SinkGrades(w, 19, 15));                 // every flower keeps the crop's grade
        Assert.Equal(0, w.HarvesterItems(w.EntityAt(18, 15)));
        Assert.Equal(0, w.Avatars.CarryCount[0]);                       // nobody carried anything
        Assert.NotEqual(rng, w.Rng(SystemId.Farming).State);            // the yield drew from the farming stream
    }

    [Fact]
    public void AHarvesterWorksOneCellPerInterval()
    {
        var w = Farm();
        Ripen(w);
        Assert.True(Place(w, Sink, 19, 15));
        Assert.True(Place(w, Harvester, 18, 15, 0));
        Assert.Equal(15, CountStage(w, PlantStage.Ripe));   // it works on the tick it is placed

        Run(w, 9);
        Assert.Equal(15, CountStage(w, PlantStage.Ripe));
        Run(w, 1);
        Assert.Equal(14, CountStage(w, PlantStage.Ripe));
        Run(w, 10);
        Assert.Equal(13, CountStage(w, PlantStage.Ripe));
    }

    [Fact]
    public void AHarvesterWithNowhereToPutItemsFillsUpAndStops()
    {
        var w = Farm();
        Ripen(w);
        Assert.True(Place(w, Harvester, 18, 15, 0));    // nothing in front of it

        Run(w, 2000);
        int held = w.HarvesterItems(w.EntityAt(18, 15));
        Assert.InRange(held, 5, World.MachineBuffer);   // it only harvests while there is room for a full yield
        Assert.True(CountStage(w, PlantStage.Ripe) > 0);
        Assert.Equal(Item.Make(Item.Raw, 3), w.HarvesterItem(w.EntityAt(18, 15)));

        Assert.True(Place(w, Sink, 19, 15));            // a sink appears: everything drains and the rest gets harvested
        Run(w, 1000);
        Assert.Equal(0, CountStage(w, PlantStage.Ripe));
        Assert.Equal(0, w.HarvesterItems(w.EntityAt(18, 15)));
        Assert.True(SinkCount(w, 19, 15) >= held + 2);
    }

    [Fact]
    public void AHarvesterClearsWiltedPlantsWithoutAnyYield()
    {
        seq = 60000;
        var w = new World(1, 1, 3, Defs);
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, 1, CommandType.PlayerJoin, 0, 1_000_000) });
        Assert.True(Place(w, Plot, 14, 14));            // no well, no sprinkler
        Assert.Equal(16, w.PlantEverything());
        Run(w, 2100);
        Assert.Equal(16, CountStage(w, PlantStage.Wilted));

        Assert.True(Place(w, Sink, 19, 15));
        Assert.True(Place(w, Harvester, 18, 15, 0));
        ulong rng = w.Rng(SystemId.Farming).State;
        Run(w, 400);

        Assert.Equal(16, CountStage(w, PlantStage.Empty));
        Assert.Equal(0, SinkCount(w, 19, 15));
        Assert.Equal(rng, w.Rng(SystemId.Farming).State);   // clearing a dead plant draws nothing
    }

    [Fact]
    public void AHarvestersReachIsACircleOfWholeTiles()
    {
        var w = Farm();
        Ripen(w);
        Assert.True(Place(w, Sink, 11, 15));
        Assert.True(Place(w, HarvesterSmall, 12, 15, 2));   // radius 2, facing -x

        Run(w, 600);

        // from (12, 15) only (14, 15) is within 2 tiles: (14, 14) and (14, 16) are 2 across and 1 away, which is too far
        Assert.Equal(1, CountStage(w, PlantStage.Empty));
        Assert.Equal(PlantStage.Empty, w.PlantAt(14, 15));
        Assert.Equal(15, CountStage(w, PlantStage.Ripe));
    }

    [Fact]
    public void AHarvesterHoldsOneKindOfItemAtATime()
    {
        var w = Farm();
        Assert.True(Place(w, Plot2, 14, 19));
        Assert.Equal(32, w.PlantEverything());
        Run(w, 1600);
        Assert.Equal(16, CountStage(w, PlantStage.Ripe));
        Assert.Equal(16, CountStage(w, PlantStage.Ripe, 14, 19));

        Assert.True(Place(w, Harvester, 18, 18, 0));    // reaches both plots, nothing in front yet
        Run(w, 3000);
        Assert.Equal(Item.Make(Item.Raw, 3), w.HarvesterItem(w.EntityAt(18, 18)));   // the first plot in scan order came first
        Assert.Equal(16, CountStage(w, PlantStage.Ripe, 14, 19));                     // the second crop is not touched while hands are full

        Assert.True(Place(w, Sink, 19, 18));
        Run(w, 3000);
        Assert.Equal(0, CountStage(w, PlantStage.Ripe));
        Assert.Equal(0, CountStage(w, PlantStage.Ripe, 14, 19));

        // the first crop yields 2 to 4 items of grade 3, the second always 3 items of grade 5, 16 cells each
        int count = SinkCount(w, 19, 18);
        Assert.Equal(3 * count + 96, SinkGrades(w, 19, 18));   // grades = 3 * (count - 48) + 5 * 48
        Assert.InRange(count, 16 * 2 + 48, 16 * 4 + 48);
    }

    [Fact]
    public void APlanterSeedsOneEmptyCellPerIntervalAndPaysFromItsOwnersWallet()
    {
        var w = Farm();
        long before = w.Balance(0);
        Assert.True(Place(w, Planter, 18, 16));
        Assert.Equal(before - 3500 - 200, w.Balance(0));
        Assert.Equal(PlantStage.Seed, w.PlantAt(14, 14));     // the first cell in scan order, planted on the tick it was placed
        Assert.Equal(PlantStage.Empty, w.PlantAt(15, 14));

        Run(w, 9);
        Assert.Equal(PlantStage.Empty, w.PlantAt(15, 14));
        Run(w, 1);
        Assert.Equal(PlantStage.Seed, w.PlantAt(15, 14));

        Run(w, 1000);
        Assert.Equal(0, CountStage(w, PlantStage.Empty));
        Assert.Equal(before - 3500 - 16 * 200, w.Balance(0));  // it never plants a cell twice or charges for a full plot
    }

    [Fact]
    public void APlanterThatCannotPayLeavesTheCellEmpty()
    {
        var w = Farm(cash: 5000 + 800 + 3000 + 3500 + 450);   // exactly enough for two seeds after the buildings
        Assert.True(Place(w, Planter, 18, 16));
        Run(w, 600);

        Assert.Equal(14, CountStage(w, PlantStage.Empty));
        Assert.Equal(50, w.Balance(0));
    }

    [Fact]
    public void DemolishingAPlanterStopsItAndRefundsIt()
    {
        var w = Farm();
        long before = w.Balance(0);
        Assert.True(Place(w, Planter, 18, 16));
        Run(w, 20);                                             // planted on ticks 0, 10 and 20
        Assert.Equal(3, 16 - CountStage(w, PlantStage.Empty));

        Assert.True(Do(w, Command.Remove(w.Tick, 0, ++seq, w.Entities.IdOf(w.EntityAt(18, 16)))));
        Run(w, 500);

        Assert.Equal(3, 16 - CountStage(w, PlantStage.Empty));
        Assert.Equal(before - 3 * 200, w.Balance(0));           // the planter itself came back in full
    }

    [Fact]
    public void ABuiltFarmFeedsABeltWithNoAvatarAction()
    {
        var w = Farm();
        Assert.True(Place(w, Sink, 19, 15));
        Assert.True(Place(w, Harvester, 18, 15, 0));
        Assert.True(Place(w, Planter, 18, 16));
        uint applied = w.AppliedCommands;

        Run(w, 12_000);                                         // 24 game hours, nobody lifts a finger

        Assert.Equal(applied, w.AppliedCommands);               // no command was issued after the last building went down
        Assert.Equal(0u, w.DroppedCommands);
        int items = SinkCount(w, 19, 15);
        Assert.True(items >= 64, "expected at least two full harvests, got " + items);
        Assert.Equal(items * 3, SinkGrades(w, 19, 15));
        Assert.Equal(0, w.Avatars.CarryCount[0]);
        Assert.True(w.Balance(0) < 1_000_000 - 5000 - 800 - 3000 - 6000 - 3500 - 2 * 16 * 200 + 1);   // it kept buying seeds
    }

    [Fact]
    public void SavingAndLoadingMidFarmContinuesIdentically()
    {
        var w = Farm();
        Assert.True(Place(w, Sink, 19, 15));
        Assert.True(Place(w, Harvester, 18, 15, 0));
        Assert.True(Place(w, Planter, 18, 16));
        Run(w, 3037);                                            // plants at every stage, a harvester mid-cooldown

        World loaded = World.ReadSnapshot(w.SnapshotBytes(), Defs);
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());

        for (int i = 0; i < 4000; i++)
        {
            w.Step(default); loaded.Step(default);
            if (i % 100 == 0) Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
        }
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
        Assert.Equal(SinkCount(w, 19, 15), SinkCount(loaded, 19, 15));
        Assert.True(SinkCount(w, 19, 15) > 0);
    }
}
