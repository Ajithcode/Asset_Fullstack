import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'package:asset360_mobile/core/demo_clock.dart';
import 'package:asset360_mobile/data/repositories/session_repository.dart';
import 'package:asset360_mobile/features/wip/data/wip_repository.dart';
import 'package:asset360_mobile/features/wip/models/wip_models.dart';

/// Signed-in user's name, "Operator" when empty.
final wipOperatorProvider = Provider<String>((ref) {
  final n = ref.watch(currentUserProvider).name.trim();
  return n.isEmpty ? 'Operator' : n;
});

final wipProvider = NotifierProvider<WipNotifier, WipData>(WipNotifier.new);

final wipJobProvider = Provider.family<WipJob?, String>((ref, id) => ref.watch(wipProvider).job(id));

/// Demo state machine of the module: every action changes in-memory data only (nothing is sent anywhere).
class WipNotifier extends Notifier<WipData> {
  @override
  WipData build() => ref.read(wipRepositoryProvider).load();

  WipRepository get _repo => ref.read(wipRepositoryProvider);

  WipJob? jobForCode(String code) => _repo.jobForCode(state, code);
  WipJob? search(String query) => _repo.search(state, query);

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
  void toggleCheck(String jobId, String key) => _update(jobId, (j) {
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
    return true;
  }

  void resumeJob(String jobId) {
    state = state.copyWith(issues: [for (final i in state.issues) i.jobId == jobId && i.open ? i.closed() : i]);
    _update(jobId, (j) => j.copyWith(status: WipJobStatus.inProgress, activity: _log(j, 'Job resumed after hold')));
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
    return true;
  }

  WipJob _completeInstallIfDone(WipJob j) =>
      j.requiredPartsInstalled ? _completeTask(j, WipTaskKind.material, 'All required sub assets installed') : j;

  void submitQuality(
    String jobId, {
    required Map<String, bool> answers,
    required String notes,
    required List<String> photos,
  }) {
    _update(jobId, (j) {
      final j2 = j.copyWith(qcAnswers: answers, qcNotes: notes, qcPhotos: photos, qcSubmitted: true);
      return _completeTask(j2, WipTaskKind.quality, 'Quality check submitted (${j.inspectionId})');
    });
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
    return id;
  }

  void submitUpdate(String jobId, {required String note, required List<String> evidence}) => _update(jobId, (j) {
    final text = note.trim();
    return j.copyWith(
      progressNote: text,
      evidence: evidence,
      activity: _log(j, text.isEmpty ? 'Progress update submitted' : 'Progress update: $text'),
    );
  });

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
    return null;
  }

  void syncNow() => state = state.copyWith(lastSynced: DemoClock.now);
}

enum SerialMatch { empty, matched, mismatch, alreadyInstalled }

/// Checks a scanned / typed [serial] against the expected [part]: it must be one of the serials in stock for that
/// component and not used yet.
SerialMatch matchSerial(WipData data, WipSubAsset part, String serial) {
  final s = serial.trim().toUpperCase();
  if (s.isEmpty) return SerialMatch.empty;
  if (data.usedSerials.contains(s)) return SerialMatch.alreadyInstalled;
  final inStock = (data.stock[part.code] ?? const []).any((x) => x.toUpperCase() == s);
  return inStock ? SerialMatch.matched : SerialMatch.mismatch;
}
