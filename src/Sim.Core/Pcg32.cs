using System.Numerics;

namespace Reorg.Sim;

/// <summary>PCG32 (XSH-RR). Matches the reference implementation: Seed(42, 54) starts 0xa15c02b7, 0x7b47f409, ...</summary>
public struct Pcg32
{
    private const ulong Multiplier = 6364136223846793005UL;

    public ulong State;
    public ulong Inc;

    public static Pcg32 Create(ulong initState, ulong initSeq)
    {
        var r = new Pcg32 { State = 0, Inc = (initSeq << 1) | 1UL };
        r.NextU32();
        r.State += initState;
        r.NextU32();
        return r;
    }

    /// <summary>One stream per system: derived from the world seed and a fixed system id.</summary>
    public static Pcg32 ForSystem(ulong worldSeed, int systemId) => Create(worldSeed, (ulong)systemId);

    public uint NextU32()
    {
        ulong old = State;
        State = old * Multiplier + Inc;
        uint xorShifted = (uint)(((old >> 18) ^ old) >> 27);
        int rot = (int)(old >> 59);
        return BitOperations.RotateRight(xorShifted, rot);
    }

    /// <summary>Uniform value in [0, bound) without modulo bias (rejection sampling). bound must be &gt; 0.</summary>
    public uint NextBounded(uint bound)
    {
        uint threshold = unchecked(0u - bound) % bound; // (2^32 - bound) % bound
        while (true)
        {
            uint r = NextU32();
            if (r >= threshold) return r % bound;
        }
    }
}

/// <summary>Fixed ids for the per-system RNG streams. Never renumber: ids are part of the saved state.</summary>
public enum SystemId
{
    Avatars = 0,
    Sources = 1,
    Machines = 2,
    Belts = 3,
    Sinks = 4,
    Farming = 5,
    Count = 6,
}
