using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;

namespace A360.Wip.Api.Operations;

public sealed record PermitCheckLine(string Requirement, bool Satisfied, string? PermitId, string Detail);

public sealed record PermitCheckResult(bool Passed, IReadOnlyList<PermitCheckLine> Lines)
{
    public string Summary => Passed
        ? Lines.Count == 0 ? "No permits required." : "All required permits are valid."
        : string.Join("; ", Lines.Where(l => !l.Satisfied).Select(l => $"{l.Requirement}: {l.Detail}"));
}

/// <summary>
/// Validates that the permits a job (or stage) needs exist and are valid right now before work starts.
/// A requirement is met by a permit raised for the job (by Job Order No. or id) whose type / name / id matches,
/// whose status authorises work, that is inside its validity window and not suspended or revoked,
/// and that covers the stage when it is stage-specific. Physical isolation stays with the customer's safety systems.
/// </summary>
public sealed class PermitGuard
{
    private readonly IPermitMasterRepository _permits;

    public PermitGuard(IPermitMasterRepository permits)
    {
        _permits = permits;
    }

    public async Task<IReadOnlyList<PermitMaster>> PermitsOfAsync(JobOrder order, CancellationToken ct)
    {
        var byNo = await _permits.GetByJobIdAsync(order.JobOrderNo, ct);
        var byId = await _permits.GetByJobIdAsync(order.Id, ct);

        return byNo.Concat(byId)
            .Where(p => !p.IsDeleted && (order.ClientId is null || p.ClientId is null || p.ClientId == order.ClientId))
            .GroupBy(p => p.Id)
            .Select(g => g.First())
            .ToList();
    }

    public async Task<PermitCheckResult> CheckJobAsync(JobOrder order, IReadOnlyList<string>? stagePermitTypes, DateTime now, CancellationToken ct)
    {
        var requirements = order.Permits
            .Where(p => p.IsMandatory)
            .Select(p => (Name: p.PermitName, Id: p.PermitMasterId))
            .Concat((stagePermitTypes ?? []).Select(t => (Name: t, Id: (string?)null)))
            .Where(r => !string.IsNullOrWhiteSpace(r.Name) || r.Id is not null)
            .DistinctBy(r => (r.Name?.Trim().ToLowerInvariant(), r.Id))
            .ToList();

        if (requirements.Count == 0)
        {
            return new PermitCheckResult(true, []);
        }

        var permits = await PermitsOfAsync(order, ct);
        var lines = new List<PermitCheckLine>();

        foreach (var (name, id) in requirements)
        {
            var candidates = permits.Where(p =>
                    (id is not null && p.Id == id)
                    || Same(p.PermitType, name) || Same(p.PermitTitle, name) || Same(p.PermitId, name))
                .ToList();

            if (candidates.Count == 0)
            {
                lines.Add(new PermitCheckLine(name, false, null, "no permit raised for this job"));
                continue;
            }

            var valid = candidates.FirstOrDefault(p => Problem(p, now) is null);

            lines.Add(valid is not null
                ? new PermitCheckLine(name, true, valid.PermitId, valid.ValidTo is { } until ? $"valid until {until:dd-MMM-yyyy HH:mm}" : "active")
                : new PermitCheckLine(name, false, candidates[0].PermitId, Problem(candidates[0], now)!));
        }

        return new PermitCheckResult(lines.All(l => l.Satisfied), lines);
    }

    /// <summary>
    /// Why a permit does not authorise work now, or null when it does. Only an Active permit inside its validity window
    /// authorises work (Pending / In Progress are still being prepared; Suspended, Expired, Closed and Cancelled stop it).
    /// </summary>
    public static string? Problem(PermitMaster permit, DateTime now)
    {
        var status = PermitStatuses.Effective(permit, now);

        if (status == PermitStatuses.Active)
        {
            return permit.ValidFrom is { } from && from > now ? $"permit {permit.PermitId} is not valid until {from:dd-MMM-yyyy HH:mm}" : null;
        }

        return status switch
        {
            PermitStatuses.Expired => $"permit {permit.PermitId} expired {permit.ValidTo:dd-MMM-yyyy HH:mm}",
            PermitStatuses.Suspended => $"permit {permit.PermitId} is suspended",
            PermitStatuses.Pending or PermitStatuses.InProgress => $"permit {permit.PermitId} is {status}, not yet Active",
            _ => $"permit {permit.PermitId} is {status}"
        };
    }

    private static bool Same(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
