import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'package:asset360_mobile/data/api/api_client.dart';
import 'package:asset360_mobile/data/api/api_config.dart' show showServerSwitcher, trackingBaseUrl;
import 'package:asset360_mobile/data/api/dashboard/network_status_live.dart' show LiveSocketConnector, ioLiveSocket;
import 'package:asset360_mobile/data/api/master_data/master_data_repository.dart';
import 'package:asset360_mobile/data/api/tracking/rtl_api.dart';
import 'package:asset360_mobile/data/repositories/auth_repository.dart';
import 'package:asset360_mobile/data/repositories/tracking_live_repository.dart';
import 'package:asset360_mobile/data/tracking/device_status.dart';
import 'package:asset360_mobile/data/tracking/locate_session.dart';
import 'package:asset360_mobile/data/tracking/rtl_logic.dart';

export 'package:asset360_mobile/data/api/tracking/rtl_api.dart';
export 'package:asset360_mobile/data/api/admin/map_models.dart';
export 'package:asset360_mobile/data/tracking/device_status.dart';
export 'package:asset360_mobile/data/tracking/rtl_logic.dart';

/// Real-Time Location data (Tracking & IoT → Live Map / Geofencing in API mode):
/// - tags/live WebSocket (every snapshot REPLACES the tag state) + GET /overview while the screen is visible
///   ([LivePoller] through `LivePollingScope`), for the selected site + shown floor plan: every 60 s while the socket
///   is open (plus once ~2.5 s after a zone change / an unknown asset), every 10 s while it is closed ("Polling");
/// - events / trail / locate history on demand (autoDispose families);
/// - floors from Master Data, plans / zones / device plots from Administration.

final rtlApiProvider = Provider<RtlApi>((ref) => RtlApi(ref.watch(trackingClientProvider)));

/// The zones list (GET /api/real-time-location/zones): zoneId → current name. Loaded when first watched, refreshed every
/// [refreshEvery] while something watches it, and (via [ensure]) when an unknown zoneId appears. A failed read keeps the
/// last list (names then fall back to the message's `zoneName`, then the id). Never stored beyond the session.
class ZoneDirectoryNotifier extends Notifier<ZoneDirectory> {
  /// ~60 s (61, so it never shares a timer slot with the 60 s overview reconcile).
  static const refreshEvery = Duration(seconds: 61);

  /// An unknown zoneId re-reads the list at most this often.
  static const unknownRetry = Duration(seconds: 10);

  Timer? _timer;
  bool _busy = false;
  DateTime? _lastTry;

  @override
  ZoneDirectory build() {
    ref.onDispose(() => _timer?.cancel());
    scheduleMicrotask(() {
      if (ref.mounted) unawaited(refresh());
    });
    return const ZoneDirectory();
  }

  Future<void> refresh() async {
    if (_busy) return;
    _busy = true;
    _lastTry = DateTime.now();
    try {
      final zones = await ref.read(rtlApiProvider).getZones();
      if (ref.mounted) state = ZoneDirectory.of(zones, DateTime.now());
    } catch (_) {
      // Keep the last list: names fall back to the message's own `zoneName`, then the id.
    } finally {
      _busy = false;
      if (ref.mounted) {
        _timer?.cancel();
        _timer = TrkLiveNotifier.startTimer(refreshEvery, () => unawaited(refresh()));
      }
    }
  }

  /// Reads the list again soon when one of [ids] is not in it.
  void ensure(Iterable<String?> ids) {
    if (_busy || ids.every(state.knows)) return;
    final last = _lastTry;
    if (last == null || DateTime.now().difference(last) >= unknownRetry) unawaited(refresh());
  }
}

final zoneDirectoryProvider = NotifierProvider.autoDispose<ZoneDirectoryNotifier, ZoneDirectory>(ZoneDirectoryNotifier.new);

class RtlState {
  const RtlState({
    this.overview,
    this.error,
    this.fetchedAt,
    this.polling = false,
    this.socketUp = false,
    this.lastFrameAt,
    this.siteId,
    this.floorPlanId,
  });

  /// The last GET /overview with the live tag rows laid over it (`overlayTags`); null until the first answer.
  final RtlOverview? overview;
  final Object? error;
  final DateTime? fetchedAt;

  /// A visible screen is attached (the socket / polls run).
  final bool polling;

  /// The tags/live socket is connected.
  final bool socketUp;

  /// When the last frame (snapshot or update) of the tags socket arrived (header "Live · N s ago").
  final DateTime? lastFrameAt;

