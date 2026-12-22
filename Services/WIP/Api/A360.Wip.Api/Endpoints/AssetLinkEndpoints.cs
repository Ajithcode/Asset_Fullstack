using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories.Operations;
using static A360.Wip.Api.Endpoints.WipScreenSupport;

namespace A360.Wip.Api.Endpoints;

/// <summary>An asset by code; name / type / location are taken from the asset register when left blank.</summary>
public sealed record AssetRefInput(string? Code, string? Name = null, string? Type = null, string? Location = null, string? Relationship = null, string? Status = null);

public sealed record SaveAssetLinkRequest(
    AssetRefInput? Primary,
    List<AssetRefInput>? Linked,
    string? RelationshipType,
    string? LinkLevel,
    DateTime? EffectiveFrom,
    DateTime? EffectiveTo = null,
    string? Description = null,
    string? Status = null,
    List<string>? UsedIn = null,
    string? Dependency = null);

public sealed record AssetLinkStatusRequest(string? Status, string? Reason);

/// <summary>
/// WIP / Operations › Asset Linking (/api/asset-links): a primary (parent) asset linked to child assets with a
/// relationship type (System → Component, Parent → Child, Has Component, Part of (Assembly), Drives / Depends On) and
/// link level; hierarchy / tree view, dependency &amp; impact (every link an asset is in, up and down), history, clone,
/// export. Assets are picked from the WIP asset register (/api/asset-linkings). A link may not make an asset its own
/// ancestor.
/// </summary>
public static class AssetLinkEndpoints
{
    public const string Root = "/api/asset-links";
    public static readonly string[] Relationships = ["System → Component", "Parent → Child", "Has Component", "Part of (Assembly)", "Drives / Depends On"];
    public static readonly string[] Levels = ["1 – Component", "1 – Sub-Asset", "1 – Line Asset", "1 – Dependent", "2 – Sub-Component"];
    public static readonly string[] AssetTypes = ["System", "Equipment", "Device", "Component", "Line"];
    public static readonly string[] Statuses = ["Active", "Inactive"];
    public static readonly string[] UsedInOptions = ["Maintenance (WO)", "Inspection", "Inventory / Spares", "Failure Impact Analysis", "Downtime Analysis", "Service Planning"];

    public static IEndpointRouteBuilder MapAssetLinkEndpoints(this IEndpointRouteBuilder routes)
    {
        var g = routes.MapGroup(Root).WithTags("AssetLinks");
        g.MapGet("", ListAsync).WithName("GetAssetLinks");
        g.MapGet("/summary", SummaryAsync).WithName("GetAssetLinkSummary");
        g.MapGet("/form-options", FormOptionsAsync).WithName("GetAssetLinkFormOptions");
        g.MapGet("/export", ExportAsync).WithName("ExportAssetLinks");
        g.MapGet("/hierarchy", HierarchyAsync).WithName("GetAssetHierarchy");
        g.MapGet("/asset/{code}", ByAssetAsync).WithName("GetAssetLinksOfAsset");
        g.MapGet("/{id}", GetAsync).WithName("GetAssetLink");
        g.MapPost("", CreateAsync).WithName("CreateAssetLink");
        g.MapPut("/{id}", UpdateAsync).WithName("UpdateAssetLink");
        g.MapPatch("/{id}/status", StatusAsync).WithName("UpdateAssetLinkStatus");
        g.MapPost("/{id}/clone", CloneAsync).WithName("CloneAssetLink");
        g.MapPost("/{id}/linked", AddLinkedAsync).WithName("AddLinkedAsset");
        g.MapDelete("/{id}/linked/{code}", RemoveLinkedAsync).WithName("RemoveLinkedAsset");
        g.MapDelete("/{id}", DeleteAsync).WithName("DeleteAssetLink");
        g.MapPost("/bulk-delete", BulkDeleteAsync).WithName("BulkDeleteAssetLinks");
        return routes;
    }

