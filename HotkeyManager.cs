// CrispShot - fast Windows screenshot tool
using System.Runtime.InteropServices;

namespace CrispShot;

public sealed class HotkeyManager : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_NOREPEAT = 0x4000;
    private const int HotkeyId = 0x5343; // arbitrary

    private readonly HotkeyWindow _window;
    private bool _registered;
    private HotkeySetting? _current;

    public event EventHandler? HotkeyPressed;
    public HotkeySetting? Current => _current;
    public bool IsRegistered => _registered;

    public HotkeyManager()
    {
        _window = new HotkeyWindow();
        _window.HotkeyPressed += (_, _) => HotkeyPressed?.Invoke(this, EventArgs.Empty);
    }

    public bool Register(HotkeySetting setting, out string? error)
    {
        error = null;
        Unregister();

        if (!setting.IsValid)
        {
            error = "Ungültige Tastenkombination. Bitte mindestens einen Modifier (Ctrl/Alt/Shift/Win) und eine Taste wählen.";
            return false;
        }

        uint modifiers = setting.ToWin32Modifiers() | MOD_NOREPEAT;
        uint vk = (uint)setting.Key;
        bool ok = RegisterHotKey(_window.Handle, HotkeyId, modifiers, vk);
        if (!ok)
        {
            int err = Marshal.GetLastWin32Error();
            error = err == 1409
                ? $"Der Hotkey \"{setting.DisplayString()}\" ist bereits von Windows oder einer anderen Anwendung belegt. Bitte wählen Sie eine andere Kombination."
                : $"Hotkey \"{setting.DisplayString()}\" konnte nicht registriert werden (Win32-Fehler {err}).";
            _registered = false;
            _current = null;
            return false;
        }

        _registered = true;
        _current = setting;
        return true;
    }

    public void Unregister()
    {
        if (_registered)
        {
            UnregisterHotKey(_window.Handle, HotkeyId);
            _registered = false;
            _current = null;
        }
    }

    public void Dispose()
    {
        Unregister();
        _window.DestroyHandle();
    }

    private sealed class HotkeyWindow : NativeWindow
    {
        public event EventHandler? HotkeyPressed;
        public HotkeyWindow()
        {
            CreateHandle(new CreateParams());
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
            {
                HotkeyPressed?.Invoke(this, EventArgs.Empty);
            }
            base.WndProc(ref m);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
