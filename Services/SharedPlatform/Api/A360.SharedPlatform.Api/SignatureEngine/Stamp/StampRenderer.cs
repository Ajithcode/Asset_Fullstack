using System.Globalization;
using System.Security;
using System.Text;

namespace A360.SharedPlatform.Api.SignatureEngine.Stamp;

/// <summary>
/// How a stamp looks beyond its words and colour: border colour and style, font and size, and for an image stamp its
/// picture (PNG bytes). Null parts keep the classic look.
/// </summary>
public sealed record StampLook(string? BorderColor = null, string? BorderStyle = null, string? Font = null, int? FontSize = null, byte[]? Image = null)
{
    public static readonly StampLook Classic = new();
}

/// <summary>Draws a stamp as SVG (all text escaped), for previews and for viewers to place on a page.</summary>
public static class StampRenderer
{
    public static string Svg(string text, string? subText, string? ringText, string shape, string color, bool doubleBorder, int rotation) =>
        Svg(text, subText, ringText, shape, color, doubleBorder, rotation, StampLook.Classic);

    public static string Svg(string text, string? subText, string? ringText, string shape, string color, bool doubleBorder, int rotation, StampLook look)
    {
        var c = Esc(color);
        var border = Esc(look.BorderColor ?? color);
        var font = Esc(StampFonts.All.FirstOrDefault(f => f.Equals(look.Font, StringComparison.OrdinalIgnoreCase)) is { } chosen ? $"'{chosen}', Arial, sans-serif" : "Arial, sans-serif");
        var doubled = doubleBorder || look.BorderStyle == StampBorderStyles.Double;
        var dash = look.BorderStyle switch
        {
            StampBorderStyles.Dashed => " stroke-dasharray=\"14 7\"",
            StampBorderStyles.Dotted => " stroke-dasharray=\"1 9\" stroke-linecap=\"round\"",
            _ => ""
        };
        var lines = (subText ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(3).ToList();
        var svg = new StringBuilder();

        // xlink:href, not href: the PDF library draws nothing for the plain one.
        if (look.Image is { Length: > 0 } image)
        {
            const int picture = 160;
            var width = Math.Max(picture, lines.Count == 0 ? 0 : lines.Max(l => l.Length) * 8) + 40;
            var height = picture + 30 + lines.Count * 18;
            svg.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" width=\"{width}\" height=\"{height}\" viewBox=\"0 0 {width} {height}\">");
            svg.Append(CultureInfo.InvariantCulture, $"<g transform=\"rotate({rotation} {width / 2} {height / 2})\" opacity=\"0.9\">");
            if (doubled || look.BorderStyle is not null)
            {
                svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"4\" y=\"4\" width=\"{width - 8}\" height=\"{height - 8}\" rx=\"6\" fill=\"none\" stroke=\"{border}\" stroke-width=\"3\"{dash}/>");
            }

            svg.Append(CultureInfo.InvariantCulture, $"<image x=\"{(width - picture) / 2}\" y=\"14\" width=\"{picture}\" height=\"{picture}\" preserveAspectRatio=\"xMidYMid meet\" xlink:href=\"data:image/png;base64,{Convert.ToBase64String(image)}\"/>");
            for (var i = 0; i < lines.Count; i++)
            {
                svg.Append(CultureInfo.InvariantCulture, $"<text x=\"{width / 2}\" y=\"{picture + 34 + i * 18}\" fill=\"{c}\" font-family=\"{font}\" font-size=\"13\" text-anchor=\"middle\">{Esc(lines[i])}</text>");
            }

            svg.Append("</g></svg>");
            return svg.ToString();
        }

