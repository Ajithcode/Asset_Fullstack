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
| Gateway | routed to `wip-cluster` (checked in `ApiGateway/.../appsettings.json`): `/api/operator-console`, `job-orders`, `work-centers`, `wip-items`, `wip-links`, `wip-permits`, `traceability`, `wip-materials`, `wip-progress`, `wip-alerts`, `live-wip`, `wip-issues`, `progress-logs`, `production-outputs`. **NOT routed (no entry in the gateway file): `/api/material-requirements` and `/api/quality-gates`** — through the gateway they answer 404. Photos go to the Media service (`/api/media/upload`, routed to `media-cluster`) |
| Optional calls | The calls added with the WIP update (station events, progress-log detail, materials, quality gate, options) are *optional*: **any** error (404 from the missing gateway routes included) just leaves that part empty and the screen falls back to its previous behaviour. They never turn the module into "WIP service not available" (only the core reads do) |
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
| `GET /api/job-orders/{id}/events?limit=` | Progress timeline (activity) when the station feed is not there | `limit` 1–2000 | `[{eventType, eventTime, remarks, stageNo, stageName, fromState, toState …}]` (newest first) |
| `GET /api/operator-console/stations/{stationId}/events?limit=` | Progress / Job history: activity (lines of this job only; ready-made text) | `limit` 1–200 (we send 50); `stationId` = the picked station, else the job's current stage station | `[{time, text, eventType, source, stationId, jobOrderNo, stageNo}]` newest first |
| `GET /api/progress-logs/jobs/{jobId}/detail` | Activity: progress entries are merged into the timeline ("Progress 40% · note") | – | `{progress, stages, tasks, trend, entries[{timestamp, progressPercentage, remarks, stage …}], attachments[{id, fileName, url, label …}]}` |
| `GET /api/operator-console/options` | Drop-downs of Report Issue (types, severities); hold / reject reasons are read and kept in the state (no screen uses them yet) | – | `{rejectReasons[], issueTypes[{value,label,wipIssueType}], holdReasons[], severities[]}` |
| `GET /api/operator-console/jobs/{id}/materials` | Material Verification: expected parts | – | `[{code, name, batch, batches[], uom, issued, consumed}]` (the job's BOM lines, else the order's planned materials). A part with `consumed ≥ issued > 0` is shown as installed (serial "Consumed") |
| `GET /api/material-requirements/jobs/{jobId}` | Fallback when `…/materials` is empty / missing | – | `{job, kpis, lines[{materialCode, description, uom, required, issued, consumed, stage …}], stageNeeds}`; **not routed by the gateway** |
| `GET /api/quality-gates/gates` | Quality Check: checklist of the gate whose `stage` = the current stage name (else `station` = our station) | – | `[{gateCode, gateName, stage, station, checks[{parameter, spec, kind Numeric/Visual, min, max, unit, defectCode}]}]`; **not routed by the gateway** |
| `GET /api/quality-gates/inspections` | Quality Check: reuse the Pending inspection of this job at the gate | `jobOrderNo, gate, result=Pending` | page `{items[{id, inspectionNo …}]}` (a bare list is read too) |
| `GET /api/quality-gates/defect-codes` | Quality Check, only for a failed check without its own `defectCode` (an NCR needs one) | – | `[{code, name, category}]` |
| `GET /api/live-wip/commands/{id}` | repository method `commandState` (state of the blink command; no screen polls it yet) | – | `{state, commandNo …}` |
| `GET /api/wip-items/resolve?identifier=` | Scan Asset, Traceability search | `identifier` = serial / barcode / EPC / item no. | `{item{id, wipItemNo, itemCode, itemDescription, serialNo, barcode, rfidEpc, jobOrderId, jobOrderNo, carrierId, currentStationId, currentStageNo/Name, lastLocationName, wipStatus, qualityStatus …}, activeLink, carrierLocation}`; 404 `{message}` when unknown |
| `GET /api/wip-alerts/feed?hours=24` | Alerts tile + sheet | `hours` 1–720 | `{since, total, bySeverity, byKind, items:[{kind (Issue/SLA/Routing), id, reference, title, category, severity, related, time}]}` |
| `GET /api/traceability/items/{identifier}` , `GET /api/traceability/jobs/{id}` | Traceability screen (API mode; `ApiWipRepository.trace`): item = identifier typed / scanned, else the job's tag; job = `serverId`. Either may fail (404 item → job part alone) | – | item: `{item, location[], process[], material{inputBatches[], events[]}, quality[], carrierHistory[{carrierId, linkedFrom, linkedUntil, isActive}], timeline[]}`; job: `{jobOrderNo, inputs[{itemCode, batchNo, quantity, unit}], stages[{stage, events, first, last}], outputBatch, output{good, reject, scrap}, serials[{serialNo, wipItemNo, wipStatus, qualityStatus}]}` |

