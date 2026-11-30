import 'dart:convert';
import 'dart:io';

import 'package:asset360_mobile/app/router/routes.dart';
import 'package:asset360_mobile/data/api/alerts/alerts_models.dart';
import 'package:asset360_mobile/data/api/assets/asset_hierarchy.dart';
import 'package:asset360_mobile/data/api/dashboard/dashboard_models.dart';
import 'package:asset360_mobile/data/api/dashboard/network_status_live.dart';
import 'package:asset360_mobile/data/api/tracking/location_history.dart';
import 'package:asset360_mobile/data/api/tracking/rtl_models.dart';
import 'package:asset360_mobile/data/api/tracking/tag_links.dart';
import 'package:asset360_mobile/data/api/tracking/tag_live.dart';
import 'package:asset360_mobile/data/tracking/device_status.dart';
import 'package:asset360_mobile/data/tracking/locate_commands.dart';
import 'package:asset360_mobile/data/repositories/rtl_repository.dart' show rtlFindAsset;
import 'package:asset360_mobile/data/tracking/rtl_logic.dart';
import 'package:asset360_mobile/data/tracking/tracked_assets.dart' as tracked show Freshness, freshnessOf;
import 'package:flutter_test/flutter_test.dart';

/// Doc-shaped JSON of docs/api/MOBILE-API-CHANGES.md (Chennai demo: AR000001.. trolleys, tags c30000a3f570.., gateway
/// ac233fc29bfc, zones named ZONE_1..ZONE_4 on Groundfloor with GUID ids), one test group per section of the change list.

/// Zone ids are GUIDs (the demo zones are NAMED ZONE_1 ... ZONE_4).
const zone1 = '2395c570-5a95-49b0-b2ce-8fb3ae20e7a2', zone2 = 'ea8e3483-8d75-4b90-abbe-8d04a84bc158', zone3 = '9b61f2c8-4525-4d8e-b3c7-4f5b4d3c75ad';

Map<String, Object?> tagRow(
  String tagId, {
  String gatewayId = 'ac233fc29bfc',
  String zoneId = zone1,
  String? zoneName = 'Zone 1',
  String timestamp = '2026-11-30T10:14:52Z',
  String connection = 'Online',
  bool plotted = true,
  List<String> issues = const [],
  String? assetId,
}) => {
  'tagId': tagId,
  'gatewayId': gatewayId,
  'deviceId': gatewayId.toUpperCase(),
  'gatewayName': 'GW Hall A',
  'timestamp': timestamp,
  'status': 'online',
  'connection': connection,
  'rssi': -62,
  'battery': 87,
  'plotted': plotted,
  'zoneId': plotted ? zoneId : null,
  'zoneName': plotted ? zoneName : null,
  'zoneCode': plotted ? 'A' : null,
  'floorPlanId': plotted ? 'fp-001' : null,
  'floorName': plotted ? 'Groundfloor' : null,
  'siteId': plotted ? 'site-1' : null,
  'x': plotted ? 42.5 : null,
  'y': plotted ? 61.0 : null,
  'trackingTagId': 'BLE-002901',
  'tagStatus': 'Assigned',
  if (assetId != null) 'asset': {'assetRegistrationId': assetId, 'assetTag': 'TROLLEY-01', 'assetName': 'Trolley 01'},
  'assetSource': 'tag-management',
  'matchIssues': issues,
};

RtlOverview overview({List<Map<String, Object?>> assets = const []}) => RtlOverview.fromJson({
  'generatedAt': '2026-11-30T10:15:00Z',
  'kpis': {'assetsInView': assets.length, 'moving': 0, 'stationary': assets.length, 'unknown': 0, 'locationAlerts': 0},
  'assets': assets,
  'gateways': [
    {'deviceId': 'AC233FC29BFC', 'name': 'GW Hall A', 'type': 'Gateway', 'connectivity': 'Online', 'lastSeenAt': '2026-11-30T10:14:59Z', 'tagsHeard': 4, 'plotted': true},
  ],
});

Map<String, Object?> trolley(String id, String tag, {String zoneId = zone1, String zoneName = 'Zone 1', String at = '2026-11-30T10:14:52Z'}) => {
  'assetId': id,
  'assetTag': 'TROLLEY-$id',
  'name': 'Trolley $id',
  'assetType': 'Trolley',
  'tracker': tag.toUpperCase(),
  'tags': [tag.toUpperCase()],
  'location': {
    'gatewayId': 'AC233FC29BFC',
    'zoneId': zoneId,
    'zoneName': zoneName,
    'floorName': 'Groundfloor',
    'floorPlanId': 'fp-001',
    'at': at,
  },
  'freshness': 'Live',
  'movement': 'Stationary',
  'lastValidLocationAt': at,
  'confidence': 'High',
};

