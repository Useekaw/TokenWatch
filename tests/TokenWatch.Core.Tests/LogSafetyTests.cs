using TokenWatch.Core.Logging;

namespace TokenWatch.Core.Tests;

public sealed class LogSafetyTests
{
    [Fact]
    public void Numbers_and_flags_stay_strings_are_masked()
    {
        var skeleton = LogSafety.Skeleton("""{"used_percent":42.5,"ok":true,"none":null,"plan":"plus"}""");

        Assert.Equal("""{used_percent:42.5,ok:true,none:null,plan:<string:4>}""", skeleton);
    }

    [Theory]
    [InlineData("""{"id":123456}""")]
    [InlineData("""{"account_id":123456}""")]
    [InlineData("""{"user_id":123456}""")]
    [InlineData("""{"accountId":123456}""")]
    [InlineData("""{"chatgptAccountId":123456}""")]
    public void Identifiers_are_masked_even_as_numbers(string json) =>
        Assert.DoesNotContain("123456", LogSafety.Skeleton(json));

    [Theory]
    [InlineData("""{"individual_limit":7}""")]
    [InlineData("""{"valid":7}""")]
    [InlineData("""{"limit_window_seconds":7}""")]
    public void Other_names_with_id_inside_stay_readable(string json) =>
        Assert.Contains(":7", LogSafety.Skeleton(json));

    [Fact]
    public void Map_keys_are_data()
    {
        var skeleton = LogSafety.Skeleton("""{"rateLimitsByLimitId":{"private-name":{"limitId":"x","primary":{"usedPercent":4}}}}""");

        Assert.DoesNotContain("private-name", skeleton);
        Assert.Contains("usedPercent:4", skeleton);
    }

    [Theory]
    [InlineData("""{"rateLimitUpsell":{"campaign":987}}""")]
    [InlineData("""{"rate_limit_upsell":{"campaign":987}}""")]
    public void Upsell_is_opaque(string json)
    {
        var skeleton = LogSafety.Skeleton(json);

        Assert.DoesNotContain("987", skeleton);
        Assert.DoesNotContain("campaign", skeleton);
    }

    [Theory]
    [InlineData("""{"credits":{"has_credits":true,"balance":"98765.4"}}""")]
    [InlineData("""{"rateLimits":{"credits":{"hasCredits":true,"balance":98765.4}}}""")]
    public void Credit_balance_is_opaque(string json)
    {
        var skeleton = LogSafety.Skeleton(json);

        Assert.DoesNotContain("98765", skeleton);
        Assert.Contains("balance:", skeleton);
    }

    [Fact]
    public void Credit_balance_null_stays_visible() =>
        Assert.Contains("balance:null", LogSafety.Skeleton("""{"credits":{"balance":null}}"""));

    [Fact]
    public void Long_arrays_are_cut()
    {
        var skeleton = LogSafety.Skeleton("[" + string.Join(',', Enumerable.Range(0, 25)) + "]");

        Assert.EndsWith(",<5 more>]", skeleton);
    }

    [Fact]
    public void Broken_json_shows_only_its_length() =>
        Assert.Equal("<not json, 11 chars>", LogSafety.Skeleton("secret text"));

    [Fact]
    public void Exceptions_show_type_and_frames_but_no_message()
    {
        Exception exception;
        try
        {
            throw new IOException("/home/someone/token", new InvalidOperationException("inner secret"));
        }
        catch (Exception caught)
        {
            exception = caught;
        }

        var text = LogSafety.Describe(exception);

        Assert.Contains("System.IO.IOException", text);
        Assert.Contains("System.InvalidOperationException", text);
        Assert.Contains(nameof(Exceptions_show_type_and_frames_but_no_message), text);
        Assert.DoesNotContain("someone", text);
        Assert.DoesNotContain("secret", text);
    }
}
