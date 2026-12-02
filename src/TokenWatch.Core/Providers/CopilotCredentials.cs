using Microsoft.Extensions.Logging;
using TokenWatch.Core.Logging;

namespace TokenWatch.Core.Providers;

public enum CopilotTokenSource
{
    Stored,
    GitHubCli,
    GhTokenVariable,
    GitHubTokenVariable,
}

public sealed record CopilotToken(string Value, CopilotTokenSource Source)
{
    // Records print their fields, the token must not reach a log that way.
    public override string ToString() => $"{nameof(CopilotToken)} from {Source}";
}

// Order: own token, then the GitHub CLI, then the environment. Foreign stores are only read.
public sealed class CopilotCredentials(IGhCli gh, Func<string, string?> environment)
{
    public const string GhTokenVariable = "GH_TOKEN";
    public const string GitHubTokenVariable = "GITHUB_TOKEN";

    // A gh call starts a process, the token it returns is kept for this long.
    public static readonly TimeSpan GhTokenLifetime = TimeSpan.FromMinutes(15);

    // A signed-out gh is not started again on every refresh.
    public static readonly TimeSpan GhFailureLifetime = TimeSpan.FromMinutes(2);

    private readonly Lock _gate = new();
    private (string? Token, DateTimeOffset At)? _ghToken;

    // Without starting gh, so the coordinator can ask on every loop.
    public CopilotTokenSource? Detect(ProviderContext context)
    {
        if (Stored(context) is not null)
        {
            return CopilotTokenSource.Stored;
        }

        if (gh.Find() is not null)
        {
            return CopilotTokenSource.GitHubCli;
        }

        return Variable(GhTokenVariable) is not null ? CopilotTokenSource.GhTokenVariable
            : Variable(GitHubTokenVariable) is not null ? CopilotTokenSource.GitHubTokenVariable
            : null;
    }

    public async Task<CopilotToken?> GetAsync(ProviderContext context, CancellationToken ct)
    {
        if (Stored(context) is { } stored)
        {
            return new CopilotToken(stored, CopilotTokenSource.Stored);
        }

        if (await FromGhAsync(context, ct) is { } fromGh)
        {
            return new CopilotToken(fromGh, CopilotTokenSource.GitHubCli);
        }

        if (Variable(GhTokenVariable) is { } ghToken)
        {
            return new CopilotToken(ghToken, CopilotTokenSource.GhTokenVariable);
        }

        return Variable(GitHubTokenVariable) is { } gitHubToken
            ? new CopilotToken(gitHubToken, CopilotTokenSource.GitHubTokenVariable)
            : null;
    }

    // After a rejection gh is asked again, it may have renewed or switched the account.
    public void Forget()
    {
        lock (_gate)
        {
            _ghToken = null;
        }
    }

    // Asked on every coordinator loop, so a persistent failure is logged once until a read works again.
    private static string? Stored(ProviderContext context)
    {
        const string key = "read:copilot-store";

        try
        {
            var stored = NonEmpty(context.Credentials.Read(CredentialKeys.CopilotToken));
            if (FailureMemory.End(context.Log, key))
            {
                context.Log.LogInformation("Copilot: credential store readable again");
            }

            return stored;
        }
        catch (Exception exception)
        {
            if (FailureMemory.Begin(context.Log, key))
            {
                context.Log.LogWarning("Copilot: credential store not readable: {Error}", exception.GetType().Name);
            }

            return null;
        }
    }

    private async Task<string?> FromGhAsync(ProviderContext context, CancellationToken ct)
    {
        var now = context.Clock.GetUtcNow();
        lock (_gate)
        {
            if (_ghToken is { } cached && now - cached.At < (cached.Token is null ? GhFailureLifetime : GhTokenLifetime))
            {
                return cached.Token;
            }
        }

        if (gh.Find() is not { } executable)
        {
            return null;
        }

        var token = await gh.TokenAsync(executable, context.Log, ct);
        lock (_gate)
        {
            _ghToken = (token, now);
        }

        return token;
    }

    private string? Variable(string name) => NonEmpty(environment(name));

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
