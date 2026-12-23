using System.Globalization;
using A360.Domain.Notifications;
using A360.Repository.Outbox;
using A360.Repository.Sequences;

namespace A360.SharedPlatform.Api.ChecklistEngine.Shared;

public sealed class ChecklistEngineSettings
{
    public const string SectionName = "ChecklistEngine";

    public bool NotificationsEnabled { get; set; } = true;

    /// <summary>Roles told about every failed checklist, besides its starter / assignee and the notification rules.</summary>
    public List<string> FailureNotifyRoles { get; set; } = [];

    /// <summary>Front-end path of a checklist; {id} is replaced.</summary>
    public string RunLink { get; set; } = "/shared-platform/checklist-engine/checklists/{id}";

    /// <summary>Modules a template can be reused in (Reusable Across Modules); a client may add more in configuration.</summary>
    public List<string> Modules { get; set; } =
        ["Maintenance", "Inspection", "Inventory", "Operations", "WIP", "Compliance", "Audit", "IoT", "Project", "Movement & Custody"];

    /// <summary>What a template can apply to (Applicable To).</summary>
    public List<string> ApplicableTo { get; set; } = ["Asset", "Location", "Facility", "Work Order", "Vehicle", "Project"];

    /// <summary>SLA / Frequency choices of a template.</summary>
    public List<string> Frequencies { get; set; } = ["On Demand", "Per Use", "Daily", "Weekly", "Fortnightly", "Monthly", "Quarterly", "Half-Yearly", "Yearly"];

    /// <summary>Shared categories added when the service starts (only those missing; clients add their own).</summary>
    public List<string> DefaultCategories { get; set; } =
        ["Maintenance", "Compliance", "Safety", "Environment", "Operations", "Inventory", "Quality", "Calibration", "Facility", "Security", "Fleet", "Project"];
}

/// <summary>Record numbers from Administration › Numbering Sequences, falling back to ITM- / CHK- / CLR- counters.</summary>
public sealed class ChecklistNumbers(INumberingService numbering)
{
    public const string Module = "Shared Platform Services";

    private static readonly NumberingDefault Item = new("platform_checklist_item", n => $"ITM-{n:D6}");
    private static readonly NumberingDefault Template = new("platform_checklist_template", n => $"CHK-{n:D5}");
    private static readonly NumberingDefault Run = new("platform_checklist_run", n => $"CLR-{n:D6}");

    public Task<string> ItemAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Checklist Item", Item, clientId, cancellationToken);

    public Task<string> TemplateAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Checklist Template", Template, clientId, cancellationToken);

    public Task<string> RunAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Checklist", Run, clientId, cancellationToken);

    /// <summary>The code the next item would get (shown on the New Checklist Item form); not taken.</summary>
    public Task<string?> NextItemCodeAsync(string? clientId, CancellationToken cancellationToken) => PeekAsync("Checklist Item", Item, clientId, cancellationToken);

    /// <summary>The code the next template would get; not taken.</summary>
    public Task<string?> NextTemplateCodeAsync(string? clientId, CancellationToken cancellationToken) => PeekAsync("Checklist Template", Template, clientId, cancellationToken);

    private async Task<string?> PeekAsync(string recordType, NumberingDefault fallback, string? clientId, CancellationToken cancellationToken)
    {
        if (numbering is not NumberingService service)
        {
            return null;
        }

        var peek = await service.PeekAsync(Module, recordType, clientId, null, fallback.CounterName, cancellationToken);
        return peek.NextNumber ?? fallback.Format(peek.CounterValue + 1);
    }
}

/// <summary>
/// The rules of a checklist item: what a valid definition is, and how an answer is read and judged
/// (Pass / Fail for Pass-Fail, Yes-No, Numeric with limits and Choice with passing options; Recorded for the rest).
/// </summary>
public static class ChecklistItemRules
{
    public const int MaxTextLength = 500;
    public const int MaxAnswerLength = 4000;

    /// <summary>Trims text and spells types, actions and options the canonical way.</summary>
    public static ChecklistItemDefinition Normalize(ChecklistItemDefinition definition)
    {
        static string Canonical(string? value, IEnumerable<string> known, string fallback) =>
            value is null ? fallback : known.FirstOrDefault(k => k.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase)) ?? value.Trim();

