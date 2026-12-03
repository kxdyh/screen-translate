using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Rectangle = System.Drawing.Rectangle;

namespace ScreenTranslate;

public partial class TranslationPanel : Window
{
    private readonly OverlayFrame _frame;

    internal event Action? TranslateRequested;
    internal event Action? SettingsRequested;
    internal event Action? ExitRequested;

    internal TranslationPanel(OverlayFrame frame)
    {
        _frame = frame;
        InitializeComponent();
        SourceInitialized += (_, _) => NativeWindow.PreventActivation(this);
    }

    internal void SetShortcut(Hotkey hotkey, bool registered)
    {
        Trigger.Content = registered ? hotkey.Format() : "识别并翻译";
        Trigger.ToolTip = registered ? "识别并翻译" : "快捷键已占用，可在设置中更换";
    }

    internal void Display(string status = "", string text = "", string timing = "", bool original = false)
    {
        Status.Text = status;
        Status.Visibility = status.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Status.Margin = new Thickness(0, 0, 0, status.Length > 0 && text.Length > 0 ? 5 : 0);
        Translation.Text = text;
        Translation.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        TimeTaken.Text = timing;
        CopyText.Content = original ? "复制原文" : "复制译文";
        ResultFooter.Visibility = Translation.Visibility;
        Details.Visibility = status.Length > 0 || text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        TextScroll.ScrollToTop();
        Dispatcher.InvokeAsync(FollowSelection, DispatcherPriority.Loaded);
    }

    internal void FollowSelection()
    {
        if (!IsVisible)
            return;

        Rectangle selection = _frame.Selection;
        if (selection.IsEmpty)
            return;

        Rectangle work = Forms.Screen.FromRectangle(selection).WorkingArea;
        double scale = NativeWindow.Scale(_frame);
        int gap = (int)Math.Round(6 * scale);
        int width = Math.Min(work.Width, Math.Clamp(selection.Width, (int)(330 * scale), (int)(920 * scale)));
        int above = selection.Top - work.Top - gap;
        int below = work.Bottom - selection.Bottom - gap;
        double footer = ResultFooter.IsVisible ? 28 : 0;
        double minimum = Details.Visibility == Visibility.Visible ? 78 + footer : 40;
        bool onTop = above >= minimum * scale || above >= below;
        int room = onTop ? above : below;
        if (room < minimum * scale)
            room = work.Height;
        TextScroll.MaxHeight = Math.Clamp(room / scale - 55 - footer, 24, 188);

        PanelRoot.InvalidateMeasure();
        PanelRoot.Measure(new Size(width / scale, double.PositiveInfinity));
        int height = Math.Clamp((int)Math.Ceiling(PanelRoot.DesiredSize.Height * scale), 1, work.Height);
        int x = Math.Clamp(selection.Left, work.Left, work.Right - width);
        int y = onTop ? selection.Top - gap - height : selection.Bottom + gap;
        y = Math.Clamp(y, work.Top, work.Bottom - height);
        NativeWindow.SetBounds(this, new Rectangle(x, y, width, height));
    }

    private void MovePanel(object sender, MouseButtonEventArgs e) => _frame.MoveFrom(MoveHandle, e);
    private void TriggerTranslation(object sender, RoutedEventArgs e) => TranslateRequested?.Invoke();
    private void OpenSettings(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke();
    private void ClosePanel(object sender, RoutedEventArgs e) => ExitRequested?.Invoke();

    private void CopyResult(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(Translation.Text);
            TimeTaken.Text = "已复制";
        }
        catch (ExternalException)
        {
            TimeTaken.Text = "剪贴板被占用，请重试";
        }
    }
}
