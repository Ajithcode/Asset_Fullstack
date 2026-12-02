# Mobile API changes (30 Nov) — what changed, doc vs code, what the backend still needs

Spec: `docs/api/MOBILE-API-CHANGES.md` (copy of `docs/backend_ref/docs/demo/MOBILE-API-CHANGES.md`). Checked against the backend code in
`docs/backend_ref/Services/{Tracking,Asset,Dashboard}`. Tested only against the fake backend (`test/live/`); nothing was run
against https://a360demo.purpleiq.ai or on a device. `/api/real-time-location/dev/*` is not used.

## What changed in the app

1. **Live map**
   - Tags socket backoff 2, 4, 8, 16, then 30 s, reset after a successful open (`TagsLiveSocket`); every snapshot replaces the whole tag
     state; `changed` = full row, `seen` = reading fields only, `removed` = drop (the asset then has no location).
   - Socket open: no `/tags` polling at all; `/overview` every 60 s, plus once ~2.5 s after a zone change or a `changed` row of an asset
     the app does not know (debounced, `RtlNotifier.reconcileDelay`). Socket closed: `/overview` every 10 s, header "Polling", the
     socket's rows are dropped (the overview is the truth until the next snapshot).
   - Sockets are closed with code 1000 when the screen is hidden / the app is backgrounded (and on a reconnect the new snapshot is used).
   - Markers glide 0.5 s. Zones are never computed on the phone; placement still uses the server's `zoneId` only.
   - "No location" (no marker, no zone) when `plotted == false`, `zoneId == null`, or `matchIssues` has `location-stale` /
     `gateway-not-plotted`. Reason words from doc 1.6 (see "not verifiable" below). "Last seen N ago" from `lastValidLocationAt`.
   - Rows are matched to assets by tag **or** by `asset.assetRegistrationId`.
2. **Zone names**: zone state is keyed by `zoneId` (`rtlZoneId`); the name is the latest message/response (`zoneDisplayName`: null name →
   id); nothing is cached; the Zone filter stores labels only for the moment and maps them to ids with the current names. Applies to
   map, lists, Locate list, asset card, history. Alerts: `AlertFeedEngine` now re-reads the Open list in full at least every 60 s.
