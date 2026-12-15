using System;

namespace Syndicate.Sim;

/// <summary>Static description of a building type. Loaded by Sim.Content later; hard-coded in tests for now.</summary>
public enum BuildingKind : byte
{
    Inert = 0,
    Belt = 1,      // one tile, rotation = flow direction
    Source = 2,    // one tile, rotation = output direction, Param = ticks between emissions
    Sink = 3,      // one tile, accepts items from any belt that points at it and counts them
    Splitter = 4,  // two tiles side by side across the flow, rotation = flow direction
    Processor = 5, // 2x2 machine, rotation = output side, Param = default recipe id (see Machines.cs)
}

/// <summary>Item ids. An item in a belt slot is (type | variant << 8); 0 means empty.</summary>
public static class Item
{
    public const int Raw = 1;
    public const int Product = 2;
    public static int TypeOf(int item) => item & 0xFF;
    public static int VariantOf(int item) => (item >> 8) & 0xFF;
}

public readonly struct BuildingDef
{
    public readonly ushort Id;       // 0 is reserved: "no such building"
    public readonly byte Width;
    public readonly byte Height;
    public readonly bool Rotatable;
    public readonly BuildingKind Kind;
    public readonly int Param;

    public BuildingDef(ushort id, byte width, byte height, bool rotatable, BuildingKind kind = BuildingKind.Inert, int param = 0)
    {
        Id = id; Width = width; Height = height; Rotatable = rotatable; Kind = kind; Param = param;
    }
}

/// <summary>Struct-of-arrays entity storage. Lowest free index is always reused first, so ids come out identical on every client.</summary>
public sealed class EntityPool
{
    private int[] _gen;
    private bool[] _alive;
    private ushort[] _type;
    private int[] _x, _y;
    private byte[] _rot;
    private int[] _a, _b;     // per-entity state words: source cooldown / splitter toggle / sink count, and a second word
    private int _highWater;   // indices >= this were never used
    private int _hint;        // every index below this is alive
    public int AliveCount { get; private set; }

    public EntityPool(int capacity = 64)
    {
        _gen = new int[capacity]; _alive = new bool[capacity]; _type = new ushort[capacity];
        _x = new int[capacity]; _y = new int[capacity]; _rot = new byte[capacity];
        _a = new int[capacity]; _b = new int[capacity];
    }

    /// <summary>One past the highest index ever used. Iterate 0 .. HighWater-1 and skip dead slots.</summary>
    public int HighWater => _highWater;

    public bool IsAlive(int index) => (uint)index < (uint)_highWater && _alive[index];
    public bool IsValid(EntityId id) => IsAlive(id.Index) && _gen[id.Index] == id.Generation;
    public EntityId IdOf(int index) => new(index, _gen[index]);
    public ushort TypeOf(int index) => _type[index];
    public int XOf(int index) => _x[index];
    public int YOf(int index) => _y[index];
    public byte RotOf(int index) => _rot[index];
    public void SetRot(int index, byte rot) => _rot[index] = rot;
    public int GetA(int index) => _a[index];
    public void SetA(int index, int v) => _a[index] = v;
    public int GetB(int index) => _b[index];
    public void SetB(int index, int v) => _b[index] = v;

    public EntityId Create(ushort type, int x, int y, byte rot)
    {
        int i = _hint;
        while (i < _highWater && _alive[i]) i++;
        if (i == _highWater)
        {
            if (i == _gen.Length) Grow();
            _gen[i] = 1; // fresh slot
            _highWater++;
        }
        _alive[i] = true; _type[i] = type; _x[i] = x; _y[i] = y; _rot[i] = rot; _a[i] = 0; _b[i] = 0;
        _hint = i + 1;
        AliveCount++;
        return new EntityId(i, _gen[i]);
    }

    public bool Destroy(EntityId id)
    {
        if (!IsValid(id)) return false;
        _alive[id.Index] = false;
        _gen[id.Index]++;
        if (id.Index < _hint) _hint = id.Index;
        AliveCount--;
        return true;
    }

