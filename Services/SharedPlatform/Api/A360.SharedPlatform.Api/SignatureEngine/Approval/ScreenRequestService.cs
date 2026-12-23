using System.Text.RegularExpressions;
using A360.Repository.Transactions;
using A360.Security;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.SignatureEngine.Approval;

/// <summary>A signer row: Name + Email (an Asset360 user), or Type User / Role with Principal; Order (signing order) and Meaning optional.</summary>
public sealed record SignerEntry(
    string? Name = null, string? Email = null, string? Type = null, string? Principal = null, int? Order = null, string? Meaning = null, string? RoleLabel = null);

/// <summary>The record a request is about: its fields, or just the text shown ("AST-0002 (Asset)").</summary>
public sealed record RelatedRecordInput(string? Module = null, string? RecordType = null, string? RecordId = null, string? Reference = null, string? Display = null);

/// <summary>
/// The New Signing Request and New Approval Request forms. Workflow: id, code or name. Document: a Document Engine
/// document (DocumentId) or its name (DocumentName). Send false keeps it as a draft (signing requests only).
/// </summary>
public sealed record ScreenRequestCommand(
    string? Title, string? Module, string? Workflow, string? DocumentId, string? DocumentName, RelatedRecordInput? Related, List<SignerEntry>? Signers,
    string? Message = null, DateTime? DueAt = null, string? CompletionStampCode = null, bool Send = true, string? TemplateId = null,
    string? Content = null, string? ContentHash = null, string? Link = null);

