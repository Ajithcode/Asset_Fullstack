using System.Globalization;
using MongoDB.Bson;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Sequences;
using A360.ReportAnalytics.Api.Analytics.Pages;
using A360.ReportAnalytics.Api.Contracts;
using A360.ReportAnalytics.Api.DataExport;
using A360.ReportAnalytics.Api.Scheduling;
using A360.ReportAnalytics.Domain.Entities;
using A360.ReportAnalytics.Repository.Repositories;
using static A360.ReportAnalytics.Api.Endpoints.AnalyticsPageEndpoints;

namespace A360.ReportAnalytics.Api.Endpoints;

public sealed record ExportFilterDto(string? Field, string? Operator, string? Value);

/// <summary>The Export Builder's draft. SaveAsDraft keeps it without scheduling it; only the name and dataset must then be right.</summary>
public sealed record SaveExportJobRequest(
    string? Name, string? DatasetId, string? Format, List<string>? Fields, List<ExportFilterDto>? Filters, string? Delivery, string? Target, string? Frequency, string? Time, bool? Encrypted,
    bool SaveAsDraft = false);

public sealed record PreviewExportRequest(string? DatasetId, List<string>? Fields, List<ExportFilterDto>? Filters);

/// <summary>Secrets are not accepted: nothing on this server uses them yet, so none is stored.</summary>
public sealed record SaveConnectionRequest(string? Name, string? Type, string? BaseUrl, string? Auth);

/// <summary>Status: Draft, Paused, Running, Failed, Success or Scheduled. Times are UTC.</summary>
public sealed record ExportJobResponse(
    string Id, string Name, string Module, string DatasetId, string Format, string Delivery, string Target, string Destination, string Frequency, string Time, DateTime? LastRun, DateTime? NextRun,
    string Status, string? Owner, IReadOnlyList<string> Fields, IReadOnlyList<ExportFilterDto> Filters, bool Encrypted, double SizeGb, string? LastError);

/// <summary>Uptime is the share (%) of connection tests that passed.</summary>
public sealed record ExportConnectionResponse(
    string Id, string Name, string Type, string BaseUrl, string Auth, string Status, string? Message, double? Uptime, DateTime? LastTested, bool SecretStored, int? CertExpiresInDays,
    double? SyncDelayMin, string? Owner);

public sealed record ExportLogResponse(string Id, DateTime At, string Actor, string Action, string Resource, string Client, string Ip, string Result);

/// <summary>Per day: export runs by result, and API calls (downloads, previews, connection tests) by result.</summary>
public sealed record ExportStats(IReadOnlyList<string> Labels, IReadOnlyList<int> Success, IReadOnlyList<int> Failed, IReadOnlyList<int> ApiOk, IReadOnlyList<int> ApiFailed);

public static class DataExportEndpoints
{
    private const string EntityType = "DataExportJob";
    private const int MaxName = 100;
    private const int MaxFilters = 20;
    private const int PreviewRows = 25;
    private static readonly string[] ConnectionTypes = ["REST", "OData", "JDBC"];
    private static readonly string[] ApiActions = ["Downloaded export", "Previewed data", "Tested connection"];

    public static IEndpointRouteBuilder MapDataExportEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/data-export").WithTags("Data Export / API");
        group.MapGet("/overview", OverviewAsync).WithName("GetDataExportOverview");
        group.MapGet("/datasets", DatasetsAsync).WithName("GetExportDatasets");
        group.MapPost("/datasets/preview", PreviewAsync).WithName("PreviewExportData");
        group.MapGet("/logs", async (HttpContext http, DataExportRepository exports, int? limit) => Results.Ok(await LogsAsync(http, exports, Math.Clamp(limit ?? 200, 1, 1000)))).WithName("GetExportLogs");

