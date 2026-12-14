using System;
using System.IO;
using System.Text.Json;
using GlassLink.Core.Net;

namespace GlassLink.Services;

internal sealed class AppSettings
{
    public bool AllowRemoteControl { get; set; }

    public int Fps { get; set; } = 60;

    /// <summary>"dark" or "light".</summary>
    public string Theme { get; set; } = "dark";
}

internal static class SettingsStore
{
    private static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GlassLink");

    private static readonly string FilePath = Path.Combine(Folder, "settings.json");

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), ControlJson.Options);
                if (settings != null)
                {
                    return settings;
                }
            }
        }
        catch
        {
            // unreadable settings fall back to defaults
        }

        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, WriteOptions));
        }
        catch
        {
        }
    }
}
