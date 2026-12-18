using System;
using System.IO;
using Reorg.Net;
using Reorg.Sim;
using Xunit;

namespace Reorg.Net.Tests;

public class ClientTests
{
    private static LockstepClient NewClient(MemoryConnection end, string name = "x")
        => new(end, NetKit.Content.Buildings, NetKit.Content.Recipes, NetKit.Content.Hash, name, NetKit.Content.Unlocks);

    [Fact]
    public void A_client_never_runs_a_tick_whose_batch_has_not_arrived()
    {
        var opts = NetKit.Options();
        using var server = new LockstepServer(opts);
        var listener = new MemoryListener();
        server.AddListener(listener);
        using var client = NewClient(listener.Connect(), "solo");

        server.Poll();
        client.Poll();
        Assert.Equal(ClientPhase.Live, client.Phase);
        Assert.Equal(4, client.InputDelay);
        Assert.Equal(4, client.BufferedTicks); // the join package carries the batches for ticks 0..3

        int ran = 0;
        while (client.TryStep(countStall: false)) ran++;
        Assert.Equal(4, ran);
        Assert.Equal(4u, client.Tick);
        Assert.False(client.TryStep());
        Assert.Equal(1u, client.StallCount);
        Assert.False(client.IsJoined); // the join command sits in batch 4, which has not arrived yet

        server.Tick();
        client.Poll();
        Assert.True(client.TryStep());
        Assert.True(client.IsJoined);
        Assert.Equal(5u, client.Tick);
    }

    [Fact]
    public void Catch_up_is_capped_and_never_negative()
    {
        var opts = NetKit.Options();
        using var server = new LockstepServer(opts);
        var listener = new MemoryListener();
        server.AddListener(listener);
        using var client = NewClient(listener.Connect());
        server.Poll();
        client.Poll();
        Assert.Equal(0, client.CatchUpTicks(64));

        for (int i = 0; i < 10; i++) server.Tick();
        client.Poll();
        Assert.Equal(14, client.BufferedTicks);
        Assert.Equal(9, client.CatchUpTicks(64));
        Assert.Equal(3, client.CatchUpTicks(3));
    }

    [Fact]
    public void The_client_reports_its_hash_on_the_interval_and_keeps_a_log()
    {
        var opts = NetKit.Options(o => o.HashInterval = 30);
        using var server = new LockstepServer(opts);
        var listener = new MemoryListener();
        server.AddListener(listener);
        using var client = NewClient(listener.Connect());
        for (int i = 0; i < 100; i++)
        {
            server.Poll();
            server.Tick();
            client.Poll();
            while (client.TryStep(countStall: false)) { }
        }
        Assert.True(client.HashLog.Count >= 3);
        Assert.Equal(30u, client.HashLog[0].Tick);
        Assert.Equal(60u, client.HashLog[1].Tick);
        Assert.False(server.Halted);
        Assert.True(server.HashesChecked >= 2);
    }

    [Fact]
    public void Garbage_from_the_server_closes_the_client_instead_of_crashing_it()
    {
        MemoryConnection.CreatePair(out var clientEnd, out var serverEnd);
        using var client = NewClient(clientEnd);
        serverEnd.Send(new byte[] { 200, 1, 2 });
        client.Poll();
        Assert.Equal(ClientPhase.Closed, client.Phase);
        Assert.NotNull(client.Error);
        Assert.False(client.TryStep());
        Assert.False(client.Submit(CommandType.MoveAvatar, 1, 0));
    }

    [Fact]
    public void A_tick_batch_before_the_welcome_is_a_protocol_error()
    {
        MemoryConnection.CreatePair(out var clientEnd, out var serverEnd);
        using var client = NewClient(clientEnd);
        serverEnd.Send(new TickBatchMsg { Tick = 0 }.Encode());
        client.Poll();
        Assert.Equal(ClientPhase.Closed, client.Phase);
    }

    [Fact]
    public void Snapshot_chunks_out_of_order_are_a_protocol_error()
    {
        MemoryConnection.CreatePair(out var clientEnd, out var serverEnd);
        using var client = NewClient(clientEnd);
        serverEnd.Send(new WelcomeMsg { Slot = 0, TickRate = 60, InputDelay = 4, HashInterval = 60 }.Encode());
        serverEnd.Send(new SnapshotChunkMsg { Tick = 0, Index = 1, Count = 2, Data = new byte[] { 1 } }.Encode());
        client.Poll();
        Assert.Equal(ClientPhase.Closed, client.Phase);
    }

    [Fact]
    public void A_corrupt_snapshot_is_rejected_cleanly()
    {
        MemoryConnection.CreatePair(out var clientEnd, out var serverEnd);
        using var client = NewClient(clientEnd);
        serverEnd.Send(new WelcomeMsg { Slot = 0, TickRate = 60, InputDelay = 4, HashInterval = 60 }.Encode());
        serverEnd.Send(new SnapshotChunkMsg { Tick = 0, Index = 0, Count = 1, Data = new byte[] { 1, 2, 3, 4, 5 } }.Encode());
        client.Poll();
        Assert.Equal(ClientPhase.Closed, client.Phase);
        Assert.NotNull(client.Error);
        Assert.Null(client.World);
    }

