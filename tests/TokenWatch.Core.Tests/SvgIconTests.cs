using TokenWatch.Core.Display;
using TokenWatch.Core.Models;

namespace TokenWatch.Core.Tests;

public sealed class SvgIconTests
{
    [Fact]
    public void Reads_a_simple_icons_file()
    {
        var icon = SvgIcon.Parse("""<svg role="img" viewBox="0 0 24 24" xmlns="http://www.w3.org/2000/svg"><title>Test</title><path d="M0 0h24v24H0z"/></svg>""");

        Assert.NotNull(icon);
        Assert.Equal((0d, 0d, 24d, 24d), (icon.Left, icon.Top, icon.Width, icon.Height));
        Assert.Equal(["F1 M 0 0 h 24 v 24 H 0 z"], icon.Paths);
    }

    [Fact]
    public void Takes_every_filled_path_and_skips_hidden_and_unfilled_ones()
    {
        var icon = SvgIcon.Parse("""
            <svg viewBox="0 0 10 10">
              <defs><path d="M9 9h1"/></defs>
              <g><path d="M0 0h1"/></g>
              <path d="M2 2h1" fill="none"/>
              <path d="M4 4h1"/>
            </svg>
            """);

        Assert.Equal(["F1 M 0 0 h 1", "F1 M 4 4 h 1"], icon!.Paths);
    }

    [Fact]
    public void Falls_back_to_width_and_height()
    {
        var icon = SvgIcon.Parse("""<svg width="32px" height="16"><path d="M0 0L1 1"/></svg>""");

        Assert.Equal((0d, 0d, 32d, 16d), (icon!.Left, icon.Top, icon.Width, icon.Height));
    }

    [Theory]
    [InlineData("not xml")]
    [InlineData("""<html><path d="M0 0L1 1"/></html>""")]
    [InlineData("""<svg viewBox="0 0 24 24"></svg>""")]
    [InlineData("""<svg viewBox="0 0 0 24"><path d="M0 0L1 1"/></svg>""")]
    [InlineData("""<svg viewBox="0 0 24"><path d="M0 0L1 1"/></svg>""")]
    [InlineData("""<svg><path d="M0 0L1 1"/></svg>""")]
    [InlineData("""<svg viewBox="0 0 24 24"><path d="L0 0"/></svg>""")]
    public void Rejects_what_is_no_usable_icon(string text) =>
        Assert.Null(SvgIcon.Parse(text));

    [Fact]
    public void Ignores_a_document_type_with_entities()
    {
        var icon = SvgIcon.Parse("""
            <!DOCTYPE svg [<!ENTITY big "aaaaaaaaaa">]>
            <svg viewBox="0 0 24 24"><path d="M0 0L1 1"/></svg>
            """);

        Assert.NotNull(icon);
    }

    [Fact]
    public void Rejects_a_file_above_the_size_limit() =>
        Assert.Null(SvgIcon.Parse($"""<svg viewBox="0 0 24 24"><path d="M0 0{new string(' ', SvgIcon.MaxCharacters)}L1 1"/></svg>"""));

    [Theory]
    [InlineData("M1.2.3", "F1 M 1.2 0.3")]
    [InlineData("M-1-2l3-4", "F1 M -1 -2 l 3 -4")]
    [InlineData("m1,2 3,4z", "F1 m 1 2 3 4 z")]
    [InlineData("M0 0a1 1 0 011 1", "F1 M 0 0 a 1 1 0 0 1 1 1")]
    [InlineData("M0 0A1 1 0 1 0 2 2 1 1 0 0 1 3 3", "F1 M 0 0 A 1 1 0 1 0 2 2 1 1 0 0 1 3 3")]
    [InlineData("M1e2 2E-1", "F1 M 100 0.2")]
    [InlineData("M.5+.5", "F1 M 0.5 0.5")]
    [InlineData("M 0.0000001 1", "F1 M 0 1")]
    public void Spells_path_data_out_for_wpf(string data, string expected) =>
        Assert.Equal(expected, SvgIcon.NormalizePath(data));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("L0 0")]
    [InlineData("M0 0 X1 1")]
    [InlineData("M0 0z 1 1")]
    [InlineData("M0 0a1 1 0 2 1 1 1")]
    [InlineData("M0 0 -")]
    [InlineData("M0 0 2e")]
    public void Rejects_broken_path_data(string data) =>
        Assert.Null(SvgIcon.NormalizePath(data));

    [Fact]
    public void Glyphs_tell_the_tools_apart() =>
        Assert.Equal(3, Enum.GetValues<ToolId>().Select(ToolGlyph.Letters).Distinct().Count());
}
