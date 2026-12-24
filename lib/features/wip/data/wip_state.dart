import 'dart:async';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:shared_preferences/shared_preferences.dart';

import 'package:asset360_mobile/core/demo_clock.dart';
import 'package:asset360_mobile/data/api/api_config.dart' show wipApiMode;
import 'package:asset360_mobile/data/api/api_exception.dart';
import 'package:asset360_mobile/data/repositories/session_repository.dart';
import 'package:asset360_mobile/features/wip/data/api_wip_repository.dart';
import 'package:asset360_mobile/features/wip/data/wip_repository.dart';
import 'package:asset360_mobile/features/wip/models/wip_models.dart';

/// Signed-in user's name, "Operator" when empty.
final wipOperatorProvider = Provider<String>((ref) {
  final n = ref.watch(currentUserProvider).name.trim();
  return n.isEmpty ? 'Operator' : n;
});

final wipProvider = NotifierProvider<WipNotifier, WipData>(WipNotifier.new);

/// One job. In API mode a job that came from a list has no tasks / checks yet: reading it loads its detail once.
final wipJobProvider = Provider.family<WipJob?, String>((ref, id) {
  final job = ref.watch(wipProvider).job(id);
  if (job != null && !job.detailLoaded) Future.microtask(() => ref.read(wipProvider.notifier).loadDetail(id));
  return job;
});

/// State machine of the module. Demo mode: every action changes in-memory data only (nothing is sent anywhere).
/// API mode (`WIP_DATA_MODE=api`): the same actions change the screen at once and are sent to the WIP service;
/// the job is then read again so the server's answer wins, and a refused action shows its message once.
class WipNotifier extends Notifier<WipData> {
  static const stationKey = 'wip.station';

  @override
  WipData build() {
    final repo = ref.read(wipRepositoryProvider);
    if (repo is ApiWipRepository) Future.microtask(refresh);
    return repo.load();
  }

  WipRepository get _repo => ref.read(wipRepositoryProvider);

  ApiWipRepository? get _api => _repo is ApiWipRepository ? _repo as ApiWipRepository : null;

  final _detailBusy = <String>{};
  final _detailAgain = <String>{};

  WipJob? jobForCode(String code) => _repo.jobForCode(state, code);
  WipJob? search(String query) => _repo.search(state, query);

  /// A scanned / typed code → job. Looks at the loaded jobs first; in API mode then asks the service
  /// (GET /api/wip-items/resolve) and adds the job when it was not in the lists yet.
  Future<WipJob?> resolve(String code, {bool fuzzy = false}) async {
    final local = fuzzy ? search(code) : jobForCode(code);
    final api = _api;
    if (local != null || api == null || code.trim().isEmpty) return local;
    try {
      final hit = await api.resolveItem(code);
      if (hit == null || !ref.mounted) return null;
      final known = state.jobs.where((j) => j.serverId == hit.jobOrderId || j.id == hit.jobOrderNo);
      if (known.isNotEmpty) return known.first;
      if (hit.jobOrderId == null) return null;
      final row = WipJob(
        id: hit.jobOrderNo ?? hit.jobOrderId!,
        serverId: hit.jobOrderId,
        assetName: hit.jobOrderNo ?? 'Job',
        assetCode: hit.jobOrderNo ?? '',
        tag: code.trim(),
        operation: '',
        status: WipJobStatus.ready,
        zone: '',
        stages: const [],
        tasks: const [],
        checks: const [],
        subAssets: const [],
        detailLoaded: false,
      );
      state = state.copyWith(jobs: [...state.jobs, row]);
      return row;
    } on ApiException catch (e) {
      _fail(e);
      return null;
    }
  }

  // ---- API mode: load / refresh -------------------------------------------------------------------------

  /// Stations + the chosen station's jobs + the job-orders list + the alert feed. A 404 / 403 anywhere = "WIP service
  /// not available" (never demo data); any other error = a retryable error state.
  Future<void> refresh() async {
    final api = _api;
    if (api == null) return;
    if (state.jobs.isEmpty) state = state.copyWith(status: WipLoadStatus.loading);
    try {
      final stations = await api.stations();
      var code = state.stationCode ?? (await SharedPreferences.getInstance()).getString(stationKey);
      if (code != null && !stations.any((s) => s.code == code)) code = null;
      final fresh = [if (code != null) ...await api.stationJobs(code), ...await api.jobOrders()];
      List<WipFeedAlert>? feed;
      try {
        feed = await api.alertFeed();
      } on ApiException catch (e) {
        if (isServiceUnavailable(e)) rethrow;
      }
      WipOptions? options;
      try {
        options = await api.options();
      } on ApiException {
        // Older server / no route: the app's own drop-down lists stay.
      }
      if (!ref.mounted) return;
      final seen = <String>{};
      final jobs = <WipJob>[];
      for (final j in fresh) {
        if (!seen.add(j.id)) continue;
        final old = state.job(j.id);
        // A job whose detail was loaded keeps it (the list row has no tasks); its badge follows the list.
        jobs.add(old != null && old.detailLoaded ? old.copyWith(status: j.status) : j);
      }
      state = state.copyWith(
        status: WipLoadStatus.ready,
        message: null,
        jobs: jobs,
        stations: stations,
        stationCode: code,
        feed: feed,
        options: options,
        lastSynced: DateTime.now(),
      );
    } catch (e) {
      _fail(e, whole: true);
    }
  }