3. **Device status**: `device_status.dart` (Online ≤ 2 min / Idle ≤ 10 / Offline). Tag rows: computed from `timestamp` against server time
   (`ServerClock` offset from the overview's `generatedAt`; `rtlNow()` is server time), never from the socket's `connection`.
   Gateways/repeaters: tap a gateway on the map → sheet with status and "Assets in range" (`GET /network-status/gateways`, else the
   overview's `gateways[]`).
4. **Locate** (asset row, Locate sheet target, View on Map, deep link): full plan fitted, the asset blinks (4 × 5 s, then a steady red
   outline), all other markers dimmed to 30 % (still visible, never clustered, "Locating · Clear" chip). No location → full plan, nothing
   dimmed, message "No location yet for <name>: <reason>".
5. **LED / buzzer**: asset screen tile "Locate / LED" (same panel). "Sending…" + spinner, buttons disabled until the final
   `commandStatus` or an `error` frame; the server's `message` shown as is; Turn off = `{"type":"off"}`; app waits 98 s (backend 90 s); the
   panel explains that commands need a gateway that hears the tag directly (repeaters can't send).
6. **Location History**: new screen (asset screen tile "Location History", map asset card button); 24 h (server default, no `from`/`to`) /
   7 d / 31 d; Zone In at `from`, Zone Out at `to`, the last visit "x min so far"; "fromPlace → zone"; no name → zone id → `Gateway <id>` →
   "Unknown location".
7. **Sub assets**: `GET /api/asset-hierarchy` once (failure = list without sub assets); the web's `loadSubAssets` matching; sub assets on the
   asset screen and as an expandable strip in the Assets list; "Sub asset of <parent>" note; Locate / LED / Live Tracking act on the parent
   (tag from all pages of `GET /api/tag-ids`; "No tag linked" and the map is not opened when none).
8. **Deep link**: `Routes.trackingMap(view: 'rtl', asset:, tag:, action: live|signal)`. Asset found by id, else by tag; unknown →
   "No location yet: <asset> (tag <tag>) has not been heard by a gateway."; `signal` opens the LED panel; `live` follows the asset (re-focus
   on a zone change, `/ws/locate` subscribe loop every 4 s); other actions are ignored.
9. **Alerts**: API unchanged (feed, acknowledge, acknowledge-all). The zone text is shown as received (incl. "· floor").

Docs updated: `docs/api_routes_used.md`, `CLAUDE.md` (project map). Tests: `test/live/mobile_api_changes_test.dart`,
`history_and_sub_assets_test.dart`, `rtl_locate_test.dart` (rewritten for the new Locate), `rtl_tags_live_test.dart`, `rtl_test.dart`,
`alerts_feed_test.dart`.

## Doc vs code (the code wins)

- **Single-asset movement route** `GET /api/tag-ids/asset-movement/{assetId}` returns the **asset item itself** (`result.Items[0]`), not the page
  wrapper shown in the doc's example, and answers **404** `{"message": "No tags in Tag Management are mapped to asset …"}` when no tag is
  mapped (the list route returns 200 with empty `items`). The app accepts both shapes; 404 shows "No tag linked". `assetId` matches the
  registration id **or** the asset code, exactly (case-insensitive). The list route pages **assets**, not visits, so "all pages" is not
  needed for one asset; the app uses the single-asset route.
- **Gateways list** (`GET /network-status/gateways`): fields are `gatewayId`, `assetCount`, `tagCount`, `lastSeenAt`, `status` (no name, type,
  or "assets in range" field). The app shows `assetCount` as "Assets in range"; the doc defines it as distinct tags heard in the last 2 min,
  the DTO comment says distinct assets of the tags the gateway currently hears. Not the same number.
- **Hierarchy items** carry no `assetRegistrationId`, only `assetTag`, so sub assets can only be matched by tag text.
- **Alerts feed** (`since` = raised or acknowledged after): a renamed zone is **not** re-sent for an unchanged old alert, so "old alerts show
  the new name" only holds if the app re-reads them. The app now does a full Open read every 60 s.
- **History zone name rule**: §6 says a null `zoneName` shows `Gateway <id>`, §3 says it shows the `zoneId`. The app uses zone id first, then gateway.
- Doc §1.4 says match by tag or asset id; implemented both (the older code matched tags only).
- `tags/live` `connection` is Online until 10 min (matches the doc); the app ignores it for the label.

## Not verifiable here

- The web's exact "No location" reason texts: the web source is not in `docs/backend_ref`, so the words from doc 1.6 are used
  ("no tag linked", "tag not heard by any gateway yet", "tag offline", "gateway not plotted in a zone on a floor plan"). Please compare with the web.
- The order of the history list on the web (the app shows newest first; the server list is oldest first).
- Everything against the real demo server and on a device (no credentials / device used).

## Not done / limits

- The gateway **live** socket (`/gateways/live`) is still used only for the Home counts; the gateway sheet reads the list once when opened.
- Tracking hub "Asset List" counters and `tracked_assets.dart` still use their old 10-minute online rule (the doc's 2 / 10 min rule is applied
  to the Real-Time Location map, its lists, the asset card and gateways).
- Marker tap on the map still opens the asset card (Locate starts from the list rows, the Locate sheet, View on Map and the deep link).

## What the backend still needs

1. `serverTime` (or `generatedAt`) in every tags/live `snapshot` / `update` frame, so the app does not depend on the overview for its clock offset.
2. `zoneId` in the alerts feed items and `fromZoneId` in history visits (names are display text; keying by id needs the id).
3. `assetRegistrationId` in `GET /api/asset-hierarchy` items (sub assets are matched by asset-tag text today).
4. A filter `GET /api/tag-ids?assetRegistrationId=` (or an asset code) so the app does not page every tag to find one asset's tag.
5. Gateways list: name, type (gateway / repeater) and an explicit "assets in range" (distinct tags heard in the last 2 min).
6. Confirm the single-asset movement route's reply shape (asset item vs page) and 404 for unmapped assets.

---

## Round 2: the new backend fields (623f2af7, 6c24f10a, docs 50c433b9)

Changed in the app (older servers still work: every new field has a fallback):

1. **Server time**: `serverTime` of each tags/live snapshot / update frame is the clock (skew refreshed on every frame); overview `generatedAt` and the
   `Date` header stay as lower-ranked fallbacks (`ServerClock`).
2. **Status**: `connection` (now 2 / 10 min) is the first paint; while the screen is open a 15 s timer re-derives Online / Idle / Offline from `timestamp`
   with the skew. Gateways / repeaters: from `lastSeenAt`, else `/network-status/gateways` `status`.
3. **Zones**: `GET /api/real-time-location/zones` is loaded on first use, refreshed every 61 s and when an unknown zoneId appears; every zoneId (live,
   overview, history, alerts) is shown under its current name, else the message's `zoneName`, else the id. Tests use GUID ids.
4. **Alerts**: `zoneId` is stored with each item and shown as the current name ("· floor" kept); the 60 s full re-read of the Open list now only happens
   while a kept alert has no `zoneId`.
5. **Location History**: `GET /api/tag-ids/zone-visits` (all pages, newest first); Zone In = `enteredAt`, Zone Out = `exitedAt`, current = "Current · x min so far"
   from `durationSec`; "fromZone → zone" mapped by `fromZoneId` / `zoneId`. `asset-movement/{assetId}` only as fallback (404 on zone-visits).
6. **Sub assets**: matched by `assetRegistrationId` (null = not an asset); the asset-tag text only when the server does not send the key.
7. **Tag lookup**: `GET /api/tag-ids?assetRegistrationId=<id>` (Inactive ignored), paging kept.
8. **Gateways**: name, type (gateway / repeater) and `assetsInRange` in the sheet; repeater icon on the map.
9. **Locate** = full plan, asset blinking, others dimmed: confirmed, no change.

Doc vs code (30 Nov):
- The doc says the paged tag list has `totalCount` / `items`; the code (`PagedResponse`) sends `items`, `total`, `page`, `pageSize`, `totalPages`. The app reads `totalPages`.
- `assetsInRange` is `gateway.Tags.Count` in the code, the same number as `tagCount`.
- The zones endpoint ignores `clientId` / `tenantId` (it reads every non-deleted zone).
- The zone-visits endpoint answers 200 with empty `items` for an asset without a tag (no 404), so "No tag linked" only appears from the fallback route.
- Alert `zoneId` is derived from a `zone:<id>` geofence id; an alert on another geofence has `zoneId` null (and then keeps the 60 s re-read).

Still missing / open:
- Tag Management gives no hint for "no tag linked" on zone-visits (empty list looks like "no history").
- `zone` text of alerts in Android notifications is still the server text (the notification service has no zones list).
- Rename of a zone is picked up within ~61 s on the map / lists (zones list refresh), not instantly.

## Round 3: zone-visits `tagLinked` / `tagId` (backend fe798a25)

- `GET /api/tag-ids/zone-visits` top-level `tagLinked` / `tagId` (read from page 1). `tagLinked == false` → "No tag linked" (range chips hidden);
  `true` with no visits → "No zone visits in this period" + "Choose a longer range"; visits → the list; `tagId` → "Tag <id>" in the header.
  Field missing (older server) → unchanged: an empty list is "No location history", 404 → asset-movement fallback (404 there → "No tag linked").
- This closes the "empty list looks like no history" gap listed in round 2.

## Round 4 – 2a2a1f14 ("Changes since 30 Nov", 2 Dec)

Docs copied (overwritten) into `docs/api/`: `MOBILE-API-CHANGES.md` (section 10) and `MOBILE-ALERTS.md` ("Changes since 30 Nov").

**Doc vs code (the code wins)** — checked `AlertFeedEndpoints.cs` (`FeedAlert`) and `DeviceOfflineEngine.cs`. They agree on every point the app uses
(new optional `deviceId` / `deviceType`, `assetId` null, event names, Critical / Informational, channels + sound from the two system rules, 2 min
threshold, cool-down, Offline resolved quietly when the device is unplotted / inactive, `since` matching only `raisedAt` / `acknowledgedAt` so a resolved
Offline is never re-sent, zone text `zone · floor`, `zoneId` from the `zone:<id>` geofence). Differences:
- `deviceType` in the feed is "Repeater" only when the id is in the NetworkServer `RepeaterTags` config (same as `/network-status/gateways`). The engine's own
  message text also says "repeater" when the IoTDevice `device_type` contains "repeater". A device flagged only by `device_type` is "Gateway" in the feed but
  "repeater" in its message. The app trusts the feed's `deviceType` (icon).
- The code comment on the feed endpoint and the top of `MOBILE-ALERTS.md` still say "poll every 10 s"; the new section says 3–5 s is fine. The app polls every 4 s.
- A Back Online alert is raised only when an unresolved Offline alert exists (Open, Acknowledged, Assigned or In Progress). Acknowledged ones are not in the app's
  Open list anyway.

**What the app does now**
1. **Alert model**: `assetId` nullable (never required, never hides an alert), new `deviceId`, `deviceType`; `FeedAlert.kind` / `isDeviceAlert` / `isZoneAlert`
   classify by `eventType` only (a zone alert that carries a `deviceId` stays a zone alert).
2. **Device alerts**: gateway / repeater icon, title = device name, second line "Device Offline · Gateway · id"; tapping does nothing (no asset details).
   Device Offline = notification with the alert's own sound / channels fields. Device Back Online = in-app toast (SnackBar), no sound, no system notification;
   it removes the open Device Offline items of the same normalised `deviceId` (also inside one reply, and an Offline raised AFTER the Back Online stays) and the
   badge is the server's `unacknowledged`. The Open list is re-read in full (`status=Open`) at least every 60 s whatever the alerts hold, which drops any stale item.
3. **Poll every 4 s in the foreground** (`AlertFeedNotifier.interval`, was 10 s). One request at a time (the next timer starts after the answer; in service mode
   the app does not ask again while the service has not answered). Paused / hidden = timer cancelled, back in front = one poll at once. The Android foreground
   service and its notifications are unchanged (its own 10 s poll in the background).
4. **One id helper** `normaliseDeviceId` (`lib/data/tracking/device_id.dart`): lower case, `:` and `-` removed (plus trim). `tagKey` and `normalizeTagId` now call it; used for
   alerts, gateways (overview / network-status), live map devices, plot keys, repeater ids, tag links, locate. Ids are shown as received.
5. **Devices**: nothing hard-coded (no ids, no counts); unplotted repeaters still come from `network-status/gateways`.
6. **Zone names**: by `zoneId` from `GET /api/real-time-location/zones`, text as received only for an unknown id: alerts list, toast, history (already), live map
   (`MapZone.withName`), and Android notifications (the app sends the current names to the service, which replaces its map on every zones load; before, notifications
   showed the server text). No zone name is stored on disk except the cached alert text, which is always overridden by `zoneId` when shown.
7. **Status (BUGS #87)**: confirmed unchanged and correct: `deviceStatusOf` uses `timestamp` (Online ≤ 2 min / Idle ≤ 10 / Offline), never the socket's `connection`, re-derived while the screen is open.
8. **Sub assets in Locate**: GET asset-hierarchy once (cached provider), matched by `assetRegistrationId`; "N sub asset(s)" under each asset; search matches sub-asset
   name, code (asset tag) and type and lists the PARENT with the sub asset highlighted; Locate on a sub asset locates the PARENT (full plan, parent blinking, others dimmed)
   with the note "MLB is on Trolley_01"; LED / buzzer on a sub asset opens the panel on the PARENT's tag; parent without tag = "No tag linked", nothing sent.

**Limits**: the main Assets list search is server-side and paged, so it does not match sub-asset text (Locate does); its rows already show "N sub assets". The 60 s full read
means a Device Offline that the server resolved quietly (device unplotted) can stay up to 60 s. Tests: `test/live/round4_test.dart`, `test/live/alerts_feed_test.dart`.
