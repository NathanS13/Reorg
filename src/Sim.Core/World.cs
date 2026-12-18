using System;

namespace Reorg.Sim;

/// <summary>
/// The whole simulation. The only way state changes is <see cref="Step"/>: one call is one tick.
/// No clocks, no IO, no floats. Everything here must produce identical results on every machine.
/// </summary>
public sealed partial class World
{
    public const int ChunkSize = 32;
    public const int ChunkTiles = ChunkSize * ChunkSize;
    public const byte ServerPlayer = 255;
    public const int FormatVersion = 7;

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

    public World(int chunksX, int chunksY, ulong seed, BuildingDef[] defs, RecipeDef[]? recipes = null, UnlockDef[]? unlocks = null)
    {
        if (chunksX <= 0 || chunksY <= 0) throw new ArgumentException("World needs at least one chunk");
        ChunksX = chunksX; ChunksY = chunksY; Width = chunksX * ChunkSize; Height = chunksY * ChunkSize;
        Seed = seed;
        _defs = defs;
        _unlockDefs = unlocks ?? Array.Empty<UnlockDef>();
        CheckUnlocks(defs, recipes);
        InitMarkets();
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
        if (x < 0 || y < 0 || x > Width - w || y > Height - h) return false; // written so huge coordinates cannot overflow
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
        RunSuppliers();    // ingredient suppliers sell items onto belts, like sources that cost money
        RunMachines();
        RunFarmMachines(); // harvesters and planters work the plots, harvesters put flowers on belts
        RunBelts();   // sinks consume inside the belt hand-off, so there is no separate sink pass
        RunFarm();    // plants grow on the hour
        RunMarket();  // demand recovers on the hour
        Tick++;
    }

    // Validates one command and applies it. Returns false (and changes nothing) when the command is invalid.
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
                if (c.P1 < 0) return false; // P1 = starting cash in cents
                Avatars.Active[slot] = true;
                GrantStartingCash(slot, c.P1);
                _lastSeq[slot] = 0; // a new occupant of the slot starts a fresh sequence; the server numbers commands per connection
                Avatars.X[slot] = Fx.FromInt(Width / 2);
                Avatars.Y[slot] = Fx.FromInt(Height / 2);
                Avatars.Dx[slot] = 0; Avatars.Dy[slot] = 0;
                Avatars.CarryItem[slot] = 0; Avatars.CarryCount[slot] = 0;
            }
            else
            {
                if (!Avatars.Active[slot]) return false;
                Avatars.Active[slot] = false; Avatars.Dx[slot] = 0; Avatars.Dy[slot] = 0;
                Avatars.CarryItem[slot] = 0; Avatars.CarryCount[slot] = 0; // whatever was in their hands is gone with them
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
            case CommandType.PlantSeed: return DoPlant(c);
            case CommandType.Harvest: return DoHarvest(c);
            case CommandType.Deposit: return DoDeposit(c);
            case CommandType.Unlock: return DoUnlock(c);
            case CommandType.Cheat: return DoCheat(c);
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

    /// <summary>Like <see cref="CanPlace(int,int,int,int)"/>, and the player must also own whatever unlock the building needs.</summary>
    public bool CanPlace(int player, int typeId, int x, int y, int rot)
        => CanPlace(typeId, x, y, rot) && TryGetDef(typeId, out var def) && IsUnlocked(player, def.Unlock);

    private bool DoPlace(in Command c)
    {
        if (!CanPlace(c.Player, c.P0, c.P1, c.P2, c.P3)) return false;
        TryGetDef(c.P0, out var def);
        if (!TryCharge(AccountOf(c.Player), def.Cost)) return false; // validated above, so a dropped command never costs money
        int rot = c.P3;
        Footprint(def, rot, out int w, out int h);
        var id = Entities.Create(def.Id, c.P1, c.P2, (byte)rot, c.Player);
        SetFootprint(c.P1, c.P2, w, h, id.Index + 1);
        if (def.Kind == BuildingKind.Processor) Entities.SetB(id.Index, def.Param & 0xFFFF); // default recipe
        if (def.Kind == BuildingKind.Plot) ResetPlot(id.Index);
        return true;
    }

    private bool DoRemove(in Command c)
    {
        var id = new EntityId(c.P0, c.P1);
        if (!Entities.IsValid(id)) return false;
        TryGetDef(Entities.TypeOf(id.Index), out var def);
        Footprint(def, Entities.RotOf(id.Index), out int w, out int h);
        RefundOwner(Entities.OwnerOf(id.Index), def.Cost);
        if (def.Kind == BuildingKind.Plot) ResetPlot(id.Index); // the plants go with the plot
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
        _hash.Reset(); Entities.WriteState(_hash); WriteFarm(_hash); ulong entities = _hash.Hash;
        _hash.Reset(); Avatars.WriteState(_hash); ulong avatars = _hash.Hash;
        _hash.Reset(); WriteBelts(_hash); ulong belts = _hash.Hash;
        _hash.Reset(); WriteEconomy(_hash); ulong economy = _hash.Hash;
        _hash.Reset(); WriteRng(_hash); ulong rng = _hash.Hash;
        _hash.Reset(); WriteMeta(_hash); ulong meta = _hash.Hash;

        _hash.Reset();
        _hash.WriteU64(tiles); _hash.WriteU64(entities); _hash.WriteU64(avatars); _hash.WriteU64(belts); _hash.WriteU64(economy); _hash.WriteU64(rng); _hash.WriteU64(meta);
        return new WorldHash(_hash.Hash, tiles, entities, avatars, belts, economy, rng, meta);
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
