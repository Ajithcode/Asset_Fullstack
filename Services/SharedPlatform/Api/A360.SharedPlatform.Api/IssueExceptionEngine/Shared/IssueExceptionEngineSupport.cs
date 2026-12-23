using A360.Repository.Sequences;
using A360.Security;

namespace A360.SharedPlatform.Api.IssueExceptionEngine.Shared;

public sealed class IssueExceptionEngineSettings
{
    public const string SectionName = "IssueExceptionEngine";

    /// <summary>Category choices (categories already used are added to the options too).</summary>
    public List<string> Categories { get; set; } =
        ["Equipment", "Sensor", "Data / Mapping", "Access Control", "Safety", "Software", "Network", "Facility", "Quality", "Process", "Other"];

    public List<string> InvestigationTypes { get; set; } = ["Technical", "Process", "Safety", "Quality", "Data Quality", "Compliance", "Security", "Environmental"];

    /// <summary>Current Phase choices of an investigation; a new one starts in the first.</summary>
    public List<string> InvestigationPhases { get; set; } = ["Evidence Collection", "Data Analysis", "Hypothesis Testing", "Review"];

    public List<string> VerificationMethods { get; set; } =
        ["On-site Inspection", "Remote Monitoring", "Test / Validation", "Document Review", "User Confirmation"];

    /// <summary>Hours to resolve a record, by priority (24×7); the record's due time and SLA status come from it.</summary>
    public Dictionary<string, double> ResolutionHours { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        [IssuePriorities.Critical] = 4, [IssuePriorities.High] = 24, [IssuePriorities.Medium] = 72, [IssuePriorities.Low] = 168
    };

    /// <summary>Closing needs an approval after verification.</summary>
    public bool RequireClosureApproval { get; set; } = true;

    /// <summary>Who signs a closure off, each once (none given: Asset Owner, Maintenance Manager, Quality / HSE).</summary>
    public List<string> ClosureApprovalRoles { get; set; } = [];

    /// <summary>The sign-offs a closure needs; none when approval isn't required.</summary>
    public IReadOnlyList<string> SignOffRoles =>
        !RequireClosureApproval ? [] : ClosureApprovalRoles.Count > 0 ? ClosureApprovalRoles : ["Asset Owner", "Maintenance Manager", "Quality / HSE"];

    /// <summary>Days after a CAPA is completed before its effectiveness counts.</summary>
    public int ObservationDays { get; set; } = 30;

    public bool NotificationsEnabled { get; set; } = true;

    /// <summary>Also raise the events in the Notification Engine, whose rules may add email, SMS and escalation.</summary>
    public bool PublishToNotificationEngine { get; set; } = true;

    public bool EscalationWorkerEnabled { get; set; } = true;
    public int EscalationScanSeconds { get; set; } = 60;

    /// <summary>Level 2: this long before the target the supervisors are told.</summary>
    public int EscalateMinutesBefore { get; set; } = 120;

    /// <summary>Roles told at level 2 (none given: Supervisor).</summary>
    public List<string> SupervisorRoles { get; set; } = [];

    /// <summary>Roles told at level 3, once the target has passed (none given: Manager).</summary>
    public List<string> ManagerRoles { get; set; } = [];

    /// <summary>The page a notification opens.</summary>
    public string RecordLink { get; set; } = "/platform-services/issue-exception-engine/incidents";

    /// <summary>Closing needs every CAPA completed, verified or cancelled.</summary>
    public bool RequireCapasDone { get; set; } = true;

    /// <summary>Share of the resolution time after which an open record is "At Risk".</summary>
    public double AtRiskShare { get; set; } = 0.8;
}

/// <summary>
/// Record numbers from Administration › Numbering Sequences (record types Incident, Defect, Issue), falling back to one
/// shared counter: INC-100001, DEF-100002, ISS-100003 … Investigations, RCAs and CAPAs reuse the record's number.
/// </summary>
public sealed class IssueNumbers(INumberingService numbering)
{
    public const string Module = "Shared Platform Services";
    public const string CounterName = "platform_issue_record";

    public Task<string> RecordAsync(string type, string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, type, new NumberingDefault(CounterName, n => $"{IssueTypes.PrefixOf(type)}-{100000 + n}"), clientId, cancellationToken);

    /// <summary>The part of a record number after its prefix: "INC-100478" → "100478".</summary>
    public static string Suffix(string number) => number.IndexOf('-') is var dash and > 0 && dash < number.Length - 1 ? number[(dash + 1)..] : number;
}

