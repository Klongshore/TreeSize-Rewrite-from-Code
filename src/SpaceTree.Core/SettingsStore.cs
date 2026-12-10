using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpaceTree.Core;

/// <summary>Loads and saves <see cref="AppSettings"/> as settings.json in a folder (%LOCALAPPDATA%\{AppInfo.Name} in the app).</summary>
public sealed class SettingsStore(string folder)
{
    public const double MinPaneWidthFraction = 0.2;
    public const double MaxPaneWidthFraction = 0.7;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    private string FilePath => Path.Combine(folder, "settings.json");

    /// <summary>
    /// The saved settings. A missing file gives the defaults; missing fields keep theirs and unknown fields are ignored.
    /// A file that isn't valid JSON is renamed to settings.json.bad (replacing an older one) and the defaults are returned.
    /// </summary>
    public AppSettings Load()
    {
        string json;
        try
        {
            json = File.ReadAllText(FilePath);
        }
        catch (FileNotFoundException)
        {
            return new AppSettings();
        }
        catch (DirectoryNotFoundException)
        {
            return new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Locked or unreadable: run with the defaults rather than not start.
            return new AppSettings();
        }

        AppSettings? settings;
        try
        {
            settings = JsonSerializer.Deserialize<AppSettings>(json, Options);
        }
        catch (JsonException)
        {
            try
            {
                File.Move(FilePath, FilePath + ".bad", overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Can't set it aside: the defaults still apply, and the next Save replaces the file.
            }

            return new AppSettings();
        }

        return settings is null ? new AppSettings() : Clamp(settings);
    }

    /// <summary>Writes settings.json through a temporary file, creating the folder if needed.</summary>
    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Directory.CreateDirectory(folder);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Options));
        File.Move(tmp, FilePath, overwrite: true);
    }

    /// <summary>The pane width fraction limited to the range the pane may take.</summary>
    public static double ClampPaneWidthFraction(double fraction) =>
        double.IsNaN(fraction) ? new AppSettings().PaneWidthFraction : Math.Clamp(fraction, MinPaneWidthFraction, MaxPaneWidthFraction);

    private static AppSettings Clamp(AppSettings settings) => settings with
    {
        PaneWidthFraction = ClampPaneWidthFraction(settings.PaneWidthFraction),
        LargestFilesCount = settings.LargestFilesCount is 100 or 500 or 1000 ? settings.LargestFilesCount : 100,
        OpenVolumes = settings.OpenVolumes ?? [],
    };
}