  /// Station picker on My Workplace: remembered on the device, then the lists are read again.
  Future<void> selectStation(String code) async {
    state = state.copyWith(stationCode: code);
    unawaited(SharedPreferences.getInstance().then((p) => p.setString(stationKey, code)));
    await refresh();
  }

  /// Reads one job's tasks / checks / activity (GET /api/operator-console/jobs/{id} …).
  Future<void> loadDetail(String id, {bool force = false}) async {
    final api = _api;
    final job = state.job(id);
    if (api == null || job == null || job.serverId == null) return;
    if (job.detailLoaded && !force) return;
    if (!_detailBusy.add(id)) {
      // A read is in flight and may predate this change: read once more when it ends.
      if (force) _detailAgain.add(id);
      return;
    }
    try {
      final full = await api.jobDetail(job, stationCode: state.stationCode);
      if (!ref.mounted) return;
      _update(
        id,
        (cur) => full.copyWith(
          issueIds: cur.issueIds,
          progressNote: cur.progressNote,
          // Parts installed on this phone stay installed when the server list is read again.
          subAssets: [
            for (final p in full.subAssets)
              cur.subAssets.where((c) => c.code == p.code && c.installed && !p.installed).firstOrNull ?? p,
          ],
        ),
      );
    } catch (e) {
      _fail(e, whole: e is ApiException && isServiceUnavailable(e));
      if (ref.mounted) _update(id, (cur) => cur.copyWith(detailLoaded: true));
    } finally {
      _detailBusy.remove(id);
      if (_detailAgain.remove(id) && ref.mounted) unawaited(loadDetail(id, force: true));
    }
  }

  /// Sends [call] for [jobId], then reads the job again. Failure: the refused message is shown once and the job
  /// is read again too, which undoes the optimistic change.
  void _send(String jobId, Future<void> Function(ApiWipRepository api, WipJob job) call) {
    final api = _api;
    final job = state.job(jobId);
    if (api == null || job == null || job.serverId == null) return;
    unawaited(() async {
      try {
        await call(api, job);
      } catch (e) {
        _fail(e);
      }
      if (ref.mounted) await loadDetail(jobId, force: true);
    }());
  }

  void _fail(Object error, {bool whole = false}) {
    if (!ref.mounted) return;
    final e = ApiException.from(error);
    if (isServiceUnavailable(e)) {
      state = state.copyWith(
        status: WipLoadStatus.unavailable,
        message: 'The WIP service is not available on this server yet.',
      );
    } else if (whole) {
      state = state.copyWith(status: WipLoadStatus.error, message: e.message);
    } else {
      state = state.copyWith(actionError: e.message);
    }
  }

  void clearActionError() => state = state.copyWith(clearActionError: true);

  void _update(String id, WipJob Function(WipJob) f) {
    state = state.copyWith(jobs: [for (final j in state.jobs) j.id == id ? f(j) : j]);
  }

  static List<ActivityEntry> _log(WipJob j, String text) => [...j.activity, ActivityEntry(DemoClock.now, text)];

  static List<WipStage> _syncStage(WipJob j, List<WipTask> tasks) {
    final i = j.currentStageIndex;
    return [
      for (var k = 0; k < j.stages.length; k++)
        k == i ? j.stages[k].copyWith(tasksDone: tasks.where((t) => t.done).length) : j.stages[k],
    ];
  }

  WipJob _completeTask(WipJob j, WipTaskKind kind, String text) {
    final t = j.taskOf(kind);
    if (t == null || t.done) return j;
    final tasks = [for (final x in j.tasks) x.id == t.id ? x.copyWith(done: true) : x];
    return j.copyWith(tasks: tasks, stages: _syncStage(j, tasks), activity: _log(j, text));
  }