    private void Grow()
    {
        int n = _gen.Length * 2;
        Array.Resize(ref _gen, n); Array.Resize(ref _alive, n); Array.Resize(ref _type, n);
        Array.Resize(ref _x, n); Array.Resize(ref _y, n); Array.Resize(ref _rot, n); Array.Resize(ref _a, n); Array.Resize(ref _b, n);
    }

    public void WriteState(CanonSink s)
    {
        s.WriteI32(_highWater);
        for (int i = 0; i < _highWater; i++)
        {
            s.WriteI32(_gen[i]);
            s.WriteBool(_alive[i]);
            if (_alive[i]) { s.WriteU16(_type[i]); s.WriteI32(_x[i]); s.WriteI32(_y[i]); s.WriteU8(_rot[i]); s.WriteI32(_a[i]); s.WriteI32(_b[i]); }
        }
    }
}

/// <summary>Per-player debug avatars. Movement is intent (direction), applied every tick by the avatar system.</summary>
public sealed class Avatars
{
    public const int MaxPlayers = 5;
    public readonly bool[] Active = new bool[MaxPlayers];
    public readonly Fx[] X = new Fx[MaxPlayers];
    public readonly Fx[] Y = new Fx[MaxPlayers];
    public readonly sbyte[] Dx = new sbyte[MaxPlayers];
    public readonly sbyte[] Dy = new sbyte[MaxPlayers];

    public void WriteState(CanonSink s)
    {
        for (int i = 0; i < MaxPlayers; i++)
        {
            s.WriteBool(Active[i]);
            s.WriteFx(X[i]); s.WriteFx(Y[i]); s.WriteI8(Dx[i]); s.WriteI8(Dy[i]);
        }
    }
}

public readonly struct WorldHash : IEquatable<WorldHash>
{
    public readonly ulong Full, Tiles, Entities, Avatars, Belts, Rng, Meta;

    public WorldHash(ulong full, ulong tiles, ulong entities, ulong avatars, ulong belts, ulong rng, ulong meta)
    {
        Full = full; Tiles = tiles; Entities = entities; Avatars = avatars; Belts = belts; Rng = rng; Meta = meta;
    }

    /// <summary>Name of the first sub-hash that differs, or null if all match. Used by desync diagnostics.</summary>
    public string? FirstDifference(WorldHash o)
    {
        if (Tiles != o.Tiles) return "tiles";
        if (Entities != o.Entities) return "entities";
        if (Avatars != o.Avatars) return "avatars";
        if (Belts != o.Belts) return "belts";
        if (Rng != o.Rng) return "rng";
        if (Meta != o.Meta) return "meta";
        return null;
    }

    public bool Equals(WorldHash o) => Full == o.Full && Tiles == o.Tiles && Entities == o.Entities && Avatars == o.Avatars && Belts == o.Belts && Rng == o.Rng && Meta == o.Meta;
    public override bool Equals(object? obj) => obj is WorldHash h && Equals(h);
    public override int GetHashCode() => (int)Full;
    public override string ToString() => Full.ToString("X16");
}

/// <summary>
/// The whole simulation. The only way state changes is <see cref="Step"/>: one call is one tick.
/// No clocks, no IO, no floats. Everything here must produce identical results on every machine.
/// </summary>
public sealed partial class World
{
    public const int ChunkSize = 32;
    public const int ChunkTiles = ChunkSize * ChunkSize;
    public const byte ServerPlayer = 255;
    public const int FormatVersion = 1;

    /// <summary>Avatar speed: 4.5 tiles per second at 60 ticks per second = 0.075 tiles per tick (4915 / 65536).</summary>
    public static readonly Fx AvatarSpeed = Fx.FromRaw(4915);

