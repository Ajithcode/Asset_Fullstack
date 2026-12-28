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
    this.short = false,
  });

  /// API mode: the server has not issued enough of this part to the job.
  final bool short;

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
    short: short,
  );
}

/// Status chip of a material request. The server knows Pending / Approved / Rejected; an approved request that has
/// posted its stock transaction is shown as Issued.
enum MaterialRequestStatus {
  pending('Pending', ChipTone.amber),
  approved('Approved', ChipTone.blue),
  rejected('Rejected', ChipTone.red),
  issued('Issued', ChipTone.green);

  const MaterialRequestStatus(this.label, this.tone);
  final String label;
  final ChipTone tone;

  static MaterialRequestStatus of(String? status, {String? transactionId}) => switch (status?.trim().toLowerCase()) {
    'rejected' => rejected,
    'issued' => issued,
    'approved' => (transactionId ?? '').isEmpty ? approved : issued,
    _ => pending,
  };
}

/// A WIP material request (Inventory › Integration with WO & WIP).
class WipMaterialRequest {
  const WipMaterialRequest({
    required this.number,
    required this.itemCode,
    required this.quantity,
    this.itemName,
    this.uom,
    this.requiredBy,
    this.status = MaterialRequestStatus.pending,
  });

  final String number;
  final String itemCode;
  final String? itemName;
  final String? uom;
  final double quantity;
  final DateTime? requiredBy;
  final MaterialRequestStatus status;
}

/// One line of a quality gate's checklist (API mode: GET /api/quality-gates/gates, `checks[]`). Visual lines are
/// answered Yes / No; numeric lines take a measured value that must sit inside [min] .. [max].
class WipQcCheck {
  const WipQcCheck({
    required this.index,
    required this.text,
    this.numeric = false,
    this.min,
    this.max,
    this.unit,
    this.defectCode,
  });

  final int index;
  final String text;
  final bool numeric;
  final double? min;
  final double? max;
  final String? unit;
  final String? defectCode;

  String get key => 'gate$index';

  /// "Visual damage" / "Torque 45 – 55 Nm".
  String get label {
    if (!numeric || (min == null && max == null)) return text;
    final range = min != null && max != null ? '$min – $max' : (min != null ? '≥ $min' : '≤ $max');
    return '$text ($range${unit == null ? '' : ' $unit'})';
  }

  /// Does [value] meet the spec (numeric lines)?
  bool inSpec(double value) => (min == null || value >= min!) && (max == null || value <= max!);
}

/// Drop-down lists of the operator console (API mode: GET /api/operator-console/options).
class WipOptions {
  const WipOptions({
    this.issueTypes = const [],
    this.severities = const [],
    this.holdReasons = const [],
    this.rejectReasons = const [],
  });

  final List<String> issueTypes;
  final List<String> severities;
  final List<String> holdReasons;
  final List<String> rejectReasons;
}

/// One line of the Traceability screen (API mode: GET /api/traceability/items/{id} and /jobs/{id}).
class WipTraceRow {
  const WipTraceRow(this.title, {this.subtitle = '', this.at});

  final String title;
  final String subtitle;
  final DateTime? at;
}

/// A titled group of [WipTraceRow]s ("Inputs", "Process", "Carrier history" …).
class WipTraceSection {
  const WipTraceSection(this.title, this.rows);

  final String title;
  final List<WipTraceRow> rows;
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

  WipIssue withId(String newId) => WipIssue(
    id: newId,
    jobId: jobId,
    type: type,
    severity: severity,
    description: description,
    blocksTask: blocksTask,
    at: at,
    photos: photos,
    open: open,
  );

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
    this.detailLoaded = true,
    this.serverId,
    this.serverStageNo,
    this.carrierId,
    this.nextStation,
    this.qcChecks = const [],
    this.qcGateCode,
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

  /// API mode: false for a row of a list (no tasks / checks yet) until the job was opened.
  final bool detailLoaded;

  /// API mode: the server's job order id ([id] is the job order number the screens show).
  final String? serverId;