  /// Demo: flips a readiness check between ready and not ready (not-required checks stay).
  void toggleCheck(String jobId, String key) {
    if (_api != null) {
      // API mode: the checks are the server's (permits, item at the station): "toggling" = check again.
      unawaited(loadDetail(jobId, force: true));
      return;
    }
    _toggleLocal(jobId, key);
  }

  void _toggleLocal(String jobId, String key) => _update(jobId, (j) {
    return j.copyWith(
      checks: [
        for (final c in j.checks)
          c.key == key && c.required ? c.copyWith(status: c.passes ? CheckStatus.notReady : CheckStatus.ok) : c,
      ],
      // The asset is in the right zone once that check is ok.
      zone: key == 'zone' ? (j.checks.firstWhere((c) => c.key == key).passes ? 'ZONE_1' : 'ZONE_3') : j.zone,
    );
  });

  /// Needs every required check; returns false otherwise.
  bool startStage(String jobId) {
    final j = state.job(jobId);
    if (j == null || !j.requiredChecksPass || j.tasks.isEmpty) return false;
    if (j.stageStarted) return true;
    final now = DemoClock.now;
    _update(jobId, (j) {
      final j2 = j.copyWith(
        status: WipJobStatus.inProgress,
        stageStarted: true,
        startedAt: j.startedAt ?? now,
        zoneVisits: j.zoneVisits.any((v) => v.zone == j.zone) ? null : [...j.zoneVisits, ZoneVisit(j.zone, now)],
      );
      return _completeTask(
        j2.copyWith(activity: _log(j2, 'Stage started: ${j.currentStage?.name}')),
        WipTaskKind.verify,
        'Carrier & tag verified',
      );
    });
    _send(jobId, (a, j) async {
      if (j.serverStageNo != null) await a.startStage(j.serverId!, j.serverStageNo!);
    });
    return true;
  }

  void resumeJob(String jobId) {
    state = state.copyWith(issues: [for (final i in state.issues) i.jobId == jobId && i.open ? i.closed() : i]);
    _update(jobId, (j) => j.copyWith(status: WipJobStatus.inProgress, activity: _log(j, 'Job resumed after hold')));
    _send(jobId, (a, j) => a.resume(j.serverId!));
  }

  void setToolOnline(String jobId, bool online) => _update(jobId, (j) => j.copyWith(toolOnline: online));

  /// Tool value typed by the operator for point [n]; null clears it.
  void recordPoint(String jobId, int n, double? value) => _update(
    jobId,
    (j) => j.copyWith(points: [for (final p in j.points) p.n == n ? MeasurePoint(n, value: value) : p]),
  );

  /// Completes the "execute" task once every point passed.
  bool completeExecute(String jobId) {
    final j = state.job(jobId);
    if (j == null || !j.allPointsPassed) return false;
    _update(jobId, (j) => _completeTask(j, WipTaskKind.execute, 'Tool results received (${j.toolId})'));
    _completeServerTask(jobId, WipTaskKind.execute);
    return true;
  }

  /// Installs [serial] of the expected part [code] as a sub asset of the job's asset.
  bool confirmInstall(String jobId, String code, String serial, int qty) {
    final j = state.job(jobId);
    if (j == null) return false;
    final now = DemoClock.now;
    final name = j.subAssets.firstWhere((s) => s.code == code).name;
    _update(
      jobId,
      (j) => _completeInstallIfDone(
        j.copyWith(
          subAssets: [for (final s in j.subAssets) s.code == code ? s.install(serial, qty, now) : s],
          activity: _log(j, 'Installed $name ($serial)'),
        ),
      ),
    );
    state = state.copyWith(usedSerials: {...state.usedSerials, serial.toUpperCase()});
    _send(jobId, (a, j) async {
      await a.consume(
        j.serverId!,
        itemCode: code,
        itemName: name,
        quantity: qty,
        serial: serial,
        stageNo: j.serverStageNo,
      );
      final after = state.job(jobId);
      final t = after?.taskOf(WipTaskKind.material);
      if (t != null && t.done) await a.completeTask(j.serverId!, t.id, remarks: 'All required sub assets installed');
    });
    return true;
  }

  /// API mode: completes the server task behind the local [kind] task.
  void _completeServerTask(String jobId, WipTaskKind kind, {String? result, String? remarks}) =>
      _send(jobId, (a, j) async {
        final t = j.taskOf(kind);
        if (t != null) await a.completeTask(j.serverId!, t.id, result: result, remarks: remarks);
      });

  WipJob _completeInstallIfDone(WipJob j) =>
      j.requiredPartsInstalled ? _completeTask(j, WipTaskKind.material, 'All required sub assets installed') : j;