    private static object Row(AssetLink l) => new
    {
        id = l.Id,
        linkNo = l.LinkNo,
        primary = l.Primary,
        linked = l.Linked,
        linkedSummary = l.Linked.Count == 1 ? $"{l.Linked[0].Code} ({l.Linked[0].Name})" : $"{l.Linked.Count} Assets ({string.Join(", ", l.Linked.Take(3).Select(a => a.Code))}{(l.Linked.Count > 3 ? ", ..." : "")})",
        linkedCount = l.Linked.Count,
        relationshipType = l.RelationshipType,
        linkLevel = l.LinkLevel,
        status = l.LinkStatus,
        effectiveFrom = l.EffectiveFrom,
        effectiveTo = l.EffectiveTo,
        description = l.Description,
        usedIn = l.UsedIn,
        dependency = l.Dependency,
        createdOn = l.CreatedAt,
        createdBy = l.CreatedBy
    };

    private static IEnumerable<AssetLink> Filter(IEnumerable<AssetLink> rows, string? search, string? relationship, string? assetType, string? location, string? status) =>
        rows.Where(l => Matches(search, [l.LinkNo, l.Primary.Code, l.Primary.Name, .. l.Linked.SelectMany(a => new[] { a.Code, a.Name })]))
            .Where(l => Clean(relationship) is null || Same(relationship, "All") || Same(l.RelationshipType, relationship))
            .Where(l => Clean(assetType) is null || Same(assetType, "All") || Same(l.Primary.Type, assetType))
            .Where(l => Clean(location) is null || Same(location, "All") || Same(l.Primary.Location, location))
            .Where(l => Clean(status) is null || Same(status, "All") || Same(l.LinkStatus, status));

    private static async Task<IResult> ListAsync(IWipStore<AssetLink> links, ICurrentUserAccessor user, CancellationToken ct, string? search = null, string? relationship = null,
        string? assetType = null, string? location = null, string? status = null, string? sortDir = null, int? page = null, int? pageSize = null)
    {
        var rows = Filter(await AllAsync(links, user, ct), search, relationship, assetType, location, status);
        rows = Same(sortDir, "desc") ? rows.OrderByDescending(l => l.LinkNo) : rows.OrderBy(l => l.LinkNo);
        return Results.Ok(Page(rows.Select(Row).ToList(), page, pageSize, 10));
    }

    private static async Task<IResult> SummaryAsync(IWipStore<AssetLink> links, ICurrentUserAccessor user, CancellationToken ct)
    {
        var rows = await AllAsync(links, user, ct);
        return Results.Ok(new
        {
            total = rows.Count,
            active = rows.Count(l => l.LinkStatus == "Active"),
            inactive = rows.Count(l => l.LinkStatus == "Inactive"),
            linkedAssets = rows.SelectMany(l => l.Linked.Select(a => a.Code)).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            primaryAssets = rows.Select(l => l.Primary.Code).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            relationshipTypes = rows.Select(l => l.RelationshipType).Distinct().Count(),
            byRelationship = rows.GroupBy(l => l.RelationshipType).ToDictionary(g => g.Key, g => g.Count())
        });
    }

    private static async Task<IResult> FormOptionsAsync(IWipStore<AssetLink> links, IWipStore<AssetLinking> register, ICurrentUserAccessor user, CancellationToken ct)
    {
        var rows = await AllAsync(links, user, ct);
        var assets = await RegisterAsync(register, links, user, ct);
        return Results.Ok(new
        {
            assets,
            relationships = WipEndpointHelpers.Merge(Relationships, rows.Select(r => r.RelationshipType)),
            levels = WipEndpointHelpers.Merge(Levels, rows.Select(r => r.LinkLevel)),
            assetTypes = WipEndpointHelpers.Merge(AssetTypes, assets.Select(a => a.Type)),
            locations = assets.Select(a => a.Location).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList(),
            statuses = Statuses,
            usedIn = WipEndpointHelpers.Merge(UsedInOptions, rows.SelectMany(r => r.UsedIn))
        });
    }

