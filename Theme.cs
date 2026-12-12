using Microsoft.Win32;

namespace CrispShot;

public enum EffectiveTheme
{
    Light,
    Dark
}

public static class ThemeResolver
{
    public static EffectiveTheme Resolve(ThemeMode mode)
    {
        return mode switch
        {
            ThemeMode.Light => EffectiveTheme.Light,
            ThemeMode.Dark => EffectiveTheme.Dark,
            _ => GetSystemTheme()
        };
    }

    public static EffectiveTheme GetSystemTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            object? value = key?.GetValue("AppsUseLightTheme");
            if (value is int i) return i == 0 ? EffectiveTheme.Dark : EffectiveTheme.Light;
        }
        catch { }
        return EffectiveTheme.Dark; // safe default for this app
    }
}

public sealed class UiPalette
{
    public EffectiveTheme Kind { get; init; }

    // Overlay chrome (toolbar / badges / tooltips)
    public Color PanelBg { get; init; }
    public Color PanelBorder { get; init; }
    public Color PanelShadow { get; init; }
    public Color Text { get; init; }
    public Color TextMuted { get; init; }
    public Color Icon { get; init; }
    public Color IconMuted { get; init; }
    public Color Separator { get; init; }

    public Color ButtonHover { get; init; }
    public Color ButtonActiveBg { get; init; }
    public Color Accent { get; init; }
    public Color AccentSoft { get; init; }

    public Color CloseHoverBg { get; init; }
    public Color CloseHoverFg { get; init; }

    public Color TooltipBg { get; init; }
    public Color TooltipBorder { get; init; }
    public Color TooltipText { get; init; }

    public Color BadgeBg { get; init; }
    public Color BadgeBorder { get; init; }
    public Color BadgeText { get; init; }

    public Color HintBg { get; init; }
    public Color HintBorder { get; init; }
    public Color HintText { get; init; }

    // Editor toolbar
    public Color EditorBg { get; init; }
    public Color EditorBorder { get; init; }
    public Color SwatchBorder { get; init; }
    public Color SwatchHoverBorder { get; init; }
    public Color ToolBg { get; init; }
    public Color ToolHover { get; init; }
    public Color ToolActive { get; init; }
    public Color ToolActiveBorder { get; init; }
    public Color ToolText { get; init; }
    public Color ActionUndoBg { get; init; }
    public Color ActionSaveBg { get; init; }
    public Color ActionOcrBg { get; init; }
    public Color ActionOcrBusyBg { get; init; }
    public Color ActionCopyBg { get; init; }

    // Settings window
    public Color WindowBg { get; init; }
    public Color WindowFg { get; init; }
    public Color WindowMuted { get; init; }
    public Color InputBg { get; init; }
    public Color InputFg { get; init; }
    public Color InputBorder { get; init; }
    public Color ButtonBg { get; init; }
    public Color ButtonFg { get; init; }
    public Color ButtonBorder { get; init; }
    public Color WindowSurface { get; init; }
    public Color WindowHover { get; init; }
    public Color WindowDivider { get; init; }
    public Color AccentSolid { get; init; }
    public Color AccentText { get; init; }
    public Color ToggleOff { get; init; }

    public static UiPalette For(EffectiveTheme theme) => theme == EffectiveTheme.Light ? Light : Dark;

    public static readonly UiPalette Dark = new()
    {
        Kind = EffectiveTheme.Dark,
        PanelBg = Color.FromArgb(245, 32, 32, 32),
        PanelBorder = Color.FromArgb(255, 56, 56, 56),
        PanelShadow = Color.FromArgb(45, 0, 0, 0),
        Text = Color.FromArgb(245, 245, 245),
        TextMuted = Color.FromArgb(220, 220, 220),
        Icon = Color.FromArgb(245, 245, 245),
        IconMuted = Color.FromArgb(210, 210, 210),
        Separator = Color.FromArgb(90, 70, 70, 70),

        ButtonHover = Color.FromArgb(255, 45, 45, 45),
        ButtonActiveBg = Color.FromArgb(48, 88, 140, 235),
        Accent = Color.FromArgb(220, 90, 160, 255),
        AccentSoft = Color.FromArgb(55, 115, 210),

        CloseHoverBg = Color.FromArgb(255, 170, 55, 55),
        CloseHoverFg = Color.White,

        TooltipBg = Color.FromArgb(240, 40, 40, 44),
        TooltipBorder = Color.FromArgb(100, 100, 105),
        TooltipText = Color.White,

        BadgeBg = Color.FromArgb(210, 28, 28, 32),
        BadgeBorder = Color.FromArgb(90, 90, 95),
        BadgeText = Color.FromArgb(245, 245, 245),

        HintBg = Color.FromArgb(170, 28, 28, 30),
        HintBorder = Color.FromArgb(70, 255, 255, 255),
        HintText = Color.FromArgb(235, 235, 235),

        EditorBg = Color.FromArgb(235, 32, 32, 36),
        EditorBorder = Color.FromArgb(95, 95, 100),
        SwatchBorder = Color.FromArgb(90, 90, 90),
        SwatchHoverBorder = Color.FromArgb(180, 255, 255, 255),
        ToolBg = Color.FromArgb(58, 58, 62),
        ToolHover = Color.FromArgb(72, 72, 78),
        ToolActive = Color.FromArgb(55, 115, 210),
        ToolActiveBorder = Color.FromArgb(120, 170, 255),
        ToolText = Color.White,
        ActionUndoBg = Color.FromArgb(70, 70, 74),
        ActionSaveBg = Color.FromArgb(70, 70, 74),
        ActionOcrBg = Color.FromArgb(70, 70, 74),
        ActionOcrBusyBg = Color.FromArgb(90, 90, 40),
        ActionCopyBg = Color.FromArgb(55, 140, 90),

        WindowBg = Color.FromArgb(32, 32, 32),
        WindowFg = Color.FromArgb(242, 242, 242),
        WindowMuted = Color.FromArgb(170, 170, 170),
        InputBg = Color.FromArgb(45, 45, 45),
        InputFg = Color.FromArgb(242, 242, 242),
        InputBorder = Color.FromArgb(80, 80, 80),
        ButtonBg = Color.FromArgb(55, 55, 58),
        ButtonFg = Color.FromArgb(242, 242, 242),
        ButtonBorder = Color.FromArgb(90, 90, 94),
        WindowSurface = Color.FromArgb(45, 45, 45),
        WindowHover = Color.FromArgb(55, 55, 58),
        WindowDivider = Color.FromArgb(80, 80, 80),
        AccentSolid = Color.FromArgb(255, 90, 160, 255),
        AccentText = Color.FromArgb(9, 16, 23),
        ToggleOff = Color.FromArgb(58, 58, 62)
    };

