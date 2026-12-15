using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace Syndicate.Net;

/// <summary>
/// TCP with TCP_NODELAY (M0 spec 7.1). Each message is framed as a 4-byte little-endian length followed by the payload.
/// A background thread reads frames into the receive queue; sends are synchronous with a short timeout, so a stuck peer is
/// dropped instead of freezing the host loop.
/// </summary>
public sealed class TcpConnection : QueueConnection
{
    public const int MaxMessageBytes = 4 * 1024 * 1024;
    private const int SendTimeoutMs = 3000;

    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly object _sendLock = new();
    private int _disposed;

    private TcpConnection(TcpClient client)
    {
        _client = client;
        _client.NoDelay = true;
        _client.SendTimeout = SendTimeoutMs;
        _stream = client.GetStream();
        var t = new Thread(ReadLoop) { IsBackground = true, Name = "tcp-read" };
        t.Start();
    }

    /// <summary>Connect to a server. Throws <see cref="IOException"/> on failure or timeout.</summary>
    public static TcpConnection Connect(string host, int port, int timeoutMs = 5000)
    {
        var client = new TcpClient { NoDelay = true };
        try
        {
            if (!client.ConnectAsync(host, port).Wait(timeoutMs))
                throw new IOException("could not connect to " + host + ":" + port + " within " + timeoutMs + " ms");
            return new TcpConnection(client);
        }
        catch (AggregateException e)
        {
            client.Dispose();
            throw new IOException("could not connect to " + host + ":" + port + ": " + (e.InnerException?.Message ?? e.Message), e);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    internal static TcpConnection FromAccepted(TcpClient client) => new TcpConnection(client);

    private void ReadLoop()
    {
        var lenBuf = new byte[4];
        try
        {
            while (true)
            {
                if (!ReadExactly(lenBuf, 4)) break;
                int len = lenBuf[0] | (lenBuf[1] << 8) | (lenBuf[2] << 16) | (lenBuf[3] << 24);
                if (len < 0 || len > MaxMessageBytes) break; // corrupt or hostile: drop the connection
                var payload = new byte[len];
                if (len > 0 && !ReadExactly(payload, len)) break;
                Enqueue(payload);
            }
        }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        catch (SocketException) { }
        finally { MarkClosed(); }
    }

    private bool ReadExactly(byte[] buffer, int count)
    {
        int got = 0;
        while (got < count)
        {
            int n = _stream.Read(buffer, got, count - got);
            if (n <= 0) return false;
            got += n;
        }
        return true;
    }

    public override void Send(byte[] message)
    {
        if (IsClosed || message.Length > MaxMessageBytes) return;
        try
        {
            lock (_sendLock)
            {
                var header = new byte[4]
                {
                    (byte)message.Length, (byte)(message.Length >> 8), (byte)(message.Length >> 16), (byte)(message.Length >> 24),
                };
                _stream.Write(header, 0, 4);
                _stream.Write(message, 0, message.Length);
            }
        }
        catch (IOException) { Close(); }
        catch (ObjectDisposedException) { Close(); }
        catch (SocketException) { Close(); }
    }

    private void Close()
    {
        MarkClosed();
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            try { _client.Close(); } catch (SocketException) { }
        }
    }

    public override void Dispose() => Close();
}

/// <summary>Listens on a TCP port. <see cref="Accept"/> returns immediately with null when nobody is waiting.</summary>
public sealed class TcpListenerTransport : IListener
{
    private readonly TcpListener _listener;

    public int Port { get; }

    /// <param name="port">Port to listen on; 0 picks a free one (see <see cref="Port"/>).</param>
    /// <param name="loopbackOnly">Accept only connections from this machine (tests, and the offline host).</param>
    public TcpListenerTransport(int port, bool loopbackOnly = false)
    {
        _listener = new TcpListener(loopbackOnly ? IPAddress.Loopback : IPAddress.Any, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port; // the real port when 0 was requested
    }

    public IConnection? Accept()
    {
        if (!_listener.Pending()) return null;
        return TcpConnection.FromAccepted(_listener.AcceptTcpClient());
    }

    public void Dispose() => _listener.Stop();
}
