using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Forms = System.Windows.Forms;

/// <summary>Ties the key, the overlay, the settings and the icon by the clock together, until the user quits.</summary>
sealed class Program : Application
{
    const string Name = "Antigravity Call", InstanceId = "AntigravityCall", ShowSettingsId = "AntigravityCall.ShowSettings";
    const int GuardMs = 3000;

    readonly HotkeyListener listener;
    readonly Forms.NotifyIcon trayIcon;
    readonly Overlay overlay = new Overlay();
    SettingsWindow settings;
    int isToggling, presses;

    Program()
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        listener = new HotkeyListener(ToggleCall);
        trayIcon = BuildTrayIcon(ShowSettings, Shutdown);
        Exit += (sender, e) => trayIcon.Dispose();
    }

    /// <summary>Runs the program, or opens the settings of the one already running.</summary>
    [STAThread]
    static void Main()
    {
        bool isFirst;
        using (new Mutex(true, InstanceId, out isFirst))
        using (var showSettings = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSettingsId))
        {
            if (!isFirst) { showSettings.Set(); return; }
            var program = new Program();
            ThreadPool.RegisterWaitForSingleObject(showSettings, (state, isTimeout) => program.Dispatcher.BeginInvoke((Action)program.ShowSettings), null, Timeout.Infinite, false);
            program.Dispatcher.BeginInvoke((Action)program.Begin);
            program.Run();
        }
    }

    static Forms.NotifyIcon BuildTrayIcon(Action showSettings, Action quit)
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Settings", null, (sender, e) => showSettings());
        menu.Items.Add("Quit", null, (sender, e) => quit());
        var icon = new Forms.NotifyIcon { Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location), Text = Name, ContextMenuStrip = menu, Visible = true };
        icon.MouseClick += (sender, e) => { if (e.Button == Forms.MouseButtons.Left) showSettings(); };
        return icon;
    }

    static string Describe(bool? isStarted, long tookMs)
    {
        return isStarted == null ? "no call button found" : (isStarted.Value ? "call started, " : "call ended, ") + tookMs + " ms";
    }

    static void RecordLastRun(string outcome)
    {
        File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "last-run.txt"), outcome);
    }

    void Begin()
    {
        var hotkey = Settings.Hotkey;
        if (!listener.TryListen(hotkey)) Tell(hotkey.Label + " is already used by another program. Pick another key in the settings.");
        if (!Settings.HasHotkey) { Settings.Hotkey = hotkey; ShowSettings(); }
        CallAudio.Watch(levels => Dispatcher.BeginInvoke((Action)(() => overlay.Follow(levels))));
        Task.Run((Action)CallButton.WarmUp);
    }

    /// <remarks>Away from the window's thread, which draws the overlay meanwhile. A press during another is ignored.</remarks>
    void ToggleCall()
    {
        if (Interlocked.Exchange(ref isToggling, 1) == 1) return;
        Task.Run(() =>
        {
            try
            {
                var watch = Stopwatch.StartNew();
                var press = Interlocked.Increment(ref presses);
                var isInBackground = Settings.StartsInBackground;
                var guard = isInBackground ? FocusGuard.Start(CallButton.FindWindow()) : null;
                bool? isStarted = null;
                var outcome = "";
                try { isStarted = CallButton.Toggle(!isInBackground); }
                finally { if (guard != null) guard.StopAfter(GuardMs, sentBack => { if (press == presses) RecordLastRun(outcome + Environment.NewLine + "Antigravity sent back " + sentBack + " times"); }); }
                Dispatcher.BeginInvoke((Action)(() => ShowOutcome(isStarted)));
                outcome = (isInBackground ? "in background, " : "window shown, ") + Describe(isStarted, watch.ElapsedMilliseconds) + (isStarted == null ? Environment.NewLine + CallButton.Diagnose() : ", pressed \"" + CallButton.LastPressed + "\"");
                RecordLastRun(outcome);
            }
            catch (Exception error) { RecordLastRun("failed: " + error); }
            finally { Interlocked.Exchange(ref isToggling, 0); }
        });
    }

    void ShowOutcome(bool? isStarted)
    {
        if (isStarted == null) Tell("No call button in the Antigravity window. Open a conversation first.");
        else overlay.Expect(isStarted.Value);
    }

    void ShowSettings()
    {
        if (settings == null)
        {
            settings = new SettingsWindow(listener);
            settings.Closed += (sender, e) => settings = null;
            settings.Show();
        }
        if (settings.WindowState == WindowState.Minimized) settings.WindowState = WindowState.Normal;
        settings.Activate();
    }

    void Tell(string message)
    {
        trayIcon.ShowBalloonTip(5000, Name, message, Forms.ToolTipIcon.Warning);
    }
}
