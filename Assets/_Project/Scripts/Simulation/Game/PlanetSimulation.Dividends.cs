using System;
using System.Collections.Generic;
using KardashevAscent.Simulation.Electrical;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>One thing measuring gained: what the colony planned with before and plans with now.</summary>
    public readonly struct Dividend
    {
        public readonly string What, Unit;
        public readonly double Before, After;
        public Dividend(string what, double before, double after, string unit) { What = what; Before = before; After = after; Unit = unit; }
        public double Gain => Math.Abs(After - Before);
    }

    /// <summary>
    /// Knowledge dividends (CO-09 v1, decided 2026-12-03): research gives no flat bonus. The simulation runs on true values while the colony plans on the cautious end of what it
    /// believes, so what a measurement gains is the margin it removes, computed here as cautious less known.
    /// </summary>
    public sealed partial class PlanetSimulation
    {
        /// <summary>Set while a dividend looks at what the colony planned before measuring.</summary>
        ExperimentKind? unmeasuredView;

        /// <summary>How much colder than the truth the colony must plan for hours it has not observed, C (0 once the surface temperature is measured and fitted).</summary>
        public double ColdMarginC => TemperatureMarginC(true);

        /// <summary>The same toward the warm end.</summary>
        public double HeatMarginC => TemperatureMarginC(false);

        double TemperatureMarginC(bool cold)
        {
            if (!SafetyMarginsEnabled || BaseTileId < 0 || BaseTileId >= TileCount || ExperimentRangeShare(ExperimentKind.SurfaceTemperature) <= 0.0) return 0.0;
            var (lo, hi) = SurfaceTemperatureRange(KnowledgeTile);
            double mean = (lo + hi) / 2.0;
            KnowledgeEstimate e = TemperatureEstimate;
            return Math.Max(0.0, cold ? mean - e.Low : e.High - mean);
        }

        /// <summary>The air temperature a cable's current rating is stated for, C: 30 C in air [verified: the reference ambient of IEC 60364-5-52, recalled, TBD].</summary>
        public const double CableReferenceAmbientC = 30.0;

        /// <summary>
        /// The share of its rating a line is given while the surface temperature is unmeasured: the standard ambient correction sqrt((90 - Ta) / (90 - 30)) with Ta the warmest month at the warm end
        /// of the estimate. 1 when even that stays under the 30 C reference, and once measured.
        /// </summary>
        public double CableThermalShare
        {
            get
            {
                double margin = HeatMarginC;
                if (margin <= 0.0) return 1.0;
                double air = SurfaceTemperatureRange(KnowledgeTile).Warmest + margin;
                if (air <= CableReferenceAmbientC) return 1.0;
                return Math.Max(MinimumCableShare, Math.Sqrt(Math.Max(0.0, CableThermal.MaxConductorC - air) / (CableThermal.MaxConductorC - CableReferenceAmbientC)));
            }
        }

        /// <summary>Land tiles from which a loaded robot is planned to get back to the base on one charge.</summary>
        public int TilesInOneChargeReach()
        {
            double budget = LegBudgetWh;
            int n = 0;
            for (int t = 0; t < TileCount; t++)
            {
                if (t == BaseTileId || GetTile(t).IsWater) continue;
                HaulLeg leg = HaulLegCost(t, BaseTileId, BasePayloadKg);
                if (leg.Reachable && leg.TotalWh <= budget) n++;
            }
            return n;
        }

        /// <summary>What the climb of a leg is multiplied by until the relief is surveyed: the high end of the relief range over its centre.</summary>
        double ReliefPlanningScale(KnowledgeEstimate high) =>
            !high.IsExact && high.Value > 0.0 ? Math.Max(1.0, high.High / high.Value) : 1.0;

        /// <summary>What a mining robot is planned to dig on a tile, kg per hour: at the low end of the grade until the ore assay.</summary>
        public double PlannedMiningKgPerHour(int tileId, Material material)
        {
            double g = Deposits.GradeOf(tileId, material);
            if (g <= 0.0) return 0.0;
            double share = SafetyMarginsEnabled ? Math.Max(0.0, GradeEstimate(tileId, material).Low) / g : 1.0;
            return RobotSpecs.MiningKgPerHour * Deposits.EffectiveGrade(tileId, material) * share;
        }

        /// <summary>What measuring this gained, cautious against known. Empty before the experiment is done (anything else would give the answer away) and for one no planner uses.</summary>
        public IReadOnlyList<Dividend> Dividends(ExperimentKind kind)
        {
            var list = new List<Dividend>();
            if (!SafetyMarginsEnabled || !IsExperimentKnown(kind) || BaseTileId < 0 || BaseTileId >= TileCount) return list;
            void Add(string what, string unit, Func<double> read)
            {
                double after = read(), before;
                unmeasuredView = kind;
                try { before = read(); }
                finally { unmeasuredView = null; }
                list.Add(new Dividend(what, before, after, unit));
            }
            switch (kind)
            {
                case ExperimentKind.AirPressure:
                    Add("plain line rating", "MW", () => PlainLineSpec.RatingA * PlainLineVolts * CableDesignShare / 1e6);
                    break;
                case ExperimentKind.SurfaceTemperature:
                    Add("plain line rating, heating", "MW", () => PlainLineSpec.RatingA * PlainLineVolts * CableThermalShare / 1e6);
                    Add("battery capacity in use", "%", () => 100.0 * (unmeasuredView == kind ? BatteryUnknownTemperatureShare : BatteryUsableShare));
                    Add("battery share planned for the coming winter", "%", () => 100.0 * WinterShareWith(ColdMarginC));
                    Add("heater reserve for a night out, per robot", "Wh", () => 12.0 * RobotThermal.SteadyHeaterW(NightLowC() - ColdMarginC, 1.0, false, 0.0));
                    break;
                case ExperimentKind.ReliefSurvey:
                    Add("climb energy planned", "% of surveyed", () => 100.0 * ReliefPlanningScale(HighestPointEstimate));
                    Add("tiles in one-charge reach", "tiles", () => TilesInOneChargeReach());
                    break;
                case ExperimentKind.OreAssay:
                    var seen = new HashSet<(int, Material)>();
                    foreach (var m in orders.MiningSnapshot()) seen.Add((m.Tile, m.Material));
                    if (seen.Count == 0)
                        foreach (var d in BestDeposits(Material.Iron, 1)) seen.Add((d.Tile, Material.Iron));
                    if (seen.Count > 0)
                        Add("mining rate planned", "kg/h", () => { double kg = 0.0; foreach (var (t, m) in seen) kg += PlannedMiningKgPerHour(t, m); return kg; });
                    break;
            }
            return list;
        }

        double NightLowC()
        {
            double lo = double.MaxValue;
            for (int k = 0; k < 12; k++) lo = Math.Min(lo, DiurnalAirTemperatureAt(BaseTileId, TimeHours + 2.0 * k));
            return lo;
        }
    }
}
