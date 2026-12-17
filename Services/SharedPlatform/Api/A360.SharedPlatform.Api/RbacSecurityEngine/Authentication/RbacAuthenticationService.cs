namespace A360.SharedPlatform.Api.RbacSecurityEngine.Authentication;

/// <param name="User">User id, user name, email or number.</param>
public sealed record RbacSignInCheckRequest(string? User, string? IpAddress, DateTime? At = null);

public sealed record RbacSignInCheck(
    bool Allowed, string Reason, string? UserId, bool MfaRequired, IReadOnlyList<string> MfaMethods, bool PasswordExpired, RbacSessionPolicy Session,
    IReadOnlyDictionary<string, string> BlockedRoles);

/// <param name="Event">See <see cref="RbacSignInEvents"/>.</param>
/// <param name="Method">e.g. Password, MFA, SSO.</param>
public sealed record RbacSignInEventRequest(string? User, string? Event, string? Method, string? IpAddress, string? UserAgent, string? Reason);

public sealed record RbacSignInEventResult(string? UserId, string? Status, bool Locked, DateTime? LockedUntil, int FailedAttempts, int? AttemptsLeft);

public sealed record RbacPasswordCheckRequest(string? Password, string? UserName, string? Email);

public sealed record RbacPasswordCheck(bool Valid, IReadOnlyList<string> Problems);

public static class RbacSignInEvents
{
    public const string SignIn = "SignIn";
    public const string SignInFailed = "SignInFailed";
    public const string MfaFailed = "MfaFailed";
    public const string SignOut = "SignOut";
    public const string PasswordChanged = "PasswordChanged";

    public static readonly string[] All = [SignIn, SignInFailed, MfaFailed, SignOut, PasswordChanged];

    /// <summary>The Action shown in the audit log.</summary>
    public static string Action(string e) => e switch
    {
        SignIn => "Login",
        SignInFailed => "LoginFailed",
        MfaFailed => "MfaFailed",
        SignOut => "Logout",
        _ => e
    };
}

