using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using TokenWatch.Core.Logging;

namespace TokenWatch.Core.Storage;

internal static class JsonFile
{
    private static readonly JsonSerializerOptions Options = new()
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static T? Read<T>(string path, ILogger log) => Read<T>(path, log, out _);

    // Unreadable means the file exists but could not be read even after retries. Callers that would
    // later save over it must not treat that like a missing or corrupt file.
    public static T? Read<T>(string path, ILogger log, out bool unreadable)
    {
        unreadable = false;
        if (!File.Exists(path))
        {
            return default;
        }

        try
        {
            var value = AtomicFile.WithRetry(
                () =>
                {
                    using var stream = Open(path);
                    return JsonSerializer.Deserialize<T>(stream, Options);
                },
                log);
            Recovered(path, log);
            return value;
        }
        catch (JsonException)
        {
            KeepCorrupt(path, log);
            return default;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            unreadable = true;
            LogUnreadable(path, exception, log);
            return default;
        }
    }

    // Drops each field that does not fit its property, so one bad value does not cost the others.
    // Only a file that is no JSON object at all counts as corrupt.
    public static T? ReadFields<T>(string path, ILogger log) => ReadFields<T>(path, log, out _);

    public static T? ReadFields<T>(string path, ILogger log, out bool unreadable)
    {
        unreadable = false;
        if (!File.Exists(path))
        {
            return default;
        }

        JsonNode? root;
        try
        {
            root = AtomicFile.WithRetry(
                () =>
                {
                    using var stream = Open(path);
                    return JsonNode.Parse(stream);
                },
                log);
        }
        catch (JsonException)
        {
            KeepCorrupt(path, log);
            return default;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            unreadable = true;
            LogUnreadable(path, exception, log);
            return default;
        }

        if (root is not JsonObject fields)
        {
            KeepCorrupt(path, log);
            return default;
        }

        Recovered(path, log);

        var kept = new JsonObject();
        var nullability = new NullabilityInfoContext();
        foreach (var property in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.SetMethod is not null
                && fields.TryGetPropertyValue(property.Name, out var value)
                && Fits(property, value, nullability, path, log))
            {
                kept[property.Name] = value?.DeepClone();
            }
        }

        return kept.Deserialize<T>(Options);
    }

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static void Write<T>(string path, T value, ILogger log) =>
        AtomicFile.Write(path, stream => JsonSerializer.Serialize(stream, value, Options), log: log);

    private static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static bool Fits(
        PropertyInfo property,
        JsonNode? value,
        NullabilityInfoContext nullability,
        string path,
        ILogger log)
    {
        try
        {
            // The enum converter also takes plain numbers, those must name a known value or known flags.
            var result = value.Deserialize(property.PropertyType, Options);
            if (result is Enum known && !IsKnown(known))
            {
                return false;
            }

            return result is not null || nullability.Create(property).WriteState != NullabilityState.NotNull;
        }
        catch (JsonException)
        {
            // Expected for a hand-edited value: the field falls back to its default, the others stay.
            log.LogDebug("{File}: field {Field} does not fit, dropped", Path.GetFileName(path), property.Name);
            return false;
        }
    }

    private static bool IsKnown(Enum value)
    {
        var type = value.GetType();
        if (!type.IsDefined(typeof(FlagsAttribute), inherit: false))
        {
            return Enum.IsDefined(type, value);
        }

        var all = Enum.GetValues(type).Cast<Enum>().Aggregate(0L, (bits, flag) => bits | Convert.ToInt64(flag));
        return (Convert.ToInt64(value) & ~all) == 0;
    }

    // A file read on every loop must not repeat its warning, the key ends with the first good read.
    private static void KeepCorrupt(string path, ILogger log)
    {
        var name = Path.GetFileName(path);

        try
        {
            File.Copy(path, path + ".corrupt", overwrite: true);
            if (FailureMemory.Begin(log, "corrupt:" + name))
            {
                log.LogWarning("{File} is corrupt and ignored, copy kept as {File}.corrupt", name, name);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Without the copy the file is still ignored, losing it beats not starting.
            if (FailureMemory.Begin(log, "corrupt:" + name))
            {
                log.LogWarning(
                    "{File} is corrupt and ignored, copy not kept: {Error}",
                    name,
                    LogSafety.Describe(exception));
            }
        }
    }

    private static void LogUnreadable(string path, Exception exception, ILogger log)
    {
        var name = Path.GetFileName(path);
        if (FailureMemory.Begin(log, "read:" + name))
        {
            log.LogWarning("{File} not readable, left untouched: {Error}", name, LogSafety.Describe(exception));
        }
    }

    private static void Recovered(string path, ILogger log)
    {
        var name = Path.GetFileName(path);
        var wasCorrupt = FailureMemory.End(log, "corrupt:" + name);
        if (FailureMemory.End(log, "read:" + name) || wasCorrupt)
        {
            log.LogInformation("{File} readable again", name);
        }
    }
}
