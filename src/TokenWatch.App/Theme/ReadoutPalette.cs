using System.Windows.Media;
using TokenWatch.Core.Display;

namespace TokenWatch.App.Theme;

// The readout sits on the Windows taskbar, so it follows the taskbar's light or dark, not the app's.
// The scheme picks the tones, text shades are darkened on light bars for contrast like in the popover.
internal sealed record ReadoutPalette(
    Brush Text,
    Brush Secondary,
    Brush Hover,
    Brush Floating,
    Brush Stroke,
    Brush Idle,
    Brush Caution,
    Brush Alert,
    Brush Under)
{
    private static readonly ReadoutPalette Windows11Dark = Of(
        0xFFFFFFFF, 0xFFC5C5C5, 0x14FFFFFF, 0xF22C2C2C, 0x33FFFFFF, 0xFF9D9D9D, 0xFFF7A440, 0xFFFF99A4, 0xFF6CCB5F);

    private static readonly ReadoutPalette Windows11Light = Of(
        0xFF1A1A1A, 0xFF5D5D5D, 0x10000000, 0xF2F9F9F9, 0x1F000000, 0xFF717171, 0xFF9A4A00, 0xFFC42B1C, 0xFF0F7B0F);

    private static readonly ReadoutPalette GruvboxDark = Of(
        0xFFDDC7A1, 0xFFA89984, 0x14DDC7A1, 0xF2282828, 0xFF45403D, 0xFF928374, 0xFFE78A4E, 0xFFEA6962, 0xFFA9B665);

    private static readonly ReadoutPalette GruvboxLight = Of(
        0xFF4F3829, 0xFF6F5A4A, 0x104F3829, 0xF2FBF1C7, 0xFFD5C4A1, 0xFF7C6553, 0xFF8F4A05, 0xFFC14A4A, 0xFF56601F);

    public static ReadoutPalette For(ColorScheme scheme, bool taskbarIsLight) => (scheme, taskbarIsLight) switch
    {
        (ColorScheme.Gruvbox, true) => GruvboxLight,
        (ColorScheme.Gruvbox, false) => GruvboxDark,
        (_, true) => Windows11Light,
        _ => Windows11Dark,
    };

    private static ReadoutPalette Of(params uint[] argb)
    {
        var brushes = argb.Select(value =>
        {
            var brush = new SolidColorBrush(Color.FromArgb((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value));
            brush.Freeze();
            return (Brush)brush;
        }).ToArray();
        return new ReadoutPalette(brushes[0], brushes[1], brushes[2], brushes[3], brushes[4], brushes[5], brushes[6], brushes[7], brushes[8]);
    }
}
