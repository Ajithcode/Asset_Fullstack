import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:asset360_mobile/app/app.dart';
import 'package:asset360_mobile/app/router/app_router.dart';
import 'package:asset360_mobile/app/router/routes.dart';
import 'package:asset360_mobile/data/api/api_config.dart';
import 'package:asset360_mobile/data/api/auth_models.dart';
import 'package:asset360_mobile/data/api/token_store.dart';
import 'package:asset360_mobile/data/repositories/auth_repository.dart';
import 'package:asset360_mobile/data/repositories/rtl_repository.dart';
import 'package:asset360_mobile/data/tracking/locate_session.dart' show LocateChannel;
import 'package:asset360_mobile/data/repositories/session_repository.dart';
import 'package:asset360_mobile/data/repositories/tracking_live_repository.dart' show PlanImage, planImageProvider;
import 'package:asset360_mobile/features/auth/splash_screen.dart';
import 'package:asset360_mobile/features/more/tracking/live/rtl/rtl_map.dart' show rtlLocateColor;
import 'package:flutter/material.dart';
import 'package:flutter_map/flutter_map.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_riverpod/misc.dart' show Override;
import 'package:flutter_test/flutter_test.dart';

import 'fake_asset_backend.dart';
import 'rtl_samples.dart';
import 'tracking_samples.dart';

class _SignedIn extends SessionNotifier {
  @override
  SessionState build() => super.build().copyWith(loggedIn: true, rememberMe: true);
}

class _AuthIn extends AuthNotifier {
  @override
  AuthState build() => AuthSignedIn(
    user: const CurrentUser(fullName: 'Demo User', clientId: 'CLT-1001', tenantId: 'TENANT-DEFAULT'),
    tokens: TokenPair(accessToken: 'tok-1', refreshToken: 'r-1', expiresAt: DateTime.now().add(const Duration(hours: 1))),
    rememberMe: false,
  );
}

/// [rtlOverviewJson] with [edit] applied to the asset [id].
Map<String, Object?> _overview(String id, void Function(Map<String, dynamic> asset) edit) {
  final j = jsonDecode(jsonEncode(rtlOverviewJson)) as Map<String, dynamic>;
  edit((j['assets'] as List).cast<Map<String, dynamic>>().firstWhere((a) => a['assetId'] == id));
  return j;
}

