using Reorg.Sim;
using Xunit;

namespace Reorg.Sim.Tests;

public class EconomyTests
{
    private const ushort Cheap = 1, Pricey = 2, Free = 3;

    private static readonly BuildingDef[] Defs =
    {
        default,
        new BuildingDef(Cheap, 1, 1, true, BuildingKind.Inert, 0, 300),
        new BuildingDef(Pricey, 2, 2, true, BuildingKind.Inert, 0, 1000),
        new BuildingDef(Free, 1, 1, true),
    };

    private static uint serverSeq = 0;
    private static readonly uint[] playerSeq = new uint[Avatars.MaxPlayers];

    private static World NewWorld() => new(1, 1, 3, Defs); // 32 x 32 tiles

    private static bool Do(World w, Command c)
    {
        uint dropped = w.DroppedCommands;
        w.Step(new[] { c });
        return w.DroppedCommands == dropped;
    }

    private static bool Join(World w, byte slot, int cash)
        => Do(w, new Command(w.Tick, World.ServerPlayer, ++serverSeq, CommandType.PlayerJoin, slot, cash));

    private static bool Leave(World w, byte slot)
        => Do(w, new Command(w.Tick, World.ServerPlayer, ++serverSeq, CommandType.PlayerLeave, slot));

    private static bool Place(World w, byte player, ushort type, int x, int y)
        => Do(w, Command.Place(w.Tick, player, ++playerSeq[player], type, x, y));

    [Fact]
    public void JoiningGrantsStartingCashOnlyOnce()
    {
        var w = NewWorld();
        Assert.True(Join(w, 0, 1000));
        Assert.Equal(1000, w.Balance(0));
        Assert.True(Leave(w, 0));
        Assert.True(Join(w, 0, 1000));   // the same wallet rejoining is not paid again
        Assert.Equal(1000, w.Balance(0));
    }

    [Fact]
    public void NegativeStartingCashIsRejected()
    {
        var w = NewWorld();
        Assert.False(Join(w, 0, -5));
        Assert.False(w.Avatars.Active[0]);
        Assert.Equal(0, w.Balance(0));
    }

    [Fact]
    public void WalletsAreSeparate()
    {
        var w = NewWorld();
        Join(w, 0, 1000); Join(w, 1, 250);
        Assert.Equal(1000, w.Balance(0));
        Assert.Equal(250, w.Balance(1));
    }

    [Fact]
    public void PlacingChargesTheBuilder()
    {
        var w = NewWorld();
        Join(w, 0, 1000);
        Assert.True(Place(w, 0, Cheap, 5, 5));
        Assert.Equal(700, w.Balance(0));
        Assert.Equal(0, w.Entities.OwnerOf(w.EntityAt(5, 5)));
    }

    [Fact]
    public void PlacingWithoutEnoughMoneyIsDroppedAndChangesNothing()
    {
        var w = NewWorld();
        Join(w, 0, 200);
        Assert.False(Place(w, 0, Cheap, 5, 5));
        Assert.Equal(200, w.Balance(0));
        Assert.Equal(-1, w.EntityAt(5, 5));
        Assert.Equal(0, w.Entities.AliveCount);
    }

    [Fact]
    public void ABlockedPlacementDoesNotCharge()
    {
        var w = NewWorld();
        Join(w, 0, 1000);
        Assert.True(Place(w, 0, Cheap, 5, 5));
        Assert.False(Place(w, 0, Cheap, 5, 5)); // the tile is taken
        Assert.Equal(700, w.Balance(0));
    }

    [Fact]
    public void FreeBuildingsNeedNoMoney()
    {
        var w = NewWorld();
        Join(w, 0, 0);
        Assert.True(Place(w, 0, Free, 5, 5));
        Assert.Equal(0, w.Balance(0));
    }

    [Fact]
    public void DemolishingRefundsTheOwnerNotTheRemover()
    {
        var w = NewWorld();
        Join(w, 0, 1000); Join(w, 1, 1000);
        Assert.True(Place(w, 0, Pricey, 10, 10));
        Assert.Equal(0, w.Balance(0));
        var id = w.Entities.IdOf(w.EntityAt(10, 10));
        Assert.True(Do(w, Command.Remove(w.Tick, 1, ++playerSeq[1], id)));
        Assert.Equal(1000L * World.RefundPercent / 100, w.Balance(0));
        Assert.Equal(1000, w.Balance(1));
    }

    [Fact]
    public void SnapshotsKeepWalletsAndOwners()
    {
        var w = NewWorld();
        Join(w, 0, 1000);
        Place(w, 0, Cheap, 5, 5);
        World loaded = World.ReadSnapshot(w.SnapshotBytes(), Defs);
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
        Assert.Equal(700, loaded.Balance(0));
        Assert.Equal(0, loaded.Entities.OwnerOf(loaded.EntityAt(5, 5)));
    }

    [Fact]
    public void TheEconomyHashNamesTheAreaThatDiffers()
    {
        var a = NewWorld(); var b = NewWorld();
        Join(a, 0, 1000); Join(b, 0, 2000);
        Assert.NotEqual(a.ComputeHash().Economy, b.ComputeHash().Economy);
        Assert.Equal("economy", a.ComputeHash().FirstDifference(b.ComputeHash()));
    }
}