        definition.Text = definition.Text?.Trim()!;
        definition.HelpText = Clean(definition.HelpText);
        definition.ResponseType = Canonical(definition.ResponseType, ChecklistResponseTypes.All, ChecklistResponseTypes.PassFail);
        definition.FailureAction = Canonical(definition.FailureAction, ChecklistFailureActions.All, ChecklistFailureActions.None);
        definition.Unit = Clean(definition.Unit);
        definition.ExpectedValue = Clean(definition.ExpectedValue);
        definition.Options = definition.ResponseType == ChecklistResponseTypes.Choice
            ? (definition.Options ?? []).Select(o => o?.Trim() ?? "").ToList()
            : [];
        definition.PassOptions = definition.ResponseType == ChecklistResponseTypes.Choice
            ? (definition.PassOptions ?? []).Select(p => definition.Options.FirstOrDefault(o => o.Equals(p?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? p?.Trim() ?? "").ToList()
            : [];
        if (definition.ResponseType == ChecklistResponseTypes.YesNo)
        {
            definition.ExpectedValue = Canonical(definition.ExpectedValue, ["Yes", "No"], "Yes");
        }

        if (definition.ResponseType != ChecklistResponseTypes.Numeric)
        {
            definition.MinValue = null;
            definition.MaxValue = null;
            definition.Unit = null;
            definition.DataType = null;
        }
        else
        {
            definition.DataType = Canonical(definition.DataType, ChecklistDataTypes.All, ChecklistDataTypes.Number);
        }

        if (definition.ResponseType != ChecklistResponseTypes.Text)
        {
            definition.MaxLength = null;
            definition.Multiline = false;
        }

        definition.FileTypes = definition.ResponseType == ChecklistResponseTypes.Attachment
            ? (definition.FileTypes ?? []).Where(t => !string.IsNullOrWhiteSpace(t))
                .Select(t => Canonical(t, ChecklistFileTypes.All, t.Trim())).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : [];
        return definition;
    }

    /// <summary>Problems with a definition, as "field: message".</summary>
    public static List<string> Validate(ChecklistItemDefinition? definition)
    {
        var errors = new List<string>();
        if (definition is null)
        {
            errors.Add("Definition is required.");
            return errors;
        }

        if (string.IsNullOrWhiteSpace(definition.Text) || definition.Text.Length > MaxTextLength) errors.Add($"Text is required (at most {MaxTextLength} characters).");
        if (!ChecklistResponseTypes.All.Contains(definition.ResponseType)) errors.Add($"Response type must be one of {string.Join(", ", ChecklistResponseTypes.All)}.");
        if (!ChecklistFailureActions.All.Contains(definition.FailureAction)) errors.Add($"Failure action must be one of {string.Join(", ", ChecklistFailureActions.All)}.");
        if (definition.Weight is < 0 or > 1000) errors.Add("Weight must be between 0 and 1000.");
        if (definition.HelpText?.Length > 2000) errors.Add("Help text is at most 2000 characters.");

        switch (definition.ResponseType)
        {
            case ChecklistResponseTypes.Choice:
                if (definition.Options.Count < 2) errors.Add("A choice needs at least two options.");
                if (definition.Options.Any(o => o.Length is 0 or > 100)) errors.Add("Options are 1–100 characters.");
                if (definition.Options.Distinct(StringComparer.OrdinalIgnoreCase).Count() != definition.Options.Count) errors.Add("Each option may be listed once.");
                if (definition.PassOptions.Any(p => !definition.Options.Contains(p))) errors.Add("Passing options must be among the options.");
                break;
            case ChecklistResponseTypes.Numeric:
                if (definition.MinValue is { } min && definition.MaxValue is { } max && min > max) errors.Add("The lowest passing value is above the highest.");
                if (!ChecklistDataTypes.All.Contains(definition.DataType)) errors.Add($"Data type must be {string.Join(" or ", ChecklistDataTypes.All)}.");
                if (definition.DataType == ChecklistDataTypes.Integer && (definition.MinValue % 1 is not (null or 0) || definition.MaxValue % 1 is not (null or 0)))
                    errors.Add("Whole-number items need whole-number limits.");
                if (definition.Unit?.Length > 20) errors.Add("Unit is at most 20 characters.");
                break;
            case ChecklistResponseTypes.Text:
                if (definition.MaxLength is < 1 or > MaxAnswerLength) errors.Add($"Maximum length is 1–{MaxAnswerLength} characters.");
                break;
            case ChecklistResponseTypes.Attachment:
                if (definition.FileTypes.Any(t => !ChecklistFileTypes.All.Contains(t))) errors.Add($"File types are {string.Join(", ", ChecklistFileTypes.All)}.");
                break;
        }

        if (definition.Critical && !ChecklistResponseTypes.CanFail(definition.ResponseType))
            errors.Add("Only items that can fail (Pass/Fail, Yes/No, Numeric, Choice) can be critical.");
        if (definition.FailureAction != ChecklistFailureActions.None && !ChecklistResponseTypes.CanFail(definition.ResponseType))
            errors.Add("Only items that can fail can have a failure action.");
        return errors;
    }

    /// <summary>
    /// Reads an answer: its canonical form and its outcome. Throws <see cref="PlatformException"/> (400) for an answer
    /// the item can't take.
    /// </summary>
    public static (string? Answer, string? Outcome) Judge(ChecklistItemDefinition item, string? answer, bool notApplicable, IReadOnlyCollection<string> attachments)
    {
        if (notApplicable)
        {
            return item.AllowNotApplicable
                ? (null, ChecklistItemOutcomes.NotApplicable)
                : throw PlatformException.Invalid($"\"{item.Text}\" can't be marked not applicable.");
        }

        var value = Clean(answer);
        if (value is null)
        {
            // A photo item is answered by its attachments.
            return ChecklistResponseTypes.IsFile(item.ResponseType) && attachments.Count > 0 ? (null, ChecklistItemOutcomes.Recorded) : (null, null);
        }

        if (value.Length > (item.MaxLength ?? MaxAnswerLength))
        {
            throw PlatformException.Invalid($"The answer to \"{item.Text}\" is longer than {item.MaxLength ?? MaxAnswerLength} characters.");
        }

        switch (item.ResponseType)
        {
            case ChecklistResponseTypes.PassFail:
            {
                var canonical = OneOf(value, [ChecklistItemOutcomes.Pass, ChecklistItemOutcomes.Fail], item);
                return (canonical, canonical);
            }
            case ChecklistResponseTypes.YesNo:
            {
                var canonical = OneOf(value, ["Yes", "No"], item);
                return (canonical, canonical.Equals(item.ExpectedValue ?? "Yes", StringComparison.OrdinalIgnoreCase) ? ChecklistItemOutcomes.Pass : ChecklistItemOutcomes.Fail);
            }
            case ChecklistResponseTypes.Numeric:
            {
                if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
                {
                    throw PlatformException.Invalid($"\"{item.Text}\" needs a number.");
                }

                if (item.DataType == ChecklistDataTypes.Integer && number % 1 != 0)
                {
                    throw PlatformException.Invalid($"\"{item.Text}\" needs a whole number.");
                }

                var canonical = number.ToString(CultureInfo.InvariantCulture);
                if (item.MinValue is null && item.MaxValue is null)
                {
                    return (canonical, ChecklistItemOutcomes.Recorded);
                }

                var inRange = (item.MinValue is not { } min || number >= min) && (item.MaxValue is not { } max || number <= max);
                return (canonical, inRange ? ChecklistItemOutcomes.Pass : ChecklistItemOutcomes.Fail);
            }
            case ChecklistResponseTypes.Choice:
            {
                var canonical = OneOf(value, item.Options, item);
                return item.PassOptions.Count == 0
                    ? (canonical, ChecklistItemOutcomes.Recorded)
                    : (canonical, item.PassOptions.Contains(canonical, StringComparer.OrdinalIgnoreCase) ? ChecklistItemOutcomes.Pass : ChecklistItemOutcomes.Fail);
            }
            case ChecklistResponseTypes.Date:
                return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var date)
                    ? (date.ToString("O", CultureInfo.InvariantCulture), ChecklistItemOutcomes.Recorded)
                    : throw PlatformException.Invalid($"\"{item.Text}\" needs a date.");
            default:
                return (value, ChecklistItemOutcomes.Recorded);
        }
    }

