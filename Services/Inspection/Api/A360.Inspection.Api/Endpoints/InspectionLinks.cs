using A360.Inspection.Api.Contracts;
using A360.Inspection.Domain.Entities;
using A360.Inspection.Repository.Repositories;
using MongoDB.Driver;
using InspectionEntity = A360.Inspection.Domain.Entities.Inspection;
using InspectionPlanEntity = A360.Inspection.Domain.Entities.InspectionPlan;
using InspectionTypeEntity = A360.Inspection.Domain.Entities.InspectionType;

namespace A360.Inspection.Api.Endpoints;

/// <summary>
/// Fills the names the screens show from the codes they send: inspection type code → name (and category, default checklist,
/// priority, frequency when left out), plan code → plan name, checklist code → checklist name. Returns errors for unknown codes.
/// </summary>
public static class InspectionLinks
{
    public static async Task<Dictionary<string, string[]>> ResolveAsync(IMongoDatabase database, InspectionEntity inspection, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var type = await TypeAsync(database, inspection.InspectionTypeCode, inspection.InspectionTypeName, ct);
        if (type is null && !string.IsNullOrWhiteSpace(inspection.InspectionTypeCode))
        {
            errors["InspectionTypeCode"] = [$"No inspection type {inspection.InspectionTypeCode}"];
        }
        else if (type is not null)
        {
            inspection.InspectionTypeCode = type.InspectionTypeCode;
            inspection.InspectionTypeName = type.InspectionTypeName;
            if (string.IsNullOrWhiteSpace(inspection.Priority)) inspection.Priority = type.DefaultPriority;
            if (string.IsNullOrWhiteSpace(inspection.ChecklistCode) && string.IsNullOrWhiteSpace(inspection.ChecklistName))
            {
                inspection.ChecklistCode = type.DefaultChecklistCode;
                inspection.ChecklistName = type.DefaultChecklistName;
            }

            if (string.IsNullOrWhiteSpace(inspection.ReferenceStandard)) inspection.ReferenceStandard = type.Standard;
            if (type.PermitRequired) inspection.PermitRequired = true;
        }

        if (!string.IsNullOrWhiteSpace(inspection.PlanCode))
        {
            var plan = await database.GetCollection<InspectionPlanEntity>(InspectionPlanRepository.CollectionName)
                .Find(p => p.PlanCode == inspection.PlanCode.Trim() && p.IsDeleted != true).FirstOrDefaultAsync(ct);
            if (plan is null)
            {
                errors["PlanCode"] = [$"No inspection plan {inspection.PlanCode}"];
            }
            else
            {
                inspection.PlanCode = plan.PlanCode;
                inspection.PlanName = plan.PlanName;
                if (string.IsNullOrWhiteSpace(inspection.Trigger)) inspection.Trigger = "Scheduled";
                if (string.IsNullOrWhiteSpace(inspection.AssignedTo) && !"Unassigned".Equals(plan.InspectorName, StringComparison.OrdinalIgnoreCase))
                    inspection.AssignedTo = plan.InspectorName;
                if (string.IsNullOrWhiteSpace(inspection.ChecklistCode) && string.IsNullOrWhiteSpace(inspection.ChecklistName))
                {
                    inspection.ChecklistCode = plan.ChecklistCode;
                    inspection.ChecklistName = plan.ChecklistName;
                }
            }
        }

        await ChecklistNameAsync(database, inspection.ChecklistCode, name => inspection.ChecklistName = name, inspection.ChecklistName, errors, ct);
        return errors;
    }

    public static async Task<Dictionary<string, string[]>> ResolveAsync(IMongoDatabase database, InspectionPlanEntity plan, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var type = await TypeAsync(database, plan.InspectionTypeCode, plan.InspectionTypeName, ct);
        if (type is null && !string.IsNullOrWhiteSpace(plan.InspectionTypeCode))
        {
            errors["InspectionTypeCode"] = [$"No inspection type {plan.InspectionTypeCode}"];
        }
        else if (type is not null)
        {
            plan.InspectionTypeCode = type.InspectionTypeCode;
            plan.InspectionTypeName = type.InspectionTypeName;
            if (string.IsNullOrWhiteSpace(plan.Category)) plan.Category = type.Category;
            if (string.IsNullOrWhiteSpace(plan.Frequency)) plan.Frequency = InspectionScreenValues.Frequency(type.DefaultFrequency) ?? string.Empty;
            if (string.IsNullOrWhiteSpace(plan.ChecklistCode) && string.IsNullOrWhiteSpace(plan.ChecklistName))
            {
                plan.ChecklistCode = type.DefaultChecklistCode;
                plan.ChecklistName = type.DefaultChecklistName;
            }
        }

        if (string.IsNullOrWhiteSpace(plan.InspectorName)) plan.InspectorName = "Unassigned";
        await ChecklistNameAsync(database, plan.ChecklistCode, name => plan.ChecklistName = name, plan.ChecklistName, errors, ct);
        return errors;
    }

