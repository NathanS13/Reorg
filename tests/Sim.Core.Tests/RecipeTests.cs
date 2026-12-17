using Reorg.Sim;
using Xunit;

namespace Reorg.Sim.Tests;

/// <summary>M1 step 7: recipes with several inputs, recipes that raise or lower the grade, and recipes that change the item count.</summary>
public class RecipeTests
{
    private const ushort Proc = 1, Sink = 2;
    private const int A = 1, B = 2, C = 3, Out = 4;   // item types

    private static readonly BuildingDef[] Defs =
    {
        default,
        new BuildingDef(Proc, 2, 2, true, BuildingKind.Processor, 1),   // default recipe 1
        new BuildingDef(Sink, 1, 1, true, BuildingKind.Sink),
    };

    /// <summary>One A, two B and one C make four Out, in 100 ticks.</summary>
    private static readonly RecipeDef ThreeInputs = new(1, Proc, A, 1, Out, 4, 100, 0, B, 2, C, 1);
    private static readonly RecipeDef OneInput = new(2, Proc, A, 1, Out, 1, 20);

    private static uint seq = 70000;

    private static World NewWorld(params RecipeDef[] recipes)
    {
        seq = 70000;
        var all = new RecipeDef[recipes.Length + 1];
        for (int i = 0; i < recipes.Length; i++) all[i + 1] = recipes[i];
        var w = new World(1, 1, 5, Defs, all);
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, 1, CommandType.PlayerJoin, 0, 0) });
        Place(w, Proc, 3, 5);        // occupies (3..4, 5..6), faces +x, pushes onto (5, 5)
        Place(w, Sink, 5, 5);
        return w;
    }

    private static void Place(World w, ushort type, int x, int y)
    {
        uint dropped = w.DroppedCommands;
        w.Step(new[] { Command.Place(w.Tick, 0, ++seq, type, x, y, 0) });
        Assert.Equal(dropped, w.DroppedCommands);
    }

    private static void Run(World w, int ticks) { for (int i = 0; i < ticks; i++) w.Step(default); }
    private static void Feed(World w, int type, int grade) => Assert.True(w.PutItem(3, 5, 0, 0, Item.Make(type, grade)));
    private static int Machine(World w) => w.EntityAt(3, 5);
    private static int SinkCount(World w) => w.SinkCount(w.EntityAt(5, 5));
    private static int SinkGrades(World w) => w.SinkQualitySum(w.EntityAt(5, 5));

    [Fact]
    public void ARecipeWithThreeInputsWaitsForAllOfThem()
    {
        var w = NewWorld(ThreeInputs);
        int pe = Machine(w);
        Feed(w, A, 3); Feed(w, B, 3); Feed(w, B, 3);
        Run(w, 20);
        Assert.Equal(MachineStatus.StarvedInput, w.GetMachineStatus(pe));
        Assert.Equal(0, w.MachineProgress(pe));
        Assert.Equal(1, w.MachineInputCount(pe, 0)); Assert.Equal(2, w.MachineInputCount(pe, 1)); Assert.Equal(0, w.MachineInputCount(pe, 2));

        Feed(w, C, 3);
        Run(w, 1);
        Assert.Equal(1, w.MachineProgress(pe));           // the batch started on the next tick
        for (int k = 0; k < 3; k++) Assert.Equal(0, w.MachineInputCount(pe, k));

        Run(w, 150);
        Assert.Equal(4, SinkCount(w));
    }

    [Fact]
    public void EachInputHasItsOwnBufferAndOnlyTakesItsOwnItem()
    {
        var w = NewWorld(ThreeInputs);
        for (int i = 0; i < World.MachineBuffer; i++) Feed(w, B, 3);
        Assert.False(w.PutItem(3, 5, 0, 0, Item.Make(B, 3)));          // B is full
        Assert.True(w.PutItem(3, 5, 0, 0, Item.Make(A, 3)));           // A and C are not affected
        Assert.True(w.PutItem(3, 5, 0, 0, Item.Make(C, 3)));
        Assert.False(w.PutItem(3, 5, 0, 0, Item.Make(9, 3)));          // nothing in the recipe uses item 9
        Assert.False(w.PutItem(3, 5, 0, 0, Item.Make(Out, 3)));        // not even its own product
    }

    [Theory]
    [InlineData(2, 3, 3, 3, 3)]    // 11 over 4 items = 2.75, rounds to 3
    [InlineData(1, 1, 1, 1, 1)]
    [InlineData(5, 1, 1, 1, 2)]
    [InlineData(5, 5, 5, 1, 4)]
    [InlineData(0, 3, 3, 3, 2)]    // an ungraded item counts as 0
    [InlineData(0, 0, 0, 0, 0)]    // everything ungraded: the product is ungraded
    [InlineData(5, 4, 3, 2, 4)]    // 14 over 4 = 3.5, rounds half up
    [InlineData(4, 2, 3, 3, 3)]
    public void TheProductGradeIsTheAverageOverEveryInput(int gradeA, int gradeB1, int gradeB2, int gradeC, int expected)
    {
        var w = NewWorld(ThreeInputs);
        Feed(w, A, gradeA); Feed(w, B, gradeB1); Feed(w, B, gradeB2); Feed(w, C, gradeC);
        Run(w, 200);
        Assert.Equal(4, SinkCount(w));
        Assert.Equal(4 * expected, SinkGrades(w));
    }

    [Theory]
    [InlineData(1, 3, 4)]      // a refining step
    [InlineData(1, 5, 5)]      // but never past the top tier
    [InlineData(2, 4, 5)]
    [InlineData(-1, 3, 2)]     // a degrading step
    [InlineData(-1, 1, 1)]     // and never below tier 1
    [InlineData(-3, 2, 1)]
    [InlineData(1, 0, 0)]      // ungraded stays ungraded
    [InlineData(-1, 0, 0)]
    [InlineData(0, 3, 3)]
    public void AQualityShiftMovesTheGradeAndStaysBetweenOneAndFive(int shift, int grade, int expected)
    {
        var w = NewWorld(new RecipeDef(1, Proc, A, 1, Out, 1, 20, shift));
        Feed(w, A, grade);
        Run(w, 100);
        Assert.Equal(1, SinkCount(w));
        Assert.Equal(expected, SinkGrades(w));
    }

    [Fact]
    public void CuttingGivesMoreItemsAtALowerGrade()
    {
        var w = NewWorld(new RecipeDef(1, Proc, A, 1, Out, 2, 20, -1));
        Feed(w, A, 4);
        Run(w, 100);
        Assert.Equal(2, SinkCount(w));
        Assert.Equal(6, SinkGrades(w));     // two items of grade 3
    }

    [Fact]
    public void ABufferSharesItsGradeBetweenBatchesInputByInput()
    {
        var w = NewWorld(ThreeInputs);
        int pe = Machine(w);
        Feed(w, A, 1); Feed(w, A, 5);
        foreach (int g in new[] { 1, 1, 5, 5 }) Feed(w, B, g);
        Feed(w, C, 1); Feed(w, C, 5);
        Run(w, 1);

        // the first batch takes half of every buffer: A 3 of 6, B 6 of 12, C 3 of 6, which is 12 over 4 items
        Assert.Equal(3, w.MachineBatchQuality(pe));
        Assert.Equal(1, w.MachineInputCount(pe, 0)); Assert.Equal(3, w.MachineInputGradeSum(pe, 0));
        Assert.Equal(2, w.MachineInputCount(pe, 1)); Assert.Equal(6, w.MachineInputGradeSum(pe, 1));
        Assert.Equal(1, w.MachineInputCount(pe, 2)); Assert.Equal(3, w.MachineInputGradeSum(pe, 2));
    }

    [Fact]
    public void ChangingTheRecipeEmptiesEveryInput()
    {
        var w = NewWorld(ThreeInputs, OneInput);
        int pe = Machine(w);
        Feed(w, A, 3); Feed(w, B, 4); Feed(w, C, 5);
        Assert.Equal(4, w.MachineInputGradeSum(pe, 1));

        var id = w.Entities.IdOf(pe);
        uint dropped = w.DroppedCommands;
        w.Step(new[] { new Command(w.Tick, 0, ++seq, CommandType.ConfigureMachine, id.Index, id.Generation, 2) });
        Assert.Equal(dropped, w.DroppedCommands);

        Assert.Equal(2, w.MachineRecipe(pe));
        for (int k = 0; k < 3; k++) { Assert.Equal(0, w.MachineInputCount(pe, k)); Assert.Equal(0, w.MachineInputGradeSum(pe, k)); }
        Assert.Equal(0, w.Entities.GetC(pe));
    }

    [Fact]
    public void CountsAndGradeSumsStayInsideTheirBitFieldsWhateverIsFedIn()
    {
        var w = NewWorld(ThreeInputs);
        int pe = Machine(w);
        Pcg32 rng = Pcg32.ForSystem(77, 0);
        for (int t = 0; t < 30_000; t++)
        {
            if (rng.NextBounded(2) == 0)
            {
                int type = 1 + (int)rng.NextBounded(3);
                int grade = rng.NextBounded(400) == 0 ? 200 : (int)rng.NextBounded(6);   // now and then an out-of-range grade, which counts as the top tier
                w.PutItem(3, 5, 0, 0, Item.Make(type, grade));
            }
            w.Step(default);

            for (int k = 0; k < 3; k++)
            {
                int n = w.MachineInputCount(pe, k);
                Assert.InRange(n, 0, World.MachineBuffer);
                Assert.InRange(w.MachineInputGradeSum(pe, k), 0, Item.MaxQuality * n);
            }
            Assert.InRange(w.MachineOutput(pe), 0, World.MachineBuffer);
            Assert.InRange(w.MachineOutputQualitySum(pe), 0, Item.MaxQuality * w.MachineOutput(pe));
            Assert.InRange(w.MachineBatchQuality(pe), 0, Item.MaxQuality);
            Assert.Equal(1, w.MachineRecipe(pe));
        }
        Assert.True(SinkCount(w) > 0);
    }

    [Fact]
    public void SavingAndLoadingMidBatchContinuesIdentically()
    {
        var w = NewWorld(ThreeInputs);
        for (int i = 0; i < 4; i++) { Feed(w, A, 1 + i % 5); Feed(w, B, 1 + i % 4); Feed(w, B, 5 - i % 4); Feed(w, C, 2 + i % 3); }
        Run(w, 130);                                     // some batches done, one in progress, buffers part full

        World loaded = World.ReadSnapshot(w.SnapshotBytes(), Defs, new RecipeDef[] { default, ThreeInputs });
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
        for (int i = 0; i < 1000; i++)
        {
            w.Step(default); loaded.Step(default);
            if (i % 50 == 0) Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
        }
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
        Assert.Equal(SinkCount(w), SinkCount(loaded));
        Assert.True(SinkCount(w) > 0);
    }
}
