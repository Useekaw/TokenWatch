using System.Text.Json;

namespace TokenWatch.Core.Parsing;

// Reads one field without throwing, a missing field or one of another kind comes back as null or default.
internal static class JsonFields
{
    public static JsonElement Child(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var child) ? child : default;

    public static string? Text(JsonElement element, string name)
    {
        var child = Child(element, name);
        return child.ValueKind == JsonValueKind.String ? child.GetString() : null;
    }

    public static double? Number(JsonElement element, string name)
    {
        var child = Child(element, name);
        return child.ValueKind == JsonValueKind.Number ? child.GetDouble() : null;
    }

    public static bool IsTrue(JsonElement element, string name) =>
        Child(element, name).ValueKind == JsonValueKind.True;
}
