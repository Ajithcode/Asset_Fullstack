using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using A360.Domain.Notifications;
using A360.Repository.Outbox;
using A360.Repository.Sequences;

namespace A360.SharedPlatform.Api.SignatureEngine.Shared;

/// <summary>Settings of section "SignatureEngine".</summary>
public sealed class SignatureEngineSettings
{
    public const string SectionName = "SignatureEngine";

    /// <summary>
    /// Secret the seals are made with (at least 32 characters; keep it out of source control, e.g. SignatureEngine__SealKey).
    /// Without it a key is generated once and kept in the database. Never change a key in use: older seals stay checkable
    /// only with the key they were made with.
    /// </summary>
    public string? SealKey { get; set; }

    public bool NotificationsEnabled { get; set; } = true;

    public string RequestLink { get; set; } = "/platform-services/signature-engine/{page}?id={id}";

    /// <summary>How often reminders and expiry are looked at (minutes); 0: never.</summary>
    public int CareIntervalMinutes { get; set; } = 60;

    /// <summary>Largest signature / initials picture (PNG).</summary>
    public int MaxImageKb { get; set; } = 200;
}

/// <summary>Numbers of signatures (SIG-), stamps (STP-), stamp impressions (STI-) and requests (SGR-).</summary>
public sealed class SignatureNumbers(INumberingService numbering)
{
    public const string Module = "Shared Platform Services";

    private static readonly NumberingDefault Signature = new("platform_signature", n => $"SIG-{n:D6}");
    private static readonly NumberingDefault Stamp = new("platform_signature_stamp", n => $"STP-{n:D3}");
    private static readonly NumberingDefault Impression = new("platform_stamp_impression", n => $"STI-{n:D6}");
    private static readonly NumberingDefault Request = new("platform_signature_request", n => $"SGR-{n:D6}");

    public Task<string> SignatureAsync(string? clientId, CancellationToken cancellationToken) => numbering.NextAsync(Module, "Signature", Signature, clientId, cancellationToken);
    public Task<string> StampAsync(string? clientId, CancellationToken cancellationToken) => numbering.NextAsync(Module, "Stamp", Stamp, clientId, cancellationToken);
    public Task<string> ImpressionAsync(string? clientId, CancellationToken cancellationToken) => numbering.NextAsync(Module, "Stamp Impression", Impression, clientId, cancellationToken);
    public Task<string> RequestAsync(string? clientId, CancellationToken cancellationToken) => numbering.NextAsync(Module, "Signature Request", Request, clientId, cancellationToken);

    /// <summary>DSR-2026-00001 (Digital Signature signing requests), counted per year.</summary>
    public Task<string> SigningRequestAsync(string? clientId, CancellationToken cancellationToken)
    {
        var year = DateTime.UtcNow.Year;
        return numbering.NextAsync(Module, "Signing Request", new NumberingDefault($"platform_signing_request_{year}", n => $"DSR-{year}-{n:D5}"), clientId, cancellationToken);
    }

    /// <summary>APR-2026-0001 (Approval screen requests), counted per year.</summary>
    public Task<string> ApprovalRequestAsync(string? clientId, CancellationToken cancellationToken)
    {
        var year = DateTime.UtcNow.Year;
        return numbering.NextAsync(Module, "Approval Request", new NumberingDefault($"platform_approval_request_{year}", n => $"APR-{year}-{n:D4}"), clientId, cancellationToken);
    }

    public Task<string> WorkflowAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Signing Workflow", new NumberingDefault("platform_signing_workflow", n => $"SWF-{n:D3}"), clientId, cancellationToken);

    public Task<string> TemplateAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Signature Template", new NumberingDefault("platform_signature_template", n => $"STM-{n:D3}"), clientId, cancellationToken);
}

/// <summary>CSV for the screens' download buttons; cells that a spreadsheet would run as formulas are quoted with a leading '.</summary>
public static class SignatureCsv
{
    public static IResult File(string name, IEnumerable<string> header, IEnumerable<IEnumerable<object?>> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", header.Select(Cell)));
        foreach (var row in rows) sb.AppendLine(string.Join(",", row.Select(Cell)));
        return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", $"{name}-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");
    }

    private static string Cell(object? value)
    {
        var text = value switch
        {
            null => "",
            DateTime at => at.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? ""
        };
        if (text.Length > 0 && "=+-@\t\r".Contains(text[0])) text = "'" + text;
        return text.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
    }
}

/// <summary>Paging of the screens' lists (default 6 rows, as on the screens).</summary>
public static class SignaturePaging
{
    public static (int Page, int Size, int Skip) Of(int? page, int? pageSize, int fallback = 6)
    {
        var size = Math.Clamp(pageSize ?? fallback, 1, 200);
        var p = Math.Max(1, page ?? 1);
        return (p, size, (p - 1) * size);
    }

