using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using A360.ReportAnalytics.Api.DataExport;
using A360.ReportAnalytics.Repository.Repositories;
using static A360.ReportAnalytics.Tests.AnalyticsHost;

namespace A360.ReportAnalytics.Tests;

[Collection("host")]
public sealed class DataExportTests(AnalyticsHost host)
{
    private const string Url = "/api/data-export";

    private static Dictionary<string, object?> Job(string name, bool encrypted = false, string format = "CSV") => new()
    {
        ["name"] = name, ["datasetId"] = "DS-02", ["format"] = format, ["fields"] = new[] { "Asset Name", "Work Order ID", "Labour Hours", "Maintenance Cost" }, ["filters"] = Array.Empty<object>(),
        ["delivery"] = "Email", ["target"] = "a@example.com; b@example.com", ["frequency"] = "Daily", ["time"] = "02:00", ["encrypted"] = encrypted
    };

    private async Task<string> CreateAsync(Dictionary<string, object?> job)
    {
        var response = await host.User.PostAsJsonAsync($"{Url}/jobs", job);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
    }

    [Fact]
    public async Task Running_an_export_emails_the_file_and_records_the_run()
    {
        var id = await CreateAsync(Job("Work orders"));
        var ran = await (await host.User.PostAsync($"{Url}/jobs/{id}/run", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Success", ran.GetProperty("status").GetString());
        var mail = Assert.Single(host.Mailer.Sent, sent => sent.Subject.EndsWith("Work orders"));
        Assert.Equal(["a@example.com", "b@example.com"], mail.To);
        // 2 h × 50 + 3 × 10 + 20; the asset is named "=Pump", which must not run as a formula.
        Assert.Contains("'=Pump,WO-1,2,150", Encoding.UTF8.GetString(mail.File!.Content));

        var overview = await JsonAsync(host.User, $"{Url}/overview");
        Assert.True(overview.GetProperty("stats7").GetProperty("success").EnumerateArray().Last().GetInt32() >= 1);
        Assert.Contains(overview.GetProperty("logs").EnumerateArray(), log => log.GetProperty("action").GetString() == "Ran export" && log.GetProperty("actor").GetString() == "sara");
        Assert.Equal(1, (await JsonAsync(host.User, $"{Url}/jobs/{id}/runs"))[0].GetProperty("rows").GetInt32());

        foreach (var request in new[] { $"{Url}/jobs/{id}", $"{Url}/jobs/{id}/download", $"{Url}/jobs/{id}/runs" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await host.OtherClient.GetAsync(request)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await host.User.GetAsync($"{Url}/jobs/{id}/download")).StatusCode);
    }

    [Fact]
    public async Task The_overview_counts_the_clients_keys_addresses_and_roles()
    {
        await host.Database.GetCollection<BsonDocument>("platform_report_api_keys").InsertManyAsync(
        [
            new BsonDocument { { "client_id", "c1" }, { "status", "Active" }, { "key_hash", "h1" } },
            new BsonDocument { { "client_id", "c1" }, { "status", "Revoked" }, { "key_hash", "h2" } },
            new BsonDocument { { "client_id", "c1" }, { "status", "Active" }, { "key_hash", "h3" }, { "expires_at", DateTime.UtcNow.AddDays(-1) } },
            new BsonDocument { { "client_id", "c2" }, { "status", "Active" }, { "key_hash", "h4" } }
        ]);
        await host.Database.GetCollection<BsonDocument>("platform_reporting_settings").InsertOneAsync(new BsonDocument { { "client_id", "c1" }, { "ip_allowlist", new BsonArray { "10.0.0.1", "10.1.0.0/24" } } });
        await host.Database.GetCollection<BsonDocument>("administration_roles").InsertManyAsync(
            [new BsonDocument { { "client_id", "c1" }, { "status", "Active" } }, new BsonDocument("status", "Active"), new BsonDocument { { "client_id", "c2" }, { "status", "Active" } }]);

        var body = await (await host.User.GetAsync($"{Url}/overview")).Content.ReadAsStringAsync();
        var security = JsonDocument.Parse(body).RootElement.GetProperty("security");
        Assert.Equal((1, 2, 2), (security.GetProperty("apiKeys").GetInt32(), security.GetProperty("allowlistedIps").GetInt32(), security.GetProperty("roles").GetInt32()));
        Assert.DoesNotContain("h1", body);
    }

    [Fact]
    public async Task An_encrypted_export_is_never_attached()
    {
        var id = await CreateAsync(Job("Secret", encrypted: true));
        await host.User.PostAsync($"{Url}/jobs/{id}/run", null);
        Assert.Null(Assert.Single(host.Mailer.Sent, sent => sent.Subject.EndsWith("Secret")).File);
    }

    [Fact]
    public async Task What_the_server_cannot_do_is_refused_with_a_reason()
    {
        async Task Refused(string field, object value)
        {
            var job = Job($"Bad {field} {value}");
            job[field] = value;
            Assert.Equal(HttpStatusCode.BadRequest, (await host.User.PostAsJsonAsync($"{Url}/jobs", job)).StatusCode);
        }

        await Refused("delivery", "S3");
        await Refused("format", "Parquet");
        await Refused("frequency", "Real-time");
        await Refused("time", "25:00");
        await Refused("target", "not-an-address");
        await Refused("fields", new[] { "Password" });
        await Refused("filters", new[] { new { field = "Labour Hours", @operator = "=", value = "many" } });

        var draft = Job("Draft to S3");
        (draft["delivery"], draft["saveAsDraft"]) = ("S3", true);
        Assert.Equal(HttpStatusCode.Conflict, (await host.User.PostAsync($"{Url}/jobs/{await CreateAsync(draft)}/run", null)).StatusCode);
    }

    [Fact]
    public async Task A_due_export_runs_once_and_pause_stops_it()
    {
        var id = await CreateAsync(Job("Nightly"));
        var jobs = host.Database.GetCollection<BsonDocument>("DataExportJob");
        Task MakeDue() => jobs.UpdateOneAsync(new BsonDocument("job_id", id), new BsonDocument("$set", new BsonDocument("next_run_at", DateTime.UtcNow.AddMinutes(-1))));
        async Task<int> RunAsync()
        {
            using var scope = host.Services.CreateScope();
            return await ExportScheduleWorker.RunDueAsync(scope.ServiceProvider.GetRequiredService<DataExportRepository>(), scope.ServiceProvider.GetRequiredService<ExportRunner>(), DateTime.UtcNow, default);
        }

        await MakeDue();
        await Task.WhenAll(RunAsync(), RunAsync(), RunAsync());
        Assert.Single(host.Mailer.Sent, sent => sent.Subject.EndsWith("Nightly"));
        Assert.True((await JsonAsync(host.User, $"{Url}/jobs/{id}")).GetProperty("nextRun").GetDateTime() > DateTime.UtcNow);

        Assert.Equal(HttpStatusCode.OK, (await host.User.PostAsync($"{Url}/jobs/{id}/pause", null)).StatusCode);
        await MakeDue();
        await RunAsync();
        Assert.Single(host.Mailer.Sent, sent => sent.Subject.EndsWith("Nightly"));
        Assert.Equal(HttpStatusCode.OK, (await host.User.PostAsync($"{Url}/jobs/{id}/resume", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await host.User.DeleteAsync($"{Url}/jobs/{id}")).StatusCode);
    }

    [Fact]
    public async Task Every_dataset_can_be_previewed_and_filtered()
    {
        var catalog = await JsonAsync(host.User, $"{Url}/datasets");
        Assert.Equal(11, catalog.GetProperty("datasets").GetArrayLength());
        foreach (var dataset in ExportDatasets.All)
        {
            var response = await host.User.PostAsJsonAsync($"{Url}/datasets/preview", new { datasetId = dataset.Id });
            Assert.True(response.IsSuccessStatusCode, dataset.Name);
        }

        async Task<int> Count(string dataset, string field, string @operator, string value) =>
            (await (await host.User.PostAsJsonAsync($"{Url}/datasets/preview", new { datasetId = dataset, filters = new[] { new { field, @operator, value } } })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("total").GetInt32();
        Assert.Equal(1, await Count("DS-01", "Asset ID", "equals", "ast-1"));
        Assert.Equal(1, await Count("DS-01", "Purchase Cost", "≥", "36725"));
        Assert.Equal(0, await Count("DS-01", "Purchase Date", "in last", "30 days"));
        Assert.Equal(2, await Count("DS-01", "Purchase Date", "in last", "13 months"));
        Assert.Equal(1, await Count("DS-04", "On Hand", ">", "20"));
        Assert.Equal(1, await Count("DS-03", "Findings", "=", "1"));
    }

    [Theory]
    [InlineData("http://api.example.com")]
    [InlineData("https://user:pass@api.example.com")]
    [InlineData("https://api.example.com/?key=1")]
    [InlineData("https://127.0.0.1/")]
    [InlineData("https://169.254.169.254/latest")]
    [InlineData("https://[::1]/")]
    [InlineData("https://[::ffff:10.0.0.1]/")]
    public void Unsafe_connection_addresses_are_refused(string url) => Assert.NotNull(ConnectionTester.UrlProblem(url));

    [Fact]
    public async Task A_name_that_leads_inside_the_network_is_not_dialled()
    {
        var created = await host.User.PostAsJsonAsync($"{Url}/connections", new { name = "Inside", type = "REST", baseUrl = "https://localhost:1/", auth = "None", secret = "hunter2" });
        var body = await created.Content.ReadAsStringAsync();
        Assert.DoesNotContain("hunter2", body);
        var id = JsonDocument.Parse(body).RootElement.GetProperty("id").GetString();
        var tested = await (await host.User.PostAsync($"{Url}/connections/{id}/test", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Disconnected", tested.GetProperty("status").GetString());
        Assert.Contains("public address", tested.GetProperty("message").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await host.OtherClient.DeleteAsync($"{Url}/connections/{id}")).StatusCode);
    }

    [Theory]
    [InlineData("Daily", "02:00", "2026-03-10T21:59:00Z", "2026-03-10T22:00:00Z")]
    [InlineData("Daily", "02:00", "2026-03-10T22:00:00Z", "2026-03-11T22:00:00Z")]
    [InlineData("Weekly", "Mon 02:00", "2026-03-10T00:00:00Z", "2026-03-15T22:00:00Z")]
    [InlineData("Monthly", "02:00", "2026-03-10T00:00:00Z", "2026-03-31T22:00:00Z")]
    [InlineData("Hourly", "15", "2026-03-10T10:20:00Z", "2026-03-10T11:15:00Z")]
    public void Schedules_are_in_gulf_time(string frequency, string time, string now, string next) =>
        Assert.Equal(DateTime.Parse(next).ToUniversalTime(), ExportSchedule.Next(frequency, time, DateTime.Parse(now).ToUniversalTime()));

    [Fact]
    public async Task Exports_need_a_sign_in() => Assert.Equal(HttpStatusCode.Unauthorized, (await host.Guarded.GetAsync($"{Url}/overview")).StatusCode);
}
