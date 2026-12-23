using System.Text.Json;

namespace A360.SharedPlatform.Api.RbacSecurityEngine.Security;

/// <summary>Security Settings tab: lockout, session, business hours, invitations and the default time zone.</summary>
public sealed record SaveRbacSecuritySettingsRequest(
    RbacLockoutPolicy? Lockout, RbacSessionPolicy? Session, RbacBusinessHours? BusinessHours, RbacInvitationPolicy? Invitations, string? DefaultTimeZone,
    List<string>? TrustedNetworks = null, bool? ApproveNewDevices = null, bool? NotifyPrivilegeChange = null, bool? MaskPersonalData = null, int? AuditRetentionDays = null);

/// <summary>Authentication tab: password policy, multi-factor authentication, single sign-on, session and lockout.</summary>
public sealed record SaveRbacAuthenticationSettingsRequest(
    RbacPasswordPolicy? Password, RbacMfaPolicy? Mfa, RbacSsoSettings? Sso, RbacSessionPolicy? Session = null, RbacLockoutPolicy? Lockout = null);

public sealed record SaveRbacRetentionRequest(bool? Enabled, int? RetentionDays, bool? ArchiveEnabled = null, int? ArchiveAfterDays = null);

/// <param name="Removed">Entries taken out of the log (moved to the archive when that is on).</param>
public sealed record RbacRetentionResult(long Removed, long? ThroughSequence, DateTime Cutoff)
{
    public long Archived { get; init; }

    public long RemovedFromArchive { get; init; }
}

