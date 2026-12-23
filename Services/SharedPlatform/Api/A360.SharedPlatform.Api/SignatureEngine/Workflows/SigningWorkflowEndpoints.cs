using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.SignatureEngine.Workflows;

public sealed record WorkflowStepRequest(string? Label, string? SignerType, string? Principal, string? Meaning);

/// <summary>A signing workflow. Kind: Signing or Approval. Null fields keep their value on PUT.</summary>
public sealed record SaveWorkflowRequest(
    string? Name, string? Description, string? Kind, List<string>? Modules, List<WorkflowStepRequest>? Steps, string? CompletionStampCode, int? DueDays, string? Status,
    string? Mode = null);

/// <summary>A signature template; Signers are rows of the New Signing Request form.</summary>
public sealed record SaveTemplateRequest(
    string? Name, string? Description, string? Module, string? WorkflowId, string? Title, string? Message, string? DocumentId, string? DocumentName,
    List<SignerEntry>? Signers, string? Status, string? DocumentType = null, int? Fields = null);

/// <summary>A line of Signer Management: who they are, who checked that, and their requests.</summary>
public sealed record SignerRow(
    string Key, string Name, string? Email, string Type, string? Principal, string? ContactId, string? Organisation, string? Role, bool Verified, string? VerifiedBy,
    DateTime? VerifiedAt)
{
    public int Requests { get; init; }
    public int Pending { get; init; }
    public int Waiting { get; init; }
    public int Signed { get; init; }
    public int Declined { get; init; }
    public double? AverageHoursToSign { get; init; }
    public DateTime? LastActedAt { get; init; }
}

/// <summary>
/// Digital Signature › Signing Workflows, Signature Templates and Signer Management. Workflows give requests their
/// signing order (steps), completion stamp and due time; shared ones are seeded and changed only by an administrator.
/// Templates are ready-made signing requests (using one makes a draft). Signers lists everyone asked to sign, with
/// what they have signed, declined and still have to sign. Shared Platform Services permissions: View to look,
/// Create / Edit / Delete to change.
/// </summary>
public static class SigningWorkflowEndpoints
{
    private const string WorkflowEntity = "SigningWorkflow";
    private const string TemplateEntity = "SignatureTemplate";

    public static void MapSigningWorkflowEndpoints(this IEndpointRouteBuilder routes)
    {
        var workflows = routes.MapGroup("/api/signature-engine/workflows").WithTags("Signature Engine · Digital Signature");
        workflows.MapGet("", ListWorkflowsAsync).WithName("GetSigningWorkflows");
        workflows.MapGet("/{id}", GetWorkflowAsync).WithName("GetSigningWorkflow");
        workflows.MapPost("", CreateWorkflowAsync).WithName("CreateSigningWorkflow");
        workflows.MapPut("/{id}", UpdateWorkflowAsync).WithName("UpdateSigningWorkflow");
        workflows.MapDelete("/{id}", DeleteWorkflowAsync).WithName("DeleteSigningWorkflow");

        var templates = routes.MapGroup("/api/signature-engine/templates").WithTags("Signature Engine · Digital Signature");
        templates.MapGet("", ListTemplatesAsync).WithName("GetSignatureTemplates");
        templates.MapGet("/{id}", GetTemplateAsync).WithName("GetSignatureTemplate");
        templates.MapPost("", CreateTemplateAsync).WithName("CreateSignatureTemplate");
        templates.MapPut("/{id}", UpdateTemplateAsync).WithName("UpdateSignatureTemplate");
        templates.MapDelete("/{id}", DeleteTemplateAsync).WithName("DeleteSignatureTemplate");
        templates.MapPost("/{id}/use", UseTemplateAsync).WithName("UseSignatureTemplate");

        var signers = routes.MapGroup("/api/signature-engine/signers").WithTags("Signature Engine · Digital Signature");
        signers.MapGet("", SignersAsync).WithName("GetSigners");
        signers.MapGet("/lookup", LookupAsync).WithName("LookupSigners");
        signers.MapGet("/requests", SignerRequestsAsync).WithName("GetSignerRequests");
    }