    public static object Page<T>(IEnumerable<T> items, long total, int page, int size) => new
    {
        Items = items, Total = total, Page = page, PageSize = size, Pages = (int)((total + size - 1) / size),
        Showing = total == 0 ? "Showing 0 of 0" : $"Showing {(page - 1) * size + 1} – {Math.Min(total, (long)page * size)} of {total}"
    };
}

/// <summary>A seal and whether it still matches.</summary>
public sealed record SealCheck(bool KeyAvailable, bool Matches);

/// <summary>
/// Seals signatures and stamp impressions: HMAC-SHA256 over their content with the configured key ("cfg-…") or, without
/// one, a key generated once in the database ("db-default"). Changing any sealed field shows when the seal is checked.
/// </summary>
public sealed class SignatureSeal(SignatureEngineSettings settings, SignatureKeyStore keys, ILogger<SignatureSeal> logger)
{
    private const string DatabaseKeyId = "db-default";
    private readonly byte[]? _configured = string.IsNullOrWhiteSpace(settings.SealKey) ? null : Encoding.UTF8.GetBytes(settings.SealKey.Trim());
    private byte[]? _database;
    private bool _warned;

    public string? ConfiguredKeyId => _configured is null ? null : "cfg-" + Convert.ToHexString(SHA256.HashData(_configured))[..12].ToLowerInvariant();

    public async Task<(string KeyId, string Seal)> SealAsync(string content, CancellationToken cancellationToken)
    {
        if (_configured is { Length: >= 32 } key)
        {
            return (ConfiguredKeyId!, Mac(key, content));
        }

        if (!_warned)
        {
            _warned = true;
            logger.LogWarning("SignatureEngine:SealKey isn't set (or is shorter than 32 characters); seals use a key kept in the database.");
        }

        _database ??= await keys.GetOrCreateAsync(DatabaseKeyId, cancellationToken);
        return (DatabaseKeyId, Mac(_database, content));
    }

    public async Task<SealCheck> CheckAsync(string keyId, string content, string seal, CancellationToken cancellationToken)
    {
        var key = keyId == ConfiguredKeyId ? _configured
            : keyId == DatabaseKeyId ? _database ??= await keys.FindAsync(DatabaseKeyId, cancellationToken)
            : null;
        if (key is null)
        {
            return new SealCheck(false, false);
        }

        return new SealCheck(true, CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Mac(key, content)), Encoding.ASCII.GetBytes(seal)));
    }

    private static string Mac(byte[] key, string content) => Convert.ToBase64String(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(content)));

    /// <summary>The sealed content of a signature (every field that matters, in a fixed order).</summary>
    public static string Content(ElectronicSignature s) => string.Join("\n",
        "a360-signature-v1", s.Id, s.Number, s.ClientId, Subject(s.Subject), s.Signer, string.Join(",", s.SignerKeys.Order(StringComparer.Ordinal)),
        s.Meaning, s.Reason, Time(s.SignedAt), s.ImageSha256, s.RequestId, s.IpAddress);

    public static string Content(StampImpression i) => string.Join("\n",
        "a360-stamp-v1", i.Id, i.Number, i.ClientId, Subject(i.Subject), i.StampId, i.StampCode, i.Text, i.SubText, i.RingText, i.Shape, i.Color,
        i.DoubleBorder, i.Rotation, i.Page, i.X?.ToString(CultureInfo.InvariantCulture), i.Y?.ToString(CultureInfo.InvariantCulture), i.Comment, i.AppliedBy,
        string.Join(",", i.AppliedByKeys.Order(StringComparer.Ordinal)), Time(i.AppliedAt), i.RequestId);

    private static string Subject(SignatureSubject s) =>
        string.Join("|", s.Kind, s.DocumentId, s.DocumentVersion, s.Module, s.RecordType, s.RecordId, s.ContentHash, s.ContentBound);

    private static string Time(DateTime at) => DateTime.SpecifyKind(at, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
}

public static class SignatureText
{
    public static string? Clean(string? value, int max = 500) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().Length > max ? value.Trim()[..max] : value.Trim();

    public static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public static string Sha256(string text) => Sha256(Encoding.UTF8.GetBytes(text));

    public static string? Meaning(string? meaning) =>
        SignatureMeanings.All.FirstOrDefault(m => m.Equals(Clean(meaning) ?? SignatureMeanings.Approved, StringComparison.OrdinalIgnoreCase));

