using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Microsoft.Extensions.Logging;

namespace TokenWatch.App.Platform;

// Strg+Umschalt+U. Another app may own the combination, the popover still opens from the tray then.
internal sealed class GlobalHotkey : IDisposable
{
    private const int Id = 1;
    private const uint KeyU = 0x55;

    private const nint MessageOnly = -3;

    private readonly HwndSource _window = new(new HwndSourceParameters("TokenWatch.Hotkey")
    {
        WindowStyle = 0,
        ParentWindow = MessageOnly,
    });
    private readonly Action _pressed;
    private readonly bool _registered;

    public GlobalHotkey(Action pressed, ILogger log)
    {
        _pressed = pressed;
        _window.AddHook(OnMessage);

        var modifiers = NativeMethods.ModControl | NativeMethods.ModShift | NativeMethods.ModNoRepeat;
        _registered = NativeMethods.RegisterHotKey(_window.Handle, Id, modifiers, KeyU);
        if (!_registered)
        {
            log.LogWarning("Hotkey not registered: {Error}", new Win32Exception(Marshal.GetLastWin32Error()).Message);
        }
    }

    public void Dispose()
    {
        if (_registered)
        {
            NativeMethods.UnregisterHotKey(_window.Handle, Id);
        }

        _window.Dispose();
    }

    private nint OnMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == NativeMethods.WmHotkey && wParam == Id)
        {
            handled = true;
            _pressed();
        }

        return 0;
    }
}
