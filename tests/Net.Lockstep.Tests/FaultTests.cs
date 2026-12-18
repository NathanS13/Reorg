using System.IO;
using Reorg.Net;
using Reorg.Sim;
using Xunit;

namespace Reorg.Net.Tests;

/// <summary>Everything that should go wrong cleanly: bad peers, wrong data, divergence, lag and disconnects.</summary>
public class FaultTests
{
    [Fact]
    public void A_client_with_different_game_data_is_rejected_with_a_reason()
    {
        using var s = new SimulatedSession(NetKit.Options());
        var bad = s.AddClient("bad", null, contentHash: 12345);
        s.Run(20);
        Assert.Equal(ClientPhase.Rejected, bad.Client.Phase);
        Assert.Contains("content", bad.Client.RejectReason);
        Assert.Equal(0, s.Server.LiveClientCount);
    }

    [Fact]
    public void A_client_with_a_different_protocol_version_is_rejected()
    {
        using var s = new SimulatedSession(NetKit.Options());
        var raw = s.ConnectRaw();
        raw.Send(new HelloMsg { ProtocolVersion = 99, ContentHash = NetKit.Content.Hash, Name = "old" }.Encode());
        s.Step();

        Assert.True(raw.TryReceive(out var data));
        var reject = Assert.IsType<RejectMsg>(NetMessage.Decode(data));
        Assert.Contains("protocol", reject.Reason);
        Assert.Equal(0, s.Server.LiveClientCount);
    }

    [Fact]
    public void A_full_server_turns_the_next_player_away_and_keeps_the_others_running()
    {
        using var s = new SimulatedSession(NetKit.Options(o => o.MaxPlayers = 2));
        var a = s.AddClient("a");
        var b = s.AddClient("b");
        var c = s.AddClient("c");
        s.Run(60);

        Assert.True(a.Client.IsLive);
        Assert.True(b.Client.IsLive);
        Assert.Equal(ClientPhase.Rejected, c.Client.Phase);
        Assert.Contains("full", c.Client.RejectReason);
        Assert.Equal(2, s.Server.LiveClientCount);
    }

    [Fact]
    public void A_peer_that_sends_garbage_is_disconnected()
    {
        using var s = new SimulatedSession(NetKit.Options());
        var raw = s.ConnectRaw();
        raw.Send(new byte[] { 99, 1, 2, 3 });
        s.Step();
        Assert.False(raw.IsOpen);
    }

    [Fact]
    public void A_second_hello_is_a_protocol_error()
    {
        using var s = new SimulatedSession(NetKit.Options());
        var a = s.AddClient("a");
        s.Run(10);
        a.Connection.Send(new HelloMsg { ContentHash = NetKit.Content.Hash, Name = "again" }.Encode());
        s.Run(3);
        Assert.Equal(0, s.Server.LiveClientCount);
    }

    [Fact]
    public void Commands_a_client_has_no_right_to_send_are_counted_and_ignored()
    {
        using var s = new SimulatedSession(NetKit.Options());
        var a = s.AddClient("a");
        s.Run(30);
        Assert.True(a.Client.Submit(CommandType.PlayerJoin, 3)); // pretend to be the server and add a player
        Assert.True(a.Client.Submit(CommandType.PlayerLeave, 0));
        Assert.True(a.Client.Submit((CommandType)77, 1));
        s.Run(30);

        Assert.Equal(3, s.Server.RejectedSubmits);
        Assert.False(s.Server.World.Avatars.Active[3]);
        Assert.True(s.Server.World.Avatars.Active[a.Client.Slot]);
    }

    [Fact]
    public void A_hash_report_for_a_tick_off_the_interval_gets_the_client_dropped()
    {
        using var s = new SimulatedSession(NetKit.Options());
        var a = s.AddClient("a");
        s.Run(30);
        a.Connection.Send(new HashReportMsg { Tick = 61 }.Encode());
        s.Run(3);
        Assert.Equal(0, s.Server.LiveClientCount);
    }

