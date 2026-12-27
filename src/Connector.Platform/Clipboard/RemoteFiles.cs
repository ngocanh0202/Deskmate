using Connector.Core;
using Connector.Platform.Net;

namespace Connector.Platform.Clipboard;

/// <summary>Files on another machine, as they were listed when this was made. Owns the connection.</summary>
public sealed class RemoteFiles : IDisposable
{
    readonly FileLink _link;
    readonly Lock _gate = new();
    int _streams;
    bool _disposed;
    long _lastUsed = Environment.TickCount64;

    /// <summary>Asks for the list. The connection is closed if that fails.</summary>
    /// <exception cref="IOException">The connection is gone, or the files cannot be read there.</exception>
    /// <exception cref="InvalidDataException">They cannot be sent: too many, or a path that is too long.</exception>
    public RemoteFiles(FileLink link)
    {
        _link = link;
        try { Files = link.List(); }
        catch { link.Dispose(); throw; }
    }

    public IReadOnlyList<FileEntry> Files { get; }
    /// <summary>The connection is gone, so nothing more can be read.</summary>
    public bool IsLost => _link.IsClosed;
    /// <summary>When something was last read, in terms of <see cref="Environment.TickCount64"/>.</summary>
    public long LastUsed => Interlocked.Read(ref _lastUsed);

    /// <summary>Its reads throw an <see cref="IOException"/> when the rest cannot be had. They never end early.</summary>
    /// <exception cref="ObjectDisposedException"/>
    public Stream Open(int index)
    {
        var length = Files[index].Length;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _streams++;
        }
        return new Reading(this, index, length);
    }

    /// <summary>The connection closes with the last open stream.</summary>
    public void Dispose()
    {
        lock (_gate) { _disposed = true; if (_streams > 0) return; }
        _link.Dispose();
    }

    void Leave()
    {
        lock (_gate) if (--_streams > 0 || !_disposed) return;
        _link.Dispose();
    }

    /// <summary>Whoever pastes may never close it, so it has a finalizer.</summary>
    sealed class Reading(RemoteFiles files, int index, long length) : Stream
    {
        byte[] _block = [];
        long _blockAt, _position;
        int _left;

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _position; set { ArgumentOutOfRangeException.ThrowIfNegative(value); _position = value; } }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> to)
        {
            Interlocked.Exchange(ref files._lastUsed, Environment.TickCount64);
            if (to.Length == 0 || _position >= length) return 0;
            if (_position < _blockAt || _position >= _blockAt + _block.Length)
            {
                int wanted = (int)Math.Min(FileLink.BlockBytes, length - _position);
                _block = [];
                var block = files._link.Read(index, _position, wanted);
                if (block.Length != wanted) throw new IOException("The file ended early.");
                (_block, _blockAt) = (block, _position);
            }
            int from = (int)(_position - _blockAt), n = Math.Min(to.Length, _block.Length - from);
            _block.AsSpan(from, n).CopyTo(to);
            _position += n;
            return n;
        }

        public override long Seek(long offset, SeekOrigin origin) => Position = offset + origin switch { SeekOrigin.Begin => 0, SeekOrigin.Current => _position, _ => length };
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (Interlocked.Exchange(ref _left, 1) == 0) files.Leave();
            base.Dispose(disposing);
        }
        ~Reading() => Dispose(false);
    }
}