    private static Task<IResult> ListWorkflowsAsync(
        string? kind, string? module, string? status, string? search, HttpContext context, SigningWorkflowRepository workflows, SignatureRequestRepository requests,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var used = await requests.WorkflowCountsAsync(caller.ClientId, cancellationToken);
            return Results.Ok((await workflows.SearchAsync(caller.ClientId, kind, module, status, search, cancellationToken)).Select(w => new
            {
                Workflow = w, Shared = w.ClientId is null, Signers = w.Steps.Count, Requests = used.GetValueOrDefault(w.Id),
                CanChange = caller.Allows(A360Actions.Edit) && (w.ClientId == caller.ClientId || caller.Actor.FullAccess)
            }));
        });

    private static Task<IResult> GetWorkflowAsync(
        string id, HttpContext context, SigningWorkflowRepository workflows, SignatureRequestRepository requests, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await workflows.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } workflow) return Results.NotFound();
            var used = await requests.CountAsync(new SignatureRequestQuery(caller.ClientId, WorkflowId: workflow.Id), cancellationToken);
            return Results.Ok(new { Workflow = workflow, Shared = workflow.ClientId is null, Requests = used });
        });

    private static Task<IResult> CreateWorkflowAsync(
        SaveWorkflowRequest request, HttpContext context, SigningWorkflowRepository workflows, StampDesignRepository stamps, PlatformUsers users,
        SignatureNumbers numbers, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var workflow = new SigningWorkflow
            {
                Status = SigningWorkflowStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name
            };
            await ApplyWorkflowAsync(workflow, request, caller, workflows, stamps, users, cancellationToken);
            workflow.Code = await numbers.WorkflowAsync(caller.ClientId, cancellationToken);
            workflow = await workflows.CreateAsync(workflow, cancellationToken);
            await eventLogger.LogAsync(WorkflowEntity, workflow.Id, $"{workflow.Code} {workflow.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/signature-engine/workflows/{workflow.Id}", workflow);
        }, A360Actions.Create);

    private static Task<IResult> UpdateWorkflowAsync(
        string id, SaveWorkflowRequest request, HttpContext context, SigningWorkflowRepository workflows, StampDesignRepository stamps, PlatformUsers users,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var workflow = await EditableAsync(id, caller, workflows, cancellationToken);
            await ApplyWorkflowAsync(workflow, request, caller, workflows, stamps, users, cancellationToken);
            await workflows.UpdateAsync(workflow.Id, workflow, cancellationToken);
            await eventLogger.LogAsync(WorkflowEntity, workflow.Id, $"{workflow.Code} {workflow.Name} ({workflow.Status})", EventAction.Updated, cancellationToken);
            return Results.Ok(workflow);
        }, A360Actions.Edit);

    /// <summary>Requests keep the workflow's name; templates that use it must be changed first.</summary>
    private static Task<IResult> DeleteWorkflowAsync(
        string id, HttpContext context, SigningWorkflowRepository workflows, SignatureTemplateRepository templates, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var workflow = await EditableAsync(id, caller, workflows, cancellationToken);
            if (await templates.UsesWorkflowAsync(workflow.Id, cancellationToken))
            {
                throw PlatformException.Conflict($"{workflow.Name} is used by signature templates; change them first (or set the workflow Inactive)");
            }

            workflow.IsDeleted = true;
            workflow.UpdatedAt = DateTime.UtcNow;
            workflow.UpdatedBy = caller.Actor.Name;
            await workflows.UpdateAsync(workflow.Id, workflow, cancellationToken);
            await eventLogger.LogAsync(WorkflowEntity, workflow.Id, $"{workflow.Code} {workflow.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    public static async Task ApplyWorkflowAsync(
        SigningWorkflow workflow, SaveWorkflowRequest request, PlatformCaller caller, SigningWorkflowRepository workflows, StampDesignRepository stamps, PlatformUsers users,
        CancellationToken cancellationToken)
    {
        var name = request.Name is null ? workflow.Name : SignatureText.Clean(request.Name, 200);
        if (name is null || name.Length > 100) throw PlatformException.Invalid("A workflow name is required (at most 100 characters)");
        if (await workflows.NameTakenAsync(workflow.ClientId, name, workflow.Id, cancellationToken)) throw PlatformException.Conflict($"There is already a workflow {name}");
        var kind = request.Kind is null ? workflow.Kind ?? SignatureRequestKinds.Signing
            : SignatureRequestKinds.All.FirstOrDefault(k => k.Equals(request.Kind.Trim(), StringComparison.OrdinalIgnoreCase)) ?? throw PlatformException.Invalid("Kind is Signing or Approval");
        var status = request.Status is null ? workflow.Status ?? SigningWorkflowStatus.Active
            : SigningWorkflowStatus.All.FirstOrDefault(s => s.Equals(request.Status.Trim(), StringComparison.OrdinalIgnoreCase)) ?? throw PlatformException.Invalid("Status is Active or Inactive");
        var mode = request.Mode is null ? workflow.Mode ?? SigningModes.Sequential
            : SigningModes.All.FirstOrDefault(m => m.Equals(request.Mode.Trim(), StringComparison.OrdinalIgnoreCase)) ?? throw PlatformException.Invalid("Mode is Sequential or Parallel");
        if (request.DueDays is < 1 or > 365) throw PlatformException.Invalid("Due days is 1 to 365");

        if (request.Steps is { } steps)
        {
            if (steps.Count is 0 or > SignatureRequestService.MaxSigners) throw PlatformException.Invalid($"Give 1 to {SignatureRequestService.MaxSigners} steps");
            var list = new List<SigningWorkflowStep>();
            foreach (var (step, index) in steps.Select((s, i) => (s, i + 1)))
            {
                var label = SignatureText.Clean(step.Label, 100) is { Length: <= 60 } l ? l : throw PlatformException.Invalid($"Step {index}: give its label (at most 60 characters)");
                var meaning = SignatureText.Meaning(step.Meaning) ?? throw PlatformException.Invalid($"Step {index}: meaning is one of {string.Join(", ", SignatureMeanings.All)}");
                var principal = SignatureText.Clean(step.Principal, 200);
                string? type = null;
                if (principal is not null)
                {
                    type = SignerTypes.All.FirstOrDefault(t => t.Equals(SignatureText.Clean(step.SignerType) ?? SignerTypes.User, StringComparison.OrdinalIgnoreCase))
                           ?? throw PlatformException.Invalid($"Step {index}: signer type is User or Role");
                    if (type == SignerTypes.User && await users.FindAsync(principal, cancellationToken) is null) throw PlatformException.Invalid($"Step {index}: no active user {principal}");
                }

                list.Add(new SigningWorkflowStep { Order = index, Label = label, SignerType = type, Principal = principal, Meaning = meaning });
            }

            if (kind == SignatureRequestKinds.Approval && list.Count(s => s.Principal is null) > 1)
            {
                throw PlatformException.Invalid("The approval form names one approver: at most one step is left for it, the others name their signer");
            }

            workflow.Steps = list;
        }
        else if (workflow.Steps.Count == 0)
        {
            workflow.Steps = [new SigningWorkflowStep { Order = 1, Label = kind == SignatureRequestKinds.Approval ? "Approver" : "Signer", Meaning = SignatureMeanings.Approved }];
        }

        if (request.CompletionStampCode is not null)
        {
            var code = SignatureText.Clean(request.CompletionStampCode, 100);
            workflow.CompletionStampCode = code is null ? null
                : (await stamps.GetByCodeAsync(code, caller.ClientId, cancellationToken))?.Code ?? throw PlatformException.Invalid($"No stamp {code}");
        }

        if (request.Modules is { } modules) workflow.Modules = modules.Select(m => SignatureText.Clean(m, 80)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Take(30).ToList();
        workflow.Name = name;
        workflow.Description = request.Description is null ? workflow.Description : SignatureText.Clean(request.Description, 500);
        workflow.Kind = kind;
        workflow.Mode = mode;
        workflow.Status = status;
        workflow.DueDays = request.DueDays ?? workflow.DueDays;
        workflow.UpdatedAt = DateTime.UtcNow;
        workflow.UpdatedBy = caller.Actor.Name;
    }

    private static async Task<SigningWorkflow> EditableAsync(string id, PlatformCaller caller, SigningWorkflowRepository workflows, CancellationToken cancellationToken)
    {
        var workflow = await workflows.GetVisibleAsync(id, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound("Workflow not found");
        return workflow.ClientId == caller.ClientId || caller.Actor.FullAccess
            ? workflow
            : throw PlatformException.Forbidden($"{workflow.Name} is a shared workflow; only an administrator can change it");
    }

    private static Task<IResult> ListTemplatesAsync(
        string? module, string? status, string? search, HttpContext context, SignatureTemplateRepository templates, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await templates.SearchAsync(caller.ClientId, module, status, search, cancellationToken)), A360Actions.View);

    private static Task<IResult> GetTemplateAsync(
        string id, HttpContext context, SignatureTemplateRepository templates, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await templates.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } template ? Results.Ok(template) : Results.NotFound(), A360Actions.View);

    private static Task<IResult> CreateTemplateAsync(
        SaveTemplateRequest request, HttpContext context, SignatureTemplateRepository templates, SigningWorkflowRepository workflows, ScreenRequestService screens,
        SignatureNumbers numbers, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var template = new SignatureTemplate { Status = SigningWorkflowStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name };
            await ApplyTemplateAsync(template, request, caller, templates, workflows, screens, cancellationToken);
            template.Code = await numbers.TemplateAsync(caller.ClientId, cancellationToken);
            template = await templates.CreateAsync(template, cancellationToken);
            await eventLogger.LogAsync(TemplateEntity, template.Id, $"{template.Code} {template.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/signature-engine/templates/{template.Id}", template);
        }, A360Actions.Create);

    private static Task<IResult> UpdateTemplateAsync(
        string id, SaveTemplateRequest request, HttpContext context, SignatureTemplateRepository templates, SigningWorkflowRepository workflows,
        ScreenRequestService screens, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var template = await templates.GetVisibleAsync(id, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound("Template not found");
            await ApplyTemplateAsync(template, request, caller, templates, workflows, screens, cancellationToken);
            await templates.UpdateAsync(template.Id, template, cancellationToken);
            await eventLogger.LogAsync(TemplateEntity, template.Id, $"{template.Code} {template.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(template);
        }, A360Actions.Edit);

    private static Task<IResult> DeleteTemplateAsync(
        string id, HttpContext context, SignatureTemplateRepository templates, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var template = await templates.GetVisibleAsync(id, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound("Template not found");
            template.IsDeleted = true;
            template.UpdatedAt = DateTime.UtcNow;
            template.UpdatedBy = caller.Actor.Name;
            await templates.UpdateAsync(template.Id, template, cancellationToken);
            await eventLogger.LogAsync(TemplateEntity, template.Id, $"{template.Code} {template.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    /// <summary>Makes a draft signing request from the template; the body may fill in or change its fields (e.g. RelatedRecord). Send=true sends it at once.</summary>
    private static Task<IResult> UseTemplateAsync(
        string id, SaveSigningRequest? request, HttpContext context, SignatureTemplateRepository templates, ScreenRequestService screens, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var template = await templates.GetVisibleAsync(id, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound("Template not found");
            if (template.Status != SigningWorkflowStatus.Active) throw PlatformException.Conflict($"{template.Name} is inactive");
            var r = request ?? new SaveSigningRequest(null, null, null, null, null, null, null, null, null, null, null, null);
            var command = new ScreenRequestCommand(
                r.Title ?? template.Title ?? template.Name, r.Module ?? template.Module, r.Workflow ?? template.WorkflowId, r.DocumentId ?? template.DocumentId,
                r.Document ?? template.DocumentName, SigningRequestEndpoints.Related(r), r.Signers ?? template.Signers.OrderBy(s => s.Order)
                    .Select(s => new SignerEntry(s.Name, s.Email, s.Type, s.Principal, s.Order, null, s.RoleLabel)).ToList(),
                r.Message ?? template.Message, r.DueAt, r.CompletionStampCode, r.Send == true, template.Id);
            var created = await screens.CreateAsync(SignatureRequestKinds.Signing, command, caller, cancellationToken);
            await templates.CountUseAsync(template.Id, cancellationToken);
            await eventLogger.LogAsync("SignatureRequest", created.Request.Id, $"{created.Request.Number} from template {template.Code}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/signature-engine/signing-requests/{created.Request.Id}",
                new { created.Request, Summary = SigningRequestEndpoints.Row(created.Request), created.Warnings });
        }, A360Actions.Create);

    private static async Task ApplyTemplateAsync(
        SignatureTemplate template, SaveTemplateRequest request, PlatformCaller caller, SignatureTemplateRepository templates, SigningWorkflowRepository workflows,
        ScreenRequestService screens, CancellationToken cancellationToken)
    {
        var name = request.Name is null ? template.Name : SignatureText.Clean(request.Name, 200);
        if (name is null || name.Length > 100) throw PlatformException.Invalid("A template name is required (at most 100 characters)");
        if (await templates.NameTakenAsync(caller.ClientId, name, template.Id, cancellationToken)) throw PlatformException.Conflict($"There is already a template {name}");
        SigningWorkflow? workflow = null;
        if (request.WorkflowId is not null && SignatureText.Clean(request.WorkflowId, 100) is { } workflowId)
        {
            workflow = await workflows.GetVisibleAsync(workflowId, caller.ClientId, cancellationToken) ?? throw PlatformException.Invalid("The workflow was not found");
            if (workflow.Kind != SignatureRequestKinds.Signing) throw PlatformException.Invalid($"{workflow.Name} is an approval workflow");
            template.WorkflowId = workflow.Id;
        }
        else if (request.WorkflowId is not null)
        {
            template.WorkflowId = null;
        }

        if (request.Signers is { } signers)
        {
            // Checked like the form (users must exist), without requiring every row.
            var checkedSigners = await screens.SignersAsync(signers, null, false, false, cancellationToken);
            template.Signers = checkedSigners.Select(s => new TemplateSigner
            {
                Order = s.Order, Name = s.Name is "" ? null : s.Name, Email = s.Email, Type = s.Type, Principal = s.Principal is "" ? null : s.Principal, RoleLabel = s.RoleLabel
            }).ToList();
        }

        if (request.Fields is < 1 or > 500) throw PlatformException.Invalid("Fields is 1 to 500");
        template.Fields = request.Fields ?? template.Fields;
        template.DocumentType = request.DocumentType is null ? template.DocumentType : SignatureText.Clean(request.DocumentType, 60);
        template.Status = request.Status is null ? template.Status ?? SigningWorkflowStatus.Active
            : SigningWorkflowStatus.All.FirstOrDefault(s => s.Equals(request.Status.Trim(), StringComparison.OrdinalIgnoreCase)) ?? throw PlatformException.Invalid("Status is Active or Inactive");
        template.Name = name;
        template.Description = request.Description is null ? template.Description : SignatureText.Clean(request.Description, 500);
        template.Module = request.Module is null ? template.Module : SignatureText.Clean(request.Module, 80);
        template.Title = request.Title is null ? template.Title : SignatureText.Clean(request.Title, 150);
        template.Message = request.Message is null ? template.Message : SignatureText.Clean(request.Message, 1000);
        template.DocumentId = request.DocumentId is null ? template.DocumentId : SignatureText.Clean(request.DocumentId, 100);
        template.DocumentName = request.DocumentName is null ? template.DocumentName : SignatureText.Clean(request.DocumentName, 200);
        template.UpdatedAt = DateTime.UtcNow;
        template.UpdatedBy = caller.Actor.Name;
    }

    /// <summary>
    /// Signer Management: everyone asked to sign (signing and approval requests), with their counts — still to sign
    /// (their turn), signed, declined — and when they last acted.
    /// </summary>
    private static Task<IResult> SignersAsync(
        string? search, int? page, int? pageSize, HttpContext context, SignatureRequestRepository requests, SignerContactRepository contacts, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = await RecentAsync(requests, caller.ClientId, cancellationToken);
            var known = (await contacts.ListAsync(caller.ClientId, cancellationToken)).ToDictionary(c => c.Email);
            var asked = all.Where(r => r.Status != SignatureRequestStatus.Draft)
                .SelectMany(r => r.Signers.Select(s => (Request: r, Signer: s)))
                .Where(x => x.Signer.Keys.Count > 0)
                .GroupBy(x => x.Signer.Type + "|" + x.Signer.Keys.Order(StringComparer.Ordinal).First())
                .Select(g =>
                {
                    var last = g.OrderByDescending(x => x.Request.CreatedAt).First().Signer;
                    var signed = g.Where(x => x.Signer.Status == RequestSignerStatus.Signed).ToList();
                    var contact = last.Email is { } email ? known.GetValueOrDefault(email.ToLowerInvariant()) : null;
                    return new SignerRow(g.Key, last.Name, last.Email, last.Type, last.Principal, contact?.Id, contact?.Organisation, contact?.Role ?? last.RoleLabel,
                        contact?.VerifiedAt is not null, contact?.VerifiedBy, contact?.VerifiedAt)
                    {
                        Requests = g.Count(),
                        Pending = g.Count(x => x.Signer.Status == RequestSignerStatus.Pending),
                        Waiting = g.Count(x => x.Signer.Status == RequestSignerStatus.Waiting),
                        Signed = signed.Count,
                        Declined = g.Count(x => x.Signer.Status == RequestSignerStatus.Declined),
                        AverageHoursToSign = signed.Count == 0 ? (double?)null
                            : Math.Round(signed.Average(x => ((x.Signer.ActedAt ?? x.Request.RequestedAt) - (x.Request.SentAt ?? x.Request.RequestedAt)).TotalHours), 1),
                        LastActedAt = g.Max(x => x.Signer.ActedAt)
                    };
                })
                .ToList();
            var emails = asked.Select(s => s.Email?.ToLowerInvariant()).ToHashSet();
            var rows = asked.Concat(known.Values.Where(c => !emails.Contains(c.Email))
                    .Select(c => new SignerRow("Contact|" + c.Id, c.Name, c.Email, "Contact", null, c.Id, c.Organisation, c.Role, c.VerifiedAt is not null, c.VerifiedBy, c.VerifiedAt)))
                .Where(s => search is null || $"{s.Name} {s.Email} {s.Principal} {s.Organisation}".Contains(search.Trim(), StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(s => s.Pending).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var (p, size, skip) = SignaturePaging.Of(page, pageSize, 10);
            return Results.Ok(SignaturePaging.Page(rows.Skip(skip).Take(size), rows.Count, p, size));
        }, A360Actions.View);

    /// <summary>The requests of one signer (key from GET /signers).</summary>
    private static Task<IResult> SignerRequestsAsync(
        string? key, HttpContext context, SignatureRequestRepository requests, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (SignatureText.Clean(key, 300)?.Split('|', 2) is not [var type, var signerKey]) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Key"] = ["Give the signer's key"] });
            var all = await RecentAsync(requests, caller.ClientId, cancellationToken);
            return Results.Ok(all.SelectMany(r => r.Signers.Where(s => s.Type == type && s.Keys.Contains(signerKey)).Select(s => new
            {
                r.Id, RequestId = r.Number, r.Kind, r.Title, r.Module, Status = SigningRequestEndpoints.Display(r), SignerStatus = s.Status, s.Order, s.RoleLabel, s.ActedAt, s.Reason,
                r.DueAt
            })));
        }, A360Actions.View);

    /// <summary>People to add as signers or approvers: active users (name and email), searched.</summary>
    private static Task<IResult> LookupAsync(
        string? search, HttpContext context, PlatformUsers users, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async _ =>
            Results.Ok((await users.SearchAsync(search, 25, cancellationToken)).Select(u => new { u.UserId, u.UserName, u.Name, u.Email, u.Role })));

    private static Task<IReadOnlyList<SignatureRequest>> RecentAsync(SignatureRequestRepository requests, string? clientId, CancellationToken cancellationToken) =>
        requests.SearchAsync(new SignatureRequestQuery(clientId, Limit: 1000), cancellationToken);
}
