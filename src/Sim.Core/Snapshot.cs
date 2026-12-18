using System;
using System.IO;

namespace Reorg.Sim;

/// <summary>
/// Save and load (M0 spec 4.5). A snapshot is the complete simulation state in the canonical format, followed by the full
/// state hash. Loading rebuilds a world, then recomputes the hash and refuses the data if it does not match, so a corrupt
/// or incomplete snapshot is rejected instead of silently producing a different world.
/// Not stored, because it is rebuilt: tile occupancy (derived from the entities), the belt "moved" render hint, and the
/// per-lane entry stamps (they only matter within a single tick).
/// </summary>
public sealed partial class World
{
    public const uint SnapshotMagic = 0x57_4E_59_53; // bytes "SYNW"
    public const int MaxChunksPerSide = 64;

    /// <summary>Write the whole state. The world is not changed.</summary>
    public void WriteSnapshot(CanonSink s)
    {
        s.WriteU32(SnapshotMagic);
        s.WriteI32(FormatVersion);
        s.WriteI32(ChunksX); s.WriteI32(ChunksY); s.WriteU64(Seed);
        s.WriteU32(Tick); s.WriteU32(AppliedCommands); s.WriteU32(DroppedCommands); s.WriteU32(TotalEmitted);
        for (int i = 0; i < _lastSeq.Length; i++) s.WriteU32(_lastSeq[i]);
        for (int i = 0; i < _rng.Length; i++) { s.WriteU64(_rng[i].State); s.WriteU64(_rng[i].Inc); }
        Avatars.WriteState(s);
        WriteEconomy(s);
        Entities.WriteState(s);
        WriteFarm(s);

        // Belt slots are mostly empty, so write only the occupied ones.
        int used = 0;
        for (int i = 0; i < _slots.Length; i++) if (_slots[i] != 0) used++;
        s.WriteI32(_slots.Length);
        s.WriteI32(used);
        for (int i = 0; i < _slots.Length; i++)
            if (_slots[i] != 0) { s.WriteI32(i); s.WriteI32(_slots[i]); }

        s.WriteU64(ComputeHash().Full);
    }

    public byte[] SnapshotBytes()
    {
        var sink = new ByteSink(1 << 16);
        WriteSnapshot(sink);
        return sink.ToArray();
    }

    /// <summary>Rebuild a world from a snapshot. Throws <see cref="InvalidDataException"/> for anything that is not a complete, consistent snapshot.</summary>
    public static World ReadSnapshot(byte[] data, BuildingDef[] defs, RecipeDef[]? recipes = null, UnlockDef[]? unlocks = null)
    {
        var r = new CanonReader(data);
        if (r.ReadU32() != SnapshotMagic) throw new InvalidDataException("not a world snapshot");
        int version = r.ReadI32();
        if (version != FormatVersion) throw new InvalidDataException("unsupported snapshot version " + version);
        int cx = r.ReadI32(), cy = r.ReadI32();
        ulong seed = r.ReadU64();
        if (cx <= 0 || cy <= 0 || cx > MaxChunksPerSide || cy > MaxChunksPerSide) throw new InvalidDataException("world size out of range");

        var w = new World(cx, cy, seed, defs, recipes, unlocks);
        w.Tick = r.ReadU32();
        w.AppliedCommands = r.ReadU32();
        w.DroppedCommands = r.ReadU32();
        w.TotalEmitted = r.ReadU32();
        for (int i = 0; i < w._lastSeq.Length; i++) w._lastSeq[i] = r.ReadU32();
        for (int i = 0; i < w._rng.Length; i++)
        {
            ulong state = r.ReadU64(), inc = r.ReadU64();
            w._rng[i] = new Pcg32 { State = state, Inc = inc };
        }
        w.Avatars.ReadState(r);
        w.ReadEconomy(r);
        w.Entities.ReadState(r);
        w.RebuildOccupancy();
        w.ReadFarm(r);

        int total = r.ReadI32();
        if (total != w._slots.Length) throw new InvalidDataException("belt slot count does not match the world size");
        int used = r.ReadI32();
        if (used < 0 || used > total) throw new InvalidDataException("belt item count out of range");
        for (int i = 0; i < used; i++)
        {
            int index = r.ReadI32(), item = r.ReadI32();
            if (index < 0 || index >= total || item == 0) throw new InvalidDataException("bad belt slot entry");
            w._slots[index] = item;
        }

        ulong expected = r.ReadU64();
        if (r.Remaining != 0) throw new InvalidDataException("extra bytes after the snapshot");
        if (w.ComputeHash().Full != expected) throw new InvalidDataException("snapshot hash does not match its contents");
        return w;
    }

    /// <summary>Tile occupancy is derived from the entity list. Rejects entities that are unknown, out of bounds or overlapping.</summary>
    private void RebuildOccupancy()
    {
        for (int e = 0; e < Entities.HighWater; e++)
        {
            if (!Entities.IsAlive(e)) continue;
            if (!TryGetDef(Entities.TypeOf(e), out var def)) throw new InvalidDataException("entity of unknown building type");
            int rot = Entities.RotOf(e);
            if (rot > 3 || (!def.Rotatable && rot != 0)) throw new InvalidDataException("entity has an invalid rotation");
            Footprint(def, rot, out int w, out int h);
            if (!FootprintFree(Entities.XOf(e), Entities.YOf(e), w, h, -1)) throw new InvalidDataException("entity is out of bounds or overlaps another");
            SetFootprint(Entities.XOf(e), Entities.YOf(e), w, h, e + 1);
        }
    }
}