/// <summary>
/// Authentication: the engine doesn't sign people in (Administration's sign-in service does) but decides with it. Before
/// a sign-in the service asks whether the user may sign in now (status, validity, IP / time rules, MFA); afterwards it
/// reports the outcome, which is audited, counts failed attempts and locks the user after too many (for the lockout time,
/// or until an administrator unlocks). A successful sign-in ends an expired automatic lock.
/// </summary>
public sealed class RbacAuthenticationService(
    RbacUserRepository users,
    RbacAccessService accessService,
    RbacRoleRepository roles,
    RbacSecuritySettingsRepository securitySettings,
    RbacAuditTrail audit,
    TimeProvider? clock = null)
{
    private const string Entity = "RbacUser";
    public const string LockoutActor = "system (lockout)";

    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    public async Task<RbacSignInCheck> CheckAsync(RbacSignInCheckRequest request, string? clientId, CancellationToken cancellationToken)
    {
        var security = await securitySettings.GetAsync(clientId, cancellationToken);
        var user = await users.FindAsync(request.User!, clientId, cancellationToken);
        if (user is null)
        {
            return new RbacSignInCheck(false, "Unknown user.", null, false, [], false, security.Session, new Dictionary<string, string>());
        }

        var at = request.At?.ToUniversalTime() ?? Now();
        if (RbacAccessEvaluator.UserBlock(user, at) is { } blocked)
        {
            return new RbacSignInCheck(false, blocked, user.Id, false, [], false, security.Session, new Dictionary<string, string>());
        }

        var active = RbacAccessEvaluator.ActiveRoles(user, await roles.GetByCodesAsync(user.RoleCodes, clientId, cancellationToken));
        var filter = RbacPolicyEvaluator.FilterRoles(active, await PoliciesAsync(clientId, cancellationToken),
            new RbacRequestContext(RbacText.Clean(request.IpAddress), at, security.BusinessHours), user, null);
        var mfa = RbacAccessService.MfaRequired(user, active, security);

        // Every role the user holds is stopped here and now: signing in would give them nothing.
        if (active.Count > 0 && filter.Kept.Count == 0)
        {
            return new RbacSignInCheck(false, "Blocked by access policy: " + string.Join("; ", filter.Blocked.Select(b => $"{b.Key}: {b.Value}")) + ".",
                user.Id, mfa, security.Mfa.Methods, false, security.Session, filter.Blocked);
        }

        var expired = security.Password.ExpiryDays > 0 && (user.PasswordChangedAt ?? user.CreatedAt) is { } changed && changed.AddDays(security.Password.ExpiryDays) <= at;
        return new RbacSignInCheck(true, expired ? "May sign in; the password must be changed." : "May sign in.", user.Id, mfa, security.Mfa.Methods, expired,
            security.Session, filter.Blocked);
    }

    public async Task<RbacSignInEventResult> RecordAsync(RbacSignInEventRequest request, string? clientId, RbacAuditContext context, CancellationToken cancellationToken)
    {
        var now = Now();
        var kind = RbacText.Pick(request.Event, RbacSignInEvents.All, "");
        var security = await securitySettings.GetAsync(clientId, cancellationToken);
        var user = await users.FindAsync(request.User!, clientId, cancellationToken);
        var where = context with
        {
            IpAddress = RbacText.Clean(request.IpAddress) ?? context.IpAddress, UserAgent = RbacText.Clean(request.UserAgent) ?? context.UserAgent,
            Actor = user?.UserName ?? RbacText.Clean(request.User) ?? context.Actor, IsService = false
        };
        var failed = kind is RbacSignInEvents.SignInFailed or RbacSignInEvents.MfaFailed;
        var method = RbacText.Clean(request.Method);
        var details = kind switch
        {
            RbacSignInEvents.SignIn => $"User login successful{(method is null ? "" : $" ({method})")}",
            RbacSignInEvents.SignInFailed => RbacText.Clean(request.Reason) ?? "Invalid credentials",
            RbacSignInEvents.MfaFailed => RbacText.Clean(request.Reason) ?? "Multi-factor authentication failed",
            RbacSignInEvents.SignOut => "User signed out",
            _ => "Password changed"
        };

        if (user is null)
        {
            await audit.RecordAsync(where, clientId, new RbacAuditRecord(RbacAuditCategories.Authentication, RbacSignInEvents.Action(kind), Entity, null, RbacText.Clean(request.User),
                $"{details} (unknown user)", Outcome: failed ? RbacAuditOutcomes.Failed : RbacAuditOutcomes.Success), cancellationToken);
            return new RbacSignInEventResult(null, null, false, null, 0, null);
        }

        var lockedNow = false;
        if (failed)
        {
            user.FailedLoginCount = user.LastFailedLoginAt is { } lastFail && lastFail > now.AddMinutes(-security.Lockout.ResetAfterMinutes) ? user.FailedLoginCount + 1 : 1;
            user.LastFailedLoginAt = now;
            details += $" (attempt {user.FailedLoginCount})";
            if (security.Lockout.Enabled && user.FailedLoginCount >= security.Lockout.MaxFailedAttempts
                && (user.Status != RbacUserStatus.Locked || RbacAccessEvaluator.LockExpired(user, now)))
            {
                user.Status = RbacUserStatus.Locked;
                user.LockedAt = now;
                user.LockedBy = LockoutActor;
                user.LockReason = $"{user.FailedLoginCount} failed sign-ins";
                user.LockedUntil = security.Lockout.LockoutMinutes > 0 ? now.AddMinutes(security.Lockout.LockoutMinutes) : null;
                lockedNow = true;
            }
        }
        else if (kind == RbacSignInEvents.SignIn)
        {
            if (RbacAccessEvaluator.LockExpired(user, now))
            {
                user.Status = RbacUserStatus.Active;
                user.LockedAt = null;
                user.LockedBy = null;
                user.LockReason = null;
                user.LockedUntil = null;
            }

            user.FailedLoginCount = 0;
            user.LastLoginAt = now;
            user.LastLoginIp = where.IpAddress;
        }
        else if (kind == RbacSignInEvents.PasswordChanged)
        {
            user.PasswordChangedAt = now;
        }

        user.UpdatedAt = now;
        await users.SaveSecurityStateAsync(user, cancellationToken);
        await audit.RecordAsync(where, clientId, new RbacAuditRecord(RbacAuditCategories.Authentication, RbacSignInEvents.Action(kind), Entity, user.Id, user.UserName, details,
            Outcome: failed ? RbacAuditOutcomes.Failed : RbacAuditOutcomes.Success), cancellationToken);
        if (lockedNow)
        {
            await audit.RecordAsync(RbacAuditContext.System with { IpAddress = where.IpAddress }, clientId, new RbacAuditRecord(RbacAuditCategories.Authentication, "LockedOut",
                Entity, user.Id, user.UserName,
                $"Locked after {user.FailedLoginCount} failed sign-ins" + (user.LockedUntil is { } until ? $" until {until:dd MMM yyyy HH:mm} UTC" : " until an administrator unlocks"),
                [new RbacAuditChange { Field = "Status", Before = RbacUserStatus.Active, After = RbacUserStatus.Locked }], RbacAuditOutcomes.Denied), cancellationToken);
        }

        var locked = user.Status == RbacUserStatus.Locked && !RbacAccessEvaluator.LockExpired(user, now);
        return new RbacSignInEventResult(user.Id, user.Status, locked, locked ? user.LockedUntil : null, user.FailedLoginCount,
            security.Lockout.Enabled && !locked ? Math.Max(0, security.Lockout.MaxFailedAttempts - user.FailedLoginCount) : null);
    }

    public async Task<RbacPasswordCheck> CheckPasswordAsync(RbacPasswordCheckRequest request, string? clientId, CancellationToken cancellationToken) =>
        CheckPassword(request, (await securitySettings.GetAsync(clientId, cancellationToken)).Password);

    public static RbacPasswordCheck CheckPassword(RbacPasswordCheckRequest request, RbacPasswordPolicy policy)
    {
        var password = request.Password ?? "";
        var problems = new List<string>();
        if (password.Length < policy.MinLength) problems.Add($"At least {policy.MinLength} characters");
        if (password.Length > 128) problems.Add("At most 128 characters");
        if (policy.RequireUppercase && !password.Any(char.IsUpper)) problems.Add("An upper-case letter");
        if (policy.RequireLowercase && !password.Any(char.IsLower)) problems.Add("A lower-case letter");
        if (policy.RequireDigit && !password.Any(char.IsDigit)) problems.Add("A digit");
        if (policy.RequireSymbol && password.All(char.IsLetterOrDigit)) problems.Add("A symbol");
        if (policy.DisallowUserName)
        {
            var names = new[] { RbacText.Clean(request.UserName), RbacText.Clean(request.Email)?.Split('@')[0] }.OfType<string>().Where(n => n.Length >= 3);
            if (names.Any(n => password.Contains(n, StringComparison.OrdinalIgnoreCase))) problems.Add("Not the user name or email");
        }

        return new RbacPasswordCheck(problems.Count == 0, problems);
    }

    private Task<IReadOnlyList<RbacAccessPolicy>> PoliciesAsync(string? clientId, CancellationToken cancellationToken) =>
        accessService.EnabledPoliciesAsync(clientId, cancellationToken);
}
