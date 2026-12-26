using System.Buffers.Binary;
using System.Threading.Channels;
using Connector.Core;
using Connector.Core.Screen;

namespace Connector.Platform.Net;

/// <summary>
/// The connection for remote control: pictures one way, input the other. Attach handlers, then call <see cref="Start"/>.
/// Each block is a u32 LE length, a u8 kind and that many bytes. Events come in order from one background thread.
/// </summary>
public sealed class RemoteLink : IDisposable
{
    const int MaxPicture = ScreenRecords.MaxData, MaxMessage = MessageCodec.MaxFrame + 3, HeadBytes = 5;
    enum Kind : byte { Message, Picture }
    static readonly TimeSpan PingEvery = TimeSpan.FromSeconds(1), Silence = TimeSpan.FromSeconds(6);

    readonly Link _link;
    readonly LivenessTimer _alive = new(TimeProvider.System, Silence);
    readonly CancellationTokenSource _stop = new();
    readonly SemaphoreSlim _writing = new(1);
    readonly Lock _gate = new();
    readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    List<ControlMessage> _queue = [];
    int _closed;

    internal RemoteLink(Link link, bool direct) => (_link, IsDirect) = (link, direct);

    public string PeerName => _link.PeerName;
    public string PeerCertSha256Hex => _link.PeerCertSha256Hex;
    /// <summary>On the same network, not through a tunnel.</summary>
    public bool IsDirect { get; }

    public event Action<ControlMessage>? Received;
    public event Action<byte[]>? Picture;
    /// <summary>Completes once no more events come, apart from <see cref="Closed"/>.</summary>
    public Task Finished { get; private set; } = Task.CompletedTask;
    /// <summary>Raised once, for whatever reason it ended.</summary>
    public event Action? Closed;

    public void Start()
    {
        _alive.Seen();
        Finished = Task.Run(ReadLoop);
        _ = Task.Run(WriteLoop);
        _ = Task.Run(PingLoop);
    }

    /// <summary>Queues a message and returns at once. Unsent moves are replaced by newer ones.</summary>
    public void Send(ControlMessage m)
    {
        lock (_gate)
        {
            if (m is MouseMoveTo && _queue.Count > 0 && _queue[^1] is MouseMoveTo) _queue[^1] = m;
            else _queue.Add(m);
        }
        _wake.Writer.TryWrite(true);
    }

    /// <summary>Returns once it is on its way.</summary>
    /// <exception cref="IOException">The connection is closed.</exception>
    public void SendPicture(byte[] picture)
    {
        try { WriteAsync(Block(Kind.Picture, picture)).GetAwaiter().GetResult(); }
        catch (Exception e) { Close(); throw e as IOException ?? new IOException("The connection is closed.", e); }
    }

    /// <summary>Sends what is queued now, so that a picture after it comes after it.</summary>
    /// <exception cref="IOException">The connection is closed.</exception>
    public void Flush()
    {
        try { WriteQueued().GetAwaiter().GetResult(); }
        catch (Exception e) { Close(); throw e as IOException ?? new IOException("The connection is closed.", e); }
    }

    /// <summary>Takes the queue only once it is its turn to write, which keeps the order.</summary>
    async Task WriteQueued()
    {
        await _writing.WaitAsync(_stop.Token).ConfigureAwait(false);
        try
        {
            List<ControlMessage> batch;
            lock (_gate) { batch = _queue; _queue = []; }
            if (batch.Count > 0) await WriteNow([.. batch.SelectMany(m => Block(Kind.Message, MessageCodec.Encode(m)))]).ConfigureAwait(false);
        }
        finally { _writing.Release(); }
    }

    async Task WriteNow(byte[] bytes)
    {
        await _link.Stream.WriteAsync(bytes, _stop.Token).ConfigureAwait(false);
        await _link.Stream.FlushAsync(_stop.Token).ConfigureAwait(false);
    }

    static byte[] Block(Kind kind, byte[] body)
    {
        var b = new byte[HeadBytes + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(b, body.Length);
        b[4] = (byte)kind;
        body.CopyTo(b, HeadBytes);
        return b;
    }

    async Task WriteAsync(byte[] bytes)
    {
        await _writing.WaitAsync(_stop.Token).ConfigureAwait(false);
        try { await WriteNow(bytes).ConfigureAwait(false); }
        finally { _writing.Release(); }
    }

    async Task WriteLoop()
    {
        try
        {
            while (await _wake.Reader.WaitToReadAsync(_stop.Token).ConfigureAwait(false))
            {
                _wake.Reader.TryRead(out _);
                await WriteQueued().ConfigureAwait(false);
            }
        }
        catch (Exception) { Close(); }
    }

    async Task ReadLoop()
    {
        try
        {
            var head = new byte[HeadBytes];
            while (true)
            {
                await Fill(head).ConfigureAwait(false);
                int length = BinaryPrimitives.ReadInt32LittleEndian(head);
                var kind = (Kind)head[4];
                if (length < 0 || length > (kind == Kind.Picture ? MaxPicture : MaxMessage) || kind > Kind.Picture) throw new InvalidDataException("Bad block.");
                var body = new byte[length];
                await Fill(body).ConfigureAwait(false);
                if (kind == Kind.Picture) Picture?.Invoke(body);
                else if (length < 3) throw new InvalidDataException("Bad block.");
                else if (MessageCodec.Decode(body.AsSpan(2)) is var m and not Ping) Received?.Invoke(m);
            }
        }
        catch (Exception) { }
        Close();
    }

    /// <summary>Every piece counts as a sign of life: on a slow line one picture can take a while.</summary>
    async Task Fill(byte[] to)
    {
        for (int got = 0; got < to.Length;)
        {
            int n = await _link.Stream.ReadAsync(to.AsMemory(got), _stop.Token).ConfigureAwait(false);
            if (n == 0) throw new EndOfStreamException();
            got += n;
            _alive.Seen();
        }
    }

    async Task PingLoop()
    {
        try
        {
            using var timer = new PeriodicTimer(PingEvery);
            while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false))
            {
                if (_alive.IsDead) { Close(); return; }
                Send(new Ping());
            }
        }
        catch (OperationCanceledException) { }
    }

    void Close()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0) return;
        _stop.Cancel();
        _link.Stream.Dispose();
        Closed?.Invoke();
    }

    public void Dispose() => Close();
}