  /// The scope sent with every poll and the socket.
  final String? siteId, floorPlanId;

  /// Header badge "Live": attached and the socket is connected. Otherwise "Polling" (the /tags fallback)
  /// while attached, "Paused" when not.
  bool get live => polling && socketUp;

  RtlState copyWith({
    RtlOverview? overview,
    Object? error,
    bool clearError = false,
    DateTime? fetchedAt,
    bool? polling,
    bool? socketUp,
    DateTime? lastFrameAt,
    String? siteId,
    String? floorPlanId,
    bool scope = false,
  }) => RtlState(
    overview: overview ?? this.overview,
    error: clearError ? null : (error ?? this.error),
    fetchedAt: fetchedAt ?? this.fetchedAt,
    polling: polling ?? this.polling,
    socketUp: socketUp ?? this.socketUp,
    lastFrameAt: lastFrameAt ?? this.lastFrameAt,
    siteId: scope ? siteId : this.siteId,
    floorPlanId: scope ? floorPlanId : this.floorPlanId,
  );
}

/// What the Diagnostics screen shows about the tags/live socket ("Live map socket"). Never holds a token.
class RtlSocketDiag {
  const RtlSocketDiag({
    this.url,
    this.lastSnapshotAt,
    this.lastUpdateAt,
    this.frames = 0,
    this.failures = 0,
    this.closeCode,
    this.closeReason,
    this.lastError,
  });

  /// The socket URL without `access_token`.
  final String? url;
  final DateTime? lastSnapshotAt, lastUpdateAt;
  final int frames;

  /// Failed / dropped attempts since the last good connection.
  final int failures;
  final int? closeCode;
  final String? closeReason, lastError;

  RtlSocketDiag copyWith({
    String? url,
    DateTime? lastSnapshotAt,
    DateTime? lastUpdateAt,
    int? frames,
    int? failures,
    int? closeCode,
    String? closeReason,
    bool closed = false,
    String? lastError,
  }) => RtlSocketDiag(
    url: url ?? this.url,
    lastSnapshotAt: lastSnapshotAt ?? this.lastSnapshotAt,
    lastUpdateAt: lastUpdateAt ?? this.lastUpdateAt,
    frames: frames ?? this.frames,
    failures: failures ?? this.failures,
    closeCode: closed ? closeCode : this.closeCode,
    closeReason: closed ? closeReason : this.closeReason,
    lastError: lastError ?? this.lastError,
  );

  /// Live | Reconnecting (down, retrying after a drop) | Polling (down, first connect / fallback) | Paused (screen not on).
  String stateOf(RtlState s) => !s.polling
      ? 'Paused'
      : s.socketUp
      ? 'Live'
      : failures > 0
      ? 'Reconnecting'
      : 'Polling';

  /// Plain text for Copy report.
  String report(RtlState s, DateTime now) {
    String at(DateTime? t) => t == null ? 'never' : '${t.toIso8601String()} (${rtlAgo(t, now)})';
    return [
      'Live map socket',
      '  state: ${stateOf(s)}',
      '  url: ${url ?? '-'}',
      '  last snapshot: ${at(lastSnapshotAt)}',
      '  last update: ${at(lastUpdateAt)}',
      '  frames received: $frames',
      '  failed attempts: $failures',
      '  last close: ${closeCode == null && closeReason == null ? '-' : 'code ${closeCode ?? '-'}, reason ${closeReason?.isEmpty ?? true ? '-' : closeReason}'}',
      '  last error: ${lastError ?? '-'}',
    ].join('\n');
  }
}

class RtlSocketDiagNotifier extends Notifier<RtlSocketDiag> {
  @override
  RtlSocketDiag build() => const RtlSocketDiag();

  void change(RtlSocketDiag Function(RtlSocketDiag d) f) {
    if (ref.mounted) state = f(state);
  }
}

final rtlSocketDiagProvider = NotifierProvider<RtlSocketDiagNotifier, RtlSocketDiag>(RtlSocketDiagNotifier.new);

