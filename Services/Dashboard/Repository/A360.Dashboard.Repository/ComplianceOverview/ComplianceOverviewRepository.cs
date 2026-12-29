using System.Globalization;
using MongoDB.Bson;
using MongoDB.Driver;
using static A360.Dashboard.Repository.Repositories.SharedRecords;

namespace A360.Dashboard.Repository.ComplianceOverview;

public sealed class ComplianceOverviewRepository(IMongoDatabase database) : IComplianceOverviewRepository
{
    public const string InspectionCollection = "inspections";
    public const string InspectionTypeCollection = "inspection_types";
    public const string FindingCollection = "inspection_findings";
    public const string ComplianceInspectionCollection = "compliance_inspections";
    public const string CalibrationCollection = "calibration_instruments";
    public const string AuditCollection = "AssetAudit";
    public const string AuditResultCollection = "asset_audit_results";
    public const string EmployeeCollection = "master_employees";
    public const string TechnicianCollection = "master_technicians";
    public const string DocumentCollection = "AssetDocument";
    public const string PermitCollection = "permit_masters";

    private const string Major = "Major";
    private const string Minor = "Minor";

    private static readonly string[] Cancelled = ["Cancelled", "Canceled"];
    private static readonly string[] NotStarted = ["Draft", .. Cancelled];
    private static readonly string[] Failures = ["Fail", "Failed", "Non-Compliant", "Noncompliant", "Not Compliant", "Rejected"];
    private static readonly string[] CertificateWords = ["certif", "permit", "licen", "statutory", "regulat", "complian"];

    private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;

    public async Task<IReadOnlyList<ComplianceItem>> GetItemsAsync(string? clientId, DateTime sinceUtc, CancellationToken cancellationToken = default)
    {
        var sources = await Task.WhenAll(
            InspectionsAsync(clientId, sinceUtc, cancellationToken),
            ComplianceInspectionsAsync(clientId, cancellationToken),
            CalibrationsAsync(clientId, cancellationToken),
            AuditsAsync(clientId, sinceUtc, cancellationToken));
        return sources.SelectMany(s => s).ToList();
    }

    public async Task<IReadOnlyList<ComplianceCertificate>> GetCertificatesAsync(string? clientId, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        var sources = await Task.WhenAll(
            PeopleAsync("Employee", EmployeeCollection, "employee_name", clientId, cancellationToken),
            PeopleAsync("Technician", TechnicianCollection, "technician_name", clientId, cancellationToken),
            DocumentsAsync(clientId, cancellationToken),
            PermitsAsync(clientId, nowUtc, cancellationToken));

        // A technician who is also an employee can carry the same certificate on both records.
        return sources.SelectMany(s => s)
            .DistinctBy(c => c.Number is null ? c.Source + c.Id : $"{c.Number}|{c.Name}|{c.Holder}".ToLowerInvariant())
            .ToList();
    }

    // ------------------------------------------------------------------ items

    /// <summary>Inspection service: due by due_date; failed or passed, with its findings.</summary>
    private async Task<List<ComplianceItem>> InspectionsAsync(string? clientId, DateTime sinceUtc, CancellationToken ct)
    {
        // Dates are ISO strings here. A day of margin covers those written with a time zone.
        var sinceText = sinceUtc.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var rows = await FindAsync(database, InspectionCollection,
            Visible(clientId) & F.Nin("status", Cancelled)
                & (F.Ne("status", "Completed") | F.Gte("completed_at", sinceText) | (F.In("completed_at", new BsonValue[] { BsonNull.Value, "" }) & F.Gte("due_date", sinceText))),
            ["inspection_code", "title", "inspection_type_name", "inspection_type_code", "category", "reference_standard", "status", "asset_code", "asset_name", "site_name",
             "location", "due_date", "scheduled_start", "completed_at", "created_at", "overall_result", "responses.result"], ct);

        var typesTask = FindAsync(database, InspectionTypeCollection, Visible(clientId), ["inspection_type_code", "inspection_type_name", "category"], ct);
        var codes = rows.Select(d => Text(d, "inspection_code")).OfType<string>().Distinct().ToList();
        var findingsTask = FindAsync(database, FindingCollection, Visible(clientId) & F.Nin("status", Cancelled) & F.In("inspection_code", codes),
            ["inspection_code", "finding_code", "title", "severity", "status", "created_at", "closed_at"], ct);
        await Task.WhenAll(typesTask, findingsTask);

        var categoryOfType = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in typesTask.Result)
        {
            if (Text(type, "category") is not { } category) continue;
            if (Text(type, "inspection_type_code") is { } code) categoryOfType.TryAdd(code, category);
            if (Text(type, "inspection_type_name") is { } name) categoryOfType.TryAdd(name, category);
        }

        var findings = findingsTask.Result.ToLookup(d => Text(d, "inspection_code") ?? string.Empty,
            d => new ComplianceIssue(Text(d, "finding_code"), Text(d, "title"), Text(d, "severity"), Text(d, "status"), Date(d, "created_at"), Date(d, "closed_at")),
            StringComparer.OrdinalIgnoreCase);

