import 'package:asset360_mobile/data/api/tracking/rtl_models.dart' show ZoneDirectory;
import 'package:asset360_mobile/data/api/assets/json_read.dart';
import 'package:asset360_mobile/data/tracking/device_id.dart';
import 'package:asset360_mobile/data/api/tracking/tracking_models.dart' show jUtc;

/// Typed replies of the in-app alert feed (docs/api/MOBILE-ALERTS.md; `FeedAlert` / `FeedResponse` in
/// docs/backend_ref/Services/Tracking/Api/A360.Tracking.Api/Endpoints/AlertFeedEndpoints.cs). Parsing never throws;
/// a missing value reads as null / empty. Fields are exactly the spec's, nothing is derived or guessed.

/// Alert status values of the spec. The feed returns `Open` for an unacknowledged alert.
const alertStatusOpen = 'Open';

/// The channel name that means "show it inside the app" (the notification this app raises).
const alertChannelInApp = 'In-app';

/// `eventType` values of the device alerts (docs/api/MOBILE-ALERTS.md, "Changes since 30 Nov").
const alertEventDeviceOffline = 'Device Offline';
const alertEventDeviceBackOnline = 'Device Back Online';

enum AlertKind { deviceOffline, deviceBackOnline, zone, other }

/// Classifies by `eventType` ONLY: Device Offline / Device Back Online = device alert, Geofence Entry / Exit = zone alert,
/// anything else (a future value) = other. Case-insensitive.
AlertKind alertKindOf(String? eventType) {
  final t = (eventType ?? '').trim().toLowerCase();
  if (t == alertEventDeviceOffline.toLowerCase()) return AlertKind.deviceOffline;
  if (t == alertEventDeviceBackOnline.toLowerCase()) return AlertKind.deviceBackOnline;
  if (t.startsWith('geofence')) return AlertKind.zone;
  return AlertKind.other;
}

/// One alert of GET /api/alerts/feed.
class FeedAlert {
  const FeedAlert({
    required this.alertId,
    this.raisedAt,
    this.severity = '',
    this.eventType = '',
    this.assetId,
    this.assetName = '',
    this.zone,
    this.siteName,
    this.message,
    this.status = alertStatusOpen,
    this.ruleName,
    this.channels = const [],
    this.sound = false,
    this.acknowledgedBy,
    this.acknowledgedAt,
    this.zoneId,
    this.deviceId,
    this.deviceType,
  });

  final String alertId;
  final DateTime? raisedAt;
  final String severity, eventType, assetName, status;
  final String? assetId, zone, siteName, message, ruleName, acknowledgedBy;

  /// The floor-plan zone id of the alert's zone (new, 30 Nov; null for an outdoor geofence / an older server): the key to the
  /// CURRENT zone name in GET /api/real-time-location/zones. [zone] stays the server's display text.
  final String? zoneId;

  /// The gateway / repeater a DEVICE alert is about (new, 2 Dec) and its type (`Gateway` / `Repeater`); null when the alert has no
  /// device. Zone alerts may carry them too (the deciding device): never classify by their presence, use [kind].
  final String? deviceId, deviceType;

  /// What the alert is about, from `eventType` only (never from `deviceId` / `assetId`).
  AlertKind get kind => alertKindOf(eventType);

  /// A gateway / repeater alert (Offline / Back Online): no asset, shown with the device icon, never opens asset details.
  bool get isDeviceAlert => kind == AlertKind.deviceOffline || kind == AlertKind.deviceBackOnline;
  bool get isDeviceOffline => kind == AlertKind.deviceOffline;
  bool get isDeviceBackOnline => kind == AlertKind.deviceBackOnline;

  /// A geofence Entry / Exit alert.
  bool get isZoneAlert => kind == AlertKind.zone;

  /// The device id as a comparison key ([normaliseDeviceId]); empty without one.
  String get deviceKey => normaliseDeviceId(deviceId);

  /// True for a repeater (`deviceType`), else a gateway.
  bool get isRepeater => (deviceType ?? '').trim().toLowerCase() == 'repeater';

  /// The rule's notification channels: In-app, Push, Email.
  final List<String> channels;

  /// Play the alert sound (the rule's "Play sound").
  final bool sound;
  final DateTime? acknowledgedAt;

  /// Unacknowledged (the app's to-do list).
  bool get isOpen => status == alertStatusOpen;

  /// The rule wants this alert shown in the app (a notification here).
  bool get wantsInApp => channels.contains(alertChannelInApp);

