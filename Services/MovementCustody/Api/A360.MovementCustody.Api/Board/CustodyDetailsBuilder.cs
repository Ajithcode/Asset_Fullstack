using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;

namespace A360.MovementCustody.Api.Board;

/// <summary>
/// The panels under the Custody Management table for one record: Custody Details, Custodian Information,
/// Custody Timeline and Custody Actions.
/// </summary>
public static class CustodyDetailsBuilder
{
    private const string BasePath = "/api/custody-records";

    /// <param name="history">Every visible custody record of the asset, oldest first.</param>
    public static CustodyDetailsResponse Build(CustodyRecord record, RegisteredAsset? asset, IReadOnlyCollection<CustodyRecord> history)
    {
        var assetInfo = new CustodyAssetInfo(
            record.AssetId,
            asset?.Code ?? record.AssetTag ?? record.AssetId,
            record.AssetTag ?? asset?.AssetTag,
            record.AssetName ?? asset?.AssetName,
            asset?.Category,
            asset?.AssetType,
            asset?.Model,
            asset?.SerialNumber,
            asset?.ImageUrl,
            asset?.Location);

        return new CustodyDetailsResponse(
            CustodyRecordResponse.FromEntity(record),
            CustodyBoardBuilder.StatusOf(record),
            assetInfo,
            record.Custodian,
            Timeline(record, history),
            Actions(record, history));
    }

    /// <summary>
    /// From the first custody of the chain this record belongs to up to this record: assignment, transfers,
    /// acceptances and extensions, then how this record ended, or its expected return while it is open.
    /// </summary>
    public static IReadOnlyList<CustodyTimelineEntry> Timeline(CustodyRecord record, IReadOnlyCollection<CustodyRecord> history)
    {
        var chain = Chain(record, history);
        var entries = new List<CustodyTimelineEntry>();

        for (var index = 0; index < chain.Count; index++)
        {
            var link = chain[index];
            var name = link.Custodian.CustodianName;

            entries.Add(index == 0
                ? new CustodyTimelineEntry("assigned", "Custody Assigned", "done", link.CheckedOutAt,
                    $"Asset assigned to {name}", link.CheckedOutBy, link.Id)
                : new CustodyTimelineEntry("transferred", "Custody Transferred", "done", link.CheckedOutAt,
                    $"{chain[index - 1].Custodian.CustodianName} to {name}", link.CheckedOutBy, link.Id));

            if (link.Acknowledged)
            {
                entries.Add(new CustodyTimelineEntry("accepted", "Handover Accepted", "done", link.AcknowledgedAt ?? link.CheckedOutAt,
                    $"{name} confirmed receiving the asset", name, link.Id));
            }

            entries.AddRange(link.Extensions.Select(extension => new CustodyTimelineEntry(
                "extended", "Custody Extended", "done", extension.ExtendedAt, extension.Reason, extension.ExtendedBy, link.Id,
                extension.NewExpectedReturnDate)));
        }

        var closing = record.Status switch
        {
            CustodyStatus.Returned => new CustodyTimelineEntry("returned", "Return / Check-In", "done", record.ReturnedAt,
                record.ReturnRemarks ?? (record.ConditionIn is null ? null : $"Condition: {record.ConditionIn}"), record.ReturnedTo, record.Id),
            CustodyStatus.Released => new CustodyTimelineEntry("released", "Custody Released", "done", record.ReturnedAt,
                record.ReleaseReason, record.ReturnedTo, record.Id),
            CustodyStatus.HandedOver => new CustodyTimelineEntry("handed-over", "Handover / Transfer", "done", record.ReturnedAt,
                $"Handed over to {record.ReturnedTo}", record.UpdatedBy, record.NextCustodyId),
            _ => record.ExpectedReturnDate is { } due
                ? new CustodyTimelineEntry("expected-return", "Return / Check-In (Expected)", "upcoming", due, null, null, record.Id)
                : null
        };

        var ordered = entries.OrderBy(entry => entry.At).ToList();
        if (closing is not null)
        {
            ordered.Add(closing);
        }

        return ordered;
    }

    /// <summary>The Custody Actions buttons and the endpoint each one calls.</summary>
    public static IReadOnlyList<CustodyActionInfo> Actions(CustodyRecord record, IReadOnlyCollection<CustodyRecord> history)
    {
        var open = record.Status == CustodyStatus.CheckedOut;
        var closedReason = open ? null : $"This custody is {record.Status}";
        // A record opened by a check-out is returned and extended through that check-out only.
        var managed = open && record.CheckOutId is not null;
        var managedReason = closedReason ?? (managed
            ? $"Managed by check-out {record.CheckOutNumber ?? record.CheckOutId}; use the Check-Out / Check-In screen"
            : null);
        var openForAsset = history.FirstOrDefault(other => other.Status == CustodyStatus.CheckedOut);
        var self = $"{BasePath}/{record.Id}";

        return
        [
            new("transfer", "Transfer Custody", open && !managed, managedReason, "POST", $"{self}/handover"),
            new("handover", "Handover", open && !record.Acknowledged,
                closedReason ?? (record.Acknowledged ? "The custodian has already accepted the handover" : null),
                "POST", $"{self}/acknowledge"),
            new("check-out", "Check-Out", openForAsset is null,
                openForAsset is null ? null : $"The asset is checked out to {openForAsset.Custodian.CustodianName} ({openForAsset.CustodyNumber})",
                "POST", BasePath),
            new("check-in", "Check-In", open, closedReason, "POST",
                managed ? $"/api/check-outs/{record.CheckOutId}/check-in" : $"{self}/return"),
            new("extend", "Extend Custody", open, closedReason, "POST",
                managed ? $"/api/check-outs/{record.CheckOutId}/extend" : $"{self}/extend"),
            new("release", "Release Custody", open && !managed, managedReason, "POST", $"{self}/release"),
            new("history", "View History", true, null, "GET", $"{BasePath}/assets/{Uri.EscapeDataString(record.AssetId)}/history"),
            new("report", "Download Report", true, null, "GET", $"{self}/report")
        ];
    }

    /// <summary>The records linked to this one through handovers, first custody first, ending with this record.</summary>
    private static List<CustodyRecord> Chain(CustodyRecord record, IReadOnlyCollection<CustodyRecord> history)
    {
        var byId = history.ToDictionary(other => other.Id, StringComparer.Ordinal);
        var chain = new List<CustodyRecord> { record };
        var seen = new HashSet<string>(StringComparer.Ordinal) { record.Id };

        var previousId = record.PreviousCustodyId;
        while (previousId is not null && seen.Add(previousId) && byId.TryGetValue(previousId, out var previous))
        {
            chain.Insert(0, previous);
            previousId = previous.PreviousCustodyId;
        }

        return chain;
    }
}
