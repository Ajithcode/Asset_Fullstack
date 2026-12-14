using A360.Repository.Repositories;
using A360.Repository.Transactions;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.ChecklistEngine.ReusableAcrossModules;

/// <summary>
/// Start a checklist for a module's record: by template code, or by the module's process point (Module + Context, and
/// the asset category) through the links set up in "Reusable across modules".
/// </summary>
/// <param name="StartedFor">A service starting a checklist for a person names them here.</param>
public sealed record StartChecklistCommand(
    string? TemplateCode,
    string? Module,
    string? Context,
    string? AssetCategory,
    string? RecordType,
    string? SourceId,
    string? SourceNumber,
    string? AssetId,
    string? AssetCode,
    string? Title,
    string? Link,
    string? AssignedTo,
    DateTime? DueAt,
    string? StartedFor,
    string? ClientId,
    string? TenantId);

public sealed record StartChecklistResult(ChecklistRun Run, bool Created, ChecklistBinding? Binding);

public sealed record ChecklistAnswer(string? ItemKey, string? Answer, bool? NotApplicable, string? Remarks, List<string>? Attachments);

/// <summary>Why a checklist can't be completed yet; <see cref="ItemKey"/> is null for the checklist as a whole.</summary>
public sealed record ChecklistProblem(string? ItemKey, string Message);

public sealed record SubmitChecklistResult(ChecklistRun? Run, IReadOnlyList<ChecklistProblem> Problems);