    public readonly int ChunksX, ChunksY, Width, Height;
    public readonly ulong Seed;
    public uint Tick { get; private set; }
    public uint DroppedCommands { get; private set; }
    public uint AppliedCommands { get; private set; }

    public readonly EntityPool Entities = new();
    public readonly Avatars Avatars = new();

    private readonly BuildingDef[] _defs;
    private readonly int[] _occ;           // chunk-major, 0 = empty, otherwise entity index + 1
    private readonly uint[] _lastSeq = new uint[Avatars.MaxPlayers + 1]; // last accepted seq; slot MaxPlayers is the server
    private readonly Pcg32[] _rng = new Pcg32[(int)SystemId.Count];
    private Command[] _scratch = new Command[64];
    private readonly Fnv1a64Sink _hash = new();

    public World(int chunksX, int chunksY, ulong seed, BuildingDef[] defs, RecipeDef[]? recipes = null)
    {
        if (chunksX <= 0 || chunksY <= 0) throw new ArgumentException("World needs at least one chunk");
        ChunksX = chunksX; ChunksY = chunksY; Width = chunksX * ChunkSize; Height = chunksY * ChunkSize;
        Seed = seed;
        _defs = defs;
        _recipes = recipes ?? Array.Empty<RecipeDef>();
        _occ = new int[chunksX * chunksY * ChunkTiles];
        for (int i = 0; i < _rng.Length; i++) _rng[i] = Pcg32.ForSystem(seed, i);
        InitBelts();
    }

    public ref Pcg32 Rng(SystemId id) => ref _rng[(int)id];

    public bool TryGetDef(int typeId, out BuildingDef def)
    {
        if ((uint)typeId < (uint)_defs.Length && _defs[typeId].Id == typeId && typeId != 0) { def = _defs[typeId]; return true; }
        def = default;
        return false;
    }

    // ---- tiles -------------------------------------------------------------------------------------------

    private int TileIndex(int x, int y)
    {
        int cx = x / ChunkSize, cy = y / ChunkSize;
        return (cy * ChunksX + cx) * ChunkTiles + (y % ChunkSize) * ChunkSize + (x % ChunkSize);
    }

    public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

    /// <summary>Entity index at a tile, or -1.</summary>
    public int EntityAt(int x, int y) => InBounds(x, y) ? _occ[TileIndex(x, y)] - 1 : -1;

    /// <summary>Footprint size after rotation: quarter turns 1 and 3 swap width and height.</summary>
    public static void Footprint(in BuildingDef d, int rot, out int w, out int h)
    {
        if ((rot & 1) == 0) { w = d.Width; h = d.Height; } else { w = d.Height; h = d.Width; }
    }