/// While at least one visible screen is attached (stops when hidden / backgrounded; the socket closes with 1000):
/// - the tags/live WebSocket (`TagsLiveSocket`, reconnect 2, 4, 8, 16, then 30 s with a fresh token) lays the newest
///   tag rows over the overview (location, freshness from `timestamp` + server time, rssi, battery, Moving /
///   Stationary, counters). Every snapshot REPLACES the tag state; there is no `/tags` polling;
/// - GET /overview every [interval] (60 s) while the socket is open (alerts, confidence, expected location,
///   gateways, the asset list) and once [reconcileDelay] after a zone change or a `changed` row of an asset the app
///   does not know (debounced: at most once per [reconcileDelay]);
/// - socket closed: GET /overview every [pollInterval] (10 s), the header says "Polling", and the socket's rows are
///   dropped (the overview is the truth until the next snapshot).
class RtlNotifier extends Notifier<RtlState> implements LivePoller {
  static const interval = Duration(seconds: 60);
  static const pollInterval = Duration(seconds: 10);
  static const reconcileDelay = Duration(milliseconds: 2500);

  /// While the screen is open the Online / Idle / Offline labels are re-derived from `timestamp` this often (a quiet tag is
  /// not re-sent by the server).
  static const ageInterval = Duration(seconds: 15);

  /// Tests replace the socket connector.
  static LiveSocketConnector? debugConnector;

  final _owners = <Object>{};
  final _tags = TagLiveList();
  final _movedAt = <String, DateTime>{};
  RtlOverview? _base;
  Timer? _timer, _reconcileTimer, _moveTimer, _ageTimer;
  ProviderSubscription<ZoneDirectory>? _zonesSub;
  TagsLiveSocket? _socket;
  bool _busy = false;
  bool _again = false;

  @visibleForTesting
  int rounds = 0;

  @visibleForTesting
  TagsLiveSocket? get socket => _socket;

  /// Tests pin "now".
  @visibleForTesting
  static DateTime Function()? debugNow;

  /// The SERVER's time: the phone clock corrected by the offset of the newest overview ([rtlServerClock]).
  DateTime _now() => rtlServerClock.now((debugNow ?? DateTime.now)());

  @override
  RtlState build() {
    ref.onDispose(() {
      _timer?.cancel();
      _reconcileTimer?.cancel();
      _moveTimer?.cancel();
      _ageTimer?.cancel();
      _zonesSub?.close();
      unawaited(_socket?.stop());
    });
    return const RtlState();
  }

  @visibleForTesting
  int get listeners => _owners.length;

  @override
  void attach(Object owner) {
    _owners.add(owner);
    _sync();
  }

  @override
  void detach(Object owner) {
    _owners.remove(owner);
    _sync();
  }

  void _sync() {
    if (!ref.mounted) return;
    final want = _owners.isNotEmpty;
    if (want == state.polling) return;
    state = state.copyWith(polling: want);
    if (want) {
      unawaited(_run());
      _startSocket();
      // Zone names: the zones list is kept fresh while the screen is open; a new list re-publishes the names.
      _zonesSub = ref.listen(zoneDirectoryProvider, (_, _) => _publish());
      _scheduleAge();
    } else {
      _zonesSub?.close();
      _zonesSub = null;
      _ageTimer?.cancel();
      _ageTimer = null;
      _timer?.cancel();
      _timer = null;
      _reconcileTimer?.cancel();
      _reconcileTimer = null;
      _moveTimer?.cancel();
      _moveTimer = null;
      // Closes the socket with code 1000; the next attach connects again and its snapshot replaces everything.
      unawaited(_socket?.stop());
      _socket = null;
      // Rows older than the pause must not look like moves when the screen comes back.
      _tags.clear();
      _movedAt.clear();
      if (state.socketUp) state = state.copyWith(socketUp: false);
    }
  }

  /// The site picker / the floor shown changed: poll that scope now and reconnect the socket with it.
  void setScope({String? siteId, String? floorPlanId}) {
    if (siteId == state.siteId && floorPlanId == state.floorPlanId) return;
    state = state.copyWith(siteId: siteId, floorPlanId: floorPlanId, scope: true);
    if (!state.polling) return;
    _tags.clear();
    _movedAt.clear();
    unawaited(_socket?.stop());
    _startSocket();
    unawaited(_run());
  }

  /// Pull-to-refresh / Retry.
  Future<void> refresh() => _run();

  // ------------------------------------------------------------------ overview (60 s / 10 s)

