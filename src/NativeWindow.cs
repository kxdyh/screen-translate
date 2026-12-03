using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ScreenTranslate;

internal static class NativeWindow
{
    private const int ExStyle = -20;
    private const int NoActivate = 0x08000000;
    private const uint KeepZOrderAndFocus = 0x0004 | 0x0010;

    internal static nint Handle(Window window) => new WindowInteropHelper(window).Handle;

    internal static void PreventActivation(Window window)
    {
        nint handle = Handle(window);
        SetWindowLongW(handle, ExStyle, GetWindowLongW(handle, ExStyle) | NoActivate);
    }

    internal static double Scale(Window window)
    {
        uint dpi = GetDpiForWindow(Handle(window));
        return dpi == 0 ? 1 : dpi / 96.0;
    }

    internal static Rectangle GetBounds(Window window)
    {
        if (!GetWindowRect(Handle(window), out var rect))
            return Rectangle.Empty;
        return Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
    }

    internal static void SetBounds(Window window, Rectangle bounds)
    {
        if (bounds != GetBounds(window))
        {
            SetWindowPos(Handle(window), 0, bounds.X, bounds.Y, bounds.Width, bounds.Height, KeepZOrderAndFocus);
        }
    }

    internal static void FlushDesktop() => DwmFlush();

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        internal int Left;
        internal int Top;
        internal int Right;
        internal int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLongW(nint window, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLongW(nint window, int index, int value);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out NativeRect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();
}
