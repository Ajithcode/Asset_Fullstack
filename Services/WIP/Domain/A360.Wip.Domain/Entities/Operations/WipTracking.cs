using A360.Domain.Entities;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.Wip.Domain.Entities;

/// <summary>
/// A unit of work in process (wip_items): a serialized item (PCB-1001) or a quantity-based lot moving through a job.
/// WIP items are NOT fixed assets: they have their own short operational lifecycle. Carriers (trolleys, bins) are assets.
/// While an item is linked to a carrier its location is the carrier's; after unlinking it keeps its last confirmed location.
/// </summary>
[BsonIgnoreExtraElements]
public class WipItem : BaseEntity
{
    [BsonElement("wip_item_no")]
    public string WipItemNo { get; set; } = null!;

    [BsonElement("item_code")]
    public string? ItemCode { get; set; }

    [BsonElement("item_description")]
    public string? ItemDescription { get; set; }

    [BsonElement("serial_no")]
    public string? SerialNo { get; set; }

    [BsonElement("batch_no")]
    public string? BatchNo { get; set; }

    [BsonElement("quantity")]
    public double Quantity { get; set; } = 1;

    [BsonElement("uom")]
    public string? Uom { get; set; }

    [BsonElement("barcode")]
    public string? Barcode { get; set; }

    [BsonElement("rfid_epc")]
    public string? RfidEpc { get; set; }

    [BsonElement("job_order_id")]
    public string? JobOrderId { get; set; }

    [BsonElement("job_order_no")]
    public string? JobOrderNo { get; set; }

    /// <summary>The asset id of the carrier (trolley / container) the item is on now.</summary>
    [BsonElement("carrier_id")]
    public string? CarrierId { get; set; }

    [BsonElement("current_process_code")]
    public string? CurrentProcessCode { get; set; }

    [BsonElement("current_stage_no")]
    public int? CurrentStageNo { get; set; }

    [BsonElement("current_stage_name")]
    public string? CurrentStageName { get; set; }

    [BsonElement("current_station_id")]
    public string? CurrentStationId { get; set; }

    [BsonElement("previous_station_id")]
    public string? PreviousStationId { get; set; }

    [BsonElement("next_expected_station_id")]
    public string? NextExpectedStationId { get; set; }

    [BsonElement("last_location_id")]
    public string? LastLocationId { get; set; }

    [BsonElement("last_zone_id")]
    public string? LastZoneId { get; set; }

    [BsonElement("last_location_name")]
    public string? LastLocationName { get; set; }

    /// <summary>Carrier, Scan, Rfid, Ble, Manual, Mes …</summary>
    [BsonElement("location_source")]
    public string? LocationSource { get; set; }

    [BsonElement("last_seen_at")]
    public DateTime? LastSeenAt { get; set; }

    [BsonElement("stage_entry_at")]
    public DateTime? StageEntryAt { get; set; }

    /// <summary>Pending, Passed, Failed, Rework, Quarantine, Scrapped.</summary>
    [BsonElement("quality_status")]
    public string QualityStatus { get; set; } = WipQualityStatuses.Pending;

    /// <summary>See <see cref="WipItemStatuses"/>; mirrored into BaseEntity.status.</summary>
    [BsonElement("wip_status")]
    public string WipStatus { get; set; } = WipItemStatuses.Registered;

    [BsonElement("priority")]
    public string? Priority { get; set; }

    [BsonElement("expected_completion")]
    public DateTime? ExpectedCompletion { get; set; }

    [BsonElement("external_ref")]
    public string? ExternalRef { get; set; }

    [BsonElement("external_system")]
    public string? ExternalSystem { get; set; }

    [BsonElement("parent_item_ids")]
    public List<string> ParentItemIds { get; set; } = [];

    [BsonElement("rework_count")]
    public int ReworkCount { get; set; }

    [BsonElement("completed_at")]
    public DateTime? CompletedAt { get; set; }

    /// <summary>Position in its station's queue (1 = next); null = by arrival time.</summary>
    [BsonElement("queue_position")]
    public int? QueuePosition { get; set; }

    [BsonElement("expedited")]
    public bool Expedited { get; set; }

    [BsonElement("expedite_reason")]
    public string? ExpediteReason { get; set; }

