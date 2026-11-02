using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using TokenWatch.Core.Scheduling;

namespace TokenWatch.App.Platform;

internal sealed class PauseWatcher : IDisposable
{
    private const byte BatterySaverOn = 1;

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly UsageCoordinator _coordinator;
    private readonly ILogger _log;
    private readonly Dictionary<SchedulerPause, bool> _current = [];

    public PauseWatcher(UsageCoordinator coordinator, ILogger log)
    {
        _coordinator = coordinator;
        _log = log;

        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;

        Check();
    }

    // Called periodically: the availability event misses a lost link, see IsOnline.
    public void Check()
    {
        Set(SchedulerPause.PowerSaving, IsBatterySaverOn());
        Set(SchedulerPause.Offline, !IsOnline());
    }

    public void Dispose()
    {
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
    }

    // Not GetIsNetworkAvailable: WAN miniport pseudo adapters stay Up without any real link.
    // No gateway check: a wrong "online" only costs a failed refresh, a wrong "offline" stops them all.
    private static bool IsOnline() =>
        NetworkInterface.GetAllNetworkInterfaces().Any(adapter =>
            adapter.OperationalStatus == OperationalStatus.Up
            && adapter.NetworkInterfaceType != NetworkInterfaceType.Loopback
            && adapter.GetIPProperties().UnicastAddresses.Any(unicast => IsRoutable(unicast.Address)));

    private static bool IsRoutable(IPAddress address)
    {
        const byte linkLocalFirst = 169;
        const byte linkLocalSecond = 254;

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return !address.IsIPv6LinkLocal;
        }

        var bytes = address.GetAddressBytes();
        return bytes is not [linkLocalFirst, linkLocalSecond, ..];
    }

    private static bool IsBatterySaverOn() =>
        NativeMethods.GetSystemPowerStatus(out var status) && status.SystemStatusFlag == BatterySaverOn;

    private void Set(SchedulerPause pause, bool active)
    {
        if (_current.TryGetValue(pause, out var known) && known == active)
        {
            return;
        }

        _current[pause] = active;
        _log.LogInformation("Pause {Pause}: {Active}", pause, active);
        _coordinator.SetPause(pause, active);
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock)
        {
            Set(SchedulerPause.SessionLocked, e.Reason == SessionSwitchReason.SessionLock);
        }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        switch (e.Mode)
        {
            case PowerModes.Suspend:
                Set(SchedulerPause.Standby, true);
                break;
            case PowerModes.Resume:
                Set(SchedulerPause.Standby, false);
                break;
            case PowerModes.StatusChange:
                Set(SchedulerPause.PowerSaving, IsBatterySaverOn());
                break;
        }
    }

    // Arrives on a thread pool thread.
    private void OnNetworkChanged(object? sender, NetworkAvailabilityEventArgs e) =>
        _dispatcher.BeginInvoke(Check);
}
