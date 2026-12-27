using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Kadraj;

/// <summary>
/// Keyboard shortcuts that also work while another window (the meeting) is in front.
/// Function keys on purpose: Ctrl+Alt+letter is AltGr on many keyboards and types characters there.
/// </summary>
sealed partial class Hotkeys(HwndSource window) : IDisposable
{
    const int WM_HOTKEY = 0x0312;
    const uint MOD_CONTROL = 0x0002, MOD_SHIFT = 0x0004, MOD_NOREPEAT = 0x4000;

    readonly Dictionary<int, Action> _actions = [];

    /// <summary>Registers Ctrl+Shift+F<paramref name="number"/>. False when another program already has it.</summary>
    public bool Add(int number, Action action)
    {
        if (_actions.Count == 0) window.AddHook(OnMessage);
        int id = 0x4B00 + number;
        _actions[id] = action;
        if (RegisterHotKey(window.Handle, id, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, (uint)(0x70 + number - 1))) return true;
        _actions[id] = () => { };
        return false;
    }

    public void Clear()
    {
        if (_actions.Count == 0) return;
        foreach (int id in _actions.Keys) UnregisterHotKey(window.Handle, id);
        _actions.Clear();
        window.RemoveHook(OnMessage);
    }

    IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WM_HOTKEY && _actions.TryGetValue((int)wParam, out var action))
        {
            action();
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose() => Clear();

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(IntPtr hwnd, int id);
}
