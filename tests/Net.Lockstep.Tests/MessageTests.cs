using System;
using System.IO;
using Syndicate.Net;
using Syndicate.Sim;
using Xunit;

namespace Syndicate.Net.Tests;

public class MessageTests
{
    private static WorldHash SomeHash(ulong salt) => new(salt, salt + 1, salt + 2, salt + 3, salt + 4, salt + 5, salt + 6);

    private static T RoundTrip<T>(T message) where T : NetMessage
    {
        NetMessage back = NetMessage.Decode(message.Encode());
        return Assert.IsType<T>(back);
    }

    [Fact]
    public void Hello_round_trips()
    {
        var m = RoundTrip(new HelloMsg { ProtocolVersion = 7, ContentHash = 0xDEADBEEFCAFEF00DUL, Name = "Nate é世" });
        Assert.Equal(7, m.ProtocolVersion);
        Assert.Equal(0xDEADBEEFCAFEF00DUL, m.ContentHash);
        Assert.Equal("Nate é世", m.Name);
    }

    [Fact]
    public void Overlong_names_are_cut_not_rejected()
    {
        var m = RoundTrip(new HelloMsg { Name = new string('x', 500) });
        Assert.Equal(Protocol.MaxNameBytes, m.Name.Length);
    }

    [Fact]
    public void Welcome_round_trips()
    {
        var m = RoundTrip(new WelcomeMsg { Slot = 3, TickRate = 60, InputDelay = 4, HashInterval = 60, ServerTick = 123456 });
        Assert.Equal(3, m.Slot);
        Assert.Equal(60, m.TickRate);
        Assert.Equal(4, m.InputDelay);
        Assert.Equal(60, m.HashInterval);
        Assert.Equal(123456u, m.ServerTick);
    }

    [Fact]
    public void Welcome_with_absurd_values_is_rejected()
    {
        Assert.Throws<InvalidDataException>(() => NetMessage.Decode(new WelcomeMsg { Slot = 0, TickRate = 0, InputDelay = 4, HashInterval = 60 }.Encode()));
        Assert.Throws<InvalidDataException>(() => NetMessage.Decode(new WelcomeMsg { Slot = 0, TickRate = 60, InputDelay = 100000, HashInterval = 60 }.Encode()));
        Assert.Throws<InvalidDataException>(() => NetMessage.Decode(new WelcomeMsg { Slot = 0, TickRate = 60, InputDelay = 4, HashInterval = 0 }.Encode()));
    }

    [Fact]
    public void Reject_round_trips()
    {
        Assert.Equal("nope", RoundTrip(new RejectMsg { Reason = "nope" }).Reason);
    }

    [Fact]
    public void Snapshot_chunk_round_trips_and_bounds_are_checked()
    {
        var data = new byte[] { 1, 2, 3, 250 };
        var m = RoundTrip(new SnapshotChunkMsg { Tick = 99, Index = 2, Count = 5, Data = data });
        Assert.Equal(99u, m.Tick);
        Assert.Equal(2, m.Index);
        Assert.Equal(5, m.Count);
        Assert.Equal(data, m.Data);

        Assert.Throws<InvalidDataException>(() => NetMessage.Decode(new SnapshotChunkMsg { Tick = 1, Index = 5, Count = 5, Data = data }.Encode()));
        Assert.Throws<InvalidDataException>(() => NetMessage.Decode(new SnapshotChunkMsg { Tick = 1, Index = 0, Count = 0, Data = data }.Encode()));
        Assert.Throws<InvalidDataException>(() => NetMessage.Decode(new SnapshotChunkMsg { Tick = 1, Index = 0, Count = 1, Data = new byte[Protocol.SnapshotChunkBytes + 1] }.Encode()));
    }

    [Fact]
    public void Submit_round_trips()
    {
        var m = RoundTrip(new SubmitMsg { CommandType = CommandType.PlaceBuilding, P0 = 5, P1 = -7, P2 = int.MaxValue, P3 = int.MinValue });
        Assert.Equal(CommandType.PlaceBuilding, m.CommandType);
        Assert.Equal(5, m.P0);
        Assert.Equal(-7, m.P1);
        Assert.Equal(int.MaxValue, m.P2);
        Assert.Equal(int.MinValue, m.P3);
    }

