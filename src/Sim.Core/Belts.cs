using System;

namespace Reorg.Sim;

/// <summary>
/// Slot-based belts, sources and sinks (M0 spec section 6).
/// Every belt tile has 2 lanes of 4 slots. Slot 3 is the front. All belts advance on a shared step every
/// <see cref="BeltStepTicks"/> ticks: an item moves one slot forward if the slot ahead is empty. Items keep their lane
/// through turns and side entries. Direction codes: 0 = +x, 1 = +y, 2 = -x, 3 = -y.
/// </summary>
public sealed partial class World
{
    public const int BeltStepTicks = 8;
    public const int Lanes = 2;
    public const int SlotsPerLane = 4;
    private const int SlotsPerTile = Lanes * SlotsPerLane;

    private static readonly int[] DirX = { 1, 0, -1, 0 };
    private static readonly int[] DirY = { 0, 1, 0, -1 };

    private int[] _slots = Array.Empty<int>();   // tile-major, then lane, then slot; 0 = empty. Part of the hashed state.
    private uint[] _enter = Array.Empty<uint>(); // per tile and lane: stamp of the last item that entered slot 0. Not state.
    private bool[] _moved = Array.Empty<bool>();  // per slot: the item there arrived on the latest belt step. Render hint only, not state.
    private bool _stepping;

    /// <summary>Items ever put on a belt by a source. Hashed, so a missing or extra item shows up as a desync.</summary>
    public uint TotalEmitted { get; private set; }

    private void InitBelts()
    {
        int tiles = ChunksX * ChunksY * ChunkTiles;
        _slots = new int[tiles * SlotsPerTile];
        _enter = new uint[tiles * Lanes];
        _moved = new bool[tiles * SlotsPerTile];
    }

    /// <summary>Items currently in belt slots anywhere in the world.</summary>
    public int CountItems()
    {
        int n = 0;
        for (int i = 0; i < _slots.Length; i++) if (_slots[i] != 0) n++;
        return n;
    }

    /// <summary>Items on one tile (both lanes).</summary>
    public int TileItemCount(int x, int y)
    {
        if (!InBounds(x, y)) return 0;
        int b = TileIndex(x, y) * SlotsPerTile, n = 0;
        for (int i = 0; i < SlotsPerTile; i++) if (_slots[b + i] != 0) n++;
        return n;
    }

    /// <summary>Item in a slot (0 = empty). Used by renderers and tests. lane 0..1, slot 0..3 (3 is the front).</summary>
    public int ItemAt(int x, int y, int lane, int slot) => InBounds(x, y) ? _slots[TileIndex(x, y) * SlotsPerTile + lane * SlotsPerLane + slot] : 0;

    /// <summary>True if the item in this slot arrived there on the most recent belt step (renderers slide it in). Not part of the state hash.</summary>
    public bool ItemMoved(int x, int y, int lane, int slot) => InBounds(x, y) && _moved[TileIndex(x, y) * SlotsPerTile + lane * SlotsPerLane + slot];

    /// <summary>Ticks since the last belt step, 0 to BeltStepTicks - 1, valid after Step. Renderers use it to interpolate.</summary>
    public int TicksSinceBeltStep => (int)((Tick + BeltStepTicks - 1) % BeltStepTicks);

    private void WriteBelts(CanonSink s)
    {
        for (int i = 0; i < _slots.Length; i++) s.WriteI32(_slots[i]);
    }

    /// <summary>Empty the slots of every tile in the old rectangle that is not inside the new rectangle (pass nw = nh = 0 for none).</summary>
    private void ClearSlots(int ox, int oy, int ow, int oh, int nx, int ny, int nw, int nh)
    {
        for (int j = 0; j < oh; j++)
            for (int i = 0; i < ow; i++)
            {
                int x = ox + i, y = oy + j;
                bool inside = nw > 0 && x >= nx && x < nx + nw && y >= ny && y < ny + nh;
                if (inside) continue;
                int b = TileIndex(x, y) * SlotsPerTile;
                for (int k = 0; k < SlotsPerTile; k++) _slots[b + k] = 0;
            }
    }

    // ---- sources -----------------------------------------------------------------------------------------

    private void RunSources()
    {
        uint stamp = Tick + 1;
        for (int e = 0; e < Entities.HighWater; e++)
        {
            if (!Entities.IsAlive(e)) continue;
            TryGetDef(Entities.TypeOf(e), out var def);
            if (def.Kind != BuildingKind.Source) continue;

            int a = Entities.GetA(e) + 1;
            Entities.SetA(e, a);
            if (a < def.Param) continue;

            int dir = Entities.RotOf(e);
            int nx = Entities.XOf(e) + DirX[dir], ny = Entities.YOf(e) + DirY[dir];
            int lane = Entities.GetB(e) & 1;
            if (!Deliver(nx, ny, dir, lane, Item.Raw, stamp, false))
            {
                lane ^= 1;
                if (!Deliver(nx, ny, dir, lane, Item.Raw, stamp, false)) continue; // blocked: keep trying every tick, keep the work
            }
            int variant = (int)_rng[(int)SystemId.Sources].NextBounded(4);
            Deliver(nx, ny, dir, lane, Item.Raw | (variant << 8), stamp, true);
            Entities.SetA(e, 0);
            Entities.SetB(e, (lane ^ 1)); // next emission prefers the other lane
            TotalEmitted++;
        }
    }

    // ---- belts -------------------------------------------------------------------------------------------

