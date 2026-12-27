using System.Collections.Concurrent;
using System.Net;
using Connector.Core;
using Connector.Platform.Net;
using Connector.Platform.Sessions;
namespace Connector.Tests;

public sealed class FileLinkTests : SessionTestBase
{
    static readonly FileEntry[] One = [new("a.bin", 1 << 20, DateTime.UnixEpoch, false)];
    static byte[] Random(int bytes) { var b = new byte[bytes]; new Random(1).NextBytes(b); return b; }

    /// <summary>Answers whoever asks for files on that session.</summary>
    static ConcurrentQueue<long> Offer(Session owner, Func<int, long, int, byte[]> read, Func<byte[]>? list = null)
    {
        var asked = new ConcurrentQueue<long>();
        owner.FilesRequested += (id, link) => { asked.Enqueue(id); _ = Task.Factory.StartNew(() => link.Serve(list ?? (() => FileList.Pack(One)), read), TaskCreationOptions.LongRunning); };
        return asked;
    }
    async Task Connect() { PairDirectly(); _laptop.Start(); _pc.Start(); await Until(() => BothConnected); }
    static Task<T> InTime<T>(Func<T> f) => Task.Run(f, Ct).WaitAsync(Wait, Ct);

    [Theory, InlineData(true), InlineData(false)]
    public async Task Either_machine_can_read_what_the_other_has(bool pcReads)
    {
        await Connect();
        var data = Random(1 << 20);
        var (reader, owner) = pcReads ? ((Session)_pc, (Session)_laptop) : (_laptop, _pc);
        var asked = Offer(owner, (i, at, n) => i == 3 ? data.AsSpan((int)at, n).ToArray() : throw new IOException());
        using var link = await reader.OpenFilesAsync(77, Ct);
        Assert.Equal(One, await InTime(link.List));
        var got = new MemoryStream();
        for (int at = 0; at < data.Length; at += FileLink.BlockBytes) got.Write(await InTime(() => link.Read(3, at, FileLink.BlockBytes)));
        Assert.Equal(data, got.ToArray());
        Assert.Equal([77], asked);
    }

    [Fact]
    public async Task A_refusal_is_an_error_for_that_question_only()
    {
        await Connect();
        Offer(_laptop, (i, _, n) => i switch { 0 => new byte[n], 1 => throw new UnauthorizedAccessException(), _ => throw new FileNotFoundException() }, () => throw new InvalidDataException());
        using var link = await _pc.OpenFilesAsync(1, Ct);
        await Assert.ThrowsAsync<IOException>(() => InTime(() => link.Read(1, 0, 10)));
        await Assert.ThrowsAnyAsync<IOException>(() => InTime(() => link.Read(2, 0, 10)));
        await Assert.ThrowsAsync<InvalidDataException>(() => InTime(link.List)); // cannot be listed, however often one asks
        Assert.Equal(10, (await InTime(() => link.Read(0, 0, 10))).Length);
    }

    [Fact]
    public async Task Impossible_questions_do_not_reach_the_files()
    {
        await Connect();
        int reached = 0;
        Offer(_laptop, (_, _, n) => { reached++; return new byte[n]; });
        using var link = await _pc.OpenFilesAsync(1, Ct);
        foreach (var (i, at, n) in new[] { (-1, 0L, 1), (0, -1L, 1), (0, 0L, -1), (0, 0L, FileLink.BlockBytes + 1) })
            await Assert.ThrowsAsync<IOException>(() => InTime(() => link.Read(i, at, n)));
        Assert.Equal(0, reached);
    }

    [Fact]
    public async Task An_answer_longer_than_asked_for_is_refused()
    {
        await Connect();
        Offer(_laptop, (_, _, n) => new byte[n + 1]);
        using var link = await _pc.OpenFilesAsync(1, Ct);
        await Assert.ThrowsAsync<IOException>(() => InTime(() => link.Read(0, 0, 10)));
    }

    [Fact]
    public async Task When_the_owner_goes_away_a_waiting_read_fails()
    {
        await Connect();
        FileLink? theirs = null; using var reading = new ManualResetEventSlim(); using var never = new ManualResetEventSlim();
        _laptop.FilesRequested += (id, l) => { theirs = l; _ = Task.Run(() => l.Serve(() => [], (_, _, n) => { reading.Set(); never.Wait(5000); return new byte[n]; }), Ct); };
        using var link = await _pc.OpenFilesAsync(1, Ct);
        var read = InTime(() => link.Read(0, 0, 10));
        Assert.True(reading.Wait(5000, Ct));
        var t = System.Diagnostics.Stopwatch.StartNew(); theirs!.Dispose();
        await Assert.ThrowsAsync<IOException>(() => read);
        Assert.InRange(t.ElapsedMilliseconds, 0, 2000);
        never.Set();
        await Assert.ThrowsAsync<IOException>(() => InTime(() => link.Read(0, 0, 10)));
    }

