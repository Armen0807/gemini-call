using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;

/// <summary>The call button of the session shown in the Claude app, pressed through UI Automation.</summary>
/// <remarks>Buttons are found by their English or French names: change them here if the app renames them.</remarks>
static class CallButton
{
    static readonly string[] EndNames = { "End Voice mode", "Stop Voice mode", "End voice call", "End call", "Leave Voice mode", "Close Voice mode", "Hang up", "Terminer l'appel", "Terminer l\u2019appel", "Mettre fin \u00e0 l'appel", "Mettre fin \u00e0 l\u2019appel", "Raccrocher" };
    static readonly string[] StartNames = { "Start Voice mode", "Start voice mode", "Use voice mode", "D\u00e9marrer le mode vocal", "Utiliser le mode vocal", "Activer le mode vocal" };
    static readonly Regex VoiceWords = new Regex("voi|voc|call|appel|talk|parle|micro|dict|audio|raccroch|hang", RegexOptions.IgnoreCase);
    static readonly string[] MicrophoneNames = { "Mute microphone", "Unmute microphone", "Mute", "Unmute", "D\u00e9sactiver le microphone", "R\u00e9activer le microphone", "Activer le microphone" };
    /// <summary>What an end button may be called when it sits next to the microphone button, the likeliest first.</summary>
    static readonly Regex[] EndWords =
    {
        new Regex("^(end|stop|hang|leave|close|terminer|raccrocher|mettre fin|fin de)\\b", RegexOptions.IgnoreCase),
        new Regex("^quitter( (l['\u2019]appel|la session|le mode).*)?$", RegexOptions.IgnoreCase),
        new Regex("^(arr\u00eater|stop)$", RegexOptions.IgnoreCase)
    };
    const string App = @"C:\Users\armen\AppData\Local\Programs\antigravity\Antigravity.exe";
    const int TimeoutMs = 15000, BackgroundTimeoutMs = 5000, RetryMs = 50;
    const int SW_RESTORE = 9;

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);

    static readonly Condition StartOrEnd = new AndCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
        new PropertyCondition(AutomationElement.IsEnabledProperty, true),
        new OrCondition(StartNames.Concat(EndNames).Select(name => (Condition)new PropertyCondition(AutomationElement.NameProperty, name, PropertyConditionFlags.IgnoreCase)).ToArray()));

    static readonly Condition EnabledButton = new AndCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
        new PropertyCondition(AutomationElement.IsEnabledProperty, true));

    static readonly Condition Microphone = new AndCondition(EnabledButton,
        new OrCondition(MicrophoneNames.Select(name => (Condition)new PropertyCondition(AutomationElement.NameProperty, name, PropertyConditionFlags.IgnoreCase)).ToArray()));

    static readonly TreeWalker PageOf = new TreeWalker(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document));

    /// <summary>The name of the last button pressed.</summary>
    public static string LastPressed { get; private set; }

    /// <summary>Makes the app list its buttons, which is slow the first time only.</summary>
    public static void WarmUp()
    {
        FindButton(FindWindow());
    }

    /// <summary>Ends the call in progress, leaving the windows as they are; else starts one.</summary>
    /// <param name="isAppShown">Whether starting a call brings the app to the front. An app without a window is shown either way.</param>
    /// <returns>Whether a call was started, rather than ended; null when no button showed up in time.</returns>
    public static bool? Toggle(bool isAppShown)
    {
        var watch = Stopwatch.StartNew();
        var isShown = false;
        while (watch.ElapsedMilliseconds < (isAppShown || isShown ? TimeoutMs : BackgroundTimeoutMs))
        {
            var window = FindWindow();
            try
            {
                var button = FindFreshButton(window);
                var isInCall = button != null && IsEnd(button);
                var needsApp = isAppShown || window == IntPtr.Zero;
                if (!isInCall && !isShown && needsApp) { ShowApp(window); isShown = true; }
                if (button != null)
                {
                    LastPressed = button.Current.Name;
                    ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                    return !isInCall;
                }
            }
            catch (ElementNotAvailableException) { /* WARNING: the page redraws at any time; look again */ }
            Thread.Sleep(RetryMs);
        }
        return null;
    }

    /// <summary>What the app shows when no button was found: its processes, and the names of its buttons about voice only.</summary>
    public static string Diagnose()
    {
        var text = new StringBuilder();
        foreach (var process in Process.GetProcessesByName("Antigravity"))
            using (process)
            {
                try { if (process.MainWindowHandle != IntPtr.Zero) text.AppendLine("window of " + process.MainModule.FileName); }
                catch (Exception error) { text.AppendLine("unreadable process: " + error.Message); }
            }
        var window = FindWindow();
        text.AppendLine("window used: " + (window != IntPtr.Zero));
        if (window == IntPtr.Zero) return text.ToString();
        var buttons = AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
        text.AppendLine("buttons: " + buttons.Count);
        foreach (AutomationElement button in buttons)
        {
            try { if (VoiceWords.IsMatch(button.Current.Name)) text.AppendLine("- \"" + button.Current.Name + "\" enabled=" + button.Current.IsEnabled); }
            catch (ElementNotAvailableException) { /* gone meanwhile */ }
        }
        var level = 0;
        foreach (var group in ListGroupsAroundMicrophone(AutomationElement.FromHandle(window)))
        {
            level++;
            foreach (AutomationElement button in group.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)))
            {
                try { text.AppendLine("near microphone, level " + level + ": \"" + button.Current.Name + "\" id=" + button.Current.AutomationId + " enabled=" + button.Current.IsEnabled); }
                catch (ElementNotAvailableException) { /* gone meanwhile */ }
            }
        }
        return text.ToString();
    }

    /// <summary>The window of the app; zero without one.</summary>
    public static IntPtr FindWindow()
    {
        foreach (var process in Process.GetProcessesByName("Antigravity"))
            using (process)
            {
                try { if (process.MainWindowHandle != IntPtr.Zero) return process.MainWindowHandle; }
                catch (Exception) { /* WARNING: it may end meanwhile, or not be ours to read */ }
            }
        return IntPtr.Zero;
    }

    /// <summary>The button as it is now: while the window is minimized or covered, the app goes on listing the one from before.</summary>
    /// <remarks>The new one is known by agreeing with the microphone. They may never agree, as during dictation: the wait is short.</remarks>
    static AutomationElement FindFreshButton(IntPtr window)
    {
        var button = FindButton(window);
        if (button != null) return button;
        RefreshPage(window);
        Thread.Sleep(50);
        return FindButton(window);
    }

    /// <summary>Asks the page to scroll to itself: nothing moves, but the app lists its buttons anew.</summary>
    static void Refresh(AutomationElement page)
    {
        object scroll;
        if (page != null && page.TryGetCurrentPattern(ScrollItemPattern.Pattern, out scroll)) ((ScrollItemPattern)scroll).ScrollIntoView();
    }

    /// <summary>The same when no button is listed, as may happen to a window minimized for long.</summary>
    static void RefreshPage(IntPtr window)
    {
        if (window == IntPtr.Zero) return;
        try { Refresh(AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document))); }
        catch (InvalidOperationException) { /* WARNING: the page may not be ready to scroll */ }
    }

    static bool IsEnd(AutomationElement button)
    {
        return !StartNames.Contains(button.Current.Name, StringComparer.OrdinalIgnoreCase);
    }

    static AutomationElement FindButton(IntPtr window)
    {
        if (window == IntPtr.Zero) return null;
        try
        {
            var root = AutomationElement.FromHandle(window);
            return root.FindFirst(TreeScope.Descendants, StartOrEnd) ?? FindEndByMicrophone(root);
        }
        catch (ElementNotAvailableException) { return null; }
    }

    /// <summary>The end button by its place, for when its name is not a known one: the closest to the microphone button that reads like an end.</summary>
    static AutomationElement FindEndByMicrophone(AutomationElement root)
    {
        foreach (var group in ListGroupsAroundMicrophone(root))
        {
            var buttons = group.FindAll(TreeScope.Descendants, EnabledButton).Cast<AutomationElement>().ToArray();
            foreach (var words in EndWords)
            {
                var end = buttons.FirstOrDefault(button => words.IsMatch(button.Current.Name));
                if (end != null) return end;
            }
        }
        return null;
    }

    /// <summary>What holds the microphone button, from the closest out, within its part of the page.</summary>
    static IEnumerable<AutomationElement> ListGroupsAroundMicrophone(AutomationElement root)
    {
        const int levels = 5;
        var group = root.FindFirst(TreeScope.Descendants, Microphone);
        for (var i = 0; i < levels && group != null; i++)
        {
            group = TreeWalker.ControlViewWalker.GetParent(group);
            if (group == null || group.Current.ControlType == ControlType.Document) yield break;
            yield return group;
        }
    }

    static void ShowApp(IntPtr window)
    {
        if (window == IntPtr.Zero) { Process.Start(App); return; }
        if (IsIconic(window)) ShowWindow(window, SW_RESTORE);
        SetForegroundWindow(window);
    }
}
