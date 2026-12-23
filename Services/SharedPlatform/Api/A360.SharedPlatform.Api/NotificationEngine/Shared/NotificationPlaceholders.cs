namespace A360.SharedPlatform.Api.NotificationEngine.Shared;

/// <param name="From">The event values it is read from, first one that is filled.</param>
public sealed record NotificationPlaceholder(string Token, string Label, string Description, string Sample, string Module, string[] From);

/// <summary>The Placeholders tab: names people write in templates ({{WO_No}}), and the event values that fill them.</summary>
public static class NotificationPlaceholders
{
    public static readonly NotificationPlaceholder[] All =
    [
        new("WO_No", "Work Order No", "Number of the work order", "WO-1042", "Maintenance", ["workOrderNo", "workOrderNumber", "reference"]),
        new("Asset_Name", "Asset Name", "Name of the asset", "Centrifugal Pump P-101", "Asset", ["assetName", "assetCode", "assetId"]),
        new("Priority", "Priority", "Priority of the record", "High", "General", ["priority", "severity"]),
        new("Due_Date", "Due Date", "When the work is due", "30 Nov 2026", "General", ["dueDate", "dueAt"]),
        new("Assignee_Name", "Assignee Name", "Person the work is assigned to", "Alex Morgan", "General", ["assigneeName", "assignee", "assignedTo"]),
        new("Requestor_Name", "Requestor Name", "Person who raised the request", "Sam Taylor", "General", ["requestorName", "requesterName", "requestor", "requester", "requestedBy", "raisedBy"]),
        new("INSP_No", "Inspection No", "Number of the inspection", "INSP-2031", "Inspection", ["inspectionNo", "inspectionNumber", "reference"]),
        new("Request_Type", "Request Type", "Kind of request awaiting approval", "Purchase Request", "Workflow", ["requestType", "workflowName", "recordType"]),
        new("Request_No", "Request No", "Number of the request", "REQ-0088", "Workflow", ["requestNo", "requestNumber", "instanceNumber", "reference"]),
        new("Outcome", "Outcome", "Decision on the request", "Approved", "Workflow", ["outcome", "decision", "result"]),
        new("Service", "Service", "Service the SLA covers", "Corrective Maintenance", "Operations", ["service", "slaName"]),
        new("Item_Name", "Item Name", "Name of the inventory item", "Oil Filter 90 mm", "Inventory", ["itemName", "itemCode"]),
        new("Qty", "Quantity", "Current stock", "4", "Inventory", ["qty", "quantity", "currentQty"]),
        new("Task_No", "Task No", "Number of the task", "TSK-311", "Operations", ["taskNo", "taskNumber", "reference"]),
        new("Expiry_Date", "Expiry Date", "When a warranty, contract or permit ends", "31 Dec 2026", "Asset", ["expiryDate", "expiresAt", "validUntil"]),
        new("title", "Title", "Title of the event", "Work order created", "General", []),
        new("message", "Message", "Text of the event", "A work order was created for Pump P-101", "General", []),
        new("reference", "Reference", "Number of the record the event is about", "WO-1042", "General", []),
        new("severity", "Severity", "Severity of the event", "Medium", "General", []),
        new("sourceModule", "Module", "Module that sent the event", "Maintenance", "General", []),
        new("link", "Link", "Link to the record", "https://asset360.example.com/work-orders/1042", "General", []),
        new("occurredAt", "Occurred At", "When it happened", "2026-11-27 10:24 UTC", "General", []),
        new("recipient.name", "Recipient Name", "Person who gets the email or SMS", "Alex Morgan", "General", [])
    ];

    /// <summary>Adds the readable names to an event's values, without replacing values of the same name.</summary>
    public static Dictionary<string, string> WithNames(Dictionary<string, string> values)
    {
        foreach (var placeholder in All.Where(p => p.From.Length > 0 && !values.ContainsKey(p.Token)))
        {
            if (placeholder.From.Select(f => values.GetValueOrDefault(f)).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) is { } value) values[placeholder.Token] = value;
        }

        return values;
    }

    /// <summary>Sample values for a test message.</summary>
    public static Dictionary<string, string> Samples() => All.ToDictionary(p => p.Token, p => p.Sample, StringComparer.OrdinalIgnoreCase);
}
