using A360.ReportAnalytics.Repository.Repositories;
using static A360.ReportAnalytics.Api.Analytics.Pages.AnalyticsMath;

namespace A360.ReportAnalytics.Api.Analytics.Pages;

public sealed record PredictiveSite(string Name, string? Code, string? Org);

/// <summary>RiskScore is 100 − health. RulHours and FailureWindowDays count to the predicted failure date; null without a prediction.</summary>
public sealed record PredictiveAssetRow(
    string Id, string Name, PredictiveSite Site, string? Category, string? Type, string? Owner, double? Health, double? Utilization, double? Availability, double? Mtbf,
    bool Monitored, string Risk, double? RiskScore, double? RulHours, int? FailureWindowDays, double? Confidence, bool VibrationAnomaly, string? PredictedIssue,
    string? RecommendedAction, string? WorkOrderId);

public sealed record PredictiveModelRow(string Type, int Monitored, double? Accuracy, double? Precision, double? Recall, string Status);

public sealed record RiskSlice(string Name, int Value);

/// <summary>Avoided and AvoidedByMonth are estimates: see <see cref="PredictiveAnalyticsPage"/>.</summary>
public sealed record PredictiveAnalyticsView(
    IReadOnlyList<PredictiveAssetRow> Assets,
    IReadOnlyList<PredictiveAssetRow> Monitored,
    int HighRisk,
    IReadOnlyList<PredictiveAssetRow> Failures,
    double? Accuracy,
    double? Precision,
    double? Recall,
    double? FalsePositiveRate,
    IReadOnlyList<string> Labels,
    IReadOnlyList<TrendSeries> RiskTrend,
    IReadOnlyList<TrendSeries> RulForecast,
    IReadOnlyList<RiskSlice> RiskSlices,
    IReadOnlyList<TrendSeries> Anomalies,
    IReadOnlyList<TrendSeries> CostForecast,
    double Avoided,
    IReadOnlyList<double> AvoidedByMonth,
    IReadOnlyList<PredictiveAssetRow> ActionList,
    IReadOnlyList<PredictiveModelRow> Models,
    IReadOnlyList<PredictiveAssetRow> Vibration,
    IReadOnlyList<PredictiveAssetRow> Review,
    int PredictionsChecked);

/// <summary>
/// Predictive Analytics from the Maintenance service's predictions, checked against what happened. A prediction is right when the asset
/// failed no later than 14 days after the predicted date; a false alarm when that passed with no failure and no work order; a miss when
/// an unpredicted breakdown took a monitored asset down. Avoided cost is an estimate: for each prediction acted on with a work order and
/// not followed by a failure, the average corrective cost of the period less what that work order cost.
/// </summary>
public sealed class PredictiveAnalyticsPage : IAnalyticsPage
{
    private const int GraceDays = 14;
    private const int FailureWindow = 30;
    private const int VibrationDays = 7;
    private const double ReviewConfidence = 70;
    private static readonly string[] Levels = ["Critical", "High", "Medium", "Low"];
    private static readonly string[] Metrics = ["Temperature", "Vibration", "Energy", "Pressure"];

    public string Key => "predictive-analytics";

    public string Title => "Predictive Analytics";

    public string ViewPrefix => "RAV";

    public IReadOnlyList<string> FilterNames { get; } = ["organization", "location", "category", "assetType", "riskLevel"];

    private sealed record Anomaly(DateTime At, string Metric);

    private sealed record Prediction(
        DashboardAsset Asset, string? Type, string Risk, double? Health, DateTime? Expected, DateTime? Failed, double? Confidence, string? WorkOrder, string? Issue, string? Action,
        DateTime CreatedAt, IReadOnlyList<Anomaly> Anomalies);

    private sealed record Quality(int Right, int FalseAlarms, int Missed)
    {
        public int Checked => Right + FalseAlarms;

        /// <summary>Right calls among every prediction checked and every breakdown missed.</summary>
        public double? Accuracy => Percent(Right, Right + FalseAlarms + Missed);

