using TokenWatch.Core.Models;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Display;

// "Hide in the readout until reset" per tool, persisted as readout-holds.json.
public sealed class ReadoutHolds
{
    private readonly StoragePaths _paths;
    private readonly Dictionary<ToolId, ResetHold> _holds;

    public ReadoutHolds(StoragePaths paths)
    {
        _paths = paths;
        _holds = JsonFile.Read<Dictionary<ToolId, ResetHold>>(paths.ReadoutHolds) ?? [];
    }

    public bool IsHidden(ToolId tool, ProviderState? state, DateTimeOffset now)
    {
        if (!_holds.TryGetValue(tool, out var hold))
        {
            return false;
        }

        if (!hold.Ended(state?.Snapshot, now))
        {
            return true;
        }

        _holds.Remove(tool);
        Save();
        return false;
    }

    public void Hide(ToolId tool, ProviderState? state)
    {
        _holds[tool] = ResetHold.Start(state?.Snapshot);
        Save();
    }

    public void Show(ToolId tool)
    {
        if (_holds.Remove(tool))
        {
            Save();
        }
    }

    private void Save()
    {
        try
        {
            JsonFile.Write(_paths.ReadoutHolds, _holds);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The hold still applies until the app quits, losing it only shows the segment again.
        }
    }
}
