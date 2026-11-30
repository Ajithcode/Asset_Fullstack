import 'dart:convert';
import 'dart:io';

import 'package:asset360_mobile/app/router/routes.dart';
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
/// ac233fc29bfc, ZONE_1..ZONE_4 on Groundfloor), one test group per section of the change list.

Map<String, Object?> tagRow(
  String tagId, {
  String gatewayId = 'ac233fc29bfc',
  String zoneId = 'ZONE_1',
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

Map<String, Object?> trolley(String id, String tag, {String zoneId = 'ZONE_1', String zoneName = 'Zone 1', String at = '2026-11-30T10:14:52Z'}) => {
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
  final now = DateTime.utc(2026, 11, 30, 10, 15, 0);

  // ------------------------------------------------------------------ 1. live map

  group('1.3 / 1.4 snapshot + update kinds', () {
    test('a snapshot REPLACES the whole tag state (no merge); tags that vanished count as gone', () {
      final list = TagLiveList()..replace([TagLocation.tryParse(tagRow('c30000a3f570'))!, TagLocation.tryParse(tagRow('c30000a3f571'))!]);
      expect(list.length, 2);
      list.replace([TagLocation.tryParse(tagRow('c30000a3f570', zoneId: 'ZONE_2', zoneName: 'Zone 2'))!]);
      expect(list.length, 1, reason: 'the other tag is not merged back');
      expect(list['c30000a3f571'], isNull);
      expect(list.gone, {'c30000a3f571'});
      expect(list['c30000a3f570']!.zoneId, 'ZONE_2');
    });

    test('changed = FULL row replace (zone change = a move); seen = timestamp / rssi / battery / connection / status only; removed = dropped', () {
      final list = TagLiveList()..replace([TagLocation.tryParse(tagRow('c30000a3f570'))!, TagLocation.tryParse(tagRow('c30000a3f571'))!]);
      final moved = list.apply(
        TagLiveMessage.parse(
              jsonEncode({
                'type': 'update',
                'changed': [tagRow('c30000a3f570', gatewayId: 'ac233fc0ffee2', zoneId: 'ZONE_2', zoneName: 'Zone 2')],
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
      expect((a.zoneId, a.zoneName, a.gatewayId), ('ZONE_2', 'Zone 2', 'ac233fc0ffee2'));
      final b = list['c30000a3f571']!;
      expect((b.timestamp, b.rssi, b.battery, b.connection), (DateTime.utc(2026, 11, 30, 10, 15, 7), -70, 85, 'Online'));
      expect((b.zoneId, b.zoneName), ('ZONE_1', 'Zone 1'), reason: 'seen never changes the zone');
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
      final list = TagLiveList()..replace([TagLocation.tryParse(tagRow('c30000a3f5ee', zoneId: 'ZONE_3', zoneName: 'Zone 3', assetId: 'AR000005'))!]);
      final a = overlayTags(base, list, {}, now).asset('AR000005')!;
      expect((a.zoneLabel, a.location!.zoneId), ('Zone 3', 'ZONE_3'));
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
      expect(zoneDisplayName('ZONE_1', null), 'ZONE_1');
      expect(zoneDisplayName('ZONE_1', '  '), 'ZONE_1');
      expect(zoneDisplayName('ZONE_1', 'Hall A'), 'Hall A');
      expect(zoneDisplayName(null, null), isNull);
    });

    test('a renamed zone shows the new name on the next row; the key (zoneId) stays', () {
      final base = overview(assets: [trolley('AR000001', 'c30000a3f570', zoneName: 'Hall A')]);
      final before = overlayTags(base, TagLiveList()..replace([TagLocation.tryParse(tagRow('c30000a3f570', zoneName: 'Hall A'))!]), {}, now).asset('AR000001')!;
      expect((before.zoneLabel, rtlZoneId(before)), ('Hall A', 'zone_1'));
      // MDM rename: the same tag, the same zone id, `changed` is not even needed — the next full row carries the new name.
      final after = overlayTags(base, TagLiveList()..replace([TagLocation.tryParse(tagRow('c30000a3f570', zoneName: 'Assembly Hall'))!]), {}, now).asset('AR000001')!;
      expect((after.zoneLabel, rtlZoneId(after)), ('Assembly Hall', 'zone_1'));
      expect(rtlZoneText(after), 'Assembly Hall');
      // zoneName null → the id.
      final noName = overlayTags(base, TagLiveList()..replace([TagLocation.tryParse(tagRow('c30000a3f570', zoneName: null))!]), {}, now).asset('AR000001')!;
      expect(rtlZoneText(noName), 'ZONE_1', reason: 'the row still carries the id; shown as is');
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
            {'fromPlace': null, 'zoneId': 'ZONE_1', 'zoneName': 'Hall A', 'zoneCode': 'A', 'floorName': 'Groundfloor', 'gatewayIds': ['ac233fc29bfc'], 'from': '2026-11-29T10:05:00Z', 'to': '2026-11-29T14:20:00Z', 'minutes': 255.0, 'readings': 300},
            {'fromPlace': 'Hall A', 'zoneId': 'ZONE_2', 'zoneName': 'Hall B', 'floorName': 'Groundfloor', 'gatewayIds': ['ac233fc0ffee2'], 'from': '2026-11-29T14:20:00Z', 'to': '2026-11-30T09:58:00Z', 'minutes': 120.0, 'readings': 120},
          ],
        },
      ],
    };

    test('each visit = Zone In at `from` + Zone Out at `to`; the LAST visit has no Zone Out ("so far"); time spent = minutes', () {
      final m = AssetMovement.fromBody(json, assetId: 'AR000001')!;
      expect((m.assetId, m.visits.length), ('AR000001', 2));
      final e = historyEvents(m.visits);
      expect([for (final x in e) x.type], ['Zone In', 'Zone Out', 'Zone In']);
      expect(e[0].at, DateTime.utc(2026, 11, 29, 10, 5));
      expect(e[1].at, DateTime.utc(2026, 11, 29, 14, 20));
      expect(e[1].minutes, 255);
      expect((e[2].soFar, e[2].minutes), (true, 120.0));
      expect(e.last.isIn, isTrue);
      expect(m.visits[0].movement, 'Hall A', reason: 'the first visit has no origin');
      expect(m.visits[1].movement, 'Hall A → Hall B');
      expect(minutesText(255), '4 h 15 min');
      expect(minutesText(45), '45 min');
      expect(minutesText(1500), '1 d 1 h');
    });

    test('a visit without a zone name: zoneId, else "Gateway <id>", else "Unknown location"', () {
      LocationVisit v(Map<String, Object?> j) => LocationVisit.fromJson(j);
      expect(v({'zoneId': 'ZONE_3', 'zoneName': null, 'gatewayIds': ['gw1']}).place, 'ZONE_3');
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
      expect(index.parentNote('DOCK-01'), 'Sub asset of Laptop 01');
      expect(index.parentNote('LAP-01'), isNull);
      expect(SubAssetIndex.empty.forTag('LAP-01'), isEmpty, reason: 'a failed call = the list without sub assets');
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
