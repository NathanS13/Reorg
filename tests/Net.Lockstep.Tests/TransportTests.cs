using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Syndicate.Net;
using Xunit;

namespace Syndicate.Net.Tests;

public class MemoryTransportTests
{
    [Fact]
    public void Messages_arrive_in_order_and_are_copied()
    {
        MemoryConnection.CreatePair(out var a, out var b);
        var buffer = new byte[] { 7 };
        a.Send(buffer);
        buffer[0] = 9; // changing the sender's array afterwards must not change what was sent
        a.Send(new byte[] { 8 });

        Assert.True(b.TryReceive(out var first));
        Assert.Equal(7, first[0]);
        Assert.True(b.TryReceive(out var second));
        Assert.Equal(8, second[0]);
        Assert.False(b.TryReceive(out _));
    }

    [Fact]
    public void Latency_and_jitter_delay_messages_but_never_reorder_them()
    {
        long now = 0;
        MemoryConnection.CreatePair(out var a, out var b, () => now, latency: 3, jitter: 2, seed: 9);
        var sentAt = new long[50];
        var arrivedAt = new long[50];
        int got = 0;
        for (int step = 0; step < 80; step++)
        {
            now++;
            if (step < 50) { sentAt[step] = now; a.Send(BitConverter.GetBytes(step)); }
            b.Pump();
            while (b.TryReceive(out var m))
            {
                int id = BitConverter.ToInt32(m, 0);
                Assert.Equal(got, id);
                arrivedAt[id] = now;
                got++;
            }
        }
        Assert.Equal(50, got);
        for (int i = 0; i < 50; i++) Assert.InRange(arrivedAt[i] - sentAt[i], 3L, 5L);
    }

    [Fact]
    public void Messages_still_in_flight_are_delivered_before_a_close_is_seen()
    {
        long now = 0;
        MemoryConnection.CreatePair(out var a, out var b, () => now, latency: 5);
        a.Send(new byte[] { 1 });
        a.Send(new byte[] { 2 });
        a.Dispose();

        Assert.True(b.IsOpen); // two unread messages are still waiting
        Assert.True(b.TryReceive(out var m1));
        Assert.Equal(1, m1[0]);
        Assert.True(b.TryReceive(out var m2));
        Assert.Equal(2, m2[0]);
        Assert.False(b.IsOpen);
        Assert.False(a.IsOpen);
    }

    [Fact]
    public void Sending_on_a_closed_connection_does_nothing()
    {
        MemoryConnection.CreatePair(out var a, out var b);
        a.Dispose();
        b.Send(new byte[] { 1 });
        Assert.False(a.TryReceive(out _));
    }

    [Fact]
    public void Listener_hands_out_each_new_connection_once()
    {
        var listener = new MemoryListener();
        Assert.Null(listener.Accept());
        var client = listener.Connect();
        IConnection? server = listener.Accept();
        Assert.NotNull(server);
        Assert.Null(listener.Accept());

        client.Send(new byte[] { 5 });
        Assert.True(server!.TryReceive(out var m));
        Assert.Equal(5, m[0]);
    }
}

public class TcpTransportTests
{
    private static bool WaitFor(Func<bool> condition, int timeoutMs = 10000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > timeoutMs) return false;
            Thread.Sleep(1);
        }
        return true;
    }

    private static IConnection AcceptOne(TcpListenerTransport listener)
    {
        IConnection? accepted = null;
        if (!WaitFor(() => (accepted = listener.Accept()) != null)) throw new TimeoutException("nobody connected");
        return accepted!;
    }

    private static byte[] ReceiveOne(IConnection connection)
    {
        byte[]? got = null;
        if (!WaitFor(() => connection.TryReceive(out got))) throw new TimeoutException("nothing arrived");
        return got!;
    }

    [Fact]
    public void Messages_cross_a_real_socket_in_both_directions_and_keep_their_boundaries()
    {
        using var listener = new TcpListenerTransport(0, loopbackOnly: true);
        using var client = TcpConnection.Connect("127.0.0.1", listener.Port);
        using var server = AcceptOne(listener);

        client.Send(new byte[] { 1, 2, 3 });
        client.Send(Array.Empty<byte>());
        client.Send(new byte[] { 4 });
        Assert.Equal(new byte[] { 1, 2, 3 }, ReceiveOne(server));
        Assert.Empty(ReceiveOne(server));
        Assert.Equal(new byte[] { 4 }, ReceiveOne(server));

        var big = new byte[1_000_000];
        for (int i = 0; i < big.Length; i++) big[i] = (byte)(i * 31 + 7);
        server.Send(big);
        Assert.Equal(big, ReceiveOne(client));
    }

    [Fact]
    public void Closing_one_end_is_noticed_by_the_other()
    {
        using var listener = new TcpListenerTransport(0, loopbackOnly: true);
        using var client = TcpConnection.Connect("127.0.0.1", listener.Port);
        using var server = AcceptOne(listener);
        client.Send(new byte[] { 1 });
        client.Dispose();

        Assert.Equal(new byte[] { 1 }, ReceiveOne(server)); // what was sent before the close is still delivered
        Assert.True(WaitFor(() => !server.IsOpen));
    }

    [Fact]
    public void A_frame_header_claiming_an_absurd_size_drops_the_connection()
    {
        using var listener = new TcpListenerTransport(0, loopbackOnly: true);
        using var raw = new TcpClient();
        raw.Connect(IPAddress.Loopback, listener.Port);
        using var server = AcceptOne(listener);

        raw.GetStream().Write(new byte[] { 0xFF, 0xFF, 0xFF, 0x7F }, 0, 4);
        Assert.True(WaitFor(() => !server.IsOpen));
    }

    [Fact]
    public void Connecting_to_a_closed_port_fails_cleanly()
    {
        int port;
        using (var temp = new TcpListenerTransport(0, loopbackOnly: true)) port = temp.Port;
        Assert.Throws<IOException>(() => TcpConnection.Connect("127.0.0.1", port, 2000));
    }
}