  void submitQuality(
    String jobId, {
    required Map<String, bool> answers,
    required String notes,
    required List<String> photos,
    Map<String, String> measured = const {},
  }) {
    _update(jobId, (j) {
      final j2 = j.copyWith(qcAnswers: answers, qcNotes: notes, qcPhotos: photos, qcSubmitted: true);
      return _completeTask(j2, WipTaskKind.quality, 'Quality check submitted (${j.inspectionId})');
    });
    final passed = answers.values.every((v) => v);
    final api = _api;
    final job = state.job(jobId);
    if (api != null && job != null && job.serverId != null && job.qcGateCode != null && job.qcChecks.isNotEmpty) {
      // A quality gate exists for the stage: inspection (checklist + photos as evidence) + decision, then the task.
      unawaited(() async {
        try {
          final up = await api.uploadPhotos(photos);
          if (up.failed > 0) _photoWarning(up.failed);
          await api.submitInspection(
            job.serverId!,
            jobOrderNo: job.id,
            gateCode: job.qcGateCode!,
            checks: job.qcChecks,
            answers: answers,
            measured: measured,
            inspector: ref.read(wipOperatorProvider),
            remarks: notes.trim(),
            evidence: up.urls,
          );
          await api.completeTask(
            job.serverId!,
            job.taskOf(WipTaskKind.quality)?.id ?? '',
            result: passed ? 'Pass' : 'Fail',
            remarks: notes.trim(),
          );
        } catch (e) {
          _fail(e);
        }
        if (ref.mounted) await loadDetail(jobId, force: true);
      }());
      return;
    }
    _completeServerTask(jobId, WipTaskKind.quality, result: passed ? 'Pass' : 'Fail', remarks: notes.trim());
  }

  void _photoWarning(int failed) {
    if (!ref.mounted) return;
    state = state.copyWith(actionError: '$failed photo${failed == 1 ? '' : 's'} could not be uploaded.');
  }

  /// Logs the issue; a blocking issue puts the job on hold. Returns the issue id.
  String reportIssue(
    String jobId, {
    required String type,
    required IssueSeverity severity,
    required String description,
    required bool blocksTask,
    List<String> photos = const [],
  }) {
    final id = 'ISS-${(state.issues.length + 101).toString().padLeft(4, '0')}';
    final issue = WipIssue(
      id: id,
      jobId: jobId,
      type: type,
      severity: severity,
      description: description,
      blocksTask: blocksTask,
      at: DemoClock.now,
      photos: photos,
    );
    state = state.copyWith(issues: [...state.issues, issue]);
    _update(
      jobId,
      (j) => j.copyWith(
        status: blocksTask ? WipJobStatus.onHold : null,
        issueIds: [...j.issueIds, id],
        activity: _log(j, 'Issue $id reported: $type'),
      ),
    );
    _send(jobId, (a, j) async {
      final res = await a.reportIssue(
        j.serverId!,
        type: type,
        severity: '${severity.name[0].toUpperCase()}${severity.name.substring(1)}',
        description: description,
        stopsWork: blocksTask,
        stageNo: j.serverStageNo,
      );
      // The server's issue number replaces our local one; photos go to wip-issues/{id}/attachments.
      if (res.issueNo != null && ref.mounted) {
        state = state.copyWith(issues: [for (final i in state.issues) i.id == id ? i.withId(res.issueNo!) : i]);
        _update(jobId, (j) => j.copyWith(issueIds: [for (final x in j.issueIds) x == id ? res.issueNo! : x]));
      }
      if (photos.isNotEmpty && res.id != null) {
        final up = await a.uploadPhotos(photos);
        for (final url in up.urls) {
          await a.addIssueAttachment(res.id!, url);
        }
        if (up.failed > 0) _photoWarning(up.failed);
      }
    });
    return id;
  }

  void submitUpdate(String jobId, {required String note, required List<String> evidence}) {
    _update(jobId, (j) {
      final text = note.trim();
      return j.copyWith(
        progressNote: text,
        evidence: evidence,
        activity: _log(j, text.isEmpty ? 'Progress update submitted' : 'Progress update: $text'),
      );
    });
    if (evidence.isEmpty) return;
    // API mode: evidence photos → Media upload → POST /api/progress-logs/jobs/{jobId}/attachments.
    _send(jobId, (a, j) async {
      final up = await a.uploadPhotos(evidence);
      for (final url in up.urls) {
        await a.addProgressAttachment(j.serverId!, url, label: 'Evidence ${j.id}');
      }
      if (up.failed > 0) _photoWarning(up.failed);
    });
  }

