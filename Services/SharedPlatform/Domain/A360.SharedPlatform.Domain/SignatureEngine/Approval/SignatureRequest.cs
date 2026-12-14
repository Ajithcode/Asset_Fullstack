using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.SignatureEngine.Approval;

/// <summary>
/// A request for signatures on a subject (sign-off / approval). Signers sign in order: everyone with the lowest open
/// order signs (in any order among them) before the next order is asked. A role signer is signed by any member. One
/// decline ends the request. When all have signed it completes, and the completion stamp (if any) is put on the subject.
/// Status (BaseEntity) Pending, InProgress, Completed, Declined, Cancelled.
/// </summary>
public sealed class SignatureRequest : BaseEntity
{
    [BsonElement("number")]
    public string Number { get; set; } = null!;

    [BsonElement("title")]
    public string Title { get; set; } = null!;

    [BsonElement("message")]
    public string? Message { get; set; }

    [BsonElement("subject")]
    public SignatureSubject Subject { get; set; } = null!;

    [BsonElement("signers")]
    public List<RequestSigner> Signers { get; set; } = [];

    [BsonElement("due_at")]
    public DateTime? DueAt { get; set; }

    [BsonElement("completion_stamp_code")]
    public string? CompletionStampCode { get; set; }

    [BsonElement("completion_impression_id")]
    public string? CompletionImpressionId { get; set; }

    [BsonElement("requested_by")]
    public string RequestedBy { get; set; } = null!;

    [BsonElement("requested_by_keys")]
    public List<string> RequestedByKeys { get; set; } = [];

    [BsonElement("requested_at")]
    public DateTime RequestedAt { get; set; }

    /// <summary>Keys of the signers whose turn it is, for "waiting for me".</summary>
    [BsonElement("pending_keys")]
    public List<string> PendingKeys { get; set; } = [];

    [BsonElement("closed_at")]
    public DateTime? ClosedAt { get; set; }

    [BsonElement("link")]
    public string? Link { get; set; }

    [BsonElement("history")]
    public List<RequestEvent> History { get; set; } = [];

    [BsonElement("revision")]
    public long Revision { get; set; } = 1;
}

public sealed class RequestSigner
{
    [BsonElement("key")]
    public string Key { get; set; } = null!;

    [BsonElement("order")]
    public int Order { get; set; }

    /// <summary>User or Role.</summary>
    [BsonElement("type")]
    public string Type { get; set; } = null!;

    [BsonElement("principal")]
    public string Principal { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("keys")]
    public List<string> Keys { get; set; } = [];

    [BsonElement("meaning")]
    public string Meaning { get; set; } = SignatureMeanings.Approved;

    /// <summary>Waiting (not their turn), Pending (their turn), Signed, Declined, Skipped.</summary>
    [BsonElement("status")]
    public string Status { get; set; } = RequestSignerStatus.Waiting;

    [BsonElement("signature_id")]
    public string? SignatureId { get; set; }

    [BsonElement("acted_by")]
    public string? ActedBy { get; set; }

    [BsonElement("acted_at")]
    public DateTime? ActedAt { get; set; }

    [BsonElement("reason")]
    public string? Reason { get; set; }
}

public sealed class RequestEvent
{
    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("by")]
    public string By { get; set; } = null!;

    [BsonElement("action")]
    public string Action { get; set; } = null!;

    [BsonElement("remark")]
    public string? Remark { get; set; }
}

public static class SignatureRequestStatus
{
    public const string Pending = "Pending";
    public const string InProgress = "InProgress";
    public const string Completed = "Completed";
    public const string Declined = "Declined";
    public const string Cancelled = "Cancelled";

    public static readonly string[] All = [Pending, InProgress, Completed, Declined, Cancelled];
    public static readonly string[] Open = [Pending, InProgress];
}

public static class RequestSignerStatus
{
    public const string Waiting = "Waiting";
    public const string Pending = "Pending";
    public const string Signed = "Signed";
    public const string Declined = "Declined";
    public const string Skipped = "Skipped";
}

public static class SignerTypes
{
    public const string User = "User";
    public const string Role = "Role";

    public static readonly string[] All = [User, Role];
}
