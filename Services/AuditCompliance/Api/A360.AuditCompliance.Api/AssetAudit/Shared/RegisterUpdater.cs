using A360.AuditCompliance.Domain.AssetAudit;
using A360.AuditCompliance.Repository.AssetAudit;
using MongoDB.Bson;

namespace A360.AuditCompliance.Api.AssetAudit.Shared;

/// <summary>The register as it is now, read once per request.</summary>
public sealed class RegisterSnapshot(IReadOnlyList<RegisterAsset> assets)
{
    public IReadOnlyList<RegisterAsset> Assets => assets;

    public LocationDirectory Places { get; } = new(assets);

    private readonly Dictionary<string, RegisterAsset> _byId = assets.GroupBy(a => a.RegistrationId, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

    public RegisterAsset? Asset(string? registrationId) => registrationId is null ? null : _byId.GetValueOrDefault(registrationId);
}

/// <summary>Carries an audit's outcome over to the asset register, and keeps on the row what became of it.</summary>
public sealed class RegisterUpdater(IAssetRegister register, CampaignAssetRepository rows, TimeProvider clock)
{
    private static readonly TimeSpan CallLimit = TimeSpan.FromMinutes(10);

    /// <summary>True while another request is changing the register for this row.</summary>
    public bool IsBusy(CampaignAsset row) => row.Register is { State: RegisterStates.Applying } update && clock.GetUtcNow().UtcDateTime - update.At < CallLimit;

    /// <param name="action">A reconciliation action or an approved proposal.</param>
    /// <param name="whenDone">Changes to save together with an outcome that isn't a failure.</param>
    public async Task<RegisterUpdate> ApplyAsync(string campaignCode, CampaignAsset row, string action, RegisterSnapshot now, Action<CampaignAsset>? whenDone, CancellationToken cancellationToken)
    {
        if (IsBusy(row)) throw AuditProblem.Conflict($"{Label(row)} is being updated in the register right now. Reload in a moment.");
        if (row.Register?.State == RegisterStates.Applying && row.IsExtra)
        {
            return await FinishAsync(row, RegisterStates.Manual, "Adding this asset was interrupted. Look in Assets for a registration draft of it before adding it again.", whenDone, cancellationToken);
        }

        var plan = Plan(row, action, now);
        if (plan.State is not null) return await FinishAsync(row, plan.State, plan.Message, whenDone, cancellationToken);

        // Saved first: if two people do this at once, only one gets past this line.
        row.Register = new RegisterUpdate { State = RegisterStates.Applying, At = clock.GetUtcNow().UtcDateTime };
        await SaveAsync(row, cancellationToken);

        // From here on the outcome is saved even if the caller goes away.
        RegisterResult result;
        try
        {
            result = plan.Add
                ? await register.AddDraftAsync(row, campaignCode, plan.Location, CancellationToken.None)
                : await register.UpdateAsync(row.RegistrationId!, plan.Location, plan.Condition, plan.Status, CancellationToken.None);
        }
        catch (Exception exception)
        {
            await FinishAsync(row, RegisterStates.Failed, "The register could not be updated: " + exception.Message, null, CancellationToken.None);
            throw;
        }

        if (result.Error is not null) return await FinishAsync(row, RegisterStates.Failed, result.Error, null, CancellationToken.None);
        if (plan.Add) row.RegistrationId = result.RegistrationId;
        if (row.System is { } system && row.Audit is { } audit)
        {
            if (plan.Location is not null) (system.Location, system.LocationId) = (audit.Location, audit.LocationId);
            if (plan.Condition is not null) system.Condition = plan.Condition;
        }

        if (plan.Status is not null && row.System is not null) row.System.Status = plan.Status;
        var message = plan.Add ? $"Registration draft {result.RegistrationId} was created. Complete it in Assets." : plan.Message;
        return await FinishAsync(row, plan.Message is null ? RegisterStates.Applied : RegisterStates.Manual, message, whenDone, CancellationToken.None);
    }

    private sealed record Change(string? State = null, string? Message = null, BsonDocument? Location = null, string? Condition = null, string? Status = null, bool Add = false);

