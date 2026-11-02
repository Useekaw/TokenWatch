using TokenWatch.Core.Models;

namespace TokenWatch.Core.Providers;

// Starting Codex is expensive, so reads through it are spaced out. A skipped read repeats
// what the last one found, a failure must stay a failure for the scheduler and the UI.
public sealed class CodexReadGate
{
    public static readonly TimeSpan MinGap = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan SameFingerprintGap = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan SignedOutHold = TimeSpan.FromHours(6);

    private readonly Lock _gate = new();
    private LastRead? _last;

    public CodexReplay? Replay(string home, string fingerprint, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_last is null || _last.Home != home || now < _last.At)
            {
                return null;
            }

            var elapsed = now - _last.At;
            var same = _last.Fingerprint == fingerprint;
            var hold = _last.SignedOutHold ?? SameFingerprintGap;

            return elapsed < MinGap || (same && elapsed < hold)
                ? new CodexReplay(_last.Snapshot, _last.Refusal, _last.At)
                : null;
        }
    }

    public void Succeeded(string home, string fingerprint, DateTimeOffset now, ProviderUsageSnapshot snapshot)
    {
        lock (_gate)
        {
            _last = new LastRead(home, fingerprint, now, snapshot, null, null);
        }
    }

    public void Refused(string home, string fingerprint, DateTimeOffset now, RefreshOutcome refusal)
    {
        lock (_gate)
        {
            _last = new LastRead(home, fingerprint, now, null, refusal, null);
        }
    }

    // Without sign-in files nothing shows a new login, so a long hold would outlast it.
    public void SignedOut(string home, string fingerprint, DateTimeOffset now, RefreshOutcome refusal, bool watchable)
    {
        lock (_gate)
        {
            _last = new LastRead(home, fingerprint, now, null, refusal, watchable ? SignedOutHold : SameFingerprintGap);
        }
    }

    private sealed record LastRead(
        string Home,
        string Fingerprint,
        DateTimeOffset At,
        ProviderUsageSnapshot? Snapshot,
        RefreshOutcome? Refusal,
        TimeSpan? SignedOutHold);
}

public sealed record CodexReplay(ProviderUsageSnapshot? Snapshot, RefreshOutcome? Refusal, DateTimeOffset At);
