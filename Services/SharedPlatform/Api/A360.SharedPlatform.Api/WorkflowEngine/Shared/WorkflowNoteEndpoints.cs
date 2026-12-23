using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;
using A360.SharedPlatform.Api.DocumentEngine.DocumentStorage;
using A360.SharedPlatform.Api.DocumentEngine.Shared;
using A360.SharedPlatform.Repository.DocumentEngine.DocumentStorage;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.WorkflowEngine.Shared;

public sealed record AddWorkflowCommentRequest(string? Text);

public sealed record WorkflowFileProblem(string FileName, string Error);

/// <summary>
/// Comments and files of workflow runs (instances/{id}/…) and tasks created by hand (task-instances/{id}/…). Whoever may
/// see the record may read and add; a file is removed by who added it, or with the edit permission.
/// </summary>
public static class WorkflowNoteEndpoints
{
    public const int MaxAttachments = 50;
    public const int MaxComments = 500;

    /// <summary>The record as the caller may see it; null when there is none (or not for them).</summary>
    private sealed record Notes(
        string Entity, string Id, string Label, List<WorkflowAttachment> Attachments, List<WorkflowComment> Comments,
        Func<WorkflowComment, Task<bool>> AddComment, Func<List<WorkflowAttachment>, Task<bool>> AddFiles, Func<string, Task<bool>> RemoveFile);

    private delegate Task<Notes?> Finder(string id, PlatformCaller caller, IServiceProvider services, CancellationToken cancellationToken);

    public static void MapWorkflowNoteEndpoints(this IEndpointRouteBuilder routes, long maxRequestBytes)
    {
        Map(routes, "/api/workflow-engine/instances/{id}", "WorkflowInstance", RunAsync, maxRequestBytes);
        Map(routes, "/api/workflow-engine/task-instances/{id}", "WorkflowTaskInstance", TaskAsync, maxRequestBytes);
    }

