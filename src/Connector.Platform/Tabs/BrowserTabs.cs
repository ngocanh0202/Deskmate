using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Connector.Core;
using Connector.Platform.Input;
using Connector.Platform.Os;
using Interop.UIAutomationClient;
using Microsoft.Win32;
using static Connector.Platform.Native;

namespace Connector.Platform.Tabs;

/// <summary>Finds, opens and closes tabs of the browsers on this machine, through what they tell screen readers.</summary>
public sealed unsafe partial class BrowserTabs : IBrowserTabs
{
    const int TypeButton = 50000, TypeEdit = 50004, TypeMenuItem = 50011, TypeTabItem = 50019, TypeDocument = 50030;
    const int PropertyType = 30003, PropertyName = 30005, PatternInvoke = 10000, PatternValue = 10002, PatternSelectionItem = 10010;
    static readonly HashSet<string> Known = new(["msedge", "chrome", "firefox", "brave", "opera", "vivaldi"], StringComparer.OrdinalIgnoreCase);

    IUIAutomation? _automation;
    IUIAutomationCondition _any = null!, _button = null!;
    IUIAutomationCacheRequest _basics = null!;

    public nint Front => GetForegroundWindow();
    public PointI Cursor => GetCursorPos(out var p) ? new(p.X, p.Y) : default;

    internal IUIAutomation Automation()
    {
        if (_automation is not null) return _automation;
        var a = new CUIAutomation8Class();
        a.AutoSetFocus = 0; // looking must not bring windows to the front
        a.ConnectionTimeout = 1000; a.TransactionTimeout = 2000;
        _any = a.CreateTrueCondition();
        _button = a.CreatePropertyCondition(PropertyType, TypeButton);
        _basics = a.CreateCacheRequest();
        _basics.AddProperty(PropertyType); _basics.AddProperty(PropertyName);
        return _automation = a;
    }

    public void Prepare() => Automation();

    public BrowserTab? At(PointI p, nint before, Func<bool> wanted)
    {
        try
        {
            nint window = GetAncestor(WindowFromPoint(new() { X = p.X, Y = p.Y }), 2);
            if (BrowserOf(window) is not { } browser || IsPrivate(Title(window))) return null;
            var a = Automation();
            if (IsMarkedPrivate(window)) return null;
            var under = a.ElementFromPointBuildCache(new tagPOINT { x = p.X, y = p.Y }, _basics);
            if (under.CachedControlType is not TypeTabItem and not TypeButton) under = a.ControlViewWalker.GetParentElementBuildCache(under, _basics);
            // Web pages can have things called tabs too, but those are inside the page and not among the parts.
            int index = under?.CachedControlType == TypeTabItem ? Parts(window).Tabs.FindIndex(t => a.CompareElements(t, under) != 0) : -1;

            // The press has just selected the tab, so its page may still be on its way.
            for (var since = Stopwatch.StartNew(); since.ElapsedMilliseconds < 1500 && wanted(); Thread.Sleep(50))
            {
                // Some browsers give a dragged tab a window of its own at once. Then that is the tab, whatever is at the point by now.
                nint front = GetForegroundWindow();
                bool torn = front != window && front != before && BrowserOf(front) == browser;
                var (tabs, pages) = Parts(torn ? front : window);
                if (torn ? tabs.Count != 1 : index < 0) continue;
                string name = torn ? tabs[0].CachedName : under!.CachedName;
                var address = pages.Select(d => Address(d, name)).FirstOrDefault(u => u is not null);
                if (address is not null && GetForegroundWindow() == front) return new(browser, address, name, window, torn ? -1 : index);
            }
        }
        catch (Exception e) when (IsGone(e)) { }
        return null;
    }

    /// <summary>Chrome leaves its "(Incognito)", in the user's language, out of the window's title and only tells screen readers, one level down.</summary>
    internal bool IsMarkedPrivate(nint window)
    {
        var root = Automation().ElementFromHandle(window);
        string title = root.CurrentName ?? "";
        var parts = root.FindAllBuildCache(TreeScope.TreeScope_Children, _any, _basics);
        for (int i = 0; i < parts.Length; i++)
            if (parts.GetElement(i).CachedName is { Length: > 0 } name && (IsPrivate(name) || AddsRemark(title, name))) return true;
        return IsPrivate(title);
    }

