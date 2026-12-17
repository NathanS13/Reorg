using System;
using System.IO;

namespace Reorg.Sim;

/// <summary>Struct-of-arrays entity storage. Lowest free index is always reused first, so ids come out identical on every client.</summary>
public sealed class EntityPool
{
    private int[] _gen;
    private bool[] _alive;
    private ushort[] _type;
    private int[] _x, _y;
    private byte[] _rot;
    private byte[] _owner;    // player slot that placed the entity, or NoOwner
    private int[] _a, _b, _c; // per-entity state words: source cooldown / splitter toggle / sink count, a second word, and a third (processors with more than one input)
    private int _highWater;   // indices >= this were never used
    private int _hint;        // every index below this is alive
    public int AliveCount { get; private set; }
    public const byte NoOwner = 255;

    public EntityPool(int capacity = 64)
    {
        _gen = new int[capacity]; _alive = new bool[capacity]; _type = new ushort[capacity];
        _x = new int[capacity]; _y = new int[capacity]; _rot = new byte[capacity]; _owner = new byte[capacity];
        _a = new int[capacity]; _b = new int[capacity]; _c = new int[capacity];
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
    public byte OwnerOf(int index) => _owner[index];
    public void SetRot(int index, byte rot) => _rot[index] = rot;
    public int GetA(int index) => _a[index];
    public void SetA(int index, int v) => _a[index] = v;
    public int GetB(int index) => _b[index];
    public void SetB(int index, int v) => _b[index] = v;
    public int GetC(int index) => _c[index];
    public void SetC(int index, int v) => _c[index] = v;

    public EntityId Create(ushort type, int x, int y, byte rot, byte owner = NoOwner)
    {
        int i = _hint;
        while (i < _highWater && _alive[i]) i++;
        if (i == _highWater)
        {
            if (i == _gen.Length) Grow();
            _gen[i] = 1; // fresh slot
            _highWater++;
        }
        _alive[i] = true; _type[i] = type; _x[i] = x; _y[i] = y; _rot[i] = rot; _owner[i] = owner; _a[i] = 0; _b[i] = 0; _c[i] = 0;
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

    /// <summary>Upper bound on pool size accepted when loading, so corrupt data cannot demand gigabytes.</summary>
    public const int MaxEntities = 4_000_000;

    /// <summary>Replace the whole pool with state written by <see cref="WriteState"/>.</summary>
    public void ReadState(CanonReader s)
    {
        int hw = s.ReadI32();
        if (hw < 0 || hw > MaxEntities) throw new InvalidDataException("entity count out of range: " + hw);
        int cap = Math2.NextPow2(hw < 64 ? 64 : hw);
        _gen = new int[cap]; _alive = new bool[cap]; _type = new ushort[cap];
        _x = new int[cap]; _y = new int[cap]; _rot = new byte[cap]; _owner = new byte[cap];
        _a = new int[cap]; _b = new int[cap]; _c = new int[cap];
        _highWater = hw;
        AliveCount = 0;
        for (int i = 0; i < hw; i++)
        {
            _gen[i] = s.ReadI32();
            _alive[i] = s.ReadBool();
            if (!_alive[i]) continue;
            _type[i] = s.ReadU16(); _x[i] = s.ReadI32(); _y[i] = s.ReadI32(); _rot[i] = s.ReadU8(); _owner[i] = s.ReadU8(); _a[i] = s.ReadI32(); _b[i] = s.ReadI32(); _c[i] = s.ReadI32();
            if (_owner[i] >= Avatars.MaxPlayers && _owner[i] != NoOwner) throw new InvalidDataException("entity owner out of range");
            AliveCount++;
        }
        _hint = 0; // every index below the hint must be alive; 0 is always true, Create scans up from there
    }

    private void Grow()
    {
        int n = _gen.Length * 2;
        Array.Resize(ref _gen, n); Array.Resize(ref _alive, n); Array.Resize(ref _type, n);
        Array.Resize(ref _x, n); Array.Resize(ref _y, n); Array.Resize(ref _rot, n); Array.Resize(ref _owner, n); Array.Resize(ref _a, n); Array.Resize(ref _b, n); Array.Resize(ref _c, n);
    }

    public void WriteState(CanonSink s)
    {
        s.WriteI32(_highWater);
        for (int i = 0; i < _highWater; i++)
        {
            s.WriteI32(_gen[i]);
            s.WriteBool(_alive[i]);
            if (_alive[i]) { s.WriteU16(_type[i]); s.WriteI32(_x[i]); s.WriteI32(_y[i]); s.WriteU8(_rot[i]); s.WriteU8(_owner[i]); s.WriteI32(_a[i]); s.WriteI32(_b[i]); s.WriteI32(_c[i]); }
        }
    }
}
