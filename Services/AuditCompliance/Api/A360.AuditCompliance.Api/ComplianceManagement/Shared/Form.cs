using System.Net.Mail;
using A360.AuditCompliance.Api.AssetAudit.Shared;

namespace A360.AuditCompliance.Api.ComplianceManagement.Shared;

/// <summary>Reads a form's fields, collecting everything that is wrong so the screen can show it all at once.</summary>
public sealed class Form
{
    public Dictionary<string, string[]> Errors { get; } = [];

    public void Error(string field, string message) => Errors.TryAdd(field, [message]);

    public string Need(string? value, string field, string label, int max = AuditText.MaxText)
    {
        var text = Text(value, field, label, max);
        if (text is null) Error(field, $"{label} is required");
        return text ?? "";
    }

    public string? Text(string? value, string field, string label, int max = AuditText.MaxText)
    {
        var text = AuditText.Clean(value);
        if (text?.Length > max) Error(field, $"{label} can be at most {max} characters");
        return text;
    }

    /// <summary>One of the options; without a default it has to be chosen.</summary>
    public string Pick(string? value, string field, string label, IReadOnlyList<string> options, string? otherwise = null)
    {
        if (AuditText.Clean(value) is null)
        {
            if (otherwise is null) Error(field, $"{label} is required");
            return otherwise ?? "";
        }

        if (AuditText.Option(options, value) is { } option) return option;
        Error(field, $"{label} must be one of {string.Join(", ", options)}");
        return "";
    }

    public DateTime? Day(string? value, string field) => AuditText.Date(value, field, Errors);

    public DateTime NeedDay(string? value, string field, string label)
    {
        var day = Day(value, field);
        if (day is null) Error(field, $"{label} is required");
        return day ?? default;
    }

    public DateTime NeedMoment(string? value, string field, string label, ComplianceClock clock)
    {
        var moment = clock.Moment(value);
        if (moment is null) Error(field, AuditText.Clean(value) is null ? $"{label} is required" : "Give a date and time as yyyy-MM-ddTHH:mm");
        return moment ?? default;
    }

    public List<string> List(IReadOnlyCollection<string?>? values, string field, string label)
    {
        var list = (values ?? []).Select(AuditText.Clean).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (list.Count > 50 || list.Any(v => v.Length > AuditText.MaxText)) Error(field, $"{label} can have at most 50 lines of {AuditText.MaxText} characters");
        return list;
    }

    /// <summary>At least one email address, separated by commas or semicolons.</summary>
    public List<string> Emails(string? value, string field, string label)
    {
        List<string> list = [.. (value ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase)];
        if (list.Count == 0) Error(field, $"{label} is required");
        else if (list.Count > 50) Error(field, $"{label} can have at most 50 addresses");
        else if (list.Find(r => !MailAddress.TryCreate(r, out var address) || address.Address != r) is { } wrong) Error(field, $"{wrong} is not an email address");
        return list;
    }

    public int OneOf(int? value, int current, string field, params int[] options)
    {
        if (value is null) return current;
        if (!options.Contains(value.Value)) Error(field, $"{field} must be one of {string.Join(", ", options)}");
        return value.Value;
    }

    public void Check()
    {
        if (Errors.Count > 0) throw AuditProblem.Invalid(Errors);
    }
}
