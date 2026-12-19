using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

/// <summary>A key, alone or with Ctrl, Alt, Shift or Windows.</summary>
sealed class Hotkey
{
    static readonly HashSet<Key> AloneKeys = new HashSet<Key>(Enumerable.Range((int)Key.F1, 24).Select(key => (Key)key).Concat(new[]
    {
        Key.PageUp, Key.PageDown, Key.Home, Key.End, Key.Insert, Key.Pause, Key.Scroll, Key.PrintScreen,
        Key.MediaPlayPause, Key.MediaStop, Key.MediaNextTrack, Key.MediaPreviousTrack, Key.SelectMedia
    }));
    static readonly Dictionary<Key, string> Names = new Dictionary<Key, string>
    {
        { Key.PageUp, "Page Up" }, { Key.PageDown, "Page Down" }, { Key.Return, "Enter" }, { Key.Back, "Backspace" }, { Key.PrintScreen, "Print Screen" }, { Key.Scroll, "Scroll Lock" }
    };

    public static readonly Hotkey Default = new Hotkey(ModifierKeys.None, Key.PageDown);

    public Hotkey(ModifierKeys modifiers, Key key)
    {
        Modifiers = modifiers;
        Key = key;
    }

    public ModifierKeys Modifiers { get; private set; }
    public Key Key { get; private set; }

    /// <summary>Whether taking the key from every app leaves them usable: one that types needs Ctrl, Alt or Windows.</summary>
    public bool IsSafe { get { return (Modifiers & ~ModifierKeys.Shift) != 0 || AloneKeys.Contains(Key); } }

    /// <summary>The key as a person reads it, such as "Ctrl + Alt + Page Up".</summary>
    public string Label
    {
        get
        {
            var held = new[] { ModifierKeys.Control, ModifierKeys.Alt, ModifierKeys.Shift, ModifierKeys.Windows }.Where(modifier => Modifiers.HasFlag(modifier));
            return string.Join(" + ", held.Select(modifier => modifier == ModifierKeys.Control ? "Ctrl" : modifier.ToString()).Concat(new[] { ToName(Key) }));
        }
    }

    /// <summary>The key as it is saved; <see cref="FromText"/> reads it back.</summary>
    public string ToText()
    {
        return (int)Modifiers + " " + KeyInterop.VirtualKeyFromKey(Key);
    }

    /// <returns>The key saved as <paramref name="text"/>; null when it is not one.</returns>
    public static Hotkey FromText(string text)
    {
        int modifiers, virtualKey;
        var parts = (text ?? "").Split(' ');
        if (parts.Length != 2 || !int.TryParse(parts[0], out modifiers) || !int.TryParse(parts[1], out virtualKey)) return null;
        var key = KeyInterop.KeyFromVirtualKey(virtualKey);
        return key == Key.None ? null : new Hotkey((ModifierKeys)modifiers, key);
    }

    static string ToName(Key key)
    {
        string name;
        if (Names.TryGetValue(key, out name)) return name;
        return key >= Key.D0 && key <= Key.D9 ? ((int)(key - Key.D0)).ToString() : key.ToString();
    }
}

/// <summary>The one key this program takes from every other app.</summary>
sealed class HotkeyListener
{
    const int WM_HOTKEY = 0x312, Id = 1;
    const uint MOD_NOREPEAT = 0x4000;

    readonly Action onPressed;

    public HotkeyListener(Action onPressed)
    {
        this.onPressed = onPressed;
        ComponentDispatcher.ThreadPreprocessMessage += HandleMessage;
    }

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);

    /// <summary>Gives back the key held, if any, and takes this one.</summary>
    /// <returns>False when another program holds it: then no key is held.</returns>
    public bool TryListen(Hotkey hotkey)
    {
        Release();
        return RegisterHotKey(IntPtr.Zero, Id, (uint)hotkey.Modifiers | MOD_NOREPEAT, (uint)KeyInterop.VirtualKeyFromKey(hotkey.Key));
    }

    public void Release()
    {
        UnregisterHotKey(IntPtr.Zero, Id);
    }

    void HandleMessage(ref MSG message, ref bool handled)
    {
        if (message.message != WM_HOTKEY) return;
        handled = true;
        onPressed();
    }
}
