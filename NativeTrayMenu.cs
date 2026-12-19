// CrispShot - fast Windows screenshot tool
namespace CrispShot;

internal static class NativeTrayMenu
{
    private const uint MF_STRING = 0x00000000;
    private const uint MF_SEPARATOR = 0x00000800;
    private const uint TPM_RETURNCMD = 0x0100;
    private const uint TPM_RIGHTBUTTON = 0x0002;
    private const uint TPM_BOTTOMALIGN = 0x0020;
    private const uint WM_NULL = 0x0000;

    private static volatile int s_themeMode; // 0=Light, 1=Dark, 2=System

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", EntryPoint = "#135", SetLastError = true)]
    private static extern int SetPreferredAppMode(int preferredAppMode);

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", EntryPoint = "#136", SetLastError = true)]
    private static extern void FlushMenuThemes();

    public static void SetThemeMode(string? mode)
    {
        s_themeMode = mode switch
        {
            "Light" => 0,
            "Dark" => 1,
            _ => 2
        };
        ApplyTheme();
    }

    private static void ApplyTheme()
    {
        try
        {
            bool dark = s_themeMode switch
            {
                0 => false,
                1 => true,
                _ => IsWindowsDarkMode()
            };
            // 2 = ForceDark, 3 = ForceLight (undocumented uxtheme app mode values)
            SetPreferredAppMode(dark ? 2 : 3);
            FlushMenuThemes();
        }
        catch { }
    }

    private static bool IsWindowsDarkMode()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            object? value = key?.GetValue("AppsUseLightTheme");
            if (value is int i) return i == 0;
        }
        catch { }
        return true;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreatePopupMenu();

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern int TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    internal sealed record MenuItem(uint Id, string Text, bool Separator = false);

    public static uint? Show(IntPtr ownerHwnd, params MenuItem[] items)
    {
        if (ownerHwnd == IntPtr.Zero) return null;

        IntPtr hMenu = CreatePopupMenu();
        if (hMenu == IntPtr.Zero) return null;

        try
        {
            foreach (var item in items)
            {
                if (item.Separator)
                    AppendMenuW(hMenu, MF_SEPARATOR, UIntPtr.Zero, null);
                else
                    AppendMenuW(hMenu, MF_STRING, (UIntPtr)item.Id, item.Text);
            }

            GetCursorPos(out POINT pt);

            // Apply effective app theme right before showing the menu so the native
            // popup follows the app's Light/Dark/System setting (not the OS theme).
            ApplyTheme();

            // Required by Microsoft: foreground window before TrackPopupMenu, then WM_NULL after.
            SetForegroundWindow(ownerHwnd);
            int cmd = TrackPopupMenuEx(hMenu, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_BOTTOMALIGN, pt.X, pt.Y, ownerHwnd, IntPtr.Zero);
            PostMessageW(ownerHwnd, WM_NULL, IntPtr.Zero, IntPtr.Zero);

            if (cmd <= 0) return null;
            return (uint)cmd;
        }
        finally
        {
            DestroyMenu(hMenu);
        }
    }
}

