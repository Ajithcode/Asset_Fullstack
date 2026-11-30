// ONE device status rule for gateways, repeaters and tags (docs/api/MOBILE-API-CHANGES.md section 4):
// Online = heard ≤ 2 min ago, Idle = ≤ 10 min, Offline = older or never heard. The tags/live socket's own
// `connection` field is Online until 10 min, so the phone computes the label from the row's `timestamp`
// against the SERVER's time. Zones are never computed on the phone — only this label is.

const deviceOnlineWithin = Duration(minutes: 2);
const deviceIdleWithin = Duration(minutes: 10);

/// Online | Idle | Offline for a device last heard at [lastSeen] when the server's clock reads [serverNow].
String deviceStatusOf(DateTime? lastSeen, DateTime serverNow) {
  if (lastSeen == null) return 'Offline';
  final age = serverNow.difference(lastSeen);
  if (age <= deviceOnlineWithin) return 'Online';
  if (age <= deviceIdleWithin) return 'Idle';
  return 'Offline';
}

/// The overview's asset `freshness` words for the same rule: Live | Stale | Offline | Unknown (never heard).
String freshnessOf(DateTime? lastSeen, DateTime serverNow) => lastSeen == null
    ? 'Unknown'
    : switch (deviceStatusOf(lastSeen, serverNow)) {
        'Online' => 'Live',
        'Idle' => 'Stale',
        _ => 'Offline',
      };

/// The phone's idea of the server's time: `serverTime − phoneTime` taken from the newest server timestamp we have
/// (the overview's `generatedAt`, else an HTTP `Date` header). A phone clock that is minutes off then does not make
// every tag look Idle or Offline.
class ServerClock {
  ServerClock([this.offset = Duration.zero]);

  Duration offset;

  /// Where the newest observation came from: [rankDate] < [rankOverview] < [rankFrame] (the live socket's `serverTime`,
  /// refreshed on every frame, is the most precise; the overview's `generatedAt` and a `Date` header are fallbacks for
  /// older servers / a closed socket).
  static const rankNone = 0, rankDate = 1, rankOverview = 2, rankFrame = 3;
  int _rank = rankNone;
  DateTime? _at;

  /// A better source stays in charge for this long after its last observation, then a lower one may take over again.
  static const stickFor = Duration(seconds: 90);

  /// True once a server time has been seen.
  bool get observed => _rank != rankNone;

  /// [serverTime] was read at phone time [localNow]: `skew = serverTime − phoneNow`. Accepted from the same or a better
  /// source, or from any source once the better one has been quiet for [stickFor].
  void observe(DateTime? serverTime, DateTime localNow, {int rank = rankOverview}) {
    if (serverTime == null) return;
    final quiet = _at == null || localNow.toUtc().difference(_at!).abs() > stickFor;
    if (rank < _rank && !quiet) return;
    _rank = rank;
    _at = localNow.toUtc();
    offset = serverTime.toUtc().difference(localNow.toUtc());
  }

  /// The server's "now" at phone time [localNow].
  DateTime now(DateTime localNow) => localNow.toUtc().add(offset);

  /// Back to "no server time seen" (tests / server switch).
  void reset() {
    offset = Duration.zero;
    _rank = rankNone;
    _at = null;
  }
}

/// Parses an HTTP `Date` header (RFC 1123, e.g. `Mon, 30 Nov 2026 10:15:00 GMT`); null when it is not one.
DateTime? parseHttpDate(String? header) {
  if (header == null || header.trim().isEmpty) return null;
  try {
    return DateTime.parse(
      () {
        final m = RegExp(r'^\w{3}, (\d{1,2}) (\w{3}) (\d{4}) (\d{2}):(\d{2}):(\d{2}) GMT$').firstMatch(header.trim());
        if (m == null) return header.trim();
        const months = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
        final mon = months.indexOf(m[2]!) + 1;
        if (mon == 0) return header.trim();
        String two(String v) => v.padLeft(2, '0');
        return '${m[3]}-${two('$mon')}-${two(m[1]!)}T${m[4]}:${m[5]}:${m[6]}Z';
      }(),
    ).toUtc();
  } catch (_) {
    return null;
  }
}

/// A response `Date` header as the lowest-ranked estimate of the server clock (1 s resolution).
void observeHttpDate(String? header, DateTime localNow) {
  final t = parseHttpDate(header);
  if (t != null) rtlServerClock.observe(t, localNow, rank: ServerClock.rankDate);
}

/// The app's one server clock: the Real-Time Location poller feeds it from every live frame's `serverTime` (best), else
/// each overview's `generatedAt`, else a `Date` header; "ago" texts and the 2 / 10 min status read it.
final rtlServerClock = ServerClock();
