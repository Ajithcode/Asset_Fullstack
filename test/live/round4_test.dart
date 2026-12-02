
import 'package:asset360_mobile/data/alerts/alert_feed_engine.dart';
import 'package:asset360_mobile/data/alerts/alert_platform.dart';
import 'package:asset360_mobile/data/alerts/alert_service_loop.dart';
import 'package:asset360_mobile/data/api/alerts/alerts_api.dart';
import 'package:asset360_mobile/data/api/assets/asset_hierarchy.dart';
import 'package:asset360_mobile/data/repositories/rtl_repository.dart';
import 'package:asset360_mobile/data/repositories/sub_assets_repository.dart';
import 'package:asset360_mobile/data/tracking/device_id.dart';
import 'package:asset360_mobile/data/tracking/locate_session.dart';
import 'package:asset360_mobile/data/tracking/sub_asset_locate.dart';
import 'package:asset360_mobile/features/more/tracking/live/rtl/locate_panel.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

/// Round 4 – backend 2a2a1f14 (2 Dec): device alerts, id normaliser, zone names by zoneId, sub assets in Locate.
/// (The 4 s poll timer, the null-assetId card and the Back Online toast are in alerts_feed_test.dart.)

Map<String, Object?> _a(
  String id, {
  String eventType = 'Device Offline',
  String? assetId,
  String name = 'Gateway_01',
  String? deviceId = 'ac233fc29bfc',
  String? deviceType = 'Gateway',
  String? zoneId = 'z-1',
  String zone = 'ZONE_1 · Ground Floor',
  String status = 'Open',
  String raisedAt = '2026-12-02T06:20:13Z',
  List<String> channels = const ['In-app', 'Push'],
  bool sound = true,
}) => {
  'alertId': id,
  'raisedAt': raisedAt,
  'severity': eventType == 'Device Back Online' ? 'Informational' : 'Critical',
  'eventType': eventType,
  'assetId': assetId,
  'assetName': name,
  'deviceId': deviceId,
  'deviceType': deviceType,
  'zone': zone,
  'zoneId': zoneId,
  'siteName': null,
  'message': 'm',
  'status': status,
  'ruleName': 'r',
  'channels': channels,
  'sound': sound,
};

Map<String, Object?> _feed(String t, int unack, List<Map<String, Object?>> items) => {'serverTime': t, 'unacknowledged': unack, 'items': items};

class _Script implements AlertsTransport {
  _Script(this.replies);

  final List<Object> replies;
  final calls = <Map<String, Object?>?>[];

  @override
  Future<Object?> get(String path, {Map<String, Object?>? query}) async {
    calls.add(query);
    return replies.length > 1 ? replies.removeAt(0) : replies.first;
  }

  @override
  Future<Object?> post(String path) async => {};
}

RtlAsset _asset(String id, String name, {List<String> tags = const ['C30000AABB01'], String? tag}) =>
    RtlAsset(assetId: id, assetTag: tag, name: name, tags: tags);

HierarchyItem _item(String id, String name, {String? parentId, String? reg, String? tag, String? type, String kind = 'Part'}) => HierarchyItem(
  id: id,
  itemKind: kind,
  parentId: parentId,
  name: name,
  assetTag: tag,
  assetTypeName: type,
  assetRegistrationId: reg,
  hasRegistrationKey: true,
);

/// Trolley_01 (AR1, has a tag) with sub assets MLB and Cable; Cart_02 (AR2, NO tag) with sub asset Wheel.
final _index = SubAssetIndex.build([
  _item('h1', 'Trolley_01', reg: 'AR1', kind: 'Asset', tag: 'TAG-1'),
  _item('h2', 'MLB', parentId: 'h1', tag: 'MLB-77', type: 'Board'),
  _item('h3', 'Cable', parentId: 'h1', type: 'Wiring'),
  _item('h4', 'Cart_02', reg: 'AR2', kind: 'Asset', tag: 'TAG-2'),
  _item('h5', 'Wheel', parentId: 'h4', type: 'Hardware'),
]);

class _RecSession extends LocateSession {
  _RecSession(this.opened) : super(uri: Uri.parse('ws://test/ws/locate'), token: () async => 't');

  final List<String> opened;

  @override
  Future<void> open(String tag) async => opened.add(tag);
}

