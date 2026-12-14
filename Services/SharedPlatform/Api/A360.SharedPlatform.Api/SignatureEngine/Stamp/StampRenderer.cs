using System.Globalization;
using System.Security;
using System.Text;

namespace A360.SharedPlatform.Api.SignatureEngine.Stamp;

/// <summary>Draws a stamp as SVG (all text escaped), for previews and for viewers to place on a page.</summary>
public static class StampRenderer
{
    public static string Svg(string text, string? subText, string? ringText, string shape, string color, bool doubleBorder, int rotation)
    {
        var c = Esc(color);
        var svg = new StringBuilder();
        if (shape == StampShapes.Circle)
        {
            const int size = 240;
            svg.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{size}\" height=\"{size}\" viewBox=\"0 0 {size} {size}\">");
            svg.Append(CultureInfo.InvariantCulture, $"<g transform=\"rotate({rotation} 120 120)\" fill=\"none\" stroke=\"{c}\" opacity=\"0.9\">");
            svg.Append(CultureInfo.InvariantCulture, $"<circle cx=\"120\" cy=\"120\" r=\"112\" stroke-width=\"5\"/>");
            if (doubleBorder || ringText is not null) svg.Append("<circle cx=\"120\" cy=\"120\" r=\"82\" stroke-width=\"2\"/>");
            if (ringText is not null)
            {
                svg.Append("<defs><path id=\"ring\" d=\"M 120,120 m -97,0 a 97,97 0 1,1 194,0 a 97,97 0 1,1 -194,0\"/></defs>");
                svg.Append(CultureInfo.InvariantCulture, $"<text fill=\"{c}\" stroke=\"none\" font-family=\"Arial, sans-serif\" font-size=\"15\" font-weight=\"bold\" letter-spacing=\"2\">");
                svg.Append($"<textPath href=\"#ring\" startOffset=\"50%\" text-anchor=\"middle\">{Esc(ringText.ToUpperInvariant())}</textPath></text>");
            }

            svg.Append(Lines(text, subText, 120, 120, 26, 13, c, 150));
            svg.Append("</g></svg>");
            return svg.ToString();
        }

        var width = Math.Clamp(Math.Max(text.Length * 19, (subText?.Length ?? 0) * 8) + 48, 180, 480);
        const int height = 96;
        var radius = shape == StampShapes.Rounded ? 14 : 2;
        svg.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{width + 40}\" height=\"{height + 40}\" viewBox=\"0 0 {width + 40} {height + 40}\">");
        svg.Append(CultureInfo.InvariantCulture, $"<g transform=\"rotate({rotation} {(width + 40) / 2} {(height + 40) / 2})\" fill=\"none\" stroke=\"{c}\" opacity=\"0.9\">");
        svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"20\" y=\"20\" width=\"{width}\" height=\"{height}\" rx=\"{radius}\" stroke-width=\"5\"/>");
        if (doubleBorder) svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"28\" y=\"28\" width=\"{width - 16}\" height=\"{height - 16}\" rx=\"{Math.Max(1, radius - 6)}\" stroke-width=\"2\"/>");
        svg.Append(Lines(text, subText, (width + 40) / 2, (height + 40) / 2, 30, 13, c, width - 24));
        svg.Append("</g></svg>");
        return svg.ToString();
    }

    private static string Lines(string text, string? subText, int x, int y, int size, int subSize, string color, int maxWidth)
    {
        var main = $"<text x=\"{x}\" y=\"{(subText is null ? y + size / 3 : y)}\" fill=\"{color}\" stroke=\"none\" font-family=\"Arial, sans-serif\" font-size=\"{size}\" font-weight=\"bold\" text-anchor=\"middle\" textLength=\"{Math.Min(maxWidth, text.Length * size * 2 / 3)}\" lengthAdjust=\"spacingAndGlyphs\">{Esc(text.ToUpperInvariant())}</text>";
        return subText is null
            ? main
            : main + $"<text x=\"{x}\" y=\"{y + size - 4}\" fill=\"{color}\" stroke=\"none\" font-family=\"Arial, sans-serif\" font-size=\"{subSize}\" text-anchor=\"middle\">{Esc(subText)}</text>";
    }

    private static string Esc(string value) => SecurityElement.Escape(value) ?? "";
}
