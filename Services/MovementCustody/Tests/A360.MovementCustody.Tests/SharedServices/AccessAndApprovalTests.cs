using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using A360.Domain.Entities;
using A360.Domain.Workflows;
using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Repository.Repositories;
using A360.MovementCustody.Tests.Infrastructure;
using A360.Repository.Activity;
using A360.Repository.Outbox;
using A360.Repository.Repositories;
using A360.Security;
using A360.Workflows.Repository.Repositories;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Driver;

namespace A360.MovementCustody.Tests.SharedServices;

public sealed class FakeCallerAccess(CallerAccess? access) : ICallerAccessProvider
{
    public Task<CallerAccess?> GetAsync(CancellationToken cancellationToken = default) => Task.FromResult(access);
}

[Collection(MongoCollection.Name)]
public sealed class AccessAndApprovalTests(MongoFixture mongo)
{
    private static HttpContextAccessor SignedIn(string user = "asha")
    {
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(A360ClaimTypes.UserName, user)], "test", A360ClaimTypes.UserName, A360ClaimTypes.Role))
        };
        return new HttpContextAccessor { HttpContext = context };
    }

    private static CallerAccess Limited(List<string>? sites = null, List<string>? categories = null, params string[] roles) =>
        new("asha@x", false, [], [.. roles], new CallerScope(sites, categories));

    // ------------------------------------------------------------------ site / category scope

    [Fact]
    public async Task A_user_limited_to_a_site_and_category_cannot_act_on_assets_elsewhere()
    {
        var database = mongo.NewDatabase();
        var here = await Seed.AssetAsync(database, "AR000501", siteId: "SITE-1", category: "Tools");
        var otherSite = await Seed.AssetAsync(database, "AR000502", siteId: "SITE-2", category: "Tools");
        var otherCategory = await Seed.AssetAsync(database, "AR000503", siteId: "SITE-1", category: "Vehicles");
        var scope = new AssetAccessScope(new FakeCallerAccess(Limited(["SITE-1"], ["Tools"])), new MongoAssetCatalog(database), SignedIn());

        Assert.Null(await scope.CheckAsync([here], CancellationToken.None));

        var denial = await scope.CheckAsync([here, otherSite, otherCategory], CancellationToken.None);
        Assert.Equal(["AR000502", "AR000503"], denial!.Assets.Order());
    }

    [Fact]
    public async Task Unrestricted_users_and_background_jobs_pass_and_an_unreachable_administration_fails_closed()
    {
        var database = mongo.NewDatabase();
        var asset = await Seed.AssetAsync(database, "AR000504", siteId: "SITE-9");
        var catalog = new MongoAssetCatalog(database);

        Assert.Null(await new AssetAccessScope(new FakeCallerAccess(Limited()), catalog, SignedIn()).CheckAsync([asset], default));
        // HttpContextAccessor keeps one ambient context per async flow: clear it to play a background job.
        var background = new HttpContextAccessor { HttpContext = null };
        Assert.Null(await new AssetAccessScope(new FakeCallerAccess(Limited(["SITE-1"])), catalog, background).CheckAsync([asset], default));

        var signedIn = SignedIn();
        await Assert.ThrowsAsync<SourceModuleUnavailableException>(() =>
            new AssetAccessScope(new FakeCallerAccess(null), catalog, signedIn).CheckAsync([asset], default));
    }

    [Fact]
    public void Asset_ids_are_found_in_every_kind_of_request_and_record()
    {
        var movement = new AssetMovementRequest("Transfer", [new MovementAsset { AssetId = "A1" }, new MovementAsset { AssetId = "A2" }],
            null, null, null, null, null, null, null);
        var bulk = new BulkAssetMovementRequest([movement with { Assets = [new MovementAsset { AssetId = "A3" }] }]);
        var checkOut = new CheckOutAssetsRequest(["A4"], new Custodian { CustodianType = "Employee", CustodianName = "x" },
            null, null, null, null, null, null);
        var reservation = new AssetReservation { Items = [new ReservationItem { AssetId = "A5" }] };
        var custody = new CustodyRecord { AssetId = "A6" };

        var ids = AssetReferences.From([movement, bulk, checkOut, reservation, custody, "not a request", 42]);

        Assert.Equal(["A1", "A2", "A3", "A4", "A5", "A6"], ids.Order());
    }

    // ------------------------------------------------------------------ approver roles

    [Fact]
    public async Task A_level_for_a_role_can_only_be_decided_by_a_holder_of_that_role()
    {
        var settings = new ApprovalTaskSyncSettings();
        var level = new MovementApprovalStep { Level = 1, Role = "Asset Manager", Status = MovementApprovalStepStatus.Pending };

        Assert.NotNull(await ApproverRoles.RefusalAsync(level, new FakeCallerAccess(Limited(roles: "Store Keeper")), settings, default));
        Assert.Null(await ApproverRoles.RefusalAsync(level, new FakeCallerAccess(Limited(roles: "asset manager")), settings, default));
        Assert.Null(await ApproverRoles.RefusalAsync(level, new FakeCallerAccess(Limited() with { FullAccess = true }), settings, default));

        // A level naming a user is checked by the workflow itself; enforcement can be turned off.
        Assert.Null(await ApproverRoles.RefusalAsync(new MovementApprovalStep { Level = 1, Role = "Asset Manager", UserName = "ravi" }, new FakeCallerAccess(Limited()), settings, default));
        Assert.Null(await ApproverRoles.RefusalAsync(level, new FakeCallerAccess(Limited()), new ApprovalTaskSyncSettings { EnforceApproverRoles = false }, default));
    }

    // ------------------------------------------------------------------ audit reason

    [Fact]
    public async Task Audit_events_keep_the_reason_given_by_the_endpoint_or_the_reason_header()
    {
        var database = mongo.NewDatabase();
        var accessor = SignedIn("ravi");
        accessor.HttpContext!.Request.Headers[EventReason.Header] = "Quarterly re-allocation";
        var logger = new EventLogger(new EventLogRepository(database), "MovementCustody", new FakeCurrentUser(), accessor);

        await logger.LogWithReasonAsync("AssetMovement", "m1", "MR-2026-0001: Rejected", EventAction.Rejected, "Wrong destination");
        await logger.LogAsync("AssetMovement", "m2", "MR-2026-0002", EventAction.Updated);

        var events = await database.GetCollection<EventLog>("event_logs").Find(FilterDefinition<EventLog>.Empty).SortBy(e => e.EntityId).ToListAsync();
        Assert.Equal("Wrong destination", events[0].Reason);
        Assert.Equal(EventAction.Rejected, events[0].Action);
        Assert.Equal("tester", events[0].PerformedBy);
        Assert.NotNull(events[0].CreatedAt);
        Assert.Equal("Quarterly re-allocation", events[1].Reason);
    }

    // ------------------------------------------------------------------ approval tasks in Workflows

    /// <summary>Plays the Workflows service: PUT /api/workflow-approval-tasks/by-source into the real repository.</summary>
    private sealed class WorkflowsStub(WorkflowApprovalTaskRepository tasks) : HttpMessageHandler
    {
        public bool Down { get; set; }
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            if (Down)
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }

            var sync = await request.Content!.ReadFromJsonAsync<ApprovalSyncRequest>(cancellationToken);
            await tasks.SyncFromSourceAsync(sync!, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, false) { BaseAddress = new Uri("http://workflows/") };
    }

    [Fact]
    public async Task Movement_approvals_reach_the_workflow_task_list_and_follow_each_decision()
    {
        var database = mongo.NewDatabase();
        var tasks = new WorkflowApprovalTaskRepository(database);
        await tasks.CreateIndexesAsync();
        var movements = new AssetMovementRepository(database);
        var clock = new ManualClock(DateTimeOffset.UtcNow);
        var sync = new ApprovalTaskSync(database, new MongoOutbox(database, "MovementCustody", clock), new ApprovalTaskSyncSettings(), clock);
        var workflows = new WorkflowsStub(tasks);
        var dispatcher = new OutboxDispatcher(database, [new ApprovalSyncHandler(new StubFactory(workflows))],
            new OutboxSettings { BackoffSeconds = 1 }, NullLogger<OutboxDispatcher>.Instance, clock);

        var movement = await movements.CreateAsync(new AssetMovement
        {
            MovementNumber = "MR-2026-0042", MovementType = "Transfer", Status = AssetMovementStatus.Requested,
            RequestedBy = "asha", CreatedAt = DateTime.UtcNow,
            ApprovalSteps =
            [
                new MovementApprovalStep { Level = 1, Role = "Operations Head", Status = MovementApprovalStepStatus.Pending },
                new MovementApprovalStep { Level = 2, Role = "Asset Manager", Status = MovementApprovalStepStatus.Waiting }
            ]
        });

        // Workflows is down at first: the send is retried, nothing is lost or doubled.
        workflows.Down = true;
        Assert.Equal(1, await sync.RunOnceAsync(default));
        Assert.Equal(new OutboxRunResult(0, 1, 0), await dispatcher.RunOnceAsync(default));
        workflows.Down = false;
        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(new OutboxRunResult(1, 0, 0), await dispatcher.RunOnceAsync(default));

        var mine = await tasks.GetPendingForAsync("someone", ["Operations Head"], false, null);
        Assert.Equal("MR-2026-0042", Assert.Single(mine).SourceNumber);
        Assert.Empty(await tasks.GetPendingForAsync("someone", ["Asset Manager"], false, null));

        // Level 1 approves: its task closes as Approved and level 2 becomes the pending one.
        movement.ApprovalSteps[0].Status = MovementApprovalStepStatus.Approved;
        movement.ApprovalSteps[0].ActedBy = "ravi";
        movement.ApprovalSteps[1].Status = MovementApprovalStepStatus.Pending;
        movement.UpdatedAt = DateTime.UtcNow.AddSeconds(1);
        await movements.UpdateAsync(movement.Id, movement);
        clock.Advance(TimeSpan.FromSeconds(5));
        await sync.RunOnceAsync(default);
        await dispatcher.RunOnceAsync(default);

        Assert.Empty(await tasks.GetPendingForAsync("someone", ["Operations Head"], false, null));
        Assert.Single(await tasks.GetPendingForAsync("someone", ["Asset Manager"], false, null));

        // Cancelled: the waiting level closes.
        movement.Status = AssetMovementStatus.Cancelled;
        movement.UpdatedAt = DateTime.UtcNow.AddSeconds(2);
        await movements.UpdateAsync(movement.Id, movement);
        await sync.RunOnceAsync(default);
        await dispatcher.RunOnceAsync(default);

        var all = await database.GetCollection<A360.Workflows.Domain.Entities.WorkflowApprovalTask>(WorkflowApprovalTaskRepository.CollectionName)
            .Find(FilterDefinition<A360.Workflows.Domain.Entities.WorkflowApprovalTask>.Empty).SortBy(task => task.Level).ToListAsync();
        Assert.Equal([ApprovalTaskStatus.Approved, ApprovalTaskStatus.Closed], all.Select(task => task.Status));
        Assert.Equal("ravi", all[0].DecidedBy);

        // Running again with nothing new changes nothing: same states, same keys.
        var calls = workflows.Calls;
        await sync.RunOnceAsync(default);
        await dispatcher.RunOnceAsync(default);
        Assert.Equal(calls, workflows.Calls);
    }

    [Fact]
    public async Task An_older_approval_state_arriving_late_does_not_overwrite_a_newer_one()
    {
        var database = mongo.NewDatabase();
        var tasks = new WorkflowApprovalTaskRepository(database);
        await tasks.CreateIndexesAsync();
        ApprovalSyncRequest State(long version, string status, bool awaiting) => new(
            "Movement & Custody", "Asset Movement", "m1", "MR-1", null, "x", awaiting, "asha", null, null, null, version, null, null,
            [new ApprovalSyncStep(1, "Asset Manager", null, null, status, null, null, null)]);

        await tasks.SyncFromSourceAsync(State(200, ApprovalTaskStatus.Approved, false));
        await tasks.SyncFromSourceAsync(State(100, ApprovalTaskStatus.Pending, true));

        Assert.Empty(await tasks.GetPendingForAsync(null, ["Asset Manager"], false, null));
    }

    [Fact]
    public void Drafts_are_not_sent_and_ownership_changes_go_to_the_configured_role()
    {
        Assert.Null(ApprovalTaskSync.Of(new AssetMovement { Status = AssetMovementStatus.Draft, ApprovalSteps = [new MovementApprovalStep()] }));

        var change = ApprovalTaskSync.Of(new OwnershipChangeRequest
        {
            Id = "c1", RequestNumber = "OWC-000001", Status = OwnershipChangeStatus.PendingApproval, RequestedBy = "asha"
        }, "Finance");
        Assert.True(change.AwaitingDecision);
        Assert.Equal("Finance", Assert.Single(change.Steps).Role);
    }
}
