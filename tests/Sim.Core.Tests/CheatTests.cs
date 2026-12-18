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