void main() {
  trackingCounterTests();
  additiveFieldTests();
  final now = DateTime.utc(2026, 11, 30, 10, 15, 0);

  // ------------------------------------------------------------------ 1. live map

  group('1.3 / 1.4 snapshot + update kinds', () {
    test('a snapshot REPLACES the whole tag state (no merge); tags that vanished count as gone', () {
      final list = TagLiveList()..replace([TagLocation.tryParse(tagRow('c30000a3f570'))!, TagLocation.tryParse(tagRow('c30000a3f571'))!]);
      expect(list.length, 2);
      list.replace([TagLocation.tryParse(tagRow('c30000a3f570', zoneId: zone2, zoneName: 'Zone 2'))!]);
      expect(list.length, 1, reason: 'the other tag is not merged back');
      expect(list['c30000a3f571'], isNull);
      expect(list.gone, {'c30000a3f571'});
      expect(list['c30000a3f570']!.zoneId, zone2);
    });

    test('changed = FULL row replace (zone change = a move); seen = timestamp / rssi / battery / connection / status only; removed = dropped', () {
      final list = TagLiveList()..replace([TagLocation.tryParse(tagRow('c30000a3f570'))!, TagLocation.tryParse(tagRow('c30000a3f571'))!]);
      final moved = list.apply(
        TagLiveMessage.parse(
              jsonEncode({
                'type': 'update',
                'changed': [tagRow('c30000a3f570', gatewayId: 'ac233fc0ffee2', zoneId: zone2, zoneName: 'Zone 2')],
                'seen': [
                  {'tagId': 'c30000a3f571', 'gatewayId': 'ac233fc29bfc', 'timestamp': '2026-11-30T10:15:07Z', 'status': 'online', 'connection': 'Online', 'rssi': -70, 'battery': 85},
                ],
                'removed': ['c30000a3f5ff'],
              }),
            )!
            as TagUpdate,
      );
      expect(moved, {'c30000a3f570'});
      final a = list['c30000a3f570']!;
      expect((a.zoneId, a.zoneName, a.gatewayId), (zone2, 'Zone 2', 'ac233fc0ffee2'));
      final b = list['c30000a3f571']!;
      expect((b.timestamp, b.rssi, b.battery, b.connection), (DateTime.utc(2026, 11, 30, 10, 15, 7), -70, 85, 'Online'));
      expect((b.zoneId, b.zoneName), (zone1, 'Zone 1'), reason: 'seen never changes the zone');
      list.apply(const TagUpdate(removed: ['C30000A3F571']));
      expect(list['c30000a3f571'], isNull);
      expect(list.gone, contains('c30000a3f571'));
    });

    test('the backoff ladder is 2, 4, 8, 16, then 30 s', () {
      expect([for (final d in TagsLiveSocket.backoff) d.inSeconds], [2, 4, 8, 16, 30]);
    });

    test('closing the socket sends code 1000 (normal closure)', () async {
      final server = await HttpServer.bind('127.0.0.1', 0);
      addTearDown(() => server.close(force: true));
      final closed = server.first.then((req) async {
        final ws = await WebSocketTransformer.upgrade(req);
        await ws.drain<void>();
        return (ws.closeCode, ws.closeReason);
      });
      final socket = ioLiveSocket(Uri.parse('ws://127.0.0.1:${server.port}/api/real-time-location/tags/live'), 'tok');
      await socket.ready;
      await socket.close();
      expect((await closed).$1, 1000);
    });
  });

  group('1.6 No location (the server decides)', () {
    test('plotted == false, zoneId == null or location-stale = no location; a plotted row with a zone is located', () {
      expect(TagLocation.tryParse(tagRow('t'))!.noLocation, isFalse);
      expect(TagLocation.tryParse(tagRow('t', plotted: false, issues: const ['gateway-not-plotted']))!.noLocation, isTrue);
      expect(TagLocation.tryParse({...tagRow('t'), 'zoneId': null})!.noLocation, isTrue, reason: 'zoneId null');
      expect(TagLocation.tryParse(tagRow('t', issues: const ['location-stale']))!.noLocation, isTrue, reason: 'stale, even with the old zone');
      expect(TagLocation.tryParse(tagRow('t', plotted: false))!.noLocation, isTrue);
    });

    test('a stale row drops the asset\'s location and position: no marker, no zone; last seen stays; reason "tag offline"', () {
      final base = overview(assets: [trolley('AR000001', 'c30000a3f570'), trolley('AR000002', 'c30000a3f571')]);
      final list = TagLiveList()
        ..replace([
          TagLocation.tryParse(tagRow('c30000a3f570', timestamp: '2026-11-30T10:05:00Z', plotted: false, issues: const ['location-stale']))!,
          TagLocation.tryParse(tagRow('c30000a3f571'))!,
        ]);
      final o = overlayTags(base, list, {}, now);
      final a = o.asset('AR000001')!;
      expect(a.hasLocation, isFalse);
      expect((a.location, a.x, a.y, a.zoneLabel), (null, null, null, null));
      expect(a.lastValidLocationAt, DateTime.utc(2026, 11, 30, 10, 14, 52), reason: '"last seen" comes from lastValidLocationAt');
      expect(rtlNoLocationReason(a), 'tag offline');
      expect(rtlLastSeenText(a, now), 'Last seen 8 s ago');
      expect(o.asset('AR000002')!.hasLocation, isTrue, reason: 'the other tag keeps its location');
      // No marker: the asset is not placed anywhere.
      final p = placeAssets(o.assets, const []);
      expect(p.notOnPlan.map((x) => x.assetId), ['AR000001', 'AR000002'], reason: 'no plots here: nothing is invented');
    });

    test('rows are matched to assets by tag (overview tags[]) OR by asset.assetRegistrationId (doc 1.4)', () {
      // The overview does not know this tag, but the row says which asset it belongs to.
      final base = overview(assets: [{...trolley('AR000005', 'c30000a3f575', at: '2026-11-30T09:00:00Z'), 'tags': <String>[], 'tracker': null}]);
      final list = TagLiveList()..replace([TagLocation.tryParse(tagRow('c30000a3f5ee', zoneId: zone3, zoneName: 'Zone 3', assetId: 'AR000005'))!]);
      final a = overlayTags(base, list, {}, now).asset('AR000005')!;
      expect((a.zoneLabel, a.location!.zoneId), ('Zone 3', zone3));
    });

    test('a tag that dropped out of the socket state (removed / missing in a new snapshot) has no location either', () {
      final base = overview(assets: [trolley('AR000001', 'c30000a3f570')]);
      final list = TagLiveList()
        ..replace([TagLocation.tryParse(tagRow('c30000a3f570'))!])
        ..apply(const TagUpdate(removed: ['c30000a3f570']));
      final a = overlayTags(base, list, {}, now).asset('AR000001')!;
      expect(a.hasLocation, isFalse);
      expect(rtlNoLocationReason(a), isNotNull);
    });

    test('the web\'s reason words (doc 1.6) and the message', () {
      const a = RtlAsset(assetId: 'AR000001', name: 'Trolley 01');
      expect(rtlNoLocationReason(const RtlAsset(assetId: 'x', tags: ['t'])), 'tag not heard by any gateway yet');
      expect(rtlNoLocationReason(const RtlAsset(assetId: 'x')), 'no tag linked');
      expect(rtlReasonOffline, 'tag offline');
      expect(rtlReasonNotPlotted, 'gateway not plotted in a zone on a floor plan');
      expect(rtlNoLocationMessage(a), 'No location yet for Trolley 01: no tag linked');
    });
  });

  // ------------------------------------------------------------------ 3. zone names

  group('3 zone names: keyed by zoneId, the name is the latest message', () {
    test('a null zoneName shows the zoneId; a blank one too', () {
      expect(zoneDisplayName(zone1, null), zone1);
      expect(zoneDisplayName(zone1, '  '), zone1);
      expect(zoneDisplayName(zone1, 'Hall A'), 'Hall A');
      expect(zoneDisplayName(null, null), isNull);
    });

    test('a renamed zone shows the new name on the next row; the key (zoneId) stays', () {
      final base = overview(assets: [trolley('AR000001', 'c30000a3f570', zoneName: 'Hall A')]);
      final before = overlayTags(base, TagLiveList()..replace([TagLocation.tryParse(tagRow('c30000a3f570', zoneName: 'Hall A'))!]), {}, now).asset('AR000001')!;
      expect((before.zoneLabel, rtlZoneId(before)), ('Hall A', zone1.toLowerCase()));
      // MDM rename: the same tag, the same zone id, `changed` is not even needed — the next full row carries the new name.
      final after = overlayTags(base, TagLiveList()..replace([TagLocation.tryParse(tagRow('c30000a3f570', zoneName: 'Assembly Hall'))!]), {}, now).asset('AR000001')!;
      expect((after.zoneLabel, rtlZoneId(after)), ('Assembly Hall', zone1.toLowerCase()));
      expect(rtlZoneText(after), 'Assembly Hall');
      // zoneName null → the id.
      final noName = overlayTags(base, TagLiveList()..replace([TagLocation.tryParse(tagRow('c30000a3f570', zoneName: null))!]), {}, now).asset('AR000001')!;
      expect(rtlZoneText(noName), zone1, reason: 'the row still carries the id; shown as is');
    });
  });

  // ------------------------------------------------------------------ 4. device status

  group('4 device status: Online <= 2 min, Idle <= 10 min, Offline (gateways, repeaters, tags)', () {
    test('the rule and its borders', () {
      DateTime ago(Duration d) => now.subtract(d);
      expect(deviceStatusOf(ago(const Duration(seconds: 119)), now), 'Online');
      expect(deviceStatusOf(ago(const Duration(minutes: 2)), now), 'Online');
      expect(deviceStatusOf(ago(const Duration(minutes: 2, seconds: 1)), now), 'Idle');
      expect(deviceStatusOf(ago(const Duration(minutes: 10)), now), 'Idle');
      expect(deviceStatusOf(ago(const Duration(minutes: 10, seconds: 1)), now), 'Offline');
      expect(deviceStatusOf(null, now), 'Offline', reason: 'never heard');
      expect(freshnessOf(ago(const Duration(minutes: 5)), now), 'Stale');
      expect(freshnessOf(null, now), 'Unknown');
    });

    test('tags/live rows: computed from `timestamp`, not from the socket\'s `connection` (Online until 10 min)', () {
      const old = '2026-11-30T09:00:00Z'; // older than every row, so the socket rows win
      final base = overview(assets: [trolley('AR000001', 'c30000a3f570', at: old), trolley('AR000002', 'c30000a3f571', at: old), trolley('AR000003', 'c30000a3f572', at: old)]);
      final list = TagLiveList()
        ..replace([
          TagLocation.tryParse(tagRow('c30000a3f570', timestamp: '2026-11-30T10:14:00Z', connection: 'Online'))!, // 60 s
          TagLocation.tryParse(tagRow('c30000a3f571', timestamp: '2026-11-30T10:10:00Z', connection: 'Online'))!, // 5 min: socket says Online
          TagLocation.tryParse(tagRow('c30000a3f572', timestamp: '2026-11-30T10:00:00Z', connection: 'Idle'))!, // 15 min
        ]);
      final o = overlayTags(base, list, {}, now);
      expect(o.asset('AR000001')!.freshness, 'Live');
      expect(o.asset('AR000002')!.freshness, 'Stale', reason: 'Idle by the 2 / 10 min rule although `connection` is Online');
      expect(o.asset('AR000003')!.freshness, 'Offline');
    });

    test('server time: a phone clock 7 minutes behind does not make a fresh row look Idle', () {
      final clock = ServerClock();
      final phone = DateTime.utc(2026, 11, 30, 10, 8, 0); // the phone says 10:08, the server says 10:15
      clock.observe(DateTime.utc(2026, 11, 30, 10, 15, 0), phone);
      expect(clock.offset, const Duration(minutes: 7));
      final phoneLater = phone.add(const Duration(seconds: 30));
      final serverNow = clock.now(phoneLater);
      expect(serverNow, DateTime.utc(2026, 11, 30, 10, 15, 30));
      final ts = DateTime.utc(2026, 11, 30, 10, 14, 52);
      expect(deviceStatusOf(ts, serverNow), 'Online');
      final later = clock.now(phone.add(const Duration(minutes: 6)));
      expect(deviceStatusOf(ts, later), 'Idle');
      // The same through the overlay.
      final base = overview(assets: [trolley('AR000001', 'c30000a3f570', at: '2026-11-30T09:00:00Z')]);
      final list = TagLiveList()..replace([TagLocation.tryParse(tagRow('c30000a3f570'))!]);
      expect(overlayTags(base, list, {}, serverNow).asset('AR000001')!.freshness, 'Live');
      expect(overlayTags(base, list, {}, later).asset('AR000001')!.freshness, 'Stale');
    });

    test('the server time can also come from the HTTP Date header', () {
      expect(parseHttpDate('Mon, 30 Nov 2026 10:15:00 GMT'), DateTime.utc(2026, 11, 30, 10, 15));
      expect(parseHttpDate('nonsense'), isNull);
      expect(parseHttpDate(null), isNull);
    });

    test('gateways / repeaters: overview connectivity and GET /network-status/gateways, assets in range', () {
      final g = overview().gateways.single;
      expect(gatewayStateOf(g), RtlGatewayState.online);
      expect(gatewayStateOf(g, now: now), RtlGatewayState.online);
      expect(gatewayStateOf(g, now: now.add(const Duration(minutes: 5))), RtlGatewayState.idle, reason: 'ages between overview reads');
      expect(gatewayStateOf(g, now: now.add(const Duration(minutes: 30))), RtlGatewayState.offline);
      expect(gatewayStateOf(null), RtlGatewayState.offline);
      expect(g.tagsHeard, 4);
      final list = DashGatewayStatus.parseList([
        {'gatewayId': 'ac233fc29bfc', 'assetCount': 3, 'tagCount': 4, 'lastSeenAt': '2026-11-30T10:14:59Z', 'assets': <Object>[], 'unlinkedTagIds': <Object>[], 'status': 'Online'},
        {'gatewayId': 'ac233fc29bfd', 'assetCount': 0, 'tagCount': 0, 'lastSeenAt': null, 'status': 'Offline'},
        {'assetCount': 1},
      ]);
      expect(list.map((e) => (e.gatewayId, e.assetCount, e.status)), [('ac233fc29bfc', 3, 'Online'), ('ac233fc29bfd', 0, 'Offline')]);
    });
  });

  // ------------------------------------------------------------------ 5. LED / buzzer

  group('5 LED / buzzer', () {
    test('Turn off sends {"type":"off","tagid":…}; the app waits 95–100 s (the backend times out at 90 s)', () {
      expect(jsonEncode(turnOffCommand('C3:00:00:A3:F5:70')), '{"type":"off","tagid":"c30000a3f570"}');
      expect(locateAnswerTimeout.inSeconds, inInclusiveRange(95, 100));
      expect(locateRangeNote, contains("repeaters can't send"));
    });

    test('Sending… until the FINAL commandStatus; the server\'s message as is (range error, Gateway error 671)', () {
      var p = const LocateProgress(LocateStage.sending, message: 'Sending…');
      p = applyLocateFrame(p, {'type': 'commandSent', 'reqId': 1234, 'command': 'led', 'tagid': 'c30000a3f570', 'gatewayid': 'ac233fc29bfc'});
      expect(p.finished, isFalse);
      p = applyLocateFrame(p, {'type': 'commandStatus', 'reqId': 1234, 'command': 'led', 'status': 'accepted', 'code': 1, 'message': 'Gateway accepted the command.'});
      expect(p.finished, isFalse, reason: 'accepted is not final');
      final done = applyLocateFrame(p, {'type': 'commandStatus', 'reqId': 1234, 'command': 'led', 'status': 'completed', 'code': 2, 'error': 0, 'message': 'Tag is blinking.'});
      expect((done.stage, done.message, done.finished), (LocateStage.completed, 'Tag is blinking.', true));
      final failed = applyLocateFrame(p, {
        'type': 'commandStatus',
        'status': 'failed',
        'code': 671,
        'message': 'Gateway error 671: the tag did not respond. The gateway could not reach or command the tag.',
      });
      expect((failed.stage, failed.message), (LocateStage.failed, 'Gateway error 671: the tag did not respond. The gateway could not reach or command the tag.'));
      final timeout = applyLocateFrame(p, {'type': 'commandStatus', 'status': 'timeout', 'message': 'No answer from the gateway in time.'});
      expect((timeout.stage, timeout.message), (LocateStage.timeout, 'No answer from the gateway in time.'));
      const range = "Tag 'c30000a3f570' is out of the gateway's command range: no gateway heard it directly in the last 30 s (repeaters cannot send commands). Bring the tag closer to the gateway.";
      final err = applyLocateFrame(const LocateProgress(LocateStage.sending, message: 'Sending…'), {'type': 'error', 'message': range});
      expect((err.stage, err.message, err.finished), (LocateStage.error, range, true));
      expect(applyLocateFrame(done, {'type': 'commandStatus', 'reqId': 1234, 'status': 'timeout'}).stage, LocateStage.completed, reason: 'one FINAL result per command');
    });
  });

  // ------------------------------------------------------------------ 6. history

  group('6 location history (zone visits)', () {
    final json = {
      'from': '2026-11-29T10:00:00Z',
      'to': '2026-11-30T10:00:00Z',
      'total': 1,
      'page': 1,
      'pageSize': 200,
      'totalPages': 1,
      'items': [
        {
          'assetRegistrationId': 'AR000001',
          'assetCode': 'TROLLEY-01',
          'assetName': 'Trolley 01',
          'tagIds': ['C30000A3F570'],
          'history': [
            {'fromPlace': null, 'zoneId': zone1, 'zoneName': 'Hall A', 'zoneCode': 'A', 'floorName': 'Groundfloor', 'gatewayIds': ['ac233fc29bfc'], 'from': '2026-11-29T10:05:00Z', 'to': '2026-11-29T14:20:00Z', 'minutes': 255.0, 'readings': 300},
            {'fromPlace': 'Hall A', 'zoneId': zone2, 'zoneName': 'Hall B', 'floorName': 'Groundfloor', 'gatewayIds': ['ac233fc0ffee2'], 'from': '2026-11-29T14:20:00Z', 'to': '2026-11-30T09:58:00Z', 'minutes': 120.0, 'readings': 120},
          ],
        },
      ],
    };

    test('old asset-movement shape (fallback): the last visit is the current one; events newest first', () {
      final m = AssetMovement.fromBody(json, assetId: 'AR000001')!;
      expect((m.assetId, m.visits.length), ('AR000001', 2));
      final v = m.visits;
      final e = historyEvents([v.first, v.last.asCurrent()]);
      expect([for (final x in e) x.type], ['Zone In', 'Zone Out', 'Zone In'], reason: 'newest first: current Zone In, then the first visit\'s Zone Out and Zone In');
      expect(e[0].at, DateTime.utc(2026, 11, 29, 14, 20));
      expect((e[0].soFar, e[0].minutes), (true, 120.0));
      expect(e[1].at, DateTime.utc(2026, 11, 29, 14, 20));
      expect(e[1].minutes, 255);
      expect(e[2].at, DateTime.utc(2026, 11, 29, 10, 5));
      expect(v[0].movement, 'Hall A', reason: 'the first visit has no origin');
      expect(v[1].movement, 'Hall A → Hall B');
      expect(minutesText(255), '4 h 15 min');
      expect(minutesText(45), '45 min');
      expect(minutesText(1500), '1 d 1 h');
    });

    test('zone-visits shape (new): Zone In = enteredAt, Zone Out = exitedAt, current = "so far" from durationSec, newest first; names by id', () {
      final page = {
        'from': '2026-11-29T10:00:00Z',
        'to': '2026-11-30T10:00:00Z',
        'total': 3,
        'page': 1,
        'pageSize': 50,
        'totalPages': 1,
        'items': [
          {'visitId': 'c30000a3f570:3', 'assetRegistrationId': 'AR000001', 'tagId': 'c30000a3f570', 'zoneId': zone3, 'zoneName': 'Hall C (old name)', 'fromZoneName': 'Hall A (old name)', 'fromZoneId': zone1, 'enteredAt': '2026-11-30T09:12:00Z', 'exitedAt': null, 'isCurrent': true, 'durationSec': 3120.4},
          {'visitId': 'c30000a3f570:1', 'assetRegistrationId': 'AR000001', 'tagId': 'c30000a3f570', 'zoneId': zone1, 'zoneName': 'Hall A (old name)', 'fromZoneName': null, 'fromZoneId': null, 'enteredAt': '2026-11-30T07:00:00Z', 'exitedAt': '2026-11-30T09:12:00Z', 'isCurrent': false, 'durationSec': 7920.0},
        ],
      };
      final visits = [for (final e in page['items']! as List) LocationVisit.fromZoneVisit(e as Map<String, dynamic>)];
      final events = historyEvents(visits);
      expect([for (final x in events) (x.type, x.at, x.soFar)], [
        ('Zone In', DateTime.utc(2026, 11, 30, 9, 12), true),
        ('Zone Out', DateTime.utc(2026, 11, 30, 9, 12), false),
        ('Zone In', DateTime.utc(2026, 11, 30, 7), false),
      ]);
      expect(events[0].minutes, closeTo(52, .01), reason: 'durationSec 3120.4 → 52 min so far');
      expect(events[1].minutes, 132, reason: 'time spent in the closed visit');
      // Names come from the zones list by id (the zones were renamed): fromZoneId / zoneId, then the message's name.
      final dir = ZoneDirectory.of(const [RtlZone(zoneId: zone1, name: 'Hall A'), RtlZone(zoneId: zone3, name: 'Hall C')], DateTime.utc(2026, 11, 30));
      expect(visits[0].movementWith(dir), 'Hall A → Hall C');
      expect(visits[1].movementWith(dir), 'Hall A', reason: 'no origin on the first visit');
      expect(visits[0].movementWith(const ZoneDirectory()), 'Hall A (old name) → Hall C (old name)', reason: 'no zones list: the message names');
      expect(LocationVisit.fromZoneVisit({'zoneId': zone2, 'zoneName': null, 'enteredAt': '2026-11-30T07:00:00Z', 'exitedAt': null}).placeWith(const ZoneDirectory()), zone2, reason: 'no name anywhere: the id');
    });

    test('a visit without a zone name: zoneId, else "Gateway <id>", else "Unknown location"', () {
      LocationVisit v(Map<String, Object?> j) => LocationVisit.fromJson(j);
      expect(v({'zoneId': zone3, 'zoneName': null, 'gatewayIds': ['gw1']}).place, zone3);
      expect(v({'zoneName': null, 'gatewayIds': ['ac233fc29bfc']}).place, 'Gateway ac233fc29bfc');
      expect(v({'zoneName': null, 'gatewayIds': <String>[]}).place, 'Unknown location');
      expect(v({'fromPlace': 'Hall A', 'zoneName': null, 'gatewayIds': ['gw9']}).movement, 'Hall A → Gateway gw9');
    });

    test('the single-asset route answers with the asset itself (not a page); a page-shaped reply works too', () {
      final single = (json['items']! as List).first;
      expect(AssetMovement.fromBody(single)!.visits.length, 2);
      expect(AssetMovement.fromBody({'items': <Object>[]}), isNull);
      expect(AssetMovement.fromBody('nope'), isNull);
    });

    test('ranges: 24 h = the server default (no from / to sent), 7 d, 31 d (the maximum)', () {
      expect([for (final r in HistoryRange.values) r.label], ['24 h', '7 d', '31 d']);
      expect(HistoryRange.h24.serverDefault, isTrue);
      expect(HistoryRange.d7.span, const Duration(days: 7));
      expect(HistoryRange.d31.span, const Duration(days: 31));
    });
  });

  // ------------------------------------------------------------------ 7. sub assets

  group('7 sub assets', () {
    final items = HierarchyItem.parseList([
      {'id': 'h-1', 'itemKind': 'Asset', 'parentId': null, 'parentName': null, 'name': 'Laptop 01', 'assetTag': 'LAP-01', 'assetTypeName': 'Laptop', 'status': 'Active', 'childCount': 3},
      {'id': 'h-3', 'itemKind': 'Part', 'parentId': 'h-1', 'parentName': 'Laptop 01', 'name': 'Mouse wire', 'assetTag': null, 'assetTypeName': 'Cable', 'status': 'Active', 'childCount': 0},
      {'id': 'h-2', 'itemKind': 'Part', 'parentId': 'h-1', 'parentName': 'Laptop 01', 'name': 'Battery', 'assetTag': null, 'assetTypeName': 'Battery', 'status': 'Active', 'childCount': 1},
      {'id': 'h-4', 'itemKind': 'Part', 'parentId': 'h-2', 'parentName': 'Battery', 'name': 'Cell', 'assetTag': null, 'status': 'Active', 'childCount': 0},
      {'id': 'h-5', 'itemKind': 'Asset', 'parentId': 'h-1', 'parentName': 'Laptop 01', 'name': 'Dock', 'assetTag': ' dock-01 ', 'assetTypeName': 'Dock', 'status': 'Inactive', 'childCount': 0},
      {'id': 'h-6', 'itemKind': 'Part', 'parentId': 'missing', 'name': 'Orphan'},
      {'name': 'no id'},
    ]);
    final index = SubAssetIndex.build(items);

    test('sub assets of the list row with that asset tag (case-insensitive, trimmed), sorted by name', () {
      expect(index.forTag('lap-01').map((e) => e.name), ['Battery', 'Dock', 'Mouse wire']);
      expect(index.forTag('  LAP-01 ').length, 3);
      expect(index.forTag('NOPE'), isEmpty);
      expect(index.forTag(null), isEmpty);
      final battery = index.forTag('LAP-01').first;
      expect((battery.itemKind, battery.assetTypeName, battery.status, battery.childCount), ('Part', 'Battery', 'Active', 1));
    });

    test('a parent that is not an Asset (or has no tag) gives no sub assets; deeper levels walk the flat list', () {
      expect(index.forTag('DOCK-01'), isEmpty, reason: 'Dock has no children');
      expect(index.childrenOf(items.firstWhere((e) => e.id == 'h-2')).map((e) => e.name), ['Cell']);
      expect(index.forTag('BATTERY'), isEmpty);
    });

    test('an item that is itself an Asset with a tag gets "Sub asset of <parent>"', () {
      expect(index.parentNote(assetTag: 'DOCK-01'), 'Sub asset of Laptop 01');
      expect(index.parentNote(assetTag: 'LAP-01'), isNull);
      expect(SubAssetIndex.empty.forTag('LAP-01'), isEmpty, reason: 'a failed call = the list without sub assets');
    });

    test('server with assetRegistrationId (30 Nov): match by registration id; a node with a null id is not an asset (tag text is not used)', () {
      final items = HierarchyItem.parseList([
        {'id': 'h-1', 'itemKind': 'Asset', 'parentId': null, 'name': 'Trolley 01', 'assetTag': 'TROLLEY-01', 'childCount': 2, 'assetRegistrationId': 'AR000001'},
        {'id': 'h-2', 'itemKind': 'Part', 'parentId': 'h-1', 'name': 'Wheel', 'assetTag': null, 'childCount': 0, 'assetRegistrationId': null},
        {'id': 'h-3', 'itemKind': 'Asset', 'parentId': 'h-1', 'name': 'Toolbox', 'assetTag': 'BOX-9', 'childCount': 0, 'assetRegistrationId': 'AR000009'},
        // Same tag text as the parent, but not a registered asset: it has no sub assets and is not found by tag.
        {'id': 'h-4', 'itemKind': 'Asset', 'parentId': null, 'name': 'Ghost', 'assetTag': 'GHOST-1', 'childCount': 1, 'assetRegistrationId': null},
        {'id': 'h-5', 'itemKind': 'Part', 'parentId': 'h-4', 'name': 'Ghost part', 'childCount': 0, 'assetRegistrationId': null},
      ]);
      final index = SubAssetIndex.build(items);
      expect(items.first.assetRegistrationId, 'AR000001');
      expect(index.forAsset(assetRegistrationId: ' ar000001 ', assetTag: 'WRONG-TAG').map((e) => e.name), ['Toolbox', 'Wheel'], reason: 'by registration id (case-insensitive), not by the tag text');
      expect(index.forAsset(assetRegistrationId: 'AR000777', assetTag: 'TROLLEY-01'), isEmpty, reason: 'new server: the tag text is not used');
      expect(index.forAsset(assetTag: 'GHOST-1'), isEmpty, reason: 'null registration id = not an asset');
      expect(index.parentNote(assetRegistrationId: 'AR000009'), 'Sub asset of Trolley 01');
      expect(index.parentNote(assetRegistrationId: 'AR000001'), isNull);
    });

    test('an older server (no assetRegistrationId key at all): the asset-tag text is the fallback', () {
      final items = HierarchyItem.parseList([
        {'id': 'h-1', 'itemKind': 'Asset', 'parentId': null, 'name': 'Laptop 01', 'assetTag': 'LAP-01', 'childCount': 1},
        {'id': 'h-2', 'itemKind': 'Part', 'parentId': 'h-1', 'name': 'Mouse wire', 'childCount': 0},
      ]);
      expect(items.first.hasRegistrationKey, isFalse);
      expect(SubAssetIndex.build(items).forAsset(assetRegistrationId: 'AR000123', assetTag: ' lap-01 ').map((e) => e.name), ['Mouse wire']);
    });

    test('the tag of the PARENT: assetRegistrationId, else assetCode = asset tag, else the name; Inactive and unlinked rows are skipped', () {
      final rows = [
        const TagIdRow(tagId: 'c30000a3f580', status: 'Available'),
        const TagIdRow(tagId: 'c30000a3f570', status: 'Inactive', assetRegistrationId: 'AR000001', assetCode: 'TROLLEY-01', assetName: 'Trolley 01'),
        const TagIdRow(tagId: 'c30000a3f571', status: 'Assigned', assetRegistrationId: 'AR000002', assetCode: 'TROLLEY-02', assetName: 'Trolley 02'),
        const TagIdRow(tagId: 'c30000a3f572', status: 'Assigned', assetRegistrationId: 'AR000099', assetCode: 'TROLLEY-03', assetName: 'Trolley 03'),
        const TagIdRow(tagId: 'c30000a3f573', status: 'Assigned', assetRegistrationId: 'AR000098', assetCode: 'OTHER', assetName: ' trolley 04 '),
      ];
      expect(findTagForAsset(rows, assetId: 'ar000002')!.tagId, 'c30000a3f571', reason: 'by registration id');
      expect(findTagForAsset(rows, assetId: 'AR000003', assetTag: ' trolley-03 ')!.tagId, 'c30000a3f572', reason: 'by asset code = asset tag');
      expect(findTagForAsset(rows, assetId: 'AR000004', assetTag: 'X', name: 'Trolley 04')!.tagId, 'c30000a3f573', reason: 'by name');
      expect(findTagForAsset(rows, assetId: 'AR000001', assetTag: 'TROLLEY-01', name: 'Trolley 01'), isNull, reason: 'Inactive tag: No tag linked');
      expect(findTagForAsset(rows, assetId: 'AR000777'), isNull);
      expect(linkTagId(rows[2]), 'c30000a3f571');
    });
  });

  // ------------------------------------------------------------------ 8. deep link

  group('8 deep link ?asset=&tag=&action=', () {
    test('the route is /more/tracking?…&asset=&tag=&action=', () {
      final u = Uri.parse(Routes.trackingMap(view: 'rtl', asset: 'AR000001', tag: 'c30000a3f570', action: 'signal'));
      expect(u.path, '/more/tracking');
      expect(u.queryParameters, containsPair('asset', 'AR000001'));
      expect(u.queryParameters, containsPair('tag', 'c30000a3f570'));
      expect(u.queryParameters, containsPair('action', 'signal'));
      expect(u.queryParameters, containsPair('view', 'rtl'));
    });

    test('the asset is found by `asset`, else by `tag` (case-insensitive, separators ignored); not found = null', () {
      final o = overview(assets: [trolley('AR000001', 'c30000a3f570'), trolley('AR000002', 'c30000a3f571')]);
      expect(_find(o, asset: 'ar000002')!.assetId, 'AR000002');
      expect(_find(o, asset: 'AR-X', tag: 'C3:00:00:A3:F5:70')!.assetId, 'AR000001');
      expect(_find(o, tag: 'c30000a3f571')!.assetId, 'AR000002');
      expect(_find(o, asset: 'AR-X', tag: 'ffffffffffff'), isNull);
      expect(_find(o), isNull);
    });
  });
}

