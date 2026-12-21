import 'package:asset360_mobile/core/widgets/chips.dart';

/// Job (work order) status in the operator journey.
enum WipJobStatus {
  ready('Ready', ChipTone.blue),
  awaiting('Awaiting arrival', ChipTone.amber),
  inProgress('In progress', ChipTone.green),
  onHold('On hold', ChipTone.red),
  done('Done', ChipTone.grey);

  const WipJobStatus(this.label, this.tone);
  final String label;
  final ChipTone tone;
}

enum StageStatus { complete, current, pending }

/// One stage of the job's route (Receive → Prepare → Load Sub Assets → Test → Release).
class WipStage {
  const WipStage(this.name, this.status, {required this.taskCount, this.tasksDone = 0});

  final String name;
  final StageStatus status;
  final int taskCount;
  final int tasksDone;

  WipStage copyWith({StageStatus? status, int? tasksDone}) =>
      WipStage(name, status ?? this.status, taskCount: taskCount, tasksDone: tasksDone ?? this.tasksDone);
}

enum WipTaskKind { verify, material, execute, quality }

/// A task of the current stage.
class WipTask {
  const WipTask(this.id, this.title, this.kind, {this.done = false});

  final String id;
  final String title;
  final WipTaskKind kind;
  final bool done;

  WipTask copyWith({bool? done}) => WipTask(id, title, kind, done: done ?? this.done);
}

enum CheckStatus { ok, notReady, notRequired }

/// A stage-readiness check ("Asset in correct zone" …).
class ReadinessCheck {
  const ReadinessCheck(this.key, this.label, this.status, {required this.okLabel, required this.badLabel});

  final String key;
  final String label;
  final CheckStatus status;
  final String okLabel;
  final String badLabel;

  bool get required => status != CheckStatus.notRequired;
  bool get passes => status != CheckStatus.notReady;

  String get chipLabel => switch (status) {
    CheckStatus.ok => okLabel,
    CheckStatus.notReady => badLabel,
    CheckStatus.notRequired => 'Not required',
  };

  ReadinessCheck copyWith({CheckStatus? status}) =>
      ReadinessCheck(key, label, status ?? this.status, okLabel: okLabel, badLabel: badLabel);
}

enum PointResult { awaiting, passed, failed }

/// A tool measurement point of the Execute Task screen.
class MeasurePoint {
  const MeasurePoint(this.n, {this.value});

  final int n;
  final double? value;

  PointResult resultFor(double min, double max) {
    final v = value;
    if (v == null) return PointResult.awaiting;
    return v >= min && v <= max ? PointResult.passed : PointResult.failed;
  }
}

/// A sub asset (component) the job expects, and the serial once installed.
class WipSubAsset {
  const WipSubAsset({
    required this.name,
    required this.code,
    required this.revision,
    this.required = true,
    this.serial,
    this.quantity = 1,
    this.installedAt,
  });

  final String name;
  final String code;
  final String revision;
  final bool required;
  final String? serial;
  final int quantity;
  final DateTime? installedAt;

  bool get installed => serial != null;

  WipSubAsset install(String serial, int qty, DateTime at) => WipSubAsset(
    name: name,
    code: code,
    revision: revision,
    required: required,
    serial: serial,
    quantity: qty,
    installedAt: at,
  );
}

class ActivityEntry {
  const ActivityEntry(this.at, this.text, {this.done = true});

  final DateTime at;
  final String text;
  final bool done;
}

class ZoneVisit {
  const ZoneVisit(this.zone, this.at);

  final String zone;
  final DateTime at;
}

enum IssueSeverity { low, medium, high, critical }

class WipIssue {
  const WipIssue({
    required this.id,
    required this.jobId,
    required this.type,
    required this.severity,
    required this.description,
    required this.blocksTask,
    required this.at,
    this.photos = const [],
    this.open = true,
  });

  final String id;
  final String jobId;
  final String type;
  final IssueSeverity severity;
  final String description;
  final bool blocksTask;
  final DateTime at;
  final List<String> photos;
  final bool open;

  WipIssue closed() => WipIssue(
    id: id,
    jobId: jobId,
    type: type,
    severity: severity,
    description: description,
    blocksTask: blocksTask,
    at: at,
    photos: photos,
    open: false,
  );
}

