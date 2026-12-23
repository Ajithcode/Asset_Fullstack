using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.SignatureEngine.Workflows;

/// <summary>
/// Digital Signature › Signing Workflows ("Contract Approval &amp; e-Sign"): the parts that sign, in order, for signing
/// requests or approval requests, with the stamp put on at completion and the default time allowed. A step either names
/// its signer (a user or a role) or is filled in on the request. Shared workflows (no client) are seeded at start-up.
/// Status (BaseEntity) Active / Inactive.
/// </summary>
public sealed class SigningWorkflow : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>Signing or Approval (SignatureRequestKinds).</summary>
    [BsonElement("kind")]
    public string Kind { get; set; } = null!;

    /// <summary>Modules it is offered for; empty: all.</summary>
    [BsonElement("modules")]
    public List<string> Modules { get; set; } = [];

    [BsonElement("steps")]
    public List<SigningWorkflowStep> Steps { get; set; } = [];

    /// <summary>Sequential (one step after another; also when empty) or Parallel (everyone is asked at once).</summary>
    [BsonElement("mode")]
    public string? Mode { get; set; }

    [BsonElement("completion_stamp_code")]
    public string? CompletionStampCode { get; set; }

    [BsonElement("due_days")]
    public int? DueDays { get; set; }

    [BsonElement("seed_key")]
    public string? SeedKey { get; set; }
}

public sealed class SigningWorkflowStep
{
    [BsonElement("order")]
    public int Order { get; set; }

    /// <summary>The part ("Service Provider", "Client Approver").</summary>
    [BsonElement("label")]
    public string Label { get; set; } = null!;

    /// <summary>User or Role when the step names its signer; null when the request fills it in.</summary>
    [BsonElement("signer_type")]
    public string? SignerType { get; set; }

    [BsonElement("principal")]
    public string? Principal { get; set; }

    [BsonElement("meaning")]
    public string Meaning { get; set; } = "Approved";
}

/// <summary>
/// Digital Signature › Signature Templates: a signing request made ready to reuse — module, workflow, title, message,
/// document and signers. Using one makes a draft request. Status (BaseEntity) Active / Inactive.
/// </summary>
public sealed class SignatureTemplate : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("module")]
    public string? Module { get; set; }

    [BsonElement("workflow_id")]
    public string? WorkflowId { get; set; }

    [BsonElement("title")]
    public string? Title { get; set; }

    [BsonElement("message")]
    public string? Message { get; set; }

    [BsonElement("document_id")]
    public string? DocumentId { get; set; }

    [BsonElement("document_name")]
    public string? DocumentName { get; set; }

    [BsonElement("signers")]
    public List<TemplateSigner> Signers { get; set; } = [];

    /// <summary>What kind of document it is ("Contract", "Permit").</summary>
    [BsonElement("document_type")]
    public string? DocumentType { get; set; }

    /// <summary>Places to fill in or sign in the document.</summary>
    [BsonElement("fields")]
    public int? Fields { get; set; }

    [BsonElement("use_count")]
    public int UseCount { get; set; }
}

public sealed class TemplateSigner
{
    [BsonElement("order")]
    public int Order { get; set; }

    [BsonElement("name")]
    public string? Name { get; set; }

    [BsonElement("email")]
    public string? Email { get; set; }

    /// <summary>User or Role.</summary>
    [BsonElement("type")]
    public string Type { get; set; } = "User";

    [BsonElement("principal")]
    public string? Principal { get; set; }

    [BsonElement("role_label")]
    public string? RoleLabel { get; set; }
}

public static class SigningModes
{
    public const string Sequential = "Sequential";
    public const string Parallel = "Parallel";

    public static readonly string[] All = [Sequential, Parallel];
}

public static class SigningWorkflowStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}
