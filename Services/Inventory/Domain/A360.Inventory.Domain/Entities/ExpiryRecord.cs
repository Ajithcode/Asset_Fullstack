using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Inventory.Domain.Entities;

/// <summary>
/// An expiring lot at one place: item + batch / lot + warehouse + bin, with its expiry date and quantity. The quantity
/// typed on Record Expiry is used until the stock ledger holds that batch at that place; then the ledger's is reported.
/// </summary>
public class ExpiryRecord : BaseEntity
{
    [BsonElement("item_id")]
    public string ItemId { get; set; } = null!;

    [BsonElement("item_code")]
    public string ItemCode { get; set; } = null!;

    [BsonElement("item_name")]
    public string? ItemName { get; set; }

    [BsonElement("batch_id")]
    public string? BatchId { get; set; }

    [BsonElement("batch_no")]
    public string BatchNo { get; set; } = null!;

    [BsonElement("expiry_date")]
    public DateTime ExpiryDate { get; set; }

    [BsonElement("available_qty")]
    public double AvailableQty { get; set; }

    [BsonElement("warehouse_id")]
    public string WarehouseId { get; set; } = null!;

    [BsonElement("warehouse_code")]
    public string? WarehouseCode { get; set; }

    [BsonElement("bin_id")]
    public string BinId { get; set; } = null!;

    [BsonElement("bin_code")]
    public string? BinCode { get; set; }

    /// <summary>Open, Disposed, Returned to Supplier, Extended or Quarantined (<see cref="ExpiryDispositions"/>).</summary>
    [BsonElement("disposition")]
    public string Disposition { get; set; } = ExpiryDispositions.Open;

    /// <summary>Ledger transactions the dispositions posted (scrap / return); while any exist the record is kept.</summary>
    [BsonElement("transaction_ids")]
    public List<string> TransactionIds { get; set; } = [];

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    [BsonElement("history")]
    public List<ExpiryEvent> History { get; set; } = [];
}

public class ExpiryEvent
{
    [BsonElement("action")]
    public string Action { get; set; } = null!;

    [BsonElement("quantity")]
    public double? Quantity { get; set; }

    [BsonElement("expiry_date")]
    public DateTime? ExpiryDate { get; set; }

    [BsonElement("transaction_number")]
    public string? TransactionNumber { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    [BsonElement("by")]
    public string? By { get; set; }

    [BsonElement("at")]
    public DateTime At { get; set; }
}

/// <summary>Set Alerts / Settings of Expiry Management, one per client.</summary>
public class ExpirySettings : BaseEntity
{
    /// <summary>Within this many days a lot is Critical.</summary>
    [BsonElement("critical_days")]
    public int CriticalDays { get; set; } = 7;

    /// <summary>Within this many days a lot is Expiring Soon (the "Expiring in 30 Days" tile).</summary>
    [BsonElement("warning_days")]
    public int WarningDays { get; set; } = 30;

    /// <summary>Within this many days a lot is Upcoming; beyond it, Valid.</summary>
    [BsonElement("notice_days")]
    public int NoticeDays { get; set; } = 90;

    [BsonElement("alerts_enabled")]
    public bool AlertsEnabled { get; set; } = true;

    /// <summary>Days before expiry an alert goes out, e.g. 90, 30, 7, 0.</summary>
    [BsonElement("alert_days")]
    public List<int> AlertDays { get; set; } = [30, 7, 0];

    /// <summary>Email, In-App, SMS.</summary>
    [BsonElement("channels")]
    public List<string> Channels { get; set; } = ["Email", "In-App"];

    [BsonElement("notify_roles")]
    public List<string> NotifyRoles { get; set; } = ["Store Keeper", "Inventory Manager"];

    [BsonElement("notify_users")]
    public List<string> NotifyUsers { get; set; } = [];

    [BsonElement("daily_digest")]
    public bool DailyDigest { get; set; } = true;

    /// <summary>Expired lots are reported Quarantined without anyone setting it.</summary>
    [BsonElement("auto_quarantine_expired")]
    public bool AutoQuarantineExpired { get; set; }

    /// <summary>Lots without a disposition: First Expiry First Out is suggested on issues.</summary>
    [BsonElement("fefo")]
    public bool Fefo { get; set; } = true;

    [BsonElement("rows_per_page")]
    public int RowsPerPage { get; set; } = 5;

    /// <summary>The list leaves out disposed and returned lots.</summary>
    [BsonElement("hide_closed")]
    public bool HideClosed { get; set; }
}

public static class ExpiryDispositions
{
    public const string Open = "Open";
    public const string Disposed = "Disposed";
    public const string Returned = "Returned to Supplier";
    public const string Extended = "Extended";
    public const string Quarantined = "Quarantined";

    public static readonly string[] All = [Open, Disposed, Returned, Extended, Quarantined];
}

public static class ExpiryStates
{
    public const string Expired = "Expired";
    public const string Critical = "Critical";
    public const string ExpiringSoon = "Expiring Soon";
    public const string Upcoming = "Upcoming";
    public const string Valid = "Valid";

    public static readonly string[] All = [Expired, Critical, ExpiringSoon, Upcoming, Valid];

    public static string Of(int days, ExpirySettings s) =>
        days < 0 ? Expired : days <= s.CriticalDays ? Critical : days <= s.WarningDays ? ExpiringSoon : days <= s.NoticeDays ? Upcoming : Valid;
}

public static class AlertChannels
{
    public static readonly string[] All = ["Email", "In-App", "SMS"];
}