    // Apple-inspired light mode: airy, neutral surfaces, soft borders, blue accent.
    public static readonly UiPalette Light = new()
    {
        Kind = EffectiveTheme.Light,
        PanelBg = Color.FromArgb(246, 250, 250, 250),
        PanelBorder = Color.FromArgb(255, 213, 213, 216),
        PanelShadow = Color.FromArgb(28, 0, 0, 0),
        Text = Color.FromArgb(29, 29, 31),
        TextMuted = Color.FromArgb(72, 72, 74),
        Icon = Color.FromArgb(52, 52, 55),
        IconMuted = Color.FromArgb(92, 92, 96),
        Separator = Color.FromArgb(210, 210, 214),

        ButtonHover = Color.FromArgb(255, 236, 236, 239),
        ButtonActiveBg = Color.FromArgb(36, 0, 122, 255),
        Accent = Color.FromArgb(255, 0, 122, 255),
        AccentSoft = Color.FromArgb(255, 0, 122, 255),

        CloseHoverBg = Color.FromArgb(255, 232, 74, 74),
        CloseHoverFg = Color.White,

        TooltipBg = Color.FromArgb(248, 250, 250, 250),
        TooltipBorder = Color.FromArgb(255, 210, 210, 214),
        TooltipText = Color.FromArgb(29, 29, 31),

        BadgeBg = Color.FromArgb(242, 250, 250, 250),
        BadgeBorder = Color.FromArgb(255, 210, 210, 214),
        BadgeText = Color.FromArgb(29, 29, 31),

        HintBg = Color.FromArgb(236, 250, 250, 250),
        HintBorder = Color.FromArgb(255, 210, 210, 214),
        HintText = Color.FromArgb(60, 60, 62),

        EditorBg = Color.FromArgb(246, 250, 250, 250),
        EditorBorder = Color.FromArgb(255, 210, 210, 214),
        SwatchBorder = Color.FromArgb(170, 160, 160, 165),
        SwatchHoverBorder = Color.FromArgb(200, 60, 60, 65),
        ToolBg = Color.FromArgb(255, 238, 238, 241),
        ToolHover = Color.FromArgb(255, 228, 228, 232),
        ToolActive = Color.FromArgb(255, 0, 122, 255),
        ToolActiveBorder = Color.FromArgb(255, 0, 122, 255),
        ToolText = Color.FromArgb(29, 29, 31),
        ActionUndoBg = Color.FromArgb(255, 236, 236, 239),
        ActionSaveBg = Color.FromArgb(255, 236, 236, 239),
        ActionOcrBg = Color.FromArgb(255, 236, 236, 239),
        ActionOcrBusyBg = Color.FromArgb(255, 242, 232, 180),
        ActionCopyBg = Color.FromArgb(255, 52, 199, 89),

        WindowBg = Color.FromArgb(245, 245, 247),
        WindowFg = Color.FromArgb(29, 29, 31),
        WindowMuted = Color.FromArgb(110, 110, 115),
        InputBg = Color.White,
        InputFg = Color.FromArgb(29, 29, 31),
        InputBorder = Color.FromArgb(210, 210, 215),
        ButtonBg = Color.White,
        ButtonFg = Color.FromArgb(29, 29, 31),
        ButtonBorder = Color.FromArgb(210, 210, 215),
        WindowSurface = Color.White,
        WindowHover = Color.FromArgb(234, 234, 238),
        WindowDivider = Color.FromArgb(229, 229, 234),
        AccentSolid = Color.FromArgb(255, 0, 122, 255),
        AccentText = Color.White,
        ToggleOff = Color.FromArgb(210, 210, 215)
    };
}