RtlAsset? _find(RtlOverview o, {String? asset, String? tag}) => rtlFindAsset(o, assetId: asset, tag: tag);

// ------------------------------------------------------------------ Tracking hub counters (same 2 / 10 min rule)

void trackingCounterTests() {
  group('Tracking hub Asset List counters: Online <= 2 min, Idle <= 10 min, Offline older, from the timestamp vs SERVER time', () {
    final server = DateTime.utc(2026, 11, 30, 10, 15);
    test('freshnessOf', () {
      expect(tracked.freshnessOf(server.subtract(const Duration(seconds: 90)), server), tracked.Freshness.live);
      expect(tracked.freshnessOf(server.subtract(const Duration(minutes: 2, seconds: 1)), server), tracked.Freshness.idle);
      expect(tracked.freshnessOf(server.subtract(const Duration(minutes: 10)), server), tracked.Freshness.idle);
      expect(tracked.freshnessOf(server.subtract(const Duration(minutes: 10, seconds: 1)), server), tracked.Freshness.stale);
      expect(tracked.freshnessOf(null, server), tracked.Freshness.unknown);
    });

    test('a phone clock 7 minutes behind: the counters use server time (trackingNow)', () {
      final clock = ServerClock()..observe(server, DateTime.utc(2026, 11, 30, 10, 8));
      final seen = DateTime.utc(2026, 11, 30, 10, 14, 30);
      expect(tracked.freshnessOf(seen, clock.now(DateTime.utc(2026, 11, 30, 10, 8, 30))), tracked.Freshness.live);
      expect(tracked.freshnessOf(seen, clock.now(DateTime.utc(2026, 11, 30, 10, 11))), tracked.Freshness.idle);
    });
  });
}

