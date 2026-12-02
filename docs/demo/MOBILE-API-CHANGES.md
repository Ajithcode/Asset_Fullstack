# Asset360 mobile: API changes and integration note

For: Max (Flutter, branch `Asset_Mobile`). Written 2026-11-30 from the code on `demo/customer-api` / `demo/customer`.
Test base URL: **https://a360demo.purpleiq.ai** (dev stack). All values below are fake samples. No credentials are in this note.
Sign-in, `clientId` / `tenantId` and the older endpoint list are in `docs/MOBILE-API-HANDOFF.md` (19 Nov). That part has not changed.

Every REST call: `Authorization: Bearer <accessToken>`, plus `?clientId=CLT-1001&tenantId=TENANT-DEFAULT` on Tracking / Administration calls (values from the sign-in `user` object).
Every WebSocket: browsers and Flutter cannot rely on a header, so pass the same JWT as **`?access_token=<accessToken>`** (an `Authorization: Bearer` header on the upgrade request also works, if your WebSocket client can send one). No valid token = HTTP 401 and no socket. Use `wss://` on the demo host.

---

## 1. LIVE LOCATION (most important)

**Rule: the app never resolves a zone itself.** The worker picks the zone (median RSSI over a few windows + hysteresis, so a tag does not flip between zones). The server sends the result; the app shows `zoneId` / `zoneName` exactly as received. Do not compare RSSI, do not pick "strongest gateway" on the phone.

### 1.1 Fast mode: how it works

1. The worker resolves a tag's zone and stores it, and on every **zone change** publishes it on Redis pub/sub.
2. The Tracking service pushes it to every open socket at once (typically well under a second).
3. Every **5 s** (`RealTimeLocation:TagLivePollSeconds`) the socket also re-reads the stored state and sends any difference. This is the safety net if a push is missed or Redis is down.

You do not have to do anything for this: connect, read messages.

### 1.2 Socket

```
wss://a360demo.purpleiq.ai/api/real-time-location/tags/live?access_token=<JWT>
```

Optional filters (same as the REST `GET /api/real-time-location/tags`): `minutes` (only tags heard in the last N min, default 1440, max 10080), `siteId`, `floorPlanId`, `zoneId`, `zonedOnly=true` (only tags whose gateway is plotted on a floor plan).
The client sends nothing. (Read and discard; just close with code 1000 when leaving the screen.) The server pings every 30 s.

### 1.3 Snapshot (first message after connect)

```json
{
  "type": "snapshot",
  "serverTime": "2026-11-30T10:15:00.123Z",
  "total": 2, "online": 1, "plotted": 2, "withAsset": 1,
  "tags": [
    {
      "tagId": "c30000aabb01",
      "gatewayId": "ac233fc0ffee",
      "deviceId": "AC233FC0FFEE",
      "gatewayName": "GW Hall A",
      "timestamp": "2026-11-30T10:14:52Z",
      "status": "online",
      "connection": "Online",
      "rssi": -62, "battery": 87,
      "plotted": true,
      "zoneId": "2395c570-5a95-49b0-b2ce-8fb3ae20e7a2", "zoneName": "Hall A", "zoneCode": "A",
      "floorPlanId": "fp-001", "floorName": "Ground Floor", "buildingName": "Block 1",
      "siteId": "site-1", "siteName": "Head Office",
      "locationPath": "Head Office › Block 1 › Ground Floor › Hall A",
      "x": 42.5, "y": 61.0,
      "trackingTagId": "BLE-002901", "tagStatus": "Assigned",
      "asset": { "assetRegistrationId": "AR000123", "assetTag": "PUMP-01", "assetName": "Cooling Pump 01",
                 "category": "Equipment", "assetType": "Pump", "status": "Active" },
      "assetSource": "tag-management",
      "matchIssues": []
    }
  ]
}
```

**`serverTime`** (new, 30 Nov): UTC ISO-8601 with milliseconds, on every `snapshot` and `update` frame. Use it as the server's clock: `skew = serverTime - phoneNow` on each frame, and compute ages (`now - timestamp`, Online / Idle / Offline in section 4) with `phoneNow + skew`, so a wrong phone clock does not show a wrong status. Field names are camelCase. `tagId` is always lower case. `x` / `y` are the gateway's point on the floor plan in percent (0-100, from the top-left), not an asset coordinate: several tags at one gateway share it. `asset` is null for a tag not linked to an asset (the asset object also carries `department`, `condition`, `criticality`, `manufacturer`, `model`, `serialNumber`).

### 1.4 Update (only when something changed)

```json
{
  "type": "update",
  "serverTime": "2026-11-30T10:15:07.456Z",
  "total": 2, "online": 1, "plotted": 2, "withAsset": 1,
  "changed": [ { "tagId": "c30000aabb01", "gatewayId": "ac233fc0ffee2", "zoneId": "ea8e3483-8d75-4b90-abbe-8d04a84bc158", "zoneName": "Hall B", "...": "full row, same as in the snapshot" } ],
  "seen": [ { "tagId": "c30000aabb02", "gatewayId": "ac233fc0ffee", "timestamp": "2026-11-30T10:15:07Z",
              "status": "online", "connection": "Online", "rssi": -70, "battery": 85 } ],
  "removed": [ "c30000aabb09" ]
}
```

