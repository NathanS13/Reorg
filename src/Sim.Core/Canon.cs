using System;
using System.IO;

namespace Syndicate.Sim;

/// <summary>
/// Canonical binary output: explicit little-endian, no padding. Saves, snapshots, network packets and
/// state hashes all go through this one shape, so "what is hashed" and "what is saved" cannot drift apart.
/// </summary>
public abstract class CanonSink
{
    public abstract void WriteByte(byte b);

    public void WriteU8(byte v) => WriteByte(v);
    public void WriteI8(sbyte v) => WriteByte(unchecked((byte)v));
    public void WriteBool(bool v) => WriteByte(v ? (byte)1 : (byte)0);

    public void WriteU16(ushort v)
    {
        WriteByte((byte)v);
        WriteByte((byte)(v >> 8));
    }

    public void WriteU32(uint v)
    {
        WriteByte((byte)v);
        WriteByte((byte)(v >> 8));
        WriteByte((byte)(v >> 16));
        WriteByte((byte)(v >> 24));
    }

    public void WriteI32(int v) => WriteU32(unchecked((uint)v));

    public void WriteU64(ulong v)
    {
        WriteU32((uint)v);
        WriteU32((uint)(v >> 32));
    }

    public void WriteI64(long v) => WriteU64(unchecked((ulong)v));
    public void WriteFx(Fx v) => WriteI32(v.Raw);

    public void WriteBytes(ReadOnlySpan<byte> data)
    {
        for (int i = 0; i < data.Length; i++) WriteByte(data[i]);
    }
}

/// <summary>Growable in-memory sink. Used for saves, snapshots and tests.</summary>
public sealed class ByteSink : CanonSink
{
    private byte[] _buf;
    public int Length { get; private set; }

    public ByteSink(int capacity = 256) { _buf = new byte[capacity < 16 ? 16 : capacity]; }

    public override void WriteByte(byte b)
    {
        if (Length == _buf.Length) Array.Resize(ref _buf, _buf.Length * 2);
        _buf[Length++] = b;
    }

    public ReadOnlySpan<byte> AsSpan() => new(_buf, 0, Length);
    public byte[] ToArray() { var r = new byte[Length]; Array.Copy(_buf, r, Length); return r; }
    public void Clear() => Length = 0;
}

/// <summary>Streaming FNV-1a 64-bit hash. Allocates nothing per byte.</summary>
public sealed class Fnv1a64Sink : CanonSink
{
    public const ulong Offset = 14695981039346656037UL;
    public const ulong Prime = 1099511628211UL;

    public ulong Hash { get; private set; } = Offset;

    public void Reset() => Hash = Offset;
    public override void WriteByte(byte b) => Hash = (Hash ^ b) * Prime;

    public static ulong Of(ReadOnlySpan<byte> data)
    {
        ulong h = Offset;
        for (int i = 0; i < data.Length; i++) h = (h ^ data[i]) * Prime;
        return h;
    }
}

/// <summary>
/// A read that ran past the end of the data: a truncated file or packet, as opposed to a corrupt one.
/// It is thrown as an <see cref="InvalidDataException"/> (that type is sealed, so it cannot be subclassed) carrying a marker;
/// <see cref="Is"/> tells a truncation apart from other invalid data.
/// </summary>
public static class EndOfData
{
    private const string Marker = "syndicate.end-of-data";

    public static InvalidDataException Create()
    {
        var e = new InvalidDataException("Unexpected end of canonical data");
        e.Data[Marker] = true;
        return e;
    }

    public static bool Is(Exception e) => e.Data.Contains(Marker);
}

/// <summary>Reads the canonical format. Reading past the end throws an <see cref="InvalidDataException"/> for which <see cref="EndOfData.Is"/> is true.</summary>
public sealed class CanonReader
{
    private readonly byte[] _data;
    private int _pos;
    private readonly int _end;

    public CanonReader(byte[] data) : this(data, 0, data.Length) { }

    public CanonReader(byte[] data, int offset, int length)
    {
        _data = data; _pos = offset; _end = offset + length;
    }

    public int Remaining => _end - _pos;
    public int Position => _pos;

    private void Need(int n)
    {
        if (n > _end - _pos) throw EndOfData.Create();
    }

    public byte ReadU8() { Need(1); return _data[_pos++]; }
    public sbyte ReadI8() => unchecked((sbyte)ReadU8());
    public bool ReadBool()
    {
        byte b = ReadU8();
        if (b > 1) throw new InvalidDataException("invalid boolean byte " + b); // strict, so a corrupted flag cannot hash the same as a valid one
        return b == 1;
    }

    public ushort ReadU16()
    {
        Need(2);
        ushort v = (ushort)(_data[_pos] | (_data[_pos + 1] << 8));
        _pos += 2;
        return v;
    }

    public uint ReadU32()
    {
        Need(4);
        uint v = (uint)(_data[_pos] | (_data[_pos + 1] << 8) | (_data[_pos + 2] << 16) | (_data[_pos + 3] << 24));
        _pos += 4;
        return v;
    }

    public int ReadI32() => unchecked((int)ReadU32());
    public ulong ReadU64() { ulong lo = ReadU32(); ulong hi = ReadU32(); return lo | (hi << 32); }
    public long ReadI64() => unchecked((long)ReadU64());
    public Fx ReadFx() => Fx.FromRaw(ReadI32());

    public byte[] ReadBytes(int count)
    {
        if (count < 0) throw new InvalidDataException("negative length");
        Need(count);
        var r = new byte[count];
        Array.Copy(_data, _pos, r, 0, count);
        _pos += count;
        return r;
    }
}