    private bool FootprintFree(int x, int y, int w, int h, int ignoreEntity)
    {
        if (x < 0 || y < 0 || x + w > Width || y + h > Height) return false;
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                int occ = _occ[TileIndex(x + i, y + j)];
                if (occ != 0 && occ - 1 != ignoreEntity) return false;
            }
        return true;
    }

    private void SetFootprint(int x, int y, int w, int h, int value)
    {
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++) _occ[TileIndex(x + i, y + j)] = value;
    }

    // ---- the tick ----------------------------------------------------------------------------------------

    /// <summary>
    /// Advance one tick. Order is fixed: sort commands (player, seq), validate and apply each, run systems, bump the tick.
    /// Invalid commands are dropped and counted, never thrown.
    /// </summary>
    public void Step(ReadOnlySpan<Command> commands)
    {
        int n = commands.Length;
        if (n > _scratch.Length) _scratch = new Command[Math2.NextPow2(n)];
        commands.CopyTo(_scratch);
        if (n > 1) Array.Sort(_scratch, 0, n, CommandOrder.Instance);

        for (int i = 0; i < n; i++)
        {
            if (TryApply(in _scratch[i])) AppliedCommands++; else DroppedCommands++;
        }

        RunAvatars();
        RunSources();
        RunMachines();
        RunBelts();   // sinks consume inside the belt hand-off, so there is no separate sink pass
        Tick++;
    }

    private bool TryApply(in Command c)
    {
        if (c.Tick != Tick) return false;

        bool fromServer = c.Player == ServerPlayer;
        int seqSlot;
        if (fromServer) seqSlot = Avatars.MaxPlayers;
        else if (c.Player < Avatars.MaxPlayers) seqSlot = c.Player;
        else return false;

        if (c.Seq <= _lastSeq[seqSlot]) return false; // duplicate or out of order
        _lastSeq[seqSlot] = c.Seq;                      // consumed even if validation fails below

        if (c.Type == CommandType.PlayerJoin || c.Type == CommandType.PlayerLeave)
        {
            if (!fromServer || (uint)c.P0 >= Avatars.MaxPlayers) return false;
            int slot = c.P0;
            if (c.Type == CommandType.PlayerJoin)
            {
                if (Avatars.Active[slot]) return false;
                Avatars.Active[slot] = true;
                Avatars.X[slot] = Fx.FromInt(Width / 2);
                Avatars.Y[slot] = Fx.FromInt(Height / 2);
                Avatars.Dx[slot] = 0; Avatars.Dy[slot] = 0;
            }
            else
            {
                if (!Avatars.Active[slot]) return false;
                Avatars.Active[slot] = false; Avatars.Dx[slot] = 0; Avatars.Dy[slot] = 0;
            }
            return true;
        }

        if (fromServer || !Avatars.Active[c.Player]) return false; // players act only once joined

        switch (c.Type)
        {
            case CommandType.PlaceBuilding: return DoPlace(c);
            case CommandType.RemoveBuilding: return DoRemove(c);
            case CommandType.RotateBuilding: return DoRotate(c);
            case CommandType.MoveAvatar:
                Avatars.Dx[c.Player] = (sbyte)Clamp1(c.P0);
                Avatars.Dy[c.Player] = (sbyte)Clamp1(c.P1);
                return true;
            case CommandType.ConfigureMachine: return DoConfigure(c);
            default: return false;
        }
    }

    private static int Clamp1(int v) => v < -1 ? -1 : (v > 1 ? 1 : v);

    /// <summary>Would a PlaceBuilding command with these values be accepted right now? Used by DoPlace and by ghost previews.</summary>
    public bool CanPlace(int typeId, int x, int y, int rot)
    {
        if (!TryGetDef(typeId, out var def)) return false;
        if ((uint)rot > 3) return false;
        if (!def.Rotatable && rot != 0) return false;
        Footprint(def, rot, out int w, out int h);
        return FootprintFree(x, y, w, h, -1);
    }

    private bool DoPlace(in Command c)
    {
        if (!CanPlace(c.P0, c.P1, c.P2, c.P3)) return false;
        TryGetDef(c.P0, out var def);
        int rot = c.P3;
        Footprint(def, rot, out int w, out int h);
        var id = Entities.Create(def.Id, c.P1, c.P2, (byte)rot);
        SetFootprint(c.P1, c.P2, w, h, id.Index + 1);
        if (def.Kind == BuildingKind.Processor) Entities.SetB(id.Index, def.Param & 0xFFFF); // default recipe
        return true;
    }

    private bool DoRemove(in Command c)
    {
        var id = new EntityId(c.P0, c.P1);
        if (!Entities.IsValid(id)) return false;
        TryGetDef(Entities.TypeOf(id.Index), out var def);
        Footprint(def, Entities.RotOf(id.Index), out int w, out int h);
        ClearSlots(Entities.XOf(id.Index), Entities.YOf(id.Index), w, h, -1, -1, 0, 0);
        SetFootprint(Entities.XOf(id.Index), Entities.YOf(id.Index), w, h, 0);
        Entities.Destroy(id);
        return true;
    }

    private bool DoRotate(in Command c)
    {
        var id = new EntityId(c.P0, c.P1);
        if (!Entities.IsValid(id)) return false;
        int rot = c.P2;
        if ((uint)rot > 3) return false;
        TryGetDef(Entities.TypeOf(id.Index), out var def);
        if (!def.Rotatable) return false;
        int x = Entities.XOf(id.Index), y = Entities.YOf(id.Index);
        Footprint(def, Entities.RotOf(id.Index), out int ow, out int oh);
        Footprint(def, rot, out int nw, out int nh);
        SetFootprint(x, y, ow, oh, 0);
        if (!FootprintFree(x, y, nw, nh, -1))
        {
            SetFootprint(x, y, ow, oh, id.Index + 1); // put it back
            return false;
        }
        SetFootprint(x, y, nw, nh, id.Index + 1);
        ClearSlots(x, y, ow, oh, x, y, nw, nh); // items on tiles the building no longer covers are lost
        Entities.SetRot(id.Index, (byte)rot);
        return true;
    }

    private void RunAvatars()
    {
        var maxX = Fx.FromInt(Width) - Fx.FromRaw(1);
        var maxY = Fx.FromInt(Height) - Fx.FromRaw(1);
        for (int p = 0; p < Avatars.MaxPlayers; p++)
        {
            if (!Avatars.Active[p]) continue;
            var nx = Avatars.X[p] + Fx.FromRaw(AvatarSpeed.Raw * Avatars.Dx[p]);
            var ny = Avatars.Y[p] + Fx.FromRaw(AvatarSpeed.Raw * Avatars.Dy[p]);
            Avatars.X[p] = Fx.Clamp(nx, Fx.Zero, maxX);
            Avatars.Y[p] = Fx.Clamp(ny, Fx.Zero, maxY);
        }
    }

    // ---- state hash --------------------------------------------------------------------------------------

    /// <summary>
    /// Hash of the complete state, plus one sub-hash per area. Streams the canonical bytes; allocates nothing.
    /// If two machines disagree, comparing sub-hashes shows which area diverged first.
    /// </summary>
    public WorldHash ComputeHash()
    {
        _hash.Reset(); WriteTiles(_hash); ulong tiles = _hash.Hash;
        _hash.Reset(); Entities.WriteState(_hash); ulong entities = _hash.Hash;
        _hash.Reset(); Avatars.WriteState(_hash); ulong avatars = _hash.Hash;
        _hash.Reset(); WriteBelts(_hash); ulong belts = _hash.Hash;
        _hash.Reset(); WriteRng(_hash); ulong rng = _hash.Hash;
        _hash.Reset(); WriteMeta(_hash); ulong meta = _hash.Hash;

        _hash.Reset();
        _hash.WriteU64(tiles); _hash.WriteU64(entities); _hash.WriteU64(avatars); _hash.WriteU64(belts); _hash.WriteU64(rng); _hash.WriteU64(meta);
        return new WorldHash(_hash.Hash, tiles, entities, avatars, belts, rng, meta);
    }

    private void WriteTiles(CanonSink s)
    {
        for (int i = 0; i < _occ.Length; i++) s.WriteI32(_occ[i]);
    }

    private void WriteRng(CanonSink s)
    {
        for (int i = 0; i < _rng.Length; i++) { s.WriteU64(_rng[i].State); s.WriteU64(_rng[i].Inc); }
    }

    private void WriteMeta(CanonSink s)
    {
        s.WriteI32(FormatVersion); s.WriteU32(Tick); s.WriteU64(Seed);
        s.WriteI32(ChunksX); s.WriteI32(ChunksY);
        for (int i = 0; i < _lastSeq.Length; i++) s.WriteU32(_lastSeq[i]);
        s.WriteU32(AppliedCommands); s.WriteU32(DroppedCommands); s.WriteU32(TotalEmitted);
    }
}

internal static class Math2
{
    public static int NextPow2(int v)
    {
        int p = 1;
        while (p < v) p <<= 1;
        return p;
    }
}