/// A job (work order) on an asset.
class WipJob {
  const WipJob({
    required this.id,
    required this.assetName,
    required this.assetCode,
    required this.tag,
    required this.operation,
    required this.status,
    required this.zone,
    required this.stages,
    required this.tasks,
    required this.checks,
    required this.subAssets,
    this.stageStarted = false,
    this.points = const [],
    this.pointMin = 45,
    this.pointMax = 55,
    this.toolId = 'TT-008',
    this.toolName = 'Torque Tool',
    this.toolCalibration = '2026-03-15',
    this.toolOnline = true,
    this.qcAnswers = const {},
    this.qcNotes = '',
    this.qcPhotos = const [],
    this.qcSubmitted = false,
    this.inspectionId = 'INS-00312',
    this.progressNote = '',
    this.evidence = const [],
    this.activity = const [],
    this.zoneVisits = const [],
    this.destination = 'Finished Goods – ZONE_4',
    this.destinationZone = 'ZONE_4',
    this.receiptReceived = false,
    this.startedAt,
    this.issueIds = const [],
    this.hasStation = true,
  });

  final String id;
  final String assetName;
  final String assetCode;
  final String tag;

  /// What is done in the current stage, e.g. "PCB Loading", "Inspection".
  final String operation;
  final WipJobStatus status;

  /// Where the asset is now (ZONE_3).
  final String zone;
  final List<WipStage> stages;
  final List<WipTask> tasks;
  final List<ReadinessCheck> checks;
  final List<WipSubAsset> subAssets;
  final bool stageStarted;
  final List<MeasurePoint> points;
  final double pointMin;
  final double pointMax;
  final String toolId;
  final String toolName;
  final String toolCalibration;
  final bool toolOnline;
  final Map<String, bool> qcAnswers;
  final String qcNotes;
  final List<String> qcPhotos;
  final bool qcSubmitted;
  final String inspectionId;
  final String progressNote;
  final List<String> evidence;
  final List<ActivityEntry> activity;
  final List<ZoneVisit> zoneVisits;
  final String destination;
  final String destinationZone;
  final bool receiptReceived;
  final DateTime? startedAt;
  final List<String> issueIds;
  final bool hasStation;

  /// "ZONE_3" station label.
  String get station => zone;

  int get currentStageIndex {
    final i = stages.indexWhere((s) => s.status == StageStatus.current);
    return i < 0 ? stages.length : i;
  }

  WipStage? get currentStage => currentStageIndex < stages.length ? stages[currentStageIndex] : null;

  int get tasksDoneTotal => stages.fold(0, (a, s) => a + s.tasksDone);
  int get tasksTotal => stages.fold(0, (a, s) => a + s.taskCount);
  int get stageDone => tasks.where((t) => t.done).length;
  bool get stageComplete => tasks.isNotEmpty && stageDone == tasks.length;

  bool get requiredChecksPass => checks.where((c) => c.required).every((c) => c.passes);
  bool get allPointsPassed =>
      points.isNotEmpty && points.every((p) => p.resultFor(pointMin, pointMax) == PointResult.passed);
  bool get requiredPartsInstalled => subAssets.where((s) => s.required).every((s) => s.installed);

  /// First task of the stage that is not done.
  WipTask? get nextTask {
    for (final t in tasks) {
      if (!t.done) return t;
    }
    return null;
  }

  WipTask? taskOf(WipTaskKind k) {
    for (final t in tasks) {
      if (t.kind == k) return t;
    }
    return null;
  }

  Duration elapsed(DateTime now) => startedAt == null ? Duration.zero : now.difference(startedAt!);

  bool get qcFailed => qcAnswers.values.any((v) => !v);

