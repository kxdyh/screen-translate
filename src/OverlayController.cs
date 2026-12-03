using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace ScreenTranslate;

internal sealed class OverlayController : IDisposable
{
    private readonly OverlayFrame _frame = new();
    private readonly TranslationPanel _panel;
    private readonly CloudServices _services = new();
    private AppSettings _settings = AppSettings.Load();
    private GlobalHotkey? _hotkey;
    private CancellationTokenSource? _running;
    private Rectangle _lastFrame;
    private bool _shortcutReady;
    private bool _editing;
    private bool _syncQueued;
    private bool _disposed;

    internal OverlayController()
    {
        _panel = new TranslationPanel(_frame);
        _panel.TranslateRequested += StartTranslation;
        _panel.SettingsRequested += EditSettings;
        _panel.ExitRequested += _panel.Close;
        _frame.LocationChanged += (_, _) => QueueFrameChange();
        _frame.SizeChanged += (_, _) => QueueFrameChange();
        _panel.DpiChanged += (_, _) => QueueFrameChange();
    }

    internal void Show()
    {
        Application.Current.MainWindow = _panel;
        _frame.Show();
        NativeWindow.SetBounds(_frame, StartingBounds());
        _lastFrame = _frame.Selection;
        _panel.Show();
        _hotkey = new GlobalHotkey(_panel);
        _hotkey.Pressed += StartTranslation;
        _shortcutReady = _hotkey.Register(_settings.Shortcut);
        ShowReady();
    }

    private Rectangle StartingBounds()
    {
        if (_settings.Frame is { } saved)
        {
            var previous = saved.ToRectangle();
            var safe = Rectangle.Intersect(previous, Forms.SystemInformation.VirtualScreen);
            var visible = Rectangle.Intersect(safe, Forms.Screen.FromRectangle(safe).Bounds);
            if (safe.Width >= 130 && safe.Height >= 45 && visible.Width >= 130 && visible.Height >= 45)
                return safe;
        }

        var work = Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
        int width = Math.Min(750, work.Width * 2 / 3);
        int height = Math.Min(210, work.Height / 3);
        return new Rectangle(work.Left + (work.Width - width) / 2, work.Top + (work.Height - height) / 2, width, height);
    }

    private void QueueFrameChange()
    {
        if (_syncQueued || _disposed)
            return;

        _syncQueued = true;
        _frame.Dispatcher.InvokeAsync(() =>
        {
            _syncQueued = false;
            var selection = _frame.Selection;
            if (!selection.IsEmpty)
                _lastFrame = selection;
            _panel.FollowSelection();
        }, DispatcherPriority.Render);
    }

    private void ShowReady(string status = "")
    {
        _panel.SetShortcut(_settings.Shortcut, _shortcutReady);
        if (!_shortcutReady && status.Length == 0)
            status = "快捷键已被占用，可在设置中更换。";
        _panel.Display(status);
    }

    private void StartTranslation()
    {
        _frame.Dispatcher.InvokeAsync(() => { _ = TranslateSelectionAsync(); }, DispatcherPriority.Input);
    }

    private async Task TranslateSelectionAsync()
    {
        if (_editing || _disposed)
            return;

        CancelWork();
        Rectangle region = _frame.CaptureArea;
        if (region.Width <= 0 || region.Height <= 0)
        {
            _panel.Display("请把选框移到屏幕内再试。");
            return;
        }

        using var work = new CancellationTokenSource();
        _running = work;
        var clock = Stopwatch.StartNew();
        string original = "";
        try
        {
            EncodedImage image;
            using (Bitmap snapshot = Grab(region))
            {
                _panel.Display("正在识别文字…");
                image = await Task.Run(() => ScreenImage.Encode(snapshot), work.Token);
            }

            original = await _services.RecognizeAsync(image, _settings.OcrKey, work.Token);
            if (_running != work)
                return;
            if (original.Length == 0)
            {
                _panel.Display("框内未识别到文字。");
                return;
            }

            var provider = _settings.Provider;
            string serviceName = TranslationProviders.Names[provider];
            _panel.Display($"正在使用{serviceName}…");
            string translation = await _services.TranslateAsync(original, _settings.Target, provider, work.Token);
            if (_running == work)
                _panel.Display(text: translation, timing: $"{serviceName}  {clock.Elapsed.TotalSeconds:0.0} 秒");
        }
        catch (OperationCanceledException) when (work.IsCancellationRequested) { }
        catch (CloudException error) when (_running == work)
        {
            _panel.Display(error.Message, original, original: true);
        }
        catch (CloudException) { }
        catch (Exception error) when (error is ExternalException or ArgumentException)
        {
            if (_running == work)
                _panel.Display("读取屏幕失败，请移动选框后重试。");
        }
        finally
        {
            if (_running == work)
                _running = null;
        }
    }

    private Bitmap Grab(Rectangle area)
    {
        if (!area.IntersectsWith(NativeWindow.GetBounds(_panel)))
            return ScreenImage.Capture(area);

        // When the selection reaches both screen edges, the panel can overlap it.
        _panel.Hide();
        try
        {
            NativeWindow.FlushDesktop();
            return ScreenImage.Capture(area);
        }
        finally
        {
            _panel.Show();
            _panel.FollowSelection();
        }
    }

    private void EditSettings()
    {
        if (_editing || _hotkey is null)
            return;

        _editing = true;
        CancelWork();
        _hotkey.Unregister();
        var dialog = new SettingsWindow(_settings, _hotkey.Register) { Owner = _panel };
        bool saved = dialog.ShowDialog() == true;
        if (saved)
            _settings = dialog.Settings with { Frame = WindowPlacement.From(_lastFrame) };
        _shortcutReady = saved || _hotkey.Register(_settings.Shortcut);
        _editing = false;
        ShowReady(saved && !_settings.Save() ? "设置已应用，暂时无法写入本机。" : "");
    }

    private void CancelWork()
    {
        var pending = _running;
        _running = null;
        pending?.Cancel();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        CancelWork();
        _hotkey?.Dispose();
        _services.Dispose();
        if (!_lastFrame.IsEmpty)
            (_settings with { Frame = WindowPlacement.From(_lastFrame) }).Save();
    }
}
