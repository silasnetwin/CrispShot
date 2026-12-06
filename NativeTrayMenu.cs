namespace CrispShot;

internal static class NativeTrayMenu
{
    private const uint MF_STRING = 0x00000000;
    private const uint MF_SEPARATOR = 0x00000800;
    private const uint TPM_RETURNCMD = 0x0100;
    private const uint TPM_RIGHTBUTTON = 0x0002;
    private const uint TPM_BOTTOMALIGN = 0x0020;
    private const uint WM_NULL = 0x0000;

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