  WipJob copyWith({
    WipJobStatus? status,
    String? zone,
    String? operation,
    List<WipStage>? stages,
    List<WipTask>? tasks,
    List<ReadinessCheck>? checks,
    List<WipSubAsset>? subAssets,
    bool? stageStarted,
    List<MeasurePoint>? points,
    bool? toolOnline,
    Map<String, bool>? qcAnswers,
    String? qcNotes,
    List<String>? qcPhotos,
    bool? qcSubmitted,
    String? progressNote,
    List<String>? evidence,
    List<ActivityEntry>? activity,
    List<ZoneVisit>? zoneVisits,
    bool? receiptReceived,
    DateTime? startedAt,
    List<String>? issueIds,
  }) => WipJob(
    id: id,
    assetName: assetName,
    assetCode: assetCode,
    tag: tag,
    operation: operation ?? this.operation,
    status: status ?? this.status,
    zone: zone ?? this.zone,
    stages: stages ?? this.stages,
    tasks: tasks ?? this.tasks,
    checks: checks ?? this.checks,
    subAssets: subAssets ?? this.subAssets,
    stageStarted: stageStarted ?? this.stageStarted,
    points: points ?? this.points,
    pointMin: pointMin,
    pointMax: pointMax,
    toolId: toolId,
    toolName: toolName,
    toolCalibration: toolCalibration,
    toolOnline: toolOnline ?? this.toolOnline,
    qcAnswers: qcAnswers ?? this.qcAnswers,
    qcNotes: qcNotes ?? this.qcNotes,
    qcPhotos: qcPhotos ?? this.qcPhotos,
    qcSubmitted: qcSubmitted ?? this.qcSubmitted,
    inspectionId: inspectionId,
    progressNote: progressNote ?? this.progressNote,
    evidence: evidence ?? this.evidence,
    activity: activity ?? this.activity,
    zoneVisits: zoneVisits ?? this.zoneVisits,
    destination: destination,
    destinationZone: destinationZone,
    receiptReceived: receiptReceived ?? this.receiptReceived,
    startedAt: startedAt ?? this.startedAt,
    issueIds: issueIds ?? this.issueIds,
    hasStation: hasStation,
  );
}

/// Everything the module shows; the repository seeds it, the notifier changes it.
class WipData {
  const WipData({
    required this.jobs,
    required this.stock,
    this.issues = const [],
    this.usedSerials = const {},
    this.lastSynced,
    this.shiftStart = '08:00',
    this.shiftEnd = '17:00',
    this.line = 'Line 01',
  });

  final List<WipJob> jobs;

  /// Serials in stock per component code.
  final Map<String, List<String>> stock;
  final List<WipIssue> issues;
  final Set<String> usedSerials;
  final DateTime? lastSynced;
  final String shiftStart;
  final String shiftEnd;
  final String line;

  WipJob? job(String id) {
    for (final j in jobs) {
      if (j.id == id) return j;
    }
    return null;
  }

  Iterable<WipJob> get assigned =>
      jobs.where((j) => j.status == WipJobStatus.ready || j.status == WipJobStatus.awaiting);
  Iterable<WipJob> get active =>
      jobs.where((j) => j.status == WipJobStatus.inProgress || j.status == WipJobStatus.onHold);
  Iterable<WipJob> get done => jobs.where((j) => j.status == WipJobStatus.done);

  /// Open tasks of the stage of every job that is not done.
  int get tasksDue =>
      jobs.where((j) => j.status != WipJobStatus.done).fold(0, (a, j) => a + j.tasks.where((t) => !t.done).length);

  int get openIssues => issues.where((i) => i.open).length;

  /// Open issues plus jobs still waiting for their asset.
  int get alerts => openIssues + jobs.where((j) => j.status == WipJobStatus.awaiting).length;

  /// The job the operator is working on now: in progress first, else on hold, else the first assigned.
  WipJob? get currentAssignment {
    for (final s in [WipJobStatus.inProgress, WipJobStatus.onHold, WipJobStatus.ready, WipJobStatus.awaiting]) {
      for (final j in jobs) {
        if (j.status == s) return j;
      }
    }
    return null;
  }

  WipData copyWith({List<WipJob>? jobs, List<WipIssue>? issues, Set<String>? usedSerials, DateTime? lastSynced}) =>
      WipData(
        jobs: jobs ?? this.jobs,
        stock: stock,
        issues: issues ?? this.issues,
        usedSerials: usedSerials ?? this.usedSerials,
        lastSynced: lastSynced ?? this.lastSynced,
        shiftStart: shiftStart,
        shiftEnd: shiftEnd,
        line: line,
      );
}