    /// <summary>How the answer box is shown, e.g. "Number (0 – 20 bar)", "Dropdown (Normal / Abnormal)", "File (Image / PDF)".</summary>
    public static string InputTypeLabel(ChecklistItemDefinition item)
    {
        static string N(decimal? value) => value?.ToString("0.####", CultureInfo.InvariantCulture) ?? "";
        var unit = item.Unit is null ? "" : $" {item.Unit}";
        return item.ResponseType switch
        {
            ChecklistResponseTypes.Numeric => (item.DataType == ChecklistDataTypes.Integer ? "Whole number" : "Number") + (item.MinValue, item.MaxValue) switch
            {
                (null, null) => unit.Length > 0 ? $" ({unit.Trim()})" : "",
                ({ } min, { } max) => $" ({N(min)} – {N(max)}{unit})",
                ({ } min, null) => $" (≥ {N(min)}{unit})",
                (null, { } max) => $" (≤ {N(max)}{unit})"
            },
            ChecklistResponseTypes.Choice => $"Dropdown ({string.Join(" / ", item.Options)})",
            ChecklistResponseTypes.YesNo => "Yes / No",
            ChecklistResponseTypes.PassFail => "Pass / Fail",
            ChecklistResponseTypes.Text => (item.Multiline ? "Multiline Text" : "Text") + (item.MaxLength is { } length ? $" (≤ {length} chars)" : ""),
            ChecklistResponseTypes.Date => "Date",
            ChecklistResponseTypes.Photo => "Photo",
            ChecklistResponseTypes.Attachment => "File" + (item.FileTypes.Count > 0 ? $" ({string.Join(" / ", item.FileTypes)})" : ""),
            ChecklistResponseTypes.Signature => "Digital Signature",
            _ => item.ResponseType
        };
    }

