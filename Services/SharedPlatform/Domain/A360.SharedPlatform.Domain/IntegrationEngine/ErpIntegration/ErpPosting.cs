using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IntegrationEngine.ErpIntegration;

/// <summary>
/// One document sent to the ERP: the platform record it came from (once per idempotency key, so sending twice posts once),
/// the request built from it, tries with growing waits, and the ERP's document number once posted. Status (BaseEntity):
/// <see cref="ErpPostingStatus"/>.
/// </summary>
public sealed class ErpPosting : BaseEntity
{
    [BsonElement("number")]
    public string Number { get; set; } = null!;

    [BsonElement("connector_id")]
    public string ConnectorId { get; set; } = null!;

    [BsonElement("connector_code")]
    public string ConnectorCode { get; set; } = null!;

    [BsonElement("document_type")]
    public string DocumentType { get; set; } = null!;

    /// <summary>Unique per connector; defaults to document type + source record.</summary>
    [BsonElement("idempotency_key")]
    public string IdempotencyKey { get; set; } = null!;

    [BsonElement("source_module")]
    public string? SourceModule { get; set; }

    [BsonElement("source_record_type")]
    public string? SourceRecordType { get; set; }

    [BsonElement("source_record_id")]
    public string? SourceRecordId { get; set; }

    /// <summary>The record's number or code, for people.</summary>
    [BsonElement("source_reference")]
    public string? SourceReference { get; set; }

    /// <summary>The platform record as sent (JSON).</summary>
    [BsonElement("payload_json")]
    public string PayloadJson { get; set; } = "{}";

    /// <summary>The last request sent to the ERP (JSON).</summary>
    [BsonElement("request_json")]
    public string? RequestJson { get; set; }

    [BsonElement("attempts")]
    public int Attempts { get; set; }

    [BsonElement("max_attempts")]
    public int MaxAttempts { get; set; } = 5;

    [BsonElement("next_attempt_at")]
    public DateTime? NextAttemptAt { get; set; }

    /// <summary>While Posting: until when the worker holding it owns it.</summary>
    [BsonElement("lease_until")]
    public DateTime? LeaseUntil { get; set; }

    [BsonElement("last_status_code")]
    public int? LastStatusCode { get; set; }

    [BsonElement("last_error")]
    public string? LastError { get; set; }

    [BsonElement("erp_document_number")]
    public string? ErpDocumentNumber { get; set; }

    [BsonElement("posted_at")]
    public DateTime? PostedAt { get; set; }

    [BsonElement("history")]
    public List<ErpPostingStep> History { get; set; } = [];
}

public sealed class ErpPostingStep
{
    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("status")]
    public string Status { get; set; } = null!;

    [BsonElement("by")]
    public string? By { get; set; }

    [BsonElement("message")]
    public string? Message { get; set; }
}

public static class ErpPostingStatus
{
    /// <summary>Waiting for its (next) try.</summary>
    public const string Pending = "Pending";

    /// <summary>Being sent now.</summary>
    public const string Posting = "Posting";

    public const string Posted = "Posted";

    /// <summary>Given up: out of tries, or refused by the ERP (4xx). Can be retried by hand.</summary>
    public const string Failed = "Failed";

    public const string Cancelled = "Cancelled";

    public static readonly string[] All = [Pending, Posting, Posted, Failed, Cancelled];
}