    [Fact]
    public void A_hash_report_for_a_tick_in_the_future_gets_the_client_dropped()
    {
        using var s = new SimulatedSession(NetKit.Options());
        var a = s.AddClient("a");
        s.Run(30);
        a.Connection.Send(new HashReportMsg { Tick = 6000 }.Encode());
        s.Run(3);
        Assert.Equal(0, s.Server.LiveClientCount);
    }

    [Fact]
    public void A_client_whose_state_diverges_halts_the_session_with_a_diagnostic()
    {
        string? fileName = null, text = null;
        var ms = new MemoryStream();
        var opts = NetKit.Options(o =>
        {
            o.ReplayStream = ms;
            o.DiagnosticSink = (name, body) => { fileName = name; text = body; };
        });
        using var s = new SimulatedSession(opts);
        var honest = s.AddClient("honest", NetKit.Bot(1));
        var cheat = s.AddClient("cheat", NetKit.Bot(2));
        s.Run(100);
        Assert.True(cheat.Client.IsJoined);

        // Corrupt one client's private copy of the world: its avatar jumps, and the next hash report must give that away.
        cheat.Client.World!.Avatars.X[cheat.Client.Slot] = Fx.FromRaw(777777);
        s.Run(200);

        Assert.True(s.Server.Halted);
        Assert.Contains("mismatch", s.Server.HaltReason);
        Assert.NotNull(fileName);
        Assert.StartsWith("desync-tick", fileName);
        Assert.Contains("first difference from server: avatars", text);
        Assert.Equal(ClientPhase.Desynced, honest.Client.Phase);
        Assert.Equal(ClientPhase.Desynced, cheat.Client.Phase);
        Assert.NotNull(honest.Client.Mismatch);
        Assert.Equal(3, honest.Client.Mismatch!.Entries.Length); // the server's hash plus one per client

        // A halted session turns newcomers away, and the recording is closed properly for post-mortem replay.
        var late = s.AddClient("late");
        s.Run(10);
        Assert.Equal(ClientPhase.Rejected, late.Client.Phase);
        Assert.Contains("halted", late.Client.RejectReason);
        Assert.True(ReplayWriter.Read(ms.ToArray()).Complete);
    }

    [Fact]
    public void A_client_that_stops_reporting_is_kicked_and_the_rest_carry_on()
    {
        using var s = new SimulatedSession(NetKit.Options(o => o.MaxLagTicks = 150));
        var a = s.AddClient("a", NetKit.Bot(1));
        // A second player that joins and then never runs a tick or sends a hash.
        using var frozen = new LockstepClient(s.ConnectRaw(), NetKit.Content.Buildings, NetKit.Content.Recipes, NetKit.Content.Hash, "frozen", NetKit.Content.Unlocks);
        s.Run(100);
        Assert.Equal(2, s.Server.LiveClientCount);

        s.Run(400);
        Assert.Equal(1, s.Server.LiveClientCount);
        Assert.False(s.Server.Halted);
        Assert.True(s.Server.HashesChecked > 3);
        Assert.True(a.Client.IsJoined);
        Assert.Null(s.FindHashDisagreement());
    }

    [Fact]
    public void A_client_that_is_slow_but_keeps_reporting_is_not_kicked()
    {
        using var s = new SimulatedSession(NetKit.Options(o => o.MaxLagTicks = 150), 40, 10, 6);
        s.AddClient("far", NetKit.Bot(1));
        s.AddClient("farther", NetKit.Bot(2));
        s.Run(1200);
        Assert.Equal(2, s.Server.LiveClientCount);
        Assert.False(s.Server.Halted);
        Assert.Null(s.FindHashDisagreement());
    }

    [Fact]
    public void A_link_slower_than_the_input_delay_stalls_clients_but_never_desyncs_them()
    {
        using var s = new SimulatedSession(NetKit.Options(), latencyTicks: 8, jitterTicks: 6, netSeed: 21);
        var a = s.AddClient("a", NetKit.Bot(1));
        var b = s.AddClient("b", NetKit.Bot(2));
        s.Run(1800);
        Assert.True(a.Client.IsJoined);
        Assert.True(b.Client.IsJoined);
        Assert.Null(s.FindHashDisagreement());
        Assert.False(s.Server.Halted);
        Assert.True(s.Server.HashesChecked > 20);
    }
}
