using System.Text.Json;

namespace TokenWatch.Core.Pricing;

public sealed record TokenUsage(
    long Input = 0,
    long CacheRead = 0,
    long CacheWrite5m = 0,
    long CacheWrite1h = 0,
    long Output = 0)
{
    public static TokenUsage operator +(TokenUsage left, TokenUsage right) => new(
        left.Input + right.Input,
        left.CacheRead + right.CacheRead,
        left.CacheWrite5m + right.CacheWrite5m,
        left.CacheWrite1h + right.CacheWrite1h,
        left.Output + right.Output);

    public static TokenUsage operator -(TokenUsage left, TokenUsage right) => new(
        left.Input - right.Input,
        left.CacheRead - right.CacheRead,
        left.CacheWrite5m - right.CacheWrite5m,
        left.CacheWrite1h - right.CacheWrite1h,
        left.Output - right.Output);
}

public sealed record ModelPrice(
    decimal Input,
    decimal CacheRead,
    decimal CacheWrite5m,
    decimal CacheWrite1h,
    decimal Output)
{
    private const decimal TokensPerPriceUnit = 1_000_000m;

    public decimal Cost(TokenUsage usage) =>
        (usage.Input * Input
            + usage.CacheRead * CacheRead
            + usage.CacheWrite5m * CacheWrite5m
            + usage.CacheWrite1h * CacheWrite1h
            + usage.Output * Output) / TokensPerPriceUnit;
}

public enum PriceMatchKind
{
    Exact,
    Prefix,
    Contained,
    Default,
}

public sealed record PriceMatch(string ModelId, ModelPrice Price, PriceMatchKind Kind);

public sealed class PricingTable
{
    private const string EmbeddedName = "TokenWatch.Core.pricing.json";
    private const int MaxVersionDigits = 2;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly Dictionary<string, ModelPrice> _models;
    private readonly string _defaultModel;

    private PricingTable(Dictionary<string, ModelPrice> models, string defaultModel)
    {
        _models = models;
        _defaultModel = defaultModel;
    }

    public IReadOnlyCollection<string> ModelIds => _models.Keys;

    public static PricingTable LoadEmbedded()
    {
        using var stream = typeof(PricingTable).Assembly.GetManifestResourceStream(EmbeddedName)
            ?? throw new InvalidDataException($"Resource {EmbeddedName} fehlt.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    public static PricingTable Parse(string json)
    {
        PricingFile? file;
        try
        {
            file = JsonSerializer.Deserialize<PricingFile>(json, JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("Preistabelle ist kein gültiges JSON.", exception);
        }

        if (file?.Models is null || file.DefaultModel is null || !file.Models.ContainsKey(file.DefaultModel))
        {
            throw new InvalidDataException("Preistabelle braucht Modelle und ein vorhandenes Standardmodell.");
        }

        return new PricingTable(file.Models, file.DefaultModel);
    }

    public PriceMatch Find(string model)
    {
        var name = model.ToLowerInvariant().Replace('.', '-');

        if (_models.TryGetValue(name, out var exact))
        {
            return new PriceMatch(name, exact, PriceMatchKind.Exact);
        }

        var known = _models.Keys.OrderByDescending(id => id.Length).ToList();

        var prefix = known.FirstOrDefault(id => MatchesAt(name, id, 0));
        if (prefix is not null)
        {
            return new PriceMatch(prefix, _models[prefix], PriceMatchKind.Prefix);
        }

        var contained = known.FirstOrDefault(id => Contains(name, id));
        return contained is not null
            ? new PriceMatch(contained, _models[contained], PriceMatchKind.Contained)
            : new PriceMatch(_defaultModel, _models[_defaultModel], PriceMatchKind.Default);
    }

    private static bool Contains(string name, string id)
    {
        for (var start = name.IndexOf(id, StringComparison.Ordinal);
             start >= 0;
             start = name.IndexOf(id, start + 1, StringComparison.Ordinal))
        {
            if (MatchesAt(name, id, start))
            {
                return true;
            }
        }

        return false;
    }

    // A match must cover whole segments and must not stop before a version number:
    // "claude-opus-5" fits "claude-opus-5-20261001", but not "claude-opus-5-5".
    private static bool MatchesAt(string name, string id, int start)
    {
        if (string.CompareOrdinal(name, start, id, 0, id.Length) != 0)
        {
            return false;
        }

        if (start > 0 && char.IsLetterOrDigit(name[start - 1]))
        {
            return false;
        }

        var end = start + id.Length;
        return end == name.Length || (name[end] == '-' && !StartsWithVersion(name.AsSpan(end + 1)));
    }

    private static bool StartsWithVersion(ReadOnlySpan<char> rest)
    {
        var separator = rest.IndexOf('-');
        var segment = separator < 0 ? rest : rest[..separator];
        return segment.Length is > 0 and <= MaxVersionDigits && segment.IndexOfAnyExceptInRange('0', '9') < 0;
    }

    private sealed record PricingFile(string? DefaultModel, Dictionary<string, ModelPrice>? Models);
}