    /// <summary>Last issue raised against the item (Issues &amp; Delays).</summary>
    [BsonElement("issue_id")]
    public string? IssueId { get; set; }
}

public static class WipItemStatuses
{
    public const string Registered = "Registered";
    public const string InQueue = "In Queue";
    public const string InProcess = "In Process";
    public const string OnHold = "On Hold";
    public const string Rework = "Rework";
    public const string Completed = "Completed";
    public const string Scrapped = "Scrapped";
    public const string Missing = "Missing";
    /// <summary>Blocked: awaiting material, instructions or a resource (the WIP register's "Waiting").</summary>
    public const string Waiting = "Waiting";

    public static readonly string[] All = [Registered, InQueue, InProcess, Waiting, OnHold, Rework, Completed, Scrapped, Missing];
    public static readonly string[] Active = [Registered, InQueue, InProcess, Waiting, OnHold, Rework, Missing];

    /// <summary>Screen labels that mean a stored status.</summary>
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Queued"] = InQueue, ["Queue"] = InQueue, ["InProgress"] = InProcess, ["Blocked"] = Waiting
    };

    public static string? Normalize(string? value)
    {
        var key = value?.Trim().Replace(" ", "");
        if (string.IsNullOrEmpty(key)) return null;
        return Aliases.TryGetValue(key, out var alias) ? alias : All.FirstOrDefault(s => string.Equals(s.Replace(" ", ""), key, StringComparison.OrdinalIgnoreCase));
    }
}

public static class WipQualityStatuses
{
    public const string Pending = "Pending";
    public const string Passed = "Passed";
    public const string Failed = "Failed";
    public const string Rework = "Rework";
    public const string Quarantine = "Quarantine";
    public const string Scrapped = "Scrapped";

    public static readonly string[] All = [Pending, Passed, Failed, Rework, Quarantine, Scrapped];

    /// <summary>"Not Tested" (WIP register) is Pending; "Pass" / "Fail" are accepted too.</summary>
    public static string? Normalize(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            "not tested" or "nottested" or "untested" => Pending,
            "pass" => Passed,
            "fail" => Failed,
            _ => All.FirstOrDefault(s => string.Equals(s, value?.Trim(), StringComparison.OrdinalIgnoreCase))
        };
}

/// <summary>
/// Job Asset &amp; WIP Linking (wip_carrier_links): a temporary, transactional relationship – item on carrier,
/// carrier / machine / material on job. Permanent asset hierarchies (machine → component) stay in the Assets module.
/// A serialized item can have only one active carrier link at a time.
/// </summary>
[BsonIgnoreExtraElements]
public class WipCarrierLink : BaseEntity
{
    [BsonElement("link_no")]
    public string LinkNo { get; set; } = null!;

    /// <summary>ItemOnCarrier, CarrierOnJob, MachineOnJob, MaterialOnJob, ItemOnJob, ProductInBatch.</summary>
    [BsonElement("relationship_type")]
    public string RelationshipType { get; set; } = WipLinkTypes.ItemOnCarrier;

    [BsonElement("job_order_id")]
    public string? JobOrderId { get; set; }

    [BsonElement("job_order_no")]
    public string? JobOrderNo { get; set; }

    /// <summary>Parent side: carrier / container asset id, or the job for *OnJob links.</summary>
    [BsonElement("carrier_id")]
    public string? CarrierId { get; set; }

    /// <summary>Child side: WIP item id, or asset id for CarrierOnJob / MachineOnJob.</summary>
    [BsonElement("wip_item_id")]
    public string? WipItemId { get; set; }

    [BsonElement("child_ref")]
    public string? ChildRef { get; set; }

    [BsonElement("serial_no")]
    public string? SerialNo { get; set; }

    [BsonElement("batch_no")]
    public string? BatchNo { get; set; }

    [BsonElement("quantity")]
    public double Quantity { get; set; } = 1;

    [BsonElement("linked_from")]
    public DateTime LinkedFrom { get; set; }

    [BsonElement("linked_until")]
    public DateTime? LinkedUntil { get; set; }

    [BsonElement("linked_by")]
    public string? LinkedBy { get; set; }

    [BsonElement("unlinked_by")]
    public string? UnlinkedBy { get; set; }

