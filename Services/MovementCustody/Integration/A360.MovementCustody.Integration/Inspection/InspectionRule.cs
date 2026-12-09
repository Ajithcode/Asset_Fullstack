using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Availability;

namespace A360.MovementCustody.Integration.Inspection;

/// <summary>
/// Inspection blocks: the latest completed inspection failed, a blocking (e.g. Critical) finding is open, or a
/// statutory inspection is overdue (any transaction, except the allowed movement types); calibration failed or not
/// valid for the period (check-outs and reservations). Runs inside the save transaction.
/// </summary>
public sealed class InspectionRule(
    IInspectionStatusReader inspections, IAssetCatalog assets, InspectionIntegrationSettings settings, TimeProvider? clock = null) : IAvailabilityRule
{
    public int Order => 40;

    public async Task<IReadOnlyList<AvailabilityBlock>> CheckAsync(AvailabilityRequest request, CancellationToken cancellationToken)
    {
        var found = await assets.GetManyAsync(request.AssetIds, cancellationToken);
        var checkedAssets = found.Values
            .Where(asset => !(request.Operation == AvailabilityOperation.Movement
                              && request.MovementTypeOf(asset.Id) is { } type
                              && settings.MovementTypesAllowed.Contains(type, StringComparer.OrdinalIgnoreCase)))
            .DistinctBy(asset => asset.Id)
            .ToList();
        if (checkedAssets.Count == 0)
        {
            return [];
        }

        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var signals = await inspections.GetAsync(checkedAssets, now, cancellationToken);
        var blocks = new List<AvailabilityBlock>();
        var usesAsset = request.Operation is AvailabilityOperation.CheckOut or AvailabilityOperation.Reservation;

        foreach (var asset in checkedAssets)
        {
            if (!signals.TryGetValue(asset.Id, out var status))
            {
                continue;
            }

            void Block(string reason, string? reference) => blocks.Add(new AvailabilityBlock(asset.Id, SourceModules.Inspection, reason, reference));

            if (settings.BlockOnFailedInspection && status.LastCompleted is { OverallResult: "Fail" } failed)
            {
                Block($"{asset.Code} failed its last inspection ({failed.Title}, {failed.CompletedAt:dd MMM yyyy})", failed.Code);
            }

            foreach (var finding in status.OpenFindings.Where(finding =>
                         finding.Severity is not null && settings.BlockingFindingSeverities.Contains(finding.Severity, StringComparer.OrdinalIgnoreCase)))
            {
                Block($"{asset.Code} has an open {finding.Severity!.ToLowerInvariant()} finding: {finding.Title}", finding.Code);
            }

            if (settings.BlockOnOverdueStatutoryInspection)
            {
                foreach (var overdue in status.Overdue.Where(IsStatutory))
                {
                    Block($"{asset.Code} is overdue for {overdue.Title}{(overdue.DueDate is { } due ? $" (due {due:dd MMM yyyy})" : "")}", overdue.Code);
                }
            }

            if (usesAsset && settings.BlockOnInvalidCalibration)
            {
                var until = settings.CalibrationMustCoverPeriod ? request.ToUtc : request.FromUtc;
                foreach (var calibration in status.Calibrations)
                {
                    if (string.Equals(calibration.LastResult, "Fail", StringComparison.OrdinalIgnoreCase))
                    {
                        Block($"{asset.Code} failed calibration ({calibration.InstrumentCode})", calibration.InstrumentCode);
                    }
                    else if (calibration.NextDue is null)
                    {
                        Block($"{asset.Code} has no calibration due date ({calibration.InstrumentCode})", calibration.InstrumentCode);
                    }
                    else if (calibration.NextDue.Value.AddDays(1) <= until)
                    {
                        Block(calibration.NextDue.Value.AddDays(1) <= request.FromUtc
                                ? $"{asset.Code}'s calibration expired on {calibration.NextDue:dd MMM yyyy} ({calibration.InstrumentCode})"
                                : $"{asset.Code}'s calibration expires on {calibration.NextDue:dd MMM yyyy}, before the end of the period ({calibration.InstrumentCode})",
                            calibration.InstrumentCode);
                    }
                }
            }
        }

        return blocks;
    }

    private static bool IsStatutory(InspectionRecord record) =>
        string.Equals(record.Category, "Statutory", StringComparison.OrdinalIgnoreCase)
        || (record.Type?.Contains("Statutory", StringComparison.OrdinalIgnoreCase) ?? false);
}
