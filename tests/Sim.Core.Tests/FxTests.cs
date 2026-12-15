using System;
using Syndicate.Sim;
using Xunit;

namespace Syndicate.Sim.Tests;

public class FxTests
{
    [Fact]
    public void IntRoundTrip()
    {
        Assert.Equal(5, Fx.FromInt(5).ToInt());
        Assert.Equal(-5, Fx.FromInt(-5).ToInt());
        Assert.Equal(Fx.OneRaw * 3, Fx.FromInt(3).Raw);
    }

    [Fact]
    public void AddSubtractNegate()
    {
        Assert.Equal(Fx.FromInt(7), Fx.FromInt(3) + Fx.FromInt(4));
        Assert.Equal(Fx.FromInt(-1), Fx.FromInt(3) - Fx.FromInt(4));
        Assert.Equal(Fx.FromInt(-3), -Fx.FromInt(3));
    }

    [Fact]
    public void MultiplyBasics()
    {
        Assert.Equal(Fx.FromInt(6), Fx.FromInt(2) * Fx.FromInt(3));
        Assert.Equal(Fx.FromRaw(Fx.OneRaw / 4), Fx.Half * Fx.Half);
        Assert.Equal(Fx.FromInt(-6), Fx.FromInt(-2) * Fx.FromInt(3));
    }

    [Fact]
    public void MultiplyRoundsTowardZero()
    {
        // 1 raw unit * 0.5 = 0.5 raw unit -> truncates to 0 for both signs (an arithmetic shift would give -1 for the negative case).
        Assert.Equal(0, (Fx.FromRaw(1) * Fx.Half).Raw);
        Assert.Equal(0, (Fx.FromRaw(-1) * Fx.Half).Raw);
        Assert.Equal(1, (Fx.FromRaw(3) * Fx.Half).Raw);
        Assert.Equal(-1, (Fx.FromRaw(-3) * Fx.Half).Raw);
    }

    [Fact]
    public void DivideBasicsAndRounding()
    {
        Assert.Equal(Fx.FromInt(2), Fx.FromInt(6) / Fx.FromInt(3));
        Assert.Equal(Fx.Half, Fx.One / Fx.FromInt(2));
        Assert.Equal(21845, (Fx.One / Fx.FromInt(3)).Raw);   // 65536/3 = 21845.33 truncated
        Assert.Equal(-21845, (Fx.FromInt(-1) / Fx.FromInt(3)).Raw);
        Assert.Throws<DivideByZeroException>(() => Fx.One / Fx.Zero);
    }

    [Fact]
    public void FromRatio()
    {
        Assert.Equal(Fx.Half, Fx.FromRatio(1, 2));
        Assert.Equal(Fx.FromRaw(4915), Fx.FromRatio(3, 40)); // 0.075
    }

    [Fact]
    public void FloorVersusToInt()
    {
        var neg = Fx.FromRaw(-Fx.OneRaw / 2); // -0.5
        Assert.Equal(0, neg.ToInt());
        Assert.Equal(-1, neg.Floor());
        Assert.Equal(2, (Fx.FromInt(2) + Fx.Half).Floor());
    }

    [Fact]
    public void ClampMinMaxAbs()
    {
        Assert.Equal(Fx.FromInt(5), Fx.Clamp(Fx.FromInt(9), Fx.Zero, Fx.FromInt(5)));
        Assert.Equal(Fx.Zero, Fx.Clamp(Fx.FromInt(-9), Fx.Zero, Fx.FromInt(5)));
        Assert.Equal(Fx.FromInt(2), Fx.Min(Fx.FromInt(2), Fx.FromInt(3)));
        Assert.Equal(Fx.FromInt(3), Fx.Max(Fx.FromInt(2), Fx.FromInt(3)));
        Assert.Equal(Fx.FromInt(4), Fx.Abs(Fx.FromInt(-4)));
    }

    [Fact]
    public void ToStringIsStable()
    {
        Assert.Equal("1.5000", (Fx.One + Fx.Half).ToString());
        Assert.Equal("-0.5000", (-Fx.Half).ToString());
    }

#if DEBUG
    [Fact]
    public void OverflowThrowsInDebugBuilds()
    {
        Assert.Throws<OverflowException>(() => Fx.FromInt(40000));
        Assert.Throws<OverflowException>(() => Fx.MaxValue + Fx.One);
    }
#endif
}
