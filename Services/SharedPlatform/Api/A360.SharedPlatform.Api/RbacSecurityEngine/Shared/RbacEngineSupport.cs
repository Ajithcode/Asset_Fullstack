using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using A360.Repository.Sequences;

namespace A360.SharedPlatform.Api.RbacSecurityEngine.Shared;

public sealed class RbacEngineSettings
{
    public const string SectionName = "RbacSecurityEngine";

    /// <summary>Add the standard modules and the Administrator, Auditor and Viewer roles at start-up.</summary>
    public bool SeedStandard { get; set; } = true;

    /// <summary>Write an audit entry for every access check that is denied.</summary>
    public bool AuditDeniedChecks { get; set; } = true;

    /// <summary>Also for granted checks (noisy; off by default).</summary>
    public bool AuditGrantedChecks { get; set; }

    public int MaxExportRows { get; set; } = 50000;
}

/// <summary>Record numbers from Administration › Numbering Sequences, falling back to USR- / ROL- counters.</summary>
public sealed class RbacNumbers(INumberingService numbering)
{
    public const string Module = "Shared Platform Services";

    private static readonly NumberingDefault User = new("platform_rbac_user", n => $"USR-{n:D5}");
    private static readonly NumberingDefault Role = new("platform_rbac_role", n => $"ROL-{n:D3}");

    public Task<string> UserAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "RBAC User", User, clientId, cancellationToken);

    public Task<string> RoleAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "RBAC Role", Role, clientId, cancellationToken);
}

