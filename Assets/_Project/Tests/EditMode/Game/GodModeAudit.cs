using System;
using System.Collections.Generic;
using System.Linq;
using KardashevAscent.Simulation.Civilization;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;
using KardashevAscent.Simulation.Stellar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>
    /// The god-mode audit (director 2026-12-09): a real new game with unlimited supply, free building and god speed, pushed from landing to planet
    /// milestone 10 and on through the stellar stage to the Dyson milestone. It reports, per milestone, the day reached (or where it got stuck), what the game's
    /// unlock tables open there, and whether a save taken at that milestone loads back. It checks flow and unlocks only, never balance (no real supply chain).
    /// Run by name: <c>--filter "Name=GodModeAuditViridia|Name=GodModeAuditMars"</c>; the report is the failure message.
    /// </summary>
    public class GodModeAudit
    {
        [Test, Explicit("Audit: god-mode playthrough of Viridia to M10 and the Dyson milestone")]
        public void GodModeAuditViridia() => Assert.Fail(Environment.NewLine + Audit("Viridia new game"));

        [Test, Explicit("Audit: god-mode playthrough of Mars to M10 and the Dyson milestone")]
        public void GodModeAuditMars() => Assert.Fail(Environment.NewLine + Audit("Mars new game"));

        [Test, Explicit("Audit: what each milestone unlocks, from the game's own unlock tables")]
        public void UnlockTable() => Assert.Fail(Environment.NewLine + string.Join(Environment.NewLine, Enumerable.Range(0, 11).Select(n => $"M{n}: {UnlocksAt(n)}")));

        /// <summary>What the game's unlock tables open at exactly this milestone ("nothing" when none).</summary>
        internal static string UnlocksAt(int n)
        {
            var o = new List<string>();
            foreach (RobotKind k in Enum.GetValues(typeof(RobotKind))) if (RobotTech.UnlockMilestone(k) == n && n > 0) o.Add(k + " robot");
            foreach (RobotModule m in Enum.GetValues(typeof(RobotModule))) if (m != RobotModule.None && RobotTech.UnlockMilestone(m) == n && n > 0) o.Add(RobotTech.ModuleName(m) + " module");
            foreach (Material m in Materials.All) if (RobotTech.UnlockMilestone(m) == n && n > 0) o.Add(m + " (refined)");
            foreach (ComponentKind c in Enum.GetValues(typeof(ComponentKind))) if (RobotTech.ComponentUnlockMilestone(c) == n && n > 0) o.Add(c + " component");
            int tier = PanelTiers.UnlockedAt(n); if (tier >= 0) o.Add(PanelTiers.All[tier].Name + " panels");
            if (n == PlanetSimulation.HighVoltageMilestone) o.Add("high-voltage lines");
            if (n == Tides.BarrageMilestone) o.Add("tidal barrage");
            if (n == PlanetSimulation.AcMilestone) o.Add("AC lines and converters");
            if (n == PlanetSimulation.ReactorMilestone) o.Add("reactor licence");
            if (n == PlanetSimulation.RecyclerMilestone) o.Add("Recycler");
            if (n == RobotTech.ProcessorMilestone) o.Add("processors");
            if (n == RobotTech.AdvancedProcessorMilestone) o.Add("advanced processors");
            if (n > 0 && RobotTech.GroupCapacity(n) > RobotTech.GroupCapacity(n - 1)) o.Add($"robot groups of {RobotTech.GroupCapacity(n)}");
            return o.Count == 0 ? "nothing" : string.Join(", ", o);
        }

        static string Audit(string world)
        {
            var report = new List<string>();
            var (sim, sphere) = BalanceBot.NewGameWorld(world, -1);
            sim.Debug.FreeBuilding = true; sim.Debug.InfiniteMaterials = true; sim.Debug.FastForward = true; sim.Debug.FullBattery = true;   // god mode keeps the store full, so nights never brown out (demand grows only after a day without one)
            int home = sim.BaseTileId;
            List<int> land = BalanceBot.LandByDistance(sim, sphere, home);
            int cursor = 0;
            var reached = Enumerable.Repeat(-1, 11).ToArray();
            var issues = new List<string>();
            var wall = System.Diagnostics.Stopwatch.StartNew();
            int maxDays = int.Parse(Environment.GetEnvironmentVariable("KA_AUDITDAYS") ?? "3000"), day = 0;
            string stuck = null;
            for (; day < maxDays && sim.MilestonesReached < 10; day++)
            {
                // build like a god: power the next tiles out from the base and fill them with the best panels the milestones allow (100 tiles a day at most)
                int touched = 0;
                while (cursor < land.Count && touched < 25 && sim.Colony.AverageGenerationW < 4.0 * Math.Max(sim.DemandW, 1e5) + 1e5)
                {
                    int t = land[cursor];
                    for (int i = 0; i < 16 && !sim.IsPowered(t); i++) BalanceBot.Powered(sim, sphere, t);
                    if (sim.IsPowered(t))
                        for (int s = 0; s < sim.SlotCount(t); s++)
                            if (sim.CanPlace(BuildingType.SolarPanel, t, s)) sim.PlacePanel(t, s, 0.35, Math.PI);
                    cursor++; touched++;
                }
                if (cursor >= land.Count) cursor = 0;   // a new tier: go round again (bigger panels where room is left)
                // batteries: the full-battery switch tops the store up at the start of each step (an hour at god speed), so the store must hold an
                // hour of what the colony is heading for, or every night browns out and demand never grows (the lander's 2 MWh caps it near 1.9 MW)
                int placedBatteries = 0;
                foreach (int t in land.Take(200).Where(sim.IsPowered))
                {
                    if (sim.Grid.Battery.CapacityWh >= 1.5 * Math.Max(sim.Colony.TargetW, sim.DemandW) * 1.0 || placedBatteries >= 60) break;
                    for (int s = 0; s < sim.SlotCount(t) && placedBatteries < 60 && sim.Grid.Battery.CapacityWh < 1.5 * Math.Max(sim.Colony.TargetW, sim.DemandW); s++)
                    {
                        if (!sim.CanPlace(BuildingType.Battery, t, s) && sim.GetBuilding(t, s) == BuildingType.SolarPanel) sim.RemovePanel(t, s);
                        if (sim.PlaceBattery(t, s)) placedBatteries++;
                    }
                }
                sim.WireAllBuildings();   // in the wired grid a building works once it is wired to its tile (what Skip does at landing)
                // thin lines: once high voltage is open, upgrade every plain link between powered tiles (a god's grid: 400 a day at most), freeing a slot
                // by taking a panel down where the tile is full
                if (sim.KnowledgeBlocker(BuildingType.HighVoltageLine) == null && sim.LinesTooThinWarning() != null)
                {
                    int upgraded = 0, failed = 0;
                    var highLinks = new HashSet<(int, int)>(sim.WireLinks().Where(l => l.HighVoltage).Select(l => (Math.Min(l.From, l.To), Math.Max(l.From, l.To))));
                    foreach (var link in sim.WireLinks().Where(l => !l.HighVoltage).ToList())
                    {
                        if (upgraded >= 400) break;
                        if (highLinks.Contains((Math.Min(link.From, link.To), Math.Max(link.From, link.To))) || !sim.IsPowered(link.From) || !sim.IsPowered(link.To)) continue;
                        bool ok = Enumerable.Range(0, sim.SlotCount(link.From)).Any(s => sim.PlaceHighVoltageLine(link.From, s, link.To));
                        if (!ok)
                        {
                            int ps = Enumerable.Range(0, sim.SlotCount(link.From)).FirstOrDefault(i => sim.GetBuilding(link.From, i) == BuildingType.SolarPanel, -1);
                            if (ps >= 0) { sim.RemovePanel(link.From, ps); ok = sim.PlaceHighVoltageLine(link.From, ps, link.To); }
                        }
                        if (ok) { upgraded++; highLinks.Add((Math.Min(link.From, link.To), Math.Max(link.From, link.To))); } else failed++;
                    }
                    if (upgraded == 0 && failed > 0) issues.Add($"d{day}: {failed} plain links could not take a high-voltage line");
                }
                sim.Tick(24.0);
                Check(sim, day, issues);
                for (int m = 1; m <= sim.MilestonesReached && m <= 10; m++)
                    if (reached[m] < 0) { reached[m] = day; issues.AddRange(SaveRoundTrip(sim, world, m)); }
                if (wall.Elapsed.TotalMinutes > double.Parse(Environment.GetEnvironmentVariable("KA_AUDITMIN") ?? "12")) { stuck = $"wall-clock cap at day {day}"; break; }
            }
            int next = sim.MilestonesReached + 1;
            if (sim.MilestonesReached < 10)
                stuck ??= $"day cap {maxDays}";
            report.Add($"{world}: landing {home}, Type I target {sim.TypeITargetW:0.###e0} W, ended day {day}, day-average power {sim.DayAveragePowerW:0.###e0} W, milestones {sim.MilestonesReached}, panels {CountPanels(sim)}, wall {wall.Elapsed.TotalSeconds:0} s");
            // every watt the colony counts flows into the lander tile, and a link between two tiles carries at most one high-voltage line's rating
            // (parallel lines don't add: the edge keeps the larger), so this is the most that can reach the colony from other tiles
            double intake = sphere.Neighbors[home].Length * PlanetSimulation.LineCapacityHighW;
            report.Add($"  lander-tile intake ceiling: {sphere.Neighbors[home].Length} links x {PlanetSimulation.LineCapacityHighW:0.###e0} W = {intake:0.###e0} W; first milestone above it: M{Enumerable.Range(1, 10).FirstOrDefault(m => Kardashev.PowerForMilestone(m, sim.TypeITargetW) > intake)}");
            for (int m = 1; m <= 10; m++)
                report.Add($"  M{m} ({Kardashev.PowerForMilestone(m, sim.TypeITargetW):0.###e0} W): {(reached[m] >= 0 ? "day " + reached[m] : m == next ? "STUCK (" + stuck + "; " + Why(sim) + ")" : "-")} | unlocks: {UnlocksAt(m)}");
            report.Add("  issues: " + (issues.Count == 0 ? "none" : string.Join(" | ", issues.Distinct().Take(30))));
            report.Add("  " + Stellar(sim, world));
            return string.Join(Environment.NewLine, report);
        }

        static int CountPanels(PlanetSimulation sim)
        {
            int n = 0;
            for (int t = 0; t < sim.TileCount; t++) for (int s = 0; s < sim.SlotCount(t); s++) if (sim.GetBuilding(t, s) == BuildingType.SolarPanel) n++;
            return n;
        }

        static string Why(PlanetSimulation sim) =>
            $"thin lines: {sim.LinesTooThinWarning() ?? "none"}; generation {sim.GenerationW:0.###e0} W, demand {sim.DemandW:0.###e0} W, panel tier {PanelTiers.All[sim.PanelTier].Name}";

        static void Check(PlanetSimulation sim, int day, List<string> issues)
        {
            if (double.IsNaN(sim.DayAveragePowerW) || double.IsInfinity(sim.DayAveragePowerW)) issues.Add($"d{day}: day-average power is {sim.DayAveragePowerW}");
            if (double.IsNaN(sim.GenerationW)) issues.Add($"d{day}: generation is NaN");
            foreach (Material m in Materials.All)
            {
                double kg = sim.Materials[m];
                if (double.IsNaN(kg) || kg < -1e-6) issues.Add($"d{day}: {m} stock {kg}");
            }
        }

        /// <summary>Save at this milestone and load into a fresh world of the same planet: the milestone, panels and stock must come back, and a day must run.</summary>
        static IEnumerable<string> SaveRoundTrip(PlanetSimulation sim, string world, int m)
        {
            var found = new List<string>();
            try
            {
                SimulationState state = sim.CaptureState();
                var (again, _) = BalanceBot.NewGameWorld(world, sim.BaseTileId);
                again.RestoreState(state);
                if (again.MilestonesReached != sim.MilestonesReached) found.Add($"M{m} save: milestones {again.MilestonesReached} after load, {sim.MilestonesReached} before");
                if (CountPanels(again) != CountPanels(sim)) found.Add($"M{m} save: panels {CountPanels(again)} after load, {CountPanels(sim)} before");
                foreach (Material mat in Materials.All)
                    if (Math.Abs(again.Materials[mat] - sim.Materials[mat]) > 1e-3 * Math.Max(1.0, Math.Abs(sim.Materials[mat]))) { found.Add($"M{m} save: {mat} {again.Materials[mat]:0.###} after load, {sim.Materials[mat]:0.###} before"); break; }
                again.Tick(24.0);
                if (double.IsNaN(again.DayAveragePowerW)) found.Add($"M{m} save: NaN power a day after loading");
            }
            catch (Exception e) { found.Add($"M{m} save/load threw {e.GetType().Name}: {e.Message}"); }
            return found;
        }

        /// <summary>The stellar stage as GameFlow starts it after planet M10 (StarSystem.FromPlanet with the planet's Type I target), stepped to the Dyson milestone.</summary>
        static string Stellar(PlanetSimulation sim, string world)
        {
            try
            {
                var stage = new StellarStage(StarSystem.FromPlanet(BalanceBot.NewGameRecord(world.StartsWith("Mars", StringComparison.Ordinal) ? "mars" : "viridia").ToSolarParams(), sim.TypeITargetW));
                var marks = new List<string>(); int seen = stage.StageMilestones;
                double years = 0.0;
                while (!stage.DysonReached && years < 1000.0)
                {
                    stage.Step(StellarStage.StepYears); years += StellarStage.StepYears;
                    if (double.IsNaN(stage.CapturedShare)) return $"stellar: NaN captured share at year {years:0.0}";
                    if (stage.StageMilestones > seen) { seen = stage.StageMilestones; marks.Add($"S{seen} y{years:0.0}"); }
                }
                return $"stellar: {(stage.DysonReached ? $"Dyson milestone at year {years:0.0}" : "no Dyson milestone in 1000 years")}; stage milestones {(marks.Count == 0 ? "none" : string.Join(", ", marks))}";
            }
            catch (Exception e) { return $"stellar: threw {e.GetType().Name}: {e.Message}"; }
        }
    }
}