    [Fact]
    public async Task An_owner_that_says_nothing_is_not_waited_for_forever()
    {
        await Connect();
        FileLink? theirs = null; _laptop.FilesRequested += (_, l) => theirs = l; // never serves
        using var link = await _pc.OpenFilesAsync(1, Ct);
        link.BlockLimit = TimeSpan.FromMilliseconds(300);
        await Assert.ThrowsAsync<IOException>(() => InTime(() => link.Read(0, 0, 10)));
        theirs?.Dispose();
    }

    [Fact]
    public async Task Nobody_there_is_an_error()
    {
        PairDirectly();
        await Assert.ThrowsAsync<IOException>(() => _pc.OpenFilesAsync(1, Ct));
        await Assert.ThrowsAsync<IOException>(() => _laptop.OpenFilesAsync(1, Ct));
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task Forgetting_a_machine_ends_its_reading(bool pcReads)
    {
        await Connect();
        var (reader, owner) = pcReads ? ((Session)_pc, (Session)_laptop) : (_laptop, _pc);
        Offer(owner, (_, _, n) => new byte[n]);
        using var link = await reader.OpenFilesAsync(1, Ct);
        await InTime(() => link.Read(0, 0, 10));
        owner.ForgetPeer();
        await Assert.ThrowsAsync<IOException>(() => InTime(() => link.Read(0, 0, 10)));
    }

    [Fact]
    public async Task A_connection_that_was_being_made_while_the_machine_was_forgotten_is_closed()
    {
        await Connect();
        FileLink? theirs = null; _laptop.FilesRequested += (id, l) => theirs = l;
        _laptopSettings.Update(s => s with { Peer = null }); // the listener has let it in already
        using var link = await _pc.OpenFilesAsync(1, Ct);
        await Until(() => theirs is { IsClosed: true });
    }

    [Fact]
    public async Task Reading_goes_on_while_the_machines_change_to_another_connection()
    {
        await Connect();
        Offer(_laptop, (_, _, n) => new byte[n]);
        using var link = await _pc.OpenFilesAsync(1, Ct);
        int ups = 0; _pc.LinkUp += () => ups++;
        _pc.Start(); await Until(() => ups == 1 && BothConnected);
        Assert.Equal(10, (await InTime(() => link.Read(0, 0, 10))).Length);
    }

    [Fact]
    public async Task Keys_pass_while_a_large_file_is_read()
    {
        await Connect();
        Offer(_laptop, (_, _, n) => new byte[n]);
        bool key = false; _laptop.Message += m => key |= m is KeyMsg;
        using var link = await _pc.OpenFilesAsync(1, Ct);
        bool during = false;
        await InTime(() =>
        {
            for (int i = 0; i < 200; i++) { if (i == 20) _pc.Send(new KeyMsg(30, false, true)); link.Read(0, 0, FileLink.BlockBytes); if (i < 199) during |= key; }
            return 0;
        });
        Assert.True(during);
    }
}

public sealed class FileLinkNetTests : RemoteNetBase
{
    [Fact]
    public async Task A_stranger_gets_no_files()
    {
        var ep = StartListener(); bool any = false; _listener.FilesConnected += (_, _) => any = true;
        await Assert.ThrowsAsync<IOException>(() => new PcConnector(StrangerCert.Value, "PC").OpenFilesAsync(ep, LaptopHash, new(1, 0), Ct));
        Assert.False(any);
    }

    [Fact]
    public async Task Files_do_not_go_through_a_tunnel()
    {
        StartListener(); bool any = false; _listener.FilesConnected += (_, _) => any = true;
        var s = await WebLink.ConnectAsync(Gateway(), Ct);
        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            var ssl = await Handshake.ClientAsync(s, PcCert.Value, Handshake.Files, Ct);
            await Handshake.HelloAsync(ssl, IPAddress.Loopback, MessageCodec.ProtocolVersion, "PC", Ct);
        });
        Assert.False(any);
    }

    [Fact]
    public async Task Without_anyone_to_answer_the_connection_is_closed()
    {
        var ep = StartListener();
        using var link = await _pc.OpenFilesAsync(ep, LaptopHash, new(1, 0), Ct);
        await Assert.ThrowsAsync<IOException>(() => Task.Run(() => link.Read(0, 0, 1), Ct).WaitAsync(Wait, Ct));
    }
}

/// <summary>The laptop side of a connection it did not ask for.</summary>
public sealed class FileTokenTests : SessionTestBase
{
    [Fact]
    public async Task An_answer_nobody_asked_for_is_closed()
    {
        PairDirectly(); _laptop.Start(); _pc.Start(); await Until(() => BothConnected);
        bool any = false; _laptop.FilesRequested += (_, _) => any = true;
        using var link = await _pc.DialFilesAsync(new(1, 12345), Ct);
        await Assert.ThrowsAsync<IOException>(() => Task.Run(() => link.Read(0, 0, 1), Ct).WaitAsync(Wait, Ct));
        Assert.False(any);
    }
}