| Key | What to do |
|---|---|
| `changed` | New tag, or the tag is now in another zone / on another gateway, or its asset link changed. Full row: **replace** the tag in your state, move the asset to the new `zoneId` / `zoneName`. A zone change is the "moving" moment (the web shows Moving for 60 s after it). |
| `seen` | Same tag, same place, only a newer reading. Update `timestamp`, `rssi`, `battery`, `connection`, `status` of that tag. Zone does not change. |
| `removed` | Tag dropped out of the window / filters: remove it (no location). |

Match tags to assets by `tagId` (case-insensitive) against the tags of the asset (overview `tags[]`) or by `asset.assetRegistrationId`.
If a `changed` tag has an asset your list does not know (e.g. a new asset), re-read the overview (section 2); the web waits about 2.5 s and calls it once.

### 1.5 Fallback, reconnect, reconcile

* **Reconnect:** when the socket closes, retry with backoff 2 s, 4 s, 8 s, 16 s, then 30 s max; reset the counter after a successful open. On every reconnect you get a fresh **snapshot**, so replace your whole tag state with it. Do not merge.
* **While the socket is not open:** poll `GET /api/real-time-location/overview` every **10 s** (web: `POLL_MS`), and show "polling" instead of "real-time".
* **While the socket is open:** still re-read the overview about every **60 s** (web: `SOCKET_RECONCILE_MS`) for KPIs / events / lists, and right after a zone change (debounced, max once per ~2.5 s).
* App goes to background: close the socket (code 1000), reconnect and use the new snapshot on resume.
* Do not rely on push alone: a `changed` row is authoritative, but the snapshot and overview are the truth after any gap.

### 1.6 "No location" and "stale" rule

The server decides; the app only shows it.

* A tag has **no live location** when the worker has not updated it within the presence window (**60 s on live, 120 s on the dev/demo stack**; `Location:StaleSeconds` / `Alerts:PresenceSeconds`, min 15 s) or the worker has no device for it. Such a tag comes back with `plotted: false`, null zone / floor / site fields and `matchIssues` containing `"location-stale"` (or `"gateway-not-plotted"` when the gateway is simply not on a floor plan).
* Show **"No location"** (no marker, no zone) for: `plotted == false`, or `zoneId == null`, or `matchIssues` has `location-stale`. Do **not** keep showing the last zone as if it were current.
* The web overview uses the same idea: `freshness` = `Live` (≤ 2 min) / `Stale` (≤ 10 min) / `Offline` / `Unknown` (never heard), and `lastValidLocationAt` is the last time it really had a location. Show "last seen <time ago>" from that.
* `status` on a row is the raw reading status (e.g. `online`); `connection` is `Online` / `Idle` / `Offline`, the same 2 / 10 min rule as gateways and the overview (section 4).
* The "No location" reasons the web shows (use the same words): no tag linked; tag not heard by any gateway yet; tag offline; gateway not plotted in a zone on a floor plan.

---

## 2. Overview REST endpoint (page load)

```
GET /api/real-time-location/overview?clientId=CLT-1001&tenantId=TENANT-DEFAULT&siteId=<optional>&floorPlanId=<optional>
```

Call it on load, then as described in 1.5. `floorPlanId` limits "assets in view" to the plan shown (empty = all floors).

```json
{
  "generatedAt": "2026-11-30T10:15:00Z",
  "kpis": { "assetsInView": 3, "moving": 1, "stationary": 1, "unknown": 1, "locationAlerts": 1 },
  "assets": [
    {
      "assetId": "AR000123", "assetTag": "PUMP-01", "name": "Cooling Pump 01", "assetType": "Pump",
      "operationalStatus": "Active", "technology": "BLE",
      "tracker": "C30000AABB01", "tags": ["C30000AABB01"],
      "location": {
        "gatewayId": "AC233FC0FFEE", "gatewayName": "GW Hall A",
        "zoneId": "2395c570-5a95-49b0-b2ce-8fb3ae20e7a2", "zoneName": "Hall A",
        "floorName": "Ground Floor", "buildingName": "Block 1",
        "siteId": "site-1", "siteName": "Head Office", "floorPlanId": "fp-001",
        "locationPath": "Head Office › Block 1 › Ground Floor › Hall A",
        "method": "Estimated", "basis": "BLE proximity", "accuracy": "Zone level",
        "at": "2026-11-30T10:14:52Z"
      },
      "freshness": "Live",
      "movement": "Moving",
      "lastZoneChangeAt": "2026-11-30T10:12:30Z",
      "lastValidLocationAt": "2026-11-30T10:14:52Z",
      "locationSource": "BLE Proximity", "accuracy": "Zone level",
      "confidence": "High", "confidenceBasis": "…", "gatewaysHearing": 2, "signalMarginDb": 9, "rssi": -62,
      "activeLocationAlerts": 0,
      "expected": null, "comparisonStatus": "Not set", "comparisonNote": "…"
    }
  ],
  "gateways": [ { "deviceId": "AC233FC0FFEE", "name": "GW Hall A", "type": "Gateway", "model": "…", "connectivity": "Online",
                  "lastSeenAt": "2026-11-30T10:14:59Z", "tagsHeard": 4, "zoneName": "Hall A", "floorName": "Ground Floor",
                  "floorPlanId": "fp-001", "plotted": true, "siteId": "site-1" } ]
}
```

