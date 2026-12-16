using System.Text.Json;
using SE2Core;

namespace SE2WelderHighlight;

/// <summary>
/// Player-tunable settings, read from settings.json next to the plugin DLL. Edit the file while
/// the game runs: it is re-read within about a second. A missing file is created with defaults.
/// </summary>
internal sealed class Settings
{
    /// <summary>How long highlights stay visible, in seconds.</summary>
    public double HighlightSeconds { get; set; } = 10;

    /// <summary>Outline colour of the things that are in the way ("#RRGGBB" or "#RRGGBBAA").</summary>
    public string ObstructingColor { get; set; } = "#FF2020";

    /// <summary>Outline colour of the blocks that could not be welded.</summary>
    public string ObstructedColor { get; set; } = "#FF2020";

    /// <summary>Multiplies the game's own outline thickness.</summary>
    public float ThicknessScale { get; set; } = 1.5f;

    /// <summary>Turns the whole feature on or off.</summary>
    public bool Enabled { get; set; } = true;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        PropertyNameCaseInsensitive = true,
    };

    public static Settings Current { get; private set; } = new();

    private static DateTime _lastWrite = DateTime.MinValue;

    private static string Folder => Path.GetDirectoryName(typeof(Settings).Assembly.Location) ?? AppContext.BaseDirectory;
    public static string FilePath => Path.Combine(Folder, "settings.json");

    /// <summary>Call about once a second. Re-reads the file when it changed.</summary>
    public static void Poll()
    {
        try
        {
            string path = FilePath;
            if (!File.Exists(path))
            {
                File.WriteAllText(path, JsonSerializer.Serialize(new Settings(), Json));
                Log.Write($"Created {path} with defaults.");
            }
            DateTime write = File.GetLastWriteTimeUtc(path);
            if (write == _lastWrite)
                return;
            _lastWrite = write;
            var loaded = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Json) ?? new Settings();
            loaded.HighlightSeconds = Math.Clamp(loaded.HighlightSeconds, 0.5, 600);
            loaded.ThicknessScale = Math.Clamp(loaded.ThicknessScale, 0.1f, 10f);
            Current = loaded;
            Log.Write($"Settings: {loaded.HighlightSeconds:0.#}s, obstructing {loaded.ObstructingColor}, obstructed {loaded.ObstructedColor}, thickness x{loaded.ThicknessScale:0.##}, enabled {loaded.Enabled}");
        }
        catch (Exception ex)
        {
            // Bad JSON or a read-only folder: keep the previous settings.
            Log.Write($"settings.json not applied: {ex.Message}");
        }
    }

    /// <summary>Parses "#RRGGBB" / "#RRGGBBAA" into bytes; falls back to red.</summary>
    public static (byte R, byte G, byte B, byte A) ParseColor(string? hex)
    {
        try
        {
            string s = (hex ?? "").Trim().TrimStart('#');
            if (s.Length is 6 or 8)
            {
                byte r = Convert.ToByte(s[..2], 16), g = Convert.ToByte(s[2..4], 16), b = Convert.ToByte(s[4..6], 16);
                byte a = s.Length == 8 ? Convert.ToByte(s[6..8], 16) : (byte)255;
                return (r, g, b, a);
            }
        }
        catch { }
        return (255, 32, 32, 255);
    }
}
