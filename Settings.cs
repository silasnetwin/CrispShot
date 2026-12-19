// CrispShot - fast Windows screenshot tool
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

public enum ThemeMode
{
    System,
    Light,
    Dark
}

public sealed class AppSettings
{
    public HotkeySetting Hotkey { get; set; } = HotkeySetting.Default();
    public string SaveFolder { get; set; } = DefaultSaveFolder();
    public bool AutoStart { get; set; }
    public bool QuickCopyMode { get; set; } // false = show editor toolbar after selection
    public ThemeMode ThemeMode { get; set; } = ThemeMode.System;
    public bool AutoUpdate { get; set; } = true;
    public UploadSettings Upload { get; set; } = new();

    /// <summary>
    /// Plugin id -> SHA-256 fingerprint of the action the user approved. When a
    /// plugin changes, the fingerprint no longer matches and CrispShot asks again.
    /// </summary>
    public Dictionary<string, string> TrustedPlugins { get; set; } = new();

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
    private static readonly string FilePath = Path.Combine(Dir, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static void TryMigrateFromLegacyLocation()
    {
        try
        {
            if (File.Exists(FilePath)) return;
            string legacyDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinShiftSClone");
            string legacyFile = Path.Combine(legacyDir, "settings.json");
            if (!File.Exists(legacyFile)) return;
            Directory.CreateDirectory(Dir);
            File.Copy(legacyFile, FilePath, overwrite: false);
        }
        catch { /* best effort */ }
    }

    public static AppSettings Load()
    {
        TryMigrateFromLegacyLocation();
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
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
                        s.Upload ??= new UploadSettings();
                        s.TrustedPlugins ??= new Dictionary<string, string>();
                        // Default to true for existing settings files that predate this field.
                        if (!doc.RootElement.TryGetProperty("AutoUpdate", out _))
                            s.AutoUpdate = true;
                        // Encrypt legacy plaintext credentials on first load.
                        if (NeedsSecretMigration(json, s))
                        {
                            try { Save(s); } catch { /* keep plaintext if migration fails */ }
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
                        return new AppSettings { Hotkey = legacy };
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

    private static bool NeedsSecretMigration(string json, AppSettings settings)
    {
        if (json.Contains("\"dpapi:", StringComparison.Ordinal)) return false;
        var u = settings.Upload;
        return u != null && (!string.IsNullOrEmpty(u.WebhookUrl)
            || !string.IsNullOrEmpty(u.WebhookHeaders)
            || !string.IsNullOrEmpty(u.NextcloudAppPassword)
            || !string.IsNullOrEmpty(u.S3SecretKey));
    }

    public static void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Dir);
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(FilePath, json);
    }

    public static void DeleteAllData()
    {
        try
        {
            if (File.Exists(FilePath)) File.Delete(FilePath);
        }
        catch { }

        try
        {
            if (Directory.Exists(Dir) && !Directory.EnumerateFileSystemEntries(Dir).Any())
                Directory.Delete(Dir);
        }
        catch { }
    }

    public static string DataDirectory => Dir;
    public static string Location => FilePath;
}

public static class AutoStartManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "CrispShot";

    public static void Apply(bool enabled)
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe)) return;

        using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath)
            ?? throw new InvalidOperationException("Autostart-Registry-Key konnte nicht geöffnet werden.");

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