        group.MapGet("/jobs", async (HttpContext http, DataExportRepository exports) => Results.Ok(await JobsAsync(http, exports))).WithName("GetExportJobs");
        group.MapGet("/jobs/{id}", async (string id, HttpContext http, DataExportRepository exports) => await JobAsync(id, http, exports) is { } job ? Results.Ok(ToResponse(job)) : Results.NotFound())
            .WithName("GetExportJob");
        group.MapPost("/jobs", CreateJobAsync).WithName("CreateExportJob");
        group.MapPut("/jobs/{id}", UpdateJobAsync).WithName("UpdateExportJob");
        group.MapDelete("/jobs/{id}", DeleteJobAsync).WithName("DeleteExportJob");
        group.MapPost("/jobs/{id}/run", RunJobAsync).WithName("RunExportJob");
        group.MapPost("/jobs/{id}/pause", (string id, HttpContext http, DataExportRepository exports, IReportMailer mailer) => SetPausedAsync(id, true, http, exports, mailer)).WithName("PauseExportJob");
        group.MapPost("/jobs/{id}/resume", (string id, HttpContext http, DataExportRepository exports, IReportMailer mailer) => SetPausedAsync(id, false, http, exports, mailer)).WithName("ResumeExportJob");
        group.MapGet("/jobs/{id}/runs", RunsAsync).WithName("GetExportJobRuns");
        group.MapGet("/jobs/{id}/download", DownloadAsync).WithName("DownloadExportJob");

