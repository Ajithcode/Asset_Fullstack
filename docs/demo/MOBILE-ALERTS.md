# Mobile alerts: polling API

The web bell and the mobile app read the same Tracking alert feed. Poll every **10 seconds**. All calls need the normal bearer token (`Authorization: Bearer <jwt>`) and go through the gateway (`/api/alerts/...`).

## GET /api/alerts/feed

| Query | Meaning |
|---|---|
| `since` | ISO-8601 time. Returns alerts **raised or acknowledged after** it (so the app also learns about acknowledgements made elsewhere). Omit for the latest alerts. |
| `status` | Only this status, e.g. `Open` (= unacknowledged) for a "to do" list. |
| `limit` | 1–200, default 20. Newest first. |

Response:

```json
{
  "serverTime": "2026-11-24T07:34:38Z",
  "unacknowledged": 3,
  "items": [{
    "alertId": "AL000074", "raisedAt": "2026-11-24T07:30:01Z", "severity": "High",
    "eventType": "Geofence Exit", "assetId": "AR000151", "assetName": "Defibrillator 04",
    "zone": "Zone A · floor2", "zoneId": "2395c570-5a95-49b0-b2ce-8fb3ae20e7a2", "siteName": "Seahouse", "message": "…",
    "status": "Open", "ruleName": "Defibrillator 04 leaves Zone A",
    "channels": ["In-app", "Push"], "sound": true,
    "acknowledgedBy": null, "acknowledgedAt": null
  }]
}
```

Polling loop: store `serverTime` from each response and send it as `since` in the next call (use the server's clock, not the phone's). Show a notification for each item whose `status` is `Open` and whose `channels` contains `In-app`; play the alert sound when `sound` is true. Drop an item from the list when it comes back with another status. `unacknowledged` is the number for the app-icon badge.

`zoneId` (added 30 Nov, optional): floor-plan zone id of the alert's zone, null for a non-zone geofence. The feed does not re-send an unchanged alert after a zone rename in MDM, so keep `zoneId` and map it to the current name with `GET /api/real-time-location/zones`.

## POST /api/alerts/{alertId}/acknowledge

No body. Acknowledges one Open alert as the signed-in user (`acknowledgedBy` / `acknowledgedAt` are stored, the alert leaves the active list and shows in Geofence & Alerts › Event History). Returns `{ alertId, status, acknowledgedBy, acknowledgedAt }`; 404 for an unknown id; acknowledging twice is harmless.

## POST /api/alerts/acknowledge-all

Acknowledges every Open alert. Returns `{ acknowledged: <count> }`.

## GET /api/alerts/channels

`{ inApp: {available}, push: {available}, email: {available, missing: [...]} }`. `email.available` is false until the server has its `Smtp__*` settings.

## Notes

- Alert status values: `Open` (unacknowledged), `Acknowledged`, `Assigned`, `In Progress`, `Resolved`, `Closed`.
- One exit = one alert: after an exit alert the same rule does not alert again for that asset until the asset has been back in the zone for `Alerts__ReArmSeconds` (default 120) or the rule's cool-down (minutes) has passed.
- The existing Web Push desktop notifications (`/api/push/*`) are separate and unchanged.

## Changes since 30 Nov (Device Offline / Back Online, alert timing)

Same three endpoints, same paths and parameters. Added (2 Dec, backend `7a993396`):

* **New `eventType` values** `"Device Offline"` and `"Device Back Online"` (existing values `Geofence Entry` / `Geofence Exit` etc. are unchanged).
* **Two new optional feed fields** `deviceId` (string) and `deviceType` (`"Gateway"` or `"Repeater"`, same rule as `/network-status/gateways`). Both are `null` for alerts that have no device. Older clients that ignore unknown fields keep working.

```json
{ "alertId": "AL000075", "raisedAt": "2026-12-02T06:20:13Z", "severity": "Critical", "eventType": "Device Offline",
  "assetId": null, "assetName": "Gateway_01", "deviceId": "ac233fc29bfc", "deviceType": "Gateway",
  "zone": "ZONE_1 · Ground Floor", "zoneId": "2395c570-5a95-49b0-b2ce-8fb3ae20e7a2", "siteName": null,
  "message": "Gateway_01 (ac233fc29bfc, gateway) offline since 11:48 – last seen 2 min ago",
  "status": "Open", "ruleName": "Device Offline (system)", "channels": ["In-app", "Push"], "sound": true,
  "acknowledgedBy": null, "acknowledgedAt": null }
```

| | Device Offline | Device Back Online |
|---|---|---|
| `severity` | `Critical` | `Informational` |
| `channels` / `sound` | `In-app`, `Push` / `true` | `In-app` only / `false` |
| `assetId` | `null` | `null` |
| `assetName` | the device name (e.g. `Gateway_01`) | the device name |
| `zone` / `zoneId` | the zone the device is plotted in (`zone · floor`) | same |
| `message` | `<name> (<id>, gateway or repeater) offline since HH:mm – last seen N min ago` (HH:mm in Asia/Kolkata) | `<name> (<id>, …) is back online – data received at HH:mm` |

**Rules the app must follow**

1. **When it fires.** A watched device with no data for more than **2 minutes** (`Alerts:DeviceOffline:OfflineMinutes`; the engine checks every 15 s, so the alert appears 2:00-2:15 min after the last data). One Offline alert per device; no new one while it is unresolved or within 2 min of the last one. A device that has never sent data is not alerted.
2. **Which devices.** Registered, not inactive, and **plotted on a floor plan zone**. An unplotted or removed device (currently repeaters `c3000080a95d` and `c3000080a957`) never alerts, and an Offline alert of a device that is unplotted or deactivated is resolved quietly (no Back Online).
3. **Resolution is not re-sent.** When data returns, the Offline alert is set to `Resolved` and a new **Back Online** item is raised. Because `since` only matches `raisedAt` / `acknowledgedAt`, the feed does **not** re-send the resolved Offline alert. So on a `Device Back Online` item, **remove the open `Device Offline` item(s) of the same `deviceId`** (case-insensitive), and refresh the badge from `unacknowledged` (it already excludes the resolved one). A periodic `status=Open` read also clears stale items.
4. **`deviceId` case.** Compare it case-insensitively (lower-case it, strip `:` and `-`); the same device may come as `AC233FC29B68` or `ac233fc29b68` (see MOBILE-API-CHANGES.md section 10).
5. **Notification handling:** same loop as before (show `Open` + `In-app` items, sound when `sound` is true). Back Online is informational: toast only, no sound, no push. Acknowledge works as for any alert.
6. **Rules list:** the two system rules behind these alerts are hidden from `GET /api/alert-rules`; the app does not configure them.

**Alert timing (zone alerts, 1 Dec, dev config):** the zone engine runs every 2 s and the demo rules have debounce 0, so Entry / Exit alerts arrive about 3-6 s after the resolved zone changes (before: 31-35 s). The 5 min rule cool-down and the 120 s exit re-arm still apply. Poll the feed every 3-5 s if you want the same latency as the web bell (web polls every 3 s); 10 s remains valid. (Live keeps the default engine pass of 5 s until promoted.)

**Zone rename (2 Dec):** stored zone names were synced to MDM (`ZONE_1` ... `ZONE_4`); alerts already delivered keep their old `zone` text, so map `zoneId` to the current name via `GET /api/real-time-location/zones`.