// ------------------------------------------------------------------ 30 Nov additive fields

void additiveFieldTests() {
  final now = DateTime.utc(2026, 11, 30, 10, 15, 0);

  group('serverTime on every live frame is the clock (rank: frame > overview > Date header)', () {
    test('snapshot / update frames carry serverTime; an older server\'s frame has none', () {
      final snap = TagLiveMessage.parse(jsonEncode({'type': 'snapshot', 'serverTime': '2026-11-30T10:15:00.123Z', 'tags': <Object>[]}))! as TagSnapshot;
      expect(snap.serverTime, DateTime.utc(2026, 11, 30, 10, 15, 0, 123));
      final up = TagLiveMessage.parse(jsonEncode({'type': 'update', 'serverTime': '2026-11-30T10:15:07.456Z', 'changed': <Object>[]}))! as TagUpdate;
      expect(up.serverTime, DateTime.utc(2026, 11, 30, 10, 15, 7, 456));
      expect((TagLiveMessage.parse(jsonEncode({'type': 'snapshot', 'tags': <Object>[]}))! as TagSnapshot).serverTime, isNull);
    });

    test('skew = serverTime - phone now, refreshed on every frame; the overview / Date header only fill in when no better source is recent', () {
      final c = ServerClock();
      final phone = DateTime.utc(2026, 11, 30, 10, 0, 0);
      c.observe(DateTime.utc(2026, 11, 30, 10, 7), phone, rank: ServerClock.rankFrame);
      expect(c.offset, const Duration(minutes: 7));
      c.observe(DateTime.utc(2026, 11, 30, 10, 7, 11), phone.add(const Duration(seconds: 10)), rank: ServerClock.rankFrame);
      expect(c.offset, const Duration(minutes: 7, seconds: 1), reason: 'refreshed on each frame');
      // A fresh frame source is not overridden by a worse one...
      c.observe(DateTime.utc(2026, 11, 30, 11), phone.add(const Duration(seconds: 20)), rank: ServerClock.rankOverview);
      c.observe(DateTime.utc(2026, 11, 30, 11), phone.add(const Duration(seconds: 20)), rank: ServerClock.rankDate);
      expect(c.offset, const Duration(minutes: 7, seconds: 1));
      // ...but once the socket has been quiet for a while the overview takes over again (older server / closed socket).
      c.observe(DateTime.utc(2026, 11, 30, 10, 5), phone.add(const Duration(minutes: 3)), rank: ServerClock.rankOverview);
      expect(c.offset, const Duration(minutes: 2));
      c.reset();
      c.observe(DateTime.utc(2026, 11, 30, 10, 15), DateTime.utc(2026, 11, 30, 10, 10), rank: ServerClock.rankDate);
      expect(c.offset, const Duration(minutes: 5), reason: 'the Date header works when it is all there is');
    });
  });

  group('connection follows the 2 / 10 min rule: first paint, then re-derived from timestamp', () {
    test('a row without a timestamp uses `connection`; one with a timestamp is derived with server time as the minutes pass', () {
      final base = overview(assets: [trolley('AR000001', 'c30000a3f570', at: '2026-11-30T09:00:00Z')]);
      final noTs = {...tagRow('c30000a3f570', connection: 'Idle'), 'timestamp': null};
      expect(overlayTags(base, TagLiveList()..replace([TagLocation.tryParse(noTs)!]), {}, now).asset('AR000001')!.freshness, 'Stale', reason: 'first paint from `connection`');
      final list = TagLiveList()..replace([TagLocation.tryParse(tagRow('c30000a3f570', connection: 'Online'))!]); // heard 10:14:52
      expect(overlayTags(base, list, {}, now).asset('AR000001')!.freshness, 'Live');
      expect(overlayTags(base, list, {}, now.add(const Duration(minutes: 3))).asset('AR000001')!.freshness, 'Stale', reason: 'a quiet tag is not re-sent: derived from the timestamp');
      expect(overlayTags(base, list, {}, now.add(const Duration(minutes: 11))).asset('AR000001')!.freshness, 'Offline');
    });
  });

  group('zones list (GET /api/real-time-location/zones): zoneId (GUID) → current name', () {
    final zonesJson = [
      {'zoneId': zone1, 'mdmZoneId': '6b091709d56074949ee6857d', 'name': 'ZONE_1', 'code': '22', 'floorPlanId': 'de034bcb-9136-488f-b187-33000b673c1d', 'floorName': 'Groundfloor', 'siteId': '6b07cba0d56074949ee6854e', 'siteName': 'Head Office'},
      {'zoneId': zone2, 'mdmZoneId': null, 'name': 'Assembly', 'code': null, 'floorPlanId': 'de034bcb', 'floorName': 'Groundfloor', 'siteId': null, 'siteName': null},
      {'name': 'no id'},
    ];

    test('parses; nameOf: the list, else the message name, else the id', () {
      final zones = RtlZone.parseList(zonesJson);
      expect(zones.map((z) => z.zoneId), [zone1, zone2]);
      expect((zones.first.mdmZoneId, zones.first.floorName, zones.first.siteName), ('6b091709d56074949ee6857d', 'Groundfloor', 'Head Office'));
      final dir = ZoneDirectory.of(zones, now);
      expect(dir.nameOf(zone1.toUpperCase(), fallback: 'stale'), 'ZONE_1', reason: 'case-insensitive id, the list wins over the message');
      expect(dir.nameOf(zone3, fallback: 'Hall C'), 'Hall C', reason: 'not in the list: the message\'s zoneName');
      expect(dir.nameOf(zone3), zone3, reason: 'nothing else: the id');
      expect(dir.knows(zone3), isFalse);
      expect(dir.knows(zone1), isTrue);
      expect(dir.knows(null), isTrue);
    });

    test('live / overview assets are shown under the CURRENT name (location + path), keyed by id; unknown ids keep the message name', () {
      final base = overview(assets: [trolley('AR000001', 'c30000a3f570', zoneName: 'Old Name'), trolley('AR000002', 'c30000a3f571', zoneId: zone3, zoneName: 'Hall C')]);
      final dir = ZoneDirectory.of(RtlZone.parseList(zonesJson), now);
      final o = applyZoneNames(base, dir);
      expect(o.asset('AR000001')!.zoneLabel, 'ZONE_1');
      expect(o.asset('AR000001')!.location!.zoneId, zone1);
      expect(o.asset('AR000002')!.zoneLabel, 'Hall C');
      expect(identical(applyZoneNames(base, const ZoneDirectory()), base), isTrue);
      final withPath = const RtlLocation(gatewayId: 'g', zoneId: zone1, zoneName: 'Old', locationPath: 'Head Office › Groundfloor › Old').withZoneName('New');
      expect((withPath.zoneName, withPath.locationPath), ('New', 'Head Office › Groundfloor › New'));
    });

    test('alerts: zoneId is kept and shown under the current name, "· floor" suffix kept; without zoneId the text is as received', () {
      final a = FeedAlert.tryParse({'alertId': 'AL1', 'zone': 'Old Hall · Groundfloor', 'zoneId': zone1, 'status': 'Open'})!;
      expect(a.zoneId, zone1);
      expect(FeedAlert.tryParse(a.toJson())!.zoneId, zone1, reason: 'stored with the cached list');
      final dir = ZoneDirectory.of(RtlZone.parseList(zonesJson), now);
      expect(alertZoneText(a, dir), 'ZONE_1 · Groundfloor');
      expect(alertZoneText(a, const ZoneDirectory()), 'Old Hall · Groundfloor');
      final outdoor = FeedAlert.tryParse({'alertId': 'AL2', 'zone': 'Car park', 'zoneId': null, 'status': 'Open'})!;
      expect(outdoor.zoneId, isNull);
      expect(alertZoneText(outdoor, dir), 'Car park');
    });
  });

  group('gateways: name, type (gateway / repeater), assetsInRange', () {
    final list = DashGatewayStatus.parseList([
      {'gatewayId': 'ac233fc29bfc', 'name': 'Gateway_01', 'type': 'gateway', 'status': 'Online', 'assetsInRange': 10, 'assetCount': 8, 'tagCount': 10, 'lastSeenAt': '2026-11-30T10:14:10Z', 'assets': <Object>[], 'unlinkedTagIds': <Object>[]},
      {'gatewayId': 'c3000080a956', 'name': 'Repeater_01', 'type': 'Repeater', 'status': 'Idle', 'assetsInRange': 3, 'assetCount': 2, 'tagCount': 3},
      {'gatewayId': 'old-server', 'status': 'Online', 'assetCount': 2, 'tagCount': 5},
    ]);

    test('parsed; the repeater flag; assets in range falls back to tagCount on an older server', () {
      expect((list[0].name, list[0].type, list[0].inRange, list[0].isRepeater), ('Gateway_01', 'gateway', 10, false));
      expect((list[1].name, list[1].type, list[1].inRange, list[1].isRepeater), ('Repeater_01', 'repeater', 3, true));
      expect((list[2].name, list[2].type, list[2].inRange), (null, null, 5));
      expect(isRepeaterType('repeater'), isTrue);
      expect(isRepeaterType('Repeater'), isTrue);
      expect(isRepeaterType('gateway'), isFalse);
      expect(isRepeaterType(null), isFalse);
    });
  });
}