    [BsonElement("link_location_id")]
    public string? LinkLocationId { get; set; }

    [BsonElement("unlink_location_id")]
    public string? UnlinkLocationId { get; set; }

    /// <summary>Barcode, Rfid, Ble, Manual, Api.</summary>
    [BsonElement("link_method")]
    public string LinkMethod { get; set; } = "Manual";

    [BsonElement("is_active")]
    public bool IsActive { get; set; } = true;

    [BsonElement("transferred_to_link_id")]
    public string? TransferredToLinkId { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}

public static class WipLinkTypes
{
    public const string ItemOnCarrier = "ItemOnCarrier";
    public const string CarrierOnJob = "CarrierOnJob";
    public const string MachineOnJob = "MachineOnJob";
    public const string MaterialOnJob = "MaterialOnJob";
    public const string ItemOnJob = "ItemOnJob";
    public const string ProductInBatch = "ProductInBatch";

    public static readonly string[] All = [ItemOnCarrier, CarrierOnJob, MachineOnJob, MaterialOnJob, ItemOnJob, ProductInBatch];

    public static string? Normalize(string? value) =>
        All.FirstOrDefault(s => string.Equals(s, value?.Trim(), StringComparison.OrdinalIgnoreCase));
}

public static class LinkMethods
{
    public static readonly string[] All = ["Barcode", "Rfid", "Ble", "Manual", "Api"];

