using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

/// <summary>Keeps the window the user works in at the front while a call starts or ends in the background.</summary>
/// <remarks>The Claude app may put itself forward when a call starts. A click, Alt or Windows means the user is changing windows: then this stops.</remarks>
sealed class FocusGuard
{
    const int SW_SHOWMINNOACTIVE = 7, EveryMs = 10, LongestMs = 20000;
    const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010;
    static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
    static readonly int[] UserKeys = { 0x01 /* left button */, 0x02 /* right button */, 0x12 /* Alt */, 0x5B, 0x5C /* Windows */ };

    readonly IntPtr app, working;
    readonly uint appProcess;
    readonly bool wasMinimized;
    readonly DateTime latest = DateTime.UtcNow.AddMilliseconds(LongestMs);
    readonly object key = new object();
    DateTime until = DateTime.MaxValue;
    Action<int> whenDone;

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsGUIThread(bool convert);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

    FocusGuard(IntPtr app, IntPtr working)
    {
        this.app = app;
        this.working = working;
        wasMinimized = IsIconic(app);
        GetWindowThreadProcessId(app, out appProcess);
    }

    /// <summary>Starts guarding the window at the front now.</summary>
    /// <returns>Null when there is nothing to guard: no app window, or the app is already at the front.</returns>
    public static FocusGuard Start(IntPtr app)
    {
        var working = GetForegroundWindow();
        if (app == IntPtr.Zero || working == IntPtr.Zero) return null;
        var guard = new FocusGuard(app, working);
        if (guard.IsApp(working)) return null;
        new Thread(guard.Run) { IsBackground = true, Name = "Focus guard" }.Start();
        return guard;
    }

    /// <summary>Guards for a little longer, then tells how many times the app was sent back.</summary>
    public void StopAfter(int ms, Action<int> report)
    {
        lock (key)
        {
            whenDone = report;
            until = DateTime.UtcNow.AddMilliseconds(ms);
        }
    }

    void Run()
    {
        var sentBack = 0;
        IsGUIThread(true);
        var watched = UserKeys.Where(userKey => !IsHeld(userKey)).ToArray(); // the call key may itself hold Alt or Windows
        while (!IsOver() && !watched.Any(IsHeld))
        {
            if (IsApp(GetForegroundWindow()) || (wasMinimized && !IsIconic(app))) { SendBack(); sentBack++; }
            Thread.Sleep(EveryMs);
        }
        while (!IsOver()) Thread.Sleep(EveryMs);
        Action<int> report;
        lock (key) report = whenDone;
        try { if (report != null) report(sentBack); }
        catch (Exception) { /* WARNING: a note that cannot be written must not end the program */ }
    }

    bool IsOver()
    {
        lock (key) return DateTime.UtcNow > until || DateTime.UtcNow > latest;
    }

    static bool IsHeld(int userKey)
    {
        return (GetAsyncKeyState(userKey) & 0x8000) != 0;
    }

    bool IsApp(IntPtr window)
    {
        uint process;
        return window != IntPtr.Zero && GetWindowThreadProcessId(window, out process) != 0 && process == appProcess;
    }

    void SendBack()
    {
        if (wasMinimized) ShowWindow(app, SW_SHOWMINNOACTIVE);
        else SetWindowPos(app, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        if (!IsWindow(working)) return;
        SetForegroundWindow(working);
        var front = GetForegroundWindow();
        if (!IsApp(front)) return;
        /* Windows lets a program change the front window only when it shares the input of the one that has it. */
        uint process;
        var thread = GetWindowThreadProcessId(front, out process);
        var mine = GetCurrentThreadId();
        if (!AttachThreadInput(mine, thread, true)) return;
        try
        {
            if (wasMinimized) ShowWindow(app, SW_SHOWMINNOACTIVE);
            else SetWindowPos(app, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            SetForegroundWindow(working);
        }
        finally { AttachThreadInput(mine, thread, false); }
    }
}