    /// <summary>A PNG from bytes or a data URL ("data:image/png;base64,…"); null for none; refuses other formats and big pictures.</summary>
    public static byte[]? Png(string? data, int maxKb, string field)
    {
        if (string.IsNullOrWhiteSpace(data))
        {
            return null;
        }

        var text = data.Trim();
        var comma = text.IndexOf(',');
        if (text.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 0) text = text[(comma + 1)..];
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            throw PlatformException.Invalid($"{field} isn't a base64 PNG");
        }

        byte[] signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (bytes.Length < 8 || !bytes.AsSpan(0, 8).SequenceEqual(signature))
        {
            throw PlatformException.Invalid($"{field} must be a PNG picture");
        }

        if (bytes.Length > maxKb * 1024)
        {
            throw PlatformException.Invalid($"{field} is larger than {maxKb} KB");
        }

        return bytes;
    }
}

/// <summary>Tells people (in-app, through the shared notifications outbox) about requests waiting for them and their outcome.</summary>
public sealed class SignatureNotifier(IOutbox outbox, SignatureEngineSettings settings)
{
    public const string SourceModule = "Shared Platform Services";

    public Task AskAsync(SignatureRequest request, IReadOnlyList<RequestSigner> signers, string key, CancellationToken cancellationToken) =>
        SendAsync(request, NotificationEventTypes.SignatureRequested, $"{request.Number}:{key}",
            $"Signature needed: {request.Title}", $"{request.RequestedBy} asks you to sign ({string.Join(", ", signers.Select(s => s.Meaning).Distinct())}) {Subject(request)}."
                + (request.DueAt is { } due ? $" Due {due:dd MMM yyyy HH:mm} UTC." : ""),
            NotificationSeverities.Medium, signers.Where(s => s.Type == SignerTypes.User).Select(s => s.Principal).ToList(),
            signers.Where(s => s.Type == SignerTypes.Role).Select(s => s.Principal).ToList(), cancellationToken);

    public Task OutcomeAsync(SignatureRequest request, CancellationToken cancellationToken)
    {
        var declined = request.Status == SignatureRequestStatus.Declined;
        var who = request.Signers.FirstOrDefault(s => s.Status == RequestSignerStatus.Declined);
        if (request.Status is SignatureRequestStatus.SentBack or SignatureRequestStatus.Cancelled)
        {
            var last = request.History[^1];
            var back = request.Status == SignatureRequestStatus.SentBack;
            return SendAsync(request, NotificationEventTypes.SignatureRequestDeclined, $"{request.Number}:{last.Action}:{request.Revision}",
                back ? $"Sent back for changes: {request.Title}" : $"Closed without signatures: {request.Title}", $"{Subject(request)}: {last.Remark}",
                back ? NotificationSeverities.High : NotificationSeverities.Medium, request.RequestedByKeys.Select(k => k.Replace("user:", "")).Take(1).ToList(), [], cancellationToken);
        }

        return SendAsync(request, declined ? NotificationEventTypes.SignatureRequestDeclined : NotificationEventTypes.SignatureRequestCompleted, $"{request.Number}:outcome",
            declined ? $"Signature declined: {request.Title}" : $"Signed by everyone: {request.Title}",
            declined ? $"{who?.ActedBy} declined {Subject(request)}: {who?.Reason}" : $"All {request.Signers.Count} signature(s) are in for {Subject(request)}.",
            declined ? NotificationSeverities.High : NotificationSeverities.Info, request.RequestedByKeys.Select(k => k.Replace("user:", "")).Take(1).ToList(), [],
            cancellationToken);
    }

    private async Task SendAsync(
        SignatureRequest request, string type, string key, string title, string message, string severity, List<string> users, List<string> roles,
        CancellationToken cancellationToken)
    {
        if (!settings.NotificationsEnabled || (users.Count == 0 && roles.Count == 0))
        {
            return;
        }

        await outbox.EnqueueAsync(PlatformNotifications.MessageType, $"signature-request:{key}", new NotificationEvent(
            $"signature-request:{key}", type, SourceModule, title, message, severity, null, request.Subject.Reference ?? request.Number,
            request.Link ?? settings.RequestLink.Replace("{page}", request.Kind == SignatureRequestKinds.Approval ? "approval" : "digital-signature").Replace("{id}", request.Id), users, roles, request.ClientId, DateTime.UtcNow), cancellationToken);
    }

    private static string Subject(SignatureRequest request) =>
        $"{request.Subject.Reference ?? request.Subject.RecordId}{(request.Subject.Title is { Length: > 0 } t ? $" {t}" : "")}"
        + (request.Subject.DocumentVersion is { } v ? $" (version {v})" : "");
}