        return rows.Select(d =>
        {
            var due = Date(d, "due_date") ?? Date(d, "scheduled_start");
            var completed = Is(Text(d, "status"), "Completed") || Date(d, "completed_at") is not null;
            var failed = Failed(Text(d, "overall_result")) || Items(d, "responses").Any(r => Failed(Text(r, "result")));
            var typeCategory = categoryOfType.GetValueOrDefault(Text(d, "inspection_type_code") ?? string.Empty)
                ?? categoryOfType.GetValueOrDefault(Text(d, "inspection_type_name") ?? string.Empty);

            return new ComplianceItem(
                "Inspection", IdOf(d), Text(d, "inspection_code"), Text(d, "title") ?? Text(d, "inspection_type_name"), Text(d, "reference_standard"),
                string.Join(' ', Text(d, "inspection_type_name"), typeCategory, Is(Text(d, "category"), "Statutory") ? "Statutory" : null),
                Text(d, "asset_code"), Text(d, "asset_name"), Text(d, "site_name"), Text(d, "location"),
                null, due, completed ? Date(d, "completed_at") ?? due ?? Date(d, "created_at") : null, true, completed && failed ? Major : null,
                Text(d, "inspection_code") is { } code ? findings[code].ToList() : [], Is(Text(d, "status"), "Overdue"));
        }).ToList();
    }

    /// <summary>
    /// Maintenance › Compliance Inspections: a record with a result is an assessment. Its next inspection date (or, without a
    /// result, its own) is an obligation until a later record of the same asset and type has a result.
    /// </summary>
    private async Task<List<ComplianceItem>> ComplianceInspectionsAsync(string? clientId, CancellationToken ct)
    {
        var rows = await FindAsync(database, ComplianceInspectionCollection, Visible(clientId) & F.Nin("status", NotStarted),
            ["inspection_id", "asset_id", "asset_name", "inspection_type", "result", "status", "next_inspection_date", "created_at", "updated_at"], ct);

        var items = new List<ComplianceItem>();
        foreach (var group in rows.GroupBy(d => (Asset: Text(d, "asset_id")?.ToLowerInvariant(), Type: Text(d, "inspection_type")?.ToLowerInvariant())))
        {
            var records = group.Select(d => (Row: d, Done: IsAssessed(d), At: Date(d, "created_at") ?? DateTime.MinValue)).OrderBy(r => r.At).ToList();
            for (var i = 0; i < records.Count; i++)
            {
                var (d, done, at) = records[i];
                ComplianceItem Item(DateTime? raised, DateTime? due, DateTime? doneAt, bool assessment) => new(
                    "Compliance Inspection", IdOf(d), Text(d, "inspection_id"), Text(d, "inspection_type"), null, Text(d, "inspection_type") ?? string.Empty,
                    Text(d, "asset_id"), Text(d, "asset_name"), null, null, raised, due, doneAt, assessment, assessment && Failed(Text(d, "result")) ? Major : null, []);

                if (done) items.Add(Item(null, null, at, true));
                if (Date(d, "next_inspection_date") is { } next)
                {
                    var met = records.Skip(i + 1).Where(r => r.Done).Select(r => (DateTime?)r.At).FirstOrDefault();
                    items.Add(Item(at, next, met, false));
                }
            }
        }

        return items;

        static bool IsAssessed(BsonDocument d) =>
            Text(d, "result") is { } result ? !Is(result, "Pending", "N/A") : Is(Text(d, "status"), "Completed", "Closed");
    }

    /// <summary>Inspection › Calibration: each calibration is an assessment; the next due date is the obligation.</summary>
    private async Task<List<ComplianceItem>> CalibrationsAsync(string? clientId, CancellationToken ct)
    {
        var rows = await FindAsync(database, CalibrationCollection, Visible(clientId) & F.Nin("status", ["Inactive", "Retired", "Disposed", .. Cancelled]),
            ["instrument_code", "instrument_name", "asset_id", "location", "last_calibration", "last_result", "next_due", "history.date", "history.result"], ct);

        return rows.SelectMany(d =>
        {
            ComplianceItem Item(DateTime? raised, DateTime? due, DateTime? done, bool assessment, string? result) => new(
                "Calibration", IdOf(d), Text(d, "instrument_code"), $"Calibration of {Text(d, "instrument_name")}", null, "Calibration",
                Text(d, "asset_id"), Text(d, "instrument_name"), null, Text(d, "location"), raised, due, done, assessment, Failed(result) ? Major : null, []);

            // The last calibration is usually in the history too.
            var last = Date(d, "last_calibration");
            var done = Items(d, "history").Select(h => (At: Date(h, "date"), Result: Text(h, "result"))).Append((At: last, Result: Text(d, "last_result")))
                .Where(c => c.At is not null).GroupBy(c => c.At!.Value.Date).Select(g => g.Last());

            var items = done.Select(c => Item(null, null, c.At, true, c.Result));
            return Date(d, "next_due") is { } next ? items.Append(Item(last, next, null, false, null)) : items;
        }).ToList();
    }

    /// <summary>Asset Audit: each audited asset is an assessment; an audit not completed is due by its end date.</summary>
    private async Task<List<ComplianceItem>> AuditsAsync(string? clientId, DateTime sinceUtc, CancellationToken ct)
    {
        var auditsTask = FindAsync(database, AuditCollection, Visible(clientId) & F.Nin("status", NotStarted),
            ["audit_reference", "audit_name", "status", "scope.location_name", "schedule.end_date", "submitted_at", "created_at", "completed_at"], ct);
        var resultsTask = FindAsync(database, AuditResultCollection, Visible(clientId) & F.Gte("verified_at", sinceUtc),
            ["audit_id", "audit_reference", "asset_registration_id", "asset_name", "result", "expected_location", "verified_at"], ct);
        await Task.WhenAll(auditsTask, resultsTask);

        var audits = auditsTask.Result.ToDictionary(IdOf);
        var items = resultsTask.Result.Where(d => audits.ContainsKey(Text(d, "audit_id") ?? string.Empty)).Select(d =>
        {
            var audit = audits[Text(d, "audit_id")!];
            var result = Text(d, "result");
            return new ComplianceItem(
                "Asset Audit", IdOf(d), Text(d, "audit_reference"), Text(audit, "audit_name"), null, "Asset Audit",
                Text(d, "asset_registration_id"), Text(d, "asset_name"), Text(audit, "scope.location_name"), Text(d, "expected_location"),
                null, null, Date(d, "verified_at"), true, Is(result, "Missing") ? Major : Is(result, "Found") ? null : Minor, []);
        });

        return items.Concat(audits.Values.Where(d => Date(d, "schedule.end_date") is not null).Select(d => new ComplianceItem(
            "Asset Audit", IdOf(d), Text(d, "audit_reference"), Text(d, "audit_name"), null, "Asset Audit", null, null,
            Text(d, "scope.location_name"), Text(d, "scope.location_name"), Date(d, "submitted_at") ?? Date(d, "created_at"), Date(d, "schedule.end_date"),
            Is(Text(d, "status"), "Completed") ? Date(d, "completed_at") ?? Date(d, "schedule.end_date") : null, false, null, []))).ToList();
    }

    // ------------------------------------------------------------------ certificates and permits

    private async Task<List<ComplianceCertificate>> PeopleAsync(string source, string collection, string nameField, string? clientId, CancellationToken ct)
    {
        var rows = await FindAsync(database, collection, Visible(clientId) & F.Ne("status", "Inactive") & F.Exists("certifications.0"),
            [nameField, "employment.site", "certifications"], ct);

        return rows.SelectMany(d => Items(d, "certifications").Select(c => new ComplianceCertificate(
            source, Text(c, "id") ?? IdOf(d), Text(c, "certificate_number"), Text(c, "certification_type.name"), Text(d, nameField), null,
            Text(d, "employment.site.id"), Text(d, "employment.site.name"), Date(c, "expiry_date")))).ToList();
    }

    /// <summary>Asset documents whose type names a certificate, permit, licence or statutory / regulatory / compliance paper.</summary>
    private async Task<List<ComplianceCertificate>> DocumentsAsync(string? clientId, CancellationToken ct)
    {
        var rows = await FindAsync(database, DocumentCollection,
            Visible(clientId) & F.Ne("status", "Inactive") & F.Ne("draft", true)
                & F.Regex("document_type", new BsonRegularExpression(string.Join('|', CertificateWords), "i")),
            ["document_name", "document_type", "asset_registration_id", "asset_name", "expiry_date"], ct);

        return rows.Select(d => new ComplianceCertificate(
            "Asset Document", IdOf(d), null, Text(d, "document_name"), Text(d, "asset_name"), Text(d, "asset_registration_id"), null, null, Date(d, "expiry_date"))).ToList();
    }

    /// <summary>As on the Permits screen, an open permit past its end is expired; one not active yet is not a valid permit and is left out.</summary>
    private async Task<List<ComplianceCertificate>> PermitsAsync(string? clientId, DateTime nowUtc, CancellationToken ct)
    {
        var rows = await FindAsync(database, PermitCollection, Visible(clientId) & F.Nin("status", ["Closed", .. Cancelled]),
            ["permit_id", "permit_title", "permit_type", "job_name", "status", "asset_id", "asset_name", "location_id", "location_name", "valid_to"], ct);

        return rows.Where(d => Is(Text(d, "status"), "Active") || Date(d, "valid_to") < nowUtc)
            .Select(d => new ComplianceCertificate(
                "Work Permit", IdOf(d), Text(d, "permit_id"), Text(d, "permit_title") ?? Text(d, "permit_type"), Text(d, "asset_name") ?? Text(d, "job_name"),
                Text(d, "asset_id"), Text(d, "location_id"), Text(d, "location_name"), Date(d, "valid_to"))).ToList();
    }

    private static bool Failed(string? result) => Is(result, Failures);

    private static bool Is(string? value, params string[] options) => value is not null && options.Contains(value, StringComparer.OrdinalIgnoreCase);
}