    internal static bool AddsRemark(string title, string name) => title.Length > 0 && name.StartsWith(title + " (", StringComparison.Ordinal);

    /// <summary>The address of a web page if it belongs to that tab.</summary>
    static string? Address(IUIAutomationElement page, string tab) =>
        page.GetCurrentPattern(PatternValue) is IUIAutomationValuePattern v && v.CurrentValue is { Length: > 0 } address
        && Uri.TryCreate(address, UriKind.Absolute, out var url) && TabSharing.IsWebPage(url)
        && (Belongs(tab, page.CachedName) || address.Contains("://" + tab, StringComparison.OrdinalIgnoreCase)) ? address : null;

    public void Close(BrowserTab tab)
    {
        for (var since = Stopwatch.StartNew(); since.ElapsedMilliseconds < 4000; Thread.Sleep(100))
            try
            {
                if (BrowserOf(tab.Window) != tab.Browser) return;
                var tabs = Parts(tab.Window).Tabs;
                // The one that was dragged is most likely back in its place. Others with a similar name come after.
                foreach (var it in tabs.Where((t, i) => i == tab.Index || Belongs(t.CachedName, Title(tab.Name)) || Belongs(tab.Name, Title(t.CachedName)))
                    .OrderBy(t => tab.Index < 0 || tab.Index >= tabs.Count || t != tabs[tab.Index]))
                    if (Shows(it, tab)) { Press(it); return; }
            }
            catch (Exception e) when (IsGone(e)) { }

        static string Title(string name) => MemoryUse().Replace(name, "");
    }

    /// <summary>Selects the tab and makes sure that it shows the page that was sent. A name alone is not enough to close anything.</summary>
    bool Shows(IUIAutomationElement it, BrowserTab tab)
    {
        (it.GetCurrentPattern(PatternSelectionItem) as IUIAutomationSelectionItemPattern)?.Select();
        for (var since = Stopwatch.StartNew(); since.ElapsedMilliseconds < 500; Thread.Sleep(50))
            if (Parts(tab.Window).Pages.Any(d => Address(d, it.CurrentName) == tab.Url)) return true;
        return false;
    }

    void Press(IUIAutomationElement it)
    {
        var buttons = it.FindAll(TreeScope.TreeScope_Descendants, _button);
        if (buttons.Length > 0) (buttons.GetElement(buttons.Length - 1).GetCurrentPattern(PatternInvoke) as IUIAutomationInvokePattern)?.Invoke();
    }

    /// <summary>The tabs and pages of a browser window, without looking inside the pages.</summary>
    internal (List<IUIAutomationElement> Tabs, List<IUIAutomationElement> Pages) Parts(nint window)
    {
        List<IUIAutomationElement> tabs = [], pages = [];
        var next = new Queue<IUIAutomationElement>([Automation().ElementFromHandle(window)]);
        while (next.TryDequeue(out var e))
        {
            var children = e.FindAllBuildCache(TreeScope.TreeScope_Children, _any, _basics);
            for (int i = 0; i < children.Length; i++)
            {
                var c = children.GetElement(i);
                switch (c.CachedControlType)
                {
                    case TypeTabItem: tabs.Add(c); break;
                    case TypeDocument: pages.Add(c); break;
                    case TypeButton or TypeEdit or TypeMenuItem: break;
                    default: next.Enqueue(c); break;
                }
            }
        }
        return (tabs, pages);
    }

    static bool IsGone(Exception e) => e is COMException or TimeoutException or InvalidOperationException or ArgumentException or UnauthorizedAccessException;

