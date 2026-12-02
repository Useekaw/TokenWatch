using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TokenWatch.Core.Logging;
using TokenWatch.Core.Models;
using TokenWatch.Core.Storage;

namespace TokenWatch.Core.Display;

// "Hide in the readout until reset" per tool, persisted as readout-holds.json.
public sealed class ReadoutHolds
{
    private const string SaveKey = "save:readout-holds";

    private readonly StoragePaths _paths;
    private readonly ILogger _log;
    private readonly Dictionary<ToolId, ResetHold> _holds;

    public ReadoutHolds(StoragePaths paths, ILogger? log = null)
    {
        _paths = paths;
        _log = log ?? NullLogger.Instance;
        _holds = JsonFile.Read<Dictionary<ToolId, ResetHold>>(paths.ReadoutHolds, _log) ?? [];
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
            JsonFile.Write(_paths.ReadoutHolds, _holds, _log);
            if (FailureMemory.End(_log, SaveKey))
            {
                _log.LogInformation("{File} saved again", Path.GetFileName(_paths.ReadoutHolds));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The hold still applies until the app quits, losing it only shows the segment again.
            if (FailureMemory.Begin(_log, SaveKey))
            {
                _log.LogWarning(
                    "{File} not saved, the hold ends with the app: {Error}",
                    Path.GetFileName(_paths.ReadoutHolds),
                    LogSafety.Describe(exception));
            }
        }
    }
}
