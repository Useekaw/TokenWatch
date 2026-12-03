using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using TokenWatch.Core.Models;

namespace TokenWatch.Core.Display;

// An icon from an SVG file such as those of Simple Icons: its view box and the outlines of its filled paths with their fill.
// Other shapes, gradients, transforms and opacity are ignored. The paths come back in a form the WPF parser reads, with nonzero fill as in SVG.
// Fills line up with the paths: a colour as #RRGGBB, #AARRGGBB or a colour name, or null where the text colour should stand.
public sealed record SvgIcon(double Left, double Top, double Width, double Height, IReadOnlyList<string> Paths, IReadOnlyList<string?> Fills)
{
    public const int MaxCharacters = 256 * 1024;

    // A sanity bound, Simple Icons stay far below it.
    private const int MaxTokens = 50_000;
    private const string Commands = "MmLlHhVvCcSsQqTtAaZz";
    private static readonly string[] Hidden = ["defs", "clipPath", "mask", "symbol", "pattern", "marker"];

    public static SvgIcon? Parse(string text)
    {
        XElement root;
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                MaxCharactersInDocument = MaxCharacters,
            });
            root = XElement.Load(reader);
        }
        catch (XmlException)
        {
            return null;
        }

        if (root.Name.LocalName != "svg" || ViewBox(root) is not { } box)
        {
            return null;
        }

        var paths = root.Descendants()
            .Where(element => element.Name.LocalName == "path")
            .Where(element => !element.Ancestors().Any(parent => Hidden.Contains(parent.Name.LocalName)))
            .Select(element => (Element: element, Fill: FillOf(element)))
            .Where(path => path.Fill != "none")
            .Select(path => (Data: (string?)path.Element.Attribute("d") is { } data ? NormalizePath(data) : null, path.Fill))
            .Where(path => path.Data is not null)
            .ToList();

        return paths.Count == 0
            ? null
            : new SvgIcon(box.Left, box.Top, box.Width, box.Height, paths.Select(path => path.Data!).ToList(), paths.Select(path => Color(path.Fill)).ToList());
    }

    // The nearest fill wins, a style declaration over the attribute of the same element, as in SVG.
    private static string? FillOf(XElement element)
    {
        for (var current = element; current is not null; current = current.Parent)
        {
            var fill = StyleFill((string?)current.Attribute("style")) ?? ((string?)current.Attribute("fill"))?.Trim();
            if (!string.IsNullOrEmpty(fill) && fill != "inherit")
            {
                return fill;
            }
        }

        return null;
    }

    private static string? StyleFill(string? style) => style?
        .Split(';')
        .Select(declaration => declaration.Split(':', 2))
        .Where(pair => pair.Length == 2 && pair[0].Trim() == "fill")
        .Select(pair => pair[1].Replace("!important", "", StringComparison.Ordinal).Trim())
        .LastOrDefault();

    // Null for no fill, currentColor, gradients and anything unreadable: those take the text colour.
    public static string? Color(string? fill)
    {
        var value = fill?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (value.StartsWith('#'))
        {
            var hex = value[1..];
            if (!hex.All(char.IsAsciiHexDigit))
            {
                return null;
            }

            // SVG puts the alpha last, WPF first.
            return hex.Length switch
            {
                3 => $"#{hex[0]}{hex[0]}{hex[1]}{hex[1]}{hex[2]}{hex[2]}".ToUpperInvariant(),
                4 => $"#{hex[3]}{hex[3]}{hex[0]}{hex[0]}{hex[1]}{hex[1]}{hex[2]}{hex[2]}".ToUpperInvariant(),
                6 => $"#{hex}".ToUpperInvariant(),
                8 => $"#{hex[6..]}{hex[..6]}".ToUpperInvariant(),
                _ => null,
            };
        }

        if (value.StartsWith("rgb(", StringComparison.Ordinal) && value.EndsWith(')'))
        {
            var parts = value[4..^1].Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
            var channels = parts.Select(Channel).ToArray();
            return channels.Length == 3 && channels.All(channel => channel is not null)
                ? $"#{channels[0]:X2}{channels[1]:X2}{channels[2]:X2}"
                : null;
        }

        return value is not ("currentcolor" or "transparent") && value.All(char.IsAsciiLetterLower) ? value : null;
    }

    private static int? Channel(string part)
    {
        var percent = part.EndsWith('%');
        return Number(percent ? part[..^1] : part) is { } number
            ? (int)Math.Round(Math.Clamp(percent ? number * 255 / 100 : number, 0, 255), MidpointRounding.AwayFromZero)
            : null;
    }

    // SVG allows "1.2.3", "-1-2" and arc flags glued to the next number ("a1 1 0 011 1"), WPF does not.
    // Spelled out with spaces it reads both. Null for anything that is not path data.
    public static string? NormalizePath(string data)
    {
        var output = new StringBuilder("F1");
        var command = '\0';
        var argument = 0;
        var tokens = 0;
        var index = 0;

        while (index < data.Length)
        {
            var current = data[index];
            if (char.IsWhiteSpace(current) || current == ',')
            {
                index++;
                continue;
            }

            if (++tokens > MaxTokens)
            {
                return null;
            }

            if (Commands.Contains(current))
            {
                if (command == '\0' && current is not ('M' or 'm'))
                {
                    return null;
                }

                command = current;
                argument = 0;
                output.Append(' ').Append(current);
                index++;
                continue;
            }

            if (command is '\0' or 'Z' or 'z')
            {
                return null;
            }

            // The large-arc and sweep flags are the fourth and fifth of each seven arc arguments.
            if (command is 'A' or 'a' && argument % 7 is 3 or 4)
            {
                if (current is not ('0' or '1'))
                {
                    return null;
                }

                output.Append(' ').Append(current);
                index++;
                argument++;
                continue;
            }

            var length = NumberLength(data, index);
            if (length == 0)
            {
                return null;
            }

            var number = double.Parse(data.AsSpan(index, length), NumberStyles.Float, CultureInfo.InvariantCulture);
            output.Append(' ').Append(number.ToString("0.######", CultureInfo.InvariantCulture));
            index += length;
            argument++;
        }

        return command == '\0' ? null : output.ToString();
    }

    private static (double Left, double Top, double Width, double Height)? ViewBox(XElement root)
    {
        if ((string?)root.Attribute("viewBox") is { } box)
        {
            var parts = box.Split([' ', ',', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 4
                && parts.Select(Number).ToArray() is [{ } left, { } top, { } width, { } height]
                && width > 0 && height > 0)
            {
                return (left, top, width, height);
            }

            return null;
        }

        return Number(Size(root, "width")) is { } w && Number(Size(root, "height")) is { } h && w > 0 && h > 0
            ? (0, 0, w, h)
            : null;
    }

    private static string? Size(XElement root, string name)
    {
        var value = ((string?)root.Attribute(name))?.Trim();
        return value is not null && value.EndsWith("px", StringComparison.Ordinal) ? value[..^2] : value;
    }

    private static double? Number(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : null;

    private static int NumberLength(string text, int start)
    {
        var index = start;
        if (index < text.Length && text[index] is '+' or '-')
        {
            index++;
        }

        var digits = 0;
        while (index < text.Length && char.IsAsciiDigit(text[index]))
        {
            index++;
            digits++;
        }

        if (index < text.Length && text[index] == '.')
        {
            index++;
            while (index < text.Length && char.IsAsciiDigit(text[index]))
            {
                index++;
                digits++;
            }
        }

        if (digits == 0)
        {
            return 0;
        }

        // An exponent only counts with digits, "2e" leaves the e as an unknown character.
        if (index < text.Length && text[index] is 'e' or 'E')
        {
            var exponent = index + 1;
            if (exponent < text.Length && text[exponent] is '+' or '-')
            {
                exponent++;
            }

            if (exponent < text.Length && char.IsAsciiDigit(text[exponent]))
            {
                while (exponent < text.Length && char.IsAsciiDigit(text[exponent]))
                {
                    exponent++;
                }

                index = exponent;
            }
        }

        return index - start;
    }
}

// The own mark of a tool when no icon file is there: two letters, since all three names start with C.
public static class ToolGlyph
{
    public static string Letters(ToolId tool) => tool switch
    {
        ToolId.Claude => "Cl",
        ToolId.Codex => "Cx",
        _ => "Cp",
    };
}
