using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Forms = System.Windows.Forms;
using Rectangle = System.Drawing.Rectangle;

namespace ScreenTranslate;

public partial class OverlayFrame : Window
{
    [Flags]
    private enum Edge { Move = 0, Left = 1, Right = 2, Top = 4, Bottom = 8 }

    private static readonly Brush HandleFill = new SolidColorBrush(Color.FromArgb(3, 255, 255, 255));
    private UIElement? _dragHandle;
    private Edge _dragEdges;
    private System.Drawing.Point _dragOrigin;
    private Rectangle _dragBounds;

    public OverlayFrame()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => NativeWindow.PreventActivation(this);
        AddHandle(0, 0, Edge.Top | Edge.Left, Cursors.SizeNWSE);
        AddHandle(0, 1, Edge.Top, Cursors.SizeNS);
        AddHandle(0, 2, Edge.Top | Edge.Right, Cursors.SizeNESW);
        AddHandle(1, 0, Edge.Left, Cursors.SizeWE);
        AddHandle(1, 2, Edge.Right, Cursors.SizeWE);
        AddHandle(2, 0, Edge.Bottom | Edge.Left, Cursors.SizeNESW);
        AddHandle(2, 1, Edge.Bottom, Cursors.SizeNS);
        AddHandle(2, 2, Edge.Bottom | Edge.Right, Cursors.SizeNWSE);
    }

    internal Rectangle Selection => NativeWindow.GetBounds(this);

    internal Rectangle CaptureArea
    {
        get
        {
            int border = (int)Math.Ceiling(3 * NativeWindow.Scale(this));
            return Rectangle.Intersect(Rectangle.Inflate(Selection, -border, -border), Forms.SystemInformation.VirtualScreen);
        }
    }

    internal void MoveFrom(UIElement handle, MouseButtonEventArgs e) => BeginDrag(handle, Edge.Move, e);

    private void AddHandle(int row, int column, Edge edges, System.Windows.Input.Cursor cursor)
    {
        var handle = new Border { Background = HandleFill, Cursor = cursor };
        Grid.SetRow(handle, row);
        Grid.SetColumn(handle, column);
        handle.MouseLeftButtonDown += (_, e) => BeginDrag(handle, edges, e);
        ResizeHandles.Children.Add(handle);
    }

    private void BeginDrag(UIElement handle, Edge edges, MouseButtonEventArgs e)
    {
        if (_dragHandle is not null)
            return;
        var press = handle.PointToScreen(e.GetPosition(handle));
        if (!Mouse.Capture(handle))
            return;

        _dragHandle = handle;
        _dragEdges = edges;
        _dragOrigin = new System.Drawing.Point((int)Math.Round(press.X), (int)Math.Round(press.Y));
        _dragBounds = Selection;
        handle.PreviewMouseMove += Drag;
        handle.PreviewMouseLeftButtonUp += FinishDrag;
        handle.LostMouseCapture += LostCapture;
        e.Handled = true;
    }

    private void Drag(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndDrag();
            return;
        }

        UpdateDragBounds();
    }

    private void UpdateDragBounds()
    {
        var cursor = Forms.Cursor.Position;
        int dx = cursor.X - _dragOrigin.X;
        int dy = cursor.Y - _dragOrigin.Y;
        var desktop = Forms.SystemInformation.VirtualScreen;
        var start = _dragBounds;

        if (_dragEdges == Edge.Move)
        {
            start.X = Math.Clamp(start.X + dx, desktop.Left, Math.Max(desktop.Left, desktop.Right - start.Width));
            start.Y = Math.Clamp(start.Y + dy, desktop.Top, Math.Max(desktop.Top, desktop.Bottom - start.Height));
            NativeWindow.SetBounds(this, start);
            return;
        }

        double scale = NativeWindow.Scale(this);
        int minWidth = Math.Min(start.Width, (int)Math.Round(130 * scale));
        int minHeight = Math.Min(start.Height, (int)Math.Round(45 * scale));
        int left = start.Left, right = start.Right, top = start.Top, bottom = start.Bottom;
        if (_dragEdges.HasFlag(Edge.Left))
            left = Math.Clamp(left + dx, desktop.Left, Math.Max(desktop.Left, right - minWidth));
        if (_dragEdges.HasFlag(Edge.Right))
            right = Math.Clamp(right + dx, Math.Min(desktop.Right, left + minWidth), desktop.Right);
        if (_dragEdges.HasFlag(Edge.Top))
            top = Math.Clamp(top + dy, desktop.Top, Math.Max(desktop.Top, bottom - minHeight));
        if (_dragEdges.HasFlag(Edge.Bottom))
            bottom = Math.Clamp(bottom + dy, Math.Min(desktop.Bottom, top + minHeight), desktop.Bottom);

        NativeWindow.SetBounds(this, Rectangle.FromLTRB(left, top, right, bottom));
    }

    private void FinishDrag(object sender, MouseButtonEventArgs e)
    {
        UpdateDragBounds();
        EndDrag();
        e.Handled = true;
    }

    private void LostCapture(object sender, System.Windows.Input.MouseEventArgs e) => EndDrag();

    private void EndDrag()
    {
        if (_dragHandle is not { } handle)
            return;

        _dragHandle = null;
        handle.PreviewMouseMove -= Drag;
        handle.PreviewMouseLeftButtonUp -= FinishDrag;
        handle.LostMouseCapture -= LostCapture;
        if (Mouse.Captured == handle)
            Mouse.Capture(null);
    }
}
