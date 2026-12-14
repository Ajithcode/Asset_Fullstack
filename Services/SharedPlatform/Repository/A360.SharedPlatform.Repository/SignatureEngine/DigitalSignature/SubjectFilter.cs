using A360.SharedPlatform.Repository.Common;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.SignatureEngine.DigitalSignature;

/// <summary>Which subject to look for: a document (any version, or one) or a module record.</summary>
public sealed record SubjectQuery(string? DocumentId = null, int? DocumentVersion = null, string? Module = null, string? RecordType = null, string? RecordId = null)
{
    public bool IsEmpty => DocumentId is null && (Module is null || RecordType is null);

    /// <summary>Filter on a <see cref="SignatureSubject"/> field of <typeparamref name="T"/> named "subject".</summary>
    public FilterDefinition<T> Filter<T>()
    {
        var f = Builders<T>.Filter;
        if (DocumentId is not null)
        {
            var filter = f.Eq("subject.document_id", DocumentId);
            return DocumentVersion is { } version ? filter & f.Eq("subject.document_version", version) : filter;
        }

        var record = f.Eq("subject.kind", SignatureSubjectKinds.Record) & f.Regex("subject.module", MongoText.Exactly(Module!))
                     & f.Regex("subject.record_type", MongoText.Exactly(RecordType!));
        return RecordId is null ? record : record & f.Eq("subject.record_id", RecordId);
    }
}