void main() {
  late FakeAssetBackend backend;
  final frame = PlanFrame.forAspect(1.5); // the test plan picture is 600 × 400

  setUp(() {
    backend = FakeAssetBackend()
      ..seedTracking(DateTime.now)
      ..seedRtl();
    debugApiMode = true;
  });

  tearDown(() => debugApiMode = false);

  Future<ProviderContainer> open(WidgetTester tester, [String route = Routes.tracking, List<Override> extra = const []]) async {
    tester.view.physicalSize = const Size(1170, 2532);
    tester.view.devicePixelRatio = 3;
    addTearDown(tester.view.reset);
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          ...backend.overrides,
          ...extra,
          sessionProvider.overrideWith(_SignedIn.new),
          authProvider.overrideWith(_AuthIn.new),
          tokenStoreProvider.overrideWithValue(MemoryTokenStore()),
          planImageProvider.overrideWith((ref, url) async => PlanImage(Uint8List.fromList(base64Decode(rtlPng1x1)), 600, 400)),
        ],
        child: const Asset360App(),
      ),
    );
    await tester.pump(SplashScreen.duration);
    await tester.pumpAndSettle();
    final c = ProviderScope.containerOf(tester.element(find.byType(Scaffold).first));
    c.read(routerProvider).go(route);
    await tester.pumpAndSettle();
    return c;
  }

  MapCamera camera(WidgetTester t) => MapCamera.of(t.element(find.byType(MarkerLayer).first));

  Finder asset(String id) => find.byKey(ValueKey('rtl-asset-$id'));
  Finder pulse([Finder? within]) => within == null
      ? find.byKey(const ValueKey('rtl-pulse'))
      : find.descendant(of: within, matching: find.byKey(const ValueKey('rtl-pulse')));

  Color outlineOf(WidgetTester t, String id) {
    final box = t.widget<AnimatedContainer>(find.descendant(of: asset(id), matching: find.byType(AnimatedContainer)));
    return ((box.decoration! as BoxDecoration).border! as Border).top.color;
  }

  /// Pumps in small steps until [f] is on screen (a pulse lasts 5 s; pumpAndSettle would run it to the end).
  Future<void> pumpUntil(WidgetTester t, Finder f) async {
    for (var i = 0; i < 60 && f.evaluate().isEmpty; i++) {
      await t.pump(const Duration(milliseconds: 50));
    }
  }

  Future<void> locate(WidgetTester t, String id) async {
    await t.ensureVisible(find.byKey(const ValueKey('rtl-locate')));
    await t.pumpAndSettle();
    await t.tap(find.byKey(const ValueKey('rtl-locate')));
    await t.pumpAndSettle();
    await t.tap(find.byKey(ValueKey('locate-target-$id')));
  }

  // ------------------------------------------------------------------ the reasons (pure)

  group('"No location" reasons (the web\'s words, doc 1.6)', () {
    RtlAsset a({
      List<String> tags = const ['T1'],
      String? tracker,
      RtlLocation? location,
      String freshness = 'Live',
      List<String> issues = const [],
    }) => RtlAsset(assetId: 'x', name: 'Pump', tags: tags, tracker: tracker, location: location, freshness: freshness, matchIssues: issues);

    const located = RtlLocation(gatewayId: 'g', zoneId: 'z', floorPlanId: 'p');

    test('no tag linked / tag not heard yet / tag offline / gateway not plotted in a zone on a floor plan', () {
      expect(rtlNoLocationReason(a(tags: const [])), 'no tag linked');
      expect(rtlNoLocationReason(a(tags: const [], tracker: ' ')), 'no tag linked');
      expect(rtlNoLocationReason(a(tags: const [], tracker: 'T9', location: located)), isNull);
      expect(rtlNoLocationReason(a()), 'tag not heard by any gateway yet');
      expect(rtlNoLocationReason(a(freshness: 'Offline')), 'tag offline');
      expect(rtlNoLocationReason(a(location: located, issues: const ['location-stale'])), 'tag offline');
      expect(rtlNoLocationReason(a(location: const RtlLocation(gatewayId: 'GW-9'), issues: const ['gateway-not-plotted'])),
          'gateway not plotted in a zone on a floor plan');
      expect(rtlNoLocationReason(a(location: const RtlLocation(gatewayId: 'GW-9', floorPlanId: 'p'))), 'gateway not plotted in a zone on a floor plan',
          reason: 'zoneId null = No location (doc 1.6)');
      expect(rtlNoLocationReason(a(location: located)), isNull);
      expect(rtlNoLocationText(a(tags: const [])), 'No location · no tag linked');
      expect(rtlNoLocationMessage(a(tags: const [])), 'No location yet for Pump: no tag linked');
      expect(rtlUnplacedReason(a(location: const RtlLocation(gatewayId: 'GW-1'))), 'gateway GW-1 is not plotted on this floor plan');
      expect(rtlNoFloorPlanReason, 'its floor has no floor plan');
    });
  });

  // ------------------------------------------------------------------ Locate

  /// The opacity of the marker of [id] (dimmed = 0.3, a blinking one flashes between 1 and 0.35).
  double opacityOf(WidgetTester t, String id) => t
      .widget<Opacity>(find.descendant(of: find.descendant(of: asset(id), matching: find.byKey(const ValueKey('rtl-asset-fade'))), matching: find.byType(Opacity)))
      .opacity;

  void expectFullPlan(WidgetTester t) {
    final cam = camera(t);
    expect(cam.visibleBounds.contains(frame.topLeft), isTrue, reason: 'the whole plan is in view (top-left)');
    expect(cam.visibleBounds.contains(frame.bottomRight), isTrue, reason: 'the whole plan is in view (bottom-right)');
  }

  group('Locate (target icon): the FULL plan, the asset blinks, every other marker is dimmed', () {
    testWidgets('fits the whole plan, blinks the ASSET (not the gateway) and dims the others, which stay visible; Clear undims', (tester) async {
      await open(tester);
      expect(opacityOf(tester, 'AR-000124'), 1, reason: 'nothing dimmed before a Locate');
      // Zoom in first so "fit the whole plan" is a real move.
      await tester.ensureVisible(find.byTooltip('Zoom in'));
      await tester.pumpAndSettle();
      await tester.tap(find.byTooltip('Zoom in'));
      await tester.pumpAndSettle();
      await tester.tap(find.byTooltip('Zoom in'));
      await tester.pumpAndSettle();
      final zoomed = camera(tester);
      expect(zoomed.visibleBounds.contains(frame.topLeft), isFalse, reason: 'zoomed in');
      await locate(tester, 'AR-000123');
      await pumpUntil(tester, pulse());
      expect(pulse(), findsOneWidget);
      expect(pulse(asset('AR-000123')), findsOneWidget, reason: 'the asset blinks');
      expect(pulse(find.byKey(const ValueKey('rtl-gw-ac233fc0ffee'))), findsNothing, reason: 'not the gateway');
      expect(pulse(asset('AR-000124')), findsNothing);
      await tester.pump(const Duration(seconds: 1));
      expectFullPlan(tester);
      expect(camera(tester).zoom, lessThan(zoomed.zoom), reason: 'the full plan, not a zone zoom');
      // Others are dimmed but still there (not hidden, not clustered); the located one is not dimmed.
      expect(asset('AR-000124'), findsOneWidget);
      expect(opacityOf(tester, 'AR-000124'), closeTo(.3, 1e-9));
      expect(opacityOf(tester, 'AR-000123'), greaterThanOrEqualTo(.35), reason: 'the located marker flashes, it is never dimmed to 0.3');
      expect(find.byKey(const ValueKey('rtl-note')), findsNothing);
      // The blink runs a few loops, then the steady red outline stays and the others stay dimmed.
      await tester.pumpAndSettle();
      expect(pulse(), findsNothing);
      expect(outlineOf(tester, 'AR-000123'), rtlLocateColor);
      expect(opacityOf(tester, 'AR-000123'), 1);
      expect(opacityOf(tester, 'AR-000124'), closeTo(.3, 1e-9));
      expect(find.byKey(const ValueKey('rtl-callout')), findsOneWidget);
      tester.widget<ActionChip>(find.byKey(const ValueKey('rtl-clear-locate'))).onPressed!(); // the chip may sit under the header
      await tester.pumpAndSettle();
      expect(opacityOf(tester, 'AR-000124'), 1, reason: 'Clear: back to the normal map');
    });

    testWidgets('the asset card\'s Show on map (an asset drawn at its gateway plot): full plan, blinking, others dimmed', (tester) async {
      // FORK-02's zone is not drawn on this plan: it sits at its gateway's plot (GW-02 at 75 / 60).
      await open(tester);
      await tester.ensureVisible(asset('AR-000124'));
      await tester.pumpAndSettle();
      await tester.tap(asset('AR-000124'));
      await tester.pumpAndSettle();
      final sheet = find.descendant(of: find.byType(BottomSheet).last, matching: find.byType(Scrollable)).first;
      await tester.scrollUntilVisible(find.text('Show on map'), 200, scrollable: sheet);
      await tester.pumpAndSettle();
      await tester.tap(find.text('Show on map'));
      await pumpUntil(tester, pulse());
      expect(pulse(asset('AR-000124')), findsOneWidget);
      expect(pulse(find.byKey(const ValueKey('rtl-gw-gw-02'))), findsNothing, reason: 'the asset, not the gateway');
      await tester.pump(const Duration(seconds: 1));
      expectFullPlan(tester);
      expect(opacityOf(tester, 'AR-000123'), closeTo(.3, 1e-9));
      await tester.pumpAndSettle();
      expect(outlineOf(tester, 'AR-000124'), rtlLocateColor);
    });

    testWidgets('View on Map (deep link ?asset=) does the same', (tester) async {
      await open(tester, Routes.trackingMap(view: 'rtl', asset: 'AR-000123'));
      expect(outlineOf(tester, 'AR-000123'), rtlLocateColor);
      expectFullPlan(tester);
      expect(opacityOf(tester, 'AR-000124'), closeTo(.3, 1e-9));
    });

    testWidgets('a marker tap starts Locate (full plan, it blinks, others dimmed) AND opens its card; tapping empty map ends it', (tester) async {
      await open(tester);
      await tester.ensureVisible(find.byTooltip('Zoom in'));
      await tester.pumpAndSettle();
      await tester.tap(find.byTooltip('Zoom in'));
      await tester.pumpAndSettle();
      await tester.ensureVisible(asset('AR-000123'));
      await tester.pumpAndSettle();
      await tester.tap(asset('AR-000123'));
      await tester.pump(const Duration(milliseconds: 300));
      await pumpUntil(tester, pulse());
      expect(find.text('Cooling Pump 01'), findsWidgets, reason: 'its card is open');
      expect(find.text('Current Zone'), findsOneWidget, reason: 'the asset card is open');
      expect(pulse(asset('AR-000123')), findsOneWidget, reason: 'it blinks');
      expect(opacityOf(tester, 'AR-000124'), closeTo(.3, 1e-9), reason: 'the others are dimmed');
      expectFullPlan(tester);
      // Close the card, then tap an empty spot of the map: the Locate ends.
      await tester.tapAt(const Offset(20, 20));
      await tester.pumpAndSettle();
      final map = find.byType(FlutterMap);
      await tester.ensureVisible(map);
      await tester.pumpAndSettle();
      final box = tester.getRect(map);
      await tester.tapAt(box.topLeft + Offset(12, box.height * .5));
      await tester.pump(const Duration(milliseconds: 400)); // the map waits out a possible double tap
      await tester.pumpAndSettle();
      expect(opacityOf(tester, 'AR-000124'), 1, reason: 'tap on empty map: back to the normal map');
      expect(find.byKey(const ValueKey('rtl-clear-locate')), findsNothing);
    });

    test('nothing is clustered while locating: a crowded gateway fans out all its assets, apart from each other', () {
      final crowd = fanOffsets(12, spread: true);
      expect(crowd.toSet(), hasLength(12), reason: 'distinct spots');
      expect(crowd.every((o) => o.dx != 0 || o.dy != 0), isTrue);
      expect(fanOffsets(12).every((o) => o.dx == 0 && o.dy == 0), isTrue, reason: 'without Locate the count bubble is used');
    });
  });

  // ------------------------------------------------------------------ gateways / repeaters

  group('Gateways and repeaters on the map', () {
    setUp(() {
      backend.on('GET', '/api/dashboards/network-status/gateways', (_) => const FakeReply(200, [
        {'gatewayId': 'ac233fc0ffee', 'name': 'Gateway_01', 'type': 'gateway', 'status': 'Online', 'assetsInRange': 10, 'assetCount': 8, 'tagCount': 10, 'lastSeenAt': '2026-11-19T10:14:55Z', 'assets': <Object>[], 'unlinkedTagIds': <Object>[]},
        {'gatewayId': 'ac233fc0beef', 'name': 'Repeater_A', 'type': 'repeater', 'status': 'Idle', 'assetsInRange': 3, 'assetCount': 2, 'tagCount': 3, 'lastSeenAt': '2026-11-19T10:10:00Z'},
      ]));
    });

    testWidgets('a repeater is drawn with the repeater icon; the sheet shows name, type, status and assets in range', (tester) async {
      await open(tester);
      final gw = find.byKey(const ValueKey('rtl-gw-gw-02'));
      await tester.ensureVisible(gw);
      await tester.pumpAndSettle();
      expect(find.descendant(of: gw, matching: find.byIcon(Icons.cell_tower_rounded)), findsOneWidget, reason: 'repeater icon');
      expect(find.descendant(of: find.byKey(const ValueKey('rtl-gw-ac233fc0ffee')), matching: find.byIcon(Icons.router_rounded)), findsOneWidget, reason: 'a gateway keeps the router icon');
      tester.widget<GestureDetector>(find.descendant(of: gw, matching: find.byType(GestureDetector)).first).onTap!(); // the marker may sit under the header
      await tester.pumpAndSettle();
      expect(find.text('Repeater_A'), findsOneWidget);
      expect(find.text('Repeater · AC233FC0BEEF'), findsOneWidget);
      expect(find.text('Assets in range'), findsOneWidget);
      expect(find.text('3'), findsWidgets);
      expect(tester.widget<Text>(find.byKey(const ValueKey('rtl-gw-status'))).data, 'Idle', reason: '10:10 vs server 10:15 = Idle');
    });
  });

  // ------------------------------------------------------------------ deep link (doc 7.3)

  group('Deep link ?asset=&tag=&action=', () {
    testWidgets('the route carries asset, tag and action', (tester) async {
      final u = Uri.parse(Routes.trackingMap(view: 'rtl', asset: 'AR000123', tag: 'c30000aabb01', action: 'live'));
      expect((u.path, u.queryParameters['asset'], u.queryParameters['tag'], u.queryParameters['action']), ('/more/tracking', 'AR000123', 'c30000aabb01', 'live'));
    });

    testWidgets('the asset is found by its tag when ?asset= is missing or unknown', (tester) async {
      await open(tester, Routes.trackingMap(view: 'rtl', asset: 'AR-NOPE', tag: 'C3:00:00:AA:BB:01'));
      expect(outlineOf(tester, 'AR-000123'), rtlLocateColor);
      expect(find.byKey(const ValueKey('rtl-note')), findsNothing);
    });

    testWidgets('not found → "No location yet: <asset> (tag <tag>) has not been heard by a gateway."', (tester) async {
      await open(tester, Routes.trackingMap(view: 'rtl', asset: 'AR-NOPE', tag: 'c3ffffffffff'));
      expect(find.text('No location yet: AR-NOPE (tag c3ffffffffff) has not been heard by a gateway.'), findsOneWidget);
      expect(opacityOf(tester, 'AR-000123'), 1, reason: 'nothing dimmed');
    });

    testWidgets('action=signal opens the LED / buzzer panel on the asset', (tester) async {
      await open(tester, Routes.trackingMap(view: 'rtl', asset: 'AR-000123', tag: 'c30000aabb01', action: 'signal'));
      expect(find.byKey(const ValueKey('locate-tag-line')), findsOneWidget, reason: 'the LED / buzzer panel is open');
      expect(find.byKey(const ValueKey('locate-mode')), findsOneWidget);
      expect(find.textContaining('Tag c30000aabb01'), findsOneWidget);
    });

    testWidgets('an unknown action is ignored (the asset is still located)', (tester) async {
      await open(tester, Routes.trackingMap(view: 'rtl', asset: 'AR-000123', action: 'dance'));
      expect(find.byKey(const ValueKey('locate-tag-line')), findsNothing);
      expect(find.byKey(const ValueKey('rtl-follow')), findsNothing);
      expect(outlineOf(tester, 'AR-000123'), rtlLocateColor);
    });

    testWidgets('action=live follows the asset over the /ws/locate subscribe loop; Stop ends it', (tester) async {
      final sent = <Map<String, dynamic>>[];
      var closed = false;
      final channel = _SubChannel(sent, () => closed = true);
      await open(tester, Routes.trackingMap(view: 'rtl', asset: 'AR-000123', tag: 'c30000aabb01', action: 'live'), [
        locateConnectorProvider.overrideWithValue((uri, bearer) => channel),
      ]);
      expect(find.byKey(const ValueKey('rtl-follow')), findsOneWidget);
      expect(sent.first, {'type': 'subscribe', 'tagid': 'c30000aabb01'});
      channel.reply({'type': 'subscribed', 'tagid': 'c30000aabb01', 'gatewayid': 'ac233fc0ffee', 'mqttConnected': true});
      await tester.pump();
      await tester.pump();
      expect(find.textContaining('gateway ac233fc0ffee'), findsOneWidget);
      await tester.pump(const Duration(seconds: 4));
      expect(sent.where((f) => f['type'] == 'subscribe').length, greaterThan(1), reason: 'the subscribe loop repeats every few seconds');
      await tester.tap(find.byKey(const ValueKey('rtl-follow-stop')));
      await tester.pump();
      expect(find.byKey(const ValueKey('rtl-follow')), findsNothing);
      expect(closed, isTrue);
    });
  });

  // ------------------------------------------------------------------ no location

  group('No location: the full plan, nothing dimmed, "No location yet for <name>: <reason>"', () {
    Future<void> expectNoLocation(WidgetTester tester, String id, String name, String why) async {
      await tester.ensureVisible(find.byTooltip('Zoom in'));
      await tester.pumpAndSettle();
      await tester.tap(find.byTooltip('Zoom in'));
      await tester.pumpAndSettle();
      await locate(tester, id);
      await pumpUntil(tester, find.byKey(const ValueKey('rtl-note')));
      expect(find.text('No location yet for $name: $why'), findsOneWidget);
      expect(pulse(), findsNothing);
      await tester.pumpAndSettle();
      expectFullPlan(tester);
      for (final other in ['AR-000123', 'AR-000124']) {
        if (asset(other).evaluate().isNotEmpty) expect(opacityOf(tester, other), 1, reason: 'nothing is dimmed');
      }
    }

    testWidgets('no tag linked (also shown in the Locate list, with "last seen")', (tester) async {
      await open(tester);
      await tester.tap(find.byKey(const ValueKey('rtl-locate')));
      await tester.pumpAndSettle();
      expect(tester.widget<Text>(find.byKey(const ValueKey('locate-sub-AR-000125'))).data, startsWith('No location · no tag linked'));
      expect(tester.widget<Text>(find.byKey(const ValueKey('locate-sub-AR-000123'))).data, isNot(startsWith('No location')));
      await tester.tap(find.byKey(const ValueKey('locate-target-AR-000125')));
      await pumpUntil(tester, find.byKey(const ValueKey('rtl-note')));
      expect(find.text('No location yet for Tool Cart 03: no tag linked'), findsOneWidget);
      expect(pulse(), findsNothing);
      await tester.pumpAndSettle();
    });

    testWidgets('tag not heard by any gateway yet', (tester) async {
      backend.on('GET', '/api/real-time-location/overview', (_) => FakeReply(200, _overview('AR-000123', (a) => a['location'] = null)));
      await open(tester);
      await expectNoLocation(tester, 'AR-000123', 'Cooling Pump 01', 'tag not heard by any gateway yet');
    });

    testWidgets('gateway not plotted in a zone on a floor plan (no zoneId)', (tester) async {
      backend.on(
        'GET',
        '/api/real-time-location/overview',
        (_) => FakeReply(200, _overview('AR-000123', (a) => a['location'] = {'gatewayId': 'AC233FC0DEAD', 'method': 'Estimated'})),
      );
      await open(tester);
      await expectNoLocation(tester, 'AR-000123', 'Cooling Pump 01', 'gateway not plotted in a zone on a floor plan');
    });

    testWidgets('its floor has no floor plan', (tester) async {
      backend.on('GET', '/api/real-time-location/overview', (_) => FakeReply(200, _overview('AR-000123', (a) => (a['location'] as Map)['floorPlanId'] = 'fp-404')));
      await open(tester);
      await expectNoLocation(tester, 'AR-000123', 'Cooling Pump 01', 'its floor has no floor plan');
    });

    testWidgets('located on this plan but not drawn on this floor: the list says the gateway is not plotted here', (tester) async {
      backend.on('GET', '/api/administration/maps/floor-plans/fp-001/zones', (_) => const FakeReply(200, <Object>[]));
      backend.on('GET', '/api/administration/maps/floor-plans/fp-001/plots', (_) => const FakeReply(200, <Object>[]));
      await open(tester);
      await tester.ensureVisible(find.byKey(const ValueKey('rtl-not-on-plan')));
      await tester.pumpAndSettle();
      await tester.tap(find.byKey(const ValueKey('rtl-not-on-plan')));
      await tester.pumpAndSettle();
      expect(find.textContaining('No location · gateway AC233FC0FFEE is not plotted on this floor plan'), findsOneWidget);
      await locate(tester, 'AR-000123');
      await pumpUntil(tester, find.byKey(const ValueKey('rtl-note')));
      expect(find.text('No location yet for Cooling Pump 01: gateway AC233FC0FFEE is not plotted on this floor plan'), findsOneWidget);
      expect(pulse(), findsNothing);
      await tester.pumpAndSettle();
    });

    testWidgets('a stale tag (location-stale): No location, "Last seen" from lastValidLocationAt, no marker', (tester) async {
      backend.on(
        'GET',
        '/api/real-time-location/overview',
        (_) => FakeReply(
          200,
          _overview('AR-000123', (a) {
            a['location'] = null;
            a['freshness'] = 'Offline';
            a['lastValidLocationAt'] = '2026-11-19T10:00:00Z';
          }),
        ),
      );
      await open(tester);
      expect(asset('AR-000123'), findsNothing, reason: 'no marker for a tag without a location');
      expect(find.byKey(const ValueKey('rtl-zone-AR-000123')), findsOneWidget);
      final text = tester.widget<Text>(find.byKey(const ValueKey('rtl-zone-AR-000123'))).data!;
      expect(text, contains('No location · tag offline'));
      expect(text, contains('Last seen'));
    });
  });
}

/// A /ws/locate connection the deep-link `live` follow opens.
class _SubChannel implements LocateChannel {
  _SubChannel(this.sent, this.onClose);

  final List<Map<String, dynamic>> sent;
  final void Function() onClose;
  final _in = StreamController<Object?>();

  @override
  Future<void> get ready => Future.value();

  @override
  Stream<Object?> get messages => _in.stream;

  @override
  void send(String text) => sent.add(Map<String, dynamic>.from(jsonDecode(text) as Map));

  void reply(Map<String, Object?> frame) => _in.add(jsonEncode(frame));

  @override
  Future<void> close() async {
    onClose();
    await _in.close();
  }
}
