using System;
using System.IO;
using Reorg.Content;
using Reorg.Sim;
using Xunit;

namespace Reorg.Sim.Tests;

/// <summary>The testing cheats: free cash and free unlocks, applied like any other command so every peer and replay agrees.</summary>
public class CheatTests
{
    private readonly ContentData _c = ContentLoader.LoadFile(Path.Combine(AppContext.BaseDirectory, "data", "content.json"));
    private uint _seq;

    private World NewWorld()
    {
        var w = _c.CreateWorld(1, 1, 5);
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, ++_seq, CommandType.PlayerJoin, 0, 1000) });
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, ++_seq, CommandType.PlayerJoin, 1, 1000) });
        return w;
    }

    private bool Run(World w, byte player, int kind, int amount)
    {
        uint dropped = w.DroppedCommands;
        w.Step(new[] { new Command(w.Tick, player, ++_seq, CommandType.Cheat, kind, amount) });
        return w.DroppedCommands == dropped;
    }

    [Fact]
    public void CashGoesToTheAskingPlayerOnly()
    {
        var w = NewWorld();
        Assert.True(Run(w, 0, World.CheatCash, 20000));
        Assert.Equal(21000, w.Balance(0));
        Assert.Equal(1000, w.Balance(1));
    }

    [Fact]
    public void BadAmountsAndKindsAreRefused()
    {
        var w = NewWorld();
        Assert.False(Run(w, 0, World.CheatCash, 0));
        Assert.False(Run(w, 0, World.CheatCash, -5));
        Assert.False(Run(w, 0, World.CheatCash, World.MaxCheatCash + 1));
        Assert.False(Run(w, 0, 99, 1));
        Assert.Equal(1000, w.Balance(0));
    }

    [Fact]
    public void UnlockEverythingOpensEveryUnlockOnceForThatPlayer()
    {
        var w = NewWorld();
        Assert.True(Run(w, 0, World.CheatUnlockAll, 0));
        for (int i = 1; i <= w.UnlockCount; i++)
        {
            Assert.True(w.IsUnlocked(0, i));
            Assert.False(w.IsUnlocked(1, i));
        }
        Assert.Equal(1000, w.Balance(0));                       // free
        Assert.False(Run(w, 0, World.CheatUnlockAll, 0));       // nothing left to open
    }

    [Fact]
    public void ACheatChangesTheStateHash()
    {
        var a = NewWorld(); _seq = 0; var b = NewWorld();   // same command numbers, so the hashes start equal
        Assert.Equal(a.ComputeHash(), b.ComputeHash());
        Run(a, 0, World.CheatCash, 100);
        Assert.NotEqual(a.ComputeHash(), b.ComputeHash());
    }
}

public class CheatGiveTests
{
    private readonly ContentData _c = ContentLoader.LoadFile(Path.Combine(AppContext.BaseDirectory, "data", "content.json"));
    private uint _seq;

    private World NewWorld()
    {
        var w = _c.CreateWorld(1, 1, 5);
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, ++_seq, CommandType.PlayerJoin, 0, 100_000) });
        return w;
    }

    private bool Give(World w, int type, int quality, int count)
    {
        uint dropped = w.DroppedCommands;
        w.Step(new[] { new Command(w.Tick, 0, ++_seq, CommandType.Cheat, World.CheatGive, type, quality, count) });
        return w.DroppedCommands == dropped;
    }

    private int Bag => Array.IndexOf(_c.ItemNames, "flower_bag");

    [Fact]
    public void GivesAStackOfAProductTheAvatarCanCarry()
    {
        var w = NewWorld();
        Assert.True(Give(w, Bag, 3, 40));
        Assert.Equal(40, w.Avatars.CarryCount[0]);
        Assert.Equal(Item.Make(Bag, 3), w.Avatars.CarryItem[0]);
    }

    [Fact]
    public void RefusesBadItemsQualitiesCountsAndAMixedStack()
    {
        var w = NewWorld();
        Assert.False(Give(w, 0, 3, 5));
        Assert.False(Give(w, 250, 3, 5));
        Assert.False(Give(w, Bag, 0, 5));
        Assert.False(Give(w, Bag, 6, 5));
        Assert.False(Give(w, Bag, 3, 0));
        Assert.False(Give(w, Bag, 3, Avatars.MaxCarry + 1));
        Assert.True(Give(w, Bag, 3, 10));
        Assert.False(Give(w, Array.IndexOf(_c.ItemNames, "gummy_pack"), 3, 5));   // already carrying bags
        Assert.True(Give(w, Bag, 3, 40));                                          // topping up the same item caps at the carry limit
        Assert.Equal(Avatars.MaxCarry, w.Avatars.CarryCount[0]);
    }

    [Fact]
    public void ACarriedStackSellsToAFrontUpToItsHourlyCapacity()
    {
        var w = NewWorld();
        Assert.True(w.Balance(0) > 0);
        int front = _c.BuildingId("flower_front");
        int fx = w.Avatars.X[0].Raw / 65536 + 1, fy = w.Avatars.Y[0].Raw / 65536 + 1;   // right beside the avatar, so it is in reach
        w.Step(new[] { Command.Place(w.Tick, 0, ++_seq, (ushort)front, fx, fy, 0) });
        Assert.True(w.EntityAt(fx, fy) >= 0);
        Assert.True(Give(w, Bag, 3, 40));

        long before = w.Balance(0);
        w.Step(new[] { Command.DepositCarried(w.Tick, 0, ++_seq, fx, fy) });
        for (int i = 0; i < 20; i++) w.Step(Array.Empty<Command>());
        Assert.True(w.Balance(0) > before, "the front should have paid for some bags");
        int e = w.EntityAt(fx, fy);
        Assert.Equal(3, w.FrontUsed(e));   // flower_front: capacity 3 an hour
    }
}
