namespace TokenWatch.Core.Providers;

// Secrets of TokenWatch itself. Keys get the prefix of the store, other apps' entries are never written.
public interface ICredentialStore
{
    string? Read(string key);

    void Write(string key, string secret);

    void Delete(string key);
}

public static class CredentialKeys
{
    public const string Prefix = "TokenWatch:";

    public const string CopilotToken = "copilot-token";
}

public sealed class NullCredentialStore : ICredentialStore
{
    public static readonly NullCredentialStore Instance = new();

    private NullCredentialStore()
    {
    }

    public string? Read(string key) => null;

    public void Write(string key, string secret) => throw new NotSupportedException("No credential store on this platform");

    public void Delete(string key)
    {
    }
}