What the mobile list needs: zone (`location.zoneName`, `location.zoneId`), device (`tracker` / `tags[]`, `location.gatewayName`), last seen (`lastValidLocationAt`, `location.at`), status (`freshness`). `location` is null when the asset has no location; then show "No location" (1.6). `movement` is Moving (zone changed in the last 5 min), Stationary (live, same zone) or Unknown (not live).
Related (unchanged): `GET /api/real-time-location/events` (`range` 1h|24h|7d, `page`, `pageSize`, `assetId`, `eventType`) and `GET /api/real-time-location/assets/{assetId}/trail` (`range` 30m|1h|24h|7d).

---

## 3. Zone names

* The zone is identified by its **ID** (`zoneId`, a GUID such as `2395c570-5a95-49b0-b2ce-8fb3ae20e7a2`: the floor-plan zone id; the demo zones are named `ZONE_1` ... `ZONE_4`). The **name** is read from MDM (master data) by that ID **at read time**. If someone renames a zone in MDM, every endpoint (overview, tags/live, alerts, history) returns the new name on the next read; stored copies are also synced.
* The server caches the MDM names for 30 s. The app should therefore **not cache zone names longer than about 60 s** (best: do not store names at all, show what the last message says, and key your own state by `zoneId`).
* Never use the name as a key or compare names between screens; compare `zoneId`.
* If `zoneName` is null but `zoneId` is set, look the ID up in the zones list below, else show the ID.
* **Zones list (new, 30 Nov): `GET /api/real-time-location/zones`** (`clientId` / `tenantId` as usual; optional `?zoneId=`). Every drawn zone with its current MDM name. Use it to map any `zoneId` (live socket, zone visits, alerts, overview) to the current name; load it on start and again at most every ~60 s (or when an unknown `zoneId` appears).

```json
[ { "zoneId": "2395c570-5a95-49b0-b2ce-8fb3ae20e7a2", "mdmZoneId": "6b091709d56074949ee6857d", "name": "Hall A", "code": "22",
    "floorPlanId": "de034bcb-9136-488f-b187-33000b673c1d", "floorName": "Groundfloor", "siteId": "6b07cba0d56074949ee6854e", "siteName": "Head Office" } ]
```

  **Scope:** the list is limited to the signed-in user's own client / tenant (from the JWT `client_id` / `tenant_id` claims). The `clientId` / `tenantId` query parameters are accepted but ignored: they can never show another tenant's zones. A user of another tenant gets `[]` (checked 30 Nov with a throw-away user of another tenant, now deleted).
  `zoneId` = the id used everywhere else; `mdmZoneId` = the zone's id in master data (for reference); `name` = current MDM name. Sorted by floor, then name.

---

## 4. Device status rule

* **Online**: last heard ≤ **2 min** ago. **Idle**: ≤ **10 min**. **Offline**: older than 10 min or never heard.
* Gateways / repeaters: one rule everywhere (IoT Device Management, Dashboard, Real-Time Location popup). Last seen = newest reading of the device itself (a repeater also counts when a gateway hears its beacon). `assets in range` = distinct tags heard in the last 2 min.
  * `GET /api/dashboards/network-status/gateways` (with `clientId`, `tenantId`): list with `status` per device. **New (30 Nov), additive:** `name` (Device Management name), `type` (`"repeater"` for a device in the NetworkServer's `Aggregation:RepeaterTags` list, even if it is registered as a Gateway in Device Management; otherwise taken from its Device Management type, `"gateway"` unless that says repeater) and `assetsInRange` (distinct tags the device heard in the last 2 min: the number the web popup shows; always equal to `tagCount` (it is the same number, added under a clearer name); only tags on the NetworkServer's allowed list are ever stored, so nothing else is counted). Existing fields are unchanged. Live version (same objects): `wss://a360demo.purpleiq.ai/api/dashboards/network-status/gateways/live?access_token=<JWT>`.
  * The overview's `gateways[].connectivity` uses the same 2 / 10 min rule.

```json
{ "gatewayId": "ac233fc29bfc", "name": "Gateway_01", "type": "gateway", "status": "Online", "assetsInRange": 10,
  "assetCount": 10, "tagCount": 10, "lastSeenAt": "2026-11-30T07:44:10Z", "assets": [ { "assetId": "AR000001", "…": "…" } ], "unlinkedTagIds": [] }
```
  There is no tag allow-list: every tag heard in the last 2 min counts, linked to an asset or not.
