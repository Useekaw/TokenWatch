namespace TokenWatch.Core.Display;

public sealed class PopoverToggle(TimeProvider clock)
{
    // A click on the tray icon first takes the foreground, which closes the popover.
    // Without this gap the same click would open it again.
    private static readonly TimeSpan ReopenGap = TimeSpan.FromMilliseconds(300);

    private DateTimeOffset? _dismissedAt;

    public static bool ClosesOnForeground(bool pinned, bool isPopover, bool isOwnProcess, bool isVisible)
    {
        if (pinned || isPopover)
        {
            return false;
        }

        return !isOwnProcess || isVisible;
    }

    public void Dismissed() => _dismissedAt = clock.GetUtcNow();

    public bool MayOpen() => _dismissedAt is not { } dismissed || clock.GetUtcNow() - dismissed >= ReopenGap;
}
