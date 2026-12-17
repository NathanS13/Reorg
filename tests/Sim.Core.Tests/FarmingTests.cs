using System.Collections.Generic;
using Reorg.Sim;
using Xunit;

namespace Reorg.Sim.Tests;

/// <summary>M1 step 4: plots, plants, growth by the hour, and the hand actions plant, harvest and deposit.</summary>
public class FarmingTests
{
    private const ushort Plot = 1, Belt = 2, Sink = 3, Processor = 4, Plot2 = 5;

    // seed cost, seed hours, grow hours, yield min, yield max, output item, grade
    private static readonly CropDef Crop = new(200, 2, 6, 2, 4, Item.Raw, 3);
    private static readonly CropDef Crop2 = new(100, 1, 3, 1, 1, Item.Product, 2);

    private static readonly BuildingDef[] Defs =
    {
        default,
        new BuildingDef(Plot, 4, 4, false, BuildingKind.Plot, 0, 5000, Crop),
        new BuildingDef(Belt, 1, 1, true, BuildingKind.Belt),
        new BuildingDef(Sink, 1, 1, true, BuildingKind.Sink),
        new BuildingDef(Processor, 2, 2, true, BuildingKind.Processor, 1),
        new BuildingDef(Plot2, 4, 4, false, BuildingKind.Plot, 0, 0, Crop2),
    };

    private static readonly RecipeDef[] Recipes =
    {
        default,
        new RecipeDef(1, Processor, Item.Raw, 2, Item.Product, 1, 120),
    };

    private static uint seq = 40000;

    private static bool Do(World w, Command c)
    {
        uint dropped = w.DroppedCommands;
        w.Step(new[] { c });
        return w.DroppedCommands == dropped;
    }

    private static bool Plant(World w, int x, int y) => Do(w, Command.Plant(w.Tick, 0, ++seq, x, y));
    private static bool Harvest(World w, int x, int y) => Do(w, Command.HarvestCell(w.Tick, 0, ++seq, x, y));
    private static bool Deposit(World w, int x, int y) => Do(w, Command.DepositCarried(w.Tick, 0, ++seq, x, y));

    private static void Run(World w, int ticks)
    {
        for (int i = 0; i < ticks; i++) w.Step(default);
    }

    private static void RunTo(World w, uint tick)
    {
        while (w.Tick < tick) w.Step(default);
    }

