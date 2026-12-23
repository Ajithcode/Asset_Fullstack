using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using A360.Repository.Sequences;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.NotificationEngine.Shared;

public sealed class NotificationEngineSettings
{
    public const string SectionName = "NotificationEngine";

    /// <summary>Front-end address, to turn links into full links in emails and SMS.</summary>
    public string? AppBaseUrl { get; set; }

    /// <summary>Front-end path of an alert; {id} is replaced.</summary>
    public string AlertLink { get; set; } = "/shared-platform/notification-engine/alerts/{id}";

    public bool EscalationWorkerEnabled { get; set; } = true;
    public int EscalationScanSeconds { get; set; } = 60;

    /// <summary>Most email / SMS addresses one rule or one escalation level may reach for one event.</summary>
    public int MaxRecipients { get; set; } = 500;

    public NotificationSmsSettings Sms { get; set; } = new();
}

/// <summary>
/// The SMS gateway. Provider None: SMS are recorded as skipped. Log: written to the service log only (for testing).
/// Http: POST {Url} with JSON { to, from, text } and the key in header {ApiKeyHeader}.
/// </summary>
public sealed class NotificationSmsSettings
{
    public const string None = "None";
    public const string Log = "Log";
    public const string Http = "Http";

    public string Provider { get; set; } = None;
    public string? Url { get; set; }
    public string ApiKeyHeader { get; set; } = "Authorization";
    public string? ApiKey { get; set; }
    public string? From { get; set; }
}

/// <summary>Record numbers from Administration › Numbering Sequences, falling back to TPL-{channel}- / ESC- / NTA- counters.</summary>
public sealed class NotificationNumbers(INumberingService numbering)
{
    public const string Module = "Shared Platform Services";

    private const string TemplateCounter = "platform_notification_template";
    private static readonly NumberingDefault Policy = new("platform_notification_escalation_policy", n => $"ESC-{n:D3}");
    private static readonly NumberingDefault Rule = new("platform_notification_rule", n => $"NR-{n:D3}");
    private static readonly NumberingDefault EventRule = new("platform_notification_event_rule", n => $"ER-{n:D3}");
    private static readonly NumberingDefault Schedule = new("platform_notification_schedule", n => $"SCH-{n:D3}");
    private static readonly NumberingDefault Alert = new("platform_notification_alert", n => $"NTA-{n:D6}");

    /// <summary>TPL-EMAIL-001, TPL-SMS-002, TPL-APP-003 …: one counter, the template's (first) channel in the code.</summary>
    public Task<string> TemplateAsync(string? clientId, string? channel, CancellationToken cancellationToken)
    {
        var tag = channel switch { NotificationChannelNames.Sms => "SMS", NotificationChannelNames.InApp => "APP", _ => "EMAIL" };
        return numbering.NextAsync(Module, "Notification Template", new NumberingDefault(TemplateCounter, n => $"TPL-{tag}-{n:D3}"), clientId, cancellationToken);
    }

    public Task<string> PolicyAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Escalation Policy", Policy, clientId, cancellationToken);

    /// <summary>NR-001 for the Email / SMS / In-App screen's rules, ER-001 for the Event-Based screen's.</summary>
    public Task<string> RuleAsync(string kind, string? clientId, CancellationToken cancellationToken) =>
        kind == NotificationRuleKinds.Event ? numbering.NextAsync(Module, "Event Rule", EventRule, clientId, cancellationToken)
            : numbering.NextAsync(Module, "Notification Rule", Rule, clientId, cancellationToken);

    public Task<string> ScheduleAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Notification Schedule", Schedule, clientId, cancellationToken);

    public Task<string> AlertAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Notification Alert", Alert, clientId, cancellationToken);
}

/// <summary>Fills {{placeholders}}: {{title}}, {{reference}}, {{data.assetCode}} or just {{assetCode}} for a data field, {{recipient.name}} …</summary>
public static partial class NotificationText
{
    public const int SmsSegmentLength = 160;

    [GeneratedRegex(@"\{\{\s*([A-Za-z0-9_.\-]+)\s*\}\}")]
    private static partial Regex Placeholder();

