using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

/// <summary>The choices of <see cref="Settings"/>; each change applies at once.</summary>
sealed class SettingsWindow : Window
{
    static readonly Brush Paper = Freeze(0x26, 0x26, 0x24), Raised = Freeze(0x36, 0x36, 0x33), Ink = Freeze(0xF5, 0xF4, 0xEF), Faint = Freeze(0xB0, 0xAE, 0xA5), Blue = Freeze(0x6A, 0xA9, 0xF4);

    readonly HotkeyListener listener;
    readonly Button keyButton;
    readonly TextBlock hint;
    bool isRecording;

    public SettingsWindow(HotkeyListener listener)
    {
        this.listener = listener;
        keyButton = BuildKeyButton();
        hint = new TextBlock { Foreground = Faint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), MinHeight = 36 };
        Title = "Antigravity Call";
        Background = Paper;
        Foreground = Ink;
        FontSize = 14;
        Width = 400;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Content = BuildContent(keyButton, hint,
            BuildBox("Start calls without opening the Antigravity window", Settings.StartsInBackground, isChecked => Settings.StartsInBackground = isChecked),
            BuildBox("Launch when Windows starts", Settings.LaunchesAtStartup, isChecked => Settings.LaunchesAtStartup = isChecked));
        keyButton.Click += (sender, e) => StartRecording();
        keyButton.LostKeyboardFocus += (sender, e) => { if (isRecording) StopRecording(Settings.Hotkey); };
        ShowHotkey(Settings.Hotkey, "Press it anywhere to start a call, and again to end it.");
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (!isRecording) { base.OnPreviewKeyDown(e); return; }
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (IsModifier(key)) return;
        var pressed = new Hotkey(Keyboard.Modifiers, key);
        if (key == Key.Escape && pressed.Modifiers == ModifierKeys.None) StopRecording(Settings.Hotkey);
        else if (!pressed.IsSafe) hint.Text = pressed.Label + " is used for typing: hold Ctrl or Alt with it.";
        else StopRecording(pressed);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (isRecording) StopRecording(Settings.Hotkey);
        base.OnClosed(e);
    }

    static Brush Freeze(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }

    static bool IsModifier(Key key)
    {
        return (key >= Key.LeftShift && key <= Key.RightAlt) || key == Key.LWin || key == Key.RWin;
    }

    static Button BuildKeyButton()
    {
        var frame = new FrameworkElementFactory(typeof(Border));
        frame.SetValue(Border.BackgroundProperty, Raised);
        frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        frame.SetValue(Border.BorderThicknessProperty, new Thickness(1.5));
        frame.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        var label = new FrameworkElementFactory(typeof(ContentPresenter));
        label.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        label.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        frame.AppendChild(label);
        return new Button { Height = 44, FontSize = 16, Foreground = Ink, BorderBrush = Raised, Cursor = Cursors.Hand, Template = new ControlTemplate(typeof(Button)) { VisualTree = frame } };
    }

    static CheckBox BuildBox(string label, bool isChecked, Action<bool> save)
    {
        var box = new CheckBox { Content = label, Foreground = Ink, IsChecked = isChecked, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };
        box.Checked += (sender, e) => save(true);
        box.Unchecked += (sender, e) => save(false);
        return box;
    }

    static UIElement BuildContent(Button keyButton, TextBlock hint, params CheckBox[] boxes)
    {
        var column = new StackPanel { Margin = new Thickness(24, 20, 24, 24) };
        column.Children.Add(new TextBlock { Text = "Call key", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        column.Children.Add(keyButton);
        column.Children.Add(hint);
        foreach (var box in boxes) column.Children.Add(box);
        return column;
    }

    void StartRecording()
    {
        isRecording = true;
        listener.Release();
        keyButton.Content = "Press a key…";
        keyButton.BorderBrush = Blue;
        hint.Text = "A key alone, such as Page Up or F9, or with Ctrl, Alt or Shift. Esc to cancel.";
        keyButton.Focus();
    }

    void StopRecording(Hotkey chosen)
    {
        isRecording = false;
        if (listener.TryListen(chosen))
        {
            Settings.Hotkey = chosen;
            ShowHotkey(chosen, "Press it anywhere to start a call, and again to end it.");
            return;
        }
        listener.TryListen(Settings.Hotkey);
        ShowHotkey(Settings.Hotkey, chosen.Label + " is already used by another program: pick another key.");
    }

    void ShowHotkey(Hotkey hotkey, string message)
    {
        keyButton.Content = hotkey.Label;
        keyButton.BorderBrush = Raised;
        AutomationProperties.SetName(keyButton, "Call key: " + hotkey.Label);
        hint.Text = message;
    }
}