  Future<void> _run() async {
    if (_busy) {
      _again = true;
      return;
    }
    _busy = true;
    rounds++;
    final scope = (state.siteId, state.floorPlanId);
    try {
      final o = await ref.read(rtlApiProvider).getOverview(siteId: scope.$1, floorPlanId: scope.$2);
      if (!ref.mounted) return;
      if (scope == (state.siteId, state.floorPlanId)) {
        _base = o;
        // The server's clock: every overview says what time it is there.
        rtlServerClock.observe(o.generatedAt, (debugNow ?? DateTime.now)());
        state = state.copyWith(error: null, clearError: true);
        _publish();
      }
    } catch (e) {
      if (!ref.mounted) return;
      state = state.copyWith(error: e);
    } finally {
      _busy = false;
      if (ref.mounted) {
        if (_again) {
          _again = false;
          unawaited(_run());
        } else {
          _schedule();
        }
      }
    }
  }

  void _schedule() {
    _timer?.cancel();
    if (!state.polling) return;
    // Socket open: reconcile every 60 s. Socket closed: poll the overview every 10 s ("Polling").
    _timer = TrkLiveNotifier.startTimer(state.socketUp ? interval : pollInterval, () => unawaited(_run()));
  }

  void _scheduleAge() {
    _ageTimer?.cancel();
    if (!state.polling) return;
    _ageTimer = TrkLiveNotifier.startTimer(ageInterval, () {
      _publish();
      _scheduleAge();
    });
  }

  /// One overview read ~2.5 s from now (a zone changed / a row of an unknown asset arrived); further triggers while
  /// it is pending are folded into it, so it runs at most once per [reconcileDelay].
  void _reconcileSoon() {
    if (_reconcileTimer != null || !state.polling) return;
    _reconcileTimer = TrkLiveNotifier.startTimer(reconcileDelay, () {
      _reconcileTimer = null;
      if (ref.mounted && state.polling) unawaited(_run());
    });
  }

  /// A `changed` row whose asset (or tag) the overview does not have yet (e.g. a new asset).
  bool _hasUnknownAsset(Iterable<TagLocation> rows) {
    final base = _base;
    if (base == null) return false;
    final known = {for (final a in base.assets) ...[a.assetId.toLowerCase(), for (final t in a.tags) tagKey(t)]};
    return rows.any((t) {
      final id = t.assetId?.trim().toLowerCase();
      return id != null && id.isNotEmpty && !known.contains(id) && !known.contains(t.key);
    });
  }

  // ------------------------------------------------------------------ tags (socket; no /tags polling)

  void _startSocket() {
    final auth = ref.read(authProvider.notifier);
    final scope = (state.siteId, state.floorPlanId);
    late final TagsLiveSocket socket;
    socket = TagsLiveSocket(
      uri: tagsLiveUri(trackingBaseUrl, siteId: scope.$1, floorPlanId: scope.$2),
      token: auth.validAccessToken,
      connect: (uri, token) => (debugConnector ?? ioLiveSocket)(uri, token),
      schedule: TrkLiveNotifier.startTimer,
      onMessage: (m) {
        if (!ref.mounted || !identical(_socket, socket)) return;
        final moved = switch (m) {
          TagSnapshot(:final tags) => _tags.replace(tags),
          TagUpdate() => _tags.apply(m),
        };
        // The frame's `serverTime` is the server's clock (skew refreshed on every frame); the overview's `generatedAt` /
        // a `Date` header stay the fallback for an older server.
        rtlServerClock.observe(
          switch (m) {
            TagSnapshot(:final serverTime) => serverTime,
            TagUpdate(:final serverTime) => serverTime,
          },
          (debugNow ?? DateTime.now)(),
          rank: ServerClock.rankFrame,
        );
        final at = _now();
        state = state.copyWith(lastFrameAt: at);
        ref
            .read(rtlSocketDiagProvider.notifier)
            .change(
              (d) => d.copyWith(
                frames: d.frames + 1,
                failures: 0,
                lastSnapshotAt: m is TagSnapshot ? at : null,
                lastUpdateAt: m is TagUpdate ? at : null,
              ),
            );
        _noteMoves(moved);
        _publish();
        // A zone changed / an unknown asset showed up: re-read the overview soon (debounced).
        if (m is TagUpdate && (moved.isNotEmpty || _hasUnknownAsset(_tags.lastChanged))) _reconcileSoon();
      },
      onClosed: (code, reason) {
        if (!identical(_socket, socket)) return;
        ref
            .read(rtlSocketDiagProvider.notifier)
            .change((d) => d.copyWith(failures: d.failures + 1, closed: true, closeCode: code, closeReason: reason));
      },
      onError: (message) {
        if (!identical(_socket, socket)) return;
        ref.read(rtlSocketDiagProvider.notifier).change((d) => d.copyWith(lastError: message));
      },
      onConnection: (up) {
        if (!ref.mounted || !identical(_socket, socket)) return;
        state = state.copyWith(socketUp: up);
        if (!up) {
          // Polling now: the overview is the truth until the next snapshot (no stale socket rows on top of it).
          _tags.clear();
          _movedAt.clear();
          _publish();
          _reconcileTimer?.cancel();
          _reconcileTimer = null;
        }
        // 60 s while open, 10 s while closed; read the overview right away when the socket drops.
        if (state.polling) {
          if (up) {
            _schedule();
          } else {
            unawaited(_run());
          }
        }
      },
    );
    ref
        .read(rtlSocketDiagProvider.notifier)
        .change((d) => d.copyWith(url: withoutAccessToken(socket.uri).toString(), failures: 0));
    _socket = socket..start();
  }