    /// <summary>The text with every placeholder filled (unknown ones left empty), and the names that had no value.</summary>
    public static (string Text, IReadOnlyList<string> Missing) Fill(string? text, IReadOnlyDictionary<string, string> values, bool html)
    {
        var missing = new List<string>();
        if (string.IsNullOrEmpty(text))
        {
            return (text ?? "", missing);
        }

        var filled = Placeholder().Replace(text, match =>
        {
            var name = match.Groups[1].Value;
            if (!values.TryGetValue(name, out var value) && !(name.StartsWith("data.", StringComparison.OrdinalIgnoreCase) && values.TryGetValue(name[5..], out value)))
            {
                if (!missing.Contains(name, StringComparer.OrdinalIgnoreCase)) missing.Add(name);
                return "";
            }

            return html ? WebUtility.HtmlEncode(value) : value;
        });
        return (filled, missing);
    }

    /// <summary>The placeholder names a text uses.</summary>
    public static IEnumerable<string> Placeholders(string? text) =>
        string.IsNullOrEmpty(text) ? [] : Placeholder().Matches(text).Select(m => m.Groups[1].Value);

    /// <summary>Text with "{{" or "}}" left over: a placeholder written wrong.</summary>
    public static bool HasBrokenPlaceholder(string? text) =>
        !string.IsNullOrEmpty(text) && (Placeholder().Replace(text, "").Contains("{{") || Placeholder().Replace(text, "").Contains("}}"));

    public static int SmsSegments(string text) => text.Length <= SmsSegmentLength ? 1 : (int)Math.Ceiling(text.Length / 153.0);

    /// <summary>The values an event offers to templates and conditions (case-insensitive; data fields under their own name).</summary>
    public static Dictionary<string, string> Values(NotificationEventRecord e, string? appBaseUrl)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in e.Data)
        {
            values[key] = value;
        }

        values["eventId"] = e.EventId;
        values["eventType"] = e.EventType;
        values["sourceModule"] = e.SourceModule;
        values["severity"] = e.Severity;
        values["title"] = e.Title;
        if (e.Message is not null) values["message"] = e.Message;
        if (e.Reference is not null) values["reference"] = e.Reference;
        if (e.AssetId is not null) values["assetId"] = e.AssetId;
        if (FullLink(e.Link, appBaseUrl) is { } link) values["link"] = link;
        values["occurredAt"] = e.OccurredAt.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
        return NotificationPlaceholders.WithNames(values);
    }

    public static string? FullLink(string? link, string? appBaseUrl) =>
        link is null ? null
        : Uri.TryCreate(link, UriKind.Absolute, out _) || string.IsNullOrWhiteSpace(appBaseUrl) ? link
        : $"{appBaseUrl.TrimEnd('/')}/{link.TrimStart('/')}";

    /// <summary>Problems with event data: at most 100 fields, names without '.' or a leading '$', values at most 4000 characters.</summary>
    public static List<string> CheckData(IReadOnlyDictionary<string, string>? data)
    {
        var errors = new List<string>();
        if (data is null) return errors;
        if (data.Count > 100) errors.Add("At most 100 data fields.");
        foreach (var (key, value) in data)
        {
            if (string.IsNullOrWhiteSpace(key) || key.Length > 100 || key.Contains('.') || key.StartsWith('$')) errors.Add($"Data field name \"{key}\" isn't allowed.");
            if (value?.Length > 4000) errors.Add($"Data field \"{key}\" is longer than 4000 characters.");
        }

        return errors;
    }
}

/// <summary>A person (or an outside address) and how to reach them.</summary>
public sealed record NotificationContact(string Key, string? Name, string? Email, string? Phone);

/// <summary>
/// Finds email addresses and phone numbers of active users (Administration › User Management) by user id, user name,
/// sign-in id or email, or by role; names that are an address or a phone number themselves are taken as they are.
/// </summary>
public sealed partial class NotificationDirectory(IMongoDatabase database)
{
    public const string UsersCollection = "user_management_users";

    [GeneratedRegex(@"^\+?[0-9][0-9 ()\-]{5,19}$")]
    private static partial Regex PhoneNumber();

    public static bool IsEmail(string value) => value.Contains('@') && !value.Contains(' ');

    public static bool IsPhone(string value) => PhoneNumber().IsMatch(value.Trim());