    /// <summary>
    /// A finding linked to an inspection (InspectionCode) gets its title, type, plan, site and location, and its asset when none
    /// is given. "Not linked" (or empty) clears the link.
    /// </summary>
    public static async Task<Dictionary<string, string[]>> ResolveAsync(IMongoDatabase database, InspectionFinding finding, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var code = finding.InspectionCode?.Trim() ?? string.Empty;
        if (code.Length == 0 || code.Equals("Not linked", StringComparison.OrdinalIgnoreCase))
        {
            finding.InspectionCode = string.Empty;
            finding.InspectionTitle = finding.InspectionTypeName = finding.PlanCode = finding.PlanName = string.Empty;
            return errors;
        }

        var inspection = await database.GetCollection<InspectionEntity>(InspectionRepository.CollectionName)
            .Find(i => i.InspectionCode == code && i.IsDeleted != true).FirstOrDefaultAsync(ct);
        if (inspection is null)
        {
            errors["InspectionCode"] = [$"No inspection {code}"];
            return errors;
        }

        finding.InspectionCode = inspection.InspectionCode;
        finding.InspectionTitle = inspection.Title;
        finding.InspectionTypeName = inspection.InspectionTypeName;
        finding.PlanCode = inspection.PlanCode;
        finding.PlanName = inspection.PlanName;
        finding.SiteName = inspection.SiteName;
        if (string.IsNullOrWhiteSpace(finding.AssetCode))
        {
            finding.AssetCode = inspection.AssetCode;
            finding.AssetName = inspection.AssetName;
        }

        if (string.IsNullOrWhiteSpace(finding.Location))
        {
            var asset = inspection.Assets.FirstOrDefault(a => string.Equals(a.AssetCode, finding.AssetCode, StringComparison.OrdinalIgnoreCase));
            finding.Location = !string.IsNullOrWhiteSpace(asset?.Location) ? asset.Location : inspection.Location;
        }

        return errors;
    }

    /// <summary>
    /// For findings saved before they carried their inspection's details: fills empty inspection title, type, plan, site and
    /// location from the linked inspections, in memory only (what is stored is unchanged until the finding is next saved).
    /// </summary>
    public static async Task FillFromInspectionsAsync(IMongoDatabase database, IReadOnlyCollection<InspectionFinding> findings, CancellationToken ct)
    {
        var codes = findings.Where(f => !string.IsNullOrWhiteSpace(f.InspectionCode)
                                        && (string.IsNullOrWhiteSpace(f.InspectionTitle) || string.IsNullOrWhiteSpace(f.Location)))
            .Select(f => f.InspectionCode.Trim()).Distinct().ToList();
        if (codes.Count == 0) return;

        var inspections = (await database.GetCollection<InspectionEntity>(InspectionRepository.CollectionName)
                .Find(Builders<InspectionEntity>.Filter.In(i => i.InspectionCode, codes)).ToListAsync(ct))
            .GroupBy(i => i.InspectionCode).ToDictionary(g => g.Key, g => g.First());
        foreach (var finding in findings)
        {
            if (!inspections.TryGetValue(finding.InspectionCode?.Trim() ?? string.Empty, out var inspection)) continue;
            if (string.IsNullOrWhiteSpace(finding.InspectionTitle)) finding.InspectionTitle = inspection.Title;
            if (string.IsNullOrWhiteSpace(finding.InspectionTypeName)) finding.InspectionTypeName = inspection.InspectionTypeName;
            if (string.IsNullOrWhiteSpace(finding.PlanCode)) (finding.PlanCode, finding.PlanName) = (inspection.PlanCode, inspection.PlanName);
            if (string.IsNullOrWhiteSpace(finding.SiteName)) finding.SiteName = inspection.SiteName;
            if (string.IsNullOrWhiteSpace(finding.Location))
            {
                var asset = inspection.Assets.FirstOrDefault(a => string.Equals(a.AssetCode, finding.AssetCode, StringComparison.OrdinalIgnoreCase));
                finding.Location = !string.IsNullOrWhiteSpace(asset?.Location) ? asset.Location
                    : string.Equals(inspection.AssetCode, finding.AssetCode, StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(finding.AssetCode) ? inspection.Location
                    : string.Empty;
            }
        }
    }

    /// <summary>A link the record already had may point to something deleted since; that must not stop the record from being saved.</summary>
    public static void KeepUnchanged(Dictionary<string, string[]> errors, string field, string? before, string? after)
    {
        if (string.Equals(before?.Trim() ?? string.Empty, after?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase)) errors.Remove(field);
    }

    private static async Task<InspectionTypeEntity?> TypeAsync(IMongoDatabase database, string? code, string? name, CancellationToken ct)
    {
        var types = database.GetCollection<InspectionTypeEntity>(InspectionTypeRepository.CollectionName);
        if (!string.IsNullOrWhiteSpace(code))
        {
            return await types.Find(t => t.InspectionTypeCode == code.Trim() && t.IsDeleted != true).FirstOrDefaultAsync(ct);
        }

        return string.IsNullOrWhiteSpace(name)
            ? null
            : await types.Find(t => t.InspectionTypeName == name.Trim() && t.IsDeleted != true).FirstOrDefaultAsync(ct);
    }

    private static async Task ChecklistNameAsync(IMongoDatabase database, string? code, Action<string> setName, string? currentName,
        Dictionary<string, string[]> errors, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code) || !string.IsNullOrWhiteSpace(currentName)) return;
        var checklist = await database.GetCollection<Checklist>(ChecklistRepository.CollectionName)
            .Find(c => c.ChecklistCode == code.Trim() && c.IsDeleted != true).FirstOrDefaultAsync(ct);
        if (checklist is null)
        {
            errors["ChecklistCode"] = [$"No checklist {code}"];
            return;
        }

        setName($"{checklist.TemplateName} v{(string.IsNullOrWhiteSpace(checklist.VersionLabel) ? $"{checklist.Version}.0" : checklist.VersionLabel)}");
    }
}
