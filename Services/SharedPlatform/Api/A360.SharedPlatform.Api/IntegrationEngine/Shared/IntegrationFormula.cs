using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace A360.SharedPlatform.Api.IntegrationEngine.Shared;

/// <summary>
/// Formula mappings: text with the record's fields in it ("{firstName} {lastName}"), or a sum when it starts with "="
/// ("={qty} * {unitPrice}": numbers, + - * / and brackets). {value} is the row's own source field.
/// </summary>
public static class IntegrationFormula
{
    private static readonly Regex Placeholder = new(@"\{([A-Za-z0-9_.-]{1,300})\}", RegexOptions.Compiled);

    /// <summary>What is wrong with a formula (null: nothing).</summary>
    public static string? Problem(string? formula)
    {
        if (string.IsNullOrWhiteSpace(formula)) return "write the formula, e.g. {firstName} {lastName} or ={qty} * {price}";
        if (!Placeholder.IsMatch(formula)) return "a formula names at least one field, e.g. {assetCode}";
        if (!formula.TrimStart().StartsWith('=')) return null;
        try
        {
            _ = new Sum(Placeholder.Replace(formula.Trim()[1..], "1")).Value();
            return null;
        }
        catch (FormatException problem)
        {
            return problem.Message;
        }
    }

    public static JsonNode? Run(string formula, JsonNode? record, JsonNode? own)
    {
        var sum = formula.TrimStart().StartsWith('=');
        var (found, empty) = (0, 0);
        var text = Placeholder.Replace(sum ? formula.Trim()[1..] : formula, match =>
        {
            var name = match.Groups[1].Value;
            var value = IntegrationJson.Text(name == "value" ? own : IntegrationJson.Get(record, name))?.Trim();
            if (string.IsNullOrEmpty(value))
            {
                empty++;
                return "";
            }

            found++;
            if (!sum) return value;
            return decimal.TryParse(value, NumberStyles.Number | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var number)
                ? number.ToString(CultureInfo.InvariantCulture) : throw new FormatException($"{name}: \"{IntegrationText.Cut(value, 50)}\" isn't a number");
        });
        if (found == 0 || (sum && empty > 0)) return null;
        return sum ? JsonValue.Create(new Sum(text).Value()) : JsonValue.Create(text.Trim());
    }

    private sealed class Sum(string text)
    {
        private int _at;
        private int _depth;

        public decimal Value()
        {
            try
            {
                var result = Terms();
                Skip();
                return _at == text.Length ? result : throw new FormatException($"the formula stops making sense at \"{IntegrationText.Cut(text[_at..], 20)}\"");
            }
            catch (OverflowException)
            {
                throw new FormatException("the result is too large");
            }
        }

        private void Skip()
        {
            while (_at < text.Length && char.IsWhiteSpace(text[_at])) _at++;
        }

        private bool Take(char c)
        {
            Skip();
            if (_at >= text.Length || text[_at] != c) return false;
            _at++;
            return true;
        }

        private decimal Terms()
        {
            var left = Factors();
            while (true)
            {
                if (Take('+')) left += Factors();
                else if (Take('-')) left -= Factors();
                else return left;
            }
        }

        private decimal Factors()
        {
            var left = Single();
            while (true)
            {
                if (Take('*')) left *= Single();
                else if (Take('/')) left = Single() is var by && by == 0 ? throw new FormatException("the formula divides by zero") : left / by;
                else return left;
            }
        }

        private decimal Single()
        {
            if (++_depth > 100) throw new FormatException("the formula is nested too deep");
            try
            {
                if (Take('-')) return -Single();
                if (Take('('))
                {
                    var inside = Terms();
                    return Take(')') ? inside : throw new FormatException("a bracket isn't closed");
                }

                Skip();
                var start = _at;
                while (_at < text.Length && (char.IsAsciiDigit(text[_at]) || text[_at] == '.')) _at++;
                return decimal.TryParse(text[start.._at], NumberStyles.Number, CultureInfo.InvariantCulture, out var number)
                    ? number : throw new FormatException("a sum has numbers, fields, + - * / and brackets");
            }
            finally
            {
                _depth--;
            }
        }
    }
}