    /// <summary>The assets that can be linked: the WIP asset register, plus assets already used in links.</summary>
    private static async Task<List<LinkedAssetRef>> RegisterAsync(IWipStore<AssetLinking> register, IWipStore<AssetLink> links, ICurrentUserAccessor user, CancellationToken ct)
    {
        var list = (await AllAsync(register, user, ct)).Select(a => new LinkedAssetRef
        {
            Code = a.AssetId, Name = a.AssetName, Type = a.AssetType, Status = Same(a.CurrentStatus, "Inactive") ? "Inactive" : "Active"
        }).ToList();
        foreach (var l in await AllAsync(links, user, ct))
        {
            foreach (var a in l.Linked.Prepend(l.Primary))
            {
                var known = list.FirstOrDefault(x => Same(x.Code, a.Code));
                if (known is null) list.Add(new LinkedAssetRef { Code = a.Code, Name = a.Name, Type = a.Type, Location = a.Location, Status = "Active" });
                else known.Location ??= a.Location;
            }
        }

        return list.OrderBy(a => a.Code).ToList();
    }

    private static async Task<IResult> GetAsync(string id, IWipStore<AssetLink> links, ICurrentUserAccessor user, CancellationToken ct)
    {
        var link = await ScopedAsync(links, id, user, ct);
        if (link is null) return NotFound("Asset link");
        var all = await AllAsync(links, user, ct);
        return Results.Ok(new
        {
            link = Row(link),
            history = link.History.OrderByDescending(h => h.At),
            hierarchy = Tree(all, link.Primary.Code, 0, []),
            impact = Impact(all, link)
        });
    }

    /// <summary>Upstream (links where the primary is a child) and downstream (children of each child) of a link.</summary>
    private static object Impact(IReadOnlyList<AssetLink> all, AssetLink link) => new
    {
        upstream = all.Where(l => l.Id != link.Id && l.LinkStatus == "Active" && l.Linked.Any(a => Same(a.Code, link.Primary.Code)))
            .Select(l => new { l.LinkNo, parent = l.Primary.Code, parentName = l.Primary.Name, l.RelationshipType }),
        downstream = link.Linked.Select(a => new
        {
            a.Code, a.Name, a.Relationship,
            childLinks = all.Where(l => l.Id != link.Id && Same(l.Primary.Code, a.Code)).Select(l => l.LinkNo).ToList(),
            descendants = Descendants(all, a.Code, []).Count
        }),
        affectedAssets = Descendants(all, link.Primary.Code, []).Count,
        usedIn = link.UsedIn,
        dependency = link.Dependency
    };

    private static HashSet<string> Descendants(IReadOnlyList<AssetLink> all, string code, HashSet<string> seen)
    {
        foreach (var child in all.Where(l => l.LinkStatus == "Active" && Same(l.Primary.Code, code)).SelectMany(l => l.Linked).Select(a => a.Code))
            if (seen.Add(child.ToUpperInvariant())) Descendants(all, child, seen);
        return seen;
    }

    private static object Tree(IReadOnlyList<AssetLink> all, string code, int depth, HashSet<string> path)
    {
        var asset = all.Select(l => Same(l.Primary.Code, code) ? l.Primary : l.Linked.FirstOrDefault(a => Same(a.Code, code))).FirstOrDefault(a => a is not null);
        var next = new HashSet<string>(path, StringComparer.OrdinalIgnoreCase) { code };
        var children = depth >= 10 ? [] : all.Where(l => Same(l.Primary.Code, code)).SelectMany(l => l.Linked.Select(a => (Link: l, Asset: a)))
            .Where(x => !next.Contains(x.Asset.Code))
            .Select(x => new { linkNo = x.Link.LinkNo, relationship = x.Asset.Relationship ?? x.Link.RelationshipType, status = x.Link.LinkStatus, node = Tree(all, x.Asset.Code, depth + 1, next) })
            .ToList<object>();
        return new { code, name = asset?.Name, type = asset?.Type, location = asset?.Location, children };
    }

