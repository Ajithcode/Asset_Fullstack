namespace A360.SharedPlatform.Api.RbacSecurityEngine.Users;

public sealed record SaveRbacUserRequest(
    string? UserName, string? FullName, string? Email, string? Phone, string? Department, string? JobTitle, string? ExternalRef, string? Status,
    List<string>? RoleCodes, List<string>? SiteIds, bool? AllSites, DateTime? ValidFrom, DateTime? ValidUntil, bool? MfaRequired, string? TimeZone = null,
    bool? SendInvitation = null);

/// <summary>A line of an Import Users file. Role: code or name; none gives Viewer.</summary>
public sealed record RbacImportRow(
    string? UserName, string? FullName, string? Email, string? Department, string? Role, string? Designation = null, string? Mobile = null, string? TimeZone = null);

public sealed record RbacImportResult(int Row, string? UserName, bool Ok, string? Message, RbacUser? User = null);

/// <summary>Validation problems (400) as a refusal.</summary>
public sealed class RbacValidationException(RbacErrors errors) : Exception("Validation failed.")
{
    public RbacErrors Errors { get; } = errors;
}

/// <summary>
/// Users: register, change, assign roles, lock / unlock and remove people, with the security rules: user names and emails
/// unique, roles must exist and not conflict (separation of duties), and the client always keeps one active
/// administrator. Every change is written to the audit trail with the fields changed.
/// </summary>
public sealed class RbacUserService(RbacUserRepository users, RbacRoleRepository roles, RbacNumbers numbers, RbacAuditTrail audit, TimeProvider? clock = null,
    IRbacPrivilegeNotifier? notifier = null)
{
    private const string Entity = "RbacUser";

    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    public async Task<RbacUser> CreateAsync(SaveRbacUserRequest request, string? clientId, string? tenantId, RbacAuditContext context, CancellationToken cancellationToken)
    {
        var now = Now();
        var user = new RbacUser { Status = RbacUserStatus.Active, ClientId = clientId, TenantId = tenantId, CreatedAt = now, CreatedBy = context.Actor };
        await ApplyAsync(user, request, clientId, cancellationToken);
        StampRoles(user, [], context);
        user.Number = await numbers.UserAsync(clientId, cancellationToken);
        user.UpdatedAt = now;
        user.UpdatedBy = context.Actor;
        user = await users.CreateAsync(user, cancellationToken);
        await audit.RecordAsync(context, clientId, new RbacAuditRecord(RbacAuditCategories.User, "Created", Entity, user.Id, user.UserName,
            Changes: RbacChanges.Between(null, Snapshot(user))), cancellationToken);
        return user;
    }

    public async Task<RbacUser> UpdateAsync(string id, SaveRbacUserRequest request, string? clientId, RbacAuditContext context, CancellationToken cancellationToken)
    {
        var user = await GetAsync(id, clientId, cancellationToken);
        var before = Snapshot(user);
        var held = user.RoleCodes.ToList();
        var wasAdmin = await IsActiveAdminAsync(user, clientId, cancellationToken);
        await ApplyAsync(user, request, clientId, cancellationToken);
        if (wasAdmin)
        {
            await KeepAnAdministratorAsync(user, clientId, cancellationToken);
        }

        StampRoles(user, held, context);
        var changes = RbacChanges.Between(before, Snapshot(user));
        await SaveAsync(user, context, cancellationToken);
        await audit.RecordAsync(context, clientId, new RbacAuditRecord(RbacAuditCategories.User,
            changes.Count == 1 && changes[0].Field == "Roles" ? "RolesAssigned" : "Updated", Entity, user.Id, user.UserName, Changes: changes), cancellationToken);
        await TellAsync(user, held, context, cancellationToken);
        return user;
    }

    /// <summary>
    /// Import Users: adds each line that can be added and says why the others can't. Users already registered are left as
    /// they are.
    /// </summary>
    public async Task<List<RbacImportResult>> ImportAsync(
        IReadOnlyList<RbacImportRow> rows, string? clientId, string? tenantId, RbacAuditContext context, CancellationToken cancellationToken)
    {
        var known = await roles.SearchAsync(clientId, RbacRoleStatus.Active, null, null, cancellationToken);
        var results = new List<RbacImportResult>();
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var wanted = RbacText.Clean(row.Role) ?? RbacStandardCatalogue.ViewerRole;
            var role = known.FirstOrDefault(r => r.Code.Equals(wanted, StringComparison.OrdinalIgnoreCase)) ?? known.FirstOrDefault(r => r.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase));
            if (role is null)
            {
                results.Add(new RbacImportResult(i + 1, row.UserName, false, $"There is no active role \"{wanted}\""));
                continue;
            }

            try
            {
                var user = await CreateAsync(new SaveRbacUserRequest(row.UserName, RbacText.Clean(row.FullName) ?? row.UserName, row.Email, row.Mobile, row.Department, row.Designation,
                    null, null, [role.Code], null, null, null, null, null, row.TimeZone), clientId, tenantId, context, cancellationToken);
                results.Add(new RbacImportResult(i + 1, user.UserName, true, null, user));
            }
            catch (RbacValidationException invalid)
            {
                results.Add(new RbacImportResult(i + 1, row.UserName, false, string.Join("; ", invalid.Errors.SelectMany(e => e.Value))));
            }
        }

        return results;
    }

    /// <summary>The switch on the user's Security tab.</summary>
    public async Task<RbacUser> SetMfaAsync(string id, bool required, string? clientId, RbacAuditContext context, CancellationToken cancellationToken)
    {
        var user = await GetAsync(id, clientId, cancellationToken);
        if (user.MfaRequired == required) return user;
        user.MfaRequired = required;
        await SaveAsync(user, context, cancellationToken);
        await audit.RecordAsync(context, clientId, new RbacAuditRecord(RbacAuditCategories.User, "Updated", Entity, user.Id, user.UserName,
            Changes: [new RbacAuditChange { Field = "MfaRequired", Before = RbacChanges.Text(!required), After = RbacChanges.Text(required) }]), cancellationToken);
        return user;
    }

    /// <summary>Sign out all sessions: those begun until now no longer count (the sign-in service asks with session-check).</summary>
    public async Task<RbacUser> EndSessionsAsync(string id, string? clientId, RbacAuditContext context, CancellationToken cancellationToken)
    {
        var user = await GetAsync(id, clientId, cancellationToken);
        user.SessionsEndedAt = Now();
        await SaveAsync(user, context, cancellationToken);
        await audit.RecordAsync(context, clientId, new RbacAuditRecord(RbacAuditCategories.User, "SessionsEnded", Entity, user.Id, user.UserName, "All sessions signed out"), cancellationToken);
        return user;
    }

    /// <summary>Approves a device waiting for it, or forgets one (it needs approval again, where devices do).</summary>
    public async Task<RbacUser> SetDeviceAsync(string id, string deviceId, bool approve, string? clientId, RbacAuditContext context, CancellationToken cancellationToken)
    {
        var user = await GetAsync(id, clientId, cancellationToken);
        var device = user.Devices.FirstOrDefault(d => d.Id == deviceId) ?? throw PlatformException.NotFound("Device not found.");
        if (approve && !RbacDevices.CanApprove(device))
            throw PlatformException.Conflict(device.Approved ? "The device is already approved." : "The sign-in service gave no id for this device, so it can't be approved.");
        if (approve)
        {
            device.Approved = true;
            device.ApprovedBy = context.Actor;
        }
        else
        {
            user.Devices.Remove(device);
        }

        await SaveAsync(user, context, cancellationToken);
        await audit.RecordAsync(context, clientId, new RbacAuditRecord(RbacAuditCategories.User, approve ? "DeviceApproved" : "DeviceRemoved", Entity, user.Id, user.UserName,
            device.UserAgent ?? device.Id), cancellationToken);
        return user;
    }

    /// <summary>Replaces the user's roles (separation of duties and the last administrator checked).</summary>
    public async Task<RbacUser> AssignRolesAsync(string id, List<string>? roleCodes, string? clientId, RbacAuditContext context, CancellationToken cancellationToken)
    {
        var user = await GetAsync(id, clientId, cancellationToken);
        var before = user.RoleCodes.ToList();
        var wasAdmin = await IsActiveAdminAsync(user, clientId, cancellationToken);
        var errors = new RbacErrors();
        user.RoleCodes = await CheckRolesAsync(roleCodes ?? [], clientId, errors, cancellationToken);
        if (errors.Count > 0) throw new RbacValidationException(errors);
        if (wasAdmin) await KeepAnAdministratorAsync(user, clientId, cancellationToken);

        StampRoles(user, before, context);
        await SaveAsync(user, context, cancellationToken);
        await audit.RecordAsync(context, clientId, new RbacAuditRecord(RbacAuditCategories.User, "RolesAssigned", Entity, user.Id, user.UserName,
            Changes: [new RbacAuditChange { Field = "Roles", Before = RbacChanges.Text(before), After = RbacChanges.Text(user.RoleCodes) }]), cancellationToken);
        await TellAsync(user, before, context, cancellationToken);
        return user;
    }

    public async Task<RbacUser> LockAsync(string id, string reason, string? clientId, RbacAuditContext context, CancellationToken cancellationToken)
    {
        var user = await GetAsync(id, clientId, cancellationToken);
        if (user.Status == RbacUserStatus.Locked) throw PlatformException.Conflict($"{user.UserName} is already locked.");
        var previous = user.Status;
        var wasAdmin = await IsActiveAdminAsync(user, clientId, cancellationToken);
        user.Status = RbacUserStatus.Locked;
        if (wasAdmin) await KeepAnAdministratorAsync(user, clientId, cancellationToken);

        user.LockedAt = Now();
        user.LockedBy = context.Actor;
        user.LockReason = reason;
        user.LockedUntil = null;
        await SaveAsync(user, context, cancellationToken);
        await audit.RecordAsync(context, clientId, new RbacAuditRecord(RbacAuditCategories.User, "Locked", Entity, user.Id, user.UserName, reason,
            [new RbacAuditChange { Field = "Status", Before = previous, After = RbacUserStatus.Locked }]), cancellationToken);
        return user;
    }

    public async Task<RbacUser> UnlockAsync(string id, string? remarks, string? clientId, RbacAuditContext context, CancellationToken cancellationToken)
    {
        var user = await GetAsync(id, clientId, cancellationToken);
        if (user.Status != RbacUserStatus.Locked) throw PlatformException.Conflict($"{user.UserName} isn't locked.");
        user.Status = RbacUserStatus.Active;
        user.LockedAt = null;
        user.LockedBy = null;
        user.LockReason = null;
        user.LockedUntil = null;
        user.FailedLoginCount = 0;
        await SaveAsync(user, context, cancellationToken);
        await audit.RecordAsync(context, clientId, new RbacAuditRecord(RbacAuditCategories.User, "Unlocked", Entity, user.Id, user.UserName, remarks,
            [new RbacAuditChange { Field = "Status", Before = RbacUserStatus.Locked, After = RbacUserStatus.Active }]), cancellationToken);
        return user;
    }

    /// <summary>Activate (also unlocks) or deactivate (also ends a lock); the last administrator stays active.</summary>
    public async Task<RbacUser> SetActiveAsync(string id, bool active, string? remarks, string? clientId, RbacAuditContext context, CancellationToken cancellationToken)
    {
        var user = await GetAsync(id, clientId, cancellationToken);
        if (active && user.Status == RbacUserStatus.Locked) return await UnlockAsync(id, remarks ?? "Activated", clientId, context, cancellationToken);
        var target = active ? RbacUserStatus.Active : RbacUserStatus.Inactive;
        if (user.Status == target) return user;

        var previous = user.Status;
        var wasAdmin = await IsActiveAdminAsync(user, clientId, cancellationToken);
        user.Status = target;
        if (wasAdmin) await KeepAnAdministratorAsync(user, clientId, cancellationToken);
        user.LockedAt = null;
        user.LockedBy = null;
        user.LockReason = null;
        user.LockedUntil = null;
        await SaveAsync(user, context, cancellationToken);
        await audit.RecordAsync(context, clientId, new RbacAuditRecord(RbacAuditCategories.User, active ? "Activated" : "Deactivated", Entity, user.Id, user.UserName, remarks,
            [new RbacAuditChange { Field = "Status", Before = previous, After = target }]), cancellationToken);
        return user;
    }

    public async Task DeleteAsync(string id, string? clientId, RbacAuditContext context, CancellationToken cancellationToken)
    {
        var user = await GetAsync(id, clientId, cancellationToken);
        if (await IsActiveAdminAsync(user, clientId, cancellationToken))
        {
            user.IsDeleted = true;
            await KeepAnAdministratorAsync(user, clientId, cancellationToken);
        }

        user.IsDeleted = true;
        await SaveAsync(user, context, cancellationToken);
        await audit.RecordAsync(context, clientId, new RbacAuditRecord(RbacAuditCategories.User, "Deleted", Entity, user.Id, user.UserName), cancellationToken);
    }

    public async Task<RbacUser> GetAsync(string id, string? clientId, CancellationToken cancellationToken) =>
        await users.GetVisibleAsync(id, clientId, cancellationToken) ?? throw PlatformException.NotFound("User not found.");

    /// <summary>Notes since when each role is held; one held before without a date stays without.</summary>
    private void StampRoles(RbacUser user, IReadOnlyCollection<string> before, RbacAuditContext context)
    {
        var now = Now();
        user.RoleAssignments = user.RoleCodes.Select(code =>
                user.RoleAssignments.FirstOrDefault(a => a.RoleCode.Equals(code, StringComparison.OrdinalIgnoreCase) && before.Contains(code, StringComparer.OrdinalIgnoreCase))
                ?? (before.Contains(code, StringComparer.OrdinalIgnoreCase) ? null : new RbacRoleAssignment { RoleCode = code, At = now, By = context.Actor }))
            .OfType<RbacRoleAssignment>().ToList();
    }

    private async Task TellAsync(RbacUser user, IReadOnlyCollection<string> before, RbacAuditContext context, CancellationToken cancellationToken)
    {
        if (notifier is null || (before.Count == user.RoleCodes.Count && before.All(c => user.RoleCodes.Contains(c, StringComparer.OrdinalIgnoreCase)))) return;
        string Names(IReadOnlyCollection<string> codes) => codes.Count == 0 ? "none" : RbacChanges.Text(codes)!;
        await notifier.ChangedAsync(user.ClientId, user.TenantId, $"Roles of {user.UserName} changed",
            $"{context.Actor} changed the roles of {user.FullName} ({user.UserName}) from {Names(before)} to {Names(user.RoleCodes)}.", user.Number, cancellationToken);
    }

    private async Task SaveAsync(RbacUser user, RbacAuditContext context, CancellationToken cancellationToken)
    {
        user.UpdatedAt = Now();
        user.UpdatedBy = context.Actor;
        await users.UpdateAsync(user.Id, user, cancellationToken);
    }

    private async Task ApplyAsync(RbacUser user, SaveRbacUserRequest request, string? clientId, CancellationToken cancellationToken)
    {
        var errors = new RbacErrors();
        var userName = RbacText.Clean(request.UserName);
        var email = RbacText.Clean(request.Email)?.ToLowerInvariant();
        if (userName is null || userName.Length > 100 || userName.Any(char.IsWhiteSpace)) errors.Add("UserName", "User name is required (at most 100 characters, no spaces)");
        else if (!userName.Equals(user.UserName, StringComparison.OrdinalIgnoreCase) && await users.TakenAsync("user_name", userName, clientId, user.Id, cancellationToken))
            errors.Add("UserName", $"User name {userName} is already used");
        if (!RbacText.IsEmail(email)) errors.Add("Email", "A valid email is required");
        else if (!email!.Equals(user.Email, StringComparison.OrdinalIgnoreCase) && await users.TakenAsync("email", email, clientId, user.Id, cancellationToken))
            errors.Add("Email", $"{email} is already used");
        if (string.IsNullOrWhiteSpace(request.FullName) || request.FullName.Trim().Length > 150) errors.Add("FullName", "Full name is required (at most 150 characters)");
        foreach (var (field, value) in new[] { ("Phone", request.Phone), ("Department", request.Department), ("JobTitle", request.JobTitle), ("ExternalRef", request.ExternalRef) })
        {
            if (value?.Trim().Length > 100) errors.Add(field, $"{field} is at most 100 characters");
        }

        // Locked only through lock / unlock: saving a locked user keeps the lock.
        var status = user.Status == RbacUserStatus.Locked ? RbacUserStatus.Locked : RbacText.Pick(request.Status, RbacUserStatus.Editable, user.Status ?? RbacUserStatus.Active);
        if (status.Length == 0) errors.Add("Status", "Status is Active or Inactive (use lock / unlock to lock)");
        var timeZone = RbacText.Clean(request.TimeZone) ?? user.TimeZone;
        if (timeZone is not null && !RbacTime.IsZone(timeZone)) errors.Add("TimeZone", $"Unknown time zone \"{timeZone}\"");
        var validFrom = request.ValidFrom?.ToUniversalTime();
        var validUntil = request.ValidUntil?.ToUniversalTime();
        if (validFrom >= validUntil) errors.Add("ValidUntil", "Access must end after it starts");
        var sites = RbacText.List(request.SiteIds ?? user.SiteIds);
        if (sites.Count > 500) errors.Add("SiteIds", "At most 500 sites");
        var roleCodes = await CheckRolesAsync(request.RoleCodes ?? user.RoleCodes, clientId, errors, cancellationToken);

        if (errors.Count > 0)
        {
            throw new RbacValidationException(errors);
        }

        user.UserName = userName!;
        user.Email = email!;
        user.FullName = request.FullName!.Trim();
        user.Phone = RbacText.Clean(request.Phone);
        user.Department = RbacText.Clean(request.Department);
        user.JobTitle = RbacText.Clean(request.JobTitle);
        user.ExternalRef = RbacText.Clean(request.ExternalRef);
        user.Status = status;
        user.RoleCodes = roleCodes;
        user.SiteIds = sites;
        user.AllSites = request.AllSites ?? user.AllSites;
        user.ValidFrom = validFrom;
        user.ValidUntil = validUntil;
        user.MfaRequired = request.MfaRequired ?? user.MfaRequired;
        user.TimeZone = timeZone;
    }

    /// <summary>The roles as stored (their real codes); adds errors for unknown roles and conflicting pairs.</summary>
    private async Task<List<string>> CheckRolesAsync(IEnumerable<string> roleCodes, string? clientId, RbacErrors errors, CancellationToken cancellationToken)
    {
        var codes = RbacText.List(roleCodes);
        if (codes.Count > 50) errors.Add("RoleCodes", "At most 50 roles");
        var found = await roles.GetByCodesAsync(codes, clientId, cancellationToken);
        foreach (var missing in codes.Where(c => !found.ContainsKey(c.ToUpperInvariant()))) errors.Add("RoleCodes", $"There is no role {missing}");
        foreach (var (a, b) in RbacAccessEvaluator.Conflicts(found.Values.ToList()))
        {
            errors.Add("RoleCodes", $"{a} and {b} may not be held together (separation of duties)");
        }

        return codes.Where(c => found.ContainsKey(c.ToUpperInvariant())).Select(c => found[c.ToUpperInvariant()].Code).ToList();
    }

    /// <summary>The user is active today and holds an active full-access role.</summary>
    private async Task<bool> IsActiveAdminAsync(RbacUser user, string? clientId, CancellationToken cancellationToken) =>
        !user.IsDeleted && RbacAccessEvaluator.UserBlock(user, Now()) is null
        && RbacAccessEvaluator.ActiveRoles(user, await roles.GetByCodesAsync(user.RoleCodes, clientId, cancellationToken)).Any(r => r.FullAccess);

    /// <summary>Refuses a change that would leave the client without an active administrator (when it had one: this user).</summary>
    private async Task KeepAnAdministratorAsync(RbacUser changed, string? clientId, CancellationToken cancellationToken)
    {
        if (await IsActiveAdminAsync(changed, clientId, cancellationToken))
        {
            return;
        }

        var admins = (await roles.SearchAsync(clientId, RbacRoleStatus.Active, null, null, cancellationToken)).Where(r => r.FullAccess).ToList();
        foreach (var role in admins)
        {
            foreach (var other in await users.WithRoleAsync(role.Code, clientId, cancellationToken))
            {
                if (other.Id != changed.Id && await IsActiveAdminAsync(other, clientId, cancellationToken))
                {
                    return;
                }
            }
        }

        throw PlatformException.Conflict($"{changed.UserName} is the last active administrator. Give another user a full-access role first.");
    }

    private static Dictionary<string, string?> Snapshot(RbacUser u) => new()
    {
        ["UserName"] = u.UserName, ["FullName"] = u.FullName, ["Email"] = u.Email, ["Phone"] = u.Phone, ["Department"] = u.Department, ["JobTitle"] = u.JobTitle,
        ["ExternalRef"] = u.ExternalRef, ["Status"] = u.Status, ["Roles"] = RbacChanges.Text(u.RoleCodes), ["Sites"] = u.AllSites ? "All sites" : RbacChanges.Text(u.SiteIds),
        ["ValidFrom"] = RbacChanges.Text(u.ValidFrom), ["ValidUntil"] = RbacChanges.Text(u.ValidUntil), ["MfaRequired"] = RbacChanges.Text(u.MfaRequired), ["TimeZone"] = u.TimeZone
    };
}
