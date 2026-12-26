using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Connector.Core;
using Connector.Platform.Net;
using Connector.Platform.Sessions;
using Microsoft.Win32.SafeHandles;

namespace Connector.Platform.Remote;

/// <summary>Missing: the program is not on this machine. Failed: it ended; it is started again after a while.</summary>
public enum TunnelState { Off, Starting, Ready, Missing, NeedsToken, Failed }

/// <summary>On the laptop: while the user wants remote control from another network, keeps a tunnel program running, and this machine awake, and gives the link to <see cref="RemoteHost"/>.</summary>
public sealed partial class RemoteTunnel : IDisposable
{
    readonly LaptopSession _session;
    readonly RemoteHost _host;
    readonly Func<TunnelKind, int, TunnelCommand?> _command;
    readonly WebGateway _gateway;
    readonly AutoResetEvent _wake = new(false);
    readonly Thread _worker;
    volatile bool _stop, _restart;

    /// <param name="command">What to run for a tunnel to that port, or null if it is not there.</param>
    public RemoteTunnel(LaptopSession session, RemoteHost host, Func<TunnelKind, int, TunnelCommand?> command)
    {
        (_session, _host, _command) = (session, host, command);
        _gateway = new(() => Wanted is null ? null : session.Settings.Current.RemoteToken, session.AcceptRemote);
        session.Settings.Changed += Wake;
        _worker = new(Work) { IsBackground = true, Name = "Tunnel" };
        _worker.Start();
    }

    /// <summary>How long to wait after it ended so many times without having worked.</summary>
    internal Func<int, TimeSpan> Again { get; init; } = failures => TimeSpan.FromSeconds(Math.Min(60, 3 << Math.Min(failures, 5)));
    internal int ProcessId { get; private set; }

    public TunnelState State { get; private set; }
    /// <summary>Empty unless <see cref="TunnelState.Ready"/>.</summary>
    public string Link { get; private set; } = "";
    /// <summary>The program's own code for what went wrong, if it has one.</summary>
    public string? Error { get; private set; }
    /// <summary>Raised on any thread.</summary>
    public event Action? Changed;

    /// <summary>Tries again now: the program was installed, or got a token.</summary>
    public void Restart() { _restart = true; _wake.Set(); }

    TunnelKind? Wanted => _session.Settings.Current is { AllowRemote: true, RemoteInternet: true, Peer: not null } s && !_stop ? s.RemoteTunnel : null;
    void Wake() => _wake.Set();

    void Set(TunnelState state, string link = "", string? error = null)
    {
        if ((state, link, error) == (State, Link, Error)) return;
        (State, Link, Error) = (state, link, error);
        _host.Link = link;
        Changed?.Invoke();
    }

    void Work()
    {
        using var job = new Job();
        int failures = 0;
        while (!_stop)
            try
            {
                if (Wanted is not { } kind)
                {
                    _ = SetThreadExecutionState(Continuous);
                    failures = 0;
                    Set(TunnelState.Off);
                    _wake.WaitOne();
                    continue;
                }
                _ = SetThreadExecutionState(Continuous | SystemRequired); // nobody could reach it asleep; ends with this thread
                _restart = false;
                if (_session.Settings.Current.RemoteToken is null) _session.Settings.Update(s => s with { RemoteToken = s.RemoteToken ?? RemoteAddress.NewToken() });
                if (_command(kind, _gateway.Port) is not { } command) { Set(TunnelState.Missing); WaitFor(kind, null); continue; }
                if (State != TunnelState.Failed) Set(TunnelState.Starting);
                _host.TunnelBits = kind == TunnelKind.Ngrok ? 3_000_000 : 8_000_000; // ngrok's free plan ends at 1 GB a month
                var output = Run(kind, command, job);
                if (Wanted != kind || _restart) continue;
                if (output.NeedsToken) { Set(TunnelState.NeedsToken, error: output.Error); WaitFor(kind, null); continue; }
                failures = output.Address is null ? failures + 1 : 0;
                Set(TunnelState.Failed, error: output.Error);
                WaitFor(kind, Again(failures));
            }
            catch (Exception e)
            {
                Trace.TraceWarning("Tunnel: " + e);
                Set(TunnelState.Failed);
                if (!_stop) _wake.WaitOne(TimeSpan.FromSeconds(5));
            }
        Set(TunnelState.Off);
    }

