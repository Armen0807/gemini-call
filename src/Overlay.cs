using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

/// <summary>A small pill at the bottom of the main screen, there during a call: its bars follow your voice in blue and Claude's in orange.</summary>
/// <remarks>Clicks go through it, and it never takes the focus.</remarks>
sealed class Overlay : Window
{
    const double BarWidth = 4, BarGap = 4, ShortestBar = 4, TallestBar = 24, FadeMs = 220, SlideBy = 12;
    const int GWL_EXSTYLE = -20, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x8000000;
    static readonly double[] BarWeights = { 0.55, 0.85, 1.0, 0.8, 0.5 };
    static readonly Color YourColor = Color.FromRgb(0x6A, 0xA9, 0xF4), ClaudeColor = Color.FromRgb(0xE0, 0x82, 0x5F);

    readonly Rectangle[] bars;
    readonly SolidColorBrush barBrush = new SolidColorBrush(YourColor);
    readonly TranslateTransform slide = new TranslateTransform(0, SlideBy);
    Levels levels;
    bool isShown;
    bool? expected;
    DateTime expectedUntil;
    double loudness, claudeShare;
    TimeSpan lastFrame;

    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr window, int index, int value);

    public Overlay()
    {
        bars = BarWeights.Select(weight => BuildBar(barBrush)).ToArray();
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = 84;
        Height = 60;
        Opacity = 0;
        Content = BuildPill(bars, slide);
    }

    /// <summary>Shows the levels of the call now; null when there is none, which hides the pill.</summary>
    public void Follow(Levels current)
    {
        levels = current;
        if (expected == (current != null) || DateTime.UtcNow > expectedUntil) expected = null;
        SetShown(expected ?? current != null);
    }

    /// <summary>Shows or hides the pill at once: the app takes a moment to open or close the microphone.</summary>
    /// <remarks>What <see cref="Follow"/> hears decides again as soon as it agrees, or after a few seconds if it never does.</remarks>
    public void Expect(bool isInCall)
    {
        const int patienceSeconds = 8;
        expected = isInCall;
        expectedUntil = DateTime.UtcNow.AddSeconds(patienceSeconds);
        SetShown(isInCall);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var window = new WindowInteropHelper(this).Handle;
        SetWindowLong(window, GWL_EXSTYLE, GetWindowLong(window, GWL_EXSTYLE) | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    /// <summary>How tall a peak draws the bars, 0 to 1: decibels, with the noise of a quiet room at 0.</summary>
    public static double CalcLoudness(double peak)
    {
        const double quietDb = -36, rangeDb = 30;
        return peak <= 0 ? 0 : Math.Max(0, Math.Min(1, (20 * Math.Log10(peak) - quietDb) / rangeDb));
    }

    static double CalcBarHeight(double loudness, double weight, int index, double seconds)
    {
        var wave = 0.5 + 0.5 * Math.Sin(seconds * 2.6 - index * 0.8);
        var flutter = 0.7 + 0.3 * Math.Sin(seconds * 13 + index * 1.9);
        return ShortestBar + (TallestBar - ShortestBar) * Math.Min(1, 0.14 * wave + loudness * weight * flutter);
    }

    static double Approach(double current, double target, double perSecond, double seconds)
    {
        return current + (target - current) * (1 - Math.Exp(-perSecond * seconds));
    }

    static Color Mix(Color from, Color to, double share)
    {
        Func<byte, byte, byte> blend = (a, b) => (byte)(a + (b - a) * share);
        return Color.FromRgb(blend(from.R, to.R), blend(from.G, to.G), blend(from.B, to.B));
    }

    static Rectangle BuildBar(Brush brush)
    {
        return new Rectangle { Width = BarWidth, Height = ShortestBar, RadiusX = BarWidth / 2, RadiusY = BarWidth / 2, Fill = brush, Margin = new Thickness(BarGap / 2, 0, BarGap / 2, 0), VerticalAlignment = VerticalAlignment.Center };
    }

    static UIElement BuildPill(Rectangle[] bars, Transform transform)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var bar in bars) row.Children.Add(bar);
        return new Border
        {
            Width = 72, Height = 40, CornerRadius = new CornerRadius(20), Child = row, RenderTransform = transform,
            Background = new SolidColorBrush(Color.FromArgb(0xEB, 0x26, 0x26, 0x24)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1)
        };
    }

    void SetShown(bool shouldShow)
    {
        if (shouldShow == isShown) return;
        isShown = shouldShow;
        if (shouldShow) Appear();
        else Disappear();
    }

    void Appear()
    {
        Left = SystemParameters.WorkArea.Left + (SystemParameters.WorkArea.Width - Width) / 2;
        Top = SystemParameters.WorkArea.Bottom - Height - 8;
        Show();
        CompositionTarget.Rendering -= DrawFrame;
        CompositionTarget.Rendering += DrawFrame;
        Fade(1, 0, null);
    }

    void Disappear()
    {
        Fade(0, SlideBy, (sender, e) =>
        {
            if (isShown) return;
            CompositionTarget.Rendering -= DrawFrame;
            Hide();
        });
    }

    void Fade(double opacity, double offset, EventHandler whenDone)
    {
        var duration = TimeSpan.FromMilliseconds(FadeMs);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var fade = new DoubleAnimation(opacity, duration) { EasingFunction = ease };
        if (whenDone != null) fade.Completed += whenDone;
        BeginAnimation(OpacityProperty, fade);
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(offset, duration) { EasingFunction = ease });
    }

    void DrawFrame(object sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        var elapsed = Math.Min(0.1, (now - lastFrame).TotalSeconds);
        if (elapsed <= 0) return;
        lastFrame = now;
        var you = levels == null ? 0 : CalcLoudness(levels.You);
        var claude = levels == null ? 0 : CalcLoudness(levels.Claude);
        var target = Math.Max(you, claude);
        loudness = Approach(loudness, target, target > loudness ? 30 : 9, elapsed);
        if (target > 0) claudeShare = Approach(claudeShare, claude > 0 ? 1 : 0, 10, elapsed);
        barBrush.Color = Mix(YourColor, ClaudeColor, claudeShare);
        for (var i = 0; i < bars.Length; i++) bars[i].Height = CalcBarHeight(loudness, BarWeights[i], i, now.TotalSeconds);
    }
}
