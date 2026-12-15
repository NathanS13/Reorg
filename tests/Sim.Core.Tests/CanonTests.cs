using System;
using System.IO;
using System.Text;
using Syndicate.Sim;
using Xunit;

namespace Syndicate.Sim.Tests;

public class CanonTests
{
    [Fact]
    public void Fnv1a64KnownAnswers()
    {
        Assert.Equal(0xcbf29ce484222325UL, Fnv1a64Sink.Of(ReadOnlySpan<byte>.Empty));
        Assert.Equal(0xaf63dc4c8601ec8cUL, Fnv1a64Sink.Of(Encoding.ASCII.GetBytes("a")));
        Assert.Equal(0x85944171f73967e8UL, Fnv1a64Sink.Of(Encoding.ASCII.GetBytes("foobar")));
    }

    [Fact]
    public void WriterIsLittleEndianWithNoPadding()
    {
        var s = new ByteSink();
        s.WriteU8(1); s.WriteU16(0x0203); s.WriteU32(0x04050607); s.WriteI32(-2);
        Assert.Equal(new byte[] { 1, 0x03, 0x02, 0x07, 0x06, 0x05, 0x04, 0xFE, 0xFF, 0xFF, 0xFF }, s.ToArray());
    }

    [Fact]
    public void RoundTrip()
    {
        var s = new ByteSink();
        s.WriteU8(200); s.WriteI8(-5); s.WriteBool(true); s.WriteU16(65535); s.WriteU32(uint.MaxValue);
        s.WriteI32(int.MinValue); s.WriteU64(0x0123456789ABCDEFUL); s.WriteI64(-1234567890123L); s.WriteFx(Fx.FromRaw(-77));
        var r = new CanonReader(s.ToArray());
        Assert.Equal(200, r.ReadU8()); Assert.Equal(-5, r.ReadI8()); Assert.True(r.ReadBool());
        Assert.Equal(65535, r.ReadU16()); Assert.Equal(uint.MaxValue, r.ReadU32());
        Assert.Equal(int.MinValue, r.ReadI32()); Assert.Equal(0x0123456789ABCDEFUL, r.ReadU64());
        Assert.Equal(-1234567890123L, r.ReadI64()); Assert.Equal(-77, r.ReadFx().Raw);
        Assert.Equal(0, r.Remaining);
    }

    [Fact]
    public void ReadingPastTheEndThrows()
    {
        var r = new CanonReader(new byte[] { 1, 2 });
        Assert.Throws<InvalidDataException>(() => r.ReadU32());
    }

    [Fact]
    public void HashSinkMatchesHashingTheBytes()
    {
        var bytes = new ByteSink(); var hash = new Fnv1a64Sink();
        foreach (var sink in new CanonSink[] { bytes, hash }) { sink.WriteU32(123456); sink.WriteI64(-9); sink.WriteBool(true); }
        Assert.Equal(Fnv1a64Sink.Of(bytes.AsSpan()), hash.Hash);
    }

    [Fact]
    public void CommandRoundTripIsExactly26Bytes()
    {
        var c = new Command(77, 3, 12, CommandType.PlaceBuilding, 1, -5, 9, 2);
        var s = new ByteSink(); c.WriteTo(s);
        Assert.Equal(Command.WireSize, s.Length);
        Assert.Equal(26, s.Length);
        var d = Command.Read(new CanonReader(s.ToArray()));
        Assert.Equal((c.Tick, c.Player, c.Seq, c.Type, c.P0, c.P1, c.P2, c.P3), (d.Tick, d.Player, d.Seq, d.Type, d.P0, d.P1, d.P2, d.P3));
    }
}