        if (shape == StampShapes.Circle)
        {
            const int size = 240;
            var main = Math.Clamp(look.FontSize ?? 26, 12, 40);
            svg.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" width=\"{size}\" height=\"{size}\" viewBox=\"0 0 {size} {size}\">");
            svg.Append(CultureInfo.InvariantCulture, $"<g transform=\"rotate({rotation} 120 120)\" fill=\"none\" stroke=\"{border}\" opacity=\"0.9\">");
            svg.Append(CultureInfo.InvariantCulture, $"<circle cx=\"120\" cy=\"120\" r=\"112\" stroke-width=\"5\"{dash}/>");
            if (doubled || ringText is not null) svg.Append("<circle cx=\"120\" cy=\"120\" r=\"82\" stroke-width=\"2\"/>");
            if (ringText is not null)
            {
                // From the bottom clockwise, so that the middle of the text is at the top.
                svg.Append("<defs><path id=\"ring\" d=\"M 120,217 a 97,97 0 1,1 0,-194 a 97,97 0 1,1 0,194\"/></defs>");
                svg.Append(CultureInfo.InvariantCulture, $"<text fill=\"{c}\" stroke=\"none\" font-family=\"{font}\" font-size=\"15\" font-weight=\"bold\" letter-spacing=\"2\">");
                svg.Append($"<textPath xlink:href=\"#ring\" startOffset=\"50%\" text-anchor=\"middle\">{Esc(ringText.ToUpperInvariant())}</textPath></text>");
            }

            svg.Append(Lines(text, lines, 120, 120, main, 11, c, font, 150));
            svg.Append("</g></svg>");
            return svg.ToString();
        }

        var size2 = Math.Clamp(look.FontSize ?? 30, 12, 72);
        var widest = Math.Max(text.Length * size2 * 2 / 3, lines.Count == 0 ? 0 : lines.Max(l => l.Length) * 8);
        var boxWidth = Math.Clamp(widest + 48, 180, 640);
        var boxHeight = size2 + 36 + lines.Count * 17;
        var radius = shape == StampShapes.Rounded ? 14 : 2;
        svg.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" width=\"{boxWidth + 40}\" height=\"{boxHeight + 40}\" viewBox=\"0 0 {boxWidth + 40} {boxHeight + 40}\">");
        svg.Append(CultureInfo.InvariantCulture, $"<g transform=\"rotate({rotation} {(boxWidth + 40) / 2} {(boxHeight + 40) / 2})\" fill=\"none\" stroke=\"{border}\" opacity=\"0.9\">");
        svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"20\" y=\"20\" width=\"{boxWidth}\" height=\"{boxHeight}\" rx=\"{radius}\" stroke-width=\"5\"{dash}/>");
        if (doubled) svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"28\" y=\"28\" width=\"{boxWidth - 16}\" height=\"{boxHeight - 16}\" rx=\"{Math.Max(1, radius - 6)}\" stroke-width=\"2\"/>");
        svg.Append(Lines(text, lines, (boxWidth + 40) / 2, 20 + 18 + size2 * 4 / 5, size2, 13, c, font, boxWidth - 24, top: true));
        svg.Append("</g></svg>");
        return svg.ToString();
    }

    /// <param name="y">Middle of the block, or (top) the baseline of the main text.</param>
    private static string Lines(string text, IReadOnlyList<string> subLines, int x, int y, int size, int subSize, string color, string font, int maxWidth, bool top = false)
    {
        var mainY = top ? y : subLines.Count == 0 ? y + size / 3 : y - (subLines.Count - 1) * 8;
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture,
            $"<text x=\"{x}\" y=\"{mainY}\" fill=\"{color}\" stroke=\"none\" font-family=\"{font}\" font-size=\"{size}\" font-weight=\"bold\" text-anchor=\"middle\" textLength=\"{Math.Min(maxWidth, text.Length * size * 2 / 3)}\" lengthAdjust=\"spacingAndGlyphs\">{Esc(text.ToUpperInvariant())}</text>");
        for (var i = 0; i < subLines.Count; i++)
        {
            sb.Append(CultureInfo.InvariantCulture,
                $"<text x=\"{x}\" y=\"{mainY + size / 2 + 10 + i * 17}\" fill=\"{color}\" stroke=\"none\" font-family=\"{font}\" font-size=\"{subSize}\" text-anchor=\"middle\">{Esc(subLines[i])}</text>");
        }

        return sb.ToString();
    }

    private static string Esc(string value) => SecurityElement.Escape(value) ?? "";
}