    [Fact]
    public void Tick_batch_round_trips_with_commands_in_order()
    {
        var cmds = new[]
        {
            new Command(77, 0, 1, CommandType.PlaceBuilding, 1, 10, 11, 2),
            new Command(77, 2, 9, CommandType.MoveAvatar, -1, 1),
            new Command(77, World.ServerPlayer, 4, CommandType.PlayerLeave, 1),
        };
        var m = RoundTrip(new TickBatchMsg { Tick = 77, Commands = cmds });
        Assert.Equal(77u, m.Tick);
        Assert.Equal(cmds.Length, m.Commands.Length);
        for (int i = 0; i < cmds.Length; i++)
        {
            Assert.Equal(cmds[i].Player, m.Commands[i].Player);
            Assert.Equal(cmds[i].Seq, m.Commands[i].Seq);
            Assert.Equal(cmds[i].Type, m.Commands[i].Type);
            Assert.Equal(cmds[i].P0, m.Commands[i].P0);
            Assert.Equal(cmds[i].P1, m.Commands[i].P1);
            Assert.Equal(cmds[i].P2, m.Commands[i].P2);
            Assert.Equal(cmds[i].P3, m.Commands[i].P3);
        }
    }

    [Fact]
    public void Empty_batch_is_a_valid_message()
    {
        var m = RoundTrip(new TickBatchMsg { Tick = 5 });
        Assert.Empty(m.Commands);
    }

    [Fact]
    public void Oversized_batch_is_rejected()
    {
        var big = new TickBatchMsg { Tick = 1, Commands = new Command[Protocol.MaxCommandsPerBatch + 1] };
        Assert.Throws<InvalidDataException>(() => NetMessage.Decode(big.Encode()));
    }

    [Fact]
    public void Hash_messages_round_trip()
    {
        var report = RoundTrip(new HashReportMsg { Tick = 120, Hash = SomeHash(10) });
        Assert.Equal(120u, report.Tick);
        Assert.True(report.Hash.Equals(SomeHash(10)));

        var mismatch = RoundTrip(new HashMismatchMsg
        {
            Tick = 180,
            Entries = new[] { new HashEntry(World.ServerPlayer, SomeHash(1)), new HashEntry(2, SomeHash(500)) },
        });
        Assert.Equal(180u, mismatch.Tick);
        Assert.Equal(2, mismatch.Entries.Length);
        Assert.Equal(World.ServerPlayer, mismatch.Entries[0].Slot);
        Assert.True(mismatch.Entries[1].Hash.Equals(SomeHash(500)));
    }

    [Fact]
    public void Ping_and_pong_round_trip()
    {
        Assert.Equal(-5L, RoundTrip(new PingMsg { Stamp = -5 }).Stamp);
        Assert.Equal(1L << 40, RoundTrip(new PongMsg { Stamp = 1L << 40 }).Stamp);
    }

    [Fact]
    public void Every_strict_prefix_of_a_message_is_rejected()
    {
        NetMessage[] samples =
        {
            new HelloMsg { Name = "abc", ContentHash = 5 },
            new WelcomeMsg { Slot = 1, TickRate = 60, InputDelay = 4, HashInterval = 60, ServerTick = 9 },
            new SnapshotChunkMsg { Tick = 1, Index = 0, Count = 1, Data = new byte[] { 1, 2, 3 } },
            new TickBatchMsg { Tick = 3, Commands = new[] { new Command(3, 0, 1, CommandType.MoveAvatar, 1, 0) } },
            new HashReportMsg { Tick = 60, Hash = SomeHash(3) },
            new HashMismatchMsg { Tick = 60, Entries = new[] { new HashEntry(1, SomeHash(4)) } },
        };
        foreach (NetMessage m in samples)
        {
            byte[] whole = m.Encode();
            for (int len = 0; len < whole.Length; len++)
            {
                byte[] part = new byte[len];
                Array.Copy(whole, part, len);
                var ex = Assert.Throws<InvalidDataException>(() => NetMessage.Decode(part));
                Assert.True(EndOfData.Is(ex), "a prefix of " + len + " bytes should read as truncated, got: " + ex.Message);
            }
        }
    }

    [Fact]
    public void Trailing_bytes_are_rejected()
    {
        byte[] ok = new PingMsg { Stamp = 1 }.Encode();
        byte[] longer = new byte[ok.Length + 1];
        Array.Copy(ok, longer, ok.Length);
        Assert.Throws<InvalidDataException>(() => NetMessage.Decode(longer));
    }

    [Fact]
    public void Unknown_message_types_are_rejected()
    {
        Assert.Throws<InvalidDataException>(() => NetMessage.Decode(new byte[] { 0 }));
        Assert.Throws<InvalidDataException>(() => NetMessage.Decode(new byte[] { 200, 1, 2, 3 }));
    }

    [Fact]
    public void Random_garbage_only_ever_fails_with_InvalidDataException()
    {
        var rng = Pcg32.Create(77, 1);
        for (int i = 0; i < 5000; i++)
        {
            var data = new byte[1 + (int)rng.NextBounded(80)];
            for (int j = 0; j < data.Length; j++) data[j] = (byte)rng.NextBounded(256);
            data[0] = (byte)(1 + rng.NextBounded(11)); // mostly real message types, so the field parsing is what gets hit
            try { NetMessage.Decode(data); }
            catch (InvalidDataException) { }
        }
    }
}