        public double? Precision => Percent(Right, Checked);

        public double? Recall => Percent(Right, Right + Missed);
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> FilterOptionsAsync(AnalyticsPageContext context)
    {
        var options = await context.Data.GetFilterOptionsAsync(context.TenantId, context.ClientId, context.CancellationToken);
        return new Dictionary<string, IReadOnlyList<string>>
        {
            ["organization"] = options.Organizations.Select(option => option.Label).ToList(),
            ["location"] = options.Locations.Select(option => option.Label).ToList(),
            ["category"] = options.AssetCategories.Select(option => option.Label).ToList(),
            ["assetType"] = options.AssetTypes.Select(option => option.Label).ToList(),
            ["riskLevel"] = Levels
        };
    }

    public async Task<AnalyticsPageResult> BuildAsync(AnalyticsPageContext context)
    {
        var (from, end, now) = (context.Period.FromUtc, context.EndUtc, context.UtcNow);
        var buckets = context.Buckets;
        var index = await context.AssetsAsync();
        var wantedRisk = context.Filter("riskLevel");
        var predictions = await context.SharedAsync("predictive.records", () => LoadAsync(context, index));

        // The record still open and most urgent speaks for the asset.
        var current = predictions.GroupBy(prediction => prediction.Asset.MongoId)
            .Select(group => group.OrderBy(row => row.Failed is not null).ThenBy(row => Array.IndexOf(Levels, row.Risk)).ThenBy(row => row.Expected ?? DateTime.MaxValue).First())
            .Where(row => wantedRisk is null || AnalyticsPageContext.Same(row.Risk, wantedRisk)).ToList();
        var shown = current.Select(row => row.Asset.MongoId).ToHashSet();

        var downtime = (await context.Data.GetDowntimeAsync(context.Scope, null, from, end, context.CancellationToken))
            .Select(row => (Asset: index.Find(row.AssetId), Event: row)).Where(row => row.Asset is not null).ToLookup(row => row.Asset!.MongoId, row => row.Event);
        var usage = await FinancialAnalyticsPage.UsageAsync(context, index);
        var sites = await context.ReadAsync("master_sites", null, "site_name", "code", "organization", "latitude", "longitude");
        var owners = await context.SharedAsync("predictive.owners", async () => (await context.ReadAsync(DashboardDataRepository.AssetCollection, null, "location_assignment.assignment.assigned_to_name"))
            .ToDictionary(row => row.Key(), row => row.Text("location_assignment.assignment.assigned_to_name")));
        var hours = Math.Max(1, (end - from).TotalHours);

        PredictiveAssetRow Row(DashboardAsset asset, Prediction? prediction)
        {
            var events = downtime[asset.MongoId].ToList();
            var down = events.Sum(row => Math.Max(0, ((row.End is { } stop && stop < end ? stop : end) - (row.Start > from ? row.Start : from)).TotalHours));
            var site = sites.FirstOrDefault(row => AnalyticsPageContext.Same(row.Text("site_name"), asset.Location));
            double? left = prediction is { Expected: { } expected, Failed: null } ? Round(Math.Max(0, (expected - now).TotalHours)) : null;
            return new PredictiveAssetRow(
                asset.AssetId ?? asset.MongoId, asset.AssetName ?? asset.AssetId ?? "Asset", new PredictiveSite(asset.Location ?? "Unassigned", site?.Text("code"), site?.Text("organization.name")),
                asset.Category, prediction?.Type ?? asset.AssetType, owners.GetValueOrDefault(asset.MongoId), prediction?.Health,
                usage.TryGetValue(asset.MongoId, out var used) ? Percent(used.Running, used.Running + used.Idle) : null, Round(Math.Max(0, 100 - down / hours * 100), 1),
                events.Count == 0 ? null : Round(Math.Max(0, hours - down) / events.Count, 1), prediction is not null, prediction?.Risk ?? "Low",
                prediction?.Health is { } health ? Round(100 - health, 1) : null, left, left <= FailureWindow * 24 ? (int)Math.Ceiling(left.Value / 24) : null, prediction?.Confidence,
                prediction?.Anomalies.Any(anomaly => anomaly.Metric == "Vibration" && anomaly.At >= now.AddDays(-VibrationDays)) ?? false,
                prediction?.Issue, prediction?.Action, prediction?.WorkOrder);
        }

        var monitored = current.Select(row => Row(row.Asset, row)).OrderByDescending(row => row.RiskScore ?? 0).ToList();
        var byAsset = current.ToDictionary(row => row.Asset.MongoId);
        var assets = index.All.Select(asset => Row(asset, byAsset.GetValueOrDefault(asset.MongoId))).ToList();

        // Quality is judged on what came due in the period.
        Quality Judge(IReadOnlyCollection<Prediction> rows, IReadOnlySet<string> scope)
        {
            int right = 0, wrong = 0;
            foreach (var row in rows.Where(row => row.Expected is not null))
            {
                var deadline = row.Expected!.Value.AddDays(GraceDays);
                if (row.Failed is { } failed)
                {
                    if (failed >= from && failed < end)
                    {
                        _ = failed <= deadline ? right++ : wrong++;
                    }
                }
                else if (deadline >= from && deadline < end && row.WorkOrder is null)
                {
                    wrong++;
                }
            }

            var missed = scope.SelectMany(id => downtime[id].Where(row => row.Start >= from && row.Start < end && Has(row.Reason, "breakdown", "failure", "fault", "unplanned"))
                .Select(row => (Asset: id, row.Start)))
                .Count(row => !rows.Any(prediction => prediction.Asset.MongoId == row.Asset && prediction.CreatedAt <= row.Start
                    && (prediction.Failed is { } failed && Math.Abs((failed - row.Start).TotalDays) <= 1
                        || prediction.Expected is { } expected && Math.Abs((expected - row.Start).TotalDays) <= GraceDays)));
            return new Quality(right, wrong, missed);
        }

        var inScope = predictions.Where(row => shown.Contains(row.Asset.MongoId)).ToList();
        var quality = Judge(inScope, shown);
        var models = inScope.GroupBy(row => row.Type ?? "Other", StringComparer.OrdinalIgnoreCase).Select(group =>
        {
            var judged = Judge(group.ToList(), group.Select(row => row.Asset.MongoId).ToHashSet());
            return new PredictiveModelRow(group.Key, group.Select(row => row.Asset.MongoId).Distinct().Count(), judged.Accuracy, judged.Precision, judged.Recall,
                judged.Checked == 0 ? "Training" : "Online");
        }).OrderByDescending(row => row.Monitored).ToList();

        // Risk over time: 100 − the asset's last condition assessment at each point; today's prediction closes the line.
        var assessments = (await context.SharedAsync("predictive.assessments", async () =>
                (await context.Data.GetHealthAssessmentsAsync(context.Scope, null, now, context.CancellationToken))
                .Select(row => (Asset: index.Find(row.AssetId)?.MongoId, row.AssessmentDate, row.HealthScore)).Where(row => row.Asset is not null && row.HealthScore is not null)
                .ToLookup(row => row.Asset!)));
        double? RiskAt(Prediction row, DateTime at) =>
            at >= now && row.Health is not null ? 100 - row.Health
            : assessments[row.Asset.MongoId].Where(item => item.AssessmentDate < at).OrderByDescending(item => item.AssessmentDate).Select(item => 100 - item.HealthScore).FirstOrDefault();
        TrendSeries Risk(string name, params string[] levels) => new(name, buckets.Select(bucket => Average(current.Where(row => levels.Contains(row.Risk)).Select(row => RiskAt(row, bucket.ToUtc)))).ToList());
        TrendSeries Rul(string name, Func<Prediction, bool> where) => new(name, buckets.Select(bucket => Average(current
            .Where(row => where(row) && row.CreatedAt < bucket.ToUtc && row.Expected > bucket.ToUtc && row.Failed is null).Select(row => (double?)(row.Expected!.Value - bucket.ToUtc).TotalHours), 0)).ToList());

        // Costs by kind of work; a record that names neither its type nor a known work order is in neither line.
        var types = await context.SharedAsync("predictive.workTypes", async () =>
        {
            var map = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var order in await context.Data.GetWorkOrdersAsync(context.Scope, null, null, null, false, context.CancellationToken))
            {
                foreach (var key in new[] { order.Id, order.WorkOrderId }.OfType<string>())
                {
                    map[key] = order.WorkType;
                }
            }

            return map;
        });
        var costs = (await context.Data.GetCostRecordsAsync(context.Scope, null, from, end, context.CancellationToken))
            .Select(row => (Row: row, Asset: index.Find(row.AssetId)?.MongoId, Type: row.MaintenanceType ?? types.GetValueOrDefault(row.WorkOrderId ?? string.Empty)))
            .Where(row => row.Asset is not null && (wantedRisk is null || shown.Contains(row.Asset))).ToList();
        var corrective = costs.Where(row => Has(row.Type, "correct", "break", "emergency", "reactive", "repair")).ToList();
        var preventive = costs.Where(row => Has(row.Type, "prevent", "predict", "inspect", "scheduled")).ToList();
        double Sum(IEnumerable<(DashboardCostRecord Row, string? Asset, string? Type)> rows, AnalyticsBucket bucket) => Round(rows.Where(row => bucket.Contains(row.Row.CreatedAt)).Sum(row => row.Row.Total));
        var averageCorrective = corrective.Count == 0 ? 0 : corrective.Average(row => row.Row.Total);
        var avoided = buckets.Select(bucket => Round(inScope.Where(row => row.WorkOrder is not null && row.Failed is null && bucket.Contains(row.Expected))
            .Sum(row => Math.Max(0, averageCorrective - costs.Where(cost => AnalyticsPageContext.Same(cost.Row.WorkOrderId, row.WorkOrder)).Sum(cost => cost.Row.Total))))).ToList();

