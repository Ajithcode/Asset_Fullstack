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
}

/// <summary>Record numbers from Administration › Numbering Sequences, falling back to CHI- / CHK- / CLR- counters.</summary>
public sealed class ChecklistNumbers(INumberingService numbering)
{
    public const string Module = "Shared Platform Services";

    private static readonly NumberingDefault Item = new("platform_checklist_item", n => $"CHI-{n:D5}");
    private static readonly NumberingDefault Template = new("platform_checklist_template", n => $"CHK-{n:D4}");
    private static readonly NumberingDefault Run = new("platform_checklist_run", n => $"CLR-{n:D6}");

    public Task<string> ItemAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Checklist Item", Item, clientId, cancellationToken);

    public Task<string> TemplateAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Checklist Template", Template, clientId, cancellationToken);

    public Task<string> RunAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Checklist", Run, clientId, cancellationToken);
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
        }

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
            return item.ResponseType == ChecklistResponseTypes.Photo && attachments.Count > 0 ? (null, ChecklistItemOutcomes.Recorded) : (null, null);
        }

        if (value.Length > MaxAnswerLength)
        {
            throw PlatformException.Invalid($"The answer to \"{item.Text}\" is longer than {MaxAnswerLength} characters.");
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