/// <summary>
/// Runs checklists for any module. A checklist copies its template version's items when it starts, takes answers
/// (each judged at once: Pass / Fail / Recorded), and on submit checks that required items, remarks, photos and the
/// signature are there, then scores it, sets Pass / Fail, lists follow-ups for failed items and notifies on a failure.
/// Saves are conditional on the checklist's revision, so two people can't overwrite each other.
/// </summary>
public sealed class ChecklistRunner(
    IMongoClient client,
    ChecklistTemplateRepository templates,
    ChecklistTemplateVersionRepository versions,
    ChecklistBindingRepository bindings,
    ChecklistRunRepository runs,
    ChecklistNumbers numbers,
    ChecklistNotifier notifier,
    TimeProvider? clock = null)
{
    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    public async Task<StartChecklistResult> StartAsync(StartChecklistCommand command, PlatformActor actor, CancellationToken cancellationToken)
    {
        ChecklistBinding? binding = null;
        ChecklistTemplate template;
        if (Clean(command.TemplateCode) is { } code)
        {
            template = await templates.GetByCodeAsync(code, command.ClientId, cancellationToken)
                       ?? throw PlatformException.NotFound($"There is no checklist template {code}.");
        }
        else if (Clean(command.Module) is { } module && Clean(command.Context) is { } context)
        {
            binding = await bindings.ResolveAsync(module, context, Clean(command.AssetCategory), command.ClientId, cancellationToken)
                      ?? throw PlatformException.NotFound($"No checklist is linked to {module} › {context}"
                                                         + (Clean(command.AssetCategory) is { } category ? $" for {category}." : "."));
            template = await templates.GetVisibleAsync(binding.TemplateId, command.ClientId, cancellationToken)
                       ?? throw PlatformException.Conflict($"The template linked to {module} › {context} ({binding.TemplateCode}) no longer exists.");
        }
        else
        {
            throw PlatformException.Invalid("Give TemplateCode, or Module and Context.");
        }

        if (template.Status != ChecklistTemplateStatus.Published || template.PublishedVersion is not { } versionNumber)
        {
            throw PlatformException.Conflict($"Template {template.Code} is {template.Status?.ToLowerInvariant() ?? "not published"}; only published templates can be used.");
        }

        var version = await versions.GetAsync(template.Id, versionNumber, cancellationToken)
                      ?? throw PlatformException.Conflict($"Version {versionNumber} of template {template.Code} is missing.");
        var sourceModule = Clean(command.Module);
        var sourceId = Clean(command.SourceId);
        if (sourceId is not null && sourceModule is not null
            && await runs.FindOpenAsync(command.ClientId, sourceModule, sourceId, template.Code, cancellationToken) is { } open)
        {
            return new StartChecklistResult(open, false, binding);
        }

        var starter = actor.IsService ? Clean(command.StartedFor) ?? actor.Name : actor.Name;
        var assignee = Clean(command.AssignedTo);
        var participants = (actor.IsService ? [] : actor.Keys)
            .Concat(new[] { actor.IsService ? Clean(command.StartedFor) : null, assignee }.Where(k => k is not null).Select(k => k!.ToLowerInvariant()))
            .Distinct().ToList();

        try
        {
            var run = await MongoTransactions.RunAsync(client, async token =>
            {
                var now = Now();
                var run = new ChecklistRun
                {
                    Id = MongoObjectId.Create(),
                    Number = await numbers.RunAsync(command.ClientId, token),
                    TemplateId = template.Id,
                    TemplateCode = version.Code,
                    TemplateName = version.Name,
                    Version = version.Version,
                    Settings = ChecklistTemplateContentRules.Copy(version.Content.Settings),
                    SourceModule = sourceModule,
                    Context = Clean(command.Context),
                    RecordType = Clean(command.RecordType),
                    SourceId = sourceId,
                    SourceNumber = Clean(command.SourceNumber),
                    AssetId = Clean(command.AssetId),
                    AssetCode = Clean(command.AssetCode),
                    AssetCategory = Clean(command.AssetCategory),
                    Title = Clean(command.Title) ?? version.Name,
                    Link = Clean(command.Link),
                    AssignedTo = assignee,
                    DueAt = command.DueAt?.ToUniversalTime(),
                    StartedBy = starter,
                    ParticipantKeys = participants,
                    StartedAt = now,
                    Items = version.Content.AllItems().Select(x => new ChecklistRunItem
                    {
                        Key = x.Item.Key, SectionKey = x.Section.Key, SectionTitle = x.Section.Title, LibraryItemCode = x.Item.LibraryItemCode,
                        Definition = ChecklistTemplateContentRules.Copy(x.Item.Definition!)
                    }).ToList(),
                    Status = ChecklistRunStatus.InProgress,
                    Revision = 1,
                    ClientId = command.ClientId,
                    TenantId = command.TenantId,
                    CreatedAt = now,
                    CreatedBy = actor.Name,
                    UpdatedAt = now,
                    UpdatedBy = actor.Name
                };
                await runs.CreateAsync(run, token);
                return run;
            }, cancellationToken);
            return new StartChecklistResult(run, true, binding);
        }
        catch (MongoException exception) when (sourceId is not null && sourceModule is not null && IsDuplicateKey(exception))
        {
            // Started for the same record at the same moment by someone else: theirs is the checklist.
            var existing = await runs.FindOpenAsync(command.ClientId, sourceModule, sourceId, template.Code, cancellationToken);
            if (existing is null)
            {
                throw;
            }

            return new StartChecklistResult(existing, false, binding);
        }
    }

    /// <summary>Records answers (any number, in any order) on a checklist in progress.</summary>
    /// <param name="expectedRevision">The revision the person's screen shows; a newer save by someone else gives 409.</param>
    public async Task<ChecklistRun> SaveAnswersAsync(
        string runId, IReadOnlyCollection<ChecklistAnswer> answers, long? expectedRevision, PlatformActor actor, bool canManage, string? clientId,
        CancellationToken cancellationToken)
    {
        var run = await OpenRunAsync(runId, actor, canManage, clientId, cancellationToken);
        if (expectedRevision is { } expected && expected != run.Revision)
        {
            throw PlatformException.Conflict($"{run.Number} was changed by {run.UpdatedBy} meanwhile; reload it.");
        }

        var revision = run.Revision;
        Apply(run, answers, actor, Now());
        await SaveAsync(run, revision, actor, cancellationToken);
        return run;
    }

    /// <summary>
    /// Completes a checklist: applies any last answers, and either lists what is missing (nothing is saved) or scores it,
    /// sets Pass / Fail and saves it as Completed.
    /// </summary>
    public async Task<SubmitChecklistResult> SubmitAsync(
        string runId, IReadOnlyCollection<ChecklistAnswer>? answers, string? remarks, string? signatureMediaId, long? expectedRevision,
        PlatformActor actor, bool canManage, string? clientId, CancellationToken cancellationToken)
    {
        var run = await OpenRunAsync(runId, actor, canManage, clientId, cancellationToken);
        if (expectedRevision is { } expected && expected != run.Revision)
        {
            throw PlatformException.Conflict($"{run.Number} was changed by {run.UpdatedBy} meanwhile; reload it.");
        }

        var now = Now();
        var revision = run.Revision;
        Apply(run, answers ?? [], actor, now);

        var problems = Missing(run, signatureMediaId, actor);
        if (problems.Count > 0)
        {
            return new SubmitChecklistResult(null, problems);
        }

        Score(run);
        run.Remarks = Clean(remarks);
        if (run.Settings.SignatureRequired)
        {
            run.Signature = new ChecklistSignature { SignedBy = actor.Name, SignedAt = now, MediaId = Clean(signatureMediaId) };
        }

        run.FollowUps = run.Items
            .Where(i => i.Outcome == ChecklistItemOutcomes.Fail && i.Definition.FailureAction is not (ChecklistFailureActions.None or ChecklistFailureActions.Notify))
            .Select(i => new ChecklistFollowUp { ItemKey = i.Key, ItemText = i.Definition.Text, Action = i.Definition.FailureAction, Critical = i.Definition.Critical })
            .ToList();
        run.Status = ChecklistRunStatus.Completed;
        run.CompletedBy = actor.Name;
        run.CompletedAt = now;

        await MongoTransactions.RunAsync(client, async token =>
        {
            await SaveAsync(run, revision, actor, token);
            if (run.Result == ChecklistResults.Fail)
            {
                await notifier.FailedAsync(run, token);
            }
        }, cancellationToken);
        return new SubmitChecklistResult(run, []);
    }

    public async Task<ChecklistRun> CancelAsync(string runId, string reason, PlatformActor actor, bool canManage, string? clientId, CancellationToken cancellationToken)
    {
        var run = await OpenRunAsync(runId, actor, canManage, clientId, cancellationToken);
        var revision = run.Revision;
        run.Status = ChecklistRunStatus.Cancelled;
        run.Remarks = reason;
        run.CompletedBy = actor.Name;
        run.CompletedAt = Now();
        await SaveAsync(run, revision, actor, cancellationToken);
        return run;
    }

    /// <summary>Marks a failed item's follow-up handled (e.g. by Maintenance once its work order exists).</summary>
    public async Task<ChecklistRun> CompleteFollowUpAsync(
        string runId, string itemKey, string? reference, PlatformActor actor, string? clientId, CancellationToken cancellationToken)
    {
        var run = await runs.GetVisibleAsync(runId, clientId, cancellationToken) ?? throw PlatformException.NotFound("Checklist not found.");
        var followUp = run.FollowUps.FirstOrDefault(f => f.ItemKey.Equals(itemKey.Trim(), StringComparison.OrdinalIgnoreCase))
                       ?? throw PlatformException.NotFound($"{run.Number} has no follow-up for item {itemKey}.");
        if (followUp.Status == ChecklistFollowUpStatus.Done)
        {
            return run;
        }

        var revision = run.Revision;
        followUp.Status = ChecklistFollowUpStatus.Done;
        followUp.Reference = Clean(reference);
        followUp.HandledBy = actor.Name;
        followUp.HandledAt = Now();
        await SaveAsync(run, revision, actor, cancellationToken);
        return run;
    }

    /// <summary>The person may fill in this checklist: they started it or it is assigned to them (or they manage checklists).</summary>
    public static bool CanFill(ChecklistRun run, PlatformActor actor, bool canManage) =>
        canManage || actor.FullAccess || run.ParticipantKeys.Intersect(actor.Keys, StringComparer.OrdinalIgnoreCase).Any();

    private async Task<ChecklistRun> OpenRunAsync(string runId, PlatformActor actor, bool canManage, string? clientId, CancellationToken cancellationToken)
    {
        var run = await runs.GetVisibleAsync(runId, clientId, cancellationToken) ?? throw PlatformException.NotFound("Checklist not found.");
        if (!CanFill(run, actor, canManage))
        {
            throw PlatformException.Forbidden($"{run.Number} isn't yours to fill in.");
        }

        return run.Status == ChecklistRunStatus.InProgress
            ? run
            : throw PlatformException.Conflict($"{run.Number} is already {run.Status?.ToLowerInvariant()}.");
    }

    private static void Apply(ChecklistRun run, IReadOnlyCollection<ChecklistAnswer> answers, PlatformActor actor, DateTime now)
    {
        foreach (var answer in answers)
        {
            var item = run.Items.FirstOrDefault(i => i.Key.Equals(answer.ItemKey?.Trim(), StringComparison.OrdinalIgnoreCase))
                       ?? throw PlatformException.Invalid($"{run.Number} has no item \"{answer.ItemKey}\".");
            var attachments = (answer.Attachments ?? item.Attachments).Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim()).Distinct().Take(20).ToList();
            var (value, outcome) = ChecklistItemRules.Judge(item.Definition, answer.Answer, answer.NotApplicable == true, attachments);
            if (answer.Remarks?.Length > 2000)
            {
                throw PlatformException.Invalid($"Remarks on \"{item.Definition.Text}\" are at most 2000 characters.");
            }

            item.Answer = value;
            item.NotApplicable = outcome == ChecklistItemOutcomes.NotApplicable;
            item.Outcome = outcome;
            item.Attachments = attachments;
            item.Remarks = answer.Remarks is null ? item.Remarks : Clean(answer.Remarks);
            item.AnsweredBy = outcome is null ? null : actor.Name;
            item.AnsweredAt = outcome is null ? null : now;
        }
    }

    private static List<ChecklistProblem> Missing(ChecklistRun run, string? signatureMediaId, PlatformActor actor)
    {
        var problems = new List<ChecklistProblem>();
        foreach (var item in run.Items)
        {
            var d = item.Definition;
            if (d.Required && item.Outcome is null)
            {
                problems.Add(new(item.Key, $"\"{d.Text}\" needs an answer."));
            }
            else if (item.Outcome == ChecklistItemOutcomes.Fail)
            {
                if (d.RequireRemarksOnFail && string.IsNullOrWhiteSpace(item.Remarks)) problems.Add(new(item.Key, $"Say what is wrong with \"{d.Text}\" (remarks)."));
                if (d.RequirePhotoOnFail && item.Attachments.Count == 0) problems.Add(new(item.Key, $"Add a photo for the failed \"{d.Text}\"."));
            }
        }

        if (run.Settings.SignatureRequired && actor.IsService && string.IsNullOrWhiteSpace(signatureMediaId))
        {
            problems.Add(new(null, "This checklist must be signed by the person completing it."));
        }

        return problems;
    }

    /// <summary>
    /// Score = weight of passed items ÷ weight of items that passed or failed (not applicable and record-only items
    /// count neither way). Result: a failed critical item fails it when the template says so; otherwise Weighted
    /// scoring passes at the pass percent, and no scoring passes only when nothing failed.
    /// </summary>
    public static void Score(ChecklistRun run)
    {
        var judged = run.Items.Where(i => i.Outcome is ChecklistItemOutcomes.Pass or ChecklistItemOutcomes.Fail).ToList();
        var total = judged.Sum(i => i.Definition.Weight);
        run.Score = total > 0 ? Math.Round(100 * judged.Where(i => i.Outcome == ChecklistItemOutcomes.Pass).Sum(i => i.Definition.Weight) / total, 1) : 100;
        run.FailedCount = judged.Count(i => i.Outcome == ChecklistItemOutcomes.Fail);
        run.CriticalFailedCount = judged.Count(i => i.Outcome == ChecklistItemOutcomes.Fail && i.Definition.Critical);

        var settings = run.Settings;
        run.Result = settings.CriticalFailureFails && run.CriticalFailedCount > 0 ? ChecklistResults.Fail
            : settings.ScoringMethod == ChecklistScoringMethods.Weighted ? (run.Score >= settings.PassPercent ? ChecklistResults.Pass : ChecklistResults.Fail)
            : run.FailedCount == 0 ? ChecklistResults.Pass : ChecklistResults.Fail;
    }

    private async Task SaveAsync(ChecklistRun run, long expectedRevision, PlatformActor actor, CancellationToken cancellationToken)
    {
        run.Revision = expectedRevision + 1;
        run.UpdatedAt = Now();
        run.UpdatedBy = actor.Name;
        if (!await runs.ReplaceIfRevisionAsync(run, expectedRevision, cancellationToken))
        {
            throw PlatformException.Conflict($"{run.Number} was changed by someone else at the same time; reload it.");
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool IsDuplicateKey(MongoException exception) =>
        exception is MongoWriteException { WriteError.Category: ServerErrorCategory.DuplicateKey }
        || (exception is MongoCommandException command && command.Code == 11000);
}