    private static void Map(IEndpointRouteBuilder routes, string path, string name, Finder find, long maxRequestBytes)
    {
        var group = routes.MapGroup(path).WithTags("Workflow Engine · Comments & Files");
        group.MapPost("/comments", (string id, AddWorkflowCommentRequest request, HttpContext context, ICurrentUserAccessor user, ICallerAccessProvider access, CancellationToken token) =>
            WithAsync(find, id, context, user, access, token, async (notes, caller) =>
            {
                var text = request.Text?.Trim();
                if (string.IsNullOrEmpty(text) || text.Length > 2000) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Text"] = ["Write a comment (at most 2000 characters)"] });
                if (notes.Comments.Count >= MaxComments) return Results.Conflict(new { message = $"{notes.Label} already has {MaxComments} comments." });
                var comment = new WorkflowComment { At = DateTime.UtcNow, By = caller.Actor.Name, Text = text };
                return await notes.AddComment(comment) ? Results.Json(comment, statusCode: StatusCodes.Status201Created) : Results.NotFound();
            })).WithName($"Add{name}Comment");
        group.MapPost("/attachments", (string id, HttpContext context, ICurrentUserAccessor user, ICallerAccessProvider access, CancellationToken token) =>
                WithAsync(find, id, context, user, access, token, (notes, caller) => UploadAsync(notes, caller, context, token)))
            .WithName($"Add{name}Attachments").DisableAntiforgery().WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(maxRequestBytes));
        group.MapGet("/attachments/{fileId}", (string id, string fileId, HttpContext context, DocumentFileStore files, ICurrentUserAccessor user, ICallerAccessProvider access, CancellationToken token) =>
            WithAsync(find, id, context, user, access, token, async (notes, _) =>
            {
                if (notes.Attachments.FirstOrDefault(a => a.Id == fileId) is not { } file || await files.OpenAsync(file.Id, token) is not { } content) return Results.NotFound();
                context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                context.Response.Headers["Cache-Control"] = "private, no-store";
                return Results.File(content, file.ContentType, file.Name);
            })).WithName($"Download{name}Attachment");
        group.MapDelete("/attachments/{fileId}", (string id, string fileId, HttpContext context, DocumentFileStore files, IEventLogger events, ICurrentUserAccessor user, ICallerAccessProvider access, CancellationToken token) =>
            WithAsync(find, id, context, user, access, token, async (notes, caller) =>
            {
                if (notes.Attachments.FirstOrDefault(a => a.Id == fileId) is not { } file) return Results.NotFound();
                if (file.By != caller.Actor.Name && !caller.Allows(A360Actions.Edit)) return PlatformAccess.Forbidden($"{file.Name} was added by {file.By}; only they, or someone allowed to edit workflows, can remove it.");
                if (!await notes.RemoveFile(file.Id)) return Results.NotFound();
                await files.DeleteAsync(file.Id, CancellationToken.None);
                await events.LogAsync(notes.Entity, notes.Id, $"{notes.Label}: {file.Name} removed", EventActionUpdated, token);
                return Results.NoContent();
            })).WithName($"Remove{name}Attachment");
    }

    private const string EventActionUpdated = A360.Domain.Entities.EventAction.Updated;

    private static Task<IResult> WithAsync(
        Finder find, string id, HttpContext context, ICurrentUserAccessor user, ICallerAccessProvider access, CancellationToken token, Func<Notes, PlatformCaller, Task<IResult>> body) =>
        PlatformAccess.RunAsync(context, user, access, token, async caller =>
            await find(id, caller, context.RequestServices, token) is { } notes ? await body(notes, caller) : Results.NotFound());

    /// <summary>Every file of the form; the ones that aren't accepted are listed with the reason.</summary>
    private static async Task<IResult> UploadAsync(Notes notes, PlatformCaller caller, HttpContext context, CancellationToken token)
    {
        var storage = context.RequestServices.GetRequiredService<DocumentStorageService>();
        var settings = context.RequestServices.GetRequiredService<DocumentEngineSettings>();
        if (!context.Request.HasFormContentType) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Files"] = ["Send the files as multipart/form-data"] });
        var files = (await context.Request.ReadFormAsync(token)).Files;
        if (files.Count == 0) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Files"] = ["Choose a file"] });
        if (files.Count > settings.MaxFilesPerUpload) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Files"] = [$"At most {settings.MaxFilesPerUpload} files at a time"] });
        if (notes.Attachments.Count + files.Count > MaxAttachments) return Results.Conflict(new { message = $"{notes.Label} can have at most {MaxAttachments} files." });

        var added = new List<WorkflowAttachment>();
        var failed = new List<WorkflowFileProblem>();
        foreach (var file in files)
        {
            var name = DocumentText.FileName(file.FileName);
            try
            {
                await using var content = file.OpenReadStream();
                var stored = await storage.StoreAsync(content, name, caller.ClientId, token);
                added.Add(new WorkflowAttachment
                {
                    Id = stored.Id, Name = name, ContentType = DocumentText.ContentType(name), Size = stored.Size, By = caller.Actor.Name, At = DateTime.UtcNow
                });
            }
            catch (PlatformException refusal)
            {
                failed.Add(new WorkflowFileProblem(name, refusal.Message));
            }
        }

        if (added.Count > 0 && !await notes.AddFiles(added))
        {
            foreach (var file in added) await context.RequestServices.GetRequiredService<DocumentFileStore>().DeleteAsync(file.Id, CancellationToken.None);
            return Results.NotFound();
        }

        return added.Count > 0
            ? Results.Json(new { Added = added, Failed = failed }, statusCode: StatusCodes.Status201Created)
            : Results.BadRequest(new { message = string.Join(" ", failed.Select(f => $"{f.FileName}: {f.Error}.")), Failed = failed });
    }

    private static async Task<Notes?> RunAsync(string id, PlatformCaller caller, IServiceProvider services, CancellationToken token)
    {
        var instances = services.GetRequiredService<WorkflowInstanceRepository>();
        if (await instances.GetVisibleAsync(id, caller.ClientId, token) is not { } run) return null;
        if (!caller.Allows(A360Actions.View) && !caller.Actor.IsRequesterOf(run.StartedByKeys))
        {
            var tasks = await services.GetRequiredService<WorkflowTaskRepository>().ForInstanceAsync(run.Id, token);
            var delegated = await services.GetRequiredService<WorkflowDelegations>().ForAsync(caller.Actor, caller.ClientId, token);
            if (!tasks.Any(t => caller.Actor.IsAssignee(t) || delegated.Any(d => d.Covers(t)))) return null;
        }

        var u = Builders<WorkflowInstance>.Update;
        return new Notes("WorkflowInstance", run.Id, run.Number, run.Attachments, run.Comments,
            c => instances.ChangeNotesAsync(run.Id, u.Push(x => x.Comments, c), token),
            f => instances.ChangeNotesAsync(run.Id, u.PushEach(x => x.Attachments, f), token),
            f => instances.ChangeNotesAsync(run.Id, u.PullFilter(x => x.Attachments, a => a.Id == f), token));
    }

    private static async Task<Notes?> TaskAsync(string id, PlatformCaller caller, IServiceProvider services, CancellationToken token)
    {
        var tasks = services.GetRequiredService<WorkflowTaskInstanceRepository>();
        if (await tasks.GetVisibleAsync(id, caller.ClientId, token) is not { } task
            || !(caller.Allows(A360Actions.View) || WorkflowTaskInstanceService.IsAssignee(task, caller.Actor))) return null;
        var u = Builders<WorkflowTaskInstance>.Update;
        return new Notes("WorkflowTaskInstance", task.Id, task.Number, task.Attachments, task.Comments,
            c => tasks.ChangeNotesAsync(task.Id, u.Push(x => x.Comments, c), token),
            f => tasks.ChangeNotesAsync(task.Id, u.PushEach(x => x.Attachments, f), token),
            f => tasks.ChangeNotesAsync(task.Id, u.PullFilter(x => x.Attachments, a => a.Id == f), token));
    }
}
