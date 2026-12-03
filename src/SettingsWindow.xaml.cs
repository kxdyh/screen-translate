using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;

namespace ScreenTranslate;

public partial class SettingsWindow : Window
{
    private readonly Func<Hotkey, bool> _register;
    private Hotkey _shortcut;

    internal SettingsWindow(AppSettings current, Func<Hotkey, bool> register)
    {
        InitializeComponent();
        _register = register;
        _shortcut = current.Shortcut;
        ShortcutInput.Text = _shortcut.Format();
        ProviderInput.ItemsSource = TranslationProviders.Names;
        ProviderInput.SelectedValue = current.Provider;
        TargetInput.ItemsSource = TargetLanguage.Options;
        TargetInput.SelectedValue = current.Target;
        KeyInput.Password = current.OcrKey;
        Settings = current;
    }

    internal AppSettings Settings { get; private set; }

    private void RecordShortcut(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        var candidate = new Hotkey(Keyboard.Modifiers, key);
        if (!candidate.IsValid())
            return;

        _shortcut = candidate;
        ShortcutInput.Text = candidate.Format();
        ErrorText.Visibility = Visibility.Collapsed;
        e.Handled = true;
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        string key = KeyInput.Password.Trim();
        if (!AppSettings.IsValidKey(key))
        {
            ShowError("请检查 OCR.Space 密钥的字符格式。");
            return;
        }

        if (!_register(_shortcut))
        {
            ShowError("这个快捷键已被占用，请换一组。");
            return;
        }

        Settings = Settings with
        {
            Shortcut = _shortcut,
            OcrKey = key,
            Provider = (TranslationProvider)ProviderInput.SelectedValue,
            Target = (string)TargetInput.SelectedValue
        };
        DialogResult = true;
    }

    private void OpenFreeKey(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://ocr.space/ocrapi/freekey") { UseShellExecute = true });
        }
        catch (Win32Exception)
        {
            ShowError("无法打开默认浏览器。访问 ocr.space/ocrapi/freekey 可申请密钥。");
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