        var failures = monitored.Where(row => row.FailureWindowDays is not null).OrderBy(row => row.FailureWindowDays).ToList();
        var elevated = monitored.Where(row => row.Risk is "Critical" or "High").ToList();
        var live = end >= now;
        var view = new PredictiveAnalyticsView(
            assets, monitored, monitored.Count(row => row.Risk == "Critical"), failures, quality.Accuracy, quality.Precision, quality.Recall, Percent(quality.FalseAlarms, quality.Checked),
            context.Labels, [Risk("High Risk", "Critical", "High"), Risk("Medium Risk", "Medium"), Risk("Low Risk", "Low")],
            [Rul("Critical Assets", row => row.Risk is "Critical" or "High"), Rul("Rotating Equipment", row => IsRotating(row)), Rul("Static Equipment", row => !IsRotating(row))],
            Levels.Select(level => new RiskSlice(level, monitored.Count(row => row.Risk == level))).ToList(),
            Metrics.Select(metric => new TrendSeries(metric, buckets.Select(bucket => (double?)inScope.SelectMany(row => row.Anomalies).Count(anomaly => anomaly.Metric == metric && bucket.Contains(anomaly.At))).ToList())).ToList(),
            [
                new TrendSeries("Preventive", buckets.Select(bucket => (double?)Sum(preventive, bucket)).ToList()),
                new TrendSeries("Corrective", buckets.Select(bucket => (double?)Sum(corrective, bucket)).ToList()),
                new TrendSeries("Avoided Cost", avoided.Select(value => (double?)value).ToList())
            ],
            avoided.Sum(), avoided, elevated, models, monitored.Where(row => row.VibrationAnomaly).ToList(),
            elevated.Where(row => row.Confidence < ReviewConfidence).OrderBy(row => row.Confidence).ToList(), quality.Checked);