    public static string Normalize(string? value) =>
        All.FirstOrDefault(s => string.Equals(s, value?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "Manual";
}

/// <summary>
/// Item genealogy and history (traceability_events): location, process, material and quality traceability.
/// Generated from real transactions; manual entries (corrections / imports) are flagged IsManual.
/// </summary>
[BsonIgnoreExtraElements]
public class TraceabilityEvent : BaseEntity
{
    [BsonElement("trace_no")]
    public string? TraceNo { get; set; }

    /// <summary>Location, Process, Material, Quality, Link, Split, Merge, Output, Correction.</summary>
    [BsonElement("dimension")]
    public string Dimension { get; set; } = TraceDimensions.Process;

    [BsonElement("event_type")]
    public string EventType { get; set; } = null!;

    [BsonElement("wip_item_id")]
    public string? WipItemId { get; set; }

    [BsonElement("serial_no")]
    public string? SerialNo { get; set; }

    [BsonElement("batch_no")]
    public string? BatchNo { get; set; }

    [BsonElement("product_code")]
    public string? ProductCode { get; set; }

    [BsonElement("job_order_id")]
    public string? JobOrderId { get; set; }

    [BsonElement("job_order_no")]
    public string? JobOrderNo { get; set; }

    [BsonElement("stage_no")]
    public int? StageNo { get; set; }

    [BsonElement("stage_name")]
    public string? StageName { get; set; }

    [BsonElement("carrier_id")]
    public string? CarrierId { get; set; }

    [BsonElement("station_id")]
    public string? StationId { get; set; }

    [BsonElement("location_id")]
    public string? LocationId { get; set; }

    [BsonElement("zone_id")]
    public string? ZoneId { get; set; }

    [BsonElement("operator")]
    public string? Operator { get; set; }

    [BsonElement("machine_id")]
    public string? MachineId { get; set; }

    /// <summary>Material genealogy: input batches consumed into this item / output batch.</summary>
    [BsonElement("input_batches")]
    public List<string> InputBatches { get; set; } = [];

    [BsonElement("input_item_codes")]
    public List<string> InputItemCodes { get; set; } = [];

    [BsonElement("parent_batch")]
    public string? ParentBatch { get; set; }

    [BsonElement("child_batches")]
    public List<string> ChildBatches { get; set; } = [];

    [BsonElement("quantity")]
    public double? Quantity { get; set; }

    [BsonElement("result")]
    public string? Result { get; set; }

    [BsonElement("event_time")]
    public DateTime EventTime { get; set; }

    [BsonElement("source")]
    public string Source { get; set; } = EventSources.Backend;

    [BsonElement("device_event_id")]
    public string? DeviceEventId { get; set; }

    [BsonElement("is_manual")]
    public bool IsManual { get; set; }

    [BsonElement("manual_reason")]
    public string? ManualReason { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}

public static class TraceDimensions
{
    public const string Location = "Location";
    public const string Process = "Process";
    public const string Material = "Material";
    public const string Quality = "Quality";
    public const string Link = "Link";
    public const string Split = "Split";
    public const string Merge = "Merge";
    public const string Output = "Output";
    public const string Correction = "Correction";

    public static readonly string[] All = [Location, Process, Material, Quality, Link, Split, Merge, Output, Correction];

    public static string? Normalize(string? value) =>
        All.FirstOrDefault(s => string.Equals(s, value?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// A normalized field-device event received from IoT &amp; Tracking or an integration (wip_device_events).
/// Idempotent on (source_system, source_event_id). Kept beside the business transaction it caused.
/// </summary>
[BsonIgnoreExtraElements]
public class WipDeviceEvent : BaseEntity
{
    [BsonElement("source_system")]
    public string SourceSystem { get; set; } = "Tracking";

    [BsonElement("source_event_id")]
    public string SourceEventId { get; set; } = null!;

    /// <summary>See <see cref="DeviceEventTypes"/>.</summary>
    [BsonElement("event_type")]
    public string EventType { get; set; } = null!;

    /// <summary>Ble, BleAoa, Rfid, Barcode, Plc, Scada, Sensor, Scale, TestEquipment, Mobile, Vision, Uwb, Gps.</summary>
    [BsonElement("technology")]
    public string? Technology { get; set; }

    [BsonElement("device_id")]
    public string? DeviceId { get; set; }

    /// <summary>The asset the device / tracker is mapped to (e.g. trolley TRL-0045), resolved by Tracking.</summary>
    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    /// <summary>Identifier read: barcode, EPC, serial, WIP item no.</summary>
    [BsonElement("identifier")]
    public string? Identifier { get; set; }

    [BsonElement("job_order_no")]
    public string? JobOrderNo { get; set; }

    [BsonElement("station_id")]
    public string? StationId { get; set; }

    [BsonElement("zone_id")]
    public string? ZoneId { get; set; }

    [BsonElement("location_id")]
    public string? LocationId { get; set; }

    [BsonElement("value")]
    public double? Value { get; set; }

    [BsonElement("unit")]
    public string? Unit { get; set; }

    [BsonElement("result")]
    public string? Result { get; set; }

    [BsonElement("event_time")]
    public DateTime EventTime { get; set; }

    [BsonElement("received_time")]
    public DateTime ReceivedTime { get; set; }

    /// <summary>Received, Processed, Ignored, Rejected, Failed.</summary>
    [BsonElement("processing_status")]
    public string ProcessingStatus { get; set; } = "Received";

    [BsonElement("processing_notes")]
    public List<string> ProcessingNotes { get; set; } = [];

    /// <summary>Business records this event produced (execution event ids, issue ids, link ids …).</summary>
    [BsonElement("produced_refs")]
    public List<string> ProducedRefs { get; set; } = [];

    [BsonElement("payload")]
    public BsonDocument? Payload { get; set; }
}

public static class DeviceEventTypes
{
    public const string ZoneEnter = "ZoneEnter";
    public const string ZoneExit = "ZoneExit";
    public const string RfidRead = "RfidRead";
    public const string BarcodeScan = "BarcodeScan";
    public const string MachineCycleComplete = "MachineCycleComplete";
    public const string MachineFault = "MachineFault";
    public const string MachineCount = "MachineCount";
    public const string TestPass = "TestPass";
    public const string TestFail = "TestFail";
    public const string SensorThreshold = "SensorThreshold";
    public const string WeightReading = "WeightReading";
    public const string OperatorConfirm = "OperatorConfirm";
    public const string ItemMissing = "ItemMissing";

    public static readonly string[] All =
        [ZoneEnter, ZoneExit, RfidRead, BarcodeScan, MachineCycleComplete, MachineFault, MachineCount, TestPass, TestFail, SensorThreshold, WeightReading, OperatorConfirm, ItemMissing];

    public static string? Normalize(string? value) =>
        All.FirstOrDefault(s => string.Equals(s, value?.Trim().Replace("_", "").Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Last known position of a carrier as WIP sees it (wip_carrier_states), updated from device events / Tracking.
/// Items on the carrier inherit this location while their link is active.
/// </summary>
[BsonIgnoreExtraElements]
public class WipCarrierState : BaseEntity
{
    [BsonElement("carrier_id")]
    public string CarrierId { get; set; } = null!;

    [BsonElement("tracker_id")]
    public string? TrackerId { get; set; }

    [BsonElement("station_id")]
    public string? StationId { get; set; }

    [BsonElement("zone_id")]
    public string? ZoneId { get; set; }

    [BsonElement("location_id")]
    public string? LocationId { get; set; }

    [BsonElement("location_name")]
    public string? LocationName { get; set; }

    [BsonElement("entered_at")]
    public DateTime? EnteredAt { get; set; }

    [BsonElement("last_seen_at")]
    public DateTime LastSeenAt { get; set; }

    [BsonElement("source")]
    public string? Source { get; set; }

    /// <summary>Trolley, Tray, Pallet, Bin ...</summary>
    [BsonElement("carrier_type")]
    public string? CarrierType { get; set; }

    /// <summary>BLE or RFID.</summary>
    [BsonElement("tracker_tech")]
    public string? TrackerTech { get; set; }

    [BsonElement("battery_percent")]
    public double? BatteryPercent { get; set; }
}

/// <summary>
/// Operational Locations &amp; Work Centers (work_centers): the operational hierarchy (plant → line → work center → station →
/// buffer) mapped onto the central physical hierarchy by location id and geofence / zone id. No buildings, floors or
/// zones are duplicated here.
/// </summary>
[BsonIgnoreExtraElements]
public class WorkCenter : BaseEntity
{
    [BsonElement("work_center_code")]
    public string WorkCenterCode { get; set; } = null!;

    [BsonElement("work_center_name")]
    public string WorkCenterName { get; set; } = null!;

    [BsonElement("plant")]
    public string? Plant { get; set; }

    [BsonElement("production_line")]
    public string? ProductionLine { get; set; }

    /// <summary>Administration – physical location id (site / building / floor / zone).</summary>
    [BsonElement("location_id")]
    public string? LocationId { get; set; }

    [BsonElement("site_id")]
    public string? SiteId { get; set; }

    [BsonElement("capacity")]
    public int? Capacity { get; set; }

    [BsonElement("max_wip")]
    public int? MaxWip { get; set; }

    [BsonElement("equipment_asset_ids")]
    public List<string> EquipmentAssetIds { get; set; } = [];

    /// <summary>Available hours per day for planning (2 × 8 h shifts = 16 when not set).</summary>
    /// <summary>Target cycle time per item through this work center (Live WIP KPI).</summary>
    [BsonElement("target_cycle_minutes")]
    public double? TargetCycleMinutes { get; set; }

    [BsonElement("capacity_hours_per_day")]
    public double? CapacityHoursPerDay { get; set; }

    [BsonElement("calendar_id")]
    public string? CalendarId { get; set; }

    [BsonElement("stations")]
    public List<WorkStation> Stations { get; set; } = [];

    [BsonElement("deleted_at")]
    public DateTime? DeletedAt { get; set; }
}

public class WorkStation
{
    /// <summary>Unique across work centers of a client; device events and stages refer to this.</summary>
    [BsonElement("station_code")]
    public string StationCode { get; set; } = null!;

    [BsonElement("station_name")]
    public string StationName { get; set; } = null!;

    /// <summary>Station, Buffer, Queue, Inspection, Packing.</summary>
    [BsonElement("station_type")]
    public string StationType { get; set; } = "Station";

    [BsonElement("location_id")]
    public string? LocationId { get; set; }

    /// <summary>Tracking – geofence / zone id that represents this station on the floor plan.</summary>
    [BsonElement("zone_id")]
    public string? ZoneId { get; set; }

    [BsonElement("capacity")]
    public int? Capacity { get; set; }

    [BsonElement("max_wip")]
    public int? MaxWip { get; set; }

    [BsonElement("max_dwell_minutes")]
    public int? MaxDwellMinutes { get; set; }

    [BsonElement("equipment_asset_ids")]
    public List<string> EquipmentAssetIds { get; set; } = [];

    [BsonElement("is_active")]
    public bool IsActive { get; set; } = true;
}