  /// Destination must be the job's destination zone. Returns an error text, or null when done.
  String? confirmHandover(String jobId, String scanned) {
    final j = state.job(jobId);
    if (j == null) return 'Job not found';
    if (!j.stageComplete) return 'Complete all stage tasks first (${j.stageDone}/${j.tasks.length} done)';
    final code = scanned.trim().toUpperCase().replaceFirst('LOC:', '');
    if (code.isEmpty) return 'Scan or enter the destination zone first';
    if (!code.contains(j.destinationZone)) return 'Wrong destination – expected ${j.destinationZone}';
    final now = DemoClock.now;
    _update(jobId, (j) {
      final stages = [
        for (var k = 0; k < j.stages.length; k++)
          k == j.currentStageIndex
              ? j.stages[k].copyWith(status: StageStatus.complete, tasksDone: j.stages[k].taskCount)
              : k == j.currentStageIndex + 1
              ? j.stages[k].copyWith(status: StageStatus.current)
              : j.stages[k],
      ];
      return j.copyWith(
        status: WipJobStatus.done,
        stages: stages,
        zone: j.destinationZone,
        receiptReceived: true,
        zoneVisits: [...j.zoneVisits, ZoneVisit(j.destinationZone, now)],
        activity: _log(j, 'Handed over to ${j.destination}'),
      );
    });
    _send(jobId, (a, j) async {
      if (j.serverStageNo != null) {
        await a.completeStage(j.serverId!, j.serverStageNo!, remarks: 'Handed over to ${j.destination}');
      }
    });
    return null;
  }

  void syncNow() {
    if (_api != null) {
      unawaited(refresh());
      return;
    }
    state = state.copyWith(lastSynced: DemoClock.now);
  }

  /// "Blink trolley": POST /api/live-wip/carriers/{carrierId}/blink. Returns the text for the SnackBar
  /// (202 = sent; 501 = this site has no device gateway; anything else = the server's message).
  Future<String> blinkCarrier(String carrierId, {int seconds = 10}) async {
    final api = _api;
    if (api == null) return 'Blinking needs the live server (demo mode).';
    try {
      final r = await api.blink(carrierId, seconds: seconds);
      final no = r['commandNo'] ?? r['commandId'];
      return 'Trolley LED blinking for $seconds s${no == null ? '' : ' (command $no)'}';
    } on ApiException catch (e) {
      if (e.statusCode == 501) return 'No tracker device gateway is configured on this server.';
      if (e.kind == ApiErrorKind.notFound) return 'Carrier $carrierId has no tracker.';
      return e.message;
    }
  }

  /// API mode: the Traceability data of [jobId] (+ the item [identifier] typed / scanned), from /api/traceability.
  Future<List<WipTraceSection>> trace(String jobId, {String? identifier}) async {
    final api = _api;
    final job = state.job(jobId);
    if (api == null || job == null) return const [];
    return api.trace(serverId: job.serverId, identifier: identifier ?? (job.tag.isEmpty ? null : job.tag));
  }

  /// API mode: the operator scanned [code] for [jobId]; POST .../scan places the item at the station / stage.
  /// Returns the server's warnings (e.g. "scanned at the wrong station"); a refusal is shown as an action error.
  Future<List<String>> scanItem(String jobId, String code) async {
    final api = _api;
    final job = state.job(jobId);
    if (api == null || job == null || job.serverId == null) return const [];
    try {
      final w = await api.scan(
        job.serverId!,
        code,
        stationCode: state.stationCode,
        stageNo: job.serverStageNo,
        carrierId: job.carrierId,
      );
      unawaited(loadDetail(jobId, force: true));
      return w;
    } catch (e) {
      _fail(e);
      return const [];
    }
  }
}

enum SerialMatch { empty, matched, mismatch, alreadyInstalled }

/// Checks a scanned / typed [serial] against the expected [part]: it must be one of the serials in stock for that
/// component and not used yet.
SerialMatch matchSerial(WipData data, WipSubAsset part, String serial) {
  final s = serial.trim().toUpperCase();
  if (s.isEmpty) return SerialMatch.empty;
  if (data.usedSerials.contains(s)) return SerialMatch.alreadyInstalled;
  // The service has no serial stock list: any serial is accepted and the server (consume) has the last word.
  if (wipApiMode) return SerialMatch.matched;
  final inStock = (data.stock[part.code] ?? const []).any((x) => x.toUpperCase() == s);
  return inStock ? SerialMatch.matched : SerialMatch.mismatch;
}