        var notes = new List<string>();
        if (quality.Checked == 0)
        {
            notes.Add("Prediction accuracy: no prediction came due in this period");
        }

        return new AnalyticsPageResult(
            view,
            [
                new("monitored", "Assets Monitored", current.Count(row => row.CreatedAt < end), "number"),
                // Risk levels and predicted dates are overwritten as models run, so an earlier period cannot be restated.
                new("high-risk", "High-Risk Assets", live ? view.HighRisk : null, "number"), new("failures", "Predicted Failures", live ? failures.Count : null, "number"),
                new("accuracy", "Prediction Accuracy", quality.Accuracy, "percent", false), new("avoided-cost", "Avoided Cost (estimate)", view.Avoided, "currency")
            ],
            [
                new("Monitored Assets", ["Asset", "Name", "Site", "Category", "Type", "Risk", "Risk Score", "Health", "Remaining Life (h)", "Confidence (%)", "Predicted Issue", "Work Order"],
                    monitored.Select(row => (object?[])[row.Id, row.Name, row.Site.Name, row.Category, row.Type, row.Risk, row.RiskScore, row.Health, row.RulHours, row.Confidence, row.PredictedIssue, row.WorkOrderId])),
                new("Models", ["Asset Type", "Monitored", "Accuracy (%)", "Precision (%)", "Recall (%)", "Status"],
                    models.Select(row => (object?[])[row.Type, row.Monitored, row.Accuracy, row.Precision, row.Recall, row.Status]))
            ],
            context.Notes([.. notes]));
    }

