using MongoDB.Bson.Serialization.Attributes;

namespace A360.AuditCompliance.Domain.ComplianceManagement;

/// <summary>A body whose rules the company has to follow, with what it asks for. Status is Active or Inactive.</summary>
[BsonIgnoreExtraElements]
public sealed class RegulatoryAuthority : ComplianceRecord
{
    [BsonElement("name")] public string Name { get; set; } = string.Empty;
    [BsonElement("country")] public string? Country { get; set; }
    [BsonElement("category")] public string Category { get; set; } = string.Empty;
    [BsonElement("website")] public string? Website { get; set; }
    [BsonElement("description")] public string? Description { get; set; }
    [BsonElement("scope")] public List<string> Scope { get; set; } = [];
    [BsonElement("contacts")] public List<AuthorityContact> Contacts { get; set; } = [];
    [BsonElement("regulations")] public List<AuthorityRegulation> Regulations { get; set; } = [];
    [BsonElement("obligations")] public List<Obligation> Obligations { get; set; } = [];

    /// <summary>The highest obligation number given out; a number isn't used again.</summary>
    [BsonElement("last_obligation")] public int LastObligation { get; set; }

    public override string Title => Name;
}

[BsonIgnoreExtraElements]
public sealed class AuthorityContact
{
    [BsonElement("id")] public string Id { get; set; } = string.Empty;
    [BsonElement("dept")] public string Dept { get; set; } = string.Empty;
    [BsonElement("email")] public string Email { get; set; } = string.Empty;
    [BsonElement("phone")] public string? Phone { get; set; }
}

[BsonIgnoreExtraElements]
public sealed class AuthorityRegulation
{
    [BsonElement("id")] public string Id { get; set; } = string.Empty;
    [BsonElement("name")] public string Name { get; set; } = string.Empty;
    [BsonElement("ref")] public string Ref { get; set; } = string.Empty;
    [BsonElement("frequency")] public string Frequency { get; set; } = string.Empty;
}

[BsonIgnoreExtraElements]
public sealed class Obligation
{
    [BsonElement("number")] public int Number { get; set; }
    [BsonElement("title")] public string Title { get; set; } = string.Empty;
    [BsonElement("regulation_id")] public string RegulationId { get; set; } = string.Empty;
    [BsonElement("frequency")] public string Frequency { get; set; } = string.Empty;
    [BsonElement("owner")] public string? Owner { get; set; }

    /// <summary>Null for one that is only due when something changes.</summary>
    [BsonElement("next_due")] public DateTime? NextDue { get; set; }

    /// <summary>What was due before it was last marked compliant; reopening brings it back.</summary>
    [BsonElement("previous_due")] public DateTime? PreviousDue { get; set; }
    [BsonElement("last_done")] public DateTime? LastDone { get; set; }

    /// <summary>Asked for now, whatever its date says.</summary>
    [BsonElement("reopened")] public bool Reopened { get; set; }
    [BsonElement("reminded")] public string? Reminded { get; set; }
}