/// <summary>People named on records: active users from User Management.</summary>
public sealed class IssuePeople(PlatformUsers users)
{
    /// <summary>The user for <paramref name="key"/>; adds an error under <paramref name="field"/> when missing or unknown.</summary>
    public async Task<IssuePerson?> ResolveAsync(
        string? key, string field, string label, Dictionary<string, string[]> errors, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            errors[field] = [$"{label} is required"];
            return null;
        }

        if (await users.FindAsync(key, cancellationToken) is not { } user)
        {
            errors[field] = [$"{key.Trim()} isn't an active user"];
            return null;
        }

        return new IssuePerson { Key = user.Key, Name = user.Name ?? user.UserName ?? user.Key };
    }

    public static IssuePerson Of(PlatformCaller caller) =>
        new() { Key = caller.Actor.Keys.FirstOrDefault() ?? caller.Actor.Name, Name = caller.Actor.Name };
}

/// <summary>
/// Who may do what. Anyone signed in may report a record and read their client's records. Working on a record
/// (editing, investigating, RCA, CAPA, closure) needs the Shared Platform Services Edit permission, or being the
/// person it is assigned to / the owner of that piece of work. Approving a closure needs Approve (or Edit).
/// </summary>
public static class IssueAccess
{
    public static bool Is(PlatformCaller caller, IssuePerson? person) =>
        person?.Key is { } key && caller.Actor.Keys.Contains(key.Trim().ToLowerInvariant());

    public static bool CanWork(PlatformCaller caller, IssueRecord record, IssuePerson? owner = null) =>
        caller.Allows(A360Actions.Edit) || Is(caller, record.AssignedTo) || Is(caller, owner);

    public static void RequireWork(PlatformCaller caller, IssueRecord record, IssuePerson? owner = null)
    {
        if (!CanWork(caller, record, owner))
            throw PlatformException.Forbidden($"Only the person {record.Number} is assigned to, the owner, or someone with Edit permission can do this.");
    }

    public static void RequireActive(IssueRecord record)
    {
        if (!IssueStatus.IsActive(record.Status))
            throw PlatformException.Conflict($"{record.Number} is {record.Status?.ToLowerInvariant()}; reopen it first.");
    }
}

/// <summary>Due times, SLA status and durations.</summary>
public static class IssueTimes
{
    public const string WithinSla = "Within SLA";
    public const string AtRisk = "At Risk";
    public const string Breached = "Breached";

    /// <summary>Now, to the millisecond (as MongoDB keeps it), so responses match what is read back later.</summary>
    public static DateTime Now()
    {
        var now = DateTime.UtcNow;
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));
    }

    public static DateTime? DueAt(DateTime openedAt, string priority, IssueExceptionEngineSettings settings) =>
        settings.ResolutionHours.TryGetValue(priority, out var hours) && hours > 0 ? openedAt.AddHours(hours) : null;

    /// <summary>Within SLA / At Risk / Breached against the due time (at closing for closed records); null without a target.</summary>
    public static string? SlaStatus(IssueRecord record, DateTime now, IssueExceptionEngineSettings settings)
    {
        if (record.DueAt is not { } due || record.CreatedAt is not { } opened) return null;
        var resolved = record.ResolvedAt ?? record.Closure?.ResolvedAt;
        var end = resolved ?? record.ClosedAt ?? now;
        if (end > due) return Breached;
        if (record.ClosedAt is null && resolved is null && (now - opened).TotalMinutes >= (due - opened).TotalMinutes * settings.AtRiskShare)
            return AtRisk;
        return WithinSla;
    }

    /// <summary>"3 h 47 min", "2 d 4 h", "12 min".</summary>
    public static string Duration(TimeSpan span)
    {
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        if (span.TotalDays >= 1) return $"{(int)span.TotalDays} d {span.Hours} h";
        if (span.TotalHours >= 1) return $"{(int)span.TotalHours} h {span.Minutes} min";
        return $"{(int)Math.Round(span.TotalMinutes)} min";
    }
}

public static class IssueText
{
    /// <summary>Trimmed text or null; adds an error when required and missing, or too long.</summary>
    public static string? Clean(string? value, int max, string field, string label, bool required, Dictionary<string, string[]> errors)
    {
        var text = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (text is null && required) errors[field] = [$"{label} is required"];
        else if (text?.Length > max) errors[field] = [$"{label} is at most {max} characters"];
        return text;
    }

    /// <summary>A value from a list, spelled as listed; adds an error when unknown (or missing and required).</summary>
    public static string? OneOf(string? value, IEnumerable<string> allowed, string field, string label, bool required, Dictionary<string, string[]> errors)
    {
        var text = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (text is null)
        {
            if (required) errors[field] = [$"{label} is required"];
            return null;
        }

        var list = allowed.ToList();
        if (list.FirstOrDefault(a => a.Equals(text, StringComparison.OrdinalIgnoreCase)) is { } known) return known;
        errors[field] = [$"{label} must be one of {string.Join(", ", list)}"];
        return null;
    }