    private static async Task<List<Prediction>> LoadAsync(AnalyticsPageContext context, AssetIndex index) =>
        (await context.ReadAsync("predictive_maintenance_alerts"))
        .Select(row => (Row: row, Asset: index.Find(row.Text("asset_id"))))
        .Where(row => row.Asset is not null)
        .Select(row =>
        {
            var health = row.Row.Number("health_score");
            var expected = row.Row.Date("predicted_failure_date");
            return new Prediction(row.Asset!, row.Row.Text("asset_type") ?? row.Asset!.AssetType, LevelOf(row.Row.Text("risk_level"), health, expected, context.UtcNow), health, expected,
                row.Row.Date("actual_failure_date"), row.Row.Number("confidence"), row.Row.Text("work_order_id"), row.Row.Text("predicted_issue"), row.Row.Text("recommended_action"),
                row.Row.Date("created_at") ?? DateTime.MinValue,
                row.Row.Items("anomalies").Where(item => item.Date("detected_at") is not null).Select(item => new Anomaly(item.Date("detected_at")!.Value, MetricOf(item.Text("metric")))).ToList());
        }).ToList();

    /// <summary>
    /// The Maintenance service rates Healthy, At Risk or High; the screen has four levels. High becomes Critical when health is below 40
    /// or failure is predicted within 14 days.
    /// </summary>
    internal static string LevelOf(string? level, double? health, DateTime? expected, DateTime now) =>
        Has(level, "critical") || Has(level, "high") && (health < 40 || expected >= now && expected < now.AddDays(GraceDays)) ? "Critical"
        : Has(level, "high") ? "High" : Has(level, "risk", "medium", "moderate") ? "Medium" : "Low";

    private static string MetricOf(string? metric) =>
        Has(metric, "vibration") ? "Vibration" : Has(metric, "temp", "heat") ? "Temperature" : Has(metric, "energy", "power", "current", "voltage") ? "Energy"
        : Has(metric, "pressure") ? "Pressure" : metric ?? "Other";

    private static bool IsRotating(Prediction row) =>
        !Has(row.Type, "static") && Has($"{row.Type} {row.Asset.Category} {row.Asset.AssetName}", "rotating", "pump", "motor", "fan", "compressor", "turbine", "generator", "engine", "gearbox", "conveyor", "blower");
}