  FeedAlert copyWith({String? status, String? zone}) => FeedAlert(
    alertId: alertId,
    raisedAt: raisedAt,
    severity: severity,
    eventType: eventType,
    assetId: assetId,
    assetName: assetName,
    zone: zone ?? this.zone,
    siteName: siteName,
    message: message,
    status: status ?? this.status,
    ruleName: ruleName,
    channels: channels,
    sound: sound,
    acknowledgedBy: acknowledgedBy,
    acknowledgedAt: acknowledgedAt,
    zoneId: zoneId,
    deviceId: deviceId,
    deviceType: deviceType,
  );

  static FeedAlert? tryParse(Object? v) {
    if (v is! Map) return null;
    final j = jMap(v);
    final id = jStr(j['alertId'])?.trim();
    if (id == null) return null;
    return FeedAlert(
      alertId: id,
      raisedAt: jUtc(j['raisedAt']),
      severity: jStr(j['severity'])?.trim() ?? '',
      eventType: jStr(j['eventType'])?.trim() ?? '',
      assetId: jStr(j['assetId']),
      assetName: jStr(j['assetName'])?.trim() ?? '',
      zone: jStr(j['zone']),
      siteName: jStr(j['siteName']),
      message: jStr(j['message']),
      status: jStr(j['status'])?.trim() ?? alertStatusOpen,
      ruleName: jStr(j['ruleName']),
      channels: jStrings(j['channels']),
      sound: jBool(j['sound']),
      acknowledgedBy: jStr(j['acknowledgedBy']),
      acknowledgedAt: jUtc(j['acknowledgedAt']),
      zoneId: jStr(j['zoneId'])?.trim(),
      deviceId: jStr(j['deviceId'])?.trim(),
      deviceType: jStr(j['deviceType'])?.trim(),
    );
  }

  Map<String, Object?> toJson() => {
    'alertId': alertId,
    'raisedAt': raisedAt?.toUtc().toIso8601String(),
    'severity': severity,
    'eventType': eventType,
    'assetId': assetId,
    'assetName': assetName,
    'zone': zone,
    'siteName': siteName,
    'message': message,
    'status': status,
    'ruleName': ruleName,
    'channels': channels,
    'sound': sound,
    'acknowledgedBy': acknowledgedBy,
    'acknowledgedAt': acknowledgedAt?.toUtc().toIso8601String(),
    'zoneId': zoneId,
    'deviceId': deviceId,
    'deviceType': deviceType,
  };
}

/// GET /api/alerts/feed: `{serverTime, unacknowledged, items}`.
class AlertFeed {
  const AlertFeed({this.serverTime, this.unacknowledged = 0, this.items = const []});

  /// The server's clock as it sent it: the next call's `since` (never the phone's clock).
  final String? serverTime;

  /// The number for the bell / app-icon badge.
  final int unacknowledged;
  final List<FeedAlert> items;

  factory AlertFeed.fromJson(Object? body) {
    final j = jMap(body);
    return AlertFeed(
      serverTime: jStr(j['serverTime'])?.trim(),
      unacknowledged: jInt(j['unacknowledged']) ?? 0,
      items: [for (final e in jList(j['items'])) ?FeedAlert.tryParse(e)],
    );
  }
}

/// POST /api/alerts/{alertId}/acknowledge: `{alertId, status, acknowledgedBy, acknowledgedAt}`.
class AlertAck {
  const AlertAck({required this.alertId, this.status, this.acknowledgedBy, this.acknowledgedAt});

  final String alertId;
  final String? status, acknowledgedBy;
  final DateTime? acknowledgedAt;

  factory AlertAck.fromJson(Object? body, String fallbackId) {
    final j = jMap(body);
    return AlertAck(
      alertId: jStr(j['alertId']) ?? fallbackId,
      status: jStr(j['status']),
      acknowledgedBy: jStr(j['acknowledgedBy']),
      acknowledgedAt: jUtc(j['acknowledgedAt']),
    );
  }
}

/// The zone text of [a] as shown: when the alert has a `zoneId` and the zones list knows it, the CURRENT name (a renamed zone
/// shows its new name in old alerts too) with the server's " · floor" suffix kept; else the server's `zone` text as received.
String? alertZoneText(FeedAlert a, ZoneDirectory dir) => alertZoneTextFrom(a, dir[a.zoneId]?.name);

/// [alertZoneText] with the current zone name already looked up by `zoneId` ([currentName], null = the zoneId is unknown).
String? alertZoneTextFrom(FeedAlert a, String? currentName) {
  final name = currentName?.trim();
  final zone = a.zone;
  if (name == null || name.isEmpty) return zone;
  final i = zone?.indexOf(' · ') ?? -1;
  return i >= 0 ? '$name${zone!.substring(i)}' : name;
}
