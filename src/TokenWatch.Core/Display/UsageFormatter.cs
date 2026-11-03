using System.Globalization;

namespace TokenWatch.Core.Display;

// Number formats are spelled out per language instead of taken from a culture,
// so ICU differences between Linux and Windows cannot change the output.
public sealed class UsageFormatter
{
    private const string DefaultCurrency = "USD";

    private static readonly string[] CompactSuffixes = ["k", "M", "B"];

    private static readonly NumberFormatInfo GermanNumbers = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = ".",
    };

    private static readonly NumberFormatInfo EnglishNumbers = new()
    {
        NumberDecimalSeparator = ".",
        NumberGroupSeparator = ",",
    };

    private readonly Language _language;
    private readonly NumberFormatInfo _numbers;
    private readonly UiText _text;

    public UsageFormatter(Language language)
    {
        _language = language;
        _numbers = language == Language.English ? EnglishNumbers : GermanNumbers;
        _text = UiText.For(language);
    }

    private bool IsEnglish => _language == Language.English;

    public string Percent(double value)
    {
        var rounded = Math.Round(value, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture);
        return IsEnglish ? $"{rounded}%" : $"{rounded} %";
    }

    public string PercentRange(double low, double high)
    {
        var from = Math.Round(low, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture);
        return $"{from}–{Percent(high)}";
    }

    public string Count(double value) =>
        Math.Round(value, MidpointRounding.AwayFromZero).ToString("N0", _numbers);

    // Decimal arithmetic, so 9950 rounds to 10k and not to 9.9k through a binary fraction.
    public string CompactCount(long value)
    {
        if (value < 1_000)
        {
            return value.ToString("N0", _numbers);
        }

        decimal scaled = value;
        foreach (var suffix in CompactSuffixes)
        {
            scaled /= 1_000;
            var oneDecimal = Math.Round(scaled, 1, MidpointRounding.AwayFromZero);
            if (oneDecimal < 10)
            {
                return $"{oneDecimal.ToString("0.0", _numbers)}{suffix}";
            }

            var whole = Math.Round(scaled, MidpointRounding.AwayFromZero);
            if (whole < 1_000 || suffix == CompactSuffixes[^1])
            {
                return $"{whole.ToString("0", _numbers)}{suffix}";
            }
        }

        return value.ToString("N0", _numbers);
    }

    public string Multiplier(double value) =>
        $"{Math.Round(value, 1, MidpointRounding.AwayFromZero).ToString("0.0", _numbers)}×";

    public string Money(decimal value, string? unit)
    {
        var code = unit ?? DefaultCurrency;
        var sign = value < 0 ? "-" : "";
        var amount = Math.Abs(value).ToString("N2", _numbers);
        var symbol = code switch
        {
            "USD" => "$",
            "EUR" => "€",
            _ => null,
        };

        if (IsEnglish)
        {
            return symbol is null ? $"{sign}{code} {amount}" : $"{sign}{symbol}{amount}";
        }

        return $"{sign}{amount} {symbol ?? code}";
    }

    public string EstimatedCost(decimal value) => $"≈ {Money(value, DefaultCurrency)}";

    public string Duration(TimeSpan value)
    {
        if (value < TimeSpan.FromMinutes(1))
        {
            return _text.UnderOneMinute;
        }

        var parts = new List<string>();
        if (value.Days > 0)
        {
            parts.Add(IsEnglish ? $"{value.Days}d" : $"{value.Days} T.");
        }

        if (value.Hours > 0)
        {
            parts.Add(IsEnglish ? $"{value.Hours}h" : $"{value.Hours} Std.");
        }

        if (value.Minutes > 0 && value.Days == 0)
        {
            parts.Add(IsEnglish ? $"{value.Minutes}m" : $"{value.Minutes} Min.");
        }

        return string.Join(' ', parts);
    }

    public string Age(TimeSpan value)
    {
        if (value < TimeSpan.FromMinutes(1))
        {
            return _text.JustNow;
        }

        return IsEnglish ? $"{Duration(value)} ago" : $"vor {Duration(value)}";
    }

    public string Clock(DateTimeOffset time, TimeZoneInfo timeZone)
    {
        var local = TimeZoneInfo.ConvertTime(time, timeZone);
        if (!IsEnglish)
        {
            return $"{local.Hour:00}:{local.Minute:00}";
        }

        var hour = local.Hour % 12 == 0 ? 12 : local.Hour % 12;
        return $"{hour}:{local.Minute:00} {(local.Hour < 12 ? "AM" : "PM")}";
    }
}