### Commands

| Call | Our action | Request body (C# record) | Notes |
|---|---|---|---|
| `POST /api/operator-console/jobs/{id}/scan` | Scan Asset (after the job is found) | `ConsoleScanRequest{identifier, carrierId, stageNo, stationId, registerIfMissing, itemCode, linkMethod}` — we send `identifier, stationId, stageNo, carrierId, linkMethod:"Barcode"` | 409 `{message}` when the item belongs to another job; `warnings[]` e.g. "scanned at X but stage runs at Y" (shown as SnackBar) |
| `POST /api/operator-console/jobs/{id}/stages/{stageNo}/start` | Start Stage (Readiness) | `StageActionRequest{overrideReason, approvedBy, eventTime}` (none sent) | refused (409/400) when permits / predecessor rules fail |
| `POST /api/operator-console/jobs/{id}/stages/{stageNo}/complete` | Handover & Sync "Confirm handover" | `StageActionRequest{passed (default true), goodQuantity, rejectQuantity, result, remarks, overrideReason}` — we send `passed:true, remarks:"Handed over to …"` | |
| `POST /api/operator-console/jobs/{id}/tasks/{taskId}/complete` | Execute (tool task), Material (when all parts in), Quality | `TaskInstanceRequest{completed, evidenceUrls, result, remarks}` — we send `completed:true` + `result` (`Pass`/`Fail` for quality) + `remarks` | `{taskId}` = task instance `id` |
| `POST /api/operator-console/jobs/{id}/consume` | Material Verification "Confirm install" | `ConsumeMaterialCommand{itemCode, itemName, materialId, quantity, unit, stageNo, warehouseId, binId, batchNo, serialNo, unitCost, returnedQuantity, scrapQuantity, stockDeductedAtIssue, substitutionFor, substitutionReason, wipItemId, remarks}` — we send `itemCode, itemName, quantity, serialNo, stageNo` | |
| `POST /api/operator-console/jobs/{id}/issues` | Report Issue / Delay | `ConsoleIssueRequest{title (required), issueType, description, severity, estimatedDelayMinutes, stopsWork, materialShortageItem, affectedQuantity, evidenceUrls, stageNo}` — we send `title = issueType = chosen type, description, severity (Low/Medium/High/Critical), stopsWork = "blocks task", stageNo` | `stopsWork:true` ⇒ server moves the job **On Hold** (lifecycle) and starts a delay interval. The reply is the issue (`id` Mongo, `issueId` "ISS-…"): the server number replaces our local one on screen |
| `POST /api/media/upload` (Media service, multipart `file` + `category=wip-evidence`) | every WIP photo (issue, quality, progress evidence) | – | `{url}`; a failed upload never blocks the action: a SnackBar says "n photo(s) could not be uploaded." |
| `POST /api/wip-issues/{id}/attachments` | Report Issue photo (after the issue was created; `{id}` = the issue's Mongo id) | `IssueAttachmentRequest{fileName}` — **the endpoint stores only a name / URL**, so we send the Media URL | 409 when the same name is already attached |
| `POST /api/quality-gates/inspections` | Quality Check Submit (only when there is no Pending inspection of the job at the gate) | `CreateInspectionRequest{gateCode, jobOrderId, wipItemNo, inspector}` | |
| `PUT /api/quality-gates/inspections/{id}/progress` | Quality Check Submit | `InspectionProgressRequest{checks[{index, measured \| visual Pass/Fail}], evidence[], inspector}` — `evidence` = the Media URLs of the photos | 409 when already decided |
| `POST /api/quality-gates/inspections/{id}/decision` | Quality Check Submit | `InspectionDecisionRequest{decision Pass/Fail, inspector, remarks, ncr{defectCode, quantity, disposition, severity}}` — Pass when every line passes (numeric: inside `min..max`), else Fail with an NCR (`defectCode` of the first failed line, else the first of `defect-codes`; quantity 1, disposition Rework, severity Major) | then `POST tasks/{id}/complete` (Pass/Fail) as before |
| `POST /api/progress-logs/jobs/{jobId}/attachments` | Progress & Output evidence photos | `ProgressAttachmentRequest{fileName, url, label}` — metadata only, the file is in Media | |
| `POST /api/operator-console/jobs/{id}/resume` | "Resume" on a job on hold | – | target = the job's `resumeToStatus` or In Progress |
| `POST /api/operator-console/jobs/{id}/hold` | (not used yet: our hold only comes from an issue) | `ConsoleHoldRequest{reason, block}` | |
| `POST /api/operator-console/jobs/{id}/output` | (not used: see gaps) | `RecordOutputCommand{stageNo, totalQuantity, goodQuantity, rejectQuantity, reworkQuantity, scrapQuantity, firstPassQuantity, rejectReasons, machineId, shift, … completedItemIds, scrappedItemIds, remarks}` | |
| `POST /api/live-wip/carriers/{carrierId}/blink?seconds=` | **"Blink trolley"** button (`WipCarrierRow`: Asset Job overview and Traceability, shown where the job's carrier is; LED style of the sub-asset panel) | – | 202 `{accepted, commandId, commandNo, state}` → SnackBar "Trolley LED blinking for 10 s (command …)"; **501** (no device gateway) → "No tracker device gateway is configured on this server." |

After **every** command the job is read again (`GET …/jobs/{id}`), so the server's state replaces our optimistic change.

### Known, not used by the 12 screens
`/api/job-orders/{id}/stages`, `/task-instances`, `/stages/{n}/arrive`, `/api/wip-links` (link / transfer / carriers),
`/api/wip-materials/jobs/{id}/lines` (+ `reconciliation`, `reserve`), `/api/wip-progress`, `/api/live-wip/*`
(summary, stations, items, search, queues, aging, queue-board, `carriers`, `carriers/{id}/read` = RFID read request),
`/api/wip-issues/{id}` (+ `updates`, status, actions: our issue is only created + photos), `/api/progress-logs`
(POST a log / `jobs/{id}/status`: our note is not sent), `/api/quality-gates/{ncrs, rework-orders, fpy, pareto}`.

## 2. Screen by screen

| # | Screen | Endpoints | Mapping / what is real | Gaps |
|---|---|---|---|---|
| 1 | **My Workplace** | `GET work-centers/stations` (picker), `operator-console/stations/{code}/jobs`, `job-orders`, `wip-alerts/feed` | Station picker card (saved in shared_preferences `wip.station`). Counts = our usual getters over the merged job list; **Alerts = feed total** (Issue + SLA + Routing, 24 h). Operator name = signed-in user. Shift 08:00–17:00 and "Line 01" stay constants unless the station has `productionLine` | no "my jobs" / "assigned to me" API (jobs are per station); shift = no API |
| 2 | **My Jobs** | `station jobs` + `job-orders` (search, status, paging) | One list, deduplicated by job order no.; station rows win. Badge: lifecycle `On Hold/Blocked`→On hold, `In Progress/Rework/Pending Verification`→In progress, `Completed/Closed/Cancelled`→Done, else stage `Pending/Queued` + `arrivedAt` → Ready, not arrived → Awaiting. Tabs / search stay client-side over the loaded 100 | job-orders paging beyond 100 not wired; "asset name" = `jobName` (or `linkedAssets[0]` as code) because the list has no asset record |
| 3 | **Scan Asset** | `GET wip-items/resolve`, `POST …/scan` | Camera / NFC / manual / hardware scan → local job match first, then `resolve` (`jobOrderNo` → job, added to the list if new) → `scan` places the item at our station + stage; server warnings shown | `registerIfMissing` never sent (an unknown item is "no job found"); tag shown = `barcode / rfidEpc / serialNo` of the first WIP item |
| 4 | **Asset Job** | `GET operator-console/jobs/{id}` | Stage stepper = `stages[]` (Completed/Skipped = done; `currentStage.stageNo` = current); tasks of the current stage only (`taskCount/tasksDone` of other stages = 0); activity = `events` | per-stage task counts for non-current stages; "operator assigned" not in the API (`assignedTo` exists on stage / task but not "mine") |
| 5 | **Stage Readiness** | `GET wip-permits/jobs/{id}/check` | Checks = "Item scanned at the station" (`items` not empty) + one per **permit requirement line** (`satisfied`, `detail`). Tapping a check = "check again" (re-reads the job); we cannot flip a server check. **Start Stage** → `POST stages/{n}/start` | readiness rules such as "asset in correct zone", "tag online", "operator certified" **do not exist** (only permits and item presence) |
| 6 | **Execute / Tool results** | `POST tasks/{taskId}/complete` | Task = the server task mapped to "execute" by name | **no measurement points, tool, torque limits or calibration** in the API: the 4-point table stays an app-side form, only completing the task is sent. Tool online/offline is local |
| 7 | **Material verification** | `GET operator-console/jobs/{id}/materials` (fallback `material-requirements/jobs/{id}`), `POST …/consume`, `POST tasks/{id}/complete` | Expected parts = the job's material lines (code, name, batch / unit). "Confirm install" = consume `itemCode/itemName/quantity/serialNo/stageNo`; the material task is completed when all required parts are in. Parts installed on the phone stay installed after a re-read; parts the server already shows as consumed appear as installed ("Consumed") | no serial stock list: in api mode **any non-empty serial that was not used yet is accepted** (the server's consume has the last word); expected quantity per part is `issued` (the console list has no "required"); no parts = "No expected parts" screen |
| 8 | **Quality check** | `GET quality-gates/gates`, `GET/POST quality-gates/inspections`, `PUT …/progress`, `POST …/decision`, then `POST tasks/{id}/complete` | The checklist = the gate of the current stage (visual lines Pass / Fail, numeric lines a value checked against `min..max`). Submit = inspection + values + photos as `evidence` + decision (Pass, or Fail with NCR). No gate for the stage (or `quality-gates` not routed, as on the gateway today) = the app-side yes/no list and task complete only, as before | gate found by stage name (case-insensitive) or station; photos: Media URL list (`evidence`), no separate attachment endpoint; NCR defect code / quantity are not asked (first failed line's code, quantity 1); the local inspection id `INS-…` is shown only when no gate |
| 9 | **Report issue / delay** | `POST …/issues`, `POST wip-issues/{id}/attachments`, `GET operator-console/options` | type → `issueType`+`title`, severity, description, "blocks" → `stopsWork`; server puts the job On Hold; read-back confirms. Type / severity lists from `options`. Server issue number (`ISS-…`) replaces the local one; photos: Media upload → attachment | `estimatedDelayMinutes` not asked; an issue's later updates / status (`wip-issues/{id}/updates`) not used |
| 10 | **Progress & Output** | `GET stations/{id}/events`, `GET job-orders/{id}/events`, `GET progress-logs/jobs/{id}/detail`, `POST progress-logs/jobs/{id}/attachments` | Activity = station feed lines of the job (else job events) + progress-log entries; evidence photos → Media → progress-log attachments | **progress note and output disposition have no endpoint use** (`POST output` needs quantities per stage; `POST /api/progress-logs` not sent) — they stay local |
| 11 | **Traceability** | `GET wip-items/resolve` (search), `GET traceability/items/{identifier}`, `GET traceability/jobs/{id}` | api mode shows the service's sections: Location / Process / Material / Quality / Carrier history (item) and Inputs / Stages / Output / Serials (job); the local genealogy (sub assets, zone visits, tool, operator) is demo only | item part needs the identifier typed / scanned or the job's `tag`; times shown as HH:mm only |
| 12 | **Handover & Sync** | `POST stages/{n}/complete` | Confirm handover (stage complete, `passed:true`) after local rules (all tasks done); destination = the **next stage's `stationId`** | no endpoint to scan / validate a destination zone (our local check compares the text); carrier transfer (`wip-links/transfer`) not sent; "Sync now" = refresh |

## 3. Gap list (short)

> Update (backend `6bc95f08` + `c11a2c63` + `942b7c34`): gaps 5, 8, 11, 12 are closed (see "Closed" below); gaps 1–4, 6, 7, 9, 10, 13, 14 are still open.

1. **No "my jobs"** — only per station; the station picker is the workaround. No shift API.
2. **Task instances have no status field** — done = `completedAt != null`; no "in progress" per task.
3. **No readiness rules** other than permits and "item at station" (zone / tag online / operator checks are demo-only).
4. **No measurement points / tool / torque / calibration** and **no QC checklist questions** — only "complete task" with a result.
5. ~~No expected sub-assets (BOM)~~ **closed**: `operator-console/jobs/{id}/materials` (+ `material-requirements`). Still: no BOM *per stage* (the list is the whole job) and no serial stock list.
6. **No asset record on a job**: `jobName` stands in for the asset name; item fields (`itemDescription`, `barcode`) are used when an item is at the station.
7. **Task kind is a keyword guess** from the task name (verify / material / execute / quality); the API has only `executionMethod` and free names.
8. ~~Photos / evidence are local paths~~ **closed** for issue, quality and progress evidence (Media upload → issue attachment / inspection `evidence` / progress-log attachment). Not sent: `evidenceUrls` of `POST …/issues` (we attach after create instead) and `TaskInstanceRequest.evidenceUrls`.
9. **Handover**: no destination-scan validation API; stage `complete` is the only call.
10. **Output** (`POST output`) needs quantities; our Progress screen does not collect them yet.
11. ~~Server issue ids not read back~~ **closed** (number shown). Still: the job's issues (`/api/wip-issues` board) are not listed.
12. ~~`blink` has no button~~ **closed**: "Blink trolley" (Asset Job overview, Traceability); the device gateway may answer **501** (handled).
13. `stationId` path value is assumed to be the **station code** (the code compares `stage.StationId`; the work-center response gives `stationCode`).
14. Cloud gateway: the WIP routes exist in the gateway config, but a360demo does not run the WIP cluster yet — hence `WIP_DATA_MODE=demo` everywhere.

### Still missing / to ask the backend (new)
15. **Gateway routes for `/api/quality-gates` and `/api/material-requirements`** are missing in `ApiGateway/.../appsettings.json` (the code is in the WIP service). Until they exist the Quality Check keeps its app-side checklist and Material uses `operator-console/jobs/{id}/materials` only (both degrade quietly).
16. `/api/operator-console/jobs/{id}/materials` has no *required* quantity or serial list; the NCR of a failed inspection needs defect code / quantity / disposition that the operator is not asked for.
17. `/api/wip-issues/{id}/attachments` and `/api/progress-logs/jobs/{id}/attachments` store a name / URL only; uploading goes through Media (category `wip-evidence`, free text on the server).
18. Station events carry text only (no structured fields besides `eventType`, `stageNo`); the Progress screen shows them as lines.

### Sub assets (Asset service, same update)
`GET /api/asset-hierarchy` items now carry `hierarchyType` (`Physical` / `Functional`; the filter `?hierarchyType=` exists on the backend). The app reads the field tolerantly: **missing = Physical**, and only Physical items take part in the sub-asset index (`SubAssetIndex.build`), so a Functional child is never listed as a sub asset and a Functional parent has none. The current demo server (field absent) behaves exactly as before.

## 4. Material requests (Inventory service, from Material Verification)

Source: `Services/Inventory/.../Endpoints/WoWipIntegrationEndpoints.cs`, `Contracts/WoWipContracts.cs`,
`Ledger/WoWipIntegration.cs`. Base URL `INVENTORY_BASE_URL` (office port **5550**; cloud = the one gateway, route
`/api/inventory/{**catch-all}`), same Bearer / `clientId` / `tenantId` as the other calls. Root
`/api/inventory/integration-wo-wip`. Used only with `WIP_DATA_MODE=api`; demo keeps requests in memory.
Code: `lib/features/wip/data/wip_materials.dart`, `widgets/wip_material_requests.dart`; tests
`test/wip_material_request_test.dart`.

| Call | Used for | Sent / read |
|---|---|---|
| `GET …/form-options` | item drop-down of the form | `items[{value: item id, label: "CODE – Name"}]`; on failure the form offers the expected part only |
| `GET …/wip-material-requests?search={jobNo}&pageSize=200` | "Material requests" of the job (pull to refresh) | `items[{requestNumber, referenceNo, itemCode, itemName, uom, quantity, requiredBy, status, transactionId}]`; `search` is a substring match, so rows are filtered to `referenceNo` = job no. |
| `POST …/wip-material-requests` | "Request material" | `source:"WIP"`, `referenceNo` = job order no., `assetJob` = job's asset name, `stage` = current stage name, `itemId` (when in form-options), `itemCode`, `quantity`, `requiredBy`, `requestedBy` = signed-in user, `remarks`, `externalReference` (reused when the same request is retried) |

Status chip: server `Pending / Approved / Rejected`; **Issued** = Approved with a `transactionId` (stock posted).
The button shows when the scanned serial does not match / was already used, or the part is short (demo: no unused
serial; api: `materials` issued ≤ consumed, or `material-requirements` issued < required).
Errors show the server's message (400 field messages) in a SnackBar and never change the WIP module's state.
