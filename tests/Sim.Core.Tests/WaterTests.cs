using Reorg.Sim;
using Xunit;

namespace Reorg.Sim.Tests;

/// <summary>M1 step 5: wells feed sprinklers by radius, sprinklers water plant cells by radius, dry plants stop growing and wilt.</summary>
public class WaterTests
{
    private const ushort Plot = 1, Well = 2, Sprinkler = 3;

    // seed cost, seed hours, grow hours, yield min, yield max, output item, grade, wilt hours
    private static readonly CropDef Crop = new(200, 2, 6, 2, 4, Item.Raw, 3, 4);

    private static BuildingDef[] MakeDefs(int sprayRadius) => new[]
    {
        default,
        new BuildingDef(Plot, 4, 4, false, BuildingKind.Plot, 0, 5000, Crop),
        new BuildingDef(Well, 1, 1, false, BuildingKind.Well, 10, 3000),
        new BuildingDef(Sprinkler, 1, 1, false, BuildingKind.Sprinkler, sprayRadius, 800),
    };

    private static readonly BuildingDef[] Defs = MakeDefs(5);

    private static uint seq = 50000;

    private static bool Do(World w, Command c)
    {
        uint dropped = w.DroppedCommands;
        w.Step(new[] { c });
        return w.DroppedCommands == dropped;
    }

    private static bool Place(World w, ushort type, int x, int y) => Do(w, Command.Place(w.Tick, 0, ++seq, type, x, y));
    private static bool Plant(World w, int x, int y) => Do(w, Command.Plant(w.Tick, 0, ++seq, x, y));
    private static bool Harvest(World w, int x, int y) => Do(w, Command.HarvestCell(w.Tick, 0, ++seq, x, y));
    private static void Run(World w, int ticks) { for (int i = 0; i < ticks; i++) w.Step(default); }
    private static void RunTo(World w, uint tick) { while (w.Tick < tick) w.Step(default); }

    /// <summary>The tick on which the n-th hour boundary after tick t0 is processed (n = 1 is the first).</summary>
    private static uint H(uint t0, int n) => (t0 / (uint)GameClock.TicksPerHour + (uint)n) * (uint)GameClock.TicksPerHour;