    private static Change Plan(CampaignAsset row, string action, RegisterSnapshot now)
    {
        if (action is ReconActions.CreateAsset or ApprovalRules.AddToRegister)
        {
            return row.RegistrationId is not null
                ? new Change(RegisterStates.Applied, $"Already added as {row.RegistrationId}.")
                : new Change(Location: Place(now, row.Audit)?.Stored, Add: true);
        }

        if (now.Asset(row.RegistrationId) is not { } current) return new Change(RegisterStates.Failed, "The asset is no longer in the register.");
        if (action is ReconActions.MarkMissing or ApprovalRules.MarkMissing)
        {
            return current.Status?.ToLowerInvariant() switch
            {
                "lost" => new Change(RegisterStates.Applied, "The register already says Lost."),
                "disposed" or "retired" => new Change(RegisterStates.Manual, $"The register says {current.Status}, so it wasn't changed to Lost."),
                _ => new Change(Status: "Lost")
            };
        }

        var all = action == ReconActions.UpdateSystem;
        if (!all && action is not (ApprovalRules.UpdateLocation or ApprovalRules.UpdateCondition or ApprovalRules.UpdateQuantity or ApprovalRules.UpdateDetails))
        {
            return new Change(RegisterStates.Manual, $"\"{action}\" has to be carried out by hand; the register wasn't changed.");
        }

        var audit = row.Audit ?? new AuditRecord();
        var known = row.System ??= new SystemRecord();
        var live = new SystemRecord { Location = current.Location.Label, LocationId = current.Location.Id };
        var todo = new List<string>();
        BsonDocument? location = null;
        string? condition = null;

        if ((all || action == ApprovalRules.UpdateLocation) && VerificationRules.Moved(known, audit) && VerificationRules.Moved(live, audit))
        {
            if (VerificationRules.Moved(live, new AuditRecord { Location = known.Location, LocationId = known.LocationId }))
            {
                // Remembered, so that doing it again after a look goes through.
                (known.Location, known.LocationId) = (live.Location, live.LocationId);
                return new Change(RegisterStates.Failed, $"The register's location changed to {live.Location ?? "none"} after the audit started. Check which one is right, then try again.");
            }

            location = Place(now, audit)?.Stored;
            if (location is null) todo.Add($"Set the location to \"{audit.Location}\" in Assets: no registered asset is at a place with that name, so it couldn't be matched");
        }

        if ((all || action == ApprovalRules.UpdateCondition) && !AuditText.Same(known.Condition, audit.Condition) && !AuditText.Same(current.Condition, audit.Condition))
        {
            if (!AuditText.Same(current.Condition, known.Condition))
            {
                known.Condition = current.Condition;
                return new Change(RegisterStates.Failed, $"The register's condition changed to {current.Condition ?? "none"} after the audit started. Check which one is right, then try again.");
            }

            condition = audit.Condition;
        }

        if ((all || action == ApprovalRules.UpdateQuantity) && Math.Abs(audit.Qty - current.Quantity) > 1e-9) todo.Add($"Correct the quantity to {audit.Qty:0.##} in Assets");
        if (row.Variance is VerificationRules.OwnerMismatch or VerificationRules.SerialMismatch or VerificationRules.DetailsMismatch) todo.Add($"Correct the record in Assets ({row.Variance.ToLowerInvariant()}): {row.Remarks}");

        var message = todo.Count > 0 ? string.Join(". ", todo) + "." : null;
        if (location is not null || condition is not null) return new Change(null, message, location, condition);
        return message is null ? new Change(RegisterStates.Applied, "The register was already up to date.") : new Change(RegisterStates.Manual, message);
    }

    private static RegisterLocation? Place(RegisterSnapshot now, AuditRecord? audit)
    {
        if (audit?.LocationId is { } id) return now.Places.All.FirstOrDefault(l => AuditText.Same(l.Id, id));
        var named = now.Places.All.Where(l => audit?.Location is not null && AuditText.Same(l.Label, audit.Location)).ToList();
        return named.Count == 1 ? named[0] : null;
    }

    private async Task<RegisterUpdate> FinishAsync(CampaignAsset row, string state, string? message, Action<CampaignAsset>? whenDone, CancellationToken cancellationToken)
    {
        row.Register = new RegisterUpdate { State = state, Message = message, At = clock.GetUtcNow().UtcDateTime };
        if (state != RegisterStates.Failed) whenDone?.Invoke(row);
        await SaveAsync(row, cancellationToken);
        return row.Register;
    }

    private async Task SaveAsync(CampaignAsset row, CancellationToken cancellationToken)
    {
        if (!await rows.SaveAsync(row, cancellationToken)) throw AuditProblem.Changed();
    }

    public static string Label(CampaignAsset row) => row.AssetTag ?? row.RegistrationId ?? row.Key;
}
