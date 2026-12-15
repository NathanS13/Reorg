using Syndicate.Sim;
using Xunit;

namespace Syndicate.Sim.Tests;

public class WorldTests
{
    private static readonly BuildingDef[] Defs =
    {
        default,
        new BuildingDef(1, 2, 2, true),  // processor
        new BuildingDef(2, 1, 1, true),  // belt
        new BuildingDef(3, 3, 1, true),  // wide
        new BuildingDef(4, 1, 1, false), // fixed
    };

    private static World NewWorld() => new(2, 2, 1, Defs); // 64 x 64 tiles

    private static void Join(World w, byte slot)
    {
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, w.Tick + 1, CommandType.PlayerJoin, slot) });
    }

    private static uint seq = 1000; // per-test sequences only need to increase
    private static uint NextSeq() => ++seq;

    private static bool Do(World w, Command c)
    {
        uint dropped = w.DroppedCommands;
        w.Step(new[] { c });
        return w.DroppedCommands == dropped;
    }

    private static EntityId Place(World w, byte player, ushort type, int x, int y, int rot = 0)
    {
        Assert.True(Do(w, Command.Place(w.Tick, player, NextSeq(), type, x, y, rot)));
        return w.Entities.IdOf(w.EntityAt(x, y));
    }

    [Fact]
    public void PlacingRequiresJoining()
    {
        var w = NewWorld();
        Assert.False(Do(w, Command.Place(w.Tick, 0, NextSeq(), 2, 5, 5)));
        Join(w, 0);
        Assert.True(Do(w, Command.Place(w.Tick, 0, NextSeq(), 2, 5, 5)));
    }

    [Fact]
    public void PlaceFillsFootprintAndRemoveClearsIt()
    {
        var w = NewWorld(); Join(w, 0);
        var id = Place(w, 0, 1, 10, 10);
        foreach (var (x, y) in new[] { (10, 10), (11, 10), (10, 11), (11, 11) }) Assert.Equal(id.Index, w.EntityAt(x, y));
        Assert.Equal(-1, w.EntityAt(12, 10));
        Assert.True(Do(w, Command.Remove(w.Tick, 0, NextSeq(), id)));
        Assert.Equal(-1, w.EntityAt(10, 10));
        Assert.Equal(0, w.Entities.AliveCount);
    }

    [Fact]
    public void OverlapOutOfBoundsAndUnknownTypeAreDropped()
    {
        var w = NewWorld(); Join(w, 0);
        Place(w, 0, 1, 10, 10);
        Assert.False(Do(w, Command.Place(w.Tick, 0, NextSeq(), 2, 11, 11)));   // overlaps
        Assert.False(Do(w, Command.Place(w.Tick, 0, NextSeq(), 1, 63, 63)));   // 2x2 sticks out
        Assert.False(Do(w, Command.Place(w.Tick, 0, NextSeq(), 2, -1, 5)));    // negative
        Assert.False(Do(w, Command.Place(w.Tick, 0, NextSeq(), 9, 5, 5)));     // no such type
        Assert.False(Do(w, Command.Place(w.Tick, 0, NextSeq(), 0, 5, 5)));     // reserved id
        Assert.False(Do(w, Command.Place(w.Tick, 0, NextSeq(), 2, 5, 5, 4)));   // bad rotation
        Assert.False(Do(w, Command.Place(w.Tick, 0, NextSeq(), 4, 5, 5, 1)));  // not rotatable
        Assert.Equal(1, w.Entities.AliveCount);
    }

    [Fact]
    public void BuildingsCanSpanChunkBorders()
    {
        var w = NewWorld(); Join(w, 0);
        var id = Place(w, 0, 1, 31, 31);
        Assert.Equal(id.Index, w.EntityAt(32, 32));
        Assert.Equal(id.Index, w.EntityAt(31, 32));
    }

    [Fact]
    public void LowestFreeIndexIsReusedAndOldIdsGoStale()
    {
        var w = NewWorld(); Join(w, 0);
        var a = Place(w, 0, 2, 1, 1); var b = Place(w, 0, 2, 3, 1); var c = Place(w, 0, 2, 5, 1);
        Assert.Equal((0, 1, 2), (a.Index, b.Index, c.Index));
        Assert.True(Do(w, Command.Remove(w.Tick, 0, NextSeq(), b)));
        Assert.True(Do(w, Command.Remove(w.Tick, 0, NextSeq(), a)));
        var d = Place(w, 0, 2, 7, 1);
        Assert.Equal(0, d.Index);                       // lowest free first
        Assert.NotEqual(a.Generation, d.Generation);    // same slot, new generation
        Assert.False(Do(w, Command.Remove(w.Tick, 0, NextSeq(), a))); // stale id rejected
    }

    [Fact]
    public void RotateSwapsFootprintOrRollsBack()
    {
        var w = NewWorld(); Join(w, 0);
        var id = Place(w, 0, 3, 10, 10);                // 3 wide, 1 tall
        Assert.Equal(id.Index, w.EntityAt(12, 10));
        Place(w, 0, 2, 10, 12);                         // blocks the rotated footprint (10..10, 10..12)
        Assert.False(Do(w, Command.Rotate(w.Tick, 0, NextSeq(), id, 1)));
        Assert.Equal(id.Index, w.EntityAt(12, 10));     // rolled back
        Assert.Equal(0, w.Entities.RotOf(id.Index));
        Assert.True(Do(w, Command.Remove(w.Tick, 0, NextSeq(), w.Entities.IdOf(w.EntityAt(10, 12)))));
        Assert.True(Do(w, Command.Rotate(w.Tick, 0, NextSeq(), id, 1)));
        Assert.Equal(-1, w.EntityAt(12, 10));
        Assert.Equal(id.Index, w.EntityAt(10, 12));
    }

    [Fact]
    public void WrongTickDuplicateAndStaleSeqAreDropped()
    {
        var w = NewWorld(); Join(w, 0);
        uint s = NextSeq();
        Assert.False(Do(w, Command.Place(w.Tick + 1, 0, s, 2, 5, 5)));       // wrong tick
        Assert.True(Do(w, Command.Place(w.Tick, 0, s, 2, 5, 5)));
        Assert.False(Do(w, Command.Place(w.Tick, 0, s, 2, 7, 7)));           // same seq again
        Assert.False(Do(w, Command.Place(w.Tick, 0, s - 1, 2, 9, 9)));       // older seq
        Assert.False(Do(w, Command.Place(w.Tick, 7, NextSeq(), 2, 9, 9)));   // not a player slot
    }

    [Fact]
    public void ClientsCannotIssueServerCommands()
    {
        var w = NewWorld();
        Assert.False(Do(w, new Command(w.Tick, 0, NextSeq(), CommandType.PlayerJoin, 0)));
        Assert.False(w.Avatars.Active[0]);
    }

    [Fact]
    public void AvatarMovesClampsAndLeavesWithTheServerCommand()
    {
        var w = NewWorld(); Join(w, 1);
        var start = w.Avatars.X[1];
        Assert.Equal(Fx.FromInt(32), start);
        Assert.True(Do(w, Command.Move(w.Tick, 1, NextSeq(), 5, -9)));  // clamped to (1, -1)
        Assert.Equal(1, w.Avatars.Dx[1]); Assert.Equal(-1, w.Avatars.Dy[1]);
        for (int i = 0; i < 59; i++) w.Step(default);
        Assert.Equal(World.AvatarSpeed.Raw * 60, (w.Avatars.X[1] - start).Raw);
        for (int i = 0; i < 2000; i++) w.Step(default);
        Assert.True(w.Avatars.Y[1] == Fx.Zero);                          // stopped at the top edge
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, 99999, CommandType.PlayerLeave, 1) });
        Assert.False(w.Avatars.Active[1]);
    }

    [Fact]
    public void HashChangesWithStateAndSubHashesPointAtTheArea()
    {
        var a = NewWorld(); var b = NewWorld();
        Join(a, 0); Join(b, 0);
        Assert.Equal(a.ComputeHash(), b.ComputeHash());
        var before = a.ComputeHash();
        Place(a, 0, 1, 4, 4);
        var after = a.ComputeHash();
        Assert.NotEqual(before.Full, after.Full);
        Assert.NotEqual(before.Tiles, after.Tiles);
        Assert.NotEqual(before.Entities, after.Entities);
        Assert.Equal("tiles", after.FirstDifference(b.ComputeHash()));
    }

    [Fact]
    public void HashIsStableAcrossRepeatedCalls()
    {
        var w = NewWorld(); Join(w, 0); Place(w, 0, 1, 4, 4);
        Assert.Equal(w.ComputeHash(), w.ComputeHash());
    }
}