void main() {
  group('normaliseDeviceId (one helper for every device / gateway / tag id)', () {
    test('lower case, ":" and "-" removed; mixed case and separators are the same device', () {
      expect(normaliseDeviceId('AC233FC29B68'), 'ac233fc29b68');
      expect(normaliseDeviceId('ac:23:3F-c2:9B-68'), 'ac233fc29b68');
      expect(normaliseDeviceId(null), '');
      expect(normaliseDeviceId(''), '');
      expect(sameDeviceId('AC233FC29B68', 'ac233fc29b68'), isTrue);
      expect(sameDeviceId('C3:00:00:AA:BB:01', 'c30000aabb01'), isTrue);
      expect(sameDeviceId('', ''), isFalse, reason: 'empty ids never match');
      expect(sameDeviceId('ac233fc29b68', 'ac233fc29c03'), isFalse);
    });

    test('the older helpers (tagKey, normalizeTagId) are this helper; gateway lookup ignores case', () {
      expect(tagKey('C3:00:00:AA:BB:01'), normaliseDeviceId('C3:00:00:AA:BB:01'));
      expect(normalizeTagId('C3-00-00-AA-BB-01'), 'c30000aabb01');
      const overview = RtlOverview(gateways: [RtlGateway(deviceId: 'AC233FC29C03', name: 'Gateway_02')]);
      expect(overview.gateway('ac233fc29c03')?.name, 'Gateway_02');
      expect(overview.gateway('AC:23:3F:C2:9C:03')?.name, 'Gateway_02');
    });
  });

  group('alert model: null assetId, deviceId / deviceType, classification by eventType', () {
    test('an alert with assetId null parses (never dropped) and keeps its device fields', () {
      final a = FeedAlert.tryParse(_a('AL75'))!;
      expect(a.assetId, isNull);
      expect(a.assetName, 'Gateway_01');
      expect((a.deviceId, a.deviceType), ('ac233fc29bfc', 'Gateway'));
      expect(AlertFeed.fromJson(_feed('s', 1, [_a('AL75'), _a('AL76', eventType: 'Geofence Exit', assetId: 'AR1')])).items, hasLength(2));
      // Round trip through the cache.
      final back = FeedAlert.tryParse(a.toJson())!;
      expect((back.assetId, back.deviceId, back.deviceType), (null, 'ac233fc29bfc', 'Gateway'));
      // An older server sends neither field.
      final old = FeedAlert.tryParse({'alertId': 'AL1', 'eventType': 'Geofence Entry'})!;
      expect((old.assetId, old.deviceId, old.deviceType), (null, null, null));
    });

    test('eventType decides: Device Offline / Back Online = device alert, Geofence Entry / Exit = zone alert', () {
      final off = FeedAlert.tryParse(_a('1'))!;
      final on = FeedAlert.tryParse(_a('2', eventType: 'Device Back Online'))!;
      final entry = FeedAlert.tryParse(_a('3', eventType: 'Geofence Entry', assetId: 'AR1', name: 'Pump'))!;
      final exit = FeedAlert.tryParse(_a('4', eventType: 'Geofence Exit', assetId: 'AR1', name: 'Pump'))!;
      expect([off.isDeviceAlert, on.isDeviceAlert, entry.isDeviceAlert, exit.isDeviceAlert], [true, true, false, false]);
      expect([off.isZoneAlert, on.isZoneAlert, entry.isZoneAlert, exit.isZoneAlert], [false, false, true, true]);
      expect((off.isDeviceOffline, on.isDeviceBackOnline), (true, true));
      expect(alertKindOf('device offline'), AlertKind.deviceOffline, reason: 'case-insensitive');
      expect(alertKindOf('Something new'), AlertKind.other);
    });

    test('a zone alert that also carries a deviceId (the deciding gateway) is still a ZONE alert; a device alert with a stray assetId is still a device alert', () {
      final zone = FeedAlert.tryParse(_a('AL69', eventType: 'Geofence Exit', assetId: 'AR000151', name: 'Defibrillator 04'))!;
      expect(zone.deviceId, isNotNull);
      expect(zone.isDeviceAlert, isFalse);
      expect(zone.isZoneAlert, isTrue);
      final dev = FeedAlert.tryParse(_a('AL70', assetId: 'AR000151'))!;
      expect(dev.isDeviceAlert, isTrue);
    });
  });

  group('AlertFeedEngine: Device Back Online', () {
    test('removes the open Device Offline items of the same device, mixed-case ids; others stay; the badge is the server\'s count; toast, not a notification', () async {
      final t = _Script([
        _feed('s1', 3, [
          _a('AL3', deviceId: 'AC233FC29B68', name: 'Gateway_03', raisedAt: '2026-12-02T06:00:00Z'),
          _a('AL2', deviceId: 'ac233fc29bfc', name: 'Gateway_01', raisedAt: '2026-12-02T05:00:00Z'),
          _a('AL1', eventType: 'Geofence Exit', assetId: 'AR1', name: 'Pump', deviceId: 'ac233fc29b68', raisedAt: '2026-12-02T04:00:00Z'),
        ]),
        _feed('s2', 2, [
          _a('AL4', eventType: 'Device Back Online', deviceId: 'ac233fc29b68', name: 'Gateway_03', raisedAt: '2026-12-02T06:30:00Z', channels: const ['In-app'], sound: false),
        ]),
      ]);
      final e = AlertFeedEngine(AlertsApi(t));
      var p = await e.poll();
      expect(p.snapshot.items.map((a) => a.alertId), ['AL3', 'AL2', 'AL1']);
      p = await e.poll();
      final ids = p.snapshot.items.map((a) => a.alertId).toList();
      expect(ids, isNot(contains('AL3')), reason: 'Offline of AC233FC29B68 is gone when ac233fc29b68 is back online');
      expect(ids, containsAll(['AL2', 'AL1', 'AL4']), reason: 'another device and the zone alert (same deviceId!) stay; Back Online itself is listed');
      expect(p.snapshot.unacknowledged, 2, reason: 'the server\'s unacknowledged, not a local count');
      expect(p.toasts.map((a) => a.alertId), ['AL4']);
      expect(p.newAlerts, isEmpty, reason: 'no system notification (and so no sound) for Back Online');
    });

    test('Offline and Back Online in the same reply, and a NEW Offline after the Back Online, are handled in time order', () async {
      final t = _Script([
        _feed('s1', 0, const []),
        _feed('s2', 2, [
          _a('AL12', eventType: 'Device Back Online', deviceId: 'AA:BB:CC:DD:EE:01', raisedAt: '2026-12-02T06:10:00Z', channels: const ['In-app'], sound: false),
          _a('AL11', deviceId: 'aabbccddee01', raisedAt: '2026-12-02T06:00:00Z'),
        ]),
        _feed('s3', 2, [_a('AL13', deviceId: 'AABBCCDDEE01', raisedAt: '2026-12-02T06:20:00Z')]),
      ]);
      final e = AlertFeedEngine(AlertsApi(t));
      await e.poll();
      var p = await e.poll();
      expect(p.snapshot.items.map((a) => a.alertId), ['AL12'], reason: 'the Offline of the same reply is removed');
      expect(p.newAlerts, isEmpty);
      p = await e.poll();
      expect(p.snapshot.items.map((a) => a.alertId), ['AL13', 'AL12'], reason: 'a later outage of the same device is a new Offline alert');
      expect(p.newAlerts.single.alertId, 'AL13');
    });

    test('Device Offline: a notification (the sound flag chooses the channel); a missing deviceId on Back Online removes nothing', () async {
      final t = _Script([
        _feed('s1', 0, const []),
        _feed('s2', 2, [
          _a('AL2', eventType: 'Device Back Online', deviceId: null, channels: const ['In-app'], sound: false),
          _a('AL1', deviceId: 'ac233fc29bfc', sound: true),
        ]),
      ]);
      final e = AlertFeedEngine(AlertsApi(t));
      await e.poll();
      final p = await e.poll();
      expect(p.newAlerts.single.alertId, 'AL1');
      expect(alertChannelOf(p.newAlerts.single), AlertChannel.sound);
      expect(p.newAlerts.single.severity, 'Critical');
      expect(p.snapshot.items.map((a) => a.alertId).toSet(), {'AL1', 'AL2'});
    });

    test('the periodic status=Open reload drops a stale Offline that no since call will ever re-send', () async {
      final t = _Script([
        _feed('s1', 1, [_a('AL1', deviceId: 'ac233fc29bfc')]),
        _feed('s2', 1, const []),
        _feed('s3', 0, const []), // the server resolved AL1: the full read of the Open alerts does not have it
      ]);
      final e = AlertFeedEngine(AlertsApi(t));
      final t0 = DateTime.utc(2026, 12, 2, 7);
      await e.poll(now: t0);
      var p = await e.poll(now: t0.add(const Duration(seconds: 4)));
      expect(t.calls[1], {'since': 's1', 'limit': 200});
      expect(p.snapshot.items, hasLength(1), reason: 'the resolved Offline is not re-sent by the since call');
      p = await e.poll(now: t0.add(const Duration(seconds: 61)));
      expect(t.calls[2], {'status': 'Open', 'limit': 100});
      expect(p.snapshot.items, isEmpty);
      expect(p.snapshot.unacknowledged, 0);
    });
  });

  group('AlertServiceLoop: zone names and toasts', () {
    test('the notification names the zone by zoneId from the names the app sent; an unknown zoneId keeps the text as received; Back Online goes to the app as a toast, not to show()', () async {
      final t = _Script([
        _feed('s1', 0, const []),
        _feed('s2', 2, [
          _a('AL2', eventType: 'Device Back Online', deviceId: 'ac233fc29bfc', channels: const ['In-app'], sound: false),
          _a('AL1', deviceId: 'ac233fc29c03', zoneId: 'z-1', zone: 'FVMI-2 · Ground Floor'),
        ]),
        _feed('s3', 3, [_a('AL3', zoneId: 'z-unknown', zone: 'Old text · Floor 2')]),
      ]);
      final shown = <FeedAlert>[];
      final sent = <Map<String, Object?>>[];
      final loop = AlertServiceLoop(engine: AlertFeedEngine(AlertsApi(t)), show: (a) async => shown.add(a), send: sent.add, setToken: (_) {});
      await loop.onMessage({'type': AlertMsg.zones, 'zones': {'Z-1': 'ZONE_1'}});
      await loop.tick();
      await loop.tick();
      expect(shown.single.zone, 'ZONE_1 · Ground Floor', reason: 'current name by zoneId, "· floor" kept');
      expect(sent.last['toasts'], isA<List<Object?>>().having((l) => l.length, 'length', 1));
      await loop.tick();
      expect(shown.last.zone, 'Old text · Floor 2', reason: 'zoneId unknown: the received text');
      // A new zones message REPLACES the old names (nothing older is kept).
      await loop.onMessage({'type': AlertMsg.zones, 'zones': <String, String>{}});
      expect(loop.zoneNames, isEmpty);
    });
  });

  group('zone name by zoneId', () {
    final dir = ZoneDirectory.of([const RtlZone(zoneId: 'Z-1', name: 'ZONE_1')], DateTime.utc(2026, 12, 2));

    test('the current name from the zones list replaces the alert text (case-insensitive id, floor suffix kept); unknown zoneId or no zoneId: the received text', () {
      final a = FeedAlert.tryParse(_a('1', zoneId: 'z-1', zone: 'FVMI-2 · Ground Floor'))!;
      expect(alertZoneText(a, dir), 'ZONE_1 · Ground Floor');
      final unknown = FeedAlert.tryParse(_a('2', zoneId: 'zzz', zone: 'Post AOI · Floor 1'))!;
      expect(alertZoneText(unknown, dir), 'Post AOI · Floor 1');
      final none = FeedAlert.tryParse(_a('3', zoneId: null, zone: 'Plant room'))!;
      expect(alertZoneText(none, dir), 'Plant room');
      expect(alertZoneText(a, const ZoneDirectory()), 'FVMI-2 · Ground Floor', reason: 'zones not loaded yet');
    });

    test('history and live-asset text use the zones list by zoneId too', () {
      expect(dir.nameOf('z-1', fallback: 'Router'), 'ZONE_1');
      expect(dir.nameOf('other', fallback: 'Router'), 'Router');
    });
  });

  group('sub assets in Locate: search, parent, note', () {
    final trolley = _asset('AR1', 'Trolley_01', tag: 'TAG-1');
    final cart = _asset('AR2', 'Cart_02', tags: const [], tag: 'TAG-2');
    final pump = _asset('AR3', 'Pump', tag: 'PUMP-3');
    final all = [trolley, cart, pump];

    test('sub assets are matched by assetRegistrationId and counted', () {
      final rows = locateEntries(all, _index, '');
      expect(rows.map((r) => (r.asset.assetId, r.subs.length)), [('AR1', 2), ('AR2', 1), ('AR3', 0)]);
      expect(subAssetCountText(1), '1 sub asset');
      expect(subAssetCountText(2), '2 sub assets');
    });

    test('search matches a sub asset by name, code and type: the PARENT is listed with the sub asset highlighted', () {
      for (final q in ['mlb', 'MLB-77', 'board']) {
        final rows = locateEntries(all, _index, q);
        expect(rows.map((r) => r.asset.assetId), ['AR1'], reason: q);
        expect(rows.single.matchedSubs.map((s) => s.name), ['MLB'], reason: q);
        expect(rows.single.ownMatch, isFalse, reason: 'listed only because of the sub asset');
      }
      expect(locateEntries(all, _index, 'trolley').single.matchedSubs, isEmpty);
      expect(locateEntries(all, _index, 'trolley').single.ownMatch, isTrue);
      expect(locateEntries(all, _index, 'nothing-like-this'), isEmpty);
      expect(locateEntries(all, null, 'mlb'), isEmpty, reason: 'hierarchy not loaded / failed: the plain list');
    });

    test('Locate note names the sub asset and its parent', () {
      expect(subAssetLocateNote(_index.forAsset(assetRegistrationId: 'AR1').firstWhere((s) => s.name == 'MLB'), trolley), 'MLB is on Trolley_01');
    });

    Future<void> openSheet(
      WidgetTester tester, {
      required List<(RtlAsset, String?)> located,
      required List<String> ledTags,
    }) async {
      tester.view.physicalSize = const Size(1170, 2532);
      tester.view.devicePixelRatio = 3;
      addTearDown(tester.view.reset);
      var hierarchyReads = 0;
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            subAssetIndexProvider.overrideWith((ref) async {
              hierarchyReads++;
              return _index;
            }),
            locateSessionFactoryProvider.overrideWithValue(() => _RecSession(ledTags)),
          ],
          child: MaterialApp(
            home: Scaffold(
              body: Builder(
                builder: (context) => Center(
                  child: ElevatedButton(
                    key: const ValueKey('open'),
                    onPressed: () => showLocateAssetSheet(context, assets: all, onTarget: (a, {note}) => located.add((a, note))),
                    child: const Text('open'),
                  ),
                ),
              ),
            ),
          ),
        ),
      );
      await tester.tap(find.byKey(const ValueKey('open')));
      await tester.pumpAndSettle();
      expect(hierarchyReads, 1, reason: 'asset-hierarchy once');
    }

    testWidgets('the list shows "N sub asset(s)" under each asset with sub assets, none under one without', (tester) async {
      await openSheet(tester, located: [], ledTags: []);
      expect(find.byKey(const ValueKey('locate-subcount-AR1')), findsOneWidget);
      expect(find.text('2 sub assets'), findsOneWidget);
      expect(find.text('1 sub asset'), findsOneWidget);
      expect(find.byKey(const ValueKey('locate-subcount-AR3')), findsNothing);
      expect(find.byKey(const ValueKey('locate-sub-row-AR1-h2')), findsNothing, reason: 'sub assets are listed only when a search hit them');
    });

    testWidgets('search "mlb": the parent with MLB highlighted underneath; Locate on MLB → the PARENT with the note "MLB is on Trolley_01"', (tester) async {
      final located = <(RtlAsset, String?)>[];
      await openSheet(tester, located: located, ledTags: []);
      await tester.enterText(find.byKey(const ValueKey('locate-search')), 'mlb');
      await tester.pumpAndSettle();
      expect(find.byKey(const ValueKey('locate-row-AR1')), findsOneWidget);
      expect(find.byKey(const ValueKey('locate-row-AR3')), findsNothing);
      expect(find.byKey(const ValueKey('locate-sub-row-AR1-h2')), findsOneWidget);
      expect(find.byKey(const ValueKey('locate-sub-row-AR1-h3')), findsNothing, reason: 'only the matching sub asset');
      await tester.tap(find.byKey(const ValueKey('locate-sub-target-h2')));
      await tester.pumpAndSettle();
      expect(located.single.$1.assetId, 'AR1', reason: 'the parent is located, never the sub asset');
      expect(located.single.$2, 'MLB is on Trolley_01');
    });

    testWidgets('LED / buzzer on a sub asset opens the panel on the PARENT\'s tag', (tester) async {
      final tags = <String>[];
      await openSheet(tester, located: [], ledTags: tags);
      await tester.enterText(find.byKey(const ValueKey('locate-search')), 'mlb');
      await tester.pumpAndSettle();
      await tester.tap(find.byKey(const ValueKey('locate-sub-led-h2')));
      await tester.pumpAndSettle();
      expect(tags, ['C30000AABB01'], reason: 'the parent\'s tag');
      expect(find.byKey(const ValueKey('locate-sub-note')), findsOneWidget);
      expect(find.text('MLB is on Trolley_01'), findsOneWidget);
    });

    testWidgets('parent without a tag: "No tag linked" and nothing is sent (no panel, no session)', (tester) async {
      final tags = <String>[];
      await openSheet(tester, located: [], ledTags: tags);
      await tester.enterText(find.byKey(const ValueKey('locate-search')), 'wheel');
      await tester.pumpAndSettle();
      expect(find.byKey(const ValueKey('locate-sub-row-AR2-h5')), findsOneWidget);
      await tester.tap(find.byKey(const ValueKey('locate-sub-led-h5')));
      await tester.pumpAndSettle();
      expect(find.text('No tag linked'), findsOneWidget);
      expect(tags, isEmpty, reason: 'no locate connection, nothing sent');
      expect(find.byKey(const ValueKey('locate-tag-line')), findsNothing, reason: 'the LED panel did not open');
    });
  });
}
