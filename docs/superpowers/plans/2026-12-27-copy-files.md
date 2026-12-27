# Copy files between machines: implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Files copied with Ctrl+C on one machine are pasted with Ctrl+V in File Explorer on the other.
**Architecture:** Copying sends only a small offer over the control channel. The receiving machine puts an OLE data object with virtual files on its clipboard. When Explorer pastes, a separate TLS connection to port 47800 opens, and the reader asks for the list and then for one block at a time.
**Tech Stack:** C# / .NET 10, OLE clipboard through `System.Runtime.InteropServices.ComTypes`, WinUI 3, xunit v3. No new packages.
**Spec:** docs/superpowers/specs/2026-12-27-copy-files-design.md

## Global constraints
- `MessageCodec.ProtocolVersion` becomes 6. No new port and no new firewall rule: the PC always dials the laptop's control port.
- Blocks are 256 KB, one on its way at a time. No file is ever held whole in memory.
- At most 100,000 entries and 259 characters for a relative path. Beyond that nothing is pasted and the user is told.
- Both ends obey `ShareClipboard`. Nothing is offered to a machine with `IsSpeakerOnly`, and offers are not passed on to a third machine.
- The originals are only ever opened for reading.
- Text in the app and the README is Vietnamese. Code comments are English, in the style of the files around them.

## Review focus
- The other machine sends a path such as `..\x`, `C:\x` or `a:b`: the whole list is refused (Task 1).
- The connection drops in the middle of a file: reading fails with an error, never as an early end of file (Tasks 2, 3, 4).
- A file changes between listing and reading: an error for that file (Task 3).
- Something new is copied while a paste runs: the running paste goes on with the old files (Task 5).
- Deskmate runs as admin and Explorer does not: pasting still works (Task 6, by hand).

## Running the tests
Build once: `dotnet build tests/Connector.Tests`. Then run parts at the same time with `tests\Connector.Tests\bin\Debug\net10.0-windows10.0.22621.0\Connector.Tests.exe`: `-class Connector.Tests.X` picks classes. For the whole suite, split the classes over two or three processes in one call and check that the totals add up to the count from `-list tests`. A failure in a split run is run again alone before it is called a bug. Tests marked explicit need `-explicit only`.

