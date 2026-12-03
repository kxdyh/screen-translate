using System;
using System.Threading;
using System.Windows;

namespace ScreenTranslate;

public partial class App : Application
{
    private Mutex? _instance;
    private OverlayController? _controller;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _instance = new Mutex(false, @"Local\ScreenTranslate.Overlay", out bool firstInstance);
        if (!firstInstance)
        {
            MessageBox.Show("屏幕翻译已在运行。", "屏幕翻译", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        _controller = new OverlayController();
        _controller.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _controller?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }
}
