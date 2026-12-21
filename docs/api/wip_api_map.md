# WIP / Operations — API map (our 12 screens ↔ WIP service)

Source: the backend `backend` branch, cloned read-only at `docs/backend_wip/` (gitignored). **There is no mobile doc: the
C# code is the truth.** Files read: `Services/WIP/Api/A360.Wip.Api/Endpoints/*.cs`, `Contracts/*.cs`, `Operations/*.cs`,
the domain entities (`JobExecution.cs`, `WipTracking.cs`, `MaterialConsumption.cs`) and the gateway routes in
`ApiGateway/A360.ApiGateway/appsettings.json`.

Code: `lib/features/wip/data/api_wip_repository.dart` (`ApiWipRepository`, reads + commands + mapping), switch and state
in `wip_state.dart` (`WipNotifier`). Tests: `test/wip_api_test.dart` (mocked dio).

## 0. How the app talks to it

| Topic | Value |
|---|---|
| Switch | dart-define / env key `WIP_DATA_MODE` = `demo` (default in **every** `env/*.json`) or `api` |
| Base URL | `WIP_BASE_URL` (default demo cloud; office port **5440**; cloud = the one gateway) — `wipBaseUrl`, `wipDioProvider`, `wipClientProvider` |
| Auth / tenant | the same `AuthInterceptor` (Bearer, refresh once on 401) and `tenantQuery` (`clientId`, `tenantId` on every call) as Tracking / Administration |
| Gateway | every prefix below is routed to `wip-cluster` (checked: `/api/operator-console`, `job-orders`, `work-centers`, `wip-items`, `wip-links`, `wip-permits`, `traceability`, `wip-materials`, `wip-progress`, `wip-alerts`, `live-wip`, `wip-issues`, `production-outputs`) |
| JSON | camelCase. Times are UTC (a value without an offset is read as UTC) |
| Errors | `OperationResult`: **400** `ValidationProblem` (`errors`), **404** `{message}`, **409** `{message}`. Our `ApiException` keeps the server `message` |
| Not deployed | **404 or 403 from any WIP call** = state `WipLoadStatus.unavailable` → every screen shows **"WIP service not available"** + Retry. No crash, **no fallback to demo data**. Any other error (500, timeout) = retryable error state, also without demo data. A refused *action* (409 "permit missing", 400) shows the server message once as a SnackBar and the job is read again |
| Exception to the rule | `GET /api/wip-items/resolve` answers **404 `{message: "No WIP item matches '…'"}`** for an unknown code. That one is "not found", not "no service" (we check the message text) |

Identity used by the screens: `WipJob.id` = **job order number** (`JOB-00438`, shown everywhere, used in our routes);
`WipJob.serverId` = the Mongo id every endpoint wants (`{id}` must be a valid ObjectId, else 400 "Invalid job order id").

## 1. Endpoints used

### Reads

