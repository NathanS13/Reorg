using System;
using System.IO;
using System.IO.Compression;

namespace Syndicate.Net;

/// <summary>Snapshots travel deflate-compressed, in chunks small enough to interleave with tick batches on a slow link.</summary>
public static class SnapshotCodec
{
    public const int MaxUncompressedBytes = 256 * 1024 * 1024;

    public static byte[] Compress(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var z = new DeflateStream(ms, CompressionLevel.Fastest, leaveOpen: true))
            z.Write(raw, 0, raw.Length);
        return ms.ToArray();
    }

    public static byte[] Decompress(byte[] compressed)
    {
        using var input = new MemoryStream(compressed);
        using var z = new DeflateStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        var buf = new byte[64 * 1024];
        while (true)
        {
            int n = z.Read(buf, 0, buf.Length);
            if (n <= 0) break;
            if (output.Length + n > MaxUncompressedBytes) throw new InvalidDataException("snapshot too large");
            output.Write(buf, 0, n);
        }
        return output.ToArray();
    }

    public static SnapshotChunkMsg[] Split(uint tick, byte[] compressed)
    {
        int count = Math.Max(1, (compressed.Length + Protocol.SnapshotChunkBytes - 1) / Protocol.SnapshotChunkBytes);
        if (count > Protocol.MaxSnapshotChunks) throw new InvalidOperationException("snapshot too large to send");
        var chunks = new SnapshotChunkMsg[count];
        for (int i = 0; i < count; i++)
        {
            int start = i * Protocol.SnapshotChunkBytes;
            int len = Math.Min(Protocol.SnapshotChunkBytes, compressed.Length - start);
            var data = new byte[Math.Max(0, len)];
            if (len > 0) Array.Copy(compressed, start, data, 0, len);
            chunks[i] = new SnapshotChunkMsg { Tick = tick, Index = i, Count = count, Data = data };
        }
        return chunks;
    }
}
