using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IntegrationEngine.ErpIntegration;

/// <summary>
/// The link to one ERP (SAP S/4HANA, Oracle, Dynamics 365, …): which system it is, its company code and currency, and for
/// each kind of document the platform posts (asset capitalisation, retirement, maintenance cost, …) the API operation it
/// goes to, how the platform's fields map to the ERP's, and where the ERP's document number is in the answer. Status
/// (BaseEntity): Active or Inactive (<see cref="ErpConnectorStatus"/>).
/// </summary>
public sealed class ErpConnector : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("system_id")]
    public string SystemId { get; set; } = null!;

    [BsonElement("system_code")]
    public string SystemCode { get; set; } = null!;

    /// <summary>See <see cref="ErpTypes"/>.</summary>
    [BsonElement("erp_type")]
    public string ErpType { get; set; } = ErpTypes.Generic;

    /// <summary>How the ERP is reached, see <see cref="ErpConnectionTypes"/>.</summary>
    [BsonElement("connection_type")]
    public string ConnectionType { get; set; } = ErpConnectionTypes.Rest;

    /// <summary>File drops and databases (<see cref="ErpConnectionTypes.PushOnly"/>): where they are, for reference; the engine doesn't open them.</summary>
    [BsonElement("external_address")]
    public string? ExternalAddress { get; set; }

    [BsonElement("company_code")]
    public string? CompanyCode { get; set; }

    [BsonElement("currency")]
    public string? Currency { get; set; }

    [BsonElement("documents")]
    public List<ErpDocumentMapping> Documents { get; set; } = [];

    /// <summary>Tries before a posting is given up (Failed).</summary>
    [BsonElement("max_attempts")]
    public int MaxAttempts { get; set; } = 5;
}

/// <summary>How one kind of document is posted.</summary>
public sealed class ErpDocumentMapping
{
    /// <summary>See <see cref="ErpDocumentTypes"/> (others allowed: letters, digits, '-', '_').</summary>
    [BsonElement("document_type")]
    public string DocumentType { get; set; } = null!;

    [BsonElement("endpoint_code")]
    public string EndpointCode { get; set; } = null!;

    /// <summary>Platform record → ERP request. The connector's company code and currency can be mapped too: connector.companyCode, connector.currency.</summary>
    [BsonElement("fields")]
    public List<IntegrationFieldMapping> Fields { get; set; } = [];

    /// <summary>Where the ERP's document number is in its answer, e.g. d.AssetNumber.</summary>
    [BsonElement("result_number_path")]
    public string? ResultNumberPath { get; set; }

    [BsonElement("active")]
    public bool Active { get; set; } = true;
}

public static class ErpConnectorStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}

public static class ErpTypes
{
    public const string SapS4Hana = "SAP S/4HANA";
    public const string SapEcc = "SAP ECC";
    public const string Oracle = "Oracle ERP Cloud";
    public const string Dynamics365 = "Microsoft Dynamics 365";
    public const string Odoo = "Odoo";
    public const string Generic = "Generic";

    public static readonly string[] All = [SapS4Hana, SapEcc, Oracle, Dynamics365, Odoo, Generic];
}

public static class ErpConnectionTypes
{
    public const string OData = "REST API (OData)";
    public const string Rest = "REST API";

    /// <summary>Recorded as said; postings still send JSON, so a SOAP ERP needs a JSON gateway in front of it.</summary>
    public const string Soap = "Web Service (SOAP)";

    public const string Sftp = "SFTP (Flat File)";
    public const string Database = "Database (JDBC)";

    public static readonly string[] All = [OData, Rest, Soap, Sftp, Database];

    /// <summary>The engine calls web addresses only: files and databases are read by an agent on their side, which pushes the records in with an API key.</summary>
    public static bool PushOnly(string? type) => type is Sftp or Database;
}

/// <summary>ERP vendors on the Add ERP form and the ERP type each usually means.</summary>
public static class ErpVendors
{
    public const string Sap = "SAP";
    public const string Oracle = "Oracle";
    public const string Microsoft = "Microsoft Dynamics";
    public const string Odoo = "Odoo";
    public const string Infor = "Infor";
    public const string Other = "Other";

    public static readonly string[] All = [Sap, Oracle, Microsoft, Odoo, Infor, Other];

    /// <summary>The ERP type for a vendor and system name ("SAP ECC (Legacy)" is SAP ECC, other SAP is S/4HANA).</summary>
    public static string TypeOf(string vendor, string? systemName) => vendor switch
    {
        Sap => systemName?.Contains("ECC", StringComparison.OrdinalIgnoreCase) == true ? ErpTypes.SapEcc : ErpTypes.SapS4Hana,
        Oracle => ErpTypes.Oracle,
        Microsoft => ErpTypes.Dynamics365,
        Odoo => ErpTypes.Odoo,
        _ => ErpTypes.Generic
    };

    /// <summary>The vendor an ERP type belongs to.</summary>
    public static string OfType(string? erpType) => erpType switch
    {
        ErpTypes.SapS4Hana or ErpTypes.SapEcc => Sap,
        ErpTypes.Oracle => Oracle,
        ErpTypes.Dynamics365 => Microsoft,
        ErpTypes.Odoo => Odoo,
        _ => Other
    };
}

public static class ErpDocumentTypes
{
    public const string AssetCapitalization = "AssetCapitalization";
    public const string AssetTransfer = "AssetTransfer";
    public const string AssetRetirement = "AssetRetirement";
    public const string Depreciation = "Depreciation";
    public const string MaintenanceCost = "MaintenanceCost";
    public const string WorkOrderSettlement = "WorkOrderSettlement";
    public const string PurchaseRequisition = "PurchaseRequisition";
    public const string GoodsIssue = "GoodsIssue";
    public const string VendorInvoice = "VendorInvoice";

    public static readonly string[] Standard =
        [AssetCapitalization, AssetTransfer, AssetRetirement, Depreciation, MaintenanceCost, WorkOrderSettlement, PurchaseRequisition, GoodsIssue, VendorInvoice];
}