    /// <summary>Player 0 (100,000 cents) at (16, 16). Plot at (14..17, 14..17). Optional sprinkler at (sx, sy) and well at (wx, wy).</summary>
    private static World Setup(BuildingDef[]? defs = null, bool sprinkler = true, bool well = true, int sx = 13, int sy = 15, int wx = 10, int wy = 15)
    {
        seq = 50000;
        var w = new World(1, 1, 3, defs ?? Defs);
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, 1, CommandType.PlayerJoin, 0, 100_000) });
        Assert.True(Place(w, Plot, 14, 14));
        if (sprinkler) Assert.True(Place(w, Sprinkler, sx, sy));
        if (well) Assert.True(Place(w, Well, wx, wy));
        return w;
    }

    [Fact]
    public void AnUnwateredPlantStopsGrowingAndWiltsOnSchedule()
    {
        var w = Setup(sprinkler: false, well: false);
        uint t0 = w.Tick;
        Assert.True(Plant(w, 15, 15));

        RunTo(w, H(t0, 4));                       // three hour boundaries have passed
        Assert.Equal(PlantStage.Seed, w.PlantAt(15, 15));
        Assert.Equal(3, w.PlantDryHoursAt(15, 15));
        Assert.Equal(0, w.PlantHoursAt(15, 15));  // it never grew
        Run(w, 1);                                // the fourth dry hour: WiltHours = 4
        Assert.Equal(PlantStage.Wilted, w.PlantAt(15, 15));
        Assert.Equal(4, w.PlantDryHoursAt(15, 15));

        Run(w, 5 * GameClock.TicksPerHour);       // and it stays that way
        Assert.Equal(PlantStage.Wilted, w.PlantAt(15, 15));
    }

    [Fact]
    public void AWateredPlantNeverWiltsAndRipensOnTheNormalSchedule()
    {
        var w = Setup();
        uint t0 = w.Tick;
        Assert.True(Plant(w, 15, 15));
        Assert.True(w.WaterCovers(15, 15));

        RunTo(w, H(t0, 6));
        Assert.Equal(PlantStage.Growing, w.PlantAt(15, 15));
        Assert.Equal(5, w.PlantHoursAt(15, 15));
        Assert.Equal(0, w.PlantDryHoursAt(15, 15));
        Run(w, 1);
        Assert.Equal(PlantStage.Ripe, w.PlantAt(15, 15));

        Run(w, 20 * GameClock.TicksPerHour);
        Assert.Equal(PlantStage.Ripe, w.PlantAt(15, 15));
    }

    [Fact]
    public void ASprinklerNeedsAWellWithinTheWellsRadius()
    {
        var farWell = Setup(wx: 30, wy: 30);           // about 23 tiles from the sprinkler, the well reaches 10
        Assert.False(farWell.WaterCovers(15, 15));
        uint t0 = farWell.Tick;
        Assert.True(Plant(farWell, 15, 15));
        RunTo(farWell, H(t0, 4) + 1);
        Assert.Equal(PlantStage.Wilted, farWell.PlantAt(15, 15));

        Assert.False(Setup(well: false).WaterCovers(15, 15));          // a sprinkler with no well at all
        Assert.True(Setup(wx: 13, wy: 25).WaterCovers(15, 15));        // exactly 10 tiles from the sprinkler at (13, 15)
        Assert.False(Setup(wx: 13, wy: 26).WaterCovers(15, 15));       // 11 tiles
    }

    [Fact]
    public void ASprinklersReachIsACircleOfWholeTiles()
    {
        var w = Setup(MakeDefs(3), sx: 13, sy: 14);    // radius 3 from the tile (13, 14)
        for (int y = 14; y <= 17; y++)
            for (int x = 14; x <= 17; x++)
            {
                int dx = x - 13, dy = y - 14;
                Assert.Equal(dx * dx + dy * dy <= 9, w.WaterCovers(x, y));
            }
        Assert.True(w.WaterCovers(16, 14));            // 3 tiles straight out: on the edge
        Assert.False(w.WaterCovers(16, 15));           // 3 across and 1 down is a little too far
        Assert.True(w.WaterCovers(15, 16));            // 2 across and 2 down is inside

        uint t0 = w.Tick;
        for (int y = 14; y <= 17; y++)
            for (int x = 14; x <= 17; x++) Assert.True(Plant(w, x, y));
        RunTo(w, H(t0 + 16, 2) + 1);                   // two hours later (all were planted before the first boundary)
        for (int y = 14; y <= 17; y++)
            for (int x = 14; x <= 17; x++)
            {
                int dx = x - 13, dy = y - 14;
                if (dx * dx + dy * dy <= 9) { Assert.Equal(2, w.PlantHoursAt(x, y)); Assert.Equal(0, w.PlantDryHoursAt(x, y)); }
                else { Assert.Equal(0, w.PlantHoursAt(x, y)); Assert.Equal(2, w.PlantDryHoursAt(x, y)); }
            }
    }

    [Fact]
    public void WaterBuiltLaterHelpsFromTheNextHour()
    {
        var w = Setup(well: false);
        uint t0 = w.Tick;
        Assert.True(Plant(w, 15, 15));
        RunTo(w, H(t0, 2) + 10);                       // two dry hours so far
        Assert.Equal(2, w.PlantDryHoursAt(15, 15));
        Assert.True(Place(w, Well, 10, 15));           // the sprinkler now runs

        RunTo(w, H(t0, 3) + 1);                        // the third boundary was wet
        Assert.Equal(0, w.PlantDryHoursAt(15, 15));
        Assert.Equal(1, w.PlantHoursAt(15, 15));
        RunTo(w, H(t0, 8) + 1);                        // six wet hours in all
        Assert.Equal(PlantStage.Ripe, w.PlantAt(15, 15));
    }

    [Fact]
    public void LosingTheWellFreezesGrowthAndTheDryWindowStartsAgain()
    {
        var w = Setup();
        uint t0 = w.Tick;
        Assert.True(Plant(w, 15, 15));
        RunTo(w, H(t0, 3) + 1);
        Assert.Equal(3, w.PlantHoursAt(15, 15));

        Assert.True(Do(w, Command.Remove(w.Tick, 0, ++seq, w.Entities.IdOf(w.EntityAt(10, 15)))));
        RunTo(w, H(t0, 6) + 1);                        // boundaries 4, 5, 6 were dry
        Assert.Equal(3, w.PlantHoursAt(15, 15));       // frozen
        Assert.Equal(3, w.PlantDryHoursAt(15, 15));
        Assert.Equal(PlantStage.Growing, w.PlantAt(15, 15));
        Run(w, GameClock.TicksPerHour);                // the fourth dry hour
        Assert.Equal(PlantStage.Wilted, w.PlantAt(15, 15));
        Assert.Equal(3, w.PlantHoursAt(15, 15));
    }

    [Fact]
    public void ARipePlantNeedsNoMoreWater()
    {
        var w = Setup();
        uint t0 = w.Tick;
        Assert.True(Plant(w, 15, 15));
        RunTo(w, H(t0, 6) + 1);
        Assert.Equal(PlantStage.Ripe, w.PlantAt(15, 15));

        Assert.True(Do(w, Command.Remove(w.Tick, 0, ++seq, w.Entities.IdOf(w.EntityAt(10, 15)))));
        Run(w, 12 * GameClock.TicksPerHour);
        Assert.Equal(PlantStage.Ripe, w.PlantAt(15, 15));
        Assert.True(Harvest(w, 15, 15));
        Assert.True(w.Avatars.CarryCount[0] >= 2);
    }

    [Fact]
    public void HarvestingAWiltedPlantJustClearsTheCell()
    {
        var w = Setup(sprinkler: false, well: false);
        uint t0 = w.Tick;
        Assert.True(Plant(w, 15, 15));
        RunTo(w, H(t0, 4) + 1);
        Assert.Equal(PlantStage.Wilted, w.PlantAt(15, 15));

        ulong rng = w.Rng(SystemId.Farming).State;
        Assert.True(Harvest(w, 15, 15));
        Assert.Equal(PlantStage.Empty, w.PlantAt(15, 15));
        Assert.Equal(0, w.PlantDryHoursAt(15, 15));
        Assert.Equal(0, w.Avatars.CarryCount[0]);              // nothing was harvested
        Assert.Equal(rng, w.Rng(SystemId.Farming).State);
        Assert.True(Plant(w, 15, 15));                         // and the cell is free again
    }

    [Fact]
    public void ACropThatNeedsNoWaterIgnoresIt()
    {
        var dry = new[] { default, new BuildingDef(Plot, 4, 4, false, BuildingKind.Plot, 0, 0, new CropDef(0, 1, 3, 1, 1, Item.Raw, 2)) };
        seq = 50000;
        var w = new World(1, 1, 3, dry);
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, 1, CommandType.PlayerJoin, 0, 0) });
        Assert.True(Place(w, Plot, 14, 14));
        Assert.True(Plant(w, 15, 15));
        Run(w, 4 * GameClock.TicksPerHour);
        Assert.Equal(PlantStage.Ripe, w.PlantAt(15, 15));
    }

    [Fact]
    public void SavingWithPartlyDryPlantsAndLoadingContinuesIdentically()
    {
        var w = Setup(MakeDefs(3), sx: 13, sy: 14);
        for (int y = 14; y <= 17; y++)
            for (int x = 14; x <= 17; x++) Assert.True(Plant(w, x, y));
        RunTo(w, 2 * GameClock.TicksPerHour + 250);    // covered cells are growing, the rest are two dry hours in

        World loaded = World.ReadSnapshot(w.SnapshotBytes(), MakeDefs(3));
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
        Assert.Equal(2, loaded.PlantDryHoursAt(17, 17));
        Assert.Equal(2, loaded.PlantHoursAt(14, 14));

        while (w.Tick < 6 * GameClock.TicksPerHour)
        {
            w.Step(default); loaded.Step(default);
            if (w.Tick % 250 == 0) Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
        }
        Assert.Equal(PlantStage.Wilted, loaded.PlantAt(17, 17));
        Assert.Equal(PlantStage.Growing, loaded.PlantAt(14, 14));
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
    }
}