| Call | Used for | Request | Response fields we read |
|---|---|---|---|
| `GET /api/work-centers/stations` | station picker | – | per station: `stationCode`, `stationName`, `workCenterName`, `productionLine`, `zoneId`, `isActive` (also `workCenterId/Code`, `plant`, `stationType`, `locationId`, `capacity`, `maxWip`, `maxDwellMinutes`) |
| `GET /api/operator-console/stations/{stationId}/jobs` | My Workplace / My Jobs (station jobs) | `stationId` = **`stationCode`** | `{stationId, jobs:[{jobOrderId, jobOrderNo, jobName, priority, lifecycle, health, stageNo, stageName, stageStatus, plannedStart, arrivedAt, waitingMinutes, itemsAtStation, plannedQuantity, goodQuantity}]}` — open stages (Pending/Queued/In Progress/Rework/On Hold) of non-terminal, non-draft jobs |
| `GET /api/job-orders` | My Jobs (all jobs, search / status filter) | `search, status, operationType, category, templateId, assetId, priority, createdFrom, createdTo, page, pageSize` (we send `page=1, pageSize=100`, optional `search`, `status`) | `{items:[{id, jobOrderNo, jobName, status, lifecycleStatus, currentStage, linkedAssets[], location, assignedTo, priority, progressPercentage, isOverdue …}], totalCount, page, pageSize}` |
| `GET /api/operator-console/jobs/{id}?stationId=` | Job, Readiness, Execute, Material, Quality, Progress, Handover (one job) | `stationId` optional (filters `items`) | `jobOrderNo, jobName, productCode, productName, batchNo, lifecycle, nextStatuses, health, progressPercentage, quantities{planned,good,rejected,rework,scrap,uom}, currentStage{id, stageNo, stageName, status, stationId, arrivedAt, actualStart, tasks[{id, taskName, executionMethod, isMandatory, requiresEvidence, completedAt, completedBy, evidenceUrls, result, remarks}]}, stages[{stageNo, stageName, status, completionPercentage, stationId}], items[WipItem view], instructions, actions{canStart, canComplete, canRecord, canHold, canResume}` |
| `GET /api/wip-permits/jobs/{id}/check` | Stage Readiness checks | – | `{canStart, summary, lines[{requirement, satisfied, permitId, detail}], stages[{stageNo, stageName, passed, summary, lines}], permits}` |
| `GET /api/job-orders/{id}/events?limit=` | Progress timeline (activity) | `limit` 1–2000 | `[{eventType, eventTime, remarks, stageNo, stageName, fromState, toState …}]` (newest first) |
| `GET /api/wip-items/resolve?identifier=` | Scan Asset, Traceability search | `identifier` = serial / barcode / EPC / item no. | `{item{id, wipItemNo, itemCode, itemDescription, serialNo, barcode, rfidEpc, jobOrderId, jobOrderNo, carrierId, currentStationId, currentStageNo/Name, lastLocationName, wipStatus, qualityStatus …}, activeLink, carrierLocation}`; 404 `{message}` when unknown |
| `GET /api/wip-alerts/feed?hours=24` | Alerts tile + sheet | `hours` 1–720 | `{since, total, bySeverity, byKind, items:[{kind (Issue/SLA/Routing), id, reference, title, category, severity, related, time}]}` |
| `GET /api/traceability/jobs/{id}` , `GET /api/traceability/items/{identifier}` | Traceability (repository methods `traceJob`, `traceItem`; screen still draws our genealogy model, see gaps) | – | item / job genealogy: events, links, material consumptions, issues |

### Commands