    [Fact]
    public void A_snapshot_that_disagrees_with_its_header_tick_is_rejected()
    {
        // Build a real snapshot of a world at tick 3, but claim it was taken at tick 5.
        World w = NetKit.Content.CreateWorld(2, 2, 1);
        for (int i = 0; i < 3; i++) w.Step(Array.Empty<Command>());
        byte[] compressed = SnapshotCodec.Compress(w.SnapshotBytes());

        MemoryConnection.CreatePair(out var clientEnd, out var serverEnd);
        using var client = NewClient(clientEnd);
        serverEnd.Send(new WelcomeMsg { Slot = 0, TickRate = 60, InputDelay = 4, HashInterval = 60 }.Encode());
        foreach (var chunk in SnapshotCodec.Split(5, compressed)) serverEnd.Send(chunk.Encode());
        client.Poll();
        Assert.Equal(ClientPhase.Closed, client.Phase);
    }

    [Fact]
    public void A_rejected_client_stays_rejected_and_does_nothing()
    {
        MemoryConnection.CreatePair(out var clientEnd, out var serverEnd);
        using var client = NewClient(clientEnd);
        serverEnd.Send(new RejectMsg { Reason = "full" }.Encode());
        client.Poll();
        Assert.Equal(ClientPhase.Rejected, client.Phase);
        Assert.Equal("full", client.RejectReason);
        Assert.False(client.Submit(CommandType.MoveAvatar));
        Assert.False(client.TryStep());
    }

    [Fact]
    public void Snapshot_codec_round_trips_and_splits_into_bounded_chunks()
    {
        var raw = new byte[200_000];
        var rng = Pcg32.Create(5, 5);
        for (int i = 0; i < raw.Length; i++) raw[i] = (byte)(rng.NextBounded(4) == 0 ? rng.NextBounded(256) : 7); // compressible but not trivial
        byte[] compressed = SnapshotCodec.Compress(raw);
        Assert.True(compressed.Length < raw.Length);
        Assert.Equal(raw, SnapshotCodec.Decompress(compressed));

        var big = new byte[Protocol.SnapshotChunkBytes * 3 + 10];
        var chunks = SnapshotCodec.Split(42, big);
        Assert.Equal(4, chunks.Length);
        for (int i = 0; i < chunks.Length; i++)
        {
            Assert.Equal(i, chunks[i].Index);
            Assert.Equal(4, chunks[i].Count);
            Assert.Equal(42u, chunks[i].Tick);
            Assert.True(chunks[i].Data.Length <= Protocol.SnapshotChunkBytes);
        }
        Assert.Equal(10, chunks[3].Data.Length);
        Assert.Single(SnapshotCodec.Split(1, Array.Empty<byte>()));
    }

    [Fact]
    public void Decompressing_garbage_throws_InvalidDataException()
    {
        Assert.Throws<InvalidDataException>(() => SnapshotCodec.Decompress(new byte[] { 1, 2, 3, 4, 5 }));
    }

    [Fact]
    public void FixedStep_turns_elapsed_time_into_whole_steps()
    {
        var f = new FixedStep(60);
        int total = 0;
        for (int i = 0; i < 600; i++) total += f.Advance(1.0 / 60.0, 5);
        Assert.InRange(total, 599, 600);

        var slow = new FixedStep(60);
        Assert.Equal(5, slow.Advance(100.0, 5)); // a long hitch drops the backlog instead of spiralling
        Assert.Equal(0, slow.Advance(0.0, 5));

        var half = new FixedStep(60);
        Assert.Equal(0, half.Advance(0.5 / 60.0, 5));
        Assert.InRange(half.Fraction, 0.49, 0.51);
        Assert.Equal(1.0 / 60.0, half.StepSeconds, 12);
    }
}

public class HandActionTests
{
    // The server once refused plant, harvest and deposit commands from clients (its allow-list stopped at MoveAvatar), so a person
    // could never plant by hand. The bots never use their hands, so no other test noticed.
    [Fact]
    public void A_client_can_plant_a_seed_by_hand()
    {
        var opts = NetKit.Options(o => o.StartingCash = 100_000);
        using var server = new LockstepServer(opts);
        var listener = new MemoryListener();
        server.AddListener(listener);
        using var client = new LockstepClient(listener.Connect(), NetKit.Content.Buildings, NetKit.Content.Recipes, NetKit.Content.Hash, "hand", NetKit.Content.Unlocks);

        void Pump(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                server.Poll();
                server.Tick();
                client.Poll();
                while (client.TryStep(countStall: false)) { }
            }
        }

