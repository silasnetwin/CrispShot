using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace CrispShot;

public sealed class HotkeySetting
{
    public bool Ctrl { get; set; }
    public bool Alt { get; set; }
    public bool Shift { get; set; }
    public bool Win { get; set; }
    public Keys Key { get; set; } = Keys.S;

    public static HotkeySetting Default() => new() { Ctrl = true, Shift = true, Key = Keys.S };

    public string DisplayString()
    {
        var parts = new List<string>();
        if (Ctrl) parts.Add("Ctrl");
        if (Alt) parts.Add("Alt");
        if (Shift) parts.Add("Shift");
        if (Win) parts.Add("Win");
        parts.Add(KeyToString(Key));
        return string.Join(" + ", parts);
    }

    public static string KeyToString(Keys key)
    {
        if (key >= Keys.D0 && key <= Keys.D9) return ((char)('0' + (key - Keys.D0))).ToString();
        if (key >= Keys.F1 && key <= Keys.F24) return key.ToString();
        return key switch
        {
            Keys.Oemplus => "+",
            Keys.OemMinus => "-",
            Keys.OemPeriod => ".",
            Keys.Oemcomma => ",",
            Keys.PrintScreen => "PrintScreen",
            _ => key.ToString()
        };
    }

    public uint ToWin32Modifiers()
    {
        uint m = 0;
        if (Alt) m |= 0x0001;   // MOD_ALT
        if (Ctrl) m |= 0x0002;  // MOD_CONTROL
        if (Shift) m |= 0x0004; // MOD_SHIFT
        if (Win) m |= 0x0008;   // MOD_WIN
        return m;
    }

    public bool HasModifier => Ctrl || Alt || Shift || Win;
    public bool IsValid => HasModifier && Key != Keys.None && !IsModifierKey(Key);

    public static bool IsModifierKey(Keys key) =>
        key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin
            or Keys.Control or Keys.Shift or Keys.Alt;
}

public sealed class AppSettings
{
    public HotkeySetting Hotkey { get; set; } = HotkeySetting.Default();
    public string SaveFolder { get; set; } = DefaultSaveFolder();
    public bool AutoStart { get; set; }
    public bool QuickCopyMode { get; set; } // false = show editor toolbar after selection

    public static string DefaultSaveFolder()
    {
        string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        if (string.IsNullOrWhiteSpace(pictures))
            pictures = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(pictures, "Screenshots");
    }

    public string ResolveSaveFolder()
    {
        string folder = string.IsNullOrWhiteSpace(SaveFolder) ? DefaultSaveFolder() : SaveFolder.Trim();
        return Environment.ExpandEnvironmentVariables(folder);
    }
}

public static class SettingsStore
{
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "CrispShot");
    private static readonly string LegacyDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "WinShiftSClone");
    private static readonly string FilePath = Path.Combine(Dir, "settings.json");
    private static readonly string LegacyFilePath = Path.Combine(LegacyDir, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static AppSettings Load()
    {
        try
        {
            string? pathToRead = null;
            if (File.Exists(FilePath)) pathToRead = FilePath;
            else if (File.Exists(LegacyFilePath)) pathToRead = LegacyFilePath;

            if (pathToRead != null)
            {
                var json = File.ReadAllText(pathToRead);
                // New format: { "Hotkey": { ... }, ... }
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("Hotkey", out _))
                {
                    var s = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                    if (s != null)
                    {
                        s.Hotkey ??= HotkeySetting.Default();
                        if (!s.Hotkey.IsValid) s.Hotkey = HotkeySetting.Default();
                        if (string.IsNullOrWhiteSpace(s.SaveFolder)) s.SaveFolder = AppSettings.DefaultSaveFolder();
                        // Migrate legacy settings to new location once.
                        if (pathToRead == LegacyFilePath && !File.Exists(FilePath))
                        {
                            try { Save(s); } catch { }
                        }
                        return s;
                    }
                }
                else
                {
                    // Legacy format: HotkeySetting only
                    var legacy = JsonSerializer.Deserialize<HotkeySetting>(json, JsonOptions);
                    if (legacy != null && legacy.IsValid)
                    {
                        var migrated = new AppSettings { Hotkey = legacy };
                        if (pathToRead == LegacyFilePath && !File.Exists(FilePath))
                        {
                            try { Save(migrated); } catch { }
                        }
                        return migrated;
                    }
                }
            }
        }
        catch
        {
            // Fall back to default on corrupt/missing settings.
        }
        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Dir);
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(FilePath, json);
    }

    public static string Location => FilePath;
}

public static class AutoStartManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "CrispShot";
    private const string LegacyValueName = "WinShiftSClone";

    public static void Apply(bool enabled)
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe)) return;

        using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath)
            ?? throw new InvalidOperationException("Autostart-Registry-Key konnte nicht geöffnet werden.");

        // Clean up legacy name from previous branding.
        key.DeleteValue(LegacyValueName, throwOnMissingValue: false);

        if (enabled)
            key.SetValue(ValueName, Quote(exe));
        else
            key.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    public static bool IsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            string? value = key?.GetValue(ValueName) as string;
            return !string.IsNullOrWhiteSpace(value);
        }
        catch { return false; }
    }

    private static string Quote(string path) => path.Contains(' ', StringComparison.Ordinal) ? $"\"{path}\"" : path;
}