  /// API mode: the server's stage number of the current stage (stages are started / completed by number).
  final int? serverStageNo;

  /// API mode: the carrier (tray / trolley) tracker of the job's item, for "Locate tray".
  final String? carrierId;

  /// API mode: station of the next stage (the handover destination).
  final String? nextStation;

  /// API mode: the checklist of the quality gate of the current stage (empty = none found: the app-side list is used).
  final List<WipQcCheck> qcChecks;
  final String? qcGateCode;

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
    bool? detailLoaded,
    List<WipQcCheck>? qcChecks,
    String? qcGateCode,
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
    detailLoaded: detailLoaded ?? this.detailLoaded,
    serverId: serverId,
    serverStageNo: serverStageNo,
    carrierId: carrierId,
    nextStation: nextStation,
    qcChecks: qcChecks ?? this.qcChecks,
    qcGateCode: qcGateCode ?? this.qcGateCode,
  );
}

/// A work-center station the operator works at (API mode: GET /api/work-centers/stations).
class WipStation {
  const WipStation({required this.code, required this.name, this.workCenter, this.line, this.zoneId});

  final String code;
  final String name;
  final String? workCenter;
  final String? line;
  final String? zoneId;

  String get label => name.isEmpty ? code : name;
}

/// An entry of the WIP alert feed (API mode: GET /api/wip-alerts/feed).
class WipFeedAlert {
  const WipFeedAlert({required this.kind, required this.title, this.severity, this.reference, this.at});

  final String kind;
  final String title;
  final String? severity;
  final String? reference;
  final DateTime? at;
}

/// Where the module's data stands. Demo data is always [ready]; in API mode a missing service shows
/// [unavailable] (never demo data).
enum WipLoadStatus { ready, loading, unavailable, error }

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
    this.status = WipLoadStatus.ready,
    this.message,
    this.stations = const [],
    this.stationCode,
    this.feed,
    this.actionError,
    this.options,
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
  final WipLoadStatus status;

  /// Text for [WipLoadStatus.unavailable] / [WipLoadStatus.error].
  final String? message;

  /// API mode: the stations to pick from and the one chosen ([stationCode]).
  final List<WipStation> stations;
  final String? stationCode;

  /// API mode: the alert feed; null = not loaded (then [alerts] counts issues + awaiting jobs as in demo).
  final List<WipFeedAlert>? feed;

  /// API mode: the last action the server refused (shown once as a SnackBar).
  final String? actionError;

  /// API mode: drop-down lists from GET /api/operator-console/options (null = not loaded: the app's own lists).
  final WipOptions? options;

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
  int get alerts => feed?.length ?? openIssues + jobs.where((j) => j.status == WipJobStatus.awaiting).length;

  /// The job the operator is working on now: in progress first, else on hold, else the first assigned.
  WipJob? get currentAssignment {
    for (final s in [WipJobStatus.inProgress, WipJobStatus.onHold, WipJobStatus.ready, WipJobStatus.awaiting]) {
      for (final j in jobs) {
        if (j.status == s) return j;
      }
    }
    return null;
  }

  WipData copyWith({
    List<WipJob>? jobs,
    List<WipIssue>? issues,
    Set<String>? usedSerials,
    DateTime? lastSynced,
    WipLoadStatus? status,
    String? message,
    List<WipStation>? stations,
    String? stationCode,
    List<WipFeedAlert>? feed,
    String? actionError,
    bool clearActionError = false,
    WipOptions? options,
  }) => WipData(
    jobs: jobs ?? this.jobs,
    stock: stock,
    issues: issues ?? this.issues,
    usedSerials: usedSerials ?? this.usedSerials,
    lastSynced: lastSynced ?? this.lastSynced,
    shiftStart: shiftStart,
    shiftEnd: shiftEnd,
    line: line,
    status: status ?? this.status,
    message: status == null ? message ?? this.message : message,
    stations: stations ?? this.stations,
    stationCode: stationCode ?? this.stationCode,
    feed: feed ?? this.feed,
    actionError: clearActionError ? null : actionError ?? this.actionError,
    options: options ?? this.options,
  );
}
