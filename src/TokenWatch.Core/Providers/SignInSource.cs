using Microsoft.Extensions.Logging;
using TokenWatch.Core.Models;

namespace TokenWatch.Core.Providers;

public enum SignInSource
{
    None,
    ClaudeFile,
    CodexFile,
    CodexSecureStore,
    CopilotStored,
    CopilotGitHubCli,
    CopilotGhTokenVariable,
    CopilotGitHubTokenVariable,
}

// Where a tool's sign-in comes from, for the settings pages. Never reads or shows a token.
public static class SignInSources
{
    public static SignInSource Detect(ToolId tool, ProviderContext context, CopilotCredentials copilot) => tool switch
    {
        ToolId.Claude => File.Exists(ClaudeCredentials.PathOf(context)) ? SignInSource.ClaudeFile : SignInSource.None,
        ToolId.Codex => Codex(CodexHome.Of(context), context.Log),
        _ => copilot.Detect(context) switch
        {
            CopilotTokenSource.Stored => SignInSource.CopilotStored,
            CopilotTokenSource.GitHubCli => SignInSource.CopilotGitHubCli,
            CopilotTokenSource.GhTokenVariable => SignInSource.CopilotGhTokenVariable,
            CopilotTokenSource.GitHubTokenVariable => SignInSource.CopilotGitHubTokenVariable,
            _ => SignInSource.None,
        },
    };

    private static SignInSource Codex(string home, ILogger log) =>
        File.Exists(CodexHome.AuthFile(home)) ? SignInSource.CodexFile
        : CodexHome.UsesSecureStore(home, log) ? SignInSource.CodexSecureStore
        : SignInSource.None;
}