        group.MapGet("/connections", async (HttpContext http, DataExportRepository exports) => Results.Ok(await ConnectionsAsync(http, exports))).WithName("GetExportConnections");
        group.MapPost("/connections", CreateConnectionAsync).WithName("CreateExportConnection");
        group.MapPut("/connections/{id}", UpdateConnectionAsync).WithName("UpdateExportConnection");
        group.MapDelete("/connections/{id}", DeleteConnectionAsync).WithName("DeleteExportConnection");
        group.MapPost("/connections/{id}/test", TestConnectionAsync).WithName("TestExportConnection");
        return routes;
    }

    /// <summary>Everything the screen shows on opening.</summary>
    private static async Task<IResult> OverviewAsync(HttpContext http, DataExportRepository exports, IReportMailer mailer, IAnalyticsSourceRepository source)
    {
        var user = User(http);
        var now = DateTime.UtcNow;
        var since = now.AddDays(-31);
        var runs = await exports.RunsAsync(user?.TenantId, user?.ClientId, null, since, 20_000, http.RequestAborted);
        var logs = await exports.LogsAsync(user?.TenantId, user?.ClientId, since, 20_000, http.RequestAborted);
        return Results.Ok(new
        {
            generatedAt = now,
            jobs = await JobsAsync(http, exports),
            connections = await ConnectionsAsync(http, exports),
            logs = logs.Take(200).Select(ToResponse),
            stats7 = Stats(runs, logs, 7, now),
            stats30 = Stats(runs, logs, 30, now),
            deliveredTb = AnalyticsMath.Round(await exports.DeliveredBytesAsync(user?.TenantId, user?.ClientId, http.RequestAborted) / 1e12, 6),
            security = await SecurityAsync(source, user?.ClientId, now, http.RequestAborted),
            options = Options(mailer),
            unavailable = new[] { "Connection sync delay", "Certificate rotation" }
        });
    }

    /// <summary>
    /// Active reporting API keys and allowed addresses (Platform Services, Export / API) and active roles (Administration). A record
    /// that names no client applies to all of them.
    /// </summary>
    private static async Task<object> SecurityAsync(IAnalyticsSourceRepository source, string? clientId, DateTime now, CancellationToken ct)
    {
        var mine = new BsonDocument("client_id", new BsonDocument("$in", new BsonArray { clientId is null ? BsonNull.Value : clientId, BsonNull.Value }));
        Task<IReadOnlyList<BsonDocument>> Read(string collection, params string[] fields) => source.ReadAsync(collection, null, null, mine, fields, null, ct);
        static bool Active(BsonDocument row) => !AnalyticsMath.Has(row.Text("status"), "inactive", "revoked", "disabled");
        var keys = await Read("platform_report_api_keys", "status", "expires_at", "revoked_at");
        var settings = await Read("platform_reporting_settings", "ip_allowlist");
        var roles = await Read("administration_roles", "status");
        return new
        {
            apiKeys = keys.Count(key => Active(key) && key.Date("revoked_at") is null && !(key.Date("expires_at") <= now)),
            allowlistedIps = settings.SelectMany(row => row.GetValue("ip_allowlist", BsonNull.Value) is BsonArray list ? list.Select(ip => ip.ToString()) : []).Distinct().Count(),
            roles = roles.Count(Active)
        };
    }

    private static async Task<IResult> DatasetsAsync(HttpContext http, IAnalyticsSourceRepository source, IReportMailer mailer)
    {
        var user = User(http);
        var collections = new Dictionary<string, string[]>
        {
            ["DS-01"] = ["AssetRegistration"], ["DS-02"] = ["work_orders"], ["DS-03"] = ["inspections"], ["DS-04"] = ["inventory_stock_balances"], ["DS-05"] = ["AssetRegistration"], ["DS-06"] = ["IoTDevice"],
            ["DS-07"] = ["AssetAudit"], ["DS-08"] = ["job_masters"], ["DS-09"] = ["asset_movements"], ["DS-10"] = ["asset_contracts"], ["DS-11"] = ["work_orders", "inspections"]
        };
        var counts = new Dictionary<string, long>();
        foreach (var name in collections.Values.SelectMany(names => names).Distinct())
        {
            counts[name] = await source.CountAsync(name, user?.TenantId, user?.ClientId, http.RequestAborted);
        }

        return Results.Ok(new
        {
            // Rows are source records; a movement or contract covering several assets exports one row for each.
            datasets = ExportDatasets.All.Select(dataset => new { dataset.Id, dataset.Name, dataset.Modules, dataset.Groups, dataset.Fields, rows = collections[dataset.Id].Sum(name => counts[name]), refreshed = DateTime.UtcNow }),
            operators = new[] { "id", "text", "number", "money", "percent", "date" }.ToDictionary(type => type, ExportDatasets.OperatorsFor),
            emptyFields = ExportDatasets.EmptyFields,
            options = Options(mailer)
        });
    }

    private static object Options(IReportMailer mailer) => new
    {
        formats = ExportRules.Formats.Select(format => new { value = format, problem = ExportRules.FormatProblem(format) }),
        deliveries = ExportRules.Deliveries.Select(delivery => new { value = delivery, problem = ExportRules.DeliveryProblem(delivery, mailer) }),
        frequencies = ExportRules.Frequencies,
        timeZone = ExportSchedule.ZoneId
    };

    private static async Task<IResult> PreviewAsync(PreviewExportRequest request, HttpContext http, ExportRunner runner, DataExportRepository exports)
    {
        var errors = new Dictionary<string, string[]>();
        var (dataset, fields, filters) = ReadSelection(request.DatasetId, request.Fields, request.Filters, errors, fieldsRequired: false);
        if (dataset is null || errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var user = User(http);
        var rows = await ExportDatasets.RowsAsync(dataset, filters, runner.Context(user?.TenantId, user?.ClientId, http.RequestAborted));
        var chosen = dataset.Fields.Where(field => fields.Count == 0 || fields.Contains(field.Name)).ToList();
        await LogAsync(http, exports, "Previewed data", dataset.Name, true);
        return Results.Ok(new { fields = chosen, total = rows.Count, rows = ExportFiles.Project(chosen, rows.Take(PreviewRows)) });
    }

    // ----- Jobs -----

    private static async Task<List<ExportJobResponse>> JobsAsync(HttpContext http, DataExportRepository exports)
    {
        var user = User(http);
        return (await exports.JobsAsync(user?.TenantId, user?.ClientId, http.RequestAborted)).Select(ToResponse).ToList();
    }

    private static Task<ExportJob?> JobAsync(string id, HttpContext http, DataExportRepository exports)
    {
        var user = User(http);
        return exports.JobAsync(id, user?.TenantId, user?.ClientId, http.RequestAborted);
    }

    private static async Task<IResult> CreateJobAsync(
        SaveExportJobRequest request, HttpContext http, DataExportRepository exports, IReportMailer mailer, ISequenceGenerator sequences, IEventLogger log)
    {
        var user = User(http);
        var job = new ExportJob { TenantId = user?.TenantId, ClientId = user?.ClientId, CreatedBy = user?.UserName, CreatedAt = DateTime.UtcNow };
        if (await ApplyAsync(request, job, exports, mailer, http.RequestAborted) is { } problem)
        {
            return problem;
        }

        job.JobId = $"EXP-{await sequences.GetNextValueAsync("data_export_job", http.RequestAborted):D4}";
        await exports.CreateJobAsync(job, http.RequestAborted);
        await log.LogAsync(EntityType, job.Id, job.Name, EventAction.Created, http.RequestAborted);
        await LogAsync(http, exports, "Created export", job.Name, true);
        return Results.Created($"/api/data-export/jobs/{job.JobId}", ToResponse(job));
    }

    private static async Task<IResult> UpdateJobAsync(string id, SaveExportJobRequest request, HttpContext http, DataExportRepository exports, IReportMailer mailer, IEventLogger log)
    {
        if (await JobAsync(id, http, exports) is not { } job)
        {
            return Results.NotFound();
        }

        var paused = job.Status == "Paused";
        if (await ApplyAsync(request, job, exports, mailer, http.RequestAborted) is { } problem)
        {
            return problem;
        }

        // Editing a paused export does not start it again.
        if (paused && job.Status == "Active")
        {
            (job.Status, job.NextRunAt) = ("Paused", null);
        }

        (job.UpdatedAt, job.UpdatedBy) = (DateTime.UtcNow, User(http)?.UserName);
        if (await exports.SaveSettingsAsync(job, http.RequestAborted) is not { } saved)
        {
            return Results.NotFound();
        }

        await log.LogAsync(EntityType, job.Id, job.Name, EventAction.Updated, http.RequestAborted);
        await LogAsync(http, exports, "Updated export", job.Name, true);
        return Results.Ok(ToResponse(saved));
    }

    private static async Task<IResult> DeleteJobAsync(string id, HttpContext http, DataExportRepository exports, IEventLogger log)
    {
        if (await JobAsync(id, http, exports) is not { } job || !await exports.DeleteJobAsync(job.Id, http.RequestAborted))
        {
            return Results.NotFound();
        }

        await log.LogAsync(EntityType, job.Id, job.Name, EventAction.Deleted, http.RequestAborted);
        await LogAsync(http, exports, "Deleted export", job.Name, true);
        return Results.NoContent();
    }

    /// <summary>Runs the export now and answers when it is delivered or has failed (status and lastError say which).</summary>
    private static async Task<IResult> RunJobAsync(string id, HttpContext http, DataExportRepository exports, ExportRunner runner)
    {
        if (await JobAsync(id, http, exports) is not { } job)
        {
            return Results.NotFound();
        }

        if (job.Status == "Draft")
        {
            return Results.Conflict(new { message = "This export is a draft. Finish and save it before running it." });
        }

        if (!await exports.TryStartAsync(job, DateTime.UtcNow, null, null, http.RequestAborted))
        {
            return Results.Conflict(new { message = "This export is already running." });
        }

        // Not tied to the request: a closed browser tab must not cut a delivery in half.
        var run = await runner.RunAsync(job, User(http)?.UserName ?? "Unknown", CancellationToken.None);
        await LogAsync(http, exports, "Ran export", job.Name, run.Result == "Success");
        return await JobAsync(id, http, exports) is { } done ? Results.Ok(ToResponse(done)) : Results.NotFound();
    }

    private static async Task<IResult> SetPausedAsync(string id, bool pause, HttpContext http, DataExportRepository exports, IReportMailer mailer)
    {
        if (await JobAsync(id, http, exports) is not { } job)
        {
            return Results.NotFound();
        }

        if (job.Status != (pause ? "Active" : "Paused"))
        {
            return Results.Conflict(new { message = pause ? "Only an active export can be paused." : "This export is not paused." });
        }

        if (!pause && ExportRules.DeliveryProblem(job.Delivery, mailer) is { } problem)
        {
            return Results.Conflict(new { message = problem });
        }

        (job.Status, job.NextRunAt) = pause ? ("Paused", null) : ("Active", ExportSchedule.Next(job.Frequency, job.Time, DateTime.UtcNow));
        (job.UpdatedAt, job.UpdatedBy) = (DateTime.UtcNow, User(http)?.UserName);
        var saved = await exports.SaveSettingsAsync(job, http.RequestAborted);
        await LogAsync(http, exports, pause ? "Paused export" : "Resumed export", job.Name, true);
        return saved is null ? Results.NotFound() : Results.Ok(ToResponse(saved));
    }

    private static async Task<IResult> RunsAsync(string id, HttpContext http, DataExportRepository exports)
    {
        if (await JobAsync(id, http, exports) is not { } job)
        {
            return Results.NotFound();
        }

        return Results.Ok((await exports.RunsAsync(job.TenantId, job.ClientId, job.JobId, null, 100, http.RequestAborted))
            .Select(run => new { run.Id, run.StartedAt, run.FinishedAt, run.Result, run.Error, run.Rows, run.SizeBytes, run.Trigger }));
    }

    /// <summary>The export's file, built from the data as it is now. Works for every saved export, whatever its delivery.</summary>
    private static async Task<IResult> DownloadAsync(string id, HttpContext http, DataExportRepository exports, ExportRunner runner)
    {
        if (await JobAsync(id, http, exports) is not { } job)
        {
            return Results.NotFound();
        }

        try
        {
            var (file, _) = await runner.BuildAsync(job, http.RequestAborted);
            await LogAsync(http, exports, "Downloaded export", job.Name, true);
            return Results.File(file.Content, file.ContentType, file.FileName);
        }
        catch (InvalidOperationException exception)
        {
            await LogAsync(http, exports, "Downloaded export", job.Name, false);
            return Results.Conflict(new { message = exception.Message });
        }
    }

    private static async Task<IResult?> ApplyAsync(SaveExportJobRequest request, ExportJob job, DataExportRepository exports, IReportMailer mailer, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var name = CheckName(request.Name, errors);
        if (name.Length > 0 && (await exports.JobsAsync(job.TenantId, job.ClientId, ct)).Any(other => other.Id != job.Id && AnalyticsPageContext.Same(other.Name, name)))
        {
            errors["Name"] = ["An export with this name already exists"];
        }

        string Pick(string field, string? value, string[] allowed)
        {
            var match = allowed.FirstOrDefault(option => string.Equals(option, value?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match is null && !(request.SaveAsDraft && string.IsNullOrWhiteSpace(value)))
            {
                errors[field] = [$"{field} must be one of: {string.Join(", ", allowed)}"];
            }

            return match ?? string.Empty;
        }

        var (dataset, fields, filters) = ReadSelection(request.DatasetId, request.Fields, request.Filters, errors, fieldsRequired: !request.SaveAsDraft);
        var format = Pick("Format", request.Format, ExportRules.Formats);
        var delivery = Pick("Delivery", request.Delivery, ExportRules.Deliveries);
        var frequency = Pick("Frequency", request.Frequency, ExportRules.Frequencies);
        var (target, time) = (request.Target?.Trim() ?? string.Empty, request.Time?.Trim() ?? string.Empty);
        if (target.Length > 2000 || time.Length > 20)
        {
            errors[target.Length > 2000 ? "Target" : "Time"] = ["This value is too long"];
        }

        if (!request.SaveAsDraft)
        {
            void Check(string field, string? problem)
            {
                if (problem is not null && !errors.ContainsKey(field))
                {
                    errors[field] = [problem];
                }
            }

            Check("Format", ExportRules.FormatProblem(format));
            Check("Delivery", ExportRules.DeliveryProblem(delivery, mailer));
            Check("Target", delivery == "Email" ? ExportRules.RecipientsProblem(target) : null);
            Check("Time", frequency.Length == 0 ? null : ExportSchedule.Problem(frequency, time));
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        (job.Name, job.DatasetId, job.Fields, job.Filters) = (name, dataset!.Id, fields, filters);
        (job.Format, job.Delivery, job.Target, job.Frequency, job.Time, job.Encrypted) = (format, delivery, target, frequency, time, request.Encrypted ?? true);
        job.Status = request.SaveAsDraft ? "Draft" : "Active";
        job.NextRunAt = request.SaveAsDraft ? null : ExportSchedule.Next(frequency, time, DateTime.UtcNow);
        return null;
    }

    private static (ExportDataset? Dataset, List<string> Fields, List<ExportFilterRule> Filters) ReadSelection(
        string? datasetId, List<string>? fields, List<ExportFilterDto>? filters, Dictionary<string, string[]> errors, bool fieldsRequired)
    {
        if (ExportDatasets.Find(datasetId) is not { } dataset)
        {
            errors["DatasetId"] = ["Choose a dataset"];
            return (null, [], []);
        }

        var chosen = (fields ?? []).Distinct().ToList();
        if (chosen.FirstOrDefault(field => dataset.Fields.All(known => known.Name != field)) is { } unknown)
        {
            errors["Fields"] = [$"'{unknown}' is not a field of {dataset.Name}"];
        }
        else if (chosen.Count == 0 && fieldsRequired)
        {
            errors["Fields"] = ["Choose at least one field"];
        }

        var rules = (filters ?? []).Select(filter => new ExportFilterRule { Field = filter.Field ?? string.Empty, Operator = filter.Operator ?? string.Empty, Value = filter.Value?.Trim() ?? string.Empty }).ToList();
        if (rules.Count > MaxFilters)
        {
            errors["Filters"] = [$"Use at most {MaxFilters} filters"];
        }
        else if (rules.Select(rule => ExportDatasets.FilterProblem(dataset, rule)).OfType<string>().ToArray() is { Length: > 0 } problems)
        {
            errors["Filters"] = problems;
        }

        return (dataset, chosen, rules);
    }

    // ----- Connections -----

    private static async Task<List<ExportConnectionResponse>> ConnectionsAsync(HttpContext http, DataExportRepository exports)
    {
        var user = User(http);
        return (await exports.ConnectionsAsync(user?.TenantId, user?.ClientId, http.RequestAborted)).Select(ToResponse).ToList();
    }

    private static async Task<ExportConnection?> ConnectionAsync(string id, HttpContext http, DataExportRepository exports)
    {
        var user = User(http);
        return (await exports.ConnectionsAsync(user?.TenantId, user?.ClientId, http.RequestAborted)).FirstOrDefault(row => row.ConnectionId == id);
    }

    private static async Task<IResult> CreateConnectionAsync(SaveConnectionRequest request, HttpContext http, DataExportRepository exports, ISequenceGenerator sequences)
    {
        var user = User(http);
        var connection = new ExportConnection { TenantId = user?.TenantId, ClientId = user?.ClientId, CreatedBy = user?.UserName, CreatedAt = DateTime.UtcNow, Status = "Active" };
        if (await ApplyAsync(request, connection, http, exports) is { } problem)
        {
            return problem;
        }

        connection.ConnectionId = $"API-{await sequences.GetNextValueAsync("data_export_connection", http.RequestAborted):D4}";
        await exports.CreateConnectionAsync(connection, http.RequestAborted);
        await LogAsync(http, exports, "Added connection", connection.Name, true);
        return Results.Created($"/api/data-export/connections/{connection.ConnectionId}", ToResponse(connection));
    }

    private static async Task<IResult> UpdateConnectionAsync(string id, SaveConnectionRequest request, HttpContext http, DataExportRepository exports)
    {
        if (await ConnectionAsync(id, http, exports) is not { } connection)
        {
            return Results.NotFound();
        }

        var url = connection.BaseUrl;
        if (await ApplyAsync(request, connection, http, exports) is { } problem)
        {
            return problem;
        }

        // Results of the old address say nothing about the new one.
        if (connection.BaseUrl != url)
        {
            (connection.LastResult, connection.LastMessage, connection.LastTestedAt, connection.CertificateExpiresAt, connection.Tests, connection.TestsPassed) = (null, null, null, null, 0, 0);
        }

        (connection.UpdatedAt, connection.UpdatedBy) = (DateTime.UtcNow, User(http)?.UserName);
        await exports.SaveConnectionAsync(connection, http.RequestAborted);
        await LogAsync(http, exports, "Updated connection", connection.Name, true);
        return Results.Ok(ToResponse(connection));
    }

    private static async Task<IResult> DeleteConnectionAsync(string id, HttpContext http, DataExportRepository exports)
    {
        if (await ConnectionAsync(id, http, exports) is not { } connection || !await exports.DeleteConnectionAsync(connection.Id, http.RequestAborted))
        {
            return Results.NotFound();
        }

        await LogAsync(http, exports, "Deleted connection", connection.Name, true);
        return Results.NoContent();
    }

    private static async Task<IResult> TestConnectionAsync(string id, HttpContext http, DataExportRepository exports)
    {
        if (await ConnectionAsync(id, http, exports) is not { } connection)
        {
            return Results.NotFound();
        }

        if (connection.Type == "JDBC")
        {
            return Results.Conflict(new { message = "JDBC connections cannot be tested from this server." });
        }

        var test = await ConnectionTester.TestAsync(connection.BaseUrl, http.RequestAborted);
        (connection.LastResult, connection.LastMessage, connection.LastTestedAt) = (test.Result, test.Message, DateTime.UtcNow);
        connection.CertificateExpiresAt = test.CertificateExpiresAt ?? connection.CertificateExpiresAt;
        connection.Tests++;
        connection.TestsPassed += test.Result == "Connected" ? 1 : 0;
        await exports.SaveConnectionAsync(connection, http.RequestAborted);
        await LogAsync(http, exports, "Tested connection", connection.Name, test.Result == "Connected");
        return Results.Ok(ToResponse(connection));
    }

    private static async Task<IResult?> ApplyAsync(SaveConnectionRequest request, ExportConnection connection, HttpContext http, DataExportRepository exports)
    {
        var errors = new Dictionary<string, string[]>();
        var name = CheckName(request.Name, errors);
        if (name.Length > 0 && (await exports.ConnectionsAsync(connection.TenantId, connection.ClientId, http.RequestAborted)).Any(other => other.Id != connection.Id && AnalyticsPageContext.Same(other.Name, name)))
        {
            errors["Name"] = ["A connection with this name already exists"];
        }

        var type = ConnectionTypes.FirstOrDefault(option => string.Equals(option, request.Type?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (type is null)
        {
            errors["Type"] = [$"Type must be one of: {string.Join(", ", ConnectionTypes)}"];
        }

        if ((request.BaseUrl?.Length > 500 ? "Base URL is too long" : ConnectionTester.UrlProblem(request.BaseUrl)) is { } problem)
        {
            errors["BaseUrl"] = [problem];
        }

        if (request.Auth?.Trim().Length is null or 0 or > 60)
        {
            errors["Auth"] = ["Auth must name the sign-in method, e.g. OAuth 2.0"];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        (connection.Name, connection.Type, connection.BaseUrl, connection.Auth) = (name, type!, request.BaseUrl!.Trim(), request.Auth!.Trim());
        return null;
    }

    // ----- Shared -----

    private static string CheckName(string? value, Dictionary<string, string[]> errors)
    {
        var name = value?.Trim() ?? string.Empty;
        if (name.Length is 0 or > MaxName)
        {
            errors["Name"] = [name.Length == 0 ? "Name is required" : $"Name must be {MaxName} characters or fewer"];
        }

        return name;
    }

    private static async Task<IEnumerable<ExportLogResponse>> LogsAsync(HttpContext http, DataExportRepository exports, int limit)
    {
        var user = User(http);
        return (await exports.LogsAsync(user?.TenantId, user?.ClientId, null, limit, http.RequestAborted)).Select(ToResponse);
    }

    private static Task LogAsync(HttpContext http, DataExportRepository exports, string action, string resource, bool success)
    {
        var user = User(http);
        var forwarded = http.Request.Headers["X-Forwarded-For"].ToString().Split(',')[0].Trim();
        var agent = http.Request.Headers.UserAgent.ToString();
        return exports.LogAsync(new ExportAccessLog
        {
            TenantId = user?.TenantId, ClientId = user?.ClientId, At = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, Actor = user?.UserName ?? "Unknown", Action = action, Resource = resource,
            Client = agent.Length > 200 ? agent[..200] : agent, Ip = forwarded is { Length: > 0 and <= 45 } ? forwarded : http.Connection.RemoteIpAddress?.ToString() ?? string.Empty,
            Result = success ? "Success" : "Failed"
        }, CancellationToken.None);
    }

    private static ExportStats Stats(IReadOnlyList<ExportRun> runs, IReadOnlyList<ExportAccessLog> logs, int days, DateTime now)
    {
        static DateOnly Local(DateTime utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), ExportSchedule.Zone));
        var dates = Enumerable.Range(0, days).Select(i => Local(now).AddDays(i - days + 1)).ToList();
        var ran = runs.ToLookup(run => (Local(run.StartedAt), run.Result));
        var called = logs.Where(log => ApiActions.Contains(log.Action)).ToLookup(log => (Local(log.At), log.Result));
        return new ExportStats(
            dates.Select(date => date.ToString("dd MMM", CultureInfo.InvariantCulture)).ToList(), dates.Select(date => ran[(date, "Success")].Count()).ToList(), dates.Select(date => ran[(date, "Failed")].Count()).ToList(),
            dates.Select(date => called[(date, "Success")].Count()).ToList(), dates.Select(date => called[(date, "Failed")].Count()).ToList());
    }

    private static ExportLogResponse ToResponse(ExportAccessLog log) => new(log.Id, log.At, log.Actor, log.Action, log.Resource, log.Client, log.Ip, log.Result);

    private static ExportJobResponse ToResponse(ExportJob job) => new(
        job.JobId, job.Name, ExportDatasets.Find(job.DatasetId)?.Name ?? job.DatasetId, job.DatasetId, job.Format, job.Delivery, job.Target,
        job.Delivery == "Secure FTP" ? "SFTP" : job.Delivery == "API" && job.Target.Length > 0 ? job.Target : job.Delivery, job.Frequency, job.Time, job.LastRunAt, job.NextRunAt,
        job.RunningSince is not null ? "Running" : job.Status is "Draft" or "Paused" ? job.Status : job.LastResult ?? "Scheduled", job.CreatedBy, job.Fields,
        job.Filters.Select(filter => new ExportFilterDto(filter.Field, filter.Operator, filter.Value)).ToList(), job.Encrypted, AnalyticsMath.Round(job.LastSizeBytes / 1e9, 6), job.LastError);

    private static ExportConnectionResponse ToResponse(ExportConnection row) => new(
        row.ConnectionId, row.Name, row.Type, row.BaseUrl, row.Auth, row.LastResult ?? "Disconnected", row.LastMessage ?? "Not tested yet", AnalyticsMath.Percent(row.TestsPassed, row.Tests), row.LastTestedAt,
        false, row.CertificateExpiresAt is null ? null : AnalyticsMath.DaysUntil(row.CertificateExpiresAt.Value, DateTime.UtcNow), null, row.CreatedBy);
}