### Task 1: Messages and the file list
**Files:** create `src/Connector.Core/FileList.cs`; modify `Messages.cs`, `MessageCodec.cs`; tests `tests/Connector.Tests/FileListTests.cs` (new), `MessageCodecTests.cs`.
**Produces:**
```csharp
public sealed record FilesOffer(long Id) : ControlMessage;                 // this machine has files to paste
public sealed record FilesWanted(long Offer, long Token) : ControlMessage; // laptop to PC: open a file connection so that I can read
public sealed record FilesHello(long Offer, long Token) : ControlMessage;  // first on a file connection, from the PC; Token 0: the PC reads
public sealed record FileEntry(string Path, long Length, DateTime ModifiedUtc, bool IsFolder);
public static class FileList {
    public const int MaxEntries = 100_000, MaxPath = 259, MaxPacked = 64 << 20;
    public static byte[] Pack(IReadOnlyList<FileEntry> files);     // InvalidDataException beyond a limit
    public static FileEntry[] Unpack(ReadOnlySpan<byte> packed);   // InvalidDataException for anything malformed
    public static bool IsSafe(string path);
}
```
- [ ] Tests: the three messages survive the codec; a list with Vietnamese names, an empty file, a folder and a 5 GB length survives; `IsSafe` is false for `""`, `..\x`, `a\..\b`, `.`, `\a`, `C:\a`, `a:b`, `a/b`, `a\\b`, `a\`, `a\0b`, `a*`, `a. `, `CON`, `a\nul.txt` and 260 characters, true for `a`, `a\b.txt`, `.gitignore`; `Unpack` refuses an unsafe path, a negative length, a cut-off body, trailing bytes and a count larger than the data. Run `FileListTests` and `MessageCodecTests`: they fail to build.
- [ ] Implement, set the protocol version to 6, tests pass, commit.

### Task 2: A connection for files
**Files:** create `src/Connector.Link/Net/FileLink.cs`; modify `Handshake.cs` (ALPN `deskmate-files`), `PcConnector.cs`, `LaptopListener.cs`, `Session.cs`, `PcSession.cs`, `LaptopSession.cs`; tests `tests/Connector.Tests/FileLinkTests.cs` (new).
**Produces:**
```csharp
public sealed class FileLink : IDisposable {
    public const int BlockBytes = 256 * 1024;
    // The reader. All throw IOException when the link is gone, the owner refuses, or no answer comes in time (list 60 s, block 15 s).
    public FileEntry[] List();
    public byte[] Read(int index, long offset, int count);
    // The owner. Runs until the link closes. An IOException or UnauthorizedAccessException from a delegate becomes a refusal; the link lives on.
    public void Serve(Func<byte[]> list, Func<int, long, int, byte[]> read);
}
// Session
public abstract Task<FileLink> OpenFilesAsync(long offer, CancellationToken ct);  // IOException after 10 s without a link
public event Action<long, FileLink>? FilesRequested;                              // the other machine wants to read; without a listener the link is closed
```
A request is a kind, index, offset and count; an answer is an i32 length, -1 for a refusal, then the bytes. `Serve` refuses a count above `BlockBytes`, a negative offset or index; the reader refuses an answer longer than it asked for (`MaxPacked` for a list).
The PC's `OpenFilesAsync` dials with `FilesHello(offer, 0)`. The laptop's sends `FilesWanted(offer, random token)` and waits for a `FilesHello` with that token; an unknown token closes the link. The listener accepts files only from the paired certificate and only on a direct connection.
- [ ] Tests, on `SessionTestBase`: both directions list and read 1 MB of random bytes; a refusal throws and the next read works; closing the owner in the middle of a read throws within 2 s; an unknown token is closed; an unpaired certificate and a tunnel connection are turned away; `KeyMsg` sent during a 50 MB read arrives before the read ends. They fail to build.
- [ ] Implement, tests pass, also `NetTests`, `RemoteNetTests` and `SessionTests`; commit.

### Task 3: Reading the copied files
**Files:** create `src/Connector.Platform/Clipboard/SharedFiles.cs`, `RemoteFiles.cs`; test `tests/Connector.Tests/SharedFilesTests.cs` (new).
**Produces:**
```csharp
public sealed class SharedFiles(IReadOnlyList<string> paths) : IDisposable {   // on the owner, one per link
    public IReadOnlyList<FileEntry> List();                    // walks folders now, parents before children; remembers the result for Read
    public byte[] Read(int index, long offset, int count);     // keeps the last file open
}
public sealed class RemoteFiles : IDisposable {                // on the reader, one per listing
    public RemoteFiles(FileLink link);                         // lists at once
    public IReadOnlyList<FileEntry> Files { get; }
    public Stream Open(int index);                             // seekable, one block buffered
    public bool IsBusy { get; }                                // a stream is open; disposing waits for the last one to close
}
```
Files are opened with `FileAccess.Read` and `FileShare.ReadWrite | FileShare.Delete`. When opening, a length or time other than the listed one is an `IOException`, and so is an end before the listed length. An unreadable folder fails the whole list. Two copied items with the same name (from a search result) fail the list as well.
- [ ] Tests over a real link: a folder with subfolders, an empty folder, an empty file and a 3 MB file arrives the same; a file made longer after listing throws; a file deleted after listing throws while the next one reads; a path of 260 characters fails the list; an index outside the list throws; when the link closes in the middle, `Stream.Read` throws and never returns 0. They fail to build.
- [ ] Implement, tests pass, commit.

### Task 4: Files on the Windows clipboard
**Files:** create `src/Connector.Platform/Clipboard/FileDataObject.cs`; modify `WindowsClipboard.cs`, `Native.cs`; tests `tests/Connector.Tests/FileDataObjectTests.cs` (new), `RealClipboardTests` in `ClipboardTests.cs`; modify `.github/workflows/build.yml` (that class now runs 3 tests).
**Produces**, on `IClipboard`:
```csharp
string[]? ReadFiles();                        // full paths; null when Read() has something, or none may be shared
void WriteFiles(Func<RemoteFiles> open, Action<Exception> failed);  // open is called when a program asks for the list
```
`FileDataObject` implements `IDataObject` and `IDataObjectAsyncCapability` and offers `FileGroupDescriptorW`, `FileContents` (`TYMED_ISTREAM`), `Preferred DropEffect` (copy) and the existing `Deskmate shared` mark. Descriptors carry attributes, size, write time and `FD_PROGRESSUI`. Asking for the descriptor lists anew unless the current `RemoteFiles` is busy or an asynchronous operation runs. A failed list calls `failed` and returns `E_FAIL`. A failed read returns `STG_E_READFAULT`.
The clipboard thread becomes STA with `OleInitialize`; `WriteFiles` uses `OleSetClipboard`, and `Dispose` clears the clipboard only if it still holds our object. `ReadFiles` uses `CF_HDROP` and honours the same private formats as `Read`.
- [ ] Tests without the clipboard: descriptors for a file, an empty file, a 5 GB file and a folder have the right names, sizes and flags; a stream returns the bytes and supports `Seek` and `Stat`; a failing source gives a failing HRESULT and not a short read; `EnumFormatEtc` lists the four formats.
- [ ] Explicit tests in `RealClipboardTests`: `Files_are_pasted_by_the_shell` puts a folder tree and a 20 MB file on the clipboard, has PowerShell paste with `(New-Object -ComObject Shell.Application).Namespace($dir).Self.InvokeVerb('paste')` and compares hashes (limit 30 s); `Copied_files_are_seen` uses `Set-Clipboard -Path` and expects `ReadFiles` to return the paths. These replace the clipboard of this machine: ask the user before running them here. CI runs them on every push.
- [ ] Implement, tests pass, commit. If the shell does not paste, stop and use superpowers:systematic-debugging rather than changing the approach.

### Task 5: Sharing files between machines
**Files:** modify `ClipboardSharing.cs`; tests in `ClipboardSharingTests` (the fake clipboard gains files).
**Consumes:** everything above. `ClipboardSharing` keeps the last offer (random id and paths), answers `FilesRequested`, and gains `event Action<string>? FilesFailed` with a Vietnamese sentence for the user.
- [ ] Tests: files copied on either machine can be read on the other; text copied afterwards replaces the offer, and the old id is refused; a paste that is running goes on after something new is copied; `ShareClipboard = false` on either machine stops offers, and turning it off on the owner refuses an offer already made; a third machine and a phone get no offer; after the link drops and comes back an offer still on the clipboard works; copying the same files twice within a second makes one offer; a failed list raises `FilesFailed`. They fail.
- [ ] Implement, tests pass, commit.

### Task 6: App, texts and checks
**Files:** modify `AppHost.cs`, `App.xaml.cs`, `Tray.cs`, `Views/PcPage.xaml`, `Views/LaptopPage.xaml`, `README.md`, `docs/superpowers/notes/two-machine-checks.md`.
- [ ] A failed paste shows a notification from the tray icon (`TaskbarIcon.ShowNotification`), such as "Không dán được file từ LAPTOP. Hãy kiểm tra hai máy còn kết nối rồi sao chép lại."
- [ ] Both cards say: "Sao chép chữ, ảnh hoặc file ở máy này rồi dán ở máy kia, và ngược lại. File được gửi khi bạn dán vào File Explorer. Mật khẩu mà trình quản lý mật khẩu đánh dấu riêng tư thì không được gửi."
- [ ] README: replace "Chưa chuyển được tệp" with how to do it, that it is only sent when pasted, that both machines must stay connected until it is done, that some programs do not accept it, and what is not there yet. Say in the update section that a phone must be updated too.
- [ ] Hand checks 57 to 62: a file and a folder each way; a 5 GB file while using the mouse and playing sound; cancelling; Wi-Fi off in the middle, which must leave no finished-looking file; a name that exists already; pasting with Deskmate as admin on both machines.
- [ ] Build the app, run the whole suite in parts and the explicit clipboard tests if the user agreed; commit.