/// <summary>
/// Digital Signature (signing requests, DSR-) and Approval (approval requests, APR-): requests of a kind made from the
/// screens' forms on top of <see cref="SignatureRequestService"/>, which signs, declines, cancels and reminds. A workflow
/// gives the signing order: its steps that name a signer are filled from it, the others take the form's signers in turn;
/// it also gives the completion stamp and the due time. Signers are Asset360 users (found by email) or roles.
/// </summary>
public sealed partial class ScreenRequestService(
    IMongoClient client,
    SignatureRequestRepository requests,
    SigningWorkflowRepository workflows,
    StampDesignRepository stamps,
    SignatureSubjects subjects,
    SignatureNumbers numbers,
    SignatureNotifier notifier,
    PlatformUsers users)
{
    public const string DefaultApprovalStamp = "APPROVED";

    private const string Unnumbered = "(new)";

    [GeneratedRegex(@"^\s*(?<ref>.+?)\s*\((?<type>[^()]+)\)\s*$")]
    private static partial Regex RecordText();

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailShape();

    public async Task<CreatedSignatureRequest> CreateAsync(string kind, ScreenRequestCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        RequireCreate(caller);
        if (kind == SignatureRequestKinds.Approval && !command.Send) throw PlatformException.Invalid("Approval requests are submitted straight away");
        var now = DateTime.UtcNow;
        var request = new SignatureRequest
        {
            Kind = kind, Number = Unnumbered,
            RequestedBy = caller.Actor.Name, RequestedByKeys = DocumentAccessPolicy.UserKeys(caller.Actor.Keys), RequestedAt = now,
            ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, TemplateId = SignatureText.Clean(command.TemplateId, 100)
        };
        var warnings = await FillAsync(request, command, caller, command.Send, cancellationToken);
        // Numbered only once the form is accepted, so refused forms don't use numbers up.
        request.Number = kind == SignatureRequestKinds.Approval
            ? await numbers.ApprovalRequestAsync(caller.ClientId, cancellationToken)
            : await numbers.SigningRequestAsync(caller.ClientId, cancellationToken);
        if (request.Subject.RecordId == Unnumbered)
        {
            request.Subject = await subjects.ResolveAsync(new SubjectInput(null, request.Subject.Module, request.Subject.RecordType, request.Number, request.Number,
                request.Subject.Title, command.Content, command.ContentHash), caller, cancellationToken);
        }

        request.History = [new RequestEvent { At = now, By = caller.Actor.Name, Action = command.Send ? "Requested" : "Drafted", Remark = $"{request.Signers.Count} signer(s)" }];
        await MongoTransactions.RunAsync(client, async token =>
        {
            var first = command.Send ? Start(request) : [];
            await requests.CreateAsync(request, token);
            if (first.Count > 0) await notifier.AskAsync(request, first, $"{request.Id}:ask:1", token);
        }, cancellationToken);
        return new CreatedSignatureRequest(request, warnings);
    }

    /// <summary>Changes a draft (fields left out keep their value); with Send it goes out too.</summary>
    public async Task<CreatedSignatureRequest> UpdateDraftAsync(string id, ScreenRequestCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var request = await DraftAsync(id, caller, cancellationToken);
        var merged = command with
        {
            Title = command.Title ?? request.Title,
            Module = command.Module ?? request.Module,
            Workflow = command.Workflow ?? request.WorkflowId,
            DocumentId = command.DocumentId ?? (command.DocumentName is null ? request.Subject?.DocumentId : null),
            DocumentName = command.DocumentName ?? request.DocumentName,
            Related = command.Related ?? (request.RelatedRecord is { } r ? new RelatedRecordInput(r.Module, r.RecordType, r.RecordId, r.Reference, r.Display) : null),
            Signers = command.Signers ?? request.Signers.Where(s => !s.FromWorkflow).Select(Entry).ToList(),
            Message = command.Message ?? request.Message,
            DueAt = command.DueAt ?? request.DueAt,
            CompletionStampCode = command.CompletionStampCode ?? request.CompletionStampCode
        };
        var warnings = await FillAsync(request, merged, caller, command.Send, cancellationToken);
        Log(request, caller, command.Send ? "Requested" : "Edited", command.Send ? $"{request.Signers.Count} signer(s)" : null);
        await SaveAsync(request, caller, command.Send, cancellationToken);
        return new CreatedSignatureRequest(request, warnings);
    }

    /// <summary>"Send for Signature" of a saved draft.</summary>
    public async Task<CreatedSignatureRequest> SendAsync(string id, PlatformCaller caller, CancellationToken cancellationToken) =>
        await UpdateDraftAsync(id, new ScreenRequestCommand(null, null, null, null, null, null, null, Send: true), caller, cancellationToken);

    /// <summary>Drafts are removed; requests that went out are cancelled ("voided") instead.</summary>
    public async Task DeleteDraftAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var request = await DraftAsync(id, caller, cancellationToken);
        request.IsDeleted = true;
        request.UpdatedAt = DateTime.UtcNow;
        request.UpdatedBy = caller.Actor.Name;
        var expected = request.Revision;
        request.Revision = expected + 1;
        if (!await requests.ReplaceIfRevisionAsync(request, expected, cancellationToken)) throw PlatformException.Conflict($"{request.Number} was changed meanwhile; try again");
    }

    public async Task<SignatureRequest> GetAsync(string id, string kind, SignatureRequestService core, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var request = await core.GetAsync(id, caller, cancellationToken);
        return request.Kind == kind ? request : throw PlatformException.NotFound($"{(kind == SignatureRequestKinds.Approval ? "Approval" : "Signing")} request not found");
    }

    private async Task<SignatureRequest> DraftAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        RequireCreate(caller);
        var request = await requests.GetVisibleAsync(id, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound("Signing request not found");
        if (!request.RequestedByKeys.Intersect(caller.Actor.AssigneeKeys, StringComparer.OrdinalIgnoreCase).Any() && !caller.Allows(A360Actions.Delete) && !caller.Actor.FullAccess)
        {
            throw PlatformException.Forbidden($"Only who drafted {request.Number} can change it");
        }

        return request.Status == SignatureRequestStatus.Draft
            ? request
            : throw PlatformException.Conflict($"{request.Number} has been sent ({request.Status}); only drafts can be changed or deleted — void it instead");
    }

    private async Task SaveAsync(SignatureRequest request, PlatformCaller caller, bool send, CancellationToken cancellationToken)
    {
        await MongoTransactions.RunAsync(client, async token =>
        {
            var first = send ? Start(request) : [];
            var expected = request.Revision;
            request.Revision = expected + 1;
            request.UpdatedAt = DateTime.UtcNow;
            request.UpdatedBy = caller.Actor.Name;
            if (!await requests.ReplaceIfRevisionAsync(request, expected, token)) throw PlatformException.Conflict($"{request.Number} was changed meanwhile; try again");
            if (first.Count > 0) await notifier.AskAsync(request, first, $"{request.Id}:ask:1", token);
        }, cancellationToken);
    }

    private static List<RequestSigner> Start(SignatureRequest request)
    {
        request.Status = SignatureRequestStatus.Pending;
        request.SentAt = DateTime.UtcNow;
        request.RequestedAt = request.SentAt.Value;
        return SignatureRequestService.Advance(request);
    }

    /// <summary>Checks the form and sets the request's fields; a draft may leave signers out, a request that goes out may not.</summary>
    private async Task<List<string>> FillAsync(SignatureRequest request, ScreenRequestCommand command, PlatformCaller caller, bool send, CancellationToken cancellationToken)
    {
        var approval = request.Kind == SignatureRequestKinds.Approval;
        var warnings = new List<string>();
        var title = SignatureText.Clean(command.Title, 300);
        if (title is null || title.Length > 150) throw PlatformException.Invalid($"{(approval ? "Title / Document" : "Title")} is required (at most 150 characters)");
        var module = SignatureText.Clean(command.Module, 200);
        if (module is null || module.Length > 80) throw PlatformException.Invalid("Choose the module");

        SigningWorkflow? workflow = null;
        if (SignatureText.Clean(command.Workflow, 200) is { } wanted)
        {
            workflow = (MongoDB.Bson.ObjectId.TryParse(wanted, out _) ? await workflows.GetVisibleAsync(wanted, caller.ClientId, cancellationToken) : null)
                       ?? await workflows.GetByNameAsync(wanted, caller.ClientId, cancellationToken)
                       ?? throw PlatformException.Invalid($"No workflow {wanted}");
            if (workflow.Status != SigningWorkflowStatus.Active) throw PlatformException.Invalid($"Workflow {workflow.Name} is inactive");
            if (workflow.Kind != request.Kind) throw PlatformException.Invalid($"{workflow.Name} is a{(workflow.Kind == SignatureRequestKinds.Approval ? "n approval" : " signing")} workflow");
            if (workflow.Modules.Count > 0 && !workflow.Modules.Contains(module, StringComparer.OrdinalIgnoreCase))
            {
                throw PlatformException.Invalid($"{workflow.Name} is for {string.Join(", ", workflow.Modules)}");
            }
        }
        else if (approval)
        {
            throw PlatformException.Invalid("Choose the workflow");
        }

        // What is signed: the document, else the related record, else the request itself (by the document's name).
        var related = Related(command.Related, module);
        var documentName = SignatureText.Clean(command.DocumentName, 300) ?? (approval ? title : null);
        if (documentName is { Length: > 200 }) throw PlatformException.Invalid("The document name is at most 200 characters");
        SignatureSubject subject;
        if (SignatureText.Clean(command.DocumentId, 100) is { } documentId)
        {
            subject = await subjects.ResolveAsync(new SubjectInput(documentId), caller, cancellationToken);
            documentName ??= subject.Title;
        }
        else if (documentName is null)
        {
            throw PlatformException.Invalid("Name the document (or choose one from the Document Engine)");
        }
        else if (related is { RecordId: not null } r)
        {
            subject = await subjects.ResolveAsync(new SubjectInput(null, r.Module ?? module, r.RecordType ?? "Record", r.RecordId, r.Reference, documentName,
                command.Content, command.ContentHash), caller, cancellationToken);
        }
        else
        {
            subject = await subjects.ResolveAsync(new SubjectInput(null, module, approval ? "Approval Request" : "Signing Request", request.Number, request.Number, documentName,
                command.Content, command.ContentHash), caller, cancellationToken);
        }

        if (!subject.ContentBound)
        {
            warnings.Add("The document isn't in the Document Engine and no content was given, so signatures are tied to the request, not to the file's content");
        }

        var signers = await SignersAsync(command.Signers ?? [], workflow, approval, send, cancellationToken);
        if (send && signers.Count == 0) throw PlatformException.Invalid(approval ? "Choose the approver" : "Add at least one signer");

        var due = command.DueAt ?? (workflow?.DueDays is { } days ? DateTime.UtcNow.AddDays(days) : null);
        if (due is { } at && at <= DateTime.UtcNow) throw PlatformException.Invalid("The due date is in the future");
        if (approval && due is null) throw PlatformException.Invalid("Choose the due date");

        // Stamp at completion: as asked, else the workflow's, else APPROVED for approvals (left out, with a warning, when the requester can't use it).
        string? stampCode = null;
        var explicitStamp = SignatureText.Clean(command.CompletionStampCode, 100);
        if ((explicitStamp ?? workflow?.CompletionStampCode ?? (approval ? DefaultApprovalStamp : null)) is { } code)
        {
            var stamp = await stamps.GetByCodeAsync(code, caller.ClientId, cancellationToken);
            if (stamp is not null && StampService.CanApply(stamp, caller)) stampCode = stamp.Code;
            else if (explicitStamp is not null) throw stamp is null ? PlatformException.Invalid($"No stamp {code}") : PlatformException.Forbidden($"You can't use stamp {stamp.Code}");
            else warnings.Add($"Stamp {code} {(stamp is null ? "doesn't exist" : "isn't available to you")}, so no stamp is put on at completion");
        }

        var message = SignatureText.Clean(command.Message, 3000);
        if (message is { Length: > 1000 }) throw PlatformException.Invalid("The message is at most 1000 characters");

        request.Title = title;
        request.Module = module;
        request.WorkflowId = workflow?.Id;
        request.WorkflowName = workflow?.Name;
        request.DocumentName = documentName;
        request.RelatedRecord = related;
        request.Subject = subject;
        request.Signers = signers;
        request.Message = message;
        request.DueAt = due;
        request.CompletionStampCode = stampCode;
        request.Link = SignatureText.Clean(command.Link, 300) ?? request.Link;
        request.Status ??= SignatureRequestStatus.Draft;
        if (!send) request.Status = SignatureRequestStatus.Draft;
        request.UpdatedAt = DateTime.UtcNow;
        request.UpdatedBy = caller.Actor.Name;
        return warnings;
    }

    /// <summary>
    /// The signers in order: each workflow step that names its signer is taken from the step, the other steps take the
    /// form's rows in turn, and rows left over sign after the steps. Drafts keep rows that aren't complete yet.
    /// </summary>
    public async Task<List<RequestSigner>> SignersAsync(IReadOnlyList<SignerEntry> entries, SigningWorkflow? workflow, bool approval, bool strict, CancellationToken cancellationToken)
    {
        var rows = new Queue<SignerEntry>(entries.Where(e => !string.IsNullOrWhiteSpace(e.Email) || !string.IsNullOrWhiteSpace(e.Principal) || !string.IsNullOrWhiteSpace(e.Name)));
        var planned = new List<(SignerEntry Entry, SigningWorkflowStep? Step)>();
        var fixedSteps = new HashSet<SigningWorkflowStep>();
        foreach (var step in workflow?.Steps.OrderBy(s => s.Order) ?? Enumerable.Empty<SigningWorkflowStep>())
        {
            if (step.Principal is not null)
            {
                planned.Add((new SignerEntry(Type: step.SignerType, Principal: step.Principal), step));
                fixedSteps.Add(step);
            }
            else if (rows.TryDequeue(out var row)) planned.Add((row, step));
            else if (strict) throw PlatformException.Invalid($"{workflow!.Name} needs a signer for \"{step.Label}\" (step {step.Order})");
        }

        planned.AddRange(rows.Select(r => (r, (SigningWorkflowStep?)null)));
        if (planned.Count > SignatureRequestService.MaxSigners) throw PlatformException.Invalid($"At most {SignatureRequestService.MaxSigners} signers");
        if (approval && workflow is null && planned.Count > 1) throw PlatformException.Invalid("An approval request has one approver");

        var signers = new List<RequestSigner>();
        var position = 0;
        foreach (var (entry, step) in planned)
        {
            position++;
            var label = $"Signer {position}";
            var meaning = SignatureText.Meaning(entry.Meaning ?? step?.Meaning) ?? throw PlatformException.Invalid($"{label}: meaning is one of {string.Join(", ", SignatureMeanings.All)}");
            var order = workflow?.Mode == SigningModes.Parallel ? 1 : entry.Order ?? (workflow is null ? position : step?.Order ?? position);
            if (order is < 1 or > SignatureRequestService.MaxSigners) throw PlatformException.Invalid($"{label}: order is 1 to {SignatureRequestService.MaxSigners}");
            var signer = new RequestSigner
            {
                Key = $"s{position}", Order = order, Meaning = meaning, RoleLabel = SignatureText.Clean(entry.RoleLabel, 60) ?? step?.Label,
                Name = SignatureText.Clean(entry.Name, 120) ?? "", Email = SignatureText.Clean(entry.Email, 200),
                FromWorkflow = step is not null && fixedSteps.Contains(step)
            };
            var type = SignerTypes.All.FirstOrDefault(t => t.Equals(SignatureText.Clean(entry.Type) ?? SignerTypes.User, StringComparison.OrdinalIgnoreCase))
                       ?? throw PlatformException.Invalid($"{label}: type is User or Role");
            signer.Type = type;
            if (type == SignerTypes.Role)
            {
                var role = SignatureText.Clean(entry.Principal, 120) ?? throw PlatformException.Invalid($"{label}: name the role");
                (signer.Principal, signer.Name, signer.Keys) = (role, signer.Name is "" ? role : signer.Name, ["role:" + role.ToLowerInvariant()]);
            }
            else if ((signer.Email ?? SignatureText.Clean(entry.Principal, 200)) is { } who)
            {
                if (signer.Email is not null && !EmailShape().IsMatch(signer.Email)) throw PlatformException.Invalid($"{label}: {signer.Email} isn't an email address");
                var user = await users.FindAsync(who, cancellationToken)
                           ?? throw PlatformException.Invalid($"{label}: no active Asset360 user {who} — signers must be users of Asset360");
                signer.Principal = user.UserId ?? user.UserName ?? who;
                signer.Name = user.Name ?? (signer.Name is "" ? user.UserName ?? who : signer.Name);
                signer.Email = user.Email ?? signer.Email;
                signer.Keys = DocumentAccessPolicy.UserKeys([user.Key, user.UserId, user.UserName, user.Email]);
            }
            else if (strict)
            {
                throw PlatformException.Invalid($"{label}: the email is required");
            }
            else
            {
                signer.Principal = "";
            }

            if (signer.Keys.Count > 0 && signers.Any(s => s.Type == signer.Type && s.Keys.Intersect(signer.Keys).Any()))
            {
                throw PlatformException.Invalid($"{signer.Name} is listed twice");
            }

            signers.Add(signer);
        }

        return signers;
    }

    /// <summary>A stored signer as a form row again (roles by name, users by email or id).</summary>
    private static SignerEntry Entry(RequestSigner s) =>
        new(s.Name is "" ? null : s.Name, s.Email, s.Type, s.Principal is "" ? null : s.Principal, s.Order, s.Meaning, s.RoleLabel);

    private static RelatedRecord? Related(RelatedRecordInput? input, string module)
    {
        if (input is null) return null;
        var display = SignatureText.Clean(input.Display, 200);
        var reference = SignatureText.Clean(input.Reference, 80);
        var recordType = SignatureText.Clean(input.RecordType, 80);
        var recordId = SignatureText.Clean(input.RecordId, 100);
        if (display is not null && reference is null && recordId is null && RecordText().Match(display) is { Success: true } m)
        {
            (reference, recordType) = (m.Groups["ref"].Value.Trim(), recordType ?? m.Groups["type"].Value.Trim());
        }

        reference ??= recordId ?? display;
        if (reference is null) return null;
        return new RelatedRecord
        {
            Module = SignatureText.Clean(input.Module, 80) ?? module, RecordType = recordType, RecordId = recordId ?? reference, Reference = reference,
            Display = display ?? (recordType is null ? reference : $"{reference} ({recordType})")
        };
    }

    private static void Log(SignatureRequest request, PlatformCaller caller, string action, string? remark) =>
        request.History.Add(new RequestEvent { At = DateTime.UtcNow, By = caller.Actor.Name, Action = action, Remark = remark });

    private static void RequireCreate(PlatformCaller caller)
    {
        if (!caller.Allows(A360Actions.Create))
        {
            throw PlatformException.Forbidden($"Your role doesn't allow you to ask for signatures in {PlatformAccess.PermissionModule}");
        }
    }
}