public static class RbacText
{
    private static readonly Regex CodePattern = new("^[A-Za-z0-9][A-Za-z0-9_-]{0,29}$", RegexOptions.Compiled);
    private static readonly Regex ModuleKeyPattern = new("^[a-z0-9][a-z0-9-]{0,49}$", RegexOptions.Compiled);
    private static readonly Regex ActionPattern = new("^[a-z][a-z0-9-]{0,29}$", RegexOptions.Compiled);
    private static readonly Regex EmailPattern = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static List<string> List(IEnumerable<string>? values) =>
        (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public static bool IsCode(string? code) => code is not null && CodePattern.IsMatch(code);

    public static bool IsModuleKey(string? key) => key is not null && ModuleKeyPattern.IsMatch(key);

    public static bool IsAction(string? action) => action is not null && ActionPattern.IsMatch(action);

    public static bool IsEmail(string? email) => email is not null && email.Length <= 200 && EmailPattern.IsMatch(email);

    /// <summary>The allowed value matching <paramref name="value"/> (ignoring case); <paramref name="fallback"/> when none was given; "" when it isn't allowed.</summary>
    public static string Pick(string? value, string[] allowed, string fallback) =>
        value is null ? fallback : allowed.FirstOrDefault(a => a.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "";

    public static string Join(IEnumerable<string> values) => string.Join(", ", values);
}

/// <summary>Validation errors in the shape of Results.ValidationProblem.</summary>
public sealed class RbacErrors : Dictionary<string, string[]>
{
    public void Add(string field, string message) => this[field] = TryGetValue(field, out var list) ? [.. list, message] : [message];
}

/// <summary>Who did it and from where, for the audit trail.</summary>
public sealed record RbacAuditContext(string Actor, bool IsService, string? IpAddress, string? UserAgent)
{
    public static RbacAuditContext Of(PlatformCaller caller, HttpContext? context) => new(
        caller.Actor.Name, caller.Actor.IsService, context?.Connection.RemoteIpAddress?.ToString(),
        context?.Request.Headers.UserAgent.ToString() is { Length: > 0 } agent ? (agent.Length > 300 ? agent[..300] : agent) : null);

    public static readonly RbacAuditContext System = new("system (RBAC engine)", true, null, null);
}

/// <summary>Field-by-field differences between two snapshots, for audit entries.</summary>
public static class RbacChanges
{
    public static List<RbacAuditChange> Between(IReadOnlyDictionary<string, string?>? before, IReadOnlyDictionary<string, string?> after)
    {
        var changes = new List<RbacAuditChange>();
        foreach (var field in (before?.Keys ?? []).Union(after.Keys))
        {
            var old = before?.GetValueOrDefault(field);
            var now = after.GetValueOrDefault(field);
            if (!string.Equals(old, now, StringComparison.Ordinal))
            {
                changes.Add(new RbacAuditChange { Field = field, Before = old, After = now });
            }
        }

        return changes;
    }

    public static string? Text(IEnumerable<string>? values) => values is null ? null : string.Join(", ", values.Order(StringComparer.OrdinalIgnoreCase));

    public static string? Text(DateTime? value) => value?.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    public static string Text(bool value) => value ? "Yes" : "No";
}

public sealed record RbacAuditRecord(
    string Category, string Action, string? EntityType = null, string? EntityId = null, string? EntityName = null, string? Details = null,
    List<RbacAuditChange>? Changes = null, string Outcome = RbacAuditOutcomes.Success, string? Module = null);

public sealed record RbacChainVerification(bool Valid, long Entries, long? BrokenAtSequence, string? Problem);

/// <summary>
/// Appends audit entries to the client's hash chain: entry n carries hash(entry n's content + hash of entry n-1). The
/// sequence number is unique per chain, so concurrent writers retry with the new last entry instead of forking the chain.
/// </summary>
public sealed class RbacAuditTrail(RbacAuditRepository audit, TimeProvider? clock = null)
{
    public const string Genesis = "0000000000000000000000000000000000000000000000000000000000000000";

    public async Task<RbacAuditEntry> RecordAsync(RbacAuditContext context, string? clientId, RbacAuditRecord record, CancellationToken cancellationToken)
    {
        var chain = RbacAuditRepository.ChainOf(clientId);
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var at = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);   // as MongoDB keeps it, so the hash still matches when read back
        for (var attempt = 0; ; attempt++)
        {
            var last = await audit.LastAsync(chain, cancellationToken);
            var entry = new RbacAuditEntry
            {
                Chain = chain, ClientId = clientId, Sequence = (last?.Sequence ?? 0) + 1, At = at, Actor = context.Actor, ActorIsService = context.IsService,
                Category = record.Category, Action = record.Action, Outcome = record.Outcome, Module = record.Module, EntityType = record.EntityType,
                EntityId = record.EntityId, EntityName = record.EntityName, Details = record.Details, Changes = record.Changes ?? [],
                IpAddress = context.IpAddress, UserAgent = context.UserAgent, PreviousHash = last?.Hash ?? Genesis
            };
            entry.Hash = HashOf(entry);
            if (await audit.TryAppendAsync(entry, cancellationToken))
            {
                return entry;
            }

            if (attempt == 20)
            {
                throw PlatformException.Conflict("The audit log is busy; try again.");
            }
        }
    }

    /// <summary>Walks the chain from the first entry: numbering without gaps, each entry linked to the one before and its hash intact.</summary>
    public async Task<RbacChainVerification> VerifyAsync(string? clientId, CancellationToken cancellationToken)
    {
        var chain = RbacAuditRepository.ChainOf(clientId);
        long expected = 1, count = 0;
        var previous = Genesis;
        while (true)
        {
            var page = await audit.ChainPageAsync(chain, expected - 1, 1000, cancellationToken);
            if (page.Count == 0)
            {
                return new RbacChainVerification(true, count, null, null);
            }

            foreach (var entry in page)
            {
                if (entry.Sequence != expected)
                    return new RbacChainVerification(false, count, expected, $"Entry {expected} is missing.");
                if (entry.PreviousHash != previous)
                    return new RbacChainVerification(false, count, entry.Sequence, $"Entry {entry.Sequence} doesn't follow entry {entry.Sequence - 1}.");
                if (HashOf(entry) != entry.Hash)
                    return new RbacChainVerification(false, count, entry.Sequence, $"Entry {entry.Sequence} was changed after it was written.");

                previous = entry.Hash;
                expected++;
                count++;
            }
        }
    }

    public static string HashOf(RbacAuditEntry e)
    {
        const char S = '\u001f';
        var text = new StringBuilder()
            .Append(e.Chain).Append(S).Append(e.Sequence).Append(S).Append(e.At.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)).Append(S)
            .Append(e.Actor).Append(S).Append(e.ActorIsService).Append(S).Append(e.Category).Append(S).Append(e.Action).Append(S).Append(e.Outcome).Append(S)
            .Append(e.Module).Append(S).Append(e.EntityType).Append(S).Append(e.EntityId).Append(S).Append(e.EntityName).Append(S).Append(e.Details).Append(S)
            .Append(string.Join('\u001e', e.Changes.Select(c => $"{c.Field}\u001d{c.Before}\u001d{c.After}"))).Append(S)
            .Append(e.IpAddress).Append(S).Append(e.UserAgent).Append(S).Append(e.PreviousHash);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant();
    }
}