    private static string OneOf(string value, IReadOnlyCollection<string> allowed, ChecklistItemDefinition item) =>
        allowed.FirstOrDefault(a => a.Equals(value, StringComparison.OrdinalIgnoreCase))
        ?? throw PlatformException.Invalid($"\"{item.Text}\" takes {string.Join(" / ", allowed)}.");

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>Tells people about a failed checklist through the Notifications module (shared outbox, sent once).</summary>
public sealed class ChecklistNotifier(IOutbox outbox, ChecklistEngineSettings settings)
{
    public const string SourceModule = "Shared Platform Services";

    public Task FailedAsync(ChecklistRun run, CancellationToken cancellationToken)
    {
        var users = new[] { run.StartedBy, run.AssignedTo }.Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u!)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (!settings.NotificationsEnabled || users.Count + settings.FailureNotifyRoles.Count == 0)
        {
            return Task.CompletedTask;
        }

        var failed = run.Items.Where(i => i.Outcome == ChecklistItemOutcomes.Fail).ToList();
        var listed = string.Join("; ", failed.Take(5).Select(i => (i.Definition.Critical ? "[critical] " : "") + i.Definition.Text));
        return outbox.EnqueueAsync(PlatformNotifications.MessageType, $"chk-run:{run.Id}:failed", new NotificationEvent(
            $"chk-run:{run.Id}:failed",
            NotificationEventTypes.ChecklistFailed,
            run.SourceModule ?? SourceModule,
            $"Checklist failed: {run.TemplateName}" + (run.AssetCode is { } asset ? $" — {asset}" : ""),
            $"{run.Number}: {failed.Count} item(s) failed" + (run.Score is { } score ? $", score {score:0.#}%" : "") + $". {listed}"
            + (failed.Count > 5 ? " …" : ""),
            run.CriticalFailedCount > 0 ? NotificationSeverities.High : NotificationSeverities.Medium,
            run.AssetId,
            run.SourceNumber ?? run.Number,
            run.Link ?? settings.RunLink.Replace("{id}", run.Id),
            users,
            settings.FailureNotifyRoles,
            run.ClientId,
            run.CompletedAt ?? DateTime.UtcNow), cancellationToken);
    }
}
