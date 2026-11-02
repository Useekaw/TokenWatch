namespace TokenWatch.App.Platform;

internal sealed class ForegroundWatcher : IDisposable
{
    // Kept in a field: the native hook calls it for the whole lifetime.
    private readonly NativeMethods.WinEventDelegate _callback;
    private readonly nint _hook;

    public ForegroundWatcher(Action<nint> changed)
    {
        _callback = (_, _, hwnd, _, _, _, _) => changed(hwnd);
        _hook = NativeMethods.SetWinEventHook(
            NativeMethods.EventSystemForeground,
            NativeMethods.EventSystemForeground,
            0,
            _callback,
            0,
            0,
            NativeMethods.WinEventOutOfContext);
    }

    public void Dispose() => NativeMethods.UnhookWinEvent(_hook);
}
