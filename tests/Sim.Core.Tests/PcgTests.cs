using Syndicate.Sim;
using Xunit;

namespace Syndicate.Sim.Tests;

public class PcgTests
{
    [Fact]
    public void MatchesReferenceVectors()
    {
        // pcg32-demo reference output for seed 42, sequence 54.
        var r = Pcg32.Create(42, 54);
        uint[] expected = { 0xa15c02b7, 0x7b47f409, 0xba1d3330, 0x83d2f293, 0xbfa4784b, 0xcbed606e };
        foreach (var e in expected) Assert.Equal(e, r.NextU32());
    }

    [Fact]
    public void SameSeedSameSequence()
    {
        var a = Pcg32.Create(1, 2); var b = Pcg32.Create(1, 2);
        for (int i = 0; i < 1000; i++) Assert.Equal(a.NextU32(), b.NextU32());
    }

    [Fact]
    public void StreamsPerSystemDiffer()
    {
        var a = Pcg32.ForSystem(99, (int)SystemId.Sources);
        var b = Pcg32.ForSystem(99, (int)SystemId.Belts);
        Assert.NotEqual(a.NextU32(), b.NextU32());
    }

    [Fact]
    public void BoundedStaysInRangeAndCoversIt()
    {
        var r = Pcg32.Create(7, 7);
        var seen = new bool[4];
        for (int i = 0; i < 400; i++)
        {
            uint v = r.NextBounded(4);
            Assert.True(v < 4);
            seen[v] = true;
        }
        foreach (var covered in seen) Assert.True(covered);
    }
}