  // ------------------------------------------------------------------ overlay

  void _noteMoves(Set<String> moved) {
    final now = _now();
    for (final k in moved) {
      _movedAt[k] = now;
    }
  }

  /// The overview with the tag rows laid over it; re-run when the oldest "moving" mark expires.
  void _publish() {
    final base = _base;
    if (base == null || !ref.mounted) return;
    final now = _now();
    _movedAt.removeWhere((_, t) => now.difference(t) > movingWithin);
    var o = overlayTags(base, _tags, _movedAt, now);
    if (state.polling) {
      // Every zoneId (live, overview) is shown under its CURRENT name from the zones list; an unknown id re-reads the list.
      final dir = ref.read(zoneDirectoryProvider);
      o = applyZoneNames(o, dir);
      ref.read(zoneDirectoryProvider.notifier).ensure([for (final a in o.assets) a.location?.zoneId]);
    }
    state = state.copyWith(overview: o, fetchedAt: now);
    _moveTimer?.cancel();
    _moveTimer = null;
    if (_movedAt.isNotEmpty && state.polling) {
      final oldest = _movedAt.values.reduce((a, b) => a.isBefore(b) ? a : b);
      final wait = movingWithin - now.difference(oldest) + const Duration(seconds: 1);
      _moveTimer = TrkLiveNotifier.startTimer(wait, _publish);
    }
  }
}

final rtlProvider = NotifierProvider<RtlNotifier, RtlState>(RtlNotifier.new);

/// One asset of the overview by registration id: the polled overview when it has it, else one
/// fetch of the whole overview (asset detail / More Actions "Locate", View on Map).
/// No automatic retry: a failed lookup means "no tag known" (the Locate tile / View on Map must not
/// wait on Riverpod's retry backoff).
final rtlAssetProvider = FutureProvider.autoDispose.family<RtlAsset?, String>((ref, assetId) async {
  final polled = ref.read(rtlProvider).overview?.asset(assetId);
  if (polled != null) return polled;
  return (await ref.watch(rtlApiProvider).getOverview()).asset(assetId);
}, retry: (_, _) => null);

/// The overview asset a deep link means (doc 7.3): found by `asset` (registration id), else by `tag` (a tag of the
/// asset, case-insensitive; `:` / `-` ignored). Null = not found.
RtlAsset? rtlFindAsset(RtlOverview o, {String? assetId, String? tag}) {
  final byId = o.asset(assetId);
  if (byId != null) return byId;
  final k = tag == null || tag.trim().isEmpty ? null : tagKey(tag);
  if (k == null) return null;
  return o.assets.where((a) => a.tags.any((t) => tagKey(t) == k) || (a.tracker != null && tagKey(a.tracker!) == k)).firstOrNull;
}

/// The deep-link target: the polled overview when it has it, else one fetch of the overview.
final rtlDeepLinkAssetProvider = FutureProvider.autoDispose.family<RtlAsset?, ({String? asset, String? tag})>((ref, q) async {
  final polled = ref.read(rtlProvider).overview;
  final p = polled == null ? null : rtlFindAsset(polled, assetId: q.asset, tag: q.tag);
  if (p != null) return p;
  return rtlFindAsset(await ref.watch(rtlApiProvider).getOverview(), assetId: q.asset, tag: q.tag);
}, retry: (_, _) => null);

/// Every asset in view on every floor of [siteId] (null = all sites): the Locate Asset list and
/// "switch to the asset's floor" need assets beyond the floor shown.
final rtlAllAssetsProvider = FutureProvider.autoDispose.family<List<RtlAsset>, String?>(
  (ref, siteId) async => (await ref.watch(rtlApiProvider).getOverview(siteId: siteId)).assets,
);