| Call | Our action | Request body (C# record) | Notes |
|---|---|---|---|
| `POST /api/operator-console/jobs/{id}/scan` | Scan Asset (after the job is found) | `ConsoleScanRequest{identifier, carrierId, stageNo, stationId, registerIfMissing, itemCode, linkMethod}` — we send `identifier, stationId, stageNo, carrierId, linkMethod:"Barcode"` | 409 `{message}` when the item belongs to another job; `warnings[]` e.g. "scanned at X but stage runs at Y" (shown as SnackBar) |
| `POST /api/operator-console/jobs/{id}/stages/{stageNo}/start` | Start Stage (Readiness) | `StageActionRequest{overrideReason, approvedBy, eventTime}` (none sent) | refused (409/400) when permits / predecessor rules fail |
| `POST /api/operator-console/jobs/{id}/stages/{stageNo}/complete` | Handover & Sync "Confirm handover" | `StageActionRequest{passed (default true), goodQuantity, rejectQuantity, result, remarks, overrideReason}` — we send `passed:true, remarks:"Handed over to …"` | |
| `POST /api/operator-console/jobs/{id}/tasks/{taskId}/complete` | Execute (tool task), Material (when all parts in), Quality | `TaskInstanceRequest{completed, evidenceUrls, result, remarks}` — we send `completed:true` + `result` (`Pass`/`Fail` for quality) + `remarks` | `{taskId}` = task instance `id` |
| `POST /api/operator-console/jobs/{id}/consume` | Material Verification "Confirm install" | `ConsumeMaterialCommand{itemCode, itemName, materialId, quantity, unit, stageNo, warehouseId, binId, batchNo, serialNo, unitCost, returnedQuantity, scrapQuantity, stockDeductedAtIssue, substitutionFor, substitutionReason, wipItemId, remarks}` — we send `itemCode, itemName, quantity, serialNo, stageNo` | |
| `POST /api/operator-console/jobs/{id}/issues` | Report Issue / Delay | `ConsoleIssueRequest{title (required), issueType, description, severity, estimatedDelayMinutes, stopsWork, materialShortageItem, affectedQuantity, evidenceUrls, stageNo}` — we send `title = issueType = chosen type, description, severity (Low/Medium/High/Critical), stopsWork = "blocks task", stageNo` | `stopsWork:true` ⇒ server moves the job **On Hold** (lifecycle) and starts a delay interval |
| `POST /api/operator-console/jobs/{id}/resume` | "Resume" on a job on hold | – | target = the job's `resumeToStatus` or In Progress |
| `POST /api/operator-console/jobs/{id}/hold` | (not used yet: our hold only comes from an issue) | `ConsoleHoldRequest{reason, block}` | |
| `POST /api/operator-console/jobs/{id}/output` | (not used: see gaps) | `RecordOutputCommand{stageNo, totalQuantity, goodQuantity, rejectQuantity, reworkQuantity, scrapQuantity, firstPassQuantity, rejectReasons, machineId, shift, … completedItemIds, scrappedItemIds, remarks}` | |
| `POST /api/live-wip/carriers/{carrierId}/blink?seconds=` | repository method `blink` (no button yet) | – | 202 accepted; **501** when no device gateway is configured |

After **every** command the job is read again (`GET …/jobs/{id}`), so the server's state replaces our optimistic change.

### Known, not used by the 12 screens
`/api/job-orders/{id}/stages`, `/task-instances`, `/stages/{n}/arrive`, `/api/wip-links` (link / transfer / carriers),
`/api/wip-materials/jobs/{id}/lines` (+ `reconciliation`, `reserve`), `/api/wip-progress`, `/api/live-wip/*`
(summary, stations, items, search, queues, aging). The data they return (planned material lines, live station
occupancy) has no field on our current screens; see the gap list.

## 2. Screen by screen

| # | Screen | Endpoints | Mapping / what is real | Gaps |
|---|---|---|---|---|
| 1 | **My Workplace** | `GET work-centers/stations` (picker), `operator-console/stations/{code}/jobs`, `job-orders`, `wip-alerts/feed` | Station picker card (saved in shared_preferences `wip.station`). Counts = our usual getters over the merged job list; **Alerts = feed total** (Issue + SLA + Routing, 24 h). Operator name = signed-in user. Shift 08:00–17:00 and "Line 01" stay constants unless the station has `productionLine` | no "my jobs" / "assigned to me" API (jobs are per station); shift = no API |
| 2 | **My Jobs** | `station jobs` + `job-orders` (search, status, paging) | One list, deduplicated by job order no.; station rows win. Badge: lifecycle `On Hold/Blocked`→On hold, `In Progress/Rework/Pending Verification`→In progress, `Completed/Closed/Cancelled`→Done, else stage `Pending/Queued` + `arrivedAt` → Ready, not arrived → Awaiting. Tabs / search stay client-side over the loaded 100 | job-orders paging beyond 100 not wired; "asset name" = `jobName` (or `linkedAssets[0]` as code) because the list has no asset record |
| 3 | **Scan Asset** | `GET wip-items/resolve`, `POST …/scan` | Camera / NFC / manual / hardware scan → local job match first, then `resolve` (`jobOrderNo` → job, added to the list if new) → `scan` places the item at our station + stage; server warnings shown | `registerIfMissing` never sent (an unknown item is "no job found"); tag shown = `barcode / rfidEpc / serialNo` of the first WIP item |
| 4 | **Asset Job** | `GET operator-console/jobs/{id}` | Stage stepper = `stages[]` (Completed/Skipped = done; `currentStage.stageNo` = current); tasks of the current stage only (`taskCount/tasksDone` of other stages = 0); activity = `events` | per-stage task counts for non-current stages; "operator assigned" not in the API (`assignedTo` exists on stage / task but not "mine") |
| 5 | **Stage Readiness** | `GET wip-permits/jobs/{id}/check` | Checks = "Item scanned at the station" (`items` not empty) + one per **permit requirement line** (`satisfied`, `detail`). Tapping a check = "check again" (re-reads the job); we cannot flip a server check. **Start Stage** → `POST stages/{n}/start` | readiness rules such as "asset in correct zone", "tag online", "operator certified" **do not exist** (only permits and item presence) |
| 6 | **Execute / Tool results** | `POST tasks/{taskId}/complete` | Task = the server task mapped to "execute" by name | **no measurement points, tool, torque limits or calibration** in the API: the 4-point table stays an app-side form, only completing the task is sent. Tool online/offline is local |
| 7 | **Material verification** | `POST …/consume`, `POST tasks/{id}/complete` | "Confirm install" = consume `itemCode/itemName/quantity/serialNo/stageNo`; the material task is completed when all required parts are in | **expected parts list is not in the API** (the endpoint `wip-materials/jobs/{id}/lines` lists *consumed* lines, there is no BOM per stage), so the sub-asset list stays empty in api mode until the backend exposes it; the serial-in-stock check (`matchSerial`) has no server source |
| 8 | **Quality check** | `POST tasks/{id}/complete` (`result` Pass/Fail, `remarks` = notes) | | **no checklist / questions endpoint**: the yes/no list is app-side; **photos are not uploaded** (needs Media upload → `evidenceUrls`); inspection id is local |
| 9 | **Report issue / delay** | `POST …/issues` | type → `issueType`+`title`, severity, description, "blocks" → `stopsWork`; server puts the job On Hold; read-back confirms | server issue id (`ISS-…`) is not read back (our local `ISS-01xx` id is shown); photos not sent; `estimatedDelayMinutes` not asked |
| 10 | **Progress & Output** | `GET …/events` | timeline = server events | **progress note / evidence / output disposition have no endpoint** use (`POST output` needs quantities per stage; we do not ask them) — they stay local |
| 11 | **Traceability** | `GET wip-items/resolve` (search); `traceJob` / `traceItem` ready | search finds jobs through the item resolve | **the genealogy tree still shows our local model** (sub assets, zone visits); wiring `traceability/*` needs a design for its event / material / link lists |
| 12 | **Handover & Sync** | `POST stages/{n}/complete` | Confirm handover (stage complete, `passed:true`) after local rules (all tasks done); destination = the **next stage's `stationId`** | no endpoint to scan / validate a destination zone (our local check compares the text); carrier transfer (`wip-links/transfer`) not sent; "Sync now" = refresh |

## 3. Gap list (short)

1. **No "my jobs"** — only per station; the station picker is the workaround. No shift API.
2. **Task instances have no status field** — done = `completedAt != null`; no "in progress" per task.
3. **No readiness rules** other than permits and "item at station" (zone / tag online / operator checks are demo-only).
4. **No measurement points / tool / torque / calibration** and **no QC checklist questions** — only "complete task" with a result.
5. **No expected sub-assets (BOM) per stage**; `wip-materials/…/lines` lists consumed material. The Material screen is empty in api mode.
6. **No asset record on a job**: `jobName` stands in for the asset name; item fields (`itemDescription`, `barcode`) are used when an item is at the station.
7. **Task kind is a keyword guess** from the task name (verify / material / execute / quality); the API has only `executionMethod` and free names.
8. **Photos / evidence** are local paths: need Media upload then `evidenceUrls`.
9. **Handover**: no destination-scan validation API; stage `complete` is the only call.
10. **Output** (`POST output`) needs quantities; our Progress screen does not collect them yet.
11. **Server issue ids** not read back; issues of the job (`/api/wip-issues`) are not listed.
12. `live-wip/carriers/{id}/blink` is wired in the repository but has no button; the device gateway may answer **501**.
13. `stationId` path value is assumed to be the **station code** (the code compares `stage.StationId`; the work-center response gives `stationCode`).
14. Cloud gateway: the WIP routes exist in the gateway config, but a360demo does not run the WIP cluster yet — hence `WIP_DATA_MODE=demo` everywhere.