    /// <summary>Hierarchy / tree from an asset (default: every top-level parent).</summary>
    private static async Task<IResult> HierarchyAsync(IWipStore<AssetLink> links, ICurrentUserAccessor user, CancellationToken ct, string? asset = null)
    {
        var all = await AllAsync(links, user, ct);
        if (Clean(asset) is { } code) return Results.Ok(new { roots = new[] { Tree(all, code, 0, []) } });
        var children = all.SelectMany(l => l.Linked.Select(a => a.Code)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var roots = all.Select(l => l.Primary.Code).Where(c => !children.Contains(c)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => c);
        return Results.Ok(new { roots = roots.Select(c => Tree(all, c, 0, [])).ToList() });
    }

    /// <summary>Every link an asset is in, as parent or child.</summary>
    private static async Task<IResult> ByAssetAsync(string code, IWipStore<AssetLink> links, ICurrentUserAccessor user, CancellationToken ct)
    {
        var all = await AllAsync(links, user, ct);
        return Results.Ok(new
        {
            asParent = all.Where(l => Same(l.Primary.Code, code)).Select(Row),
            asChild = all.Where(l => l.Linked.Any(a => Same(a.Code, code))).Select(Row),
            descendants = Descendants(all, code, []).Count
        });
    }

    private static async Task<IResult> ExportAsync(IWipStore<AssetLink> links, ICurrentUserAccessor user, CancellationToken ct, string? search = null, string? relationship = null,
        string? assetType = null, string? location = null, string? status = null)
    {
        var rows = Filter(await AllAsync(links, user, ct), search, relationship, assetType, location, status).OrderBy(l => l.LinkNo);
        return WipEndpointHelpers.CsvFile("asset-links", "Link ID,Primary Asset,Linked Assets,Relationship,Level,Status,Effective From,Effective To,Created On",
            rows.Select(l => new[]
            {
                Cell(l.LinkNo), Cell($"{l.Primary.Code} – {l.Primary.Name}"), Cell(string.Join("; ", l.Linked.Select(a => a.Code))), Cell(l.RelationshipType),
                Cell(l.LinkLevel), Cell(l.LinkStatus), Cell(l.EffectiveFrom), Cell(l.EffectiveTo), Cell(l.CreatedAt)
            }));
    }

    // ------------------------------------------------------------------ changes

    private static void History(AssetLink l, ICurrentUserAccessor user, string action) =>
        l.History.Add(new LinkHistoryEntry { At = DateTime.UtcNow, By = UserName(user), Action = action });

    private static async Task<IResult> CreateAsync(SaveAssetLinkRequest request, IWipStore<AssetLink> links, IWipStore<AssetLinking> register, IEventLogger log,
        ICurrentUserAccessor user, CancellationToken ct)
    {
        var link = Stamp(new AssetLink(), user);
        if (await ApplyAsync(link, request, links, register, user, ct) is { } error) return error;
        link.LinkNo = await links.NextNumberAsync(Client(user), "link_no", "LNK-", 5, ct);
        History(link, user, $"Link created with {link.Linked.Count} asset{(link.Linked.Count > 1 ? "s" : "")}");
        await links.CreateAsync(link, ct);
        await log.LogAsync("AssetLink", link.Id, link.LinkNo, EventAction.Created, ct);
        return Results.Created($"{Root}/{link.Id}", Row(link));
    }

    private static async Task<IResult> UpdateAsync(string id, SaveAssetLinkRequest request, IWipStore<AssetLink> links, IWipStore<AssetLinking> register, IEventLogger log,
        ICurrentUserAccessor user, CancellationToken ct)
    {
        var link = await ScopedAsync(links, id, user, ct);
        if (link is null) return NotFound("Asset link");
        if (await ApplyAsync(link, request, links, register, user, ct) is { } error) return error;
        History(link, user, "Link details updated");
        await links.UpdateAsync(link.Id, Touch(link, user), ct);
        await log.LogAsync("AssetLink", link.Id, link.LinkNo, EventAction.Updated, ct);
        return Results.Ok(Row(link));
    }

    private static async Task<IResult?> ApplyAsync(AssetLink link, SaveAssetLinkRequest r, IWipStore<AssetLink> links, IWipStore<AssetLinking> register, ICurrentUserAccessor user,
        CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var assets = await RegisterAsync(register, links, user, ct);
        LinkedAssetRef? Resolve(AssetRefInput? input)
        {
            if (Clean(input?.Code) is not { } code) return null;
            var known = assets.FirstOrDefault(a => Same(a.Code, code));
            return new LinkedAssetRef
            {
                Code = known?.Code ?? code.ToUpperInvariant(), Name = Clean(input!.Name) ?? known?.Name, Type = Clean(input.Type) ?? known?.Type,
                Location = Clean(input.Location) ?? known?.Location, Relationship = Clean(input.Relationship), Status = OneOf(Statuses, input.Status ?? "Active") ?? "Active"
            };
        }

        var primary = Resolve(r.Primary);
        if (primary is null) errors["Primary"] = ["Primary asset is required."];
        var relationship = OneOf(Relationships, r.RelationshipType) ?? Clean(r.RelationshipType);
        if (relationship is null) errors["RelationshipType"] = ["Relationship type is required."];
        if (r.EffectiveFrom is null) errors["EffectiveFrom"] = ["Effective from is required."];
        if (r.EffectiveFrom is { } f && r.EffectiveTo is { } t && t < f) errors["EffectiveTo"] = ["Effective to cannot be before effective from."];
        var status = OneOf(Statuses, r.Status ?? link.LinkStatus ?? "Active");
        if (status is null) errors["Status"] = ["Status must be Active or Inactive."];
        var children = (r.Linked ?? []).Select(Resolve).OfType<LinkedAssetRef>().GroupBy(a => a.Code, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        if (children.Count == 0) errors["Linked"] = ["Link at least one asset."];
        if (primary is not null && children.Any(c => Same(c.Code, primary.Code))) errors["Linked"] = ["An asset cannot be linked to itself."];

        if (errors.Count == 0)
        {
            // No cycles: none of the children may already be an ancestor of the primary.
            var others = (await AllAsync(links, user, ct)).Where(l => l.Id != link.Id).ToList();
            foreach (var child in children)
            {
                if (Same(child.Code, primary!.Code) || Descendants(others, child.Code, []).Contains(primary.Code.ToUpperInvariant()))
                {
                    errors["Linked"] = [$"{child.Code} is already above {primary.Code} in the hierarchy; linking it would make a loop."];
                    break;
                }
            }
        }

        if (errors.Count > 0) return Invalid(errors);

        var role = relationship!.Split(' ').Last().Trim('(', ')');
        foreach (var c in children) c.Relationship ??= role;
        link.Primary = primary!;
        link.Linked = children;
        link.RelationshipType = relationship;
        link.LinkLevel = Clean(r.LinkLevel) ?? link.LinkLevel ?? Levels[0];
        link.LinkStatus = status!;
        (link.EffectiveFrom, link.EffectiveTo) = (Utc(r.EffectiveFrom), Utc(r.EffectiveTo));
        link.Description = Clean(r.Description);
        if (r.UsedIn is not null) link.UsedIn = r.UsedIn.Select(Clean).OfType<string>().Distinct().ToList();
        link.Dependency = Clean(r.Dependency) ?? link.Dependency;
        return null;
    }

    private static async Task<IResult> StatusAsync(string id, AssetLinkStatusRequest request, IWipStore<AssetLink> links, ICurrentUserAccessor user, CancellationToken ct)
    {
        var link = await ScopedAsync(links, id, user, ct);
        if (link is null) return NotFound("Asset link");
        var status = OneOf(Statuses, request.Status);
        if (status is null) return Invalid("Status", "Status must be Active or Inactive.");
        if (status == link.LinkStatus) return Conflict($"{link.LinkNo} is already {status}.");
        link.LinkStatus = status;
        History(link, user, $"Marked {status}{(Clean(request.Reason) is { } reason ? $" – {reason}" : "")}");
        await links.UpdateAsync(link.Id, Touch(link, user), ct);
        return Results.Ok(Row(link));
    }

    private static async Task<IResult> CloneAsync(string id, IWipStore<AssetLink> links, IEventLogger log, ICurrentUserAccessor user, CancellationToken ct)
    {
        var source = await ScopedAsync(links, id, user, ct);
        if (source is null) return NotFound("Asset link");
        var copy = Stamp(new AssetLink
        {
            LinkNo = await links.NextNumberAsync(Client(user), "link_no", "LNK-", 5, ct),
            Primary = Copy(source.Primary), Linked = source.Linked.Select(Copy).ToList(), RelationshipType = source.RelationshipType, LinkLevel = source.LinkLevel,
            LinkStatus = source.LinkStatus, EffectiveFrom = source.EffectiveFrom, EffectiveTo = source.EffectiveTo, Description = source.Description,
            UsedIn = [.. source.UsedIn], Dependency = source.Dependency
        }, user);
        History(copy, user, $"Cloned from {source.LinkNo}");
        await links.CreateAsync(copy, ct);
        await log.LogAsync("AssetLink", copy.Id, copy.LinkNo, EventAction.Created, ct);
        return Results.Created($"{Root}/{copy.Id}", Row(copy));
    }

    private static LinkedAssetRef Copy(LinkedAssetRef a) => new() { Code = a.Code, Name = a.Name, Type = a.Type, Location = a.Location, Relationship = a.Relationship, Status = a.Status };

    private static async Task<IResult> AddLinkedAsync(string id, AssetRefInput request, IWipStore<AssetLink> links, IWipStore<AssetLinking> register, ICurrentUserAccessor user,
        CancellationToken ct)
    {
        var link = await ScopedAsync(links, id, user, ct);
        if (link is null) return NotFound("Asset link");
        if (Clean(request.Code) is not { } code) return Invalid("Code", "Asset is required.");
        if (link.Linked.Any(a => Same(a.Code, code))) return Conflict($"{code} is already linked in {link.LinkNo}.");
        var save = new SaveAssetLinkRequest(new AssetRefInput(link.Primary.Code, link.Primary.Name, link.Primary.Type, link.Primary.Location),
            [.. link.Linked.Select(a => new AssetRefInput(a.Code, a.Name, a.Type, a.Location, a.Relationship, a.Status)), request], link.RelationshipType, link.LinkLevel,
            link.EffectiveFrom ?? link.CreatedAt ?? DateTime.UtcNow, link.EffectiveTo, link.Description, link.LinkStatus, link.UsedIn, link.Dependency);
        if (await ApplyAsync(link, save, links, register, user, ct) is { } error) return error;
        History(link, user, $"Linked {code.ToUpperInvariant()}");
        await links.UpdateAsync(link.Id, Touch(link, user), ct);
        return Results.Ok(Row(link));
    }

    private static async Task<IResult> RemoveLinkedAsync(string id, string code, IWipStore<AssetLink> links, ICurrentUserAccessor user, CancellationToken ct)
    {
        var link = await ScopedAsync(links, id, user, ct);
        if (link is null) return NotFound("Asset link");
        if (!link.Linked.Any(a => Same(a.Code, code))) return NotFound($"{code} in {link.LinkNo}");
        if (link.Linked.Count == 1) return Conflict($"{code} is the only linked asset; delete the link instead.");
        link.Linked.RemoveAll(a => Same(a.Code, code));
        History(link, user, $"Unlinked {code.ToUpperInvariant()}");
        await links.UpdateAsync(link.Id, Touch(link, user), ct);
        return Results.Ok(Row(link));
    }

    private static async Task<IResult> DeleteAsync(string id, IWipStore<AssetLink> links, IEventLogger log, ICurrentUserAccessor user, CancellationToken ct)
    {
        var link = await ScopedAsync(links, id, user, ct);
        if (link is null) return NotFound("Asset link");
        await SoftDeleteAsync(links, link, user, ct);
        await log.LogAsync("AssetLink", link.Id, link.LinkNo, EventAction.Deleted, ct);
        return Results.NoContent();
    }

    public sealed record BulkDeleteRequest(List<string>? Ids);

    private static async Task<IResult> BulkDeleteAsync(BulkDeleteRequest request, IWipStore<AssetLink> links, ICurrentUserAccessor user, CancellationToken ct)
    {
        var deleted = 0;
        foreach (var id in (request.Ids ?? []).Distinct())
        {
            if (await ScopedAsync(links, id, user, ct) is not { } link) continue;
            await SoftDeleteAsync(links, link, user, ct);
            deleted++;
        }

        return Results.Ok(new { deleted });
    }
}