* Tags / assets: overview `freshness` is `Live` (≤ 2 min) / `Stale` (≤ 10 min) / `Offline`; `assets[].tags` / telemetry rows have `connectivity` `Online` / `Idle` / `Offline` with the same 2 / 10 min limits (`GET /api/tracking-telemetry/...`).
* **`tags/live` and `GET /api/real-time-location/tags`:** the `connection` field (snapshot rows, `changed` rows and `seen` entries) now uses the same rule: time since `timestamp` ≤ 2 min `Online`, ≤ 10 min `Idle`, older `Offline` (BUGS #87, fixed 2026-11-30). Same field name and type; values are `Online` / `Idle` / `Offline`. The raw `status` field is unchanged (e.g. `online`) and no longer affects `connection`. The `online` counter of the snapshot / update is the number of tags with `connection` = `Online`, so it now counts tags heard within 2 min. Because `connection` only changes when a new reading arrives, a tag that goes quiet is not re-sent: the app should still derive the label from `timestamp` while the screen is open (`now - timestamp`, with the same 2 / 10 min limits) and use `connection` for the first paint.

---

## 5. Locate + LED / Buzzer (`/ws/locate`)

```
wss://a360demo.purpleiq.ai/ws/locate?access_token=<JWT>[&tagid=c30000aabb01]
```

(Same host; Caddy sends `/ws/*` to the gateway.) Send JSON text frames, receive JSON text frames. `tagid` in the URL subscribes at once; otherwise subscribe by message.

### 5.1 Requests

| Send | Meaning |
|---|---|
| `{"type":"subscribe","tagid":"c30000aabb01"}` | Look up the tag's gateway. Repeat every few seconds if you use it as live follow (the web does). |
| `{"type":"led","tagid":"…","color":3,"onMs":200,"offMs":200,"cycles":25,"brightness":100}` | Blink LED (options may be nested as `"led":{...}`). Defaults 3 / 300 / 300 / 10 / 100. |
| `{"type":"buzzer","tagid":"…","beepMs":300,"pauseMs":300,"cycles":5,"level":0}` | Beep. Defaults 300 / 300 / 5 / 0. |
| `{"type":"both","tagid":"…","led":{…},"buzzer":{…}}` | LED + buzzer in one gateway message. |
| `{"type":"off","tagid":"…"}` | Stop LED and buzzer. |
| `{"type":"unsubscribe"}` | Stop receiving. Then close the socket (1000). |

A command with a `tagid` re-subscribes to that tag first.

### 5.2 Replies, in order

```json
// 1. first reply to subscribe (also sent after a command that re-subscribes)
{ "type":"subscribed","tagid":"c30000aabb01","gatewayid":"ac233fc0ffee","lastSeen":"2026-11-30T10:14:52Z","rssi":-58,"mqttConnected":true,
  "topics":{"action":"/gw/ac233fc0ffee/action","response":"/gw/ac233fc0ffee/response"} }
// 2. the command went to the gateway
{ "type":"commandSent","reqId":1234,"command":"led","tagid":"c30000aabb01","gatewayid":"ac233fc0ffee","sentAt":"2026-11-30T10:15:00Z","options":{"color":3,"onMs":200,"offMs":200,"cycles":25,"brightness":100} }
// 3. gateway accepted (not done yet)
{ "type":"commandStatus","reqId":1234,"command":"led","status":"accepted","code":1,"message":"Gateway accepted the command." }
// 4. FINAL result (one per command)
{ "type":"commandStatus","reqId":1234,"command":"led","status":"completed","code":2,"error":0,"message":"Tag is blinking." }
```

Also: `{"type":"response","tagid","gatewayid","topic","receivedAt","payload":{…}}` (raw gateway message, can be ignored), `{"type":"actionSent"…}`, `{"type":"unsubscribed"}`.

**Final `status` values:** `completed` (code 2, error 0: tag is blinking / beeping / off), `failed` (code 2 with error ≠ 0, or a gateway error code), `timeout` (no final answer in time).

### 5.3 Errors and timeouts

```json
{ "type":"error","message":"Tag 'c30000aabb01' is out of the gateway's command range: no gateway heard it directly in the last 30 s (repeaters cannot send commands). Bring the tag closer to the gateway." }
{ "type":"commandStatus","status":"failed","code":671,"message":"Gateway error 671: the tag did not respond. The gateway could not reach or command the tag." }
{ "type":"commandStatus","status":"timeout","message":"No answer from the gateway in time." }
{ "type":"error","message":"tagid is empty." }
{ "type":"error","message":"Send a tagid with the command (or subscribe to a tag first)." }
```

Show the `message` text to the user as is.
`Gateway error <code>[/<error>]: …` carries the gateway's own code (671 = the tag was not reachable by the gateway).

* **Backend timeout: 90 s** (`Locating:CommandTimeoutSeconds`) from `commandSent` to the final answer. The web UI waits 100 s on its side so the server's result wins. Use **95-100 s** in the app, and show a spinner until `completed` / `failed` / `timeout`.
* **Commands only work when a real gateway hears the tag directly.** The server picks the strongest direct reading of a commandable gateway in the last 30 s (`Locating:GatewayWindowSeconds`). A tag heard only through a repeater, or not heard at all, gets the "out of the gateway's command range" error. That is a physical limit: tell the user to bring the tag closer to the gateway.
* A location on the map does not guarantee the command will work (the zone may come from a repeater).
* Only one command at a time per tag is sensible; disable the buttons while one is pending. Closing the socket cancels the wait (the tag still finishes its pattern).
* Helper REST: `GET /api/locating/tags/{tagid}/gateway` (same lookup, 404 if not heard), `GET /api/locating/tags/{tagid}/commands?limit=20` (history and outcome of recent commands).

---

## 6. Location History (visits)

**New endpoint (30 Nov): `GET /api/tag-ids/zone-visits`.** It reads `ZoneVisit` (one document per stay in a zone, written by the fast resolver), so the history matches the live zone exactly (no flipping between gateways). Use it instead of `asset-movement?history=true` for history lists. `asset-movement` is unchanged (counts / older shape), but its visits are built from raw gateway readings and can be noisier.

```
GET /api/tag-ids/zone-visits?assetId=AR000123&from=2026-11-29T10:00:00Z&to=2026-11-30T10:00:00Z&page=1&pageSize=50
```

| Param | Meaning |
|---|---|
| `assetId` | Optional. Asset ID (`AR000123`) or asset code. Omit = all assets that have a tag linked in Tag Management. |
| `tagId` | Optional. Only this tag. |
| `from`, `to` | ISO UTC. **Default: last 24 h.** Max period **31 days** (else 400). A visit is returned when it overlaps the period (started before `to` and ended after `from`, or is still open). |
| `page`, `pageSize` | 1-based; pageSize 1-200 (default 10). |

**Newest first** (by `enteredAt`).

```json
{ "from": "2026-11-29T10:00:00Z", "to": "2026-11-30T10:00:00Z", "total": 3, "page": 1, "pageSize": 50, "totalPages": 1,
  "items": [
    { "visitId": "c30000aabb01:1795864174173", "assetRegistrationId": "AR000123", "assetCode": "PUMP-01", "assetName": "Cooling Pump 01",
      "tagId": "c30000aabb01", "zoneId": "9b61f2c8-4525-4d8e-b3c7-4f5b4d3c75ad", "zoneName": "Hall C", "fromZoneName": "Hall A", "fromZoneId": "2395c570-5a95-49b0-b2ce-8fb3ae20e7a2",
      "enteredAt": "2026-11-30T09:12:00Z", "exitedAt": null, "isCurrent": true, "durationSec": 3120.4 },
    { "visitId": "c30000aabb01:1795860000000", "assetRegistrationId": "AR000123", "assetCode": "PUMP-01", "assetName": "Cooling Pump 01",
      "tagId": "c30000aabb01", "zoneId": "2395c570-5a95-49b0-b2ce-8fb3ae20e7a2", "zoneName": "Hall A", "fromZoneName": null, "fromZoneId": null,
      "enteredAt": "2026-11-30T07:00:00Z", "exitedAt": "2026-11-30T09:12:00Z", "isCurrent": false, "durationSec": 7920.0 } ] }
```

* **Zone In** = `enteredAt`; **Zone Out** = `exitedAt`. `exitedAt: null` / `isCurrent: true` = the asset is still there: show "Current", time spent so far = `durationSec` (calculated at request time).
* `durationSec` = time spent in the zone, seconds. `fromZoneName` = the zone of the tag's previous visit (null for the first one ever).
* `zoneName` = current MDM name of `zoneId` (section 3); key by `zoneId`. If a tag lost its signal the visit is closed at its last-seen time.
* A parked asset has one visit (current). The web page shows each visit as "Entered Zone" (+ "Departed Zone" when closed) with the time spent.
* Needs the fast resolver (ZoneVisit is only written in fast mode, which is on for the demo stack).
* **`tagLinked` and `tagId` (new, 30 Nov, top level of the response, additive).** The call stays `200` with `items: []` in every case; use these two to tell the cases apart: `tagLinked: false` = no tag is linked to the asset in Tag Management (show "No tag linked"); `tagLinked: true` with `total: 0` = a tag is linked but has no visit in the period (show "No history yet"). `tagId` = the linked tag when exactly one matched, else `null` (also `null` when you ask for all assets). Only tags of the caller's own client / tenant count; an asset of another tenant looks like "no tag linked".
* `fromZoneId` (new, 30 Nov, additive) is next to `fromZoneName`: the zone id of the previous visit (null for the first). Use the zones list (section 3) to turn either id into the current name.
* One asset, old shape: **`GET /api/tag-ids/asset-movement/{assetId}`** (`assetId` = asset ID or code, optional `from` / `to`, same period rules) returns the **asset item itself** (`assetRegistrationId`, `assetCode`, `tagIds`, `history[]` …), not the page wrapper, and **404** `{ "message": "No tags in Tag Management are mapped to asset 'AR999999'." }` when no tag is mapped. The list endpoint `GET /api/tag-ids/asset-movement` is unchanged. Checked by API on 30 Nov.
* Older `asset-movement` response (still available) for reference: `GET /api/tag-ids/asset-movement?history=true&assetId=...&from=...&to=...` (same period rules, `history[]` with `zoneName`, `from`, `to`, `minutes`, `fromPlace`).
* Manual events (older feature, optional): `GET /api/location-events`.

---

## 7. Sub assets and the Live Tracking / Locate link

### 7.1 Sub assets in Asset List

Sub assets are items of **Asset Hierarchy**, not a field of the asset.

```
GET /api/asset-hierarchy        → flat array of every item (no paging)
```
```json
[ { "id": "h-1", "itemKind": "Asset", "parentId": null, "parentName": null, "name": "Laptop 01", "assetTag": "LAP-01",
    "assetTypeName": "Laptop", "status": "Active", "childCount": 1, "assetRegistrationId": "AR000123" },
  { "id": "h-2", "itemKind": "Part", "parentId": "h-1", "parentName": "Laptop 01", "name": "Mouse wire", "assetTag": null,
    "assetTypeName": "Cable", "status": "Active", "childCount": 0, "assetRegistrationId": null } ]
```

**`assetRegistrationId` (new, 30 Nov, additive):** set for every node that is a registered asset (the node's `assetTag` matches a registered, not deleted asset), else `null` (parts / systems / floors without a registration). It is also on `GET /api/asset-hierarchy/{id}` and on the create / update responses. Use it instead of matching on the tag: it is the id for tag lookup (7.2), the deep link (7.3), history and alerts.

Web logic (`asset-list.ts`, `loadSubAssets`): build a map by `id`; for each item with a `parentId`, take the parent; if the parent's `itemKind` is `Asset` and it has an `assetTag`, the item is a sub asset of the list row whose **asset tag** equals that tag (compare upper-case, trimmed). Sort sub assets by name. Show kind (`itemKind`), type (`assetTypeName`), `status`, `childCount`. If the call fails, show the list without sub assets. An item that is itself an Asset with a tag also gets a "Sub asset of <parent name>" note. Deeper levels: use `childCount` and `parentId` to walk down the same flat list.

### 7.2 Locate / Live Tracking from a sub asset

A sub asset has **no tag of its own**: it moves with its parent. The bulb (LED / buzzer) and location (live tracking) buttons on a sub asset act on the **parent** asset (the row it is listed under). Steps:

1. Find the tag linked to the asset in Tag Management: **`GET /api/tag-ids?assetRegistrationId=AR000123`** (new, 30 Nov: returns only that asset's tag(s); `clientId` / `tenantId` as usual; paged like every list: `{ "items": [...], "total": 1, "page": 1, "pageSize": 10, "totalPages": 1 }`, there is no `totalCount` here). Ignore a row whose `status` is `Inactive`. Row fields: `tagId`, `status`, `assetRegistrationId`, `assetCode`, `assetName`. (Web today still reads all tags and matches on its side; the filter is the cheaper way for the app.)
2. No linked tag → show "No tag linked" (offer to open Tag Management). Do not open the map.
3. Tag found → open Real-Time Location with the deep link below.

### 7.3 Deep link (web route `/tracking-iot/real-time-location`)

```
?asset=<assetRegistrationId>&tag=<tagId>&action=live|signal
```

| Param | Meaning |
|---|---|
| `asset` | Asset ID (assetRegistrationId, e.g. `AR000123`). |
| `tag` | The linked tag id (used first for follow / blink, and as a fallback to find the asset). |
| `action` | `live` = Live Tracking (follow the asset); `signal` = Locate asset panel with the LED / buzzer form open. Anything else is ignored. |

Behaviour on arrival (mirror it in the app):
* The overview is loaded and the asset is found by `asset` or by `tag`. Not found → message "No location yet: <asset> (tag <tag>) has not been heard by a gateway."
* Found but **no location** (not heard / gateway not plotted): the **full plan** is shown the same way, but nothing blinks and nothing is dimmed, plus the message "No location yet for <name>: <reason>" (reasons in 1.6). Live / signal still open.
* Found **with a location** (Locate mode): the map switches to the asset's floor and shows the **FULL floor plan** (no zoom into the zone). The located asset's marker **blinks** (pulsing ring, an individual pin, never hidden in a cluster) and **all other assets are dimmed**. Clear the highlight when the user closes Locate / taps the map. `signal` also opens the LED / buzzer form on it (section 5). `live` follows it: the marker moves as the tag changes zone and the view re-focuses on a zone change (live follow runs over the `/ws/locate` subscribe loop, section 5).
* After handling it the web removes the query from the URL, so a reload does not repeat the action.

---

## 8. Alerts polling ([`MOBILE-ALERTS.md`](MOBILE-ALERTS.md), same folder)

Still valid. The three endpoints (`GET /api/alerts/feed`, `POST /api/alerts/{alertId}/acknowledge`, `POST /api/alerts/acknowledge-all`) and `GET /api/alerts/channels` are unchanged: same paths, params, polling every 10 s with `since` = last `serverTime`, same JSON fields. Since 24 Nov only one field was added (30 Nov, additive): **`zoneId`** on each feed item (see below); nothing was removed or renamed.
* **`zoneId`** (new): the floor-plan zone id of the alert's zone (same id as `zoneId` in the live socket, zone visits and the zones list); `null` for an alert on a non-zone (outdoor) geofence. `zone` stays the display name.
* **Zone rename:** the feed does **not** re-send unchanged alerts. An alert that was already delivered keeps its old `zone` text in the app after a rename in MDM. Keep `zoneId` with the alert and map it to the current name through `GET /api/real-time-location/zones` (section 3) when you show it. A fresh read of the feed already returns the new name.
Other content changes:
* `zone` is now the **current MDM zone name** (resolved from the zone ID at read time), so a renamed zone shows the new name in old and new alerts. The `· floor` suffix of indoor zones is kept (e.g. `Hall A · Ground Floor`).
* Alerts are raised from the worker-resolved zone (same as live location), so enter / exit alerts follow the same zone as the map and use the same stale window (60 s live, 120 s demo).
* Exit alerts: one alert per exit (re-arm after the asset has been back in the zone for `Alerts__ReArmSeconds`, default 120, or the rule cool-down).

---

## 9. What changed since 24 Nov (for mobile)

1. **Live location is push-based now (27 Nov).** `wss://…/api/real-time-location/tags/live?access_token=` pushes each zone change at once (Redis pub/sub), plus a 5 s safety re-read. Handle `snapshot` / `update` (`changed`, `seen`, `removed`). Reconnect with backoff; snapshot replaces state. Polling the overview every 10 s is only the fallback. (section 1)
2. **Zones come from the worker-resolved location (26 Nov).** All readers (overview, live socket, telemetry, movement, asset, alerts) use the same resolved zone. The app must not resolve zones. "No location" when stale / not plotted. (1.6)
3. **Zone names resolved from MDM by `zoneId` at read time (27 Nov).** Renames show up everywhere; do not cache names more than ~60 s; key by `zoneId`. (section 3)
4. **One device status rule (26 Nov; live socket `connection` aligned 30 Nov, BUGS #87):** Online ≤ 2 min, Idle ≤ 10 min, Offline > 10 min, for gateways, repeaters and tags; "assets in range" = tags heard in the last 2 min. (section 4)
5. **Locate LED / buzzer reworked (28 Nov):** commands go only to real gateways (not repeaters) that hear the tag directly; "out of the gateway's command range" error; final gateway reply parsed (`completed` / `failed` with "Gateway error 671 …"); **timeout 90 s**; tag connection key never appears in logs or stored requests. (section 5)
6. **Latest-location readers ignore the worker's `device_trigger=out` documents (24 Nov)**: last seen, rssi, battery, online counts are no longer disturbed by zone-out markers.
7. **Location History = zone visits:** new `GET /api/tag-ids/zone-visits` (30 Nov, reads ZoneVisit: zone in / out or current, time spent, from zone, newest first, paged, default last 24 h, max 31 days). `asset-movement` stays but is no longer used by the web page. (section 6)
8. **Sub assets and deep link:** Asset List sub assets come from `/api/asset-hierarchy`; Locate / Live Tracking from a sub asset goes to the parent via `?asset=&tag=&action=live|signal`. (section 7)
9. **Alerts:** API unchanged since 24 Nov (feed, acknowledge, acknowledge-all, channels); new: zone names via MDM, alerts follow the resolved zone, one exit alert per exit, rule option "Play sound" (`sound` in the feed). (section 8)
10. **Additive API changes for the app (30 Nov), nothing renamed or removed:** `serverTime` on every live-socket frame (1.3); `zoneId` on alert feed items (8); `fromZoneId` on zone-visit rows and top-level `tagLinked` / `tagId` (6); zones list scoped to the caller's tenant (3); `assetRegistrationId` on `/api/asset-hierarchy` items (7.1); `GET /api/tag-ids?assetRegistrationId=` (7.2); ``name`, `type` (repeaters from the NetworkServer list), `assetsInRange` on `/network-status/gateways` (4); new `GET /api/real-time-location/zones` (3); `GET /api/tag-ids/asset-movement/{assetId}` confirmed (item or 404) (6). Doc fixes: zone ids are GUIDs (the earlier samples showed `ZONE_n`, which is the name), and Locate shows the FULL floor plan with the asset blinking and the others dimmed (7.3).
11. Unchanged: sign-in (login → TOTP → JWT, refresh), headers, `clientId` / `tenantId`.

### Not for the app

`/api/real-time-location/dev/...` (latency / ground-truth endpoints, dev only) is a developer tool for the web team; do not use it in the app.

---

## 10. Changes since 30 Nov (baseline backend `fe798a25`, 30 Nov 15:25 IST; checked 2 Dec)

Backend commits after the baseline: `5305ba8d` (Asset Movement report, web only) and `7a993396` (Device Offline / Back Online alerts). Frontend `dfad0112`, `cb158160`, `6f28c02c` are web only. network-service and worker-service: no commits since the baseline. **No endpoint, path, parameter or field was removed or renamed; everything below is additive or data/config.**

| # | Change | Mobile impact |
|---|---|---|
| 1 | **Device Offline / Device Back Online alerts** (`7a993396`, 2 Dec) for gateways and repeaters, through the normal alert feed (full detail in [`MOBILE-ALERTS.md`](MOBILE-ALERTS.md), "Changes since 30 Nov"). | New `eventType` values and two new optional feed fields `deviceId`, `deviceType`. Handle `assetId = null`. |
| 2 | **Alert timing** (dev config + web, 1 Dec). Zone enter / exit alerts: engine pass every 2 s (`Alerts__EngineSeconds`, dev only) and the 4 demo rules now have debounce 0 (no 30 s wait). Web feed poll is now 3 s. | A zone change now alerts about 3-6 s after the resolved zone changes (was 31-35 s). The mobile feed may poll every 3-5 s (10 s is still valid; the endpoint is a cheap read). No API change. |
| 3 | **Gateways added** (data, 1-2 Dec): `Gateway_02` = `AC233FC29C03` and `Gateway_03` = `AC233FC29B68`, plotted on a floor plan zone, next to `Gateway_01` = `ac233fc29bfc`. | `GET /api/dashboards/network-status/gateways` (and its live socket) now lists 3 gateways with `type: "gateway"`. Do not hard-code the device list. |
| 4 | **Repeaters removed from the plan** (data, 2 Dec): `c3000080a95d` (Repeater_ZONE_3) and `c3000080a957` (Repeater_ZONE_2) are no longer plotted on a zone; only `c3000080a956` (Repeater_ZONE_4) is. | They stay in IoT Device Management and in the `network-status/gateways` list (still `type: "repeater"`, `RepeaterTags` is unchanged); they never raise device alerts while unplotted. The app should not assume 3 repeaters. |
| 5 | **Zone name sync** (data, 2 Dec, one-off). MDM is the source of truth: stored fallback names in zones, plots and the tag location state were set to the MDM names (`ZONE_1` ... `ZONE_4`; earlier labels such as "FVMI-2", "Post AOI", "Router", "De panel" are gone). No API or format change; section 3 still applies. | Any zone name cached in the app from before 2 Dec may be one of the old labels: refresh from `GET /api/real-time-location/zones` and key by `zoneId`. Already delivered alerts keep their old `zone` text (feed does not re-send), so map by `zoneId`. |
| 6 | **`deviceId` case.** Device ids are matched case-insensitively on the server (lower-cased, `:` and `-` removed), but responses show the id as registered. The new gateways were registered in **UPPER case** (`AC233FC29C03`), the older ones in lower case (`ac233fc29bfc`). The same device can therefore appear as `AC233FC29B68` in one place and `ac233fc29b68` in another (stored geofence alerts carry whatever the reading used). | Compare and key every `deviceId` / `gatewayId` / `device` **case-insensitively** (lower-case it on receipt, and strip `:` / `-`). Do not use it as a case-sensitive map key. Display text may be shown as received. |
| 7 | **`deviceId` on zone alerts.** `deviceId` / `deviceType` are filled from the stored alert, so geofence Entry / Exit alerts that were stored with the deciding device also return it (e.g. `AL000069` `deviceId` `ac233fc29bfc`, `deviceType` `Gateway`). | Informational only; use `eventType` to tell device alerts from zone alerts, not the presence of `deviceId`. |
| 8 | **Live tags socket `connection` (BUGS #87)** = `Online` ≤ 2 min / `Idle` ≤ 10 min / `Offline` > 10 min. **Status: FIXED, `bf6558e1` (30 Nov 12:23 IST).** It is already in the baseline and in section 4; unchanged since. Verified by API only, not click-tested on a device. | Nothing new. Still derive the label from `timestamp` while the screen is open. |
| 9 | Not for the app: Asset Movement report (web page, export, scheduled e-mail) now reads zone visits, one row per visit (`5305ba8d`). `GET /api/tag-ids/asset-movement` itself is unchanged. | None. |
| 10 | **New, additive, optional** (2 Dec): `GET /api/device-health/live` (status, last seen, tags heard, messages/min, avg/min RSSI, 24 h uptime and open Device Offline alerts per plotted gateway / repeater; devices that are registered but not plotted are listed separately under `notInUse` and are never Offline) and `GET /api/real-time-location/analytics?days=1-30` (zone occupancy, visits and dwell per zone, moves per asset per day, busiest hours, alerts per zone, utilisation). Same bearer token and `clientId` / `tenantId` scoping as the other real-time-location calls; one call each, cached 60 s. | None required: existing endpoints are unchanged. Use them only if the app wants a gateway-health or zone-analytics screen (the app can keep using `GET /api/dashboards/network-status/gateways` for the dashboard card). Status values follow the same 2 / 10 min rule (`Online` / `Idle` / `Offline`). |

Unchanged: live location socket (frames, `serverTime`), overview, zones list, zone visits, locate `/ws/locate`, sub assets, sign-in, headers, `clientId` / `tenantId`.
