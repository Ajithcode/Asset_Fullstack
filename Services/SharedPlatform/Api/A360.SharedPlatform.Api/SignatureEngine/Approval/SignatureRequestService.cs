using A360.Repository.Transactions;
using A360.Security;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.SignatureEngine.Approval;

public sealed record SignerInput(string? Type, string? Principal, int? Order, string? Meaning);

public sealed record CreateSignatureRequestCommand(
    string? Title, string? Message, SubjectInput Subject, List<SignerInput>? Signers, DateTime? DueAt, string? CompletionStampCode, string? Link);

public sealed record CreatedSignatureRequest(SignatureRequest Request, IReadOnlyList<string> Warnings);

/// <summary>
/// Approval: requests for signatures in order (sign-off / approval), signing and declining them, cancelling and
/// reminding, with in-app notices to whoever's turn it is and to the requester at the end. Being asked to sign a
/// document lets a signer read the version they are asked to sign (<see cref="OpenDocumentAsync"/>), even without
/// access to the document otherwise: the requester, who has access, chose them.
/// </summary>
public sealed class SignatureRequestService(
    IMongoClient client,
    SignatureRequestRepository requests,
    SignatureService signing,
    StampService stamps,
    StampDesignRepository stampDesigns,
    SignatureSubjects subjects,
    DocumentRecords documents,
    DocumentVersionRepository versions,
    DocumentFileStore files,
    SignatureNumbers numbers,
    SignatureNotifier notifier,
    PlatformUsers users)
{
    public const int MaxSigners = 20;

    public async Task<CreatedSignatureRequest> CreateAsync(CreateSignatureRequestCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (!caller.Allows(A360Actions.Create))
        {
            throw PlatformException.Forbidden($"Your role doesn't allow you to ask for signatures in {PlatformAccess.PermissionModule}");
        }

        var subject = await subjects.ResolveAsync(command.Subject, caller, cancellationToken);
        var title = SignatureText.Clean(command.Title, 300) ?? $"Sign {subject.Reference ?? subject.Title ?? subject.RecordId}";
        if (title.Length > 150) throw PlatformException.Invalid("The title is at most 150 characters");
        var message = SignatureText.Clean(command.Message, 3000);
        if (message is { Length: > 1000 }) throw PlatformException.Invalid("The message is at most 1000 characters");
        if (command.DueAt is { } due && due <= DateTime.UtcNow) throw PlatformException.Invalid("The due time is in the future");
        if (command.Signers is not { Count: > 0 } inputs || inputs.Count > MaxSigners) throw PlatformException.Invalid($"Name 1 to {MaxSigners} signers");

        var signers = new List<RequestSigner>();
        var position = 0;
        foreach (var input in inputs)
        {
            position++;
            var type = SignerTypes.All.FirstOrDefault(t => t.Equals(SignatureText.Clean(input.Type) ?? SignerTypes.User, StringComparison.OrdinalIgnoreCase))
                       ?? throw PlatformException.Invalid($"Signer {position}: type is User or Role");
            var principal = SignatureText.Clean(input.Principal, 200) ?? throw PlatformException.Invalid($"Signer {position}: name the user or role");
            var meaning = SignatureText.Meaning(input.Meaning) ?? throw PlatformException.Invalid($"Signer {position}: meaning is one of {string.Join(", ", SignatureMeanings.All)}");
            var order = input.Order ?? position;
            if (order is < 1 or > MaxSigners) throw PlatformException.Invalid($"Signer {position}: order is 1 to {MaxSigners}");
            var signer = new RequestSigner { Key = $"s{position}", Order = order, Type = type, Principal = principal, Meaning = meaning };
            if (type == SignerTypes.Role)
            {
                signer.Name = principal;
                signer.Keys = ["role:" + principal.ToLowerInvariant()];
            }
            else
            {
                var user = await users.FindAsync(principal, cancellationToken) ?? throw PlatformException.Invalid($"Signer {position}: no active user {principal}");
                signer.Name = user.Name ?? user.UserName ?? principal;
                signer.Keys = DocumentAccessPolicy.UserKeys([user.Key, user.UserId, user.UserName, user.Email]);
            }

            if (signers.Any(s => s.Type == signer.Type && s.Keys.Intersect(signer.Keys).Any()))
            {
                throw PlatformException.Invalid($"{signer.Name} is listed twice");
            }

            signers.Add(signer);
        }

        string? stampCode = null;
        if (SignatureText.Clean(command.CompletionStampCode, 100) is { } code)
        {
            var stamp = await stampDesigns.GetByCodeAsync(code, caller.ClientId, cancellationToken) ?? throw PlatformException.Invalid($"No stamp {code}");
            if (!StampService.CanApply(stamp, caller)) throw PlatformException.Forbidden($"You can't use stamp {stamp.Code}, so it can't be put on at completion");
            stampCode = stamp.Code;
        }

        var warnings = new List<string>();
        if (!subject.ContentBound)
        {
            warnings.Add("No record content was given, so signatures are tied to the record's identity only, not to what it says");
        }

        var now = DateTime.UtcNow;
        var request = new SignatureRequest
        {
            Number = await numbers.RequestAsync(caller.ClientId, cancellationToken), Title = title, Message = message, Subject = subject, Signers = signers,
            DueAt = command.DueAt, CompletionStampCode = stampCode, RequestedBy = caller.Actor.Name, RequestedByKeys = DocumentAccessPolicy.UserKeys(caller.Actor.Keys),
            RequestedAt = now, Link = SignatureText.Clean(command.Link, 300), Status = SignatureRequestStatus.Pending,
            ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name,
            History = [new RequestEvent { At = now, By = caller.Actor.Name, Action = "Requested", Remark = $"{signers.Count} signer(s)" }]
        };
        var first = Advance(request);
        await MongoTransactions.RunAsync(client, async token =>
        {
            await requests.CreateAsync(request, token);
            await notifier.AskAsync(request, first, $"{request.Id}:ask:1", token);
        }, cancellationToken);
        return new CreatedSignatureRequest(request, warnings);
    }

    public async Task<SignatureRequest> SignAsync(string id, string? reason, SigningContext where, PlatformCaller caller, CancellationToken cancellationToken) =>
        await ActAsync(id, caller, "Signed", async (request, token) =>
        {
            var signer = Turn(request, caller);
            if (request.Subject.Kind == SignatureSubjectKinds.Document)
            {
                var document = await documents.Documents.GetVisibleAsync(request.Subject.DocumentId!, request.ClientId, token)
                               ?? throw PlatformException.Conflict($"{request.Subject.DocumentCode} has been deleted; the request can't be signed");
                if (document.CurrentVersion != request.Subject.DocumentVersion || document.Sha256 != request.Subject.ContentHash)
                {
                    throw PlatformException.Conflict($"{document.Code} changed since the request (now version {document.CurrentVersion}); ask the requester to start a new request");
                }
            }

            var signature = await signing.SignResolvedAsync(request.Subject, signer.Meaning, reason, where, request, caller, token);
            signer.Status = RequestSignerStatus.Signed;
            signer.SignatureId = signature.Id;
            signer.ActedBy = caller.Actor.Name;
            signer.ActedAt = signature.SignedAt;
            signer.Reason = signature.Reason;
            request.Status = SignatureRequestStatus.InProgress;
            Log(request, caller, "Signed", $"{signer.Name} ({signer.Meaning}) {signature.Number}");
            var next = Advance(request);
            if (request.Signers.All(s => s.Status == RequestSignerStatus.Signed))
            {
                request.Status = SignatureRequestStatus.Completed;
                request.ClosedAt = DateTime.UtcNow;
                if (request.CompletionStampCode is { } code && await stampDesigns.GetByCodeAsync(code, request.ClientId, token) is { Status: StampDesignStatus.Active } stamp)
                {
                    var impression = await stamps.ImprintAsync(stamp, request.Subject, null, null, null, $"On completion of {request.Number}",
                        $"{request.RequestedBy} (on completion of {request.Number})", request.RequestedByKeys, request.Id, request.ClientId, request.TenantId, token);
                    request.CompletionImpressionId = impression.Id;
                    Log(request, caller, "Stamped", $"{stamp.Code} {impression.Number}");
                }

                Log(request, caller, "Completed", null);
                await notifier.OutcomeAsync(request, token);
            }
            else if (next.Count > 0)
            {
                await notifier.AskAsync(request, next, $"{request.Id}:ask:{next.Min(s => s.Order)}", token);
            }
        }, cancellationToken);

    public Task<SignatureRequest> DeclineAsync(string id, string? reason, PlatformCaller caller, CancellationToken cancellationToken) =>
        ActAsync(id, caller, "Declined", async (request, token) =>
        {
            var why = SignatureText.Clean(reason, 1000);
            if (why is null || why.Length > 500) throw PlatformException.Invalid("Give the reason for declining (at most 500 characters)");
            var signer = Turn(request, caller);
            signer.Status = RequestSignerStatus.Declined;
            signer.ActedBy = caller.Actor.Name;
            signer.ActedAt = DateTime.UtcNow;
            signer.Reason = why;
            Close(request, SignatureRequestStatus.Declined);
            Log(request, caller, "Declined", $"{signer.Name}: {why}");
            await notifier.OutcomeAsync(request, token);
        }, cancellationToken);

    /// <summary>The requester, or someone with Shared Platform Services delete permission.</summary>
    public Task<SignatureRequest> CancelAsync(string id, string? reason, PlatformCaller caller, CancellationToken cancellationToken) =>
        ActAsync(id, caller, "Cancelled", (request, _) =>
        {
            if (!IsRequester(request, caller) && !caller.Allows(A360Actions.Delete))
            {
                throw PlatformException.Forbidden("Only the requester (or someone with delete permission) can cancel the request");
            }

            Close(request, SignatureRequestStatus.Cancelled);
            Log(request, caller, "Cancelled", SignatureText.Clean(reason, 500));
            return Task.CompletedTask;
        }, cancellationToken);

    /// <summary>Asks whoever's turn it is again (at most once an hour).</summary>
    public Task<SignatureRequest> RemindAsync(string id, PlatformCaller caller, CancellationToken cancellationToken) =>
        ActAsync(id, caller, "Reminded", async (request, token) =>
        {
            if (!IsRequester(request, caller) && !caller.Actor.FullAccess) throw PlatformException.Forbidden("Only the requester can send reminders");
            var last = request.History.LastOrDefault(h => h.Action is "Reminded" or "Requested" or "Signed")?.At ?? DateTime.MinValue;
            if (DateTime.UtcNow - last < TimeSpan.FromHours(1)) throw PlatformException.Conflict("Signers were asked less than an hour ago");
            var current = request.Signers.Where(s => s.Status == RequestSignerStatus.Pending).ToList();
            Log(request, caller, "Reminded", string.Join(", ", current.Select(s => s.Name)));
            await notifier.AskAsync(request, current, $"{request.Id}:remind:{DateTime.UtcNow:yyyyMMddHHmm}", token);
        }, cancellationToken);

    /// <summary>
    /// The document version a request asks to sign, for its requester and signers (and people with access to the
    /// document); noted in the document's activity.
    /// </summary>
    public async Task<DocumentDownload> OpenDocumentAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var request = await GetAsync(id, caller, cancellationToken);
        if (request.Subject.Kind != SignatureSubjectKinds.Document)
        {
            throw PlatformException.NotFound($"{request.Number} is about a record, not a document");
        }

        var document = await documents.Documents.GetVisibleAsync(request.Subject.DocumentId!, request.ClientId, cancellationToken)
                       ?? throw PlatformException.NotFound($"{request.Subject.DocumentCode} has been deleted");
        if (!IsInvolved(request, caller) && DocumentAccessPolicy.LevelOf(document, caller) == DocumentAccessLevels.None)
        {
            throw PlatformException.NotFound("Signature request not found");
        }

        var version = await versions.GetAsync(document.Id, request.Subject.DocumentVersion ?? 0, cancellationToken)
                      ?? throw PlatformException.NotFound($"{document.Code} has no version {request.Subject.DocumentVersion}");
        var content = await files.OpenAsync(version.FileId, cancellationToken)
                      ?? throw PlatformException.NotFound($"The file of {document.Code} version {version.Number} is missing from storage");
        await documents.LogAsync(document, DocumentActions.Downloaded, caller, cancellationToken, version.Number, $"For signature request {request.Number}");
        return new DocumentDownload(document, version, content);
    }

    public async Task<SignatureRequest> GetAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var request = await requests.GetVisibleAsync(id, caller.ClientId, cancellationToken);
        return request is not null && (caller.Allows(A360Actions.View) || IsInvolved(request, caller))
            ? request
            : throw PlatformException.NotFound("Signature request not found");
    }

    /// <summary>mine: waiting for the caller; sent: asked by the caller; involved: either; all: everyone's (view permission).</summary>
    public Task<IReadOnlyList<SignatureRequest>> SearchAsync(
        string? view, string? status, bool openOnly, SubjectQuery? subject, string? search, int limit, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var keys = caller.Actor.AssigneeKeys;
        var query = new SignatureRequestQuery(caller.ClientId, status, openOnly, Subject: subject, Search: search, Limit: limit);
        query = (view ?? "involved").ToLowerInvariant() switch
        {
            "mine" => query with { PendingFor = keys, OpenOnly = true },
            "sent" => query with { RequestedBy = keys },
            "all" when caller.Allows(A360Actions.View) => query,
            "all" => throw PlatformException.Forbidden("Seeing everyone's requests needs Shared Platform Services view permission"),
            _ => query with { Involving = keys }
        };
        return requests.SearchAsync(query, cancellationToken);
    }

    /// <summary>Signers whose turn it is now become Pending (returned when they just did); later orders wait.</summary>
    public static List<RequestSigner> Advance(SignatureRequest request)
    {
        var open = request.Signers.Where(s => s.Status is RequestSignerStatus.Waiting or RequestSignerStatus.Pending).ToList();
        var turn = open.Count == 0 ? (int?)null : open.Min(s => s.Order);
        var started = new List<RequestSigner>();
        foreach (var signer in open)
        {
            var now = signer.Order == turn ? RequestSignerStatus.Pending : RequestSignerStatus.Waiting;
            if (now == RequestSignerStatus.Pending && signer.Status == RequestSignerStatus.Waiting) started.Add(signer);
            signer.Status = now;
        }

        request.PendingKeys = request.Signers.Where(s => s.Status == RequestSignerStatus.Pending).SelectMany(s => s.Keys).Distinct().ToList();
        return started;
    }

    /// <summary>The caller's place among the signers whose turn it is.</summary>
    private static RequestSigner Turn(SignatureRequest request, PlatformCaller caller)
    {
        var keys = caller.Actor.AssigneeKeys;
        bool Mine(RequestSigner s) => !caller.Actor.IsService && s.Keys.Intersect(keys, StringComparer.OrdinalIgnoreCase).Any();
        if (request.Signers.FirstOrDefault(s => s.Status == RequestSignerStatus.Pending && Mine(s)) is { } signer)
        {
            return signer;
        }

        if (request.Signers.FirstOrDefault(s => s.Status == RequestSignerStatus.Waiting && Mine(s)) is { } later)
        {
            throw PlatformException.Conflict($"Not your turn yet: signers of order {request.Signers.Where(s => s.Status == RequestSignerStatus.Pending).Min(s => s.Order)} sign before order {later.Order}");
        }

        throw PlatformException.Forbidden($"You aren't asked to sign {request.Number} (or have signed already)");
    }

    /// <summary>Changes an open request in one transaction (read again inside it, so a retry starts from what is stored).</summary>
    private async Task<SignatureRequest> ActAsync(
        string id, PlatformCaller caller, string what, Func<SignatureRequest, CancellationToken, Task> change, CancellationToken cancellationToken)
    {
        _ = await GetAsync(id, caller, cancellationToken);
        return await MongoTransactions.RunAsync(client, async token =>
        {
            var request = await requests.GetVisibleAsync(id, caller.ClientId, token) ?? throw PlatformException.NotFound("Signature request not found");
            if (!SignatureRequestStatus.Open.Contains(request.Status))
            {
                throw PlatformException.Conflict($"{request.Number} is {request.Status?.ToLowerInvariant()}; it can't be {what.ToLowerInvariant()}");
            }

            await change(request, token);
            var expected = request.Revision;
            request.Revision = expected + 1;
            request.UpdatedAt = DateTime.UtcNow;
            request.UpdatedBy = caller.Actor.Name;
            if (!await requests.ReplaceIfRevisionAsync(request, expected, token))
            {
                throw PlatformException.Conflict($"{request.Number} was changed meanwhile; try again");
            }

            return request;
        }, cancellationToken);
    }

    private static void Close(SignatureRequest request, string status)
    {
        request.Status = status;
        request.ClosedAt = DateTime.UtcNow;
        foreach (var signer in request.Signers.Where(s => s.Status is RequestSignerStatus.Waiting or RequestSignerStatus.Pending)) signer.Status = RequestSignerStatus.Skipped;
        request.PendingKeys = [];
    }

    private static void Log(SignatureRequest request, PlatformCaller caller, string action, string? remark) =>
        request.History.Add(new RequestEvent { At = DateTime.UtcNow, By = caller.Actor.Name, Action = action, Remark = remark });

    private static bool IsRequester(SignatureRequest request, PlatformCaller caller) =>
        !caller.Actor.IsService && request.RequestedByKeys.Intersect(caller.Actor.AssigneeKeys, StringComparer.OrdinalIgnoreCase).Any();

    private static bool IsInvolved(SignatureRequest request, PlatformCaller caller) =>
        IsRequester(request, caller) || request.Signers.Any(s => s.Keys.Intersect(caller.Actor.AssigneeKeys, StringComparer.OrdinalIgnoreCase).Any());
}
