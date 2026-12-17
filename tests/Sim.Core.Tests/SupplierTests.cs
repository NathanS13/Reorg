using Reorg.Sim;
using Xunit;

namespace Reorg.Sim.Tests;

/// <summary>M1 step 7: ingredient suppliers sell items onto a belt, sink or machine and the owner pays for each one that really goes out.</summary>
public class SupplierTests
{
    private const ushort Supplier = 1, Sink = 2, Proc = 3;

    // sells item type 1 at grade 3, one every 10 ticks, 40 cents each; costs 1,500 to build
    private static readonly BuildingDef[] Defs =
    {
        default,
        new BuildingDef(Supplier, 1, 1, true, BuildingKind.Supplier, Item.Make(Item.Raw, 3), 1500, default, 10, 40),
        new BuildingDef(Sink, 1, 1, true, BuildingKind.Sink),
        new BuildingDef(Proc, 2, 2, true, BuildingKind.Processor, 1),
    };

    private static readonly RecipeDef[] Recipes = { default, new RecipeDef(1, Proc, Item.Product, 1, Item.Raw, 1, 10) };   // wants Product, the supplier sells Raw

    private static uint seq = 80000;

    private static World NewWorld(int cash)
    {
        seq = 80000;
        var w = new World(1, 1, 5, Defs, Recipes);
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, 1, CommandType.PlayerJoin, 0, cash) });
        return w;
    }

    private static void Place(World w, ushort type, int x, int y, int rot = 0)
    {
        uint dropped = w.DroppedCommands;
        w.Step(new[] { Command.Place(w.Tick, 0, ++seq, type, x, y, rot) });
        Assert.Equal(dropped, w.DroppedCommands);
    }

    private static void Run(World w, int ticks) { for (int i = 0; i < ticks; i++) w.Step(default); }

    [Fact]
    public void ASupplierSellsOneItemPerIntervalAndTheOwnerPaysForEach()
    {
        var w = NewWorld(100_000);
        Place(w, Sink, 6, 5);
        long before = w.Balance(0);
        Place(w, Supplier, 5, 5, 0);       // faces +x, the sink is in front
        Run(w, 99);                        // 100 ticks including the tick it was placed

        int sink = w.EntityAt(6, 5);
        Assert.Equal(10, w.SinkCount(sink));
        Assert.Equal(30, w.SinkQualitySum(sink));                 // grade 3 each
        Assert.Equal(before - 1500 - 10 * 40, w.Balance(0));
    }

    [Fact]
    public void ASupplierWithNowhereToPutItsItemsTakesNoMoney()
    {
        var w = NewWorld(100_000);
        long before = w.Balance(0);
        Place(w, Supplier, 5, 5, 0);       // nothing in front
        Run(w, 500);
        Assert.Equal(before - 1500, w.Balance(0));

        Place(w, Sink, 6, 5);              // now something takes it: the timer is already full, so one goes out at once
        Assert.Equal(1, w.SinkCount(w.EntityAt(6, 5)));
        Assert.Equal(before - 1500 - 40, w.Balance(0));
    }

    [Fact]
    public void ASupplierStopsWhenItsOwnerCannotPay()
    {
        var w = NewWorld(1500 + 100);      // after building it, 100 cents: two items at 40, then 20 is not enough
        Place(w, Sink, 6, 5);
        Place(w, Supplier, 5, 5, 0);
        Run(w, 1000);

        Assert.Equal(2, w.SinkCount(w.EntityAt(6, 5)));
        Assert.Equal(20, w.Balance(0));
    }

    [Fact]
    public void ASupplierOnlyDeliversWhatTheMachineInFrontUses()
    {
        var w = NewWorld(100_000);
        Place(w, Proc, 6, 5);              // its recipe takes Product, the supplier sells Raw
        long before = w.Balance(0);
        Place(w, Supplier, 5, 5, 0);       // front tile (6, 5) is one of the machine's tiles
        Run(w, 300);
        Assert.Equal(before - 1500, w.Balance(0));
        Assert.Equal(0, w.MachineInput(w.EntityAt(6, 5)));
    }
}
