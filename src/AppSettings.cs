using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ScreenTranslate;

internal enum TranslationProvider
{
    Google,
    Bing
}

internal static class TranslationProviders
{
    internal static IReadOnlyDictionary<TranslationProvider, string> Names { get; } = new Dictionary<TranslationProvider, string>
    {
        [TranslationProvider.Google] = "Google 翻译",
        [TranslationProvider.Bing] = "必应翻译"
    };
}

internal sealed record TargetLanguage(string Code, string Name)
{
    internal static readonly TargetLanguage[] Options =
    [
        new("zh-CN", "简体中文"),
        new("zh-TW", "繁體中文"),
        new("en", "English"),
        new("ja", "日本語"),
        new("ko", "한국어"),
        new("es", "Español"),
        new("fr", "Français"),
        new("de", "Deutsch")
    ];
}

internal sealed record WindowPlacement(int X, int Y, int Width, int Height)
{
    internal Rectangle ToRectangle() => new(X, Y, Width, Height);
    internal static WindowPlacement From(Rectangle bounds) => new(bounds.X, bounds.Y, bounds.Width, bounds.Height);
}

internal sealed record AppSettings
{
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenTranslate");
    private static readonly string FilePath = Path.Combine(Folder, "settings.json");

    public Hotkey Shortcut { get; init; } = Hotkey.Default;
    public TranslationProvider Provider { get; init; } = TranslationProvider.Google;
    public string Target { get; init; } = "zh-CN";
    public string OcrKey { get; init; } = "";
    public WindowPlacement? Frame { get; init; }

    internal static bool IsValidKey(string value)
    {
        return value.Length <= 128 && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.');
    }

    internal static AppSettings Load()
    {
        try
        {
            var saved = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
            if (saved is not null)
            {
                return saved with
                {
                    Shortcut = saved.Shortcut.IsValid() ? saved.Shortcut : Hotkey.Default,
                    Provider = TranslationProviders.Names.ContainsKey(saved.Provider) ? saved.Provider : TranslationProvider.Google,
                    OcrKey = IsValidKey(saved.OcrKey ?? "") ? saved.OcrKey ?? "" : "",
                    Target = TargetLanguage.Options.Any(language => language.Code == saved.Target) ? saved.Target : "zh-CN"
                };
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return new AppSettings();
    }

    internal bool Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            string pending = FilePath + ".tmp";
            File.WriteAllText(pending, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(pending, FilePath, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
