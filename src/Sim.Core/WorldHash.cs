using System;

namespace Reorg.Sim;

public readonly struct WorldHash : IEquatable<WorldHash>
{
    public readonly ulong Full, Tiles, Entities, Avatars, Belts, Economy, Rng, Meta;

    public WorldHash(ulong full, ulong tiles, ulong entities, ulong avatars, ulong belts, ulong economy, ulong rng, ulong meta)
    {
        Full = full; Tiles = tiles; Entities = entities; Avatars = avatars; Belts = belts; Economy = economy; Rng = rng; Meta = meta;
    }

    /// <summary>Name of the first sub-hash that differs, or null if all match. Used by desync diagnostics.</summary>
    public string? FirstDifference(WorldHash o)
    {
        if (Tiles != o.Tiles) return "tiles";
        if (Entities != o.Entities) return "entities";
        if (Avatars != o.Avatars) return "avatars";
        if (Belts != o.Belts) return "belts";
        if (Economy != o.Economy) return "economy";
        if (Rng != o.Rng) return "rng";
        if (Meta != o.Meta) return "meta";
        return null;
    }

    public void WriteTo(CanonSink s)
    {
        s.WriteU64(Full); s.WriteU64(Tiles); s.WriteU64(Entities); s.WriteU64(Avatars); s.WriteU64(Belts); s.WriteU64(Economy); s.WriteU64(Rng); s.WriteU64(Meta);
    }

    public static WorldHash Read(CanonReader r)
        => new(r.ReadU64(), r.ReadU64(), r.ReadU64(), r.ReadU64(), r.ReadU64(), r.ReadU64(), r.ReadU64(), r.ReadU64());

    /// <summary>Bytes on the wire and in replay files.</summary>
    public const int WireSize = 8 * 8;

    public bool Equals(WorldHash o) => Full == o.Full && Tiles == o.Tiles && Entities == o.Entities && Avatars == o.Avatars && Belts == o.Belts && Economy == o.Economy && Rng == o.Rng && Meta == o.Meta;
    public override bool Equals(object? obj) => obj is WorldHash h && Equals(h);
    public override int GetHashCode() => (int)Full;
    public override string ToString() => Full.ToString("X16");
}