    /// <summary>
    /// One player (slot 0, 100,000 cents) standing at (16, 16) with: plot (14..17, 14..17), plot2 (14..17, 18..21),
    /// processor (18..19, 16..17) and sink (18, 14). All of the first rows are within the avatar's reach.
    /// </summary>
    private static World Setup(int cash = 100_000)
    {
        seq = 40000;
        var w = new World(1, 1, 3, Defs, Recipes);
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, 1, CommandType.PlayerJoin, 0, cash) });
        Assert.True(Do(w, Command.Place(w.Tick, 0, ++seq, Plot, 14, 14)));
        Assert.True(Do(w, Command.Place(w.Tick, 0, ++seq, Plot2, 14, 18)));
        Assert.True(Do(w, Command.Place(w.Tick, 0, ++seq, Processor, 18, 16)));
        Assert.True(Do(w, Command.Place(w.Tick, 0, ++seq, Sink, 18, 14)));
        return w;
    }

    private static void GrowUntilRipe(World w) => RunTo(w, 3100);   // everything planted before tick 500 is ripe at tick 3001

    [Fact]
    public void PlantingChargesTheSeedAndStartsAsASeed()
    {
        var w = Setup();
        long before = w.Balance(0);
        Assert.True(Plant(w, 15, 15));
        Assert.Equal(before - 200, w.Balance(0));
        Assert.Equal(PlantStage.Seed, w.PlantAt(15, 15));
        Assert.Equal(3, w.PlantQualityAt(15, 15));
        Assert.Equal(0, w.PlantHoursAt(15, 15));

        Assert.False(Plant(w, 15, 15));   // already planted
        Assert.False(Plant(w, 5, 5));     // no plot there
        Assert.False(Plant(w, 18, 16));   // a machine, not a plot
        Assert.Equal(before - 200, w.Balance(0));
    }

    [Fact]
    public void PlantingWithoutTheMoneyIsDropped()
    {
        var w = Setup(5100);              // exactly enough for the plot, with 100 over
        Assert.Equal(100, w.Balance(0));
        Assert.False(Plant(w, 15, 15));
        Assert.Equal(PlantStage.Empty, w.PlantAt(15, 15));
        Assert.Equal(100, w.Balance(0));
    }

    [Fact]
    public void APlantGrowsAndRipensOnTheHour()
    {
        var w = Setup();
        uint t0 = w.Tick;
        Assert.NotEqual(0u, t0 % (uint)GameClock.TicksPerHour);
        Assert.True(Plant(w, 15, 15));
        uint firstHour = (t0 / (uint)GameClock.TicksPerHour + 1) * (uint)GameClock.TicksPerHour;
        uint H(int n) => firstHour + (uint)((n - 1) * GameClock.TicksPerHour);   // the tick on which the n-th hour is added

        RunTo(w, H(2));                                  // the second hour has not been added yet
        Assert.Equal(PlantStage.Seed, w.PlantAt(15, 15));
        Assert.Equal(1, w.PlantHoursAt(15, 15));
        Run(w, 1);                                       // now it has: SeedHours = 2
        Assert.Equal(PlantStage.Growing, w.PlantAt(15, 15));
        Assert.Equal(2, w.PlantHoursAt(15, 15));

        RunTo(w, H(6));
        Assert.Equal(PlantStage.Growing, w.PlantAt(15, 15));
        Assert.Equal(5, w.PlantHoursAt(15, 15));
        Run(w, 1);                                       // GrowHours = 6
        Assert.Equal(PlantStage.Ripe, w.PlantAt(15, 15));
        Assert.Equal(6, w.PlantHoursAt(15, 15));

        Run(w, 3 * GameClock.TicksPerHour);              // a ripe plant waits; it does not grow on
        Assert.Equal(PlantStage.Ripe, w.PlantAt(15, 15));
        Assert.Equal(6, w.PlantHoursAt(15, 15));
    }

    [Fact]
    public void HarvestNeedsARipePlantAndGivesTheCropToTheAvatar()
    {
        var w = Setup();
        Assert.True(Plant(w, 15, 15));
        ulong rngBefore = w.Rng(SystemId.Farming).State;
        Assert.False(Harvest(w, 15, 15));                      // still a seed
        Assert.False(Harvest(w, 14, 14));                      // nothing planted there
        Assert.Equal(rngBefore, w.Rng(SystemId.Farming).State); // refused harvests do not touch the random stream

        GrowUntilRipe(w);
        Assert.Equal(PlantStage.Ripe, w.PlantAt(15, 15));
        Assert.True(Harvest(w, 15, 15));
        Assert.NotEqual(rngBefore, w.Rng(SystemId.Farming).State);

        Assert.InRange((int)w.Avatars.CarryCount[0], 2, 4);
        Assert.Equal(Item.Make(Item.Raw, 3), w.Avatars.CarryItem[0]);
        Assert.Equal(PlantStage.Empty, w.PlantAt(15, 15));
        Assert.Equal(0, w.PlantQualityAt(15, 15));

        Assert.False(Harvest(w, 15, 15));                      // nothing left to take
        Assert.True(Plant(w, 15, 15));                         // and the cell can be planted again
    }

    [Fact]
    public void HandActionsNeedTheAvatarWithinReach()
    {
        var w = Setup();
        Assert.True(Plant(w, 15, 15));
        GrowUntilRipe(w);

        Do(w, Command.Move(w.Tick, 0, ++seq, 1, 0));
        Run(w, 130);                                           // about 9.75 tiles east
        Do(w, Command.Move(w.Tick, 0, ++seq, 0, 0));
        Assert.False(Plant(w, 14, 14));
        Assert.False(Harvest(w, 15, 15));

        Do(w, Command.Move(w.Tick, 0, ++seq, -1, 0));
        Run(w, 130);
        Do(w, Command.Move(w.Tick, 0, ++seq, 0, 0));
        Assert.True(Harvest(w, 15, 15));                       // back within reach
        Assert.True(Plant(w, 14, 14));
    }

    [Fact]
    public void ReachIsThreeAndAHalfTilesToTheCentreOfTheTile()
    {
        var w = Setup();                                       // the avatar stands at (16.0, 16.0)
        Assert.True(Do(w, Command.Place(w.Tick, 0, ++seq, Plot2, 10, 14)));   // a plot west of the first one: x 10..13
        Assert.True(Plant(w, 12, 15));                         // centre x 12.5 is 3.5 away: just inside
        Assert.True(Plant(w, 13, 15));
        Assert.False(Plant(w, 11, 15));                        // centre x 11.5 is 4.5 away: out of reach
        Assert.Equal(PlantStage.Empty, w.PlantAt(11, 15));
    }

    [Fact]
    public void HandsHoldOneKindOfItemAtATime()
    {
        var w = Setup();
        Assert.True(Plant(w, 15, 18));                         // crop 2 (item Product, grade 2)
        Assert.True(Plant(w, 15, 15));                         // crop 1 (item Raw, grade 3)
        GrowUntilRipe(w);

        Assert.True(Harvest(w, 15, 18));
        Assert.Equal(1, w.Avatars.CarryCount[0]);
        Assert.Equal(Item.Make(Item.Product, 2), w.Avatars.CarryItem[0]);

        ulong rng = w.Rng(SystemId.Farming).State;
        Assert.False(Harvest(w, 15, 15));                      // hands are full of something else
        Assert.Equal(PlantStage.Ripe, w.PlantAt(15, 15));
        Assert.Equal(rng, w.Rng(SystemId.Farming).State);
    }

    [Fact]
    public void TheCarryStackNeverGoesOverItsLimit()
    {
        var w = Setup();
        for (int y = 14; y <= 17; y++)
            for (int x = 14; x <= 17; x++) Assert.True(Plant(w, x, y));
        GrowUntilRipe(w);

        int ok = 0;
        for (int y = 14; y <= 17; y++)
            for (int x = 14; x <= 17; x++)
            {
                int have = w.Avatars.CarryCount[0];
                bool done = Harvest(w, x, y);
                Assert.InRange((int)w.Avatars.CarryCount[0], 0, Avatars.MaxCarry);
                if (done) ok++;
                else
                {
                    Assert.True(have + 4 > Avatars.MaxCarry, "refused although the biggest possible yield would have fit");
                    Assert.Equal(PlantStage.Ripe, w.PlantAt(x, y));
                }
            }
        Assert.True(ok >= 8, "the first eight harvests always fit");
    }

    [Fact]
    public void DepositMovesTheCropIntoAMachineAndKeepsItsGrade()
    {
        var w = Setup();
        Assert.True(Plant(w, 15, 15));
        GrowUntilRipe(w);
        Assert.False(Deposit(w, 18, 16));                      // empty-handed

        Assert.True(Harvest(w, 15, 15));
        int n = w.Avatars.CarryCount[0];
        Assert.False(Deposit(w, 14, 14));                      // a plot takes nothing
        Assert.Equal(n, w.Avatars.CarryCount[0]);

        Assert.True(Deposit(w, 18, 16));                       // the processor
        Assert.Equal(0, w.Avatars.CarryCount[0]);
        Assert.Equal(0, w.Avatars.CarryItem[0]);
        int pe = w.EntityAt(18, 16);
        // a batch started in the same tick and took two items, so count what is left plus what is in the batch
        int batchItems = w.MachineProgress(pe) > 0 ? 2 : 0;
        Assert.Equal(n, w.MachineInput(pe) + batchItems);
        Assert.Equal(3 * n, w.MachineInputQualitySum(pe) + batchItems * w.MachineBatchQuality(pe));
    }

    [Fact]
    public void DepositIntoASinkTakesEverything()
    {
        var w = Setup();
        for (int x = 14; x <= 17; x++) Assert.True(Plant(w, x, 15));
        GrowUntilRipe(w);
        for (int x = 14; x <= 17; x++) Assert.True(Harvest(w, x, 15));
        int n = w.Avatars.CarryCount[0];
        Assert.InRange(n, 8, 16);
        Assert.True(Deposit(w, 18, 14));
        Assert.Equal(0, w.Avatars.CarryCount[0]);
        int sink = w.EntityAt(18, 14);
        Assert.Equal(n, w.SinkCount(sink));
        Assert.Equal(3 * n, w.SinkQualitySum(sink));
    }

    [Fact]
    public void DemolishingAPlotLosesItsPlantsAndARebuiltPlotIsEmpty()
    {
        var w = Setup();
        Assert.True(Plant(w, 15, 15));
        Assert.True(Plant(w, 16, 16));
        long before = w.Balance(0);
        Assert.True(Do(w, Command.Remove(w.Tick, 0, ++seq, w.Entities.IdOf(w.EntityAt(14, 14)))));
        Assert.Equal(before + 5000, w.Balance(0));             // the plot is refunded; the seeds are not
        Assert.Equal(PlantStage.Empty, w.PlantAt(15, 15));
        Assert.False(Plant(w, 15, 15));                        // no plot

        Assert.True(Do(w, Command.Place(w.Tick, 0, ++seq, Plot, 14, 14)));
        Assert.Equal(PlantStage.Empty, w.PlantAt(15, 15));
        Assert.Equal(PlantStage.Empty, w.PlantAt(16, 16));
        Assert.True(Plant(w, 15, 15));
    }

    [Fact]
    public void LeavingEmptiesTheHands()
    {
        var w = Setup();
        Assert.True(Plant(w, 15, 15));
        GrowUntilRipe(w);
        Assert.True(Harvest(w, 15, 15));
        Assert.True(w.Avatars.CarryCount[0] > 0);
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, 2, CommandType.PlayerLeave, 0) });
        Assert.Equal(0, w.Avatars.CarryCount[0]);
        Assert.Equal(0, w.Avatars.CarryItem[0]);
    }

    private static List<WorldHash> Play()
    {
        var w = Setup();
        var hashes = new List<WorldHash>();
        for (int x = 14; x <= 17; x++) { Plant(w, x, 14); Plant(w, x, 18); }
        Run(w, 600); hashes.Add(w.ComputeHash());
        GrowUntilRipe(w); hashes.Add(w.ComputeHash());
        for (int x = 14; x <= 17; x++) Harvest(w, x, 14);
        hashes.Add(w.ComputeHash());
        Deposit(w, 18, 14);
        for (int x = 14; x <= 17; x++) Harvest(w, x, 18);   // a different item: refused until the hands are free
        hashes.Add(w.ComputeHash());
        Run(w, 1000); hashes.Add(w.ComputeHash());
        return hashes;
    }

    [Fact]
    public void TwoWorldsRunningTheSameScriptStayIdentical()
    {
        List<WorldHash> a = Play(), b = Play();
        Assert.Equal(a.Count, b.Count);
        for (int i = 0; i < a.Count; i++) Assert.Equal(a[i], b[i]);
        Assert.NotEqual(a[0], a[1]);                          // and the farm really did change between the checks
    }

    [Fact]
    public void YieldsComeFromTheSeededStreamSoDifferentSeedsCanDiffer()
    {
        int distinct = 0;
        int firstYield = -1;
        for (ulong seed = 1; seed <= 12; seed++)
        {
            seq = 40000;
            var w = new World(1, 1, seed, Defs, Recipes);
            w.Step(new[] { new Command(w.Tick, World.ServerPlayer, 1, CommandType.PlayerJoin, 0, 100_000) });
            Do(w, Command.Place(w.Tick, 0, ++seq, Plot, 14, 14));
            Plant(w, 15, 15);
            GrowUntilRipe(w);
            Assert.True(Harvest(w, 15, 15));
            int y = w.Avatars.CarryCount[0];
            Assert.InRange(y, 2, 4);
            if (firstYield < 0) firstYield = y;
            if (y != firstYield) distinct++;
        }
        Assert.True(distinct > 0, "twelve seeds should not all give the same yield");
    }

    [Fact]
    public void SavingMidGrowthAndLoadingContinuesIdentically()
    {
        var w = Setup();
        for (int y = 14; y <= 15; y++)
            for (int x = 14; x <= 17; x++) Assert.True(Plant(w, x, y));
        Run(w, 1700);                                          // seeds and young plants, part way through the hour

        World loaded = World.ReadSnapshot(w.SnapshotBytes(), Defs, Recipes);
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
        Assert.Equal(w.PlantAt(15, 14), loaded.PlantAt(15, 14));
        Assert.Equal(w.PlantHoursAt(15, 14), loaded.PlantHoursAt(15, 14));

        while (w.Tick < 3200)
        {
            w.Step(default); loaded.Step(default);
            if (w.Tick % 250 == 0) Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
        }
        Assert.Equal(PlantStage.Ripe, loaded.PlantAt(15, 14));

        for (int x = 14; x <= 17; x++)
        {
            var c = Command.HarvestCell(w.Tick, 0, ++seq, x, 14);
            w.Step(new[] { c }); loaded.Step(new[] { c });
        }
        Assert.Equal(w.Avatars.CarryCount[0], loaded.Avatars.CarryCount[0]);
        Assert.True(loaded.Avatars.CarryCount[0] > 0);
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
    }

    [Fact]
    public void SavingWhileCarryingKeepsTheCarry()
    {
        var w = Setup();
        Assert.True(Plant(w, 15, 15));
        GrowUntilRipe(w);
        Assert.True(Harvest(w, 15, 15));

        World loaded = World.ReadSnapshot(w.SnapshotBytes(), Defs, Recipes);
        Assert.Equal(w.Avatars.CarryCount[0], loaded.Avatars.CarryCount[0]);
        Assert.Equal(w.Avatars.CarryItem[0], loaded.Avatars.CarryItem[0]);

        var c = Command.DepositCarried(w.Tick, 0, ++seq, 18, 14);
        w.Step(new[] { c }); loaded.Step(new[] { c });
        Assert.Equal(0, loaded.Avatars.CarryCount[0]);
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
        Assert.Equal(w.SinkCount(w.EntityAt(18, 14)), loaded.SinkCount(loaded.EntityAt(18, 14)));
    }

    [Fact]
    public void TwoThousandPlantsAllRipenTogether()
    {
        // 125 plots of 16 cells is 2,000 plants. The hour tick does all the growth work. (Its speed is timed in the benchmark, not here.)
        var defs = new[] { default, new BuildingDef(Plot, 4, 4, false, BuildingKind.Plot, 0, 0, Crop) };
        var w = new World(2, 2, 1, defs);                      // 64 x 64 tiles holds 16 x 16 plots of 4 x 4
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, 1, CommandType.PlayerJoin, 0, 0) });
        uint s = 100;
        int plots = 0;
        for (int py = 0; py < 16 && plots < 125; py++)
            for (int px = 0; px < 16 && plots < 125; px++, plots++)
                Assert.True(Do(w, Command.Place(w.Tick, 0, ++s, Plot, px * 4, py * 4)));
        Assert.Equal(2000, w.PlantEverything());

        RunTo(w, (uint)(5 * GameClock.TicksPerHour));           // four hours in: past the seed stage, not ripe yet
        Assert.Equal(PlantStage.Growing, w.PlantAt(1, 1));
        RunTo(w, (uint)(37 * GameClock.TicksPerHour));
        int ripe = 0;
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
                if (w.PlantAt(x, y) == PlantStage.Ripe) ripe++;
        Assert.Equal(2000, ripe);

        World loaded = World.ReadSnapshot(w.SnapshotBytes(), defs);   // and a world this full still saves and loads
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
    }
}
