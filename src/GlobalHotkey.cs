using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace ScreenTranslate;

internal readonly record struct Hotkey(ModifierKeys Modifiers, Key Key)
{
    internal static Hotkey Default => new(ModifierKeys.Control | ModifierKeys.Alt, Key.T);

    internal bool IsValid()
    {
        const ModifierKeys supported = ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift;
        return (Modifiers & ~supported) == 0
            && (Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0
            && (Key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.F1 and <= Key.F12);
    }

    internal string Format()
    {
        var parts = new List<string>(4);
        if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        parts.Add(Key is >= Key.D0 and <= Key.D9 ? ((int)Key - (int)Key.D0).ToString() : Key.ToString());
        return string.Join(" + ", parts);
    }
}

internal sealed class GlobalHotkey : IDisposable
{
    private const int MessageId = 0x0312;
    private const int HotkeyId = 0x5341;
    private const uint NoRepeat = 0x4000;
    private readonly HwndSource _source;
    private bool _registered;

    internal event Action? Pressed;

    internal GlobalHotkey(Window window)
    {
        _source = HwndSource.FromHwnd(NativeWindow.Handle(window));
        _source.AddHook(OnMessage);
    }

    internal bool Register(Hotkey hotkey)
    {
        Unregister();
        _registered = RegisterHotKey(_source.Handle, HotkeyId,
            (uint)hotkey.Modifiers | NoRepeat, (uint)KeyInterop.VirtualKeyFromKey(hotkey.Key));
        return _registered;
    }

    internal void Unregister()
    {
        if (_registered && !_source.IsDisposed)
            UnregisterHotKey(_source.Handle, HotkeyId);
        _registered = false;
    }

    private nint OnMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == MessageId && wParam == HotkeyId && _registered)
        {
            handled = true;
            Pressed?.Invoke();
        }
        return 0;
    }

    public void Dispose()
    {
        Unregister();
        if (!_source.IsDisposed)
            _source.RemoveHook(OnMessage);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint window, int id);
}