        Pump(10);
        Assert.True(client.IsJoined);
        int plot = NetKit.Content.BuildingId("cannabis_plot");
        Assert.True(client.Submit(CommandType.PlaceBuilding, plot, 30, 30, 0));   // the avatar starts at the middle of the map, on this plot
        Pump(10);
        World w = client.World!;
        long before = w.Balance(client.Slot);

        Assert.True(client.Submit(CommandType.PlantSeed, 31, 31));
        Pump(10);

        Assert.Equal(0, server.RejectedSubmits);
        Assert.Equal(PlantStage.Seed, w.PlantAt(31, 31));
        Assert.True(w.Balance(client.Slot) < before, "planting by hand should cost the seed money");
    }
}

public class UnlockOverTheNetworkTests
{
    private static (LockstepServer Server, LockstepClient Client, Action<int> Pump) Start()
    {
        var opts = NetKit.Options(o => { o.StartingCash = 100_000; o.AllowCheats = true; });   // cheats on, so the walk covers every type
        var server = new LockstepServer(opts);
        var listener = new MemoryListener();
        server.AddListener(listener);
        var client = new LockstepClient(listener.Connect(), NetKit.Content.Buildings, NetKit.Content.Recipes, NetKit.Content.Hash, "buyer", NetKit.Content.Unlocks);
        void Pump(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                server.Poll();
                server.Tick();
                client.Poll();
                while (client.TryStep(countStall: false)) { }
            }
        }
        Pump(10);
        return (server, client, Pump);
    }

    // Every player command type must get through the server's allow-list. A type added to the enum but not to the list is dropped
    // silently (it happened with the hand actions in M1), so this walks the whole enum.
    [Fact]
    public void Every_command_type_a_player_can_send_is_accepted_by_the_server()
    {
        var (server, client, pump) = Start();
        using (server) using (client)
        {
            Assert.True(client.IsJoined);
            foreach (CommandType type in Enum.GetValues<CommandType>())
            {
                if (type == CommandType.None || (byte)type >= 250) continue;
                Assert.True(client.Submit(type, 1, 1, 1, 1));
                pump(6);
                Assert.True(server.RejectedSubmits == 0, "the server refused a client's " + type + " command");
            }

            // the server-only commands must still be refused
            Assert.True(client.Submit(CommandType.PlayerJoin, 3, 1_000_000));
            pump(6);
            Assert.Equal(1, server.RejectedSubmits);
        }
    }

    [Fact]
    public void A_client_can_buy_an_unlock_and_then_place_what_it_opens()
    {
        var (server, client, pump) = Start();
        using (server) using (client)
        {
            World w = client.World!;
            byte gummy = NetKit.Content.UnlockId("gummy_line");
            int mixer = NetKit.Content.BuildingId("mixer");
            long start = w.Balance(client.Slot);

            Assert.True(client.Submit(CommandType.PlaceBuilding, mixer, 5, 5, 0));
            pump(10);
            Assert.Equal(-1, w.EntityAt(5, 5));                  // locked: nothing built, nothing charged
            Assert.Equal(start, w.Balance(client.Slot));

            Assert.True(client.Submit(CommandType.Unlock, gummy));
            pump(10);
            Assert.True(w.IsUnlocked(client.Slot, gummy));
            Assert.Equal(start - NetKit.Content.Unlocks[gummy].Cost, w.Balance(client.Slot));

            Assert.True(client.Submit(CommandType.PlaceBuilding, mixer, 5, 5, 0));
            pump(10);
            Assert.True(w.EntityAt(5, 5) >= 0);
            Assert.Equal(0, server.RejectedSubmits);
        }
    }
}

public class CheatForwardingTests
{
    private static (long Cash, uint Rejected) Run(bool allow)
    {
        var opts = NetKit.Options(o => { o.StartingCash = 1000; o.AllowCheats = allow; });
        using var server = new LockstepServer(opts);
        var listener = new MemoryListener();
        server.AddListener(listener);
        using var client = new LockstepClient(listener.Connect(), NetKit.Content.Buildings, NetKit.Content.Recipes, NetKit.Content.Hash, "cheat", NetKit.Content.Unlocks);
        void Pump(int ticks)
        {
            for (int i = 0; i < ticks; i++) { server.Poll(); server.Tick(); client.Poll(); while (client.TryStep(countStall: false)) { } }
        }
        Pump(10);
        Assert.True(client.IsJoined);
        client.Submit(CommandType.Cheat, World.CheatCash, 20000);
        Pump(10);
        return (client.World!.Balance(client.Slot), (uint)server.RejectedSubmits);
    }

    [Fact]
    public void A_server_forwards_cheats_only_when_it_is_allowed_to()
    {
        var on = Run(true);
        Assert.Equal(21000, on.Cash);
        Assert.Equal(0u, on.Rejected);

        var off = Run(false);
        Assert.Equal(1000, off.Cash);
        Assert.Equal(1u, off.Rejected);
    }
}