    private void RunBelts()
    {
        if (Tick % BeltStepTicks != 0) return;
        uint stamp = Tick + 1;
        Array.Clear(_moved, 0, _moved.Length);
        _stepping = true;
        for (int e = 0; e < Entities.HighWater; e++)
        {
            if (!Entities.IsAlive(e)) continue;
            TryGetDef(Entities.TypeOf(e), out var def);
            if (def.Kind != BuildingKind.Belt && def.Kind != BuildingKind.Splitter) continue;

            int x = Entities.XOf(e), y = Entities.YOf(e), dir = Entities.RotOf(e);
            if (def.Kind == BuildingKind.Belt)
            {
                StepTile(e, x, y, dir, false, 0, 0, stamp);
            }
            else
            {
                Footprint(def, dir, out int w, out int h);
                int ox = x + w - 1, oy = y + h - 1; // the second tile
                StepTile(e, x, y, dir, true, ox, oy, stamp);
                StepTile(e, ox, oy, dir, true, x, y, stamp);
            }
        }
        _stepping = false;
    }

    private void StepTile(int entity, int tx, int ty, int dir, bool splitter, int otherX, int otherY, uint stamp)
    {
        int tile = TileIndex(tx, ty);
        for (int lane = 0; lane < Lanes; lane++)
        {
            int b = tile * SlotsPerTile + lane * SlotsPerLane;

            // Front slot: hand the item to whatever is ahead.
            int front = _slots[b + SlotsPerLane - 1];
            if (front != 0)
            {
                bool moved;
                if (!splitter)
                {
                    moved = Deliver(tx + DirX[dir], ty + DirY[dir], dir, lane, front, stamp, true);
                }
                else
                {
                    // Alternate outputs using the toggle bit; if the preferred output is blocked use the other one.
                    int toggle = Entities.GetA(entity) & 1;
                    int ax = toggle == 0 ? tx : otherX, ay = toggle == 0 ? ty : otherY;
                    int bx = toggle == 0 ? otherX : tx, by = toggle == 0 ? otherY : ty;
                    moved = Deliver(ax + DirX[dir], ay + DirY[dir], dir, lane, front, stamp, true)
                         || Deliver(bx + DirX[dir], by + DirY[dir], dir, lane, front, stamp, true);
                    if (moved) Entities.SetA(entity, toggle ^ 1);
                }
                if (moved) _slots[b + SlotsPerLane - 1] = 0;
            }

            // Compact the rest, front to back, so a queue closes up in one pass.
            for (int s = SlotsPerLane - 2; s >= 0; s--)
            {
                int item = _slots[b + s];
                if (item == 0 || _slots[b + s + 1] != 0) continue;
                if (s == 0 && _enter[tile * Lanes + lane] == stamp) continue; // arrived this step, moves next step
                _slots[b + s + 1] = item;
                _slots[b + s] = 0;
                _moved[b + s + 1] = true;
            }
        }
    }

    /// <summary>
    /// Try to put an item onto the tile (nx, ny), travelling in direction dir, on the given lane.
    /// With commit = false it only reports whether the item would be accepted.
    /// </summary>
    private bool Deliver(int nx, int ny, int dir, int lane, int item, uint stamp, bool commit)
    {
        int e = EntityAt(nx, ny);
        if (e < 0) return false;
        TryGetDef(Entities.TypeOf(e), out var def);

        switch (def.Kind)
        {
            case BuildingKind.Belt:
            {
                int theirs = Entities.RotOf(e);
                if (theirs == ((dir + 2) & 3)) return false;       // head-on: facing us
                return Enter(nx, ny, lane, item, stamp, commit);
            }
            case BuildingKind.Splitter:
            {
                if (Entities.RotOf(e) != dir) return false;         // splitters accept from behind only
                return Enter(nx, ny, lane, item, stamp, commit);
            }
            case BuildingKind.Sink:
            {
                if (commit)
                {
                    Entities.SetA(e, Entities.GetA(e) + 1);                              // items taken
                    Entities.SetB(e, Entities.GetB(e) + Item.GradeOf(item));             // sum of their grades
                }
                return true;
            }
            case BuildingKind.Processor:
            {
                if (!TryGetRecipe(Entities.GetB(e) & 0xFFFF, out var recipe)) return false;
                if (Item.TypeOf(item) != recipe.InputItem) return false;
                int a = Entities.GetA(e);
                int inn = a & 0xFF;
                if (inn >= MachineBuffer) return false;
                if (commit)
                {
                    Entities.SetA(e, (a & ~0xFF) | (inn + 1));
                    Entities.SetB(e, Entities.GetB(e) + (Item.GradeOf(item) << InQualityShift)); // the buffer's grade sum rides in B
                }
                return true;
            }
            default:
                return false;
        }
    }

    /// <summary>
    /// Put one item onto the building at (x, y) as if it arrived travelling in direction dir. False when it is not taken.
    /// For tests and tools; the game itself only creates items in sources and machines.
    /// </summary>
    internal bool PutItem(int x, int y, int dir, int lane, int item) => Deliver(x, y, dir, lane, item, Tick + 1, true);

    private bool Enter(int x, int y, int lane, int item, uint stamp, bool commit)
    {
        int tile = TileIndex(x, y);
        int idx = tile * SlotsPerTile + lane * SlotsPerLane; // slot 0 of the lane
        if (_slots[idx] != 0) return false;
        if (commit)
        {
            _slots[idx] = item;
            _enter[tile * Lanes + lane] = stamp;
            if (_stepping) _moved[idx] = true;
        }
        return true;
    }
}
