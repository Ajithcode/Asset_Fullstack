using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;

namespace A360.MovementCustody.Api.Board;

/// <summary>
/// Builds the Custody Management screen from custody records (this service) and registered assets
/// (Asset service), which give each row its category, type, model and location.
/// </summary>
public sealed class CustodyBoardBuilder(
    IRegisteredAssetReader assetReader,
    ICustodyRecordRepository custodyRepository)
{
    private const string AllValue = "All";
    private static readonly TimeSpan AcknowledgeWithin = TimeSpan.FromHours(48);
    private const int SeverelyOverdueDays = 7;

    public async Task<CustodyBoardSnapshot> LoadAsync(string? clientId, CancellationToken cancellationToken)
    {
        var assets = await assetReader.GetAllAsync(clientId, cancellationToken);
        var records = await custodyRepository.SearchAsync(
            new CustodyRecordFilter(null, null, null, null, false, clientId),
            cancellationToken);

        return new CustodyBoardSnapshot(assets, records);
    }

    public static CustodyBoardSummaryResponse Summary(CustodyBoardSnapshot snapshot)
    {
        var now = DateTime.UtcNow;
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var open = snapshot.Open;
        var overdue = open.Count(CustodyRecordResponse.Overdue);
        var compliant = open.Count(record => record.Acknowledged && !CustodyRecordResponse.Overdue(record));

        return new CustodyBoardSummaryResponse(
            open.Select(record => snapshot.AssetKey(record.AssetId)).Distinct(StringComparer.Ordinal).Count(),
            open.Select(record => CustodianKey(record.Custodian)).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            snapshot.Records.Count(record => record.PreviousCustodyId is not null && record.CheckedOutAt >= monthStart),
            overdue,
            open.Count(record => IsException(record, now)),
            open.Count == 0 ? 100 : Math.Round(compliant * 100m / open.Count, 1));
    }

    public static CustodyBoardFiltersResponse Filters(CustodyBoardSnapshot snapshot)
    {
        var custodians = snapshot.Records
            .GroupBy(record => CustodianKey(record.Custodian), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(record => record.CheckedOutAt).First().Custodian)
            .Select(custodian => new CustodyBoardCustodianOption(CustodianKey(custodian), custodian.CustodianName, custodian.CustodianType))
            .OrderBy(option => option.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new CustodyBoardFiltersResponse(
            Distinct(snapshot.Assets.Select(asset => asset.Category)),
            Distinct(snapshot.Assets.Select(asset => asset.AssetType)),
            custodians,
            CustodyBoardStatus.All,
            Distinct(snapshot.Assets.Select(asset => asset.Location)),
            CustodyBoardTabs.All);
    }

    /// <summary>Rows of the query's tab plus the count of every tab, all with the query's filters applied.</summary>
    public static (IReadOnlyList<CustodyBoardRow> Rows, CustodyBoardTabCounts Counts) Rows(
        CustodyBoardSnapshot snapshot,
        CustodyBoardQuery query,
        string tab)
    {
        var all = snapshot.Records.Select(record => Row(snapshot, record)).ToList();
        var filtered = Filter(all, query);
        bool IsOpen(CustodyBoardRow row) => row.ReturnedAt is null
            && row.Status is not (CustodyBoardStatus.Returned or CustodyBoardStatus.HandedOver or CustodyBoardStatus.Released);

        var byTab = new Dictionary<string, List<CustodyBoardRow>>
        {
            [CustodyBoardTabs.Register] = filtered.Where(IsOpen).OrderByDescending(row => row.CustodyFrom).ToList(),
            [CustodyBoardTabs.PendingHandover] = filtered.Where(row => IsOpen(row) && !row.Acknowledged).OrderByDescending(row => row.CustodyFrom).ToList(),
            [CustodyBoardTabs.Transfers] = filtered.Where(row => row.PreviousCustodyId is not null).OrderByDescending(row => row.CustodyFrom).ToList(),
            [CustodyBoardTabs.Overdue] = filtered.Where(row => row.Status == CustodyBoardStatus.Overdue).OrderBy(row => row.ExpectedUntil).ToList(),
            [CustodyBoardTabs.History] = filtered.Where(row => !IsOpen(row)).OrderByDescending(row => row.ReturnedAt).ToList()
        };

        var counts = new CustodyBoardTabCounts(
            byTab[CustodyBoardTabs.Register].Count,
            byTab[CustodyBoardTabs.PendingHandover].Count,
            byTab[CustodyBoardTabs.Transfers].Count,
            byTab[CustodyBoardTabs.Overdue].Count,
            byTab[CustodyBoardTabs.History].Count);

        return (byTab[tab], counts);
    }

    private static CustodyBoardRow Row(CustodyBoardSnapshot snapshot, CustodyRecord record)
    {
        var asset = snapshot.AssetFor(record.AssetId);
        var previous = record.PreviousCustodyId is null ? null : snapshot.RecordById(record.PreviousCustodyId);

        return new CustodyBoardRow(
            record.Id,
            record.CustodyNumber,
            record.AssetId,
            asset?.Code ?? record.AssetTag ?? record.AssetId,
            record.AssetTag ?? asset?.AssetTag,
            record.AssetName ?? asset?.AssetName,
            asset?.Category,
            asset?.AssetType,
            asset?.Model,
            record.Custodian,
            record.CustodyType,
            record.CheckedOutAt,
            record.ExpectedReturnDate,
            record.ReturnedAt,
            asset?.Location,
            StatusOf(record),
            record.Acknowledged,
            previous?.Custodian.CustodianName,
            record.PreviousCustodyId,
            record.NextCustodyId);
    }

    /// <summary>The Custody Status shown for a record on the board and in its detail panel.</summary>
    public static string StatusOf(CustodyRecord record) => record.Status switch
    {
        CustodyStatus.Returned => CustodyBoardStatus.Returned,
        CustodyStatus.HandedOver => CustodyBoardStatus.HandedOver,
        CustodyStatus.Released => CustodyBoardStatus.Released,
        _ when CustodyRecordResponse.Overdue(record) => CustodyBoardStatus.Overdue,
        _ when !record.Acknowledged => CustodyBoardStatus.PendingHandover,
        _ => CustodyBoardStatus.InCustody
    };

    private static bool IsException(CustodyRecord record, DateTime now) =>
        (record.ExpectedReturnDate is { } due && due.AddDays(SeverelyOverdueDays) < now)
        || (!record.Acknowledged && record.CheckedOutAt.Add(AcknowledgeWithin) < now);

    public static string CustodianKey(Custodian custodian) =>
        !string.IsNullOrWhiteSpace(custodian.CustodianId) ? custodian.CustodianId.Trim() : custodian.CustodianName.Trim();

    private static List<CustodyBoardRow> Filter(IEnumerable<CustodyBoardRow> rows, CustodyBoardQuery query)
    {
        var search = query.Search?.Trim();
        var day = query.Date?.Date;
        var custodian = IsAll(query.Custodian) ? null : query.Custodian!.Trim();

        return rows
            .Where(row => Matches(row.Category, query.Category)
                && Matches(row.AssetType, query.AssetType)
                && Matches(row.Status, query.Status)
                && Matches(row.Location, query.Location))
            .Where(row => custodian is null
                || string.Equals(CustodianKey(row.Custodian), custodian, StringComparison.OrdinalIgnoreCase)
                || string.Equals(row.Custodian.CustodianName, custodian, StringComparison.OrdinalIgnoreCase))
            .Where(row => day is null
                || (row.CustodyFrom.Date <= day && (row.ReturnedAt is null || row.ReturnedAt.Value.Date >= day)))
            .Where(row => string.IsNullOrEmpty(search) || new[]
            {
                row.AssetCode, row.AssetTag, row.AssetName, row.Model, row.CustodyNumber,
                row.Custodian.CustodianName, row.Custodian.CustodianCode, row.Custodian.DepartmentName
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

/// <summary>Custody records and registered assets, loaded once per request and indexed.</summary>
public sealed class CustodyBoardSnapshot
{
    private readonly Dictionary<string, RegisteredAsset> _assetsByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CustodyRecord> _recordsById = new(StringComparer.Ordinal);

    public CustodyBoardSnapshot(IReadOnlyList<RegisteredAsset> assets, IReadOnlyCollection<CustodyRecord> records)
    {
        Assets = assets;
        Records = records;
        Open = records.Where(record => record.Status == CustodyStatus.CheckedOut).ToList();

        // Records may name an asset by its _id or by its registration id.
        foreach (var asset in assets)
        {
            _assetsByKey[asset.Id] = asset;
            if (asset.RegistrationId is not null)
            {
                _assetsByKey.TryAdd(asset.RegistrationId, asset);
            }
        }

        foreach (var record in records)
        {
            _recordsById[record.Id] = record;
        }
    }

    public IReadOnlyList<RegisteredAsset> Assets { get; }
    public IReadOnlyCollection<CustodyRecord> Records { get; }
    public IReadOnlyList<CustodyRecord> Open { get; }

    public RegisteredAsset? AssetFor(string assetId) => _assetsByKey.GetValueOrDefault(assetId);

    public CustodyRecord? RecordById(string id) => _recordsById.GetValueOrDefault(id);

    /// <summary>The asset's _id when known, so both id forms count as one asset.</summary>
    public string AssetKey(string assetId) => AssetFor(assetId)?.Id ?? assetId;
}
