using System.Buffers.Binary;
using System.Net.Sockets;
using Connector.Core;

namespace Connector.Platform.Net;

/// <summary>
/// A connection of its own for reading files that were copied on the other machine. One side asks, with <see cref="List"/> and <see cref="Read"/>,
/// the other answers, with <see cref="Serve"/>. Only one block is on its way at a time, so that input and sound find room between them.
/// A question is a u8 kind, i32 index, i64 offset and i32 count; an answer an i32 length and that many bytes. A negative length is a refusal.
/// </summary>
public sealed class FileLink : IDisposable
{
    public const int BlockBytes = 256 * 1024;
    const int QuestionBytes = 17, Refused = -1, Unlistable = -2;
    enum Kind : byte { List, Read }

    readonly Link _link;
    readonly CancellationTokenSource _stop = new();
    readonly Lock _asking = new();
    int _closed;

    internal FileLink(Link link) => _link = link;

    internal TimeSpan ListLimit { get; set; } = TimeSpan.FromSeconds(60);
    internal TimeSpan BlockLimit { get; set; } = TimeSpan.FromSeconds(15);
    internal string PeerCertSha256Hex => _link.PeerCertSha256Hex;
    internal bool IsClosed => Volatile.Read(ref _closed) != 0;
    /// <summary>Raised once.</summary>
    internal event Action? Closed;

    /// <summary>Lets a machine that vanished without a word be noticed while nothing is being asked.</summary>
    internal static void KeepAlive(Socket s)
    {
        s.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        s.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 20);
        s.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 5);
        s.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
    }

    /// <exception cref="IOException">The connection is gone, or the owner does not want to or cannot read them.</exception>
    /// <exception cref="InvalidDataException">They cannot be sent: too many, or a path that is too long.</exception>
    public FileEntry[] List()
    {
        var packed = Ask(Kind.List, 0, 0, FileList.MaxPacked, ListLimit);
        try { return FileList.Unpack(packed); }
        catch (InvalidDataException e) { Dispose(); throw new IOException("The other machine sent a bad list.", e); }
    }

    /// <returns>Less than asked for only at the end of the file.</returns>
    /// <exception cref="IOException">The connection is gone, or the owner cannot read this file any more.</exception>
    public byte[] Read(int index, long offset, int count) => Ask(Kind.Read, index, offset, count, BlockLimit);

    byte[] Ask(Kind kind, int index, long offset, int count, TimeSpan limit)
    {
        lock (_asking)
        {
            int length;
            byte[] answer;
            try
            {
                using var t = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                t.CancelAfter(limit);
                var q = new byte[QuestionBytes];
                q[0] = (byte)kind;
                BinaryPrimitives.WriteInt32LittleEndian(q.AsSpan(1), index);
                BinaryPrimitives.WriteInt64LittleEndian(q.AsSpan(5), offset);
                BinaryPrimitives.WriteInt32LittleEndian(q.AsSpan(13), count);
                Write(q, t.Token);
                var head = new byte[4];
                Fill(head, t.Token);
                length = BinaryPrimitives.ReadInt32LittleEndian(head);
                if (length > count) throw new InvalidDataException("More than asked for.");
                answer = new byte[Math.Max(0, length)];
                Fill(answer, t.Token);
            }
            catch (Exception e) { Dispose(); throw new IOException("The connection for files is closed.", e); }
            if (length == Unlistable) throw new InvalidDataException("These files cannot be sent.");
            return length >= 0 ? answer : throw new IOException("The other machine cannot read this.");
        }
    }

    /// <summary>Answers until the connection closes, and then returns. What the two throw because of a file becomes a refusal, and the next question is answered.</summary>
    /// <param name="list">A packed <see cref="FileList"/>.</param>
    /// <param name="read">Index, offset and count, which are not negative, and not more than <see cref="BlockBytes"/>.</param>
    public void Serve(Func<byte[]> list, Func<int, long, int, byte[]> read)
    {
        try
        {
            var q = new byte[QuestionBytes];
            while (true)
            {
                Fill(q, _stop.Token);
                int index = BinaryPrimitives.ReadInt32LittleEndian(q.AsSpan(1)), count = BinaryPrimitives.ReadInt32LittleEndian(q.AsSpan(13));
                long offset = BinaryPrimitives.ReadInt64LittleEndian(q.AsSpan(5));
                int length;
                byte[] answer = [];
                try
                {
                    answer = (Kind)q[0] switch
                    {
                        Kind.List => list(),
                        Kind.Read when index >= 0 && offset >= 0 && count is >= 0 and <= BlockBytes => read(index, offset, count),
                        _ => throw new IOException("An impossible question."),
                    };
                    length = answer.Length;
                }
                catch (InvalidDataException) { length = Unlistable; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { length = Refused; }
                var all = new byte[4 + answer.Length];
                BinaryPrimitives.WriteInt32LittleEndian(all, length);
                answer.CopyTo(all, 4);
                Write(all, _stop.Token);
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
        finally { Dispose(); }
    }

    void Write(byte[] bytes, CancellationToken ct) => _link.Stream.WriteAsync(bytes, ct).AsTask().GetAwaiter().GetResult();
    void Fill(byte[] to, CancellationToken ct) => _link.Stream.ReadExactlyAsync(to, ct).AsTask().GetAwaiter().GetResult();

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0) return;
        _stop.Cancel();
        _link.Stream.Dispose();
        Closed?.Invoke();
    }
}