    /// <summary>Until something else is wanted, it should restart, or the time is over.</summary>
    void WaitFor(TunnelKind kind, TimeSpan? limit)
    {
        long end = limit is { } l ? Environment.TickCount64 + (long)l.TotalMilliseconds : long.MaxValue;
        while (Wanted == kind && !_restart && Environment.TickCount64 is var now && now < end) _wake.WaitOne(limit is null ? Timeout.Infinite : (int)(end - now));
    }

    /// <summary>Returns once it ended, or was ended because it is no longer wanted.</summary>
    TunnelOutput Run(TunnelKind kind, TunnelCommand command, Job job)
    {
        var output = new TunnelOutput(kind);
        using var p = new Process
        {
            StartInfo = new(command.Program, command.Arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true },
            EnableRaisingEvents = true,
        };
        void Read(object s, DataReceivedEventArgs e) { if (e.Data is { } line) lock (output) output.Read(line); _wake.Set(); }
        p.OutputDataReceived += Read; p.ErrorDataReceived += Read;
        p.Exited += (_, _) => _wake.Set();
        try { p.Start(); }
        catch (Win32Exception e) { Trace.TraceWarning("Tunnel: " + e.Message); return output; }
        try
        {
            job.Add(p);
            ProcessId = p.Id;
            p.BeginOutputReadLine(); p.BeginErrorReadLine();
            while (Wanted == kind && !_restart && !p.HasExited && _session.Settings.Current.RemoteToken is { } token)
            {
                string? address; bool over;
                lock (output) (address, over) = (output.Address, output.IsOver);
                if (over) break;
                if (address is not null) Set(TunnelState.Ready, RemoteAddress.Make(address, token));
                _wake.WaitOne(1000);
            }
        }
        finally
        {
            try { if (!p.HasExited) p.Kill(true); p.WaitForExit(5000); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
        }
        try { using var last = new CancellationTokenSource(2000); p.WaitForExitAsync(last.Token).GetAwaiter().GetResult(); } catch (OperationCanceledException) { } // for the last lines
        lock (output) return output;
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        _session.Settings.Changed -= Wake;
        _worker.Join(8000);
        _gateway.Dispose();
    }

    const uint Continuous = 0x80000000, SystemRequired = 1;
    [LibraryImport("kernel32.dll")] private static partial uint SetThreadExecutionState(uint state);

    /// <summary>Ends whatever is in it when this process ends, however that happens. A tunnel nobody knows of must not stay open.</summary>
    sealed unsafe partial class Job : IDisposable
    {
        readonly SafeFileHandle _handle = CreateJobObjectW(0, 0);

        public Job()
        {
            var info = new Limits { Flags = 0x2000 }; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            if (_handle.IsInvalid || !SetInformationJobObject(_handle, 9, &info, (uint)sizeof(Limits))) throw new Win32Exception();
        }

        public void Add(Process p) { if (!AssignProcessToJobObject(_handle, p.Handle)) Trace.TraceWarning("Tunnel: " + new Win32Exception().Message); }
        public void Dispose() => _handle.Dispose();

        /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION for 64-bit Windows.</summary>
        [StructLayout(LayoutKind.Explicit, Size = 144)]
        struct Limits { [FieldOffset(16)] public uint Flags; }

        [LibraryImport("kernel32.dll", SetLastError = true)] private static partial SafeFileHandle CreateJobObjectW(nint security, nint name);
        [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetInformationJobObject(SafeFileHandle job, int kind, void* info, uint size);
        [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool AssignProcessToJobObject(SafeFileHandle job, nint process);
    }
}
