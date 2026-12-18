using System.IO;
using Reorg.Net;
using Reorg.Sim;
using Xunit;

namespace Reorg.Net.Tests;

/// <summary>Whole sessions in one process on a virtual clock: a server, several bot clients and a laggy link.</summary>
public class SessionTests
{
    [Fact]
    public void Two_bots_on_a_laggy_link_stay_in_sync()
    {
        using var s = new SimulatedSession(NetKit.Options(), latencyTicks: 2, jitterTicks: 2, netSeed: 11);
        var a = s.AddClient("a", NetKit.Bot(1));
        var b = s.AddClient("b", NetKit.Bot(2));
        s.Run(2400);

        Assert.True(a.Client.IsJoined);
        Assert.True(b.Client.IsJoined);
        Assert.NotEqual(a.Client.Slot, b.Client.Slot);
        Assert.Null(s.FindHashDisagreement());
        Assert.False(s.Server.Halted);
        Assert.True(s.Server.HashesChecked >= 30, "server compared " + s.Server.HashesChecked + " hashes");
        Assert.True(a.Bot!.Submitted > 50);
        Assert.True(s.Server.World.Entities.AliveCount > 10);
    }

    [Fact]
    public void The_same_seeds_give_the_same_world_every_time()
    {
        WorldHash Play()
        {
            using var s = new SimulatedSession(NetKit.Options(), 1, 1, 3);
            s.AddClient("a", NetKit.Bot(5));
            s.AddClient("b", NetKit.Bot(6));
            s.Run(900);
            return s.Server.World.ComputeHash();
        }
        Assert.True(Play().Equals(Play()));
    }

    [Fact]
    public void A_player_who_joins_mid_game_converges_with_everyone()
    {
        using var s = new SimulatedSession(NetKit.Options(), 1, 1, 5);
        s.AddClient("a", NetKit.Bot(10));
        s.AddClient("b", NetKit.Bot(11));
        s.Run(1000);
        Assert.True(s.Server.World.Entities.AliveCount > 10); // there is something to snapshot
        int checkedBefore = s.Server.HashesChecked;

        var late = s.AddClient("late", NetKit.Bot(12));
        s.Run(1500);

        Assert.True(late.Client.IsJoined);
        Assert.NotEmpty(late.Client.HashLog);
        Assert.True(late.Client.HashLog[0].Tick > 900);
        Assert.Null(s.FindHashDisagreement()); // the joiner's hashes equal everyone else's at every shared tick
        Assert.False(s.Server.Halted);
        Assert.True(s.Server.HashesChecked > checkedBefore + 15);
        Assert.Equal(3, s.Server.LiveClientCount);
    }

    [Fact]
    public void An_empty_server_does_not_advance_the_world()
    {
        using var s = new SimulatedSession(NetKit.Options());
        s.Run(300);
        Assert.Equal(0u, s.Server.World.Tick);

        s.AddClient("a");
        s.Run(100);
        Assert.True(s.Server.World.Tick > 50);
    }

    [Fact]
    public void A_server_that_keeps_running_when_empty_does_so_on_request()
    {
        using var s = new SimulatedSession(NetKit.Options(o => o.PauseWhenEmpty = false));
        s.Run(120);
        Assert.Equal(120u, s.Server.World.Tick);
    }

    [Fact]
    public void A_player_who_disconnects_has_the_avatar_removed_everywhere_and_the_slot_is_reusable()
    {
        using var s = new SimulatedSession(NetKit.Options());
        var a = s.AddClient("a", NetKit.Bot(1));
        var b = s.AddClient("b", NetKit.Bot(2));
        s.Run(300);
        int slot = b.Client.Slot;
        Assert.True(s.Server.World.Avatars.Active[slot]);

        s.Disconnect(b);
        s.Run(300);
        Assert.False(s.Server.World.Avatars.Active[slot]);
        Assert.False(a.Client.World!.Avatars.Active[slot]);
        Assert.Equal(1, s.Server.LiveClientCount);
        Assert.Null(s.FindHashDisagreement());

        var c = s.AddClient("c", NetKit.Bot(3));
        s.Run(400);
        Assert.Equal(slot, c.Client.Slot);
        Assert.True(c.Client.IsJoined);
        Assert.Null(s.FindHashDisagreement());
        Assert.False(s.Server.Halted);
    }

    [Fact]
    public void The_server_replay_reproduces_the_session_exactly()
    {
        var ms = new MemoryStream();
        var opts = NetKit.Options(o => o.ReplayStream = ms);
        var s = new SimulatedSession(opts, 2, 1, 3);
        s.AddClient("a", NetKit.Bot(21));
        s.AddClient("b", NetKit.Bot(22));
        s.Run(1500);
        uint serverTick = s.Server.World.Tick;
        WorldHash finalHash = s.Server.World.ComputeHash();
        s.Dispose(); // closes the replay

        ReplayData replay = ReplayWriter.Read(ms.ToArray());
        Assert.True(replay.Complete);
        Assert.False(replay.Truncated);
        Assert.Equal(serverTick, replay.EndTick);

        ReplayResult result = ReplayRunner.Run(replay, opts.Defs, opts.Recipes, out World replayed, unlocks: opts.Unlocks);
        Assert.True(result.Ok);
        Assert.True(result.HashesChecked >= 20, "checked " + result.HashesChecked);
        Assert.True(replayed.ComputeHash().Equals(finalHash));
    }

    [Fact]
    public void Four_bots_plus_a_late_joiner_never_desync_even_with_junk_commands()
    {
        using var s = new SimulatedSession(NetKit.Options(), 3, 3, 77);
        for (int i = 0; i < 4; i++) s.AddClient("bot" + i, NetKit.Bot(1000 + (ulong)i));
        s.Run(1500);
        s.AddClient("late", NetKit.Bot(2000));
        s.Run(1500);

        Assert.Null(s.FindHashDisagreement());
        Assert.False(s.Server.Halted);
        Assert.True(s.Server.HashesChecked >= 40, "checked " + s.Server.HashesChecked);
        Assert.Equal(0, s.Server.RejectedSubmits);              // bots only send real player commands
        Assert.True(s.Server.World.DroppedCommands > 0);        // but some of those are invalid and get dropped identically everywhere
        Assert.True(s.Server.World.AppliedCommands > 100);
        Assert.Equal(5, s.Server.LiveClientCount);
        foreach (var c in s.Clients) Assert.True(c.Client.IsJoined);
    }

    [Fact]
    public void Input_delay_zero_works_as_well()
    {
        using var s = new SimulatedSession(NetKit.Options(o => o.InputDelay = 0));
        var a = s.AddClient("a", NetKit.Bot(1));
        var b = s.AddClient("b", NetKit.Bot(2));
        s.Run(600);
        Assert.True(a.Client.IsJoined);
        Assert.True(b.Client.IsJoined);
        Assert.Null(s.FindHashDisagreement());
        Assert.False(s.Server.Halted);
    }

    [Fact]
    public void A_long_input_delay_is_handled()
    {
        using var s = new SimulatedSession(NetKit.Options(o => o.InputDelay = 30), 5, 5, 8);
        var a = s.AddClient("a", NetKit.Bot(1));
        var b = s.AddClient("b", NetKit.Bot(2));
        s.Run(900);
        Assert.True(a.Client.IsJoined);
        Assert.True(b.Client.IsJoined);
        Assert.Null(s.FindHashDisagreement());
        Assert.False(s.Server.Halted);
    }
}