    public async Task<IReadOnlyList<NotificationContact>> ResolveAsync(
        IReadOnlyCollection<string> users, IReadOnlyCollection<string> roles, IReadOnlyCollection<string> addresses, CancellationToken cancellationToken)
    {
        var contacts = new List<NotificationContact>();
        var names = users.Where(u => !IsEmail(u) && !IsPhone(u)).ToList();
        if (names.Count + roles.Count > 0)
        {
            var filter = Builders<BsonDocument>.Filter;
            var nameList = new BsonArray(names);
            var roleList = new BsonArray(roles);
            var who = filter.In("user_id", nameList) | filter.In("username", nameList) | filter.In("email", nameList) | filter.In("login_account_id", nameList)
                      | filter.In("primary_role", roleList) | filter.In("secondary_roles", roleList);
            var documents = await database.GetCollection<BsonDocument>(UsersCollection)
                .Find(filter.Ne("is_deleted", true) & filter.Nin("status", new BsonArray { "Suspended", "Inactive" }) & who,
                    new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) })
                .Project(Builders<BsonDocument>.Projection.Include("username").Include("user_id").Include("name").Include("email").Include("phone"))
                .ToListAsync(cancellationToken);
            foreach (var document in documents)
            {
                string? Text(string field) => document.TryGetValue(field, out var value) && value.IsString && !string.IsNullOrWhiteSpace(value.AsString) ? value.AsString.Trim() : null;
                var email = Text("email");
                var phone = Text("phone");
                contacts.Add(new NotificationContact(
                    Text("username") ?? Text("user_id") ?? document["_id"].ToString()!, Text("name"),
                    email is not null && IsEmail(email) ? email : null, phone is not null && IsPhone(phone) ? phone : null));
            }
        }

        foreach (var value in users.Concat(addresses).Select(a => a.Trim()))
        {
            if (IsEmail(value)) contacts.Add(new NotificationContact(value, null, value, null));
            else if (IsPhone(value)) contacts.Add(new NotificationContact(value, null, null, value));
        }

        return contacts.DistinctBy(c => c.Key.ToLowerInvariant()).ToList();
    }
}

/// <summary>The wording of one message for each channel, from a template or the event itself.</summary>
public sealed record NotificationWording(string Title, string? Message, string EmailSubject, string EmailBody, string SmsText, string? TemplateCode)
{
    /// <summary>
    /// Fills a template (or the default wording) for these values; <paramref name="prefix"/> goes before titles and subjects.
    /// A channel the template has no wording for borrows it from the template's other channels (a single-channel template
    /// from the Templates screen works on every channel of a rule), and only without a template is the event's own wording used.
    /// </summary>
    public static NotificationWording For(NotificationTemplate? template, IReadOnlyDictionary<string, string> values, string? prefix = null)
    {
        string Plain(string? text) => NotificationText.Fill(text, values, false).Text.Trim();
        string? Value(string key) => values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;
        string? First(params string?[] texts) => texts.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));

        var email = template?.Email;
        var inApp = template?.InApp;
        var smsContent = template?.Sms;
        var templateTitle = First(inApp?.Title, email?.Subject, smsContent?.Subject);
        var templateText = First(inApp?.Message, smsContent?.Text);

        var title = templateTitle is not null ? Plain(templateTitle) : Value("title") ?? "";
        var message = template is not null && (inApp is not null || templateText is not null) ? Plain(templateText) : Value("message");
        var subject = First(email?.Subject, templateTitle) is { } templateSubject ? Plain(templateSubject) : $"[{Value("severity") ?? "Info"}] {Value("title")}";
        var body = email is not null ? NotificationText.Fill(email.Body, values, true).Text
            : templateText is not null ? $"<p>{NotificationText.Fill(templateText, values, true).Text}</p>"
            : DefaultBody(Value);
        var sms = smsContent is not null ? Plain(smsContent.Text)
            : template is not null && (templateTitle ?? templateText) is not null ? Plain(First(inApp?.Message is null ? null : $"{inApp.Title} {inApp.Message}", templateTitle, templateText))
            : string.Join(" ", new[] { Value("title"), Value("message"), Value("reference") }.OfType<string>());
        sms = (prefix + sms).Trim();
        if (sms.Length > 1000) sms = sms[..997] + "...";
        return new NotificationWording(prefix + title, string.IsNullOrWhiteSpace(message) ? null : message, prefix + subject, body, sms, template?.Code);
    }

    private static string DefaultBody(Func<string, string?> value)
    {
        static string E(string text) => WebUtility.HtmlEncode(text);
        var lines = new List<string> { $"<p><strong>{E(value("title") ?? "")}</strong></p>" };
        if (value("message") is { } message) lines.Add($"<p>{E(message)}</p>");
        lines.Add("<p>" + string.Join(" · ", new[] { value("sourceModule"), value("severity"), value("reference") }.OfType<string>().Select(E)) + "</p>");
        if (value("link") is { } link) lines.Add($"<p><a href=\"{E(link)}\">Open in Asset360</a></p>");
        return string.Join(Environment.NewLine, lines);
    }
}
