using A360.Wip.Domain.Entities;

namespace A360.Wip.Api.Operations;

/// <summary>
/// Production KPIs with their textbook definitions, kept separate on purpose:
/// Attainment = actual total ÷ planned; Quality Yield = good ÷ total processed; FPY = first-pass good ÷ units entering;
/// Reject / Rework / Scrap rate = units ÷ total processed; Throughput = completed units ÷ execution hours;
/// OEE = Availability × Performance × Quality, and only when run time, planned time and ideal cycle time are all known
/// (otherwise "Not Available", never an assumed value).
/// </summary>
public sealed record ProductionMetricsResult(
    double PlannedQuantity,
    double TotalProcessed,
    double GoodQuantity,
    double RejectQuantity,
    double ReworkQuantity,
    double ScrapQuantity,
    double? ProductionAttainment,
    double? QualityYield,
    double? FirstPassYield,
    double? RejectRate,
    double? ReworkRate,
    double? ScrapRate,
    double? ThroughputPerHour,
    double? Availability,
    double? Performance,
    double? Quality,
    double? Oee,
    string OeeStatus,
    IReadOnlyList<string> Notes);

public static class ProductionMetrics
{
    public static ProductionMetricsResult Compute(IReadOnlyList<ProductionOutput> outputs, double? plannedOverride = null)
    {
        var notes = new List<string>();
        var planned = plannedOverride ?? outputs.Where(o => o.PlannedQuantity is > 0).GroupBy(o => o.JobOrderId).Sum(g => g.Max(o => o.PlannedQuantity!.Value));
        var total = outputs.Sum(o => o.TotalQuantity);
        var good = outputs.Sum(o => o.GoodQuantity);
        var reject = outputs.Sum(o => o.RejectQuantity);
        var rework = outputs.Sum(o => o.ReworkQuantity);
        var scrap = outputs.Sum(o => o.ScrapQuantity);

        double? Pct(double num, double den) => den > 0 ? Math.Round(100 * num / den, 2) : null;

        double? fpy = null;
        var withFirstPass = outputs.Where(o => o.FirstPassQuantity is not null).ToList();

        if (withFirstPass.Count > 0)
        {
            fpy = Pct(withFirstPass.Sum(o => o.FirstPassQuantity!.Value), withFirstPass.Sum(o => o.TotalQuantity));
        }
        else
        {
            notes.Add("First Pass Yield needs first-pass quantities; not captured.");
        }

        var execHours = outputs.Where(o => o.StartTime is not null && o.EndTime is not null && o.EndTime > o.StartTime)
            .Sum(o => (o.EndTime!.Value - o.StartTime!.Value).TotalHours);

        if (planned <= 0) notes.Add("Production attainment needs a planned quantity.");

        // ---- OEE: only from outputs that carry the machine data
        var oeeRows = outputs.Where(o => o.PlannedProductionMinutes is > 0 && o.RunTimeMinutes is > 0 && o.IdealCycleTimeSeconds is > 0 && o.TotalQuantity > 0).ToList();
        double? availability = null, performance = null, quality = null, oee = null;
        string oeeStatus;

        if (oeeRows.Count == 0)
        {
            oeeStatus = "Not Available";
            notes.Add("OEE needs planned production time, run time and ideal cycle time from the machine / MES.");
        }
        else
        {
            var plannedMin = oeeRows.Sum(o => o.PlannedProductionMinutes!.Value);
            var runMin = oeeRows.Sum(o => o.RunTimeMinutes!.Value);
            var idealMin = oeeRows.Sum(o => o.IdealCycleTimeSeconds!.Value * o.TotalQuantity / 60);
            var oeeTotal = oeeRows.Sum(o => o.TotalQuantity);
            var oeeGood = oeeRows.Sum(o => o.GoodQuantity);

            availability = Math.Min(1, runMin / plannedMin);
            performance = Math.Min(1, idealMin / runMin);
            quality = oeeTotal > 0 ? oeeGood / oeeTotal : null;
            oee = quality is null ? null : Math.Round(availability.Value * performance.Value * quality.Value * 100, 2);
            availability = Math.Round(availability.Value * 100, 2);
            performance = Math.Round(performance.Value * 100, 2);
            quality = quality is null ? null : Math.Round(quality.Value * 100, 2);
            oeeStatus = oeeRows.Count == outputs.Count ? "Available" : $"Partial ({oeeRows.Count} of {outputs.Count} postings carry machine data)";
        }

        return new ProductionMetricsResult(
            planned, total, good, reject, rework, scrap,
            Pct(total, planned),
            Pct(good, total),
            fpy,
            Pct(reject, total),
            Pct(rework, total),
            Pct(scrap, total),
            execHours > 0 ? Math.Round(good / execHours, 2) : null,
            availability, performance, quality, oee, oeeStatus, notes);
    }
}