// ------------------------------------------------------------------ events / trail

typedef RtlEventsQuery = ({String range, String? eventType, String? siteId, String? assetId, int page, int pageSize});

final rtlEventsProvider = FutureProvider.autoDispose.family<RtlEventPage, RtlEventsQuery>(
  (ref, q) => ref
      .watch(rtlApiProvider)
      .getEvents(
        range: q.range,
        eventType: q.eventType,
        siteId: q.siteId,
        assetId: q.assetId,
        page: q.page,
        pageSize: q.pageSize,
      ),
);

typedef RtlTrailQuery = ({String assetId, String range});

/// 404 = "This asset has no tracked tag" (an `ApiException` with kind notFound).
final rtlTrailProvider = FutureProvider.autoDispose.family<RtlTrail, RtlTrailQuery>(
  (ref, q) => ref.watch(rtlApiProvider).getTrail(q.assetId, range: q.range),
);

final locateHistoryProvider = FutureProvider.autoDispose.family<List<LocateCommandRecord>, String>(
  (ref, tagId) => ref.watch(rtlApiProvider).getTagCommands(tagId),
);

// ------------------------------------------------------------------ floors / plans

/// "Site › Building › Floor" options from Master Data.
final rtlFloorOptionsProvider = FutureProvider.autoDispose<List<RtlFloorOption>>((ref) async {
  final r = await Future.wait<Object>([
    ref.watch(mdSitesProvider.future),
    ref.watch(mdBuildingsProvider.future),
    ref.watch(mdFloorsProvider.future),
  ]);
  return rtlFloorOptions(r[0] as List<MdSite>, r[1] as List<MdSpace>, r[2] as List<MdSpace>);
});

/// Every Administration floor plan (all statuses: [chooseFloorPlan] applies the rule).
final rtlFloorPlansProvider = FutureProvider.autoDispose<List<MapFloorPlan>>(
  (ref) => ref.watch(adminMapsApiProvider).getFloorPlans(),
);

/// What the map shows for one Master Data floor (Draft plans only in developer builds).
final rtlFloorChoiceProvider = FutureProvider.autoDispose.family<RtlFloorPlanChoice, String>((ref, floorId) async {
  final floors = await ref.watch(rtlFloorOptionsProvider.future);
  final floor = floors.where((f) => f.floorId == floorId).firstOrNull;
  if (floor == null) return const RtlNoPlan();
  final plans = await ref.watch(rtlFloorPlansProvider.future);
  return chooseFloorPlan(plans, floor.floor, dev: showServerSwitcher);
});

/// Gateway (device) plots of a plan: where assets are drawn.
final rtlDevicePlotsProvider = FutureProvider.autoDispose.family<List<MapPlot>, String>(
  (ref, planId) async => [
    for (final p in await ref.watch(adminMapsApiProvider).getPlots(planId, kind: 'device'))
      if (p.isDevice) p,
  ],
);

/// Zones of a plan (read-only).
final rtlZonesProvider = FutureProvider.autoDispose.family<List<MapZone>, String>(
  (ref, planId) => ref.watch(adminMapsApiProvider).getZones(planId),
);

// ------------------------------------------------------------------ locate

/// Opens a [LocateSession] for the Locate panel (tests override [locateConnectorProvider]).
final locateConnectorProvider = Provider<LocateConnector>((_) => ioLocateChannel);

LocateSession newLocateSession(Ref ref) {
  final auth = ref.read(authProvider.notifier);
  return LocateSession(
    uri: locateSocketUri(trackingBaseUrl),
    token: auth.validAccessToken,
    refreshToken: auth.refreshAccessToken,
    connect: ref.read(locateConnectorProvider),
    schedule: TrkLiveNotifier.startTimer,
  );
}

/// The panel asks for a session through this provider (a factory, so the widget owns it).
final locateSessionFactoryProvider = Provider<LocateSession Function()>((ref) => () => newLocateSession(ref));

/// Everything pull-to-refresh reloads.
void refreshRtl(WidgetRef ref) {
  unawaited(ref.read(rtlProvider.notifier).refresh());
  ref
    ..invalidate(rtlEventsProvider)
    ..invalidate(rtlTrailProvider)
    ..invalidate(rtlFloorPlansProvider)
    ..invalidate(rtlDevicePlotsProvider)
    ..invalidate(rtlZonesProvider);
}