    public static List<string> Lines(IEnumerable<string>? values, int maxItems, int maxLength) =>
        (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Select(v => v.Length > maxLength ? v[..maxLength] : v)
        .Take(maxItems).ToList();
}

public static class IssueHistory
{
    public static void Add(IssueRecord record, PlatformCaller caller, DateTime at, string action, string? note = null) =>
        record.History.Add(new IssueHistoryEntry { At = at, By = caller.Actor.Name, Action = action, Note = note });
}

/// <summary>Request for an attachment (evidence or closure file) already uploaded to the Media service.</summary>
public sealed record AddIssueAttachmentRequest(string? MediaId, string? FileName, string? Url, long? SizeBytes, string? Note, string? Source = null);

public static class IssueAttachments
{
    public const int MaxPerRecord = 50;

    /// <summary>The screens open it, so nothing but http(s) (or a path of this site's uploads).</summary>
    private static bool IsWebAddress(string url) =>
        url.Length <= 1000 && (url.StartsWith("/uploads/", StringComparison.Ordinal) || (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"));

    public static IssueAttachment Create(AddIssueAttachmentRequest request, PlatformCaller caller, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(request.FileName) || request.FileName.Trim().Length > 255)
            throw PlatformException.Invalid("File name is required (at most 255 characters).");
        if (string.IsNullOrWhiteSpace(request.MediaId) && string.IsNullOrWhiteSpace(request.Url))
            throw PlatformException.Invalid("Give the uploaded file's media id or URL.");
        if (!string.IsNullOrWhiteSpace(request.Url) && !IsWebAddress(request.Url.Trim()))
            throw PlatformException.Invalid("The file's URL must be an http(s) address.");
        if (request.Note?.Length > 500 || request.Source?.Length > 100) throw PlatformException.Invalid("A note is at most 500 characters, a source at most 100.");
        return new IssueAttachment
        {
            Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(), MediaId = request.MediaId?.Trim(), FileName = request.FileName.Trim(),
            Url = request.Url?.Trim(), SizeBytes = request.SizeBytes is > 0 ? request.SizeBytes : null,
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(), Source = string.IsNullOrWhiteSpace(request.Source) ? null : request.Source.Trim(),
            AddedBy = caller.Actor.Name, AddedAt = now
        };
    }
}

/// <summary>A page of a list, as every list of the engine returns it.</summary>
public sealed record IssuePage<T>(IReadOnlyList<T> Items, long Total, int Page, int PageSize)
{
    public static (int Page, int Size) Normalize(int? page, int? pageSize) => (Math.Max(1, page ?? 1), Math.Clamp(pageSize ?? 10, 1, 200));
}

/// <summary>Loading and saving the record a piece of work belongs to.</summary>
public static class IssueRecordStore
{
    /// <summary>The record by id or number; 400 when none is given, 404 when unknown.</summary>
    public static async Task<IssueRecord> RequireAsync(string? idOrNumber, IssueRecordRepository records, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(idOrNumber)) throw PlatformException.Invalid("Choose the record.");
        return await records.FindAsync(idOrNumber, caller.ClientId, cancellationToken)
               ?? throw PlatformException.NotFound($"Record {idOrNumber.Trim()} doesn't exist.");
    }

    /// <summary>Saves the record unless someone changed it since <paramref name="readUpdatedAt"/> (409 then).</summary>
    public static async Task SaveAsync(IssueRecord record, DateTime? readUpdatedAt, PlatformCaller caller, DateTime now, IssueRecordRepository records,
        CancellationToken cancellationToken)
    {
        record.UpdatedAt = now;
        record.UpdatedBy = caller.Actor.Name;
        if (!await records.ReplaceIfUnchangedAsync(record, readUpdatedAt, cancellationToken))
            throw PlatformException.Conflict($"{record.Number} was changed by someone else at the same moment; try again.");
    }

    /// <summary>Work started on the record: Open becomes In Progress and the stage moves forward.</summary>
    public static void Advance(IssueRecord record, string stage)
    {
        if (record.Status == IssueStatus.Open) record.Status = IssueStatus.InProgress;
        record.Stage = IssueStages.Advance(record.Stage, stage);
    }

    public static bool IsDuplicateKey(Exception exception) =>
        exception is MongoDB.Driver.MongoWriteException { WriteError.Category: MongoDB.Driver.ServerErrorCategory.DuplicateKey };
}
