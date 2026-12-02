using Microsoft.Extensions.Time.Testing;
using TokenWatch.Core.Models;
using TokenWatch.Core.Providers;
using TokenWatch.Core.Storage;

using FakeGh = TokenWatch.Core.Tests.CopilotProviderTests.FakeGh;
using MemoryCredentialStore = TokenWatch.Core.Tests.CopilotProviderTests.MemoryCredentialStore;

namespace TokenWatch.Core.Tests;

public sealed class CopilotCredentialsTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);

    private readonly HttpClient _http = new();
    private readonly FakeTimeProvider _clock = new(Now);
    private readonly FakeGh _gh = new() { Token = "gho_cli" };
    private readonly MemoryCredentialStore _store = new();
    private readonly Dictionary<string, string> _variables = new() { ["GH_TOKEN"] = "gh_env", ["GITHUB_TOKEN"] = "github_env" };
    private readonly ProviderContext _context;
    private readonly CopilotCredentials _credentials;

    public CopilotCredentialsTests()
    {
        _context = new ProviderContext(_http, new StoragePaths("/nonexistent"), _clock) { Credentials = _store };
        _credentials = new CopilotCredentials(_gh, name => _variables.GetValueOrDefault(name));
    }

    public void Dispose() => _http.Dispose();

    private Task<CopilotToken?> Get() => _credentials.GetAsync(_context, CancellationToken.None);

    [Fact]
    public async Task Stored_token_comes_first()
    {
        _store.Write(CredentialKeys.CopilotToken, " github_pat_own \n");

        Assert.Equal(new CopilotToken("github_pat_own", CopilotTokenSource.Stored), await Get());
        Assert.Equal(0, _gh.Calls);
    }

    [Fact]
    public async Task Gh_comes_before_the_environment() =>
        Assert.Equal(new CopilotToken("gho_cli", CopilotTokenSource.GitHubCli), await Get());

    [Fact]
    public async Task Gh_without_token_falls_back_to_gh_token_variable()
    {
        _gh.Token = null;

        Assert.Equal(new CopilotToken("gh_env", CopilotTokenSource.GhTokenVariable), await Get());
    }

    [Fact]
    public async Task Missing_gh_falls_back_to_gh_token_then_github_token()
    {
        _gh.Path = null;
        Assert.Equal(CopilotTokenSource.GhTokenVariable, (await Get())!.Source);

        _variables["GH_TOKEN"] = "  ";
        Assert.Equal(new CopilotToken("github_env", CopilotTokenSource.GitHubTokenVariable), await Get());

        _variables.Clear();
        Assert.Null(await Get());
        Assert.Equal(0, _gh.Calls);
    }

    [Fact]
    public async Task Broken_store_is_skipped()
    {
        _store.Broken = true;

        Assert.Equal(CopilotTokenSource.GitHubCli, (await Get())!.Source);
    }

    [Fact]
    public void Broken_store_is_logged_once_however_often_it_is_asked()
    {
        var log = new RecordingLogger();
        var context = _context with { Log = log };
        _store.Broken = true;

        _credentials.Detect(context);
        _credentials.Detect(context);
        _credentials.Detect(context);

        Assert.Single(log.Entries, entry => entry.Level == Microsoft.Extensions.Logging.LogLevel.Warning);

        _store.Broken = false;
        _credentials.Detect(context);
        Assert.Contains(log.Entries, entry => entry.Text.Contains("readable again"));
    }

    [Fact]
    public async Task Gh_token_is_kept_for_15_minutes()
    {
        await Get();
        _clock.Advance(TimeSpan.FromMinutes(14));
        await Get();
        Assert.Equal(1, _gh.Calls);

        _clock.Advance(TimeSpan.FromMinutes(1));
        await Get();
        Assert.Equal(2, _gh.Calls);
    }

    [Fact]
    public async Task Forget_asks_gh_again()
    {
        await Get();
        _credentials.Forget();
        _gh.Token = "gho_renewed";

        Assert.Equal("gho_renewed", (await Get())!.Value);
    }

    [Fact]
    public async Task Failed_gh_call_is_kept_for_2_minutes()
    {
        _gh.Token = null;
        await Get();
        _gh.Token = "gho_later";
        _clock.Advance(TimeSpan.FromSeconds(119));

        Assert.Equal(CopilotTokenSource.GhTokenVariable, (await Get())!.Source);
        Assert.Equal(1, _gh.Calls);

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("gho_later", (await Get())!.Value);
        Assert.Equal(2, _gh.Calls);
    }

    [Fact]
    public async Task Forget_also_drops_a_failed_gh_call()
    {
        _gh.Token = null;
        await Get();
        _credentials.Forget();
        _gh.Token = "gho_later";

        Assert.Equal("gho_later", (await Get())!.Value);
    }

    [Fact]
    public void Detect_follows_the_order_without_starting_gh()
    {
        Assert.Equal(CopilotTokenSource.GitHubCli, _credentials.Detect(_context));

        _store.Write(CredentialKeys.CopilotToken, "own");
        Assert.Equal(CopilotTokenSource.Stored, _credentials.Detect(_context));

        _store.Delete(CredentialKeys.CopilotToken);
        _gh.Path = null;
        Assert.Equal(CopilotTokenSource.GhTokenVariable, _credentials.Detect(_context));

        _variables.Remove("GH_TOKEN");
        Assert.Equal(CopilotTokenSource.GitHubTokenVariable, _credentials.Detect(_context));

        _variables.Clear();
        Assert.Null(_credentials.Detect(_context));
        Assert.Equal(0, _gh.Calls);
    }

    [Fact]
    public void Token_does_not_print_its_value() =>
        Assert.DoesNotContain("secret", new CopilotToken("secret", CopilotTokenSource.Stored).ToString());

    [Fact]
    public void Sign_in_source_of_copilot_follows_detection()
    {
        Assert.Equal(SignInSource.CopilotGitHubCli, SignInSources.Detect(ToolId.Copilot, _context, _credentials));

        _gh.Path = null;
        _variables.Clear();
        Assert.Equal(SignInSource.None, SignInSources.Detect(ToolId.Copilot, _context, _credentials));
    }
}
