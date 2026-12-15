using System;

namespace Syndicate.Sim;

/// <summary>
/// Signed Q16.16 fixed-point number stored in an int.
/// Multiply and divide use a 64-bit intermediate and round toward zero.
/// In DEBUG builds a result that does not fit throws; in release it wraps (the same on every machine).
/// </summary>
public readonly struct Fx : IEquatable<Fx>, IComparable<Fx>
{
    public const int FracBits = 16;
    public const int OneRaw = 1 << FracBits;

    public readonly int Raw;

    private Fx(int raw) { Raw = raw; }

    public static readonly Fx Zero = new(0);
    public static readonly Fx One = new(OneRaw);
    public static readonly Fx Half = new(OneRaw / 2);
    public static readonly Fx MaxValue = new(int.MaxValue);
    public static readonly Fx MinValue = new(int.MinValue);

    public static Fx FromRaw(int raw) => new(raw);
    public static Fx FromInt(int v) => new(Narrow((long)v << FracBits));

    /// <summary>numerator / denominator, rounded toward zero. Use this for constants instead of float literals.</summary>
    public static Fx FromRatio(int numerator, int denominator) => FromInt(numerator) / FromInt(denominator);

    private static int Narrow(long v)
    {
#if DEBUG
        if (v > int.MaxValue || v < int.MinValue) throw new OverflowException("Fx overflow");
#endif
        return unchecked((int)v);
    }

    /// <summary>Integer part, rounded toward zero.</summary>
    public int ToInt() => Raw / OneRaw;

    /// <summary>Integer part, rounded toward negative infinity (use for tile coordinates).</summary>
    public int Floor() => Raw >> FracBits;

    public static Fx operator +(Fx a, Fx b) => new(Narrow((long)a.Raw + b.Raw));
    public static Fx operator -(Fx a, Fx b) => new(Narrow((long)a.Raw - b.Raw));
    public static Fx operator -(Fx a) => new(Narrow(-(long)a.Raw));
    public static Fx operator *(Fx a, Fx b) => new(Narrow((long)a.Raw * b.Raw / OneRaw));
    public static Fx operator *(Fx a, int k) => new(Narrow((long)a.Raw * k));
    public static Fx operator /(Fx a, Fx b)
    {
        if (b.Raw == 0) throw new DivideByZeroException();
        return new(Narrow(((long)a.Raw << FracBits) / b.Raw));
    }

    public static bool operator ==(Fx a, Fx b) => a.Raw == b.Raw;
    public static bool operator !=(Fx a, Fx b) => a.Raw != b.Raw;
    public static bool operator <(Fx a, Fx b) => a.Raw < b.Raw;
    public static bool operator >(Fx a, Fx b) => a.Raw > b.Raw;
    public static bool operator <=(Fx a, Fx b) => a.Raw <= b.Raw;
    public static bool operator >=(Fx a, Fx b) => a.Raw >= b.Raw;

    public static Fx Abs(Fx a) => a.Raw < 0 ? -a : a;
    public static Fx Min(Fx a, Fx b) => a.Raw <= b.Raw ? a : b;
    public static Fx Max(Fx a, Fx b) => a.Raw >= b.Raw ? a : b;
    public static Fx Clamp(Fx v, Fx lo, Fx hi) => v.Raw < lo.Raw ? lo : (v.Raw > hi.Raw ? hi : v);

    public bool Equals(Fx other) => Raw == other.Raw;
    public override bool Equals(object? obj) => obj is Fx f && f.Raw == Raw;
    public override int GetHashCode() => Raw; // never used for state; required by the language
    public int CompareTo(Fx other) => Raw.CompareTo(other.Raw);

    /// <summary>Debug text using integer math only (4 decimals, truncated).</summary>
    public override string ToString()
    {
        long r = Raw;
        bool neg = r < 0;
        if (neg) r = -r;
        long whole = r >> FracBits;
        long frac = ((r & (OneRaw - 1)) * 10000) >> FracBits;
        return (neg ? "-" : "") + whole + "." + frac.ToString().PadLeft(4, '0');
    }
}
