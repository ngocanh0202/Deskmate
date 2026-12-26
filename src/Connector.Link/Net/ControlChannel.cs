using System.Net;
using System.Threading.Channels;
using Connector.Core;

namespace Connector.Platform.Net;

/// <summary>
/// The live connection between two paired machines. Attach handlers, then call <see cref="Start"/>.
/// <see cref="Received"/> is raised in order from one background thread at a time.
/// </summary>
public sealed class ControlChannel : IAsyncDisposable
{
    static readonly TimeSpan PingEvery = TimeSpan.FromMilliseconds(500);

    readonly Link _link;
    readonly LivenessTimer _alive = new(TimeProvider.System);
    readonly CancellationTokenSource _stop = new();
    readonly Lock _gate = new();
    List<ControlMessage> _queue = [];
    Queue<ControlMessage> _bulk = [];
    readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    int _closed;

    internal ControlChannel(Link link) => _link = link;

    public string PeerName => _link.PeerName;
    public string PeerCertSha256Hex => _link.PeerCertSha256Hex;
    public IPAddress PeerAddress => _link.PeerAddress;

    public event Action<ControlMessage>? Received;
    /// <summary>Raised once, with a short reason. "timeout" means the peer went silent.</summary>
    public event Action<string>? Closed;

    public void Start()
    {
        _alive.Seen();
        _ = Task.Run(ReadLoop);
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

    /// <summary>Queues something large that waits whenever anything else is to be sent. It takes the place of what is left of the one before.</summary>
    public void SendBulk(IEnumerable<ControlMessage> messages)
    {
        var bulk = new Queue<ControlMessage>(messages);
        lock (_gate) _bulk = bulk;
        _wake.Writer.TryWrite(true);
    }

    async Task ReadLoop()
    {
        try
        {
            while (await MessageCodec.ReadAsync(_link.Stream, _stop.Token).ConfigureAwait(false) is { } m)
            {
                _alive.Seen();
                if (m is not Ping) Received?.Invoke(m);
            }
            Close("closed by peer");
        }
        catch (Exception e) { Close(e is InvalidDataException ? "bad data" : "connection lost"); }
    }

    async Task WriteLoop()
    {
        try
        {
            while (await _wake.Reader.WaitToReadAsync(_stop.Token).ConfigureAwait(false))
            {
                _wake.Reader.TryRead(out _);
                List<ControlMessage> batch;
                lock (_gate)
                {
                    batch = _queue; _queue = [];
                    if (_bulk.TryDequeue(out var part)) batch.Add(part);
                    if (_bulk.Count > 0) _wake.Writer.TryWrite(true);
                }
                if (batch.Count == 0) continue;
                byte[] bytes = [.. batch.SelectMany(MessageCodec.Encode)];
                await _link.Stream.WriteAsync(bytes, _stop.Token).ConfigureAwait(false);
            }
        }
        catch (Exception) { Close("connection lost"); }
    }

    async Task PingLoop()
    {
        try
        {
            using var timer = new PeriodicTimer(PingEvery);
            while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false))
            {
                if (_alive.IsDead) { Close("timeout"); return; }
                Send(new Ping());
            }
        }
        catch (OperationCanceledException) { }
    }

    void Close(string reason)
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0) return;
        _stop.Cancel();
        _link.Stream.Dispose();
        Closed?.Invoke(reason);
    }

    public ValueTask DisposeAsync()
    {
        Close("closed");
        return ValueTask.CompletedTask;
    }
}