    /// <summary>The program name when this is the main window of a browser we know.</summary>
    internal static string? BrowserOf(nint window)
    {
        var name = stackalloc char[64];
        if (window == 0 || new string(name, 0, GetClassName(window, name, 64)) is not ("Chrome_WidgetWin_1" or "MozillaWindowClass")) return null;
        GetWindowThreadProcessId(window, out uint pid);
        try { using var p = Process.GetProcessById((int)pid); return Known.TryGetValue(p.ProcessName, out var known) ? known : null; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return null; }
    }

    internal static string Title(nint window)
    {
        var text = stackalloc char[1024];
        return new(text, 0, GetWindowText(window, text, 1024));
    }

    [GeneratedRegex(@"InPrivate|Incognito|Private Browsing|Ẩn danh|riêng tư|シークレット|プライベート|Chrome \(", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PrivateWords();
    [GeneratedRegex(@" - [^-]*\d[^-]*(MB|GB|KB)$")] private static partial Regex MemoryUse();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();

    /// <summary>A private window's pages must not end up in the other machine's history.</summary>
    internal static bool IsPrivate(string windowTitle)
    {
        int end = windowTitle.LastIndexOfAny(['-', '\u2014']); // only the part the browser adds, not the page's title
        return PrivateWords().IsMatch(end < 0 ? windowTitle : windowTitle[Math.Max(0, windowTitle.LastIndexOf('[', end) is var b and >= 0 ? b : end)..]);
    }

    /// <summary>Browsers put remarks after the title in a tab's name, such as its memory use.</summary>
    internal static bool Belongs(string tab, string page)
    {
        (tab, page) = (Spaces().Replace(tab, " ").Trim(), Spaces().Replace(page, " ").Trim());
        return page.Length > 0 && tab.StartsWith(page, StringComparison.Ordinal) && (tab.Length == page.Length || tab[page.Length] is ' ' or ',');
    }

    public bool Open(string browser, Uri url)
    {
        string? program = Known.TryGetValue(browser, out var known) ? ProgramPath(known) : null;
        // Windows only lets a program come to the front after input from the one that starts it.
        new WindowsInputSink(InputHook.Own).Send(new() { Type = INPUT_MOUSE });
        AllowSetForegroundWindow(uint.MaxValue);
        try
        {
            if (Elevation.IsElevated) return StartAsUser(program ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), url.AbsoluteUri);
            var start = program is null ? new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true } : new ProcessStartInfo(program, (string[])[url.AbsoluteUri]) { UseShellExecute = false };
            using var p = Process.Start(start);
            return true;
        }
        catch (Exception e) when (e is Win32Exception or FileNotFoundException) { return false; }
    }

    internal static string? ProgramPath(string browser)
    {
        foreach (var root in (RegistryKey[])[Registry.CurrentUser, Registry.LocalMachine])
        {
            using var key = root.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{browser}.exe");
            if (key?.GetValue(null) is string s && File.Exists(s = s.Trim('"'))) return s;
        }
        return null;
    }

    /// <summary>A browser must not get this app's admin rights, so it is started with those of the desktop.</summary>
    static bool StartAsUser(string program, string address)
    {
        const uint queryInformation = 0x1000, duplicate = 2, query = 8, assignPrimary = 1, adjustDefault = 0x80, adjustSession = 0x100;
        GetWindowThreadProcessId(GetShellWindow(), out uint pid);
        if (pid == 0) return false;
        using var shell = OpenProcess(queryInformation, false, pid);
        if (shell.IsInvalid || !OpenProcessToken(shell, duplicate, out var token)) return false;
        using (token)
        {
            if (!DuplicateTokenEx(token, query | duplicate | assignPrimary | adjustDefault | adjustSession, 0, 2, 1, out var copy)) return false;
            using (copy)
                fixed (char* application = program, line = $"\"{program}\" \"{address}\"\0") // an escaped address has no quotes
                {
                    var startup = new STARTUPINFO { Size = sizeof(STARTUPINFO) };
                    if (!CreateProcessWithTokenW(copy, 0, application, line, 0, 0, null, in startup, out var made)) return false;
                    CloseHandle(made.Process); CloseHandle(made.Thread);
                    return true;
                }
        }
    }
}
