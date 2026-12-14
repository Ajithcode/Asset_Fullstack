using A360.Security;
namespace A360.SharedPlatform.Api.SignatureEngine.Shared;

/// <summary>
/// The subject a caller names: a document (its current version is signed), or a record with optionally its content
/// (or the content's SHA-256) so the signature is tied to exactly what was shown.
/// </summary>
public sealed record SubjectInput(
    string? DocumentId = null,
    string? Module = null,
    string? RecordType = null,
    string? RecordId = null,
    string? Reference = null,
    string? Title = null,
    string? Content = null,
    string? ContentHash = null);

/// <summary>How the subject stands now compared with when it was signed.</summary>
public sealed record SubjectCheck(string State, string Note)
{
    public const string Current = "Current";
    public const string OlderVersion = "OlderVersion";
    public const string Changed = "Changed";
    public const string Deleted = "Deleted";
    public const string NotChecked = "NotChecked";

    public bool Matches => State is Current or OlderVersion or NotChecked;
}

/// <summary>Turns what callers name into signature subjects (with access checks), and checks subjects against what exists now.</summary>
public sealed class SignatureSubjects(DocumentRecords documents, DocumentVersionRepository versions)
{
    public const int MaxContentLength = 200_000;

    /// <summary>The subject; a document needs the caller's View access to it (signers see what they sign).</summary>
    public async Task<SignatureSubject> ResolveAsync(SubjectInput input, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (SignatureText.Clean(input.DocumentId, 100) is { } documentId)
        {
            var (document, _) = await documents.GetAsync(documentId, caller, DocumentAccessLevels.View, cancellationToken);
            return ForDocument(document);
        }

        var module = SignatureText.Clean(input.Module, 200);
        var recordType = SignatureText.Clean(input.RecordType, 200);
        var recordId = SignatureText.Clean(input.RecordId, 200);
        if (module is null || module.Length > 80 || recordType is null || recordType.Length > 80 || recordId is null || recordId.Length > 100)
        {
            throw PlatformException.Invalid("Name what is signed: documentId, or module, recordType and recordId");
        }

        string hash;
        bool bound;
        if (input.Content is { Length: > 0 } content)
        {
            if (content.Length > MaxContentLength) throw PlatformException.Invalid($"The record content is at most {MaxContentLength} characters; send its SHA-256 instead");
            (hash, bound) = (SignatureText.Sha256(content), true);
        }
        else if (SignatureText.Clean(input.ContentHash, 100) is { } given)
        {
            if (given.Length != 64 || !given.All(Uri.IsHexDigit)) throw PlatformException.Invalid("contentHash is a SHA-256 in hex (64 characters)");
            (hash, bound) = (given.ToLowerInvariant(), true);
        }
        else
        {
            (hash, bound) = (SignatureText.Sha256($"{module.ToLowerInvariant()}|{recordType.ToLowerInvariant()}|{recordId}"), false);
        }

        return new SignatureSubject
        {
            Kind = SignatureSubjectKinds.Record, Module = module, RecordType = recordType, RecordId = recordId, Reference = SignatureText.Clean(input.Reference, 80),
            Title = SignatureText.Clean(input.Title, 200), ContentHash = hash, ContentBound = bound,
            Key = $"rec:{module.ToLowerInvariant()}|{recordType.ToLowerInvariant()}|{recordId}"
        };
    }

    public static SignatureSubject ForDocument(PlatformDocument document) => new()
    {
        Kind = SignatureSubjectKinds.Document, DocumentId = document.Id, DocumentCode = document.Code, DocumentVersion = document.CurrentVersion,
        Reference = document.Code, Title = document.Title, ContentHash = document.Sha256, ContentBound = true, Key = $"doc:{document.Id}:v{document.CurrentVersion}"
    };

    /// <summary>The query for a subject's signatures, stamps and requests (a document: every version).</summary>
    public static SubjectQuery Query(SignatureSubject subject) =>
        subject.Kind == SignatureSubjectKinds.Document
            ? new SubjectQuery(DocumentId: subject.DocumentId)
            : new SubjectQuery(Module: subject.Module, RecordType: subject.RecordType, RecordId: subject.RecordId);

    /// <summary>Is the signed content still there? Documents are checked against their versions; records can't be (modules own them).</summary>
    public async Task<SubjectCheck> CheckAsync(SignatureSubject subject, CancellationToken cancellationToken)
    {
        if (subject.Kind != SignatureSubjectKinds.Document)
        {
            return new SubjectCheck(SubjectCheck.NotChecked,
                subject.ContentBound ? "Record content can't be read here; compare its SHA-256 with ContentHash" : "Signed without the record's content");
        }

        var document = await documents.Documents.GetByIdAsync(subject.DocumentId!, cancellationToken);
        if (document is null || document.IsDeleted)
        {
            return new SubjectCheck(SubjectCheck.Deleted, $"{subject.DocumentCode} has been deleted");
        }

        var version = await versions.GetAsync(document.Id, subject.DocumentVersion ?? 0, cancellationToken);
        if (version is null || version.Sha256 != subject.ContentHash)
        {
            return new SubjectCheck(SubjectCheck.Changed, $"Version {subject.DocumentVersion} of {document.Code} isn't the content that was signed");
        }

        return document.CurrentVersion == subject.DocumentVersion
            ? new SubjectCheck(SubjectCheck.Current, $"Signed the current version ({document.CurrentVersion}) of {document.Code}")
            : new SubjectCheck(SubjectCheck.OlderVersion, $"Signed version {subject.DocumentVersion}; {document.Code} is now at version {document.CurrentVersion}");
    }

    /// <summary>May the caller see what was signed / stamped on this subject? Documents: View access; records: module view permission or their own.</summary>
    public async Task<bool> CanSeeAsync(SignatureSubject subject, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (subject.Kind == SignatureSubjectKinds.Document)
        {
            var document = await documents.Documents.GetVisibleAsync(subject.DocumentId!, caller.ClientId, cancellationToken);
            return document is not null && DocumentAccessPolicy.LevelOf(document, caller) != DocumentAccessLevels.None;
        }

        return caller.Allows(A360Actions.View);
    }
}