/// <summary>
/// The client's security settings: validated, saved and written to the audit trail with the sections changed; and the
/// audit retention policy, which removes entries older than its days (never the newest one) behind a checkpoint so the
/// chain still verifies.
/// </summary>
public sealed class RbacSecurityService(
    RbacSecuritySettingsRepository repository,
    RbacRoleRepository roles,
    RbacAuditRepository auditLog,
    RbacAuditTrail audit,
    RbacEngineSettings engine,
    TimeProvider? clock = null)
{
    private const string Entity = "RbacSecuritySettings";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    public Task<RbacSecuritySettings> GetAsync(string? clientId, CancellationToken cancellationToken) => repository.GetAsync(clientId, cancellationToken);

    public async Task<RbacSecuritySettings> SaveSecurityAsync(SaveRbacSecuritySettingsRequest request, string? clientId, RbacAuditContext context, CancellationToken cancellationToken)
    {
        var settings = await repository.GetAsync(clientId, cancellationToken);
        var before = Snapshot(settings);
        var errors = new RbacErrors();

        ApplySignIn(settings, request.Session, request.Lockout, errors);

        if (request.TrustedNetworks is not null)
        {
            settings.TrustedNetworks = RbacText.List(request.TrustedNetworks);
            if (settings.TrustedNetworks.Count > 100) errors.Add("TrustedNetworks", "At most 100 addresses or ranges");
            foreach (var bad in settings.TrustedNetworks.Where(r => !RbacNetwork.TryParseRange(r, out _)))
                errors.Add("TrustedNetworks", $"\"{bad}\" isn't an address or CIDR range (e.g. 10.20.0.0/16)");
        }

        settings.ApproveNewDevices = request.ApproveNewDevices ?? settings.ApproveNewDevices;
        settings.NotifyPrivilegeChange = request.NotifyPrivilegeChange ?? settings.NotifyPrivilegeChange;
        settings.MaskPersonalData = request.MaskPersonalData ?? settings.MaskPersonalData;
        if (request.AuditRetentionDays is { } keep)
        {
            ApplyRetentionPolicy(settings.AuditRetention, new SaveRbacRetentionRequest(keep > 0, keep > 0 ? keep : null), errors, "AuditRetentionDays");
        }

        if (request.BusinessHours is { } hours)
        {
            var window = RbacTime.Check(new RbacTimeWindow { Mode = RbacTimeModes.Custom, Days = hours.Days, Start = hours.Start, End = hours.End, TimeZone = hours.TimeZone },
                "BusinessHours", errors);
            if (window is not null)
            {
                settings.BusinessHours = new RbacBusinessHours { Days = window.Days, Start = window.Start!, End = window.End!, TimeZone = window.TimeZone ?? "UTC" };
            }
        }

        if (request.Invitations is { } invitations)
        {
            if (invitations.ExpiryHours is < 1 or > 720) errors.Add("Invitations.ExpiryHours", "1 to 720 hours");
            settings.Invitations = invitations;
        }

        if (request.DefaultTimeZone is not null)
        {
            if (!RbacTime.IsZone(request.DefaultTimeZone)) errors.Add("DefaultTimeZone", $"Unknown time zone \"{request.DefaultTimeZone}\"");
            settings.DefaultTimeZone = request.DefaultTimeZone.Trim();
        }

        return await SaveAsync(settings, before, errors, "SecuritySettingsChanged", context, cancellationToken);
    }

    public async Task<RbacSecuritySettings> SaveAuthenticationAsync(
        SaveRbacAuthenticationSettingsRequest request, string? clientId, RbacAuditContext context, CancellationToken cancellationToken)
    {
        var settings = await repository.GetAsync(clientId, cancellationToken);
        var before = Snapshot(settings);
        var errors = new RbacErrors();

        if (request.Password is { } password)
        {
            if (password.MinLength is < 6 or > 128) errors.Add("Password.MinLength", "6 to 128 characters");
            if (password.ExpiryDays is < 0 or > 3650) errors.Add("Password.ExpiryDays", "0 (never) to 3650 days");
            if (password.HistoryCount is < 0 or > 24) errors.Add("Password.HistoryCount", "0 to 24 passwords");
            settings.Password = password;
        }

        if (request.Mfa is { } mfa)
        {
            mfa.Enforcement = RbacText.Pick(mfa.Enforcement, RbacMfaEnforcement.All, RbacMfaEnforcement.PerUser);
            if (mfa.Enforcement.Length == 0) errors.Add("Mfa.Enforcement", $"One of {RbacText.Join(RbacMfaEnforcement.All)}");
            mfa.Methods = RbacText.List(mfa.Methods).Select(m => RbacText.Pick(m, RbacMfaMethods.All, "")).ToList();
            if (mfa.Methods.Count == 0 || mfa.Methods.Any(m => m.Length == 0)) errors.Add("Mfa.Methods", $"Choose from {RbacText.Join(RbacMfaMethods.All)}");
            if (mfa.RememberDeviceDays is < 0 or > 365) errors.Add("Mfa.RememberDeviceDays", "0 to 365 days");
            mfa.RoleCodes = await KnownRolesAsync(mfa.RoleCodes, clientId, "Mfa.RoleCodes", errors, cancellationToken);
            if (mfa.Enforcement == RbacMfaEnforcement.Roles && mfa.RoleCodes.Count == 0) errors.Add("Mfa.RoleCodes", "Name the roles that must use MFA");
            settings.Mfa = mfa;
        }

        if (request.Sso is { } sso)
        {
            if (sso.Enabled)
            {
                sso.Provider = RbacText.Pick(sso.Provider ?? "", RbacSsoProviders.All, "");
                if (sso.Provider.Length == 0) errors.Add("Sso.Provider", $"One of {RbacText.Join(RbacSsoProviders.All)}");
                if (!Uri.TryCreate(sso.MetadataUrl?.Trim(), UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
                    errors.Add("Sso.MetadataUrl", "The provider's metadata / authority URL (https)");
                if (string.IsNullOrWhiteSpace(sso.ClientIdentifier) && sso.Provider != RbacSsoProviders.Saml) errors.Add("Sso.ClientIdentifier", "The application's client id at the provider");
                if (sso.AutoProvision)
                {
                    var role = await KnownRolesAsync(sso.DefaultRoleCode is { } code ? [code] : [], clientId, "Sso.DefaultRoleCode", errors, cancellationToken);
                    if (role.Count == 0) errors.Add("Sso.DefaultRoleCode", "New users from the provider need a default role");
                    sso.DefaultRoleCode = role.FirstOrDefault();
                }
            }

            sso.Domains = RbacText.List(sso.Domains).Select(d => d.TrimStart('@').ToLowerInvariant()).ToList();
            if (sso.Domains.Any(d => !d.Contains('.') || d.Any(char.IsWhiteSpace))) errors.Add("Sso.Domains", "Email domains like contoso.com");
            settings.Sso = sso;
        }

        ApplySignIn(settings, request.Session, request.Lockout, errors);
        return await SaveAsync(settings, before, errors, "AuthenticationSettingsChanged", context, cancellationToken);
    }

    /// <summary>Session and lockout, on both tabs.</summary>
    private static void ApplySignIn(RbacSecuritySettings settings, RbacSessionPolicy? session, RbacLockoutPolicy? lockout, RbacErrors errors)
    {
        if (lockout is not null)
        {
            if (lockout.MaxFailedAttempts is < 1 or > 50) errors.Add("Lockout.MaxFailedAttempts", "1 to 50 failed sign-ins");
            if (lockout.ResetAfterMinutes is < 1 or > 1440) errors.Add("Lockout.ResetAfterMinutes", "1 to 1440 minutes");
            if (lockout.LockoutMinutes is < 0 or > 43200) errors.Add("Lockout.LockoutMinutes", "0 (until unlocked) to 43200 minutes");
            settings.Lockout = lockout;
        }

        if (session is not null)
        {
            if (session.IdleTimeoutMinutes is < 1 or > 1440) errors.Add("Session.IdleTimeoutMinutes", "1 to 1440 minutes");
            if (session.AbsoluteTimeoutHours is < 1 or > 720) errors.Add("Session.AbsoluteTimeoutHours", "1 to 720 hours");
            else if (session.AbsoluteTimeoutHours * 60 < session.IdleTimeoutMinutes) errors.Add("Session.AbsoluteTimeoutHours", "Can't be shorter than the idle timeout");
            if (session.MaxConcurrentSessions is < 0 or > 100) errors.Add("Session.MaxConcurrentSessions", "0 (no limit) to 100");
            settings.Session = session;
        }
    }

    private void ApplyRetentionPolicy(RbacAuditRetention retention, SaveRbacRetentionRequest request, RbacErrors errors, string field = "RetentionDays")
    {
        var days = request.RetentionDays ?? retention.RetentionDays;
        if (days < engine.MinRetentionDays || days > 3650) errors.Add(field, $"{engine.MinRetentionDays} to 3650 days");
        retention.RetentionDays = days;
        retention.Enabled = request.Enabled ?? retention.Enabled;
        retention.ArchiveEnabled = request.ArchiveEnabled ?? retention.ArchiveEnabled;
        retention.ArchiveAfterDays = request.ArchiveAfterDays ?? retention.ArchiveAfterDays;
        if (!retention.ArchiveEnabled) return;
        if (retention.ArchiveAfterDays < engine.MinRetentionDays || retention.ArchiveAfterDays > 3650)
            errors.Add("ArchiveAfterDays", $"Archive after {engine.MinRetentionDays} to 3650 days");
        else if (retention.Enabled && retention.ArchiveAfterDays >= days) errors.Add("ArchiveAfterDays", $"Archive entries before they are removed ({days} days)");
    }

    public async Task<RbacSecuritySettings> SaveRetentionAsync(SaveRbacRetentionRequest request, string? clientId, RbacAuditContext context, CancellationToken cancellationToken)
    {
        var settings = await repository.GetAsync(clientId, cancellationToken);
        var before = Snapshot(settings);
        var errors = new RbacErrors();
        ApplyRetentionPolicy(settings.AuditRetention, request, errors);
        return await SaveAsync(settings, before, errors, "RetentionPolicyChanged", context, cancellationToken);
    }

    /// <summary>
    /// Removes the client's audit entries older than the retention days (when <paramref name="force"/> or retention is on).
    /// With the archive on, entries leave the log earlier, for the archive, and are removed from there.
    /// </summary>
    public async Task<RbacRetentionResult> ApplyRetentionAsync(string? clientId, RbacAuditContext context, bool force, CancellationToken cancellationToken)
    {
        var settings = await repository.GetAsync(clientId, cancellationToken);
        var now = Now();
        var retention = settings.AuditRetention;
        var archive = retention.ArchiveEnabled;
        var keepUntil = now.AddDays(-Math.Max(engine.MinRetentionDays, retention.RetentionDays));
        var cutoff = archive ? now.AddDays(-Math.Max(engine.MinRetentionDays, retention.ArchiveAfterDays)) : keepUntil;
        if (!force && !retention.Enabled && !archive)
        {
            return new RbacRetentionResult(0, null, cutoff);
        }

        var chain = RbacAuditRepository.ChainOf(clientId);
        var newest = await auditLog.LastAsync(chain, cancellationToken);
        var last = await auditLog.LastBeforeAsync(chain, cutoff, cancellationToken);
        long removed = 0;
        long? through = null;
        if (newest is not null && last is not null)
        {
            // The newest entry always stays: the next one links to it.
            var target = Math.Min(last.Sequence, newest.Sequence - 1);
            var anchor = target == last.Sequence ? last : (await auditLog.ChainPageAsync(chain, target - 1, 1, cancellationToken)).FirstOrDefault();
            if (target > 0 && anchor is not null && anchor.Sequence == target)
            {
                removed = await auditLog.PurgeThroughAsync(chain, target, anchor.Hash, context.Actor, now, cancellationToken, archive);
                through = target;
            }
        }

        // The archive also empties when nothing new goes into it any more.
        var fromArchive = retention.Enabled || (force && !archive) ? await auditLog.PurgeArchiveAsync(chain, keepUntil, cancellationToken) : 0;
        retention.LastAppliedAt = now;
        retention.LastRemoved = archive ? fromArchive : removed + fromArchive;
        retention.LastArchived = archive ? removed : 0;
        await repository.SaveAsync(settings, cancellationToken);
        if (fromArchive > 0 || (archive && removed > 0))
        {
            await audit.RecordAsync(context, clientId, new RbacAuditRecord(RbacAuditCategories.Settings, "RetentionApplied", Entity, RbacSecuritySettingsRepository.KeyOf(clientId),
                "Audit retention", $"Moved {(archive ? removed : 0)} entries to the archive; removed {fromArchive} archived entries older than {keepUntil:dd MMM yyyy}."), cancellationToken);
        }

        if (!archive && removed > 0)
        {
            await audit.RecordAsync(context, clientId, new RbacAuditRecord(RbacAuditCategories.Settings, "RetentionApplied", Entity, RbacSecuritySettingsRepository.KeyOf(clientId),
                "Audit retention", $"Removed {removed} entries older than {cutoff:dd MMM yyyy} (through #{through})."), cancellationToken);
        }

        return new RbacRetentionResult(removed, through, cutoff) { Archived = archive ? removed : 0, RemovedFromArchive = fromArchive };
    }

    private async Task<RbacSecuritySettings> SaveAsync(
        RbacSecuritySettings settings, Dictionary<string, string?> before, RbacErrors errors, string action, RbacAuditContext context, CancellationToken cancellationToken)
    {
        if (errors.Count > 0)
        {
            throw new RbacValidationException(errors);
        }

        settings.UpdatedAt = Now();
        settings.UpdatedBy = context.Actor;
        await repository.SaveAsync(settings, cancellationToken);
        var changes = RbacChanges.Between(before, Snapshot(settings));
        if (changes.Count > 0)
        {
            await audit.RecordAsync(context, settings.ClientId, new RbacAuditRecord(RbacAuditCategories.Settings, action, Entity, settings.Key,
                action == "AuthenticationSettingsChanged" ? "Authentication" : action == "RetentionPolicyChanged" ? "Audit retention" : "Security settings", Changes: changes),
                cancellationToken);
        }

        return settings;
    }

    private async Task<List<string>> KnownRolesAsync(IEnumerable<string>? codes, string? clientId, string field, RbacErrors errors, CancellationToken cancellationToken)
    {
        var wanted = RbacText.List(codes);
        var found = await roles.GetByCodesAsync(wanted, clientId, cancellationToken);
        foreach (var missing in wanted.Where(c => !found.ContainsKey(c.ToUpperInvariant()))) errors.Add(field, $"There is no role {missing}");
        return wanted.Where(c => found.ContainsKey(c.ToUpperInvariant())).Select(c => found[c.ToUpperInvariant()].Code).ToList();
    }

    private static Dictionary<string, string?> Snapshot(RbacSecuritySettings s) => new()
    {
        ["Password"] = JsonSerializer.Serialize(s.Password, Json), ["Mfa"] = JsonSerializer.Serialize(s.Mfa, Json), ["Sso"] = JsonSerializer.Serialize(s.Sso, Json),
        ["Session"] = JsonSerializer.Serialize(s.Session, Json), ["Lockout"] = JsonSerializer.Serialize(s.Lockout, Json),
        ["BusinessHours"] = JsonSerializer.Serialize(s.BusinessHours, Json), ["Invitations"] = JsonSerializer.Serialize(s.Invitations, Json),
        ["AuditRetention"] = $"{(s.AuditRetention.Enabled ? "On" : "Off")}, {s.AuditRetention.RetentionDays} days"
            + (s.AuditRetention.ArchiveEnabled ? $", archived after {s.AuditRetention.ArchiveAfterDays} days" : ""), ["DefaultTimeZone"] = s.DefaultTimeZone,
        ["TrustedNetworks"] = RbacChanges.Text(s.TrustedNetworks), ["ApproveNewDevices"] = RbacChanges.Text(s.ApproveNewDevices),
        ["NotifyPrivilegeChange"] = RbacChanges.Text(s.NotifyPrivilegeChange), ["MaskPersonalData"] = RbacChanges.Text(s.MaskPersonalData)
    };
}

/// <summary>Applies each client's audit retention policy once a day.</summary>
public sealed class RbacRetentionHostedService(IServiceScopeFactory scopes, RbacEngineSettings settings, ILogger<RbacRetentionHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.RetentionWorkerEnabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromHours(6));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var repository = scope.ServiceProvider.GetRequiredService<RbacSecuritySettingsRepository>();
                var service = scope.ServiceProvider.GetRequiredService<RbacSecurityService>();
                foreach (var client in await repository.WithRetentionAsync(stoppingToken))
                {
                    if (client.AuditRetention.LastAppliedAt is { } last && last > DateTime.UtcNow.AddHours(-20)) continue;
                    await service.ApplyRetentionAsync(client.ClientId, RbacAuditContext.System, false, stoppingToken);
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "RBAC & Security: audit retention could not be applied; trying again later.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
