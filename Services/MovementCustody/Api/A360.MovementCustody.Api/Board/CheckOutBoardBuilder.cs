using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;

namespace A360.MovementCustody.Api.Board;

/// <summary>
/// Builds the Check-Out / Check-In screen from check-out transactions (this service) and registered assets
/// (Asset service), which give each row its category, type and model.
/// </summary>
public sealed class CheckOutBoardBuilder(
    IRegisteredAssetReader assetReader,
    IAssetCheckOutRepository checkOutRepository)
{
    private const string AllValue = "All";
    private const string BasePath = "/api/check-outs";

    public async Task<CheckOutBoardSnapshot> LoadAsync(string? clientId, CancellationToken cancellationToken)
    {
        var assets = await assetReader.GetAllAsync(clientId, cancellationToken);
        var transactions = await checkOutRepository.GetAllAsync(clientId, cancellationToken);
        return new CheckOutBoardSnapshot(assets, transactions);
    }

    public static CheckOutBoardSummaryResponse Summary(CheckOutBoardSnapshot snapshot, int? utcOffsetMinutes)
    {
        var now = DateTime.UtcNow;
        var today = TodayUtc(now, utcOffsetMinutes);
        var open = snapshot.Transactions.Where(item => item.Status == CheckOutStatus.CheckedOut).ToList();
        var checkedIn = snapshot.Transactions.Where(item => item.Status == CheckOutStatus.CheckedIn).ToList();
        var onTime = checkedIn.Count(item => item.CheckedInAt <= item.ExpectedReturnAt);

        return new CheckOutBoardSummaryResponse(
            snapshot.Transactions.Count,
            open.Count,
            checkedIn.Count,
            open.Count(item => IsDueToday(item, today)),
            open.Count(item => CheckOutResponse.Overdue(item, now)),
            checkedIn.Count == 0 ? 100 : Math.Round(onTime * 100m / checkedIn.Count, 1));
    }

    public static CheckOutBoardFiltersResponse Filters(CheckOutBoardSnapshot snapshot)
    {
        var custodians = snapshot.Transactions
            .GroupBy(item => CustodyBoardBuilder.CustodianKey(item.CheckedOutTo), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(item => item.CheckedOutAt).First().CheckedOutTo)
            .Select(custodian => new CustodyBoardCustodianOption(
                CustodyBoardBuilder.CustodianKey(custodian), custodian.CustodianName, custodian.CustodianType))
            .OrderBy(option => option.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new CheckOutBoardFiltersResponse(
            Distinct(snapshot.Assets.Select(asset => asset.Category)),
            Distinct(snapshot.Assets.Select(asset => asset.AssetType)),
            custodians,
            CheckOutStatus.All,
            CheckOutBoardTabs.Values);
    }

    /// <summary>Rows of the query's tab plus the count of every tab, all with the query's filters applied.</summary>
    public static (IReadOnlyList<CheckOutBoardRow> Rows, CheckOutBoardTabCounts Counts) Rows(
        CheckOutBoardSnapshot snapshot,
        CheckOutBoardQuery query,
        string tab)
    {
        var now = DateTime.UtcNow;
        var today = TodayUtc(now, query.UtcOffsetMinutes);
        var filtered = Filter(snapshot.Transactions.Select(item => Row(snapshot, item, now, today)), query, query.UtcOffsetMinutes);
        bool IsOpen(CheckOutBoardRow row) => row.CheckedInAt is null;

        var byTab = new Dictionary<string, List<CheckOutBoardRow>>
        {
            [CheckOutBoardTabs.Active] = filtered.Where(IsOpen).OrderByDescending(row => row.CheckedOutAt).ToList(),
            [CheckOutBoardTabs.All] = filtered.OrderByDescending(row => row.CheckedOutAt).ToList(),
            [CheckOutBoardTabs.Overdue] = filtered.Where(row => row.Status == CheckOutStatus.Overdue).OrderBy(row => row.ExpectedReturnAt).ToList(),
            [CheckOutBoardTabs.DueToday] = filtered.Where(row => IsOpen(row) && row.IsDueToday).OrderBy(row => row.ExpectedReturnAt).ToList(),
            [CheckOutBoardTabs.History] = filtered.Where(row => !IsOpen(row)).OrderByDescending(row => row.CheckedInAt).ToList()
        };

        var counts = new CheckOutBoardTabCounts(
            byTab[CheckOutBoardTabs.Active].Count,
            byTab[CheckOutBoardTabs.All].Count,
            byTab[CheckOutBoardTabs.Overdue].Count,
            byTab[CheckOutBoardTabs.DueToday].Count,
            byTab[CheckOutBoardTabs.History].Count);

        return (byTab[tab], counts);
    }

    /// <param name="transaction">The transaction shown, or null for an asset without an open check-out.</param>
    /// <param name="openCustody">The asset's open custody record, if any.</param>
    public static CheckOutDetailsResponse Details(
        string assetId,
        RegisteredAsset? asset,
        AssetCheckOut? transaction,
        CustodyRecord? openCustody)
    {
        var now = DateTime.UtcNow;
        var assetStatus = transaction is { Status: CheckOutStatus.CheckedOut }
            ? CheckOutResponse.StatusOf(transaction, now)
            : openCustody is not null ? "In Custody" : "Available";

        var info = new CheckOutAssetInfo(
            asset?.Id ?? assetId,
            asset?.Code ?? transaction?.AssetCode ?? assetId,
            asset?.AssetTag ?? transaction?.AssetTag,
            asset?.AssetName ?? transaction?.AssetName,
            asset?.Category,
            asset?.AssetType,
            asset?.Model,
            asset?.SerialNumber,
            asset?.ImageUrl,
            asset?.Location,
            asset?.Owner,
            asset?.Condition,
            asset?.WarrantyExpiry);

        return new CheckOutDetailsResponse(
            transaction is null ? null : CheckOutResponse.FromEntity(transaction),
            assetStatus,
            info,
            transaction is null ? [] : Timeline(transaction),
            Actions(asset?.Id ?? assetId, transaction, openCustody));
    }

    /// <summary>Transaction History panel: Checked-Out, Extension (if any), Checked-In, Completed.</summary>
    public static IReadOnlyList<CustodyTimelineEntry> Timeline(AssetCheckOut transaction)
    {
        var closed = transaction.Status == CheckOutStatus.CheckedIn;
        var firstExpected = transaction.Extensions.FirstOrDefault()?.PreviousExpectedReturnDate ?? transaction.ExpectedReturnAt;
        var entries = new List<CustodyTimelineEntry>
        {
            new("checked-out", "Checked-Out", "done", transaction.CheckedOutAt,
                $"By: {transaction.CheckedOutBy ?? "-"} | To: {transaction.CheckedOutTo.CustodianName}",
                transaction.CheckedOutBy, transaction.Id, firstExpected)
        };

        entries.AddRange(transaction.Extensions.Count > 0
            ? transaction.Extensions.Select(extension => new CustodyTimelineEntry(
                "extension", "Extension", "done", extension.ExtendedAt, extension.Reason, extension.ExtendedBy, transaction.Id,
                extension.NewExpectedReturnDate))
            : [new CustodyTimelineEntry("extension", "Extension (if any)", closed ? "skipped" : "upcoming", null, null, null, transaction.Id)]);

        if (closed)
        {
            var late = transaction.CheckedInAt > transaction.ExpectedReturnAt;
            entries.Add(new CustodyTimelineEntry("checked-in", "Checked-In", "done", transaction.CheckedInAt,
                string.Join(" | ", new[]
                {
                    $"By: {transaction.CheckedInBy ?? "-"}",
                    transaction.ReturnedBy is null ? null : $"Returned by: {transaction.ReturnedBy}",
                    transaction.ConditionIn is null ? null : $"Condition: {transaction.ConditionIn}",
                    late ? "Returned late" : "On time"
                }.OfType<string>()),
                transaction.CheckedInBy, transaction.Id));
            entries.Add(new CustodyTimelineEntry("completed", "Completed", "done", transaction.CheckedInAt,
                transaction.CheckInRemarks, transaction.CheckedInBy, transaction.Id));
        }
        else
        {
            entries.Add(new CustodyTimelineEntry("checked-in", "Checked-In", "upcoming", transaction.ExpectedReturnAt,
                "Expected return", null, transaction.Id, transaction.ExpectedReturnAt));
            entries.Add(new CustodyTimelineEntry("completed", "Completed", "upcoming", null, null, null, transaction.Id));
        }

        return entries;
    }

    /// <summary>Row action buttons and the endpoint each one calls.</summary>
    public static IReadOnlyList<CustodyActionInfo> Actions(string assetId, AssetCheckOut? transaction, CustodyRecord? openCustody)
    {
        var open = transaction?.Status == CheckOutStatus.CheckedOut;
        var self = transaction is null ? null : $"{BasePath}/{transaction.Id}";
        var notOpen = transaction is null ? "The asset is not checked out" : open ? null : "This transaction is already checked in";
        var checkOutBlocked = open
            ? $"The asset is already checked out ({transaction!.TransactionNumber})"
            : openCustody is not null
                ? $"The asset is in the custody of {openCustody.Custodian.CustodianName} ({openCustody.CustodyNumber})"
                : null;

        var actions = new List<CustodyActionInfo>
        {
            new("check-out", "Check-Out", checkOutBlocked is null, checkOutBlocked, "POST", BasePath),
            new("check-in", "Check-In", open, notOpen, "POST", self is null ? $"{BasePath}/check-in" : $"{self}/check-in"),
            new("extend", "Extend", open, notOpen, "POST", self is null ? BasePath : $"{self}/extend"),
            new("edit", "Edit", open, notOpen, "PUT", self ?? BasePath),
            new("delete", "Delete", open, notOpen, "DELETE", self ?? BasePath),
            new("history", "Asset History", true, null, "GET", $"{BasePath}/assets/{Uri.EscapeDataString(assetId)}/history")
        };

        if (self is not null)
        {
            actions.Insert(0, new CustodyActionInfo("view", "View", true, null, "GET", $"{self}/details"));
        }

        return actions;
    }

    private static CheckOutBoardRow Row(CheckOutBoardSnapshot snapshot, AssetCheckOut transaction, DateTime now, DateTime today)
    {
        var asset = snapshot.AssetFor(transaction.AssetId);

        return new CheckOutBoardRow(
            transaction.Id,
            transaction.TransactionNumber,
            transaction.AssetId,
            asset?.Code ?? transaction.AssetCode ?? transaction.AssetId,
            transaction.AssetName ?? asset?.AssetName,
            asset?.Model,
            asset?.Category,
            asset?.AssetType,
            transaction.CheckedOutTo,
            transaction.Purpose,
            transaction.CheckOutLocation?.Name,
            transaction.CheckedOutAt,
            transaction.ExpectedReturnAt,
            transaction.CheckedInAt,
            CheckOutResponse.StatusOf(transaction, now),
            transaction.Status == CheckOutStatus.CheckedOut && IsDueToday(transaction, today),
            transaction.Extensions.Count);
    }

    /// <summary>Start of the user's today, in UTC.</summary>
    public static DateTime TodayUtc(DateTime now, int? utcOffsetMinutes)
    {
        var offset = TimeSpan.FromMinutes(Math.Clamp(utcOffsetMinutes ?? 0, -14 * 60, 14 * 60));
        return DateTime.SpecifyKind(now.Add(offset).Date - offset, DateTimeKind.Utc);
    }

    private static bool IsDueToday(AssetCheckOut transaction, DateTime todayUtc) =>
        transaction.ExpectedReturnAt >= todayUtc && transaction.ExpectedReturnAt < todayUtc.AddDays(1);

    private static List<CheckOutBoardRow> Filter(IEnumerable<CheckOutBoardRow> rows, CheckOutBoardQuery query, int? utcOffsetMinutes)
    {
        var search = query.Search?.Trim();
        var custodian = IsAll(query.Custodian) ? null : query.Custodian!.Trim();
        var offset = TimeSpan.FromMinutes(Math.Clamp(utcOffsetMinutes ?? 0, -14 * 60, 14 * 60));
        var dayStart = query.Date is { } date ? DateTime.SpecifyKind(date.Date - offset, DateTimeKind.Utc) : (DateTime?)null;
        var dayEnd = dayStart?.AddDays(1);

        return rows
            .Where(row => Matches(row.Category, query.Category)
                && Matches(row.AssetType, query.AssetType)
                && Matches(row.Status, query.Status))
            .Where(row => custodian is null
                || string.Equals(CustodyBoardBuilder.CustodianKey(row.CheckedOutTo), custodian, StringComparison.OrdinalIgnoreCase)
                || string.Equals(row.CheckedOutTo.CustodianName, custodian, StringComparison.OrdinalIgnoreCase))
            .Where(row => dayStart is null
                || (row.CheckedOutAt < dayEnd && (row.CheckedInAt is null || row.CheckedInAt >= dayStart)))
            .Where(row => string.IsNullOrEmpty(search) || new[]
            {
                row.TransactionNumber, row.AssetCode, row.AssetName, row.Model, row.Purpose,
                row.CheckedOutTo.CustodianName, row.CheckedOutTo.CustodianCode, row.CheckedOutTo.DepartmentName
            }.Any(value => value?.Contains(search, StringComparison.OrdinalIgnoreCase) == true))
            .ToList();
    }

    private static bool IsAll(string? wanted) =>
        string.IsNullOrWhiteSpace(wanted) || wanted.StartsWith(AllValue, StringComparison.OrdinalIgnoreCase);

    private static bool Matches(string? value, string? wanted) =>
        IsAll(wanted) || string.Equals(value, wanted!.Trim(), StringComparison.OrdinalIgnoreCase);

    private static List<string> Distinct(IEnumerable<string?> values) =>
        values.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
}

/// <summary>Check-out transactions and registered assets, loaded once per request and indexed.</summary>
public sealed class CheckOutBoardSnapshot
{
    private readonly Dictionary<string, RegisteredAsset> _assetsByKey = new(StringComparer.Ordinal);

    public CheckOutBoardSnapshot(IReadOnlyList<RegisteredAsset> assets, IReadOnlyCollection<AssetCheckOut> transactions)
    {
        Assets = assets;
        Transactions = transactions;

        // Transactions may name an asset by its _id or by its registration id.
        foreach (var asset in assets)
        {
            _assetsByKey[asset.Id] = asset;
            if (asset.RegistrationId is not null)
            {
                _assetsByKey.TryAdd(asset.RegistrationId, asset);
            }
        }
    }

    public IReadOnlyList<RegisteredAsset> Assets { get; }
    public IReadOnlyCollection<AssetCheckOut> Transactions { get; }

    public RegisteredAsset? AssetFor(string assetId) => _assetsByKey.GetValueOrDefault(assetId);
}
