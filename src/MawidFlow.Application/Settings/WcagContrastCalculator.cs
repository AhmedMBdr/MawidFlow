using System.Globalization;

namespace MawidFlow.Application.Settings;

/// <summary>
/// Computes WCAG 2.2 relative luminance contrast ratios for hex colors against pure white (<c>#FFFFFF</c>).
/// </summary>
public static class WcagContrastCalculator
{
    public const double MinAaNormalTextContrast = 4.5;

    public static bool TryComputeContrastAgainstWhite(string? hexColor, out double ratio)
    {
        ratio = 0.0;

        if (string.IsNullOrEmpty(hexColor) || hexColor.Length != 7 || hexColor[0] != '#')
        {
            return false;
        }

        if (!TryParseHexByte(hexColor.AsSpan(1, 2), out var rByte) ||
            !TryParseHexByte(hexColor.AsSpan(3, 2), out var gByte) ||
            !TryParseHexByte(hexColor.AsSpan(5, 2), out var bByte))
        {
            return false;
        }

        var rLin = Linearize(rByte / 255.0);
        var gLin = Linearize(gByte / 255.0);
        var bLin = Linearize(bByte / 255.0);

        var luminance = (0.2126 * rLin) + (0.7152 * gLin) + (0.0722 * bLin);
        ratio = (1.0 + 0.05) / (luminance + 0.05);
        return true;
    }

    public static bool MeetsAaNormalTextAgainstWhite(string? hexColor) =>
        TryComputeContrastAgainstWhite(hexColor, out var ratio) && ratio >= MinAaNormalTextContrast;

    private static double Linearize(double srgb) =>
        srgb <= 0.04045
            ? srgb / 12.92
            : Math.Pow((srgb + 0.055) / 1.055, 2.4);

    private static bool TryParseHexByte(ReadOnlySpan<char> span, out byte value)
    {
        if (!IsAsciiHexDigit(span[0]) || !IsAsciiHexDigit(span[1]))
        {
            value = 0;
            return false;
        }

        return byte.TryParse(span, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
    }

    private static bool IsAsciiHexDigit(char c) =>
        c is (>= '0' and <= '9') or (>= 'A' and <= 'F') or (>= 'a' and <= 'f');
}
