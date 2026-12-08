using System;
using System.Collections.Generic;
using System.Linq;
using KardashevAscent.Simulation.Civilization;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>
    /// A scripted player for balance passes (docs/development/balance-findings.md). It lands the way the tutorial does, mines,
    /// builds forward chargers toward copper and lithium, orders robots, and adds panels and batteries as the colony grows,
    /// then prints a timeline. Not a regression test: explicit, run it by name when tuning numbers:
    /// <c>dotnet test tools/simtests/SimTests.csproj --filter "Name=Timeline" -- NUnit.Where="" --logger "console;verbosity=detailed"</c>
    /// (the timeline is the failure message, so a plain run shows it too).
    /// </summary>
    public class BalanceBot
    {
        static readonly Material[] Mined = { Material.Rock, Material.Iron, Material.Copper, Material.Lithium };

        [Test, Explicit("Balance tool: prints a timeline of a scripted colony")]
        public void Timeline()
        {
            Assert.Fail("\n" + Run("Earth-like", new PlanetSolarParams(SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
                                               282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0), 700, true));
        }

        /// <summary>
        /// The progression bot (B6): the scripted colony must reach milestone 1 and then milestone 2 within two game years on an Earth-like and a Mars-like world.
        /// Explicit while it is slow. It fails today: the report names the milestone days or the first blockers. Do not loosen physics or cited figures to make it pass.
        /// </summary>
        [Test, Explicit("Progression regression: milestones 1 and 2 within two game years, Earth-like and Mars-like")]
        public void ProgressionReachesMilestoneTwo()
        {
            double au = SolarConstants.AstronomicalUnit, lum = SolarConstants.SolarLuminosity;
            string earth = Run("Viridia (Earth-like)", new PlanetSolarParams(lum, au, 0.0167, 23.44 * Math.PI / 180.0, 282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0), 730, false);
            string mars = Run("Mars-like", new PlanetSolarParams(lum, 1.524 * au, 0.0934, 25.19 * Math.PI / 180.0, 336.0 * Math.PI / 180.0, 24.66, 686.98 * 24.0, 0.25, 0.3, -60.0), 730, false);
            bool ok = earth.Contains("M2 day ") && !earth.Contains("M2 day never") && mars.Contains("M2 day ") && !mars.Contains("M2 day never");
            Assert.IsTrue(ok, "\n" + earth + "\n" + mars);
        }

        /// <summary>No robot is stuck "Travelling": over 60 days of the scripted colony none travels continuously for more than 96 hours (a leg is 4 to 8 hours; a haul crosses a few).</summary>
        [Test]
        public void NoRobotStaysTravellingLongerThanAPlannedTripPlusAMargin()
        {
            double au = SolarConstants.AstronomicalUnit, lum = SolarConstants.SolarLuminosity;
            string v = Run("Viridia", new PlanetSolarParams(lum, au, 0.0167, 23.44 * Math.PI / 180.0, 282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0), 60, false);
            var m = System.Text.RegularExpressions.Regex.Match(v, @"longest continuous travel (\d+) h");
            Assert.IsTrue(m.Success, v);
            Assert.Less(int.Parse(m.Groups[1].Value), 97, v);
        }

        /// <summary>KI-46 for every outdoor task (found by the progression bot): on a -60 C world no robot may set out on a build or mining trip its cold battery and heater cannot bring it back from.</summary>
        [Test]
        public void ColdWorld_RobotsAreNotSentOnTripsTheyCannotReturnFrom()
        {
            double au = SolarConstants.AstronomicalUnit, lum = SolarConstants.SolarLuminosity;
            string mars = Run("Mars-like", new PlanetSolarParams(lum, 1.524 * au, 0.0934, 25.19 * Math.PI / 180.0, 336.0 * Math.PI / 180.0, 24.66, 686.98 * 24.0, 0.25, 0.3, -60.0), 20, false);
            StringAssert.DoesNotContain("Deaths:", mars);
        }

        /// <summary>Milestone 2 on Viridia over five game years (rule: the budget for the second milestone), with panel fields laid out by cable where copper allows.</summary>
        [Test, Explicit("Balance tool: five game years on the Earth-like world, for milestone 2")]
        public void FiveYearsToMilestoneTwo()
        {
            double au = SolarConstants.AstronomicalUnit, lum = SolarConstants.SolarLuminosity;
            YearlyTable = true; yearlyOut.Clear();
            string vr = Run("Viridia, 5 years", new PlanetSolarParams(lum, au, 0.0167, 23.44 * Math.PI / 180.0, 282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0), StallProbeDays > 0 ? StallProbeDays + 1 : 1826, false);
            YearlyTable = false;
            Assert.Fail("\n" + vr + Environment.NewLine + "YEARLY" + Environment.NewLine + string.Join(Environment.NewLine, yearlyOut) + Environment.NewLine + "PROBE" + Environment.NewLine + string.Join(Environment.NewLine, haulTrace));
        }

        [Test, Explicit("Balance tool: the Earth-like colony for 140 days, to see the high-voltage trunk order get built")]
        public void ViridiaHvShort()
        {
            double au = SolarConstants.AstronomicalUnit, lum = SolarConstants.SolarLuminosity;
            string vr = Run("Viridia", new PlanetSolarParams(lum, au, 0.0167, 23.44 * Math.PI / 180.0, 282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0), 140, false);
            Assert.Fail(Environment.NewLine + vr + Environment.NewLine + string.Join(Environment.NewLine, haulTrace.Select(x => x.Length > 160 ? x.Substring(0, 160) : x)));
        }

        [Test, Explicit("Balance tool: 60 days of the Earth-like colony with the diagnostics")]
        public void ViridiaShort()
        {
            double au = SolarConstants.AstronomicalUnit, lum = SolarConstants.SolarLuminosity;
            Assert.Fail("\n" + Run("Viridia", new PlanetSolarParams(lum, au, 0.0167, 23.44 * Math.PI / 180.0, 282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0), 400, false));
        }

        [Test, Explicit("Balance tool: trace of robots 2 and 3 on the Mars-like world for 12 days")]
        public void MarsDeathTrace()
        {
            double au = SolarConstants.AstronomicalUnit, lum = SolarConstants.SolarLuminosity;
            Assert.Fail("\n" + Run("Mars-trace", new PlanetSolarParams(lum, 1.524 * au, 0.0934, 25.19 * Math.PI / 180.0, 336.0 * Math.PI / 180.0, 24.66, 686.98 * 24.0, 0.25, 0.3, -60.0), 12, false));
        }

        [Test, Explicit("Balance tool: the Mars-like colony's timeline")]
        public void MarsTimeline()
        {
            double au = SolarConstants.AstronomicalUnit, lum = SolarConstants.SolarLuminosity;
            Assert.Fail("\n" + Run("Mars-like", new PlanetSolarParams(lum, 1.524 * au, 0.0934, 25.19 * Math.PI / 180.0, 336.0 * Math.PI / 180.0, 24.66, 686.98 * 24.0, 0.25, 0.3, -60.0), 120, true));
        }

        /// <summary>B4: a two-year run on three planet types; reports deposits used up, rock moved and the energy share mining takes. Report, not tuned.</summary>
        [Test, Explicit("Balance tool: depletion and mining energy across planet types")]
        public void DepletionByPlanetType()
        {
            double au = SolarConstants.AstronomicalUnit, lum = SolarConstants.SolarLuminosity;
            var report = new System.Text.StringBuilder();
            report.AppendLine(Run("Earth-like", new PlanetSolarParams(lum, au, 0.0167, 23.44 * Math.PI / 180.0, 282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0), 730, false));
            report.AppendLine(Run("Mars-like (cold, far)", new PlanetSolarParams(lum, 1.524 * au, 0.0934, 25.19 * Math.PI / 180.0, 336.0 * Math.PI / 180.0, 24.66, 686.98 * 24.0, 0.25, 0.3, -60.0), 730, false));
            report.AppendLine(Run("Hot (close)", new PlanetSolarParams(lum, 0.8 * au, 0.0167, 10.0 * Math.PI / 180.0, 282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0 * 0.51, 0.3, 0.3, 45.0), 730, false));
            Assert.Fail("\n" + report);
        }

        [Test, Explicit("Balance tool: why can a refinery not be placed next to the base workshop")]
        public void RefineryPlacementProbe()
        {
            double au = SolarConstants.AstronomicalUnit, lum = SolarConstants.SolarLuminosity;
            var planet = new PlanetSolarParams(lum, 1.524 * au, 0.0934, 25.19 * Math.PI / 180.0, 336.0 * Math.PI / 180.0, 24.66, 686.98 * 24.0, 0.25, 0.3, -60.0);
            var sphere = HexSphere.Create(12); var surface = PlanetSurface.Generate(sphere, new SurfaceSettings(7));
            var sim = new PlanetSimulation(sphere, surface, planet) { WiredGrid = true, LogisticsEnabled = true, PlanetId = PlanetIdFor("Mars-like") };
            int home = sim.BaseTileId; sim.PlaceWorkshop(home, 8);
            var lines = new List<string> { $"slots {sim.SlotCount(home)}" };
            for (int sl = 0; sl < sim.SlotCount(home); sl++) lines.Add($"slot {sl}: building {sim.GetBuilding(home, sl)}, blocker '{sim.RefineryBlocker(BuildingType.AluminaPlant, home, sl)}'");
            Assert.Fail(Environment.NewLine + string.Join(Environment.NewLine, lines));
        }

        [Test, Explicit("Balance tool: Viridia for two game years; with KA_PROFILE=1 prints wall time per game year after milestone 2 and the top parts of the step")]
        public void ViridiaTwoYears()
        {
            double au = SolarConstants.AstronomicalUnit, lum = SolarConstants.SolarLuminosity;
            Assert.Fail(Environment.NewLine + Run("Viridia 2y", new PlanetSolarParams(lum, au, 0.0167, 23.44 * Math.PI / 180.0, 282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0), 730, false));
        }

        /// <summary>Bot log line, capped: a line over 4,000 characters is cut with its full length noted, and the log stops growing at 50 million characters
        /// (a ten-year Viridia run on 2026-12-01 overflowed the log's maximum length at the end of the run).</summary>
        static void LogLine(System.Text.StringBuilder sb, string line)
        {
            if (line.Length > 4000) { Console.WriteLine($"BOT LOG LINE CUT: {line.Length} chars: {line.Substring(0, 200)}"); line = line.Substring(0, 4000) + $" ...[cut: {line.Length} chars]"; }
            if (sb.Length < 50_000_000) sb.AppendLine(line);
        }

        static bool StallStop = Environment.GetEnvironmentVariable("KA_STALLSTOP") == "1";
        static bool AluGate;   // cold worlds only (Mars needs it: without it milestone 2 never comes; it broke Viridia M1): aluminium counts as copper in the order gates, aluminium rule after 5 days. KA_ALUGATE=1/0 forces it
        static int AluDays = 10;
        /// <summary>True when the bot has no way to mine this ore: no deposit tile, or the tile it picked is out of reach or cannot be hauled home.</summary>
        static bool OreOutOfReach(PlanetSimulation sim, Dictionary<Material, int> target, Material m)
            => target.TryGetValue(m, out int t) && (t <= 0 || sim.WorkReachProblem(t) != null || sim.MiningWarning(t, m) != null);

        static bool BacklogRule => Environment.GetEnvironmentVariable("KA_BL") != "0";

        /// <summary>A Robot Workshop and an electrolysis cell touching a workshop on this tile, or null (nothing is left behind).</summary>
        static (int Shop, int Cell)? PlaceShopAndCell(PlanetSimulation sim, int tile)
        {
            int tries = 0;
            for (int ws = 0; ws < sim.SlotCount(tile) && tries < 6; ws++)
            {
                if (!sim.CanPlace(BuildingType.Workshop, tile, ws) || !sim.PlaceWorkshop(tile, ws)) continue;
                tries++;
                for (int sl = 0; sl < sim.SlotCount(tile); sl++)
                    if (sim.RefineryBlocker(BuildingType.Electrolyser, tile, sl) == null && sim.PlaceRefinery(BuildingType.Electrolyser, tile, sl)) return (ws, sl);
                sim.OrderSalvage(tile, ws);
            }
            return null;
        }

        sealed class BotWire { public int Tile, Site, Ordered, Pieces, Powered = -1, ChargerSlot = -1, Done = -1; public double Copper; public string Note = "open"; }

        static double CopperEq(MaterialBill bill) => bill[Material.Copper] + bill[Material.Aluminium] / KardashevAscent.Simulation.Resources.StandIns.AluminiumPerCopperKg;

        /// <summary>The copper the next batch of panels takes: as many as the bot keeps queued (3 and one per robot; [bot rule]).</summary>
        static double PanelBatchCopper(PlanetSimulation sim) => (3 + sim.Workforce.Robots.Count) * CopperEq(sim.BillToBuild(BuildingType.SolarPanel));

        /// <summary>Pieces of power line between the grid and this tile (the shortest way over land), or 0 with no way.</summary>
        static int LinePieces(PlanetSimulation sim, HexSphere sphere, int tile)
        {
            var seen = new HashSet<int> { tile }; var edge = new List<int> { tile };
            for (int d = 1; edge.Count > 0 && d <= 12; d++)
            {
                var next = new List<int>();
                foreach (int a in edge)
                    foreach (int nb in sphere.Neighbors[a])
                        if (!sim.GetTile(nb).IsWater && seen.Add(nb)) { if (sim.IsPowered(nb)) return d; next.Add(nb); }
                edge = next;
            }
            return 0;
        }

        static double naMadeKg;
        static bool SodiumRule => Environment.GetEnvironmentVariable("KA_NA") != "0";
        static bool PowerLineRule => Environment.GetEnvironmentVariable("KA_PL") != "0";

        static double Cu(PlanetSimulation sim) => sim.Materials[Material.Copper] + (AluGate ? sim.Materials[Material.Aluminium] / KardashevAscent.Simulation.Resources.StandIns.AluminiumPerCopperKg : 0.0);
        static bool ProfileOn = Environment.GetEnvironmentVariable("KA_PROFILE") == "1";
        static System.Diagnostics.Stopwatch profWatch; static int profStartHour;
        static string ProfileReport(int endHour)
        {
            if (profWatch == null) return "no profile (milestone 2 not reached)";
            double years = (endHour - profStartHour) / 8766.0, wall = profWatch.Elapsed.TotalSeconds;
            return $"PROFILE after milestone 2: {years:0.00} game years in {wall:0} s wall = {wall / Math.Max(1e-9, years):0} s per game year; " + string.Join(", ", SimProfile.Seconds().Take(8).Select(kv => $"{kv.Key} {kv.Value:0.0} s"));
        }
        /// <summary>Expansion (KA_EXPAND, on unless 0): panels and batteries on every powered tile in reach (not only the 12 nearest), and the next line goes to the nearest open tile robots can work on, one line at a time.</summary>
        static bool Expand = Environment.GetEnvironmentVariable("KA_EXPAND") != "0";
        /// <summary>Grid pacing and post room (KA_GRID, on unless 0): up to 6 HV lines in flight, every link at 70 % of a plain line or more is upgraded, most loaded first, and panels/batteries leave 1 slot free on every wired tile for its HV post.</summary>
        static bool GridPace = Environment.GetEnvironmentVariable("KA_GRID") != "0";
        static int HvInFlight => GridPace ? 6 : 2;
        static bool FreeSlotRule => Environment.GetEnvironmentVariable("KA_POST") == "1" || Environment.GetEnvironmentVariable("KA_FREE") == "1";   // post room: off unless KA_POST=1 (on Viridia it cost 20 % of the panels)
        static bool AluminiumRule = Environment.GetEnvironmentVariable("KA_ALU") != "0";
        static double aluMadeKg;
        static bool DawnRule = Environment.GetEnvironmentVariable("KA_DAWN") != "0";
        const double DawnLowShare = 0.20;
        /// <summary>Hauler upgrades (KA_UPGRADE=0 turns it off): when ReachAdviceFor says a target needs an upgrade, up to four haul-capable robots get a Battery module and an Insulation wrap at the Workshop (the real Fit jobs).</summary>
        static bool UpgradeRule = Environment.GetEnvironmentVariable("KA_UPGRADE") != "0";
        /// <summary>Chargers near work from the NEXT STEP line (KA_NEARCHG=0 turns it off for the A/B).</summary>
        static bool NearChargerRule = Environment.GetEnvironmentVariable("KA_NEARCHG") != "0";
        static bool YearlyTable = Environment.GetEnvironmentVariable("KA_YEARLY") == "1";

        /// <summary>One year of bot-run numbers for the yearly table.</summary>
        sealed class YearAcc
        {
            readonly Dictionary<string, int> copperTask = new Dictionary<string, int>(); int n, refOn; double refW, gen, used, curt; readonly List<double> dawn = new List<double>(); readonly Dictionary<string, int> robotSteps = new Dictionary<string, int>(); int robotN;
            public void Step(PlanetSimulation sim, ref bool wasDay)
            {
                n++; refW += sim.RefineryPowerW; if (sim.RefineryPowerW > 0.0) refOn++; gen += sim.GenerationW; used += sim.DayAveragePowerW; curt += sim.CurtailedW;
                if (sim.IsDayAtBase && !wasDay) dawn.Add(sim.BatteryStoredWh / Math.Max(1.0, sim.BatteryCapacityWh));
                wasDay = sim.IsDayAtBase;
                foreach (var q in sim.Workforce.Tasks.Open.Where(q => q.Task.Kind == TaskKind.Mine && q.Task.Slot == (int)Material.Copper))
                { string rs = q.State + " " + (q.Reason ?? ""); if (rs.Length > 90) rs = rs.Substring(0, 90); copperTask[rs] = (copperTask.TryGetValue(rs, out int cc) ? cc : 0) + 1; }
                foreach (var r in sim.Workforce.Robots)
                {
                    string k = r.Activity == RobotActivity.Charging ? (r.WarmingUp ? "charging:warming-battery" : r.LastChargeW > 1.0 ? "charging:taking-power" : r.IsTravelling && r.Facility.HasValue ? "charging:driving-to-charger" : "charging:no-power(queue/full)") + (r.Sheltered ? "" : "/outdoors") : r.Task.HasValue ? (r.Task.Value.Kind == TaskKind.Mine ? "mine-" + (Material)r.Task.Value.Slot : r.Task.Value.Kind.ToString().ToLower()) : r.State == RobotState.Returning ? "returning" : "idle";
                    robotSteps[k] = (robotSteps.TryGetValue(k, out int c) ? c : 0) + 1; robotN++;
                }
            }
            public string Row(PlanetSimulation sim, int day)
            {
                int built = 0, ordered = 0, hv = 0, stations = 0, bays = 0;
                for (int qt = 0; qt < sim.TileCount; qt++) for (int qs = 0; qs < sim.SlotCount(qt); qs++)
                {
                    var b = sim.GetBuilding(qt, qs); if (b == BuildingType.None) continue; bool uc = sim.IsUnderConstruction(qt, qs);
                    if (b == BuildingType.SolarPanel) { if (uc) ordered++; else built++; }
                    if (b == BuildingType.HighVoltageLine && !uc) hv++;
                    if (b == BuildingType.ChargingStation && !uc) stations++;
                }
                for (int qt = 0; qt < sim.TileCount; qt++) if (sim.HasChargingBay(qt)) bays++;
                string robots = string.Join(" ", robotSteps.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {100.0 * kv.Value / Math.Max(1, robotN):0}%"));
                string grid = $" | UPGRADED {sim.Workforce.Robots.Count(r => r.Has(RobotModule.BigBattery) && r.Has(RobotModule.ThermalInsulation))} | GRID: generation {sim.GenerationW / 1e6:0} MW, thin {sim.ThinLinesMeanW / 1e6:0} MW (share {sim.ThinLinesShare:0.00}), HV built {hv} in flight {sim.WireLinks().Count(q => q.HighVoltage && !q.Built)}, panels salvaged for posts {hvSalvaged}";
                return $"day {day}: panels built {built}, ordered not built {ordered}, HV lines {hv}, charging stations {stations}, tiles with bays {bays}; gen {gen / n / 1e6:0.0} MW, used {used / n / 1e6:0.0} MW, curtailed {curt / n / 1e6:0.0} MW, battery at dawn {(dawn.Count > 0 ? dawn.Average() * 100.0 : double.NaN):0} % of {sim.BatteryCapacityWh / 1e6:0} MWh; stock Cu {sim.Materials[Material.Copper]:0} Al {sim.Materials[Material.Aluminium]:0} Rock {sim.Materials[Material.Rock]:0} Fe {sim.Materials[Material.Iron]:0} kg; robots ({sim.Workforce.Robots.Count}): {robots}; refinery {refW / n / 1e3:0.0} kW mean, running {100.0 * refOn / n:0} % of the time, aluminium made so far {aluMadeKg:0} kg, plants {sim.RefineryCount(RefineryKind.AluminaPlant)}+{sim.RefineryCount(RefineryKind.Electrolyser)}; copper mining task (steps): {string.Join(" / ", copperTask.OrderByDescending(kv => kv.Value).Take(3).Select(kv => kv.Value + "x " + kv.Key))}" + grid;
            }
        }

        [Test, Explicit("Balance tool: Mars-like for five game years with a yearly table")]
        public void MarsFiveYears()
        {
            double au = SolarConstants.AstronomicalUnit, lum = SolarConstants.SolarLuminosity;
            YearlyTable = true; yearlyOut.Clear();
            string r = Run("Mars-like 5y", new PlanetSolarParams(lum, 1.524 * au, 0.0934, 25.19 * Math.PI / 180.0, 336.0 * Math.PI / 180.0, 24.66, 686.98 * 24.0, 0.25, 0.3, -60.0), StallProbeDays > 0 ? StallProbeDays + 1 : 1826, false);
            YearlyTable = false;
            Assert.Fail(Environment.NewLine + r + Environment.NewLine + "YEARLY" + Environment.NewLine + string.Join(Environment.NewLine, yearlyOut) + Environment.NewLine + "PROBE" + Environment.NewLine + string.Join(Environment.NewLine, haulTrace));
        }

        [Test, Explicit("Balance tool: two years of Viridia with every remembered range answer checked against a fresh one")]
        public void ViridiaTwoYearsSelfCheck()
        {
            KardashevAscent.Simulation.Robots.Workforce.SelfCheckMemos = true;
            try { ViridiaTwoYears(); }
            finally { KardashevAscent.Simulation.Robots.Workforce.SelfCheckMemos = false; }
        }

        // Two-year baseline (2026-12-04): Viridia M1 46 / M2 235; Mars M1 17 / M2 106, 677 panels. Limits: Viridia M1 <= 56, M2 <= 288; Mars M1 <= 42, M2 <= 558.
        // It moved from 42/218 and 29/164 because the bot worlds got their planet ids (estimate skews, Mars's MOLA relief) and Mars its own gravity: the old
        // Mars figures came from a Mars with Earth gravity. Worlds built from the whole planet records do not reach these limits (not yet looked into).
        [Test, Explicit("Balance tool: Mars-like for two game years with a yearly table")]
        public void MarsTwoYears()
        {
            double au = SolarConstants.AstronomicalUnit, lum = SolarConstants.SolarLuminosity;
            YearlyTable = true; yearlyOut.Clear();
            string r = Run("Mars-like 2y", new PlanetSolarParams(lum, 1.524 * au, 0.0934, 25.19 * Math.PI / 180.0, 336.0 * Math.PI / 180.0, 24.66, 686.98 * 24.0, 0.25, 0.3, -60.0), StallProbeDays > 0 ? StallProbeDays + 1 : 730, false);
            YearlyTable = false;
            Assert.Fail(Environment.NewLine + r + Environment.NewLine + "YEARLY" + Environment.NewLine + string.Join(Environment.NewLine, yearlyOut) + Environment.NewLine + "PROBE" + Environment.NewLine + string.Join(Environment.NewLine, haulTrace));
        }

        static readonly List<string> yearlyOut = new List<string>();
        static int StallProbeDays = int.Parse(Environment.GetEnvironmentVariable("KA_PROBE") ?? "0");

        static bool TraceHauls = Environment.GetEnvironmentVariable("KA_TRACE") == "1";
        static readonly List<string> haulTrace = new List<string>();

        [Test, Explicit("Balance tool: Mars-like for 60 days with a daily haul-order trace")]
        public void MarsHaulTrace()
        {
            double au = SolarConstants.AstronomicalUnit, lum = SolarConstants.SolarLuminosity;
            TraceHauls = true; haulTrace.Clear();
            string r = Run("Mars-like", new PlanetSolarParams(lum, 1.524 * au, 0.0934, 25.19 * Math.PI / 180.0, 336.0 * Math.PI / 180.0, 24.66, 686.98 * 24.0, 0.25, 0.3, -60.0), 60, false);
            TraceHauls = false;
            Assert.Fail(Environment.NewLine + r.Substring(0, Math.Min(r.Length, 600)) + Environment.NewLine + "HAUL TRACE" + Environment.NewLine + string.Join(Environment.NewLine, haulTrace));
        }

        /// <summary>
        /// The id a real game gives the planet a bot world stands for (data/planets.json): without it the world counts as unmapped and carries doubts a real mission there never has (2026-12-04).
        /// "hot" is made up on purpose: an unmapped world. A new bot world must be named here.
        /// </summary>
        static string PlanetIdFor(string world) =>
            world.StartsWith("Viridia", StringComparison.Ordinal) ? "viridia"
            : world.StartsWith("Mars", StringComparison.Ordinal) ? "mars"
            : world.StartsWith("Earth", StringComparison.Ordinal) ? "earth"
            : world.StartsWith("Hot", StringComparison.Ordinal) ? "hot"
            : throw new AssertionException($"bot world '{world}' has no PlanetId: add it to PlanetIdFor");

        [Test]
        public void EveryBotWorld_HasAPlanetId()
        {
            string source = System.IO.File.ReadAllText(SourcePath());
            var names = System.Text.RegularExpressions.Regex.Matches(source, @"Run\(""([^""]+)"", new PlanetSolarParams").Cast<System.Text.RegularExpressions.Match>().Select(m => m.Groups[1].Value).ToList();
            Assert.Greater(names.Count, 10, "the bot's runs were found");
            foreach (string world in names) Assert.IsNotEmpty(PlanetIdFor(world), world);
            Assert.AreEqual(System.Text.RegularExpressions.Regex.Matches(source, @"new PlanetSimulation\(").Count, System.Text.RegularExpressions.Regex.Matches(source, @"PlanetId = PlanetIdFor\(").Count, "every colony the bot builds is given an id");
        }

        static string SourcePath([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;

        /// <summary>The gravity a bot world is given, m/s2: Mars's own (NASA NSSDC Mars Fact Sheet, rounded as 3.72); 0 keeps the standard gravity.</summary>
        static double GravityFor(string planetId) => planetId == "mars" ? 3.72 : 0.0;

        [Test]
        public void TheBotsMars_HasMarsGravity_ForClimbingAndRoutes()
        {
            var sphere = HexSphere.Create(12);
            var sim = new PlanetSimulation(sphere, PlanetSurface.Generate(sphere, new SurfaceSettings(7)),
                new PlanetSolarParams(SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 0.4, 4.9, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0)) { PlanetId = PlanetIdFor("Mars-like") };
            Assert.AreEqual(PlanetSimulation.StandardGravityMs2, sim.SurfaceGravityMs2, 1e-9, "unchanged by default");
            sim.InitialGravityMs2 = GravityFor("mars");
            Assert.AreEqual(3.72, sim.SurfaceGravityMs2, 1e-9);
            Assert.AreEqual(3.72, sim.Routes.GravityMs2, 1e-9);
        }

        /// <summary>Where the colony's lithium came from by now, and how many buildings have sodium cells instead (report only).</summary>
        static string LithiumLine(PlanetSimulation sim)
        {
            var hops = new Dictionary<int, int> { { sim.BaseTileId, 0 } };
            var queue = new Queue<int>(); queue.Enqueue(sim.BaseTileId);
            while (queue.Count > 0) { int t = queue.Dequeue(); foreach (int n in sim.Sphere.Neighbors[t]) if (!hops.ContainsKey(n)) { hops[n] = hops[t] + 1; queue.Enqueue(n); } }
            string from = string.Join(", ", sim.MinedByOreTile.Where(kv => kv.Key.Material == Material.Lithium).OrderByDescending(kv => kv.Value).Select(kv => $"tile {kv.Key.Tile} ({hops[kv.Key.Tile]} tiles out) {kv.Value:0} kg"));
            int sodium = 0;
            for (int t = 0; t < sim.TileCount; t++) for (int s = 0; s < sim.SlotCount(t); s++) if (sim.GetBuilding(t, s) != BuildingType.None && (sim.StandInsAt(t, s) & StandIn.SodiumForLithium) != 0) sodium++;
            return $" | LITHIUM mined: {(from.Length > 0 ? from : "none")}; buildings with sodium cells {sodium}";
        }

        /// <summary>The report once counted deaths from the operations log, which drops old entries: a loss on Mars day 795 read as "destroyed 0" after five years (2026-12-04).</summary>
        [Test]
        public void TheReport_CountsDeadRobots_FromTheSimulationsCounter_NotTheLog()
        {
            string text = System.IO.File.ReadAllText(SourcePath());
            StringAssert.Contains("robots destroyed {sim.RobotsDestroyed}", text);
            StringAssert.DoesNotContain("robots destroyed {sim." + "OperationsLog", text);
        }

        /// <summary>
        /// The planet record a real new game loads (Assets/_Project/Data/Planets/viridia.asset and mars.asset, from planets.json;
        /// <see cref="NewGameRecords_MatchThePlanetAssets"/> keeps them in step).
        /// </summary>
        internal static PlanetRecord NewGameRecord(string id)
        {
            bool mars = id == "mars";
            if (!mars && id != "viridia") throw new AssertionException($"no new-game record for '{id}': add it to NewGameRecord");
            var r = new PlanetRecord { id = id, displayName = mars ? "Mars" : "Viridia" };
            r.solar.luminosityW = 3.828e26; r.solar.semiMajorAxisM = mars ? 227956038589.6944 : 149597870700.0; r.solar.eccentricity = mars ? 0.0935 : 0.0167;
            r.solar.yearLengthHours = mars ? 16487.52 : 8766.144; r.solar.dayLengthHours = mars ? 24.6597 : 24.0; r.solar.obliquityDeg = mars ? 25.19 : 23.44;
            r.solar.perihelionLongitudeDeg = mars ? 250.87 : 282.94; r.solar.opticalDepth = mars ? 0.5 : 0.32; r.solar.surfacePressureEarth = mars ? 0.00628 : 1.0;
            r.solar.diffuseK = 0.3; r.solar.airTemperatureC = mars ? -59.0 : 25.0;
            r.star.teffK = 5772.0; r.star.count = 1;
            r.planet.radiusM = mars ? 3393149.2 : 6378100.0; r.planet.massKg = mars ? 6.390254e23 : 5.9722e24; r.planet.surfaceGravityMs2 = mars ? 3.7044004790761145 : 9.79845085224335;
            r.planet.bondAlbedo = mars ? 0.25 : 0.306;
            r.flags.clouds = mars ? "none" : "earth"; r.flags.surface = "rocky";
            r.look.terrainSeed = mars ? 1964534311 : 7; r.look.water = mars ? "none" : "liquid"; r.look.oceanFraction = mars ? 0.33 : 0.62;
            r.chemistry.metallicityDex = 0.0; r.chemistry.ironMassFraction = 0.32; r.chemistry.ancientWater = mars;
            return r;
        }

        /// <summary>
        /// The world a real new game builds (SimulationRunner.CreateSimulation): the planet's record on the frequency-24 sphere (PlanetView), wired,
        /// with logistics and the starter rulebook. Landing -1 is the game's own pick.
        /// </summary>
        internal static (PlanetSimulation Sim, HexSphere Sphere) NewGameWorld(string world, int landing)
        {
            var record = NewGameRecord(PlanetIdFor(world));
            var sphere = HexSphere.Create(24);
            var surface = PlanetSurface.Generate(sphere, record.ToSurfaceSettings());
            var sim = new PlanetSimulation(sphere, surface, record, landing) { WiredGrid = true, LogisticsEnabled = true, PlanetId = PlanetIdFor(world) };
            sim.InstallStarterRulebook();
            return (sim, sphere);
        }

        // ===== YARDSTICK (director 2026-12-08) =====
        // The balance yardstick is real new games: NewGameWorld (record-built world, starter rulebook), three landings a planet, two game years each.
        // tools/simtests/yardstick.sh runs all six side by side and checks the limits below (it reads the YARDSTICK-LIMIT lines).
        // Rules [rule]:
        //  1. A planet's limit = max(median x 1.25, median + 14 days) of its three landings, rounded up to a whole day, set separately for M1 and M2.
        //  2. Hard floor: every landing reaches M1 inside the two years; a stall fails the yardstick whatever the median.
        //  3. A landing that never reaches M2 counts as "never" (sorts last); if two of a planet's three never reach M2 it has no M2 limit yet,
        //     which is reported and becomes the next balance task.
        //  4. Six runs take ~30 min on a desktop (1805 is the slow one; the rest 4-8 min), over the ~20 min CI budget: CI keeps
        //     ViridiaTwoYears/MarsTwoYears as smoke checks, and yardstick.sh is run locally before merging any sim or balance PR, medians in the PR body.
        //  5. The limits and these rules live here only.
        //  6. The weather follows the terrain seed. A real game uses the planet record's seed, and so does the yardstick. KA_TSEED is a weather-variation
        //     probe, not a real game: on Mars 1562, seed 7 brings an early regional storm (robots shelter, mining stops, M1 day 160), while the record's seed brings none (M1 day 8).
        //     1562 is storm-sensitive; M1 day 8-160 across weather seeds (storm probe 2026-12-08: 4595 M1 50-61, 2809 M1 7 on seeds rec/7/11/13/23; no stalls, no rule change).
        // Measured 2026-12-08 on bot/newgame-yardstick f2cb158 (main 07b9aba + this bot), milestone days:
        //   Viridia 1442 M1 68 M2 413 | 1805 M1 138 M2 437 | 5265 M1 157 M2 460 -> median M1 138, M2 437
        //   Mars    4595 M1 52 M2 133 | 1562 M1 8  M2 192 | 2809 M1 7   M2 71  -> median M1 8,   M2 133
        // YARDSTICK-LIMIT Viridia M1 173
        // YARDSTICK-LIMIT Viridia M2 547
        // YARDSTICK-LIMIT Mars M1 22
        // YARDSTICK-LIMIT Mars M2 167
        /// <summary>The yardstick's landings, three a planet (director 2026-12-08): the balance yardstick is the median of these real new games. -1 = the game's default landing (Mars: 4595).</summary>
        static readonly (string World, int Landing)[] YardstickLandings =
            { ("Viridia new game", 1442), ("Viridia new game", 1805), ("Viridia new game", 5265), ("Mars new game", -1), ("Mars new game", 1562), ("Mars new game", 2809) };

        /// <summary>
        /// One yardstick run: a real new game for two game years (KA_DAYS shortens it). Run all six at once with tools/simtests/yardstick.sh, which prints the medians.
        /// The plain ViridiaTwoYears/MarsTwoYears worlds have no starter rulebook, so they missed the cut-off call-in loop that stalled landing 1442 (2026-12-08).
        /// </summary>
        [Explicit("Yardstick: a real new game (record-built world, starter rulebook) at one landing; the yardstick is the median of a planet's three")]
        [TestCase(0), TestCase(1), TestCase(2), TestCase(3), TestCase(4), TestCase(5)]
        public void NewGameYardstick(int index)
        {
            var (world, landing) = YardstickLandings[index];
            YearlyTable = true; yearlyOut.Clear();
            string r = Run(world, NewGameRecord(PlanetIdFor(world)).ToSolarParams(), int.Parse(Environment.GetEnvironmentVariable("KA_DAYS") ?? "730"), false, true, landing);
            YearlyTable = false;
            Assert.Fail(Environment.NewLine + r + Environment.NewLine + "YEARLY" + Environment.NewLine + string.Join(Environment.NewLine, yearlyOut));
        }

        [Test]
        public void EveryYardstickRun_IsARealNewGame_WithTheStarterRulebook()
        {
            foreach (var (world, landing) in YardstickLandings.GroupBy(l => l.World).Select(g => g.Last()))
            {
                var (sim, sphere) = NewGameWorld(world, landing);
                Assert.AreEqual(HexSphere.Create(24).TileCount, sphere.TileCount, $"{world}: the game's sphere (PlanetView frequency 24)");
                Assert.AreEqual(landing, sim.BaseTileId, $"{world}: lands where asked");
                Assert.IsTrue(sim.WiredGrid && sim.LogisticsEnabled, $"{world}: new-game flags");
                Assert.GreaterOrEqual(sim.RulebookVersion, 1, $"{world}: a yardstick run without the starter rulebook misses the rules a real game plays under");
            }
            StringAssert.Contains("NewGameWorld(name, landing)", System.IO.File.ReadAllText(SourcePath()), "Run builds new-game worlds through NewGameWorld");
        }

        [Test]
        public void NewGameRecords_MatchThePlanetAssets()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(SourcePath()), "..", "..", "..", "Data", "Planets");
            foreach (string id in new[] { "viridia", "mars" })
            {
                string asset = System.IO.File.ReadAllText(System.IO.Path.Combine(dir, id + ".asset"));
                string Field(string key) => System.Text.RegularExpressions.Regex.Match(asset, @"\n\s+" + key + @":\s*(\S+)").Groups[1].Value;
                PlanetRecord r = NewGameRecord(id);
                var want = new (string Key, double Value)[]
                {
                    ("semiMajorAxisM", r.solar.semiMajorAxisM), ("eccentricity", r.solar.eccentricity), ("yearLengthHours", r.solar.yearLengthHours),
                    ("dayLengthHours", r.solar.dayLengthHours), ("perihelionLongitudeDeg", r.solar.perihelionLongitudeDeg), ("opticalDepth", r.solar.opticalDepth),
                    ("airTemperatureC", r.solar.airTemperatureC), ("surfacePressureEarth", r.solar.surfacePressureEarth), ("surfaceGravityMs2", r.planet.surfaceGravityMs2),
                    ("bondAlbedo", r.planet.bondAlbedo), ("terrainSeed", r.look.terrainSeed), ("oceanFraction", r.look.oceanFraction), ("ironMassFraction", r.chemistry.ironMassFraction),
                };
                foreach (var (key, value) in want)
                    Assert.AreEqual(value, double.Parse(Field(key), System.Globalization.CultureInfo.InvariantCulture), 1e-9 * Math.Max(1.0, Math.Abs(value)), $"{id}.{key}");
                Assert.AreEqual(Field("clouds"), r.flags.clouds, $"{id}.clouds");
                Assert.AreEqual(Field("water"), r.look.water, $"{id}.water");
                Assert.AreEqual(Field("ancientWater") == "1", r.chemistry.ancientWater, $"{id}.ancientWater");
            }
        }

        static string Run(string name, PlanetSolarParams planet, int days, bool full, bool newGame = false, int landing = -1)
        {
            // A real new game (KA_NG=1 turns it on for any run; KA_BASE picks the landing): the world SimulationRunner builds, with the starter rulebook.
            newGame |= Environment.GetEnvironmentVariable("KA_NG") == "1";
            if (newGame && landing < 0 && Environment.GetEnvironmentVariable("KA_BASE") != null) landing = int.Parse(Environment.GetEnvironmentVariable("KA_BASE"));
            if (newGame) planet = NewGameRecord(PlanetIdFor(name)).ToSolarParams();
            KardashevAscent.Simulation.Robots.RobotUpkeep.DockSplit = Environment.GetEnvironmentVariable("KA_DOCK") != "0";
            { string ag = Environment.GetEnvironmentVariable("KA_ALUGATE"); AluGate = ag == "1" || (ag != "0" && planet.AirTemperatureC < 0.0); AluDays = int.Parse(Environment.GetEnvironmentVariable("KA_ALUDAYS") ?? (AluGate ? "5" : "10")); }
            HexSphere sphere; PlanetSimulation sim;
            if (newGame) (sim, sphere) = NewGameWorld(name, landing);
            else
            {
                sphere = HexSphere.Create(12);
                var surface = PlanetSurface.Generate(sphere, new SurfaceSettings(7));
                sim = new PlanetSimulation(sphere, surface, planet) { WiredGrid = true, LogisticsEnabled = true, PlanetId = PlanetIdFor(name) };   // the new-game defaults (SimulationRunner)
                sim.InitialGravityMs2 = GravityFor(PlanetIdFor(name));
            }
            if (Environment.GetEnvironmentVariable("KA_TSEED") != null) sim.TerrainSeed = int.Parse(Environment.GetEnvironmentVariable("KA_TSEED"));   // variation probe only: a real game takes the record's seed
            if (Environment.GetEnvironmentVariable("KA_FF") == "1") sim.Debug.FastForward = true;   // debug fast-forward: forecasts and diagnosis only, never a merge check
            if (Environment.GetEnvironmentVariable("KA_GOD") == "1") { sim.Debug.InfiniteMaterials = true; sim.Debug.FastForward = true; }   // quick function check (unlimited supply, god speed): says nothing about balance
            int exhausted = 0; var exhaustedWhat = new List<string>();
            sim.DepositExhausted += (tile, m) => { exhausted++; exhaustedWhat.Add($"{m}@d{(int)(sim.TimeHours / 24)}"); };
            var outpostNotes = new List<string>();
            var deadEndSeeds = new Dictionary<int, (int Near, double BatteryWh)>();   // chain seeds whose every candidate failed (see the forward-charger loop)
            int nearChargers = 0, nearWires = 0; var nearNotes = new List<string>();
            var nearSites = new List<(int Tile, int Slot, int Placed)>(); var nearBuiltHours = new List<int>();   // placement to built, for each charger the line causes
            var stuckNotes = new List<string>(); var travelHours = new Dictionary<int, double>(); var progressSeen = new Dictionary<int, int>(); double longestTravel = 0.0;
            int hvPlaced = 0; double peakSolar = 0.0; string peakNote = ""; int accN = 0; double accBase = 0, accTop = 0, accDock = 0, accPri = 0, accServed = 0, accChg = 0, accGen = 0, accCurt = 0, accDemand = 0, accKard = 0, accBattChg = 0, accRobot = 0, accShop = 0; var dawnSoc = new List<double>(); bool wasDay = false;
            double generatedWh = 0.0; var lostNotes = new List<string>();
            int firstShortDay = -1; int milestone2Day = -1; int milestone1Day = -1;
            int home = sim.BaseTileId;
            var log = new System.Text.StringBuilder();

            // a sensible player orders robots before spending the cargo on anything else
            var upgradeIds = new HashSet<int>();
            int robotsOrdered = 3;   // the lander brings three
            // (no extra robots yet: the starting copper pays for the forward chargers that make copper mining possible)
            // landing: the tutorial's essentials, then enough panels for the base demand (what Skip does)
            // (no charger on the landing tile: its power is the lander RTGs only, about 440 W for every robot at once)
            if (planet.AirTemperatureC < 0.0) sim.PlaceChargingStation(home, 0);   // cold world: robots need a charger at the lander to stay warm
            sim.PlaceBattery(home, 4);
            sim.PlaceWorkshop(home, 8);
            sim.PlaceResearchStation(home, 20);
            // a cold world keeps the slots touching the workshop free for refinery modules (the aluminium rule below needs them: copper ore is out of reach there); a warm one does not
            var refSlots = new HashSet<int>(Enumerable.Range(0, sim.SlotCount(home)).Where(q => sim.GetBuilding(home, q) == BuildingType.None && sim.RefineryBlocker(BuildingType.AluminaPlant, home, q) == null).Take(AluminiumRule && planet.AirTemperatureC < 0.0 ? 8 : 0));
            var preview = sim.PreviewPanel(home, 0.35, Math.PI);
            int first = Math.Max(1, (int)Math.Ceiling(1.3 * 100_000.0 / Math.Max(1.0, preview.EnergyPerYearWh / 8766.0)));
            for (int s = 30, placed = 0; s < sim.SlotCount(home) && placed < first; s++)
                if (sim.PlacePanel(home, s, 0.35, Math.PI)) placed++;
            sim.WireAllBuildings();   // what Skip does at landing
            sim.DebugSurveyAll();   // the survey puzzles are assumed solved

            var land = LandByDistance(sim, sphere, home);
            var target = new Dictionary<Material, int>();
            int chargerHops = 0; var chargerTiles = new HashSet<int>();
            int last = -1;
            string robotNote = "";
            int cuStuckDays = 0, liStuckDays = 0, naPlants = 0, naFirstDay = -1, saltTile = -1; var plWires = new List<BotWire>(); int plAdvised = 0, plNoCopper = 0; naMadeKg = 0.0;
            sim.RefineDone += (proc, kg) => { if (proc == RefineProcess.SodiumFromSalt) naMadeKg += kg; };
            int naExtra = 0; var naPending = new List<(int Tile, int Slot)>();
            int aluTooFarDays = 0, aluWant = 0, aluWantDay = 0, aluPlants = 0, aluElectro = 0, aluFirstDay = -1; aluMadeKg = 0.0;
            sim.RefineDone += (proc, kg) => { if (proc == RefineProcess.Aluminium) aluMadeKg += kg; };
            int stallPanels = 0, stallHour = 0; double stallPower = 0.0; string stalledNote = "";
            bool dawnWasDay = false; int dawnLowDays = 0, pendingBatt = 0; double dawnCurt = 0.0, duskStored = 0.0;
            var yr = new YearAcc(); var yearRows = new List<string>(); bool yrDay = false;
            for (int hour = 0; hour < 24 * days; hour += 3)
            {
                // stall detector (KA_STALLSTOP=1): no new panel and no rise in the day-average used power for two game years -> stop and say why
                if (StallStop && hour % 24 == 0)
                {
                    int pn = 0; for (int qt = 0; qt < sim.TileCount; qt++) pn += sim.PanelCount(qt);
                    if (pn > stallPanels || sim.DayAveragePowerW > 1.03 * stallPower) { stallPanels = Math.Max(stallPanels, pn); stallPower = Math.Max(stallPower, sim.DayAveragePowerW); stallHour = hour; }
                    else if (hour - stallHour > 24 * 730)
                    {
                        stalledNote = $" STALLED: stopped on day {hour / 24}: no new panel and no rise in used power since day {stallHour / 24} (panels {pn}, used {sim.DayAveragePowerW / 1e6:0.0} MW, queue {sim.ConstructionQueueCount}, open haul orders {sim.HaulOrders().Count}, robots {sim.Workforce.Robots.Count}, idle {sim.Workforce.Robots.Count(q => !q.Task.HasValue && q.Activity != RobotActivity.Charging)}, charging {sim.Workforce.Robots.Count(q => q.Activity == RobotActivity.Charging)}).";
                        break;
                    }
                }
                if (ProfileOn) { bool want = sim.MilestonesReached >= 2; if (want && !SimProfile.On) { profWatch = System.Diagnostics.Stopwatch.StartNew(); profStartHour = hour; } SimProfile.On = want; }
                if (YearlyTable) yr.Step(sim, ref yrDay);
                if (DawnRule)
                {
                    dawnCurt += sim.CurtailedW;
                    if (sim.IsDayAtBase && !dawnWasDay)
                    {
                        double dawnSoc2 = sim.BatteryStoredWh / Math.Max(1.0, sim.BatteryCapacityWh);
                        if (dawnSoc2 < DawnLowShare && dawnCurt > 0.0) dawnLowDays++; else dawnLowDays = 0;
                        dawnCurt = 0.0;
                        if (dawnLowDays >= 3)
                        {
                            // a night of shortfall: what the colony draws through the night less what the battery held at dusk (game-side rule [rule] TBD: dawn below 20 % for 3 days while power is curtailed)
                            double shortfall = Math.Max(0.0, sim.DemandW * sim.DayLengthHours / 2.0 - duskStored);
                            pendingBatt += (int)Math.Min(10.0, Math.Ceiling(shortfall / sim.BatteryUnitWh)); dawnLowDays = 0;
                        }
                    }
                    if (!sim.IsDayAtBase && dawnWasDay) duskStored = sim.BatteryStoredWh;
                    dawnWasDay = sim.IsDayAtBase;
                }
                if (YearlyTable && hour > 0 && (hour % (24 * 365) == 0 || hour + 3 >= 24 * days)) { yearRows.Add(yr.Row(sim, hour / 24) + LithiumLine(sim)); yr = new YearAcc(); }
                var snap = sim.Workforce.Robots.ToDictionary(q => q.Id, q => $"R{q.Id} task={(q.Task.HasValue ? q.Task.Value.Kind + "@" + q.Task.Value.Tile : "none")} tile={q.Tile} act={q.Activity} wh={q.Battery.UsableWh:0} soc={q.Battery.StateOfCharge:0.00} airC={sim.LiveAirTemperatureAt(q.Tile):0} sheltered={q.Sheltered} trav={q.IsTravelling} fac={(q.Facility.HasValue ? q.Facility.Value.Tile + "." + q.Facility.Value.Slot : "-")} stranded={q.IsStranded} heaterW={q.HeaterW:0} hrsTo471={(sim.Routes.HoursBetween(q.Tile, 471)):0.0} lastChg={q.LastChargeW:0} warm={q.WarmingUp} bt={q.BatteryTempC:0} hist={q.ExposedEmptyHours:0} t={sim.TimeHours:0}");
                if (full || name.StartsWith("Mars-trace")) foreach (var dq in sim.Workforce.Robots.Where(q => (q.Id == 2 || q.Id == 3) && sim.TimeHours > 120.0 && sim.TimeHours < 270.0))
                    stuckNotes.Add($"TR t={sim.TimeHours:0} R{dq.Id} tile={dq.Tile} task={(dq.Task.HasValue ? dq.Task.Value.Kind + "@" + dq.Task.Value.Tile : "none")} act={dq.Activity} route={dq.Route.Count} wh={dq.Battery.UsableWh:0} cap={dq.Battery.CapacityWh * dq.Battery.ColdFactor:0} body={dq.BodyTempC:0} heater={dq.HeaterW:0} air={sim.LiveAirTemperatureAt(dq.Tile):0} sheltered={dq.Sheltered} cargo={sim.Workforce.Tasks.Open.Count(o => o.Task.Kind == TaskKind.Haul && o.RobotId == dq.Id)}");
                int robotsBefore = sim.Workforce.Robots.Count;
                sim.Tick(3.0);
                if (full && sim.TimeHours > 600.0 && sim.TimeHours < 720.0) foreach (var q in sim.Workforce.Robots.Where(q => q.Task.HasValue && q.Task.Value.Kind == TaskKind.Mine && q.Task.Value.Tile == 484)) LogLine(log, $"TRACE t={sim.TimeHours:0} R{q.Id} tile={q.Tile} trav={q.IsTravelling} act={q.Activity} soc={q.Battery.StateOfCharge:0.00} tripCharge={q.TripCharge:0.00} need={q.NeedsCharge} {sim.Workforce.RangeReport(q, 484)}");
                if (sim.Workforce.Robots.Count < robotsBefore)
                    foreach (var id in snap.Keys.Where(k => !sim.Workforce.Robots.Any(q => q.Id == k))) lostNotes.Add(snap[id]);
                generatedWh += sim.GenerationW * 3.0;
                if (hour >= 24 * (days - 30))
                {
                    accN++; accGen += sim.GenerationW; accCurt += sim.CurtailedW; accDemand += sim.DemandW; accKard += sim.KardashevPowerW; accBattChg += Math.Max(0.0, sim.BatteryPowerW); accRobot += sim.RobotChargingW; accShop += sim.WorkshopPowerW; var gl = sim.Grid.Last; accBase += gl.BaselineServedW; accTop += gl.TopUpServedW; accDock += gl.DockServedW; accPri += gl.PriorityServedW; accServed += gl.ServedW; accChg += gl.ChargeW;
                    if (sim.IsDayAtBase && !wasDay) { dawnSoc.Add(sim.BatteryStoredWh / Math.Max(1.0, sim.BatteryCapacityWh)); }
                    wasDay = sim.IsDayAtBase;
                    if (gl.SolarW > peakSolar)
                    {
                        peakSolar = gl.SolarW;
                        int all = 0, on = 0; var perTile = new List<string>();
                        for (int q = 0; q < sim.TileCount; q++) { int n = sim.PanelCount(q); if (n <= 0) continue; all += n; bool pw = sim.IsPowered(q); if (pw) on += n; perTile.Add($"{q}:{n}{(pw ? "" : "(off)")}"); }
                        double one = sim.DescribeSky(sim.BaseTileId, 0.35, Math.PI).PanelPowerW;
                        peakNote = $"peak solar {gl.SolarW / 1e6:0.0} MW at day {sim.TimeHours / 24.0:0}: {all} panels ({on} on powered tiles); a new panel at the base would make {one:0} W, so {on} such panels = {on * one / 1e6:0.0} MW expected before wiring; delivered to the grid {gl.SolarW / 1e6:0.0} MW (line loss {sim.TransmissionLossW / 1e6:0.00} MW, lines too thin {sim.OverloadLossW / 1e6:0.00} MW, wind {sim.WindPowerW() / 1e6:0.00} MW, RTG {gl.RtgW / 1e3:0} kW); panels per tile {string.Join(" ", perTile)}";
                    }
                }
                foreach (var tq in sim.Workforce.Robots) { bool progressed = !progressSeen.TryGetValue(tq.Id, out int ps) || ps != sim.ProgressCount(tq.Id); progressSeen[tq.Id] = sim.ProgressCount(tq.Id);
                    // continuous travel: travelling at every sample with no progress since the last (director 2026-12-08: a delivered haul or a step of work resets it; a charge or a task switch alone does not)
                    travelHours[tq.Id] = tq.IsTravelling && !progressed ? (travelHours.TryGetValue(tq.Id, out double th) ? th : 0.0) + 3.0 : 0.0; longestTravel = Math.Max(longestTravel, travelHours[tq.Id]); if (travelHours[tq.Id] == 192.0 && Workforce.DebugWatch < 0) { Workforce.DebugWatch = tq.Id; Workforce.DebugTrace = e => { if (stuckNotes.Count < 40) stuckNotes.Add("EV t=" + sim.TimeHours.ToString("0.0") + " " + e); }; }
                    if (travelHours[tq.Id] == 201.0) stuckNotes.Add($"STUCK R{tq.Id} task={(tq.Task.HasValue ? tq.Task.Value.Kind + "@" + tq.Task.Value.Tile : "none")} tile={tq.Tile} act={tq.Activity} soc={tq.Battery.StateOfCharge:0.00} wh={tq.Battery.UsableWh:0} shut={tq.IsShutDown} stranded={tq.IsStranded} routeLeft={tq.Route.Count} hop={tq.HopProgress:0.00} manual={tq.ManualTarget} fac={(tq.Facility.HasValue ? tq.Facility.Value.Tile : -1)} reserve={tq.ReserveFraction:0.00} trip={tq.TripCharge:0.00} t={sim.TimeHours:0}");
                    if (travelHours[tq.Id] >= 204.0 && travelHours[tq.Id] <= 222.0 && stuckNotes.Count < 12) stuckNotes.Add($"TRACE R{tq.Id} t={sim.TimeHours:0} tile={tq.Tile} next={tq.NextTile} hop={tq.HopProgress:0.000} hopHours={(tq.NextTile.HasValue ? sim.Routes.HopHoursAt(tq.NextTile.Value) : 0.0):0.0} wh={tq.Battery.UsableWh:0} act={tq.Activity} task={(tq.Task.HasValue ? tq.Task.Value.Kind.ToString() : "none")} manual={tq.ManualTarget} paused={tq.StormHold} sheltered={tq.Sheltered} body={tq.BodyTempC:0} lastW={tq.LastChargeW:0}");
                    if (travelHours[tq.Id] == 33.0) lostNotes.Add($"LONGTRAVEL R{tq.Id} task={(tq.Task.HasValue ? tq.Task.Value.Kind + "@" + tq.Task.Value.Tile : "none")} tile={tq.Tile} act={tq.Activity} soc={tq.Battery.StateOfCharge:0.00} manual={tq.ManualTarget} fac={(tq.Facility.HasValue ? tq.Facility.Value.Tile : -1)} t={sim.TimeHours:0}"); }
                if (TraceHauls && hour % 24 == 0) haulTrace.Add($"d{hour / 24}: dayAvgUsed {sim.DayAveragePowerW / 1e6:0.00} gen {sim.GenerationW / 1e6:0.0} demand {sim.DemandW / 1e6:0.00} target {sim.DemandTargetW / 1e6:0.00} panels {Enumerable.Range(0, sim.TileCount).Sum(q => sim.PanelCount(q))}; base Cu {sim.KgAt(sim.BaseTileId, Material.Copper):0} Fe {sim.KgAt(sim.BaseTileId, Material.Iron):0} | " + string.Join(" ", sim.HaulOrders().Select(o => $"#{o.Id} {o.Material} {o.Kg:0}kg {o.From}>{o.To} {(o.Loaded ? "L" : "w")}R{o.RobotId}")));
                if (milestone1Day < 0 && sim.MilestonesReached >= 1) milestone1Day = hour / 24;
                if (milestone2Day < 0 && sim.MilestonesReached >= 2) milestone2Day = hour / 24;
                if (firstShortDay < 0 && milestone2Day < 0 && hour > 24 * 20 && (sim.Materials[Material.Iron] < 1.0 || sim.Materials[Material.Rock] < 1.0)) firstShortDay = hour / 24;
                var inRange = land.Where(t => sim.WorkReachProblem(t) == null).ToList();
                foreach (var ub in sim.UnwiredBuildings().ToList()) sim.PlaceBuildingWire(ub.Tile, ub.Slot);   // nothing is wired for the player (EN-22)
                bool kitPending = sim.ConstructionQueueCount > 0 || chargerTiles.Any(ct => Enumerable.Range(0, sim.SlotCount(ct)).Any(sl => sim.GetBuilding(ct, sl) != BuildingType.None && sim.IsUnderConstruction(ct, sl)));
                foreach (Material hm in new[] { Material.Iron, Material.Copper, Material.Lithium }) sim.SetStockTarget(home, hm, (hm == Material.Iron ? 20_000.0 : 1_500.0));   // targets are buffers: they never keep stock back from a waiting site   // the base keeps nothing back while an outpost kit is being hauled out   // the game's advice: keep a stock at the base; hauls bring the ore

                // from milestone 1 the trunk lines that are too thin become high-voltage lines, the most loaded first (the Guide's advice for the High-voltage line)
                if (UpgradeTrunk && sim.MilestonesReached >= 1 && hour % 24 == 0 && sim.WireLinks().Count(q => q.HighVoltage && !q.Built) < HvInFlight) hvPlaced += UpgradeThinLines(sim, home, HvInFlight - sim.WireLinks().Count(q => q.HighVoltage && !q.Built));
                // aluminium chain (decided 2026-11-27, bot behaviour inside existing systems): when every copper mining task has said "too far" for 10 days, build an alumina plant and an electrolyser
                // next to the workshop at the base (more, up to four pairs, every 20 days while aluminium is short) and keep aluminium in stock; the stand-in chooser then spends it instead of copper
                if (AluminiumRule && hour % 24 == 0)
                {
                    var copperTasks = sim.Workforce.Tasks.Open.Where(q => q.Task.Kind == TaskKind.Mine && q.Task.Slot == (int)Material.Copper).ToList();
                    // copper also counts as out of reach when it is short and no copper mine can be ordered at all (the bot never orders ore it cannot haul home, so there is no task to say "too far")
                    bool tooFar = copperTasks.Count > 0 && copperTasks.All(q => q.Reason != null && q.Reason.StartsWith("too far"));
                    cuStuckDays = Environment.GetEnvironmentVariable("KA_CU") != "0" && copperTasks.Count == 0 && Cu(sim) < 130.0 && OreOutOfReach(sim, target, Material.Copper) ? cuStuckDays + 1 : 0;
                    aluTooFarDays = tooFar ? aluTooFarDays + 1 : cuStuckDays;
                    if (aluTooFarDays >= AluDays)
                    {
                        if (aluWant == 0 || (hour / 24 - aluWantDay >= 20 && aluWant < 4 && sim.Materials[Material.Aluminium] < 200.0)) { aluWant++; aluWantDay = hour / 24; if (aluWant == 1) aluFirstDay = hour / 24; }
                        for (int sl = 0; sl < sim.SlotCount(home) && aluPlants < aluWant; sl++)
                            if (sim.RefineryBlocker(BuildingType.AluminaPlant, home, sl) == null && sim.PlaceRefinery(BuildingType.AluminaPlant, home, sl)) aluPlants++;
                        for (int sl = 0; sl < sim.SlotCount(home) && aluElectro < aluWant; sl++)
                            if (sim.RefineryBlocker(BuildingType.Electrolyser, home, sl) == null && sim.PlaceRefinery(BuildingType.Electrolyser, home, sl)) aluElectro++;
                        if (aluWant > 0) { sim.SetAutoRefine(RefineProcess.AluminaFromRock, 80.0 * aluWant); sim.SetAutoRefine(RefineProcess.Aluminium, 400.0); }
                    }
                }
                // sodium cells (director 2026-12-05): when lithium is short and no lithium mine can be worked for 10 days, mine salt, build an electrolyser at the workshop and keep sodium in stock;
                // the stand-in chooser then spends it instead of lithium
                if (SodiumRule && hour % 24 == 0 && sim.MilestonesReached >= RobotTech.UnlockMilestone(Material.Sodium))
                {
                    var liTasks = sim.Workforce.Tasks.Open.Where(q => q.Task.Kind == TaskKind.Mine && q.Task.Slot == (int)Material.Lithium).ToList();
                    bool liStuck = sim.Materials[Material.Lithium] < 50.0 && (liTasks.Count > 0 ? liTasks.All(q => q.Reason != null && q.Reason.StartsWith("too far")) : OreOutOfReach(sim, target, Material.Lithium));
                    liStuckDays = liStuck ? liStuckDays + 1 : 0;
                    if (liStuckDays >= AluDays && saltTile < 0)
                        saltTile = new[] { home }.Concat(land).Where(t => sim.Deposits.GradeOf(t, Material.Salt) > 0.0 && !sim.Deposits.IsExhausted(t, Material.Salt) && (t == home || sim.WorkReachProblem(t) == null && sim.MiningWarning(t, Material.Salt) == null)).DefaultIfEmpty(-1).First();
                    if (saltTile >= 0)
                    {
                        for (int sl = 0; sl < sim.SlotCount(home) && naPlants < 1; sl++)
                            if (sim.RefineryBlocker(BuildingType.Electrolyser, home, sl) == null && sim.PlaceRefinery(BuildingType.Electrolyser, home, sl)) { naPlants++; naFirstDay = hour / 24; }
                        if (naPlants > 0)
                        {
                            sim.SetAutoRefine(RefineProcess.SodiumFromSalt, 200.0);
                            sim.SetStockTarget(home, Material.Salt, 600.0);
                            bool wantSalt = sim.Materials[Material.Salt] < 600.0;
                            if (!wantSalt && sim.IsMiningOrdered(saltTile, Material.Salt)) sim.CancelMining(saltTile, Material.Salt);
                            else if (wantSalt && !sim.IsMiningOrdered(saltTile, Material.Salt)) sim.OrderMining(saltTile, Material.Salt);
                            // the sodium backlog line a player gets (Unity round 8), followed (director 2026-12-05): over 60 days of queued sodium need at the cells' recipe rate, another Workshop and a cell touching it
                            double needNa = sim.Build.Sites().Sum(q => sim.StandInNeedKg(q.Tile, q.Slot, Material.Sodium)) - sim.Materials[Material.Sodium];
                            bool saltLeft = !sim.Deposits.IsExhausted(saltTile, Material.Salt) || sim.Materials[Material.Salt] > 1.0;
                            var rec = Refining.Of(saltLeft ? RefineProcess.SodiumFromSalt : RefineProcess.SodiumFromRock);
                            int cells = sim.RefineryCount(RefineryKind.Electrolyser);
                            naPending.RemoveAll(q => !sim.IsUnderConstruction(q.Tile, q.Slot));
                            if (BacklogRule && cells > 0 && naPending.Count == 0 && naExtra < 6 && needNa / (rec.OutputKg / rec.Hours * cells) / 24.0 > 60.0)
                                foreach (int bt in new[] { home }.Concat(land.Where(q => sim.IsPowered(q))))
                                {
                                    var pair = PlaceShopAndCell(sim, bt);
                                    if (pair == null) continue;
                                    naExtra++; naPending.Add((bt, pair.Value.Shop)); naPending.Add((bt, pair.Value.Cell));
                                    break;
                                }
                            if (naExtra > 0)
                            {
                                sim.SetAutoRefine(RefineProcess.SodiumFromSalt, Math.Max(200.0, Math.Min(2000.0, needNa)));
                                sim.SetStockTarget(home, Material.Salt, 600.0 * (1 + naExtra));
                                if (sim.Materials[Material.Salt] < 600.0 * (1 + naExtra) && !sim.IsMiningOrdered(saltTile, Material.Salt)) sim.OrderMining(saltTile, Material.Salt);
                            }
                        }
                    }
                }
                // "run a power line to tile N first" (director 2026-12-05), followed like a player: only for a waiting site no load can reach, only the tile the advice names, one wire at a time, and only
                // while the copper (aluminium counted) covers the whole line and the next batch of panels. Found ungated: a Viridia run spent its 91 kg of copper on a wire on day 6 and stopped at 91 panels.
                if (PowerLineRule && hour % 24 == 0)
                {
                    var open = plWires.Count > 0 ? plWires[plWires.Count - 1] : null;
                    if (open != null && open.Done < 0)
                    {
                        if (!sim.SupplyProblems().Any(q => q.Site == open.Site)) { open.Done = hour / 24; open.Note = Enumerable.Range(0, sim.SlotCount(open.Site)).Any(sl => sim.IsUnderConstruction(open.Site, sl)) ? "reachable" : "site gone or built"; }
                        else if (sim.IsPowered(open.Tile))
                        {
                            if (open.Powered < 0) open.Powered = hour / 24;
                            if (open.ChargerSlot < 0 && Cu(sim) >= CopperEq(sim.BillToBuild(BuildingType.ChargingStation)) + PanelBatchCopper(sim))
                                for (int sl = 0; sl < sim.SlotCount(open.Tile); sl++) if (sim.PlaceChargingStation(open.Tile, sl)) { open.ChargerSlot = sl; break; }
                            if (open.ChargerSlot >= 0 && !sim.IsUnderConstruction(open.Tile, open.ChargerSlot)) { chargerTiles.Add(open.Tile); open.Done = hour / 24; open.Note = "charger built"; }   // a charger tile only once it stands: a waiting one would hold back the outposts
                        }
                        else Powered(sim, sphere, open.Tile);   // the next piece of the same line
                    }
                    else
                        foreach (var waiting in sim.SupplyProblems())
                        {
                            var adv = sim.ReachAdviceFor(waiting.Site);
                            if (adv.Kind != ReachKind.NeedsPowerLine || plWires.Any(w => w.Tile == adv.Tile)) continue;
                            plAdvised++;
                            int pieces = LinePieces(sim, sphere, adv.Tile);
                            if (pieces <= 0 || Cu(sim) < pieces * KardashevAscent.Simulation.Resources.BuildCosts.CableCopperKg + PanelBatchCopper(sim)) { plNoCopper++; continue; }
                            plWires.Add(new BotWire { Tile = adv.Tile, Site = waiting.Site, Ordered = hour / 24, Pieces = pieces, Copper = Cu(sim) });
                            Powered(sim, sphere, adv.Tile);
                            break;
                        }
                }
                // mining: base tile for rock and iron; the nearest tile with the ore for copper and lithium
                foreach (Material m in Mined)
                {
                    if (!target.TryGetValue(m, out int tile) || sim.Deposits.IsExhausted(tile, m))
                    {
                        tile = land.FirstOrDefault(t => sim.Deposits.GradeOf(t, m) > 0.0 && !sim.Deposits.IsExhausted(t, m) && (m == Material.Copper || m == Material.Lithium || sim.WorkReachProblem(t) == null));
                        target[m] = tile;
                    }
                    // a player stops mining what the stock already covers, so the robots go where the shortage is
                    double enough = m == Material.Rock ? double.MaxValue : m == Material.Iron ? 20_000.0 : 1_500.0;
                    bool wanted = sim.Materials[m] < enough && (tile <= 0 || tile == home || sim.KgAt(tile, m) < 2000.0);   // stop mining what is piling up at the mine faster than hauls bring it home
                    if (!wanted && sim.IsMiningOrdered(tile, m)) sim.CancelMining(tile, m);
                    else if (wanted && sim.WorkReachProblem(tile) == null && !sim.IsMiningOrdered(tile, m) && sim.MiningWarning(tile, m) == null) sim.OrderMining(tile, m);   // the bot never orders ore it cannot haul home
                }

                // forward chargers where the task list says "too far": a charger two tiles toward the ore from the nearest charger (the game's own advice)
                foreach (Material m in new[] { Material.Copper, Material.Lithium })
                {
                    int tile = target[m];
                    var rec = sim.Workforce.Tasks.Open.FirstOrDefault(q => q.Task.Kind == TaskKind.Mine && q.Task.Tile == tile && q.Task.Slot == (int)m);
                    bool stuck = (rec != null && (rec.Reason.StartsWith("too far") || (hour > 24 * 10 && sim.Deposits.MinedKg(tile, m) < 1.0))) || (!sim.IsMiningOrdered(tile, m) && tile > 0 && sim.MiningWarning(tile, m) != null);   // no haul route home: extend the charger chain toward the ore   // too far, or ordered for days and nothing mined
                    if (!stuck || sim.ConstructionQueueCount > 6) continue;
                    var seeds = new List<int> { home }; seeds.AddRange(chargerTiles);
                    // one outpost at a time, two when copper is the blocker (the copper mine is still out of reach): leapfrog on both sides of the route toward the ore
                    int building = chargerTiles.Count(ct => Enumerable.Range(0, sim.SlotCount(ct)).Any(sl => sim.GetBuilding(ct, sl) != BuildingType.None && sim.IsUnderConstruction(ct, sl)));
                    bool busy = building >= (m == Material.Copper && sim.Materials[Material.Copper] < 200.0 ? 2 : 1);
                    if (busy || hour % 24 != 0) continue;
                    // Seeds nearest the ore first; when every candidate from a seed fails, fall back to the next seed the same day, and remember the seed as a dead end
                    // until something changes near it (a new charger within 3 hops, or a bigger robot battery). Director 2026-12-08: record-built Viridia 1805 seed 23 built
                    // 1830 > 1854 > 1834; 1834 is a sideways branch whose leg back to 1854 already takes 1372 of the 1383 Wh per leg, so every tile past it failed the kit-haul
                    // check, and the bot (which only ever extended from the seed nearest the ore) never tried 1855-1857 off 1854 again: no copper route for 180 days.
                    double bestBatteryWh = sim.Workforce.Robots.Count > 0 ? sim.Workforce.Robots.Max(r => r.Battery.CapacityWh) : 0.0;
                    bool placed = false;
                    foreach (int from in seeds.OrderBy(t => Hops(sphere, t, tile)).ThenBy(t => t))
                    {
                        int near = chargerTiles.Count(ct => ct != from && Hops(sphere, ct, from) <= 3);
                        if (deadEndSeeds.TryGetValue(from, out var dead) && dead.Near == near && dead.BatteryWh >= bestBatteryWh) continue;
                        // a leapfrog outpost: panels, a charger and a battery on a tile up to three tiles toward the ore; the game decides whether a robot may go one way
                        var candidates = land.Where(t => Hops(sphere, from, t) <= 3 && !chargerTiles.Contains(t) && t != home && !sim.GetTile(t).IsWater && sim.IsOpenGround(t) && Hops(sphere, t, tile) < Hops(sphere, from, tile)).OrderBy(t => Hops(sphere, t, tile)).ThenBy(t => t).Take(14).ToList();
                        foreach (int step in candidates)
                        {
                            // order the outpost (sites, wiring, kit hauls); the game says whether the builder may go one way; if not, take the order back and try a nearer tile
                            string err = sim.OrderOutpost(step, planet.AirTemperatureC < 0.0 ? 1 : 2);
                            if (err != null) { outpostNotes.Add($"tile {step}: {err}"); continue; }
                            string outpostVerdict = sim.OutpostTextAtFullCharge(step);
                            if (outpostVerdict.StartsWith("one-way")) { chargerTiles.Add(step); chargerHops++; placed = true; break; }
                            for (int sl = 0; sl < sim.SlotCount(step); sl++) if (sim.GetBuilding(step, sl) != BuildingType.None && sim.IsUnderConstruction(step, sl)) sim.OrderSalvage(step, sl);
                            foreach (Material km in Materials.All) sim.SetStockTarget(step, km, 0.0);
                            outpostNotes.Add($"tile {step}: {outpostVerdict}");
                        }
                        if (placed) break;
                        deadEndSeeds[from] = (near, bestBatteryWh);
                    }
                }

                // lithium is a sealed-store material: with logistics on, mined ore needs a sealed store on the mine tile ("No room for lithium on tile N: build a sealed store there")
                if (target.TryGetValue(Material.Lithium, out int liT) && liT > 0 && sim.MiningBlocker(liT, Material.Lithium) != null && hour > 24 * 5
                    && !Enumerable.Range(0, sim.SlotCount(liT)).Any(sl => sim.GetBuilding(liT, sl) == BuildingType.SealedStore))
                    for (int sl = 30; sl < 45; sl++) if (sim.PlaceStorage(BuildingType.SealedStore, liT, sl)) break;
                // payload rule ([rule] TBD): while the best load per trip from an ore tile is under 100 kg, split the longest charger-to-charger leg of its haul route with an outpost
                if (hour % 24 == 0 && sim.ConstructionQueueCount <= 6)
                    foreach (Material pm in new[] { Material.Copper, Material.Lithium })
                    {
                        if (!target.TryGetValue(pm, out int pt) || pt <= 0 || pt == home) continue;
                        double payload = sim.FeasiblePayloadKg(pt, home, PlanetSimulation.BasePayloadKg);
                        if (payload <= 0.0 || payload >= 100.0) continue;
                        var pplan = sim.PlanHaul(pt, home, payload);
                        if (!pplan.Feasible) continue;
                        var (la, lb, _) = sim.LongestLeg(pt, home, pplan.Stops, payload);
                        var route = sim.Routes.Route(la, lb);
                        if (route == null || route.Count < 2) continue;
                        bool kitPendingNow = chargerTiles.Any(ct => Enumerable.Range(0, sim.SlotCount(ct)).Any(sl => sim.GetBuilding(ct, sl) != BuildingType.None && sim.IsUnderConstruction(ct, sl)));
                        if (kitPendingNow) continue;
                        foreach (int mid in new[] { route[route.Count / 2 - 1 < 0 ? 0 : route.Count / 2 - 1], route[Math.Min(route.Count - 1, route.Count / 2)] })
                        {
                            if (mid == home || chargerTiles.Contains(mid) || sim.GetTile(mid).IsWater || sim.IsPowered(mid)) continue;
                            if (sim.OrderOutpost(mid, planet.AirTemperatureC < 0.0 ? 1 : 2) == null) { chargerTiles.Add(mid); outpostNotes.Add($"payload {payload:0} kg for {pm}: outpost at tile {mid} splits the leg {la}-{lb}"); break; }
                        }
                    }
                // an outpost gets its charger once its panels are wired (the island has a source then)
                foreach (int ot in chargerTiles.ToList())
                    if (!Enumerable.Range(0, sim.SlotCount(ot)).Any(sl => sim.GetBuilding(ot, sl) == BuildingType.ChargingStation) && sim.IslandHasSource(ot, true))
                        for (int sl = 12; sl < 20; sl++) if (sim.PlaceChargingStation(ot, sl)) break;
                // (no base chargers on cabled tiles: a power line costs 112 kg of copper a tile; chargers stand on outposts instead)
                // the NEXT STEP line "build a charger near work" (2026-12-05), followed like a player: once a day, the build tool's button, or one wire toward the tile first
                for (int i = nearSites.Count - 1; i >= 0; i--)
                {
                    var ns = nearSites[i];
                    if (sim.GetBuilding(ns.Tile, ns.Slot) != BuildingType.ChargingStation) nearSites.RemoveAt(i);   // cancelled
                    else if (!sim.IsUnderConstruction(ns.Tile, ns.Slot)) { nearBuiltHours.Add(hour - ns.Placed); nearSites.RemoveAt(i); }
                }
                if (NearChargerRule && hour % 24 == 0)
                {
                    ChargerNearWork near = sim.ChargerNearWorkAdvice();
                    if (near.Kind == ChargerNearWorkKind.Build)
                    {
                        for (int sl = 0; sl < sim.SlotCount(near.Tile); sl++)
                            if (sim.PlaceChargingStation(near.Tile, sl)) { nearChargers++; nearSites.Add((near.Tile, sl, hour)); if (nearNotes.Count < 6) nearNotes.Add($"day {hour / 24}: charger at {near.Tile} for work {near.WorkTile} ({near.DriveShare:P1} driving to {near.ChargerTile})"); break; }
                    }
                    else if (near.Kind == ChargerNearWorkKind.PowerLine) { Powered(sim, sphere, near.Tile); nearWires++; }
                }

                // haulers that can carry through the cold: a Battery module and an Insulation wrap on up to four robots, once the advice says a target needs it
                if (UpgradeRule && hour % 24 == 0 && sim.MilestonesReached >= 2)
                {
                    if (upgradeIds.Count < 4 && target.Values.Any(t => t > 0 && sim.ReachAdviceFor(t).Kind == ReachKind.NeedsUpgrade))
                        foreach (Robot cand in sim.Workforce.Robots.Where(c => RobotCatalog.CanDo(c.Kind, TaskKind.Haul, sim.MilestonesReached) && !upgradeIds.Contains(c.Id)).OrderBy(c => c.Id).Take(4 - upgradeIds.Count))
                            upgradeIds.Add(cand.Id);
                    foreach (int uid in upgradeIds)
                    {
                        Robot ur = sim.Workforce.GetRobot(uid);
                        if (ur == null) continue;
                        if (!ur.Has(RobotModule.BigBattery)) sim.OrderUpgrade(uid, RobotModule.BigBattery);
                        else if (!ur.Has(RobotModule.ThermalInsulation)) sim.OrderUpgrade(uid, RobotModule.ThermalInsulation);
                    }
                }

                // robots, up to a crew of 12
                // the game builds a robot with 40 kg of aluminium in place of copper when copper is under 40 kg (PlanetSimulation.Manufacturing.cs UseAluminium, line 47; director 2026-12-08):
                // the bot orders then too, so a colony whose copper is out of reach still grows its crew; the starter copper kept for chargers is never spent this way
                if (robotsOrdered < 16 && (Cu(sim) > 120.0 || (sim.Materials[Material.Copper] < 40.0 && sim.Materials[Material.Aluminium] >= 40.0)))
                {
                    robotNote = sim.OrderRobot(RobotKind.General) ?? "ordered";
                    if (robotNote == "ordered") robotsOrdered++;
                }
                // a refusal counts only in the hour it was given (director 2026-12-08): with copper under the order line the bot cannot order a robot, so it must not keep hoarding for one
                // (Viridia 5265 kept "Missing 348.6 kg iron" from day 1 with tonnes of iron in stock, and built no panels or batteries all year)
                else robotNote = "";

                // panels and batteries as the demand target rises
                // robots first: while the crew is short and the last robot order is waiting on materials, keep the stock for it
                bool saveForRobot = robotsOrdered < 6 && robotNote.StartsWith("Missing");
                // the starting copper is kept for the chargers that make copper mining possible; growth waits until copper is coming in
                bool copperComing = target.TryGetValue(Material.Copper, out int cuTileEnd) && sim.Deposits.MinedKg(cuTileEnd, Material.Copper) > 100.0;
                // copper bootstrap: while the copper deposit is not on the haul chain and what copper there is (the aluminium stand-in counts, 0.494 kg per kg) cannot cover the next outpost on the way, home panels wait:
                // the outposts toward the deposit come first
                bool copperHold = target.TryGetValue(Material.Copper, out int cuT0) && cuT0 > 0 && sim.MiningWarning(cuT0, Material.Copper) != null
                                  && Cu(sim) < 130.0;
                if (StallProbeDays > 0 && hour == 24 * StallProbeDays)
                    for (int qt = 0; qt < sim.TileCount; qt++)
                        for (int qs = 0; qs < sim.SlotCount(qt); qs++)
                            if (sim.GetBuilding(qt, qs) == BuildingType.ChargingStation || sim.GetBuilding(qt, qs) == BuildingType.Battery && qt != sim.BaseTileId || sim.GetBuilding(qt, qs) == BuildingType.SolarPanel && !sim.IsPowered(qt))
                                haulTrace.Add($"BLD {sim.GetBuilding(qt, qs)}@{qt}.{qs} built {!sim.IsUnderConstruction(qt, qs)} powered {sim.IsPowered(qt)} source {sim.IslandHasSource(qt, true)} hopsHome {Hops(sphere, sim.BaseTileId, qt)}");
                if (StallProbeDays > 0 && hour >= 24 * StallProbeDays - 48 && hour <= 24 * StallProbeDays && hour % 6 == 0)
                    haulTrace.Add($"ROBOTS t={hour} " + string.Join(" | ", sim.Workforce.Robots.Select(r => $"R{r.Id} @{r.Tile} {(r.Task.HasValue ? r.Task.Value.Kind + "@" + r.Task.Value.Tile + "." + r.Task.Value.Slot : "none")} {r.Activity} {r.Battery.UsableWh:0}Wh")) + " || OPEN " + string.Join(" | ", sim.Workforce.Tasks.Open.Take(12).Select(q => $"{q.Task.Kind}@{q.Task.Tile}.{q.Task.Slot} {q.State} w{q.Workers} {q.Reason}")));
                if (StallProbeDays > 0 && hour >= 24 * StallProbeDays - 48 && hour % 6 == 0)
                    foreach (var rr in sim.Workforce.Robots.Where(q => q.Activity == RobotActivity.Charging && q.Battery.UsableWh < 50.0))
                        haulTrace.Add($"LOWCHG t={hour} R{rr.Id} @{rr.Tile} fac {(rr.Facility.HasValue ? rr.Facility.Value.Tile + "." + rr.Facility.Value.Slot : "none")} facBld {(rr.Facility.HasValue && rr.Facility.Value.Slot >= 0 ? sim.GetBuilding(rr.Facility.Value.Tile, rr.Facility.Value.Slot).ToString() : "-")} facPowered {(rr.Facility.HasValue ? sim.IsPowered(rr.Facility.Value.Tile) : false)} route {rr.Route.Count} shut {rr.IsShutDown} hib {rr.Hibernating} warm {rr.WarmingUp} batT {rr.BatteryTempC:0.0} bodyT {rr.BodyTempC:0.0} lastChg {rr.LastChargeW:0.0} soc {rr.Battery.StateOfCharge:0.000} stored {rr.Battery.StoredWh:0.0}");
                if (StallProbeDays > 0 && hour == 24 * StallProbeDays)
                    foreach (var h in sim.HaulOrders())
                        haulTrace.Add($"HAUL #{h.Id} {h.Material} {h.Kg:0.0} kg {h.From}>{h.To} loaded {h.Loaded} robot {h.RobotId} blocked [{sim.HaulBlockedReason(h.Id)}] fromHas {sim.KgAt(h.From, h.Material):0.0} toHas {sim.KgAt(h.To, h.Material):0.0} toRoom {sim.RoomAt(h.To, h.Material):0.0} payload {sim.FeasiblePayloadKg(h.From, h.To, PlanetSimulation.BasePayloadKg):0.0} reachTo[{sim.WorkReachProblem(h.To)}] cost {sim.HaulCostText(h.From, h.To, Math.Max(1.0, h.Kg))}");
                if (StallProbeDays > 0 && hour == 24 * StallProbeDays)
                    foreach (int qt in new[] { 484, 485, 495, 496 })
                        haulTrace.Add($"REACH {qt}: work [{sim.WorkReachProblem(qt)}] cuWarning [{sim.MiningWarning(qt, Material.Copper)}] payloadHome {sim.FeasiblePayloadKg(qt, sim.BaseTileId, PlanetSimulation.BasePayloadKg):0} cost {sim.HaulCostText(qt, sim.BaseTileId, 44.0)}");
                if (StallProbeDays > 0 && hour == 24 * StallProbeDays)
                    foreach (int qt in Enumerable.Range(0, sim.TileCount))
                        foreach (int qs in Enumerable.Range(0, sim.SlotCount(qt)).Where(qs => sim.GetBuilding(qt, qs) != BuildingType.None && sim.IsUnderConstruction(qt, qs)).Take(2))
                        {
                            double pay = sim.FeasiblePayloadKg(sim.BaseTileId, qt, PlanetSimulation.BasePayloadKg);
                            haulTrace.Add($"SITE {sim.GetBuilding(qt, qs)}@{qt}.{qs} prog {sim.ConstructionProgress(qt, qs):0.00} payloadFromBase {pay:0.0} kg hours {sim.HaulCostHours(sim.BaseTileId, qt, pay):0.0} powered {sim.IsPowered(qt)} reach[{sim.WorkReachProblem(qt)}] remaining: "
                                + string.Join(", ", sim.ConstructionRemainingAt(qt, qs).Items().Select(it => $"{it.Material} {it.Kg:0.0} kg (tile has {sim.KgAt(qt, it.Material):0.0}, room {sim.RoomAt(qt, it.Material):0.0}, base has {sim.KgAt(sim.BaseTileId, it.Material):0.0}, colony {sim.Materials[it.Material]:0.0})"))
                                + " || tile holds: " + string.Join(", ", ((Material[])Enum.GetValues(typeof(Material))).Where(m => sim.KgAt(qt, m) > 1e-6).Select(m => $"{m} {sim.KgAt(qt, m):0.000}")));
                        }
                if (!saveForRobot && !copperHold && (copperComing || Cu(sim) > 150.0) && sim.ConstructionQueueCount < 3 + sim.Workforce.Robots.Count)
                {
                    int slots = 0;
                    if (sim.GenerationW < 2.0 * Math.Max(sim.DemandW, 2e5))
                        foreach (int t in new[] { home }.Concat(Expand ? inRange : inRange.Take(12)).Where(q => sim.IsPowered(q)))
                        {
                            for (int s = 0; s < sim.SlotCount(t) && slots < 1; s++)
                                if (!(t == home && refSlots.Contains(s)) && !(FreeSlotRule && sim.MilestonesReached >= 1 && FreeSlots(sim, t) <= 1 && sim.WireLinks().Any(w => w.From == t || w.To == t)) && sim.CanPlace(BuildingType.SolarPanel, t, s) && sim.PlacePanel(t, s, 0.35, Math.PI)) slots++;
                            if (slots > 0) break;
                        }
                    // no room left on the powered tiles: lay a line toward the nearest open tile (112 kg of copper a tile) so the next panels can stand there
                    if (slots == 0 && sim.GenerationW < 2.0 * Math.Max(sim.DemandW, 2e5))
                    {
                        // expansion (2026-11-29): the next panel tile is the nearest open tile robots can work on, one line at a time (a line still being built waits)
                        bool lineQueued = Expand && Enumerable.Range(0, sim.TileCount).Any(q => Enumerable.Range(0, sim.SlotCount(q)).Any(sl => sim.GetBuilding(q, sl) == BuildingType.PowerLine && sim.IsUnderConstruction(q, sl)));
                        int farm = lineQueued ? 0 : (Expand ? inRange : land).Where(q => !sim.IsPowered(q) && !chargerTiles.Contains(q) && !sim.GetTile(q).IsWater && sim.IsOpenGround(q)).OrderBy(q => Hops(sphere, home, q)).ThenBy(q => q).FirstOrDefault();
                        if (farm > 0) Powered(sim, sphere, farm);
                    }
                    if (sim.BatteryCapacityWh < Math.Max(sim.DemandW, sim.DemandTargetW) * 16.0 || pendingBatt > 0)
                        foreach (int t in new[] { home }.Concat(Expand ? inRange.Skip(1) : inRange.Skip(1).Take(12)).Where(q => sim.IsPowered(q)))
                            if (!(FreeSlotRule && sim.MilestonesReached >= 1 && FreeSlots(sim, t) <= 1 && sim.WireLinks().Any(w => w.From == t || w.To == t)) && Enumerable.Range(0, sim.SlotCount(t)).Any(s => !(t == home && refSlots.Contains(s)) && sim.PlaceBattery(t, s))) { if (pendingBatt > 0) pendingBatt--; break; }
                }

                if ((hour == 24 * 100 || hour == 24 * 200) && full)
                {
                    int lt = target[Material.Lithium];
                    LogLine(log, $"LI tile={lt} minedKg={sim.Deposits.MinedKg(lt, Material.Lithium):0} pileKg={sim.KgAt(lt, Material.Lithium):0} baseKg={sim.KgAt(home, Material.Lithium):0} ordered={sim.IsMiningOrdered(lt, Material.Lithium)} hauls={string.Join(" | ", sim.HaulOrders().Select(h => h.Id + ":" + h.Material + " " + h.Kg.ToString("0") + " " + h.From + ">" + h.To + " " + (sim.HaulBlockedReason(h.Id) ?? "ok")))} targets={string.Join(",", sim.StockTargets().Select(q => q.Tile + ":" + q.Material + q.Kg))}");
                }
                if ((hour % (24 * 100) == 0) && full) LogLine(log, $"GROW d{hour / 24} target={sim.DemandTargetW:0} demand={sim.DemandW:0} gen={sim.GenerationW:0} battCap={sim.BatteryCapacityWh:0} brown={sim.IsBrownout} queue={sim.ConstructionQueueCount} robots={sim.Workforce.Robots.Count} saveForRobot={(robotNote.Length > 0 ? robotNote : "-")} cuComing={copperComing}");
                if (hour == 24 * 50 && full)
                {   // braces added 2026-12-01: without them only the first line was day-50 only, and the KIT line listed every haul every hour (50 M chars by year 10)
                    foreach (int ot in chargerTiles) LogLine(log, $"ROOM tile={ot} iron={sim.RoomAt(ot, Material.Iron):0} copper={sim.RoomAt(ot, Material.Copper):0} baseIron={sim.KgAt(home, Material.Iron):0} baseCu={sim.KgAt(home, Material.Copper):0} cost={sim.HaulCostText(home, ot, 100.0)} reach={sim.WorkReachProblem(ot)}");
                    foreach (var hq in sim.HaulOrders().Take(1)) LogLine(log, $"HAULDBG kg={hq.Kg:0} planFeasible={sim.PlanHaul(hq.From, hq.To, hq.Kg).Feasible} payloadAtFull={sim.FeasiblePayloadKg(hq.From, hq.To, 490.0):0.0} cost={sim.HaulCostText(hq.From, hq.To, hq.Kg)} legBudget={sim.LegBudgetWh:0}");
                    LogLine(log, "KIT targets=" + string.Join(",", sim.StockTargets().Select(q => q.Tile + ":" + q.Material + q.Kg.ToString("0"))) + " hauls=" + string.Join(" | ", sim.HaulOrders().Select(h => h.Id + ":" + h.Material + " " + h.Kg.ToString("0") + " " + h.From + ">" + h.To + " " + (sim.HaulBlockedReason(h.Id) ?? "ok"))));
                }
                if (hour == 24 * 50 && full)
                {
                    var counts = new Dictionary<string, int>();
                    for (int qt = 0; qt < sim.TileCount; qt++)
                        for (int qs = 0; qs < sim.SlotCount(qt); qs++)
                            if (sim.GetBuilding(qt, qs) != BuildingType.None && sim.IsUnderConstruction(qt, qs)) { string key = sim.GetBuilding(qt, qs) + (qt == home ? "@home" : "@" + qt); counts[key] = counts.TryGetValue(key, out int cc) ? cc + 1 : 1; }
                    LogLine(log, "QUEUE " + string.Join(", ", counts.Select(kv => kv.Key + " x" + kv.Value)));
                }
                if (hour == 24 * 50 && full) LogLine(log, "SHORTFALL " + string.Join(", ", Materials.All.Where(m => sim.ConstructionShortfall[m] > 0.01).Select(m => m + " " + sim.ConstructionShortfall[m].ToString("0"))) + " | remaining " + string.Join(", ", Materials.All.Where(m => sim.ConstructionRemaining[m] > 0.01).Select(m => m + " " + sim.ConstructionRemaining[m].ToString("0"))));
                if (hour == 24 * 50 && full)
                    foreach (var q in sim.Workforce.Tasks.Open) LogLine(log, $"TASK {q.Task.Kind}@{q.Task.Tile}.{q.Task.Slot} {q.State} workers={q.Workers} {q.Reason}");
                if ((hour == 24 * 50 || hour == 24 * 50 + 12) && full)
                    foreach (Material dm in new[] { Material.Copper, Material.Lithium })
                        LogLine(log, $"DIAG {dm}: task={(sim.Workforce.Tasks.Open.FirstOrDefault(q => q.Task.Kind == TaskKind.Mine && q.Task.Tile == target[dm] && q.Task.Slot == (int)dm)?.State.ToString() + "/" + sim.Workforce.Tasks.Open.FirstOrDefault(q => q.Task.Kind == TaskKind.Mine && q.Task.Tile == target[dm] && q.Task.Slot == (int)dm)?.Reason)} tile {target[dm]} reach={sim.WorkReachProblem(target[dm]) ?? "ok"} ordered={sim.IsMiningOrdered(target[dm], dm)} hops={Hops(sphere, home, target[dm])} land={land.Count} minedKg={sim.Deposits.MinedKg(target[dm], dm):0} grade={sim.Deposits.GradeOf(target[dm], dm):0.00} logistics={sim.LogisticsEnabled} chargeW={sim.RobotChargingW:0} gen={sim.GenerationW:0} dem={sim.DemandW:0} hour={hour % 24} lastW={string.Join(",", sim.Workforce.Robots.Select(q => q.LastChargeW.ToString("0")))} robots={string.Join(",", sim.Workforce.Robots.Select(r => r.Tile + ":" + (r.Task.HasValue ? r.Task.Value.Kind.ToString() : "idle") + "/" + r.Activity + "/" + r.Battery.UsableWh.ToString("0") + "Wh/cond" + r.Condition.ToString("0.00") + "/sd" + r.IsShutDown))}");
                int day = hour / 24;
                if (day != last && (day % 10 == 0 || (full && day < 8)))
                {
                    last = day;
                    LogLine(log, $"d{day,3} M={sim.MilestonesReached} demand={sim.DemandW / 1e6,6:0.00}MW gen={sim.GenerationW / 1e6,6:0.0}MW batt={sim.BatteryCapacityWh / 1e6,4:0}MWh " +
                                   $"robots={sim.Workforce.Robots.Count,2}(chg {sim.Workforce.Robots.Count(r => r.Activity == RobotActivity.Charging)}, {sim.Workforce.Robots.Sum(r => r.Battery.UsableWh) / 1000.0:0.0}kWh) q={sim.ConstructionQueueCount,2} chargers+{chargerHops} " +
                                   $"rock={sim.Materials[Material.Rock] / 1e3:0}t fe={sim.Materials[Material.Iron] / 1e3:0}t cu={sim.Materials[Material.Copper]:0} li={sim.Materials[Material.Lithium]:0} | robot: {(robotNote.Length > 0 ? robotNote : "-")}");
                }
            }
            double miningWh = sim.MiningWorkHours * RobotSpecs.MinePowerW + sim.ComminutionWh;
            double share = generatedWh > 0.0 ? miningWh / generatedWh : 0.0;
            string verdict = (share > 0.5 ? " ABSURD: mining takes over half of generation." : "") + (firstShortDay >= 0 ? $" ABSURD: ran out of iron or rock on day {firstShortDay} before milestone 2." : "");
            yearlyOut.AddRange(yearRows);
            string summary = $"{name} ({(newGame ? $"new game, landing {sim.BaseTileId}, rulebook v{sim.RulebookVersion}; " : "")}longest continuous travel {longestTravel:0} h): {days} d, milestones {sim.MilestonesReached} (M1 day {(milestone1Day < 0 ? "never" : milestone1Day.ToString())}, M2 day {(milestone2Day < 0 ? "never" : milestone2Day.ToString())}), deposits used up {exhausted} [{string.Join(", ", exhaustedWhat)}], rock moved {sim.RockMovedKg / 1000.0:0} t, tailings {sim.TailingsKg / 1000.0:0} t, mining energy {miningWh / 1e6:0.0} MWh (crushing {sim.ComminutionWh / 1e6:0.0}) of {generatedWh / 1e6:0} MWh generated = {share * 100.0:0.0} %.{verdict}";
            foreach (int ot in new HashSet<int>(sim.Workforce.Tasks.Open.Where(q => q.Task.Kind == TaskKind.Build).Select(q => q.Task.Tile))) { string txt = sim.OutpostText(ot); if (txt.Length > 0) summary += $" Outpost {ot}: {txt}."; }
            {
                var stuck = new List<string>();
                for (int qt = 0; qt < sim.TileCount; qt++) for (int qs = 0; qs < sim.SlotCount(qt); qs++) if (sim.GetBuilding(qt, qs) != BuildingType.None && sim.IsUnderConstruction(qt, qs)) stuck.Add($"{sim.GetBuilding(qt, qs)}@{qt}.{qs} {sim.ConstructionProgress(qt, qs) * 100.0:0}%");
                int panelCount = 0, powered = sim.PoweredTileCount;
                for (int qt = 0; qt < sim.TileCount; qt++) for (int qs = 0; qs < sim.SlotCount(qt); qs++) if (sim.GetBuilding(qt, qs) == BuildingType.SolarPanel && !sim.IsUnderConstruction(qt, qs)) panelCount++;
                summary += " Build tasks: " + string.Join(" | ", sim.Workforce.Tasks.Open.Where(q => q.Task.Kind == TaskKind.Build).Take(4).Select(q => $"@{q.Task.Tile} {q.State} {q.Reason}")) + ". Hauls: " + string.Join(" | ", sim.HaulOrders().Take(4).Select(h => $"{h.Material} {h.Kg:0} {h.From}>{h.To} {(sim.HaulBlockedReason(h.Id) ?? "ok")}")) + ". Stock at 472: Cu " + sim.KgAt(472, Material.Copper).ToString("0") + " Fe " + sim.KgAt(472, Material.Iron).ToString("0") + ".";
                foreach (int ht in Enumerable.Range(0, sim.TileCount))
                    for (int hs = 0; hs < sim.SlotCount(ht); hs++)
                        if (sim.GetBuilding(ht, hs) == BuildingType.HighVoltageLine && sim.IsUnderConstruction(ht, hs))
                        {
                            var rec = sim.Workforce.Tasks.Open.FirstOrDefault(q => q.Task.Kind == TaskKind.Build && q.Task.Tile == ht);
                            summary += $" HV SITE @{ht}.{hs} progress {sim.ConstructionProgress(ht, hs):0.00}, task {(rec == null ? "NONE open" : rec.State + " " + rec.Reason)}, reach problem '{sim.WorkReachProblem(ht)}', copper {sim.Materials[Material.Copper]:0} kg, aluminium {sim.Materials[Material.Aluminium]:0} kg, ALL HAULS: {string.Join(" | ", sim.HaulOrders().Select(o => $"#{o.Id} {o.Material} {o.Kg:0}kg {o.From}>{o.To} {(o.Loaded ? "loaded" : "waiting")} R{o.RobotId}"))}; ROBOTS: {string.Join(" | ", sim.Workforce.Robots.Select(q => $"R{q.Id} {q.Kind} tile {q.Tile} {(q.Task.HasValue ? q.Task.Value.Kind + "@" + q.Task.Value.Tile : "no task")} {q.Activity}"))}; payload base->site {sim.FeasiblePayloadKg(sim.BaseTileId, ht, 490.0):0} kg, mine 496->site {sim.FeasiblePayloadKg(496, ht, 490.0):0} kg; MINE->SITE: {sim.HaulCostText(496, ht, 44.0)}; copper at 496 {sim.KgAt(496, Material.Copper):0} kg, rock at 496 {sim.KgAt(496, Material.Rock):0} kg; BASE->SITE: {sim.HaulCostText(sim.BaseTileId, ht, 44.0)}; sites under construction at the base tile: {string.Join(" ", Enumerable.Range(0, sim.SlotCount(sim.BaseTileId)).Where(q => sim.GetBuilding(sim.BaseTileId, q) != BuildingType.None && sim.IsUnderConstruction(sim.BaseTileId, q)).Select(q => sim.GetBuilding(sim.BaseTileId, q) + "." + q))}; copper held for hauls out of the base {sim.HaulOrders().Where(o => o.From == sim.BaseTileId && !o.Loaded && o.Material == Material.Copper).Sum(o => o.Kg):0} kg; room for copper at the site tile {sim.RoomAt(ht, Material.Copper):0} kg, yards there {sim.StorageCount(ht, BuildingType.StorageYard)}; stock at the site tile: Cu {sim.KgAt(ht, Material.Copper):0} Fe {sim.KgAt(ht, Material.Iron):0} Rock {sim.KgAt(ht, Material.Rock):0}, at base {sim.BaseTileId}: Cu {sim.KgAt(sim.BaseTileId, Material.Copper):0} Fe {sim.KgAt(sim.BaseTileId, Material.Iron):0}; bill {sim.BillToBuild(BuildingType.HighVoltageLine)}; all open build tasks: {string.Join(" | ", sim.Workforce.Tasks.Open.Where(q => q.Task.Kind == TaskKind.Build).Take(8).Select(q => "@" + q.Task.Tile + "." + q.Task.Slot + " " + q.State + " " + q.Reason))}.";
                        }
                summary += $" Panels built {panelCount}, powered tiles {powered}, sites waiting: {(stuck.Count == 0 ? "none" : string.Join(", ", stuck.Take(6)))}.";
            }
            if (stuckNotes.Count > 0) summary += " " + string.Join(" || ", stuckNotes.Take(200));
            summary += " Ore ledger (crushing kWh | mined kg | left at the mine tile | at base): " + string.Join("; ", sim.ComminutionWhByOre.OrderByDescending(kv => kv.Value).Take(5).Select(kv => $"{kv.Key.Material}@{kv.Key.Tile} {kv.Value / 1000.0:0} | {sim.MinedByOreTile.GetValueOrDefault(kv.Key):0} | {sim.KgAt(kv.Key.Tile, kv.Key.Material):0} | {sim.KgAt(home, kv.Key.Material):0}")) + ".";
            if (target.TryGetValue(Material.Copper, out int cuTile) && cuTile > 0) summary += $" Copper tile {cuTile}: payload per trip {sim.FeasiblePayloadKg(cuTile, home, PlanetSimulation.BasePayloadKg):0} kg, mined {sim.Deposits.MinedKg(cuTile, Material.Copper) / days:0.0} kg a day on average, {sim.HaulTotals.KgMoved / 1000.0:0} t hauled in all, {sim.HaulTotals.Wh / 1e6:0.0} MWh spent hauling.";
            { int hv = sim.WireLinks().Count(q => q.HighVoltage && q.Built); summary += $" HV TRUNK: {hvPlaced} ordered, {hvSalvaged} panels taken down for posts ({(hvProblem.Length > 0 ? "last refusal: " + hvProblem : "none refused")}; thin tile {sim.ThinLinesTile}, thin share {sim.ThinLinesShare:0.00}), {hv} built (each one tile of conductor: {KardashevAscent.Simulation.Resources.BuildCosts.CableCopperKg:0} kg copper or {KardashevAscent.Simulation.Resources.BuildCosts.CableCopperKg * KardashevAscent.Simulation.Resources.StandIns.AluminiumPerCopperKg:0} kg aluminium, plus iron and rock); copper in stock {sim.Materials[Material.Copper]:0} kg, aluminium {sim.Materials[Material.Aluminium]:0} kg."; }
            if (peakNote.Length > 0) summary += " GENERATION CHECK: " + peakNote + ".";
            { string ledger = MassLedgerTests.Reconcile(sim, Materials.All.ToDictionary(m => m, m => 0.0)); summary += " LEDGER: " + (ledger.Length == 0 ? "reconciled." : ledger) + $" SCRAP held: iron {sim.MassHeldKg(Material.IronScrap):0} kg, copper {sim.MassHeldKg(Material.CopperScrap):0} kg, aluminium {sim.MassHeldKg(Material.AluminiumScrap):0} kg."; }
            { int bats = 0, naBats = 0; for (int t = 0; t < sim.TileCount; t++) for (int s = 0; s < sim.SlotCount(t); s++) if (sim.GetBuilding(t, s) == BuildingType.Battery && !sim.IsUnderConstruction(t, s)) { bats++; if ((sim.StandInsAt(t, s) & StandIn.SodiumForLithium) != 0) naBats++; }
              summary += $" BACKLOG RULE: {naExtra} extra workshop+cell, batteries built {bats} ({naBats} sodium)."; }
            summary += $" SODIUM RULE: electrolyser {(naFirstDay < 0 ? "never" : "day " + naFirstDay)}, salt tile {saltTile}, sodium made {naMadeKg:0} kg. POWER LINE RULE: advised {plAdvised} site-days ({plNoCopper} held for copper or no way), {plWires.Count} wires, {plWires.Count(w => w.Powered >= 0)} powered, {plWires.Count(w => w.ChargerSlot >= 0)} chargers [{string.Join("; ", plWires.Select(w => $"day {w.Ordered} to {w.Tile} for site {w.Site}, {w.Pieces} pieces, copper {w.Copper:0}, powered day {w.Powered}, ended day {w.Done} {w.Note}"))}].";
            summary += $" REACH: {Enumerable.Range(0, sim.TileCount).Count(t => t != home && !sim.GetTile(t).IsWater && sim.IsOpenGround(t) && sim.Routes != null && !double.IsInfinity(sim.Routes.HoursBetween(home, t)) && sim.FeasiblePayloadKg(home, t, PlanetSimulation.BasePayloadKg) >= PlanetSimulation.MinHaulLoadKg)} tiles take a load from the base, METAL CORRODED lithium {(sim.Chemistry.LostKg.TryGetValue(Material.Lithium, out double liGone) ? liGone : 0.0):0} kg sodium {(sim.Chemistry.LostKg.TryGetValue(Material.Sodium, out double naGone) ? naGone : 0.0):0} kg, robots destroyed {sim.RobotsDestroyed}, upgraded haulers {sim.Workforce.Robots.Count(r => r.Has(RobotModule.BigBattery) && r.Has(RobotModule.ThermalInsulation))}, stand-in restarts {sim.StandInRestarts} [{string.Join("; ", sim.StandInRestartNotes)}].";
            if (accN > 0) summary += $" GRID SPLIT (MW): served colony {accServed / accN / 1e6:0.0} of which baseline {accBase / accN / 1e6:0.0}; dock/critical {accDock / accN / 1e6:0.00}; priority {accPri / accN / 1e6:0.00}; top-up {accTop / accN / 1e6:0.00}; battery charge {accChg / accN / 1e6:0.0}."
                + $" DEMAND TABLE (last 30 days, means, MW): generation {accGen / accN / 1e6:0.0}, curtailed {accCurt / accN / 1e6:0.0}, colony demand {accDemand / accN / 1e6:0.0} (baseline {sim.BaseDemandW / 1e6:0.00} now; target {sim.DemandTargetW / 1e6:0.0}), battery charging {accBattChg / accN / 1e6:0.0}, robot charging {accRobot / accN / 1e6:0.00}, workshop+refinery+crushing {accShop / accN / 1e6:0.00}, counted as used by the milestone {accKard / accN / 1e6:0.0}; battery at dawn {(dawnSoc.Count > 0 ? dawnSoc.Average() * 100.0 : double.NaN):0} % of {sim.BatteryCapacityWh / 1e6:0} MWh.";
            summary += $" CHARGERS NEAR WORK: {(NearChargerRule ? "on" : "off")}, {nearChargers} placed, {nearWires} wire days" + (nearNotes.Count > 0 ? " [" + string.Join("; ", nearNotes) + "]" : "") + ".";
            {
                var bh = nearBuiltHours.OrderBy(x => x).ToList();
                summary += $" Charger placement to built: {bh.Count} built" + (bh.Count > 0 ? $", median {bh[bh.Count / 2]} h, max {bh[bh.Count - 1]} h" : "")
                    + (nearSites.Count > 0 ? $"; {nearSites.Count} still sites (oldest {nearSites.Max(x => 24 * days - x.Placed)} h)" : "") + ".";
            }
            if (outpostNotes.Count > 0) summary += " Outpost candidates tried: " + string.Join(" | ", outpostNotes.Take(4)) + ".";
            var blockers = sim.Workforce.Tasks.Open.Where(q => q.State == TaskState.AssistanceNeeded || q.State == TaskState.Blocked).Take(4).Select(q => $"{q.Task.Kind}@{q.Task.Tile}: {q.Reason}");
            var deaths = sim.OperationsLog.Where(o => o.Quantity == "Robot destroyed").Take(2).Select(o => o.Text);
            if (lostNotes.Count > 0) summary += " LAST SEEN BEFORE LOSS: " + string.Join(" || ", lostNotes.Take(3)) + ".";
            if (deaths.Any()) summary += " Deaths: " + string.Join(" | ", deaths) + ".";
            if (log.Length > 1_000_000) summary += $" BOT LOG {log.Length} chars (longest lines cut at 4,000).";
            if (ProfileOn) summary += " " + ProfileReport(24 * days);
            summary += stalledNote;
            summary += $" ALUMINIUM RULE: fired day {(aluFirstDay < 0 ? "never" : aluFirstDay.ToString())}, alumina plants {sim.RefineryCount(RefineryKind.AluminaPlant)}, electrolysers {sim.RefineryCount(RefineryKind.Electrolyser)}, aluminium made {aluMadeKg:0} kg, refinery power now {sim.RefineryPowerW / 1e3:0.0} kW, aluminium stock {sim.Materials[Material.Aluminium]:0} kg.";
            summary += " First blockers: " + (blockers.Any() ? string.Join(" | ", blockers) : "none") + $". Final state: demand {sim.DemandW / 1e6:0.0} MW (target {sim.DemandTargetW / 1e6:0.0}), generation now {sim.GenerationW / 1e6:0.0} MW, day-average power {sim.DayAveragePowerW / 1e6:0.00} MW (M1 needs {Kardashev.PowerForMilestone(1, sim.TypeITargetW) / 1e6:0.0} MW, M2 {Kardashev.PowerForMilestone(2, sim.TypeITargetW) / 1e6:0.0} MW), battery {sim.BatteryCapacityWh / 1e6:0} MWh, robots {sim.Workforce.Robots.Count}, stock Fe {sim.Materials[Material.Iron] / 1e3:0.0} t Cu {sim.Materials[Material.Copper]:0} kg Li {sim.Materials[Material.Lithium]:0} kg rock {sim.Materials[Material.Rock] / 1e3:0} t, construction queue {sim.ConstructionQueueCount}, shortfall {string.Join(", ", Materials.All.Where(m => sim.ConstructionShortfall[m] > 0.01).Select(m => m + " " + sim.ConstructionShortfall[m].ToString("0")))}.";
            return (full ? log + "\n" : "") + summary;
        }

        /// <summary>True when the tile is on the lander grid or an island with a source; otherwise lays the next power line toward the grid (one per call) and returns false.</summary>
        internal static bool Powered(PlanetSimulation sim, HexSphere sphere, int tile)
        {
            if (sim.IsPowered(tile) || sim.IslandHasSource(tile)) return true;
            var seen = new HashSet<int> { tile };
            var prev = new Dictionary<int, int>();
            var queue = new Queue<int>(); queue.Enqueue(tile);
            int goal = -1;
            while (queue.Count > 0 && goal < 0)
            {
                int a = queue.Dequeue();
                foreach (int nb in sphere.Neighbors[a])
                    if (!sim.GetTile(nb).IsWater && seen.Add(nb)) { prev[nb] = a; if (sim.IsPowered(nb)) { goal = nb; break; } queue.Enqueue(nb); }
            }
            if (goal < 0) return false;
            int link = goal; int cur = prev[goal];
            while (true)
            {
                bool hasLine = Enumerable.Range(0, sim.SlotCount(cur)).Any(sl => sim.GetBuilding(cur, sl) == BuildingType.PowerLine);
                if (!hasLine)
                {
                    for (int sl = 0; sl < sim.SlotCount(cur); sl++) if (sim.PlacePowerLine(cur, sl, link)) return false;
                    return false;
                }
                if (cur == tile) return sim.IsPowered(tile);
                link = cur; cur = prev[cur];
            }
        }

        /// <summary>Set false to run the bot without the trunk upgrade (the old behaviour).</summary>
    public static bool UpgradeTrunk = true;
    static string hvProblem = "";
    static int hvSalvaged;
    static int FreeSlots(PlanetSimulation sim, int tile) { int n = 0; for (int q = 0; q < sim.SlotCount(tile); q++) if (sim.CanPlace(BuildingType.SolarPanel, tile, q)) n++; return n; }

    /// <summary>Put a high-voltage line next to each overloaded plain line on the way to the lander, most loaded first. Returns how many were ordered.</summary>
    internal static int UpgradeThinLines(PlanetSimulation sim, int home, int most)
    {
        var links = sim.WireLinks().ToList();
        var dist = new Dictionary<int, int> { [home] = 0 };
        var queue = new Queue<int>(); queue.Enqueue(home);
        while (queue.Count > 0)
        {
            int a = queue.Dequeue();
            foreach (var l in links)
            {
                int b = l.From == a ? l.To : l.To == a ? l.From : -1;
                if (b >= 0 && !dist.ContainsKey(b)) { dist[b] = dist[a] + 1; queue.Enqueue(b); }
            }
        }
        int ordered = 0;
        foreach (int t in dist.Keys.Where(q => sim.IsLineOverloaded(q) || (q == sim.ThinLinesTile && sim.ThinLinesShare > 0.02) || (GridPace && sim.LineFlowW(q) >= 0.7 * PlanetSimulation.LineCapacityPlainW)).OrderByDescending(q => q == sim.ThinLinesTile ? double.MaxValue : sim.LineFlowW(q)).ToList())
        {
            foreach (var l in links.Where(q => !q.HighVoltage && q.Built && (q.From == t || q.To == t)))
            {
                int u = l.From == t ? l.To : l.From;
                if (!dist.ContainsKey(u)) continue;   // the flagged tile may be either end of the thin line (at the lander it is the child side)
                if (links.Any(q => q.HighVoltage && ((q.From == t && q.To == u) || (q.From == u && q.To == t)))) continue;
                if (sim.PlaceWire(t, u, true)) { ordered++; if (ordered >= most) break; continue; }
                hvProblem = sim.WireProblem;
                // no room for the post: take down exactly one panel on the more loaded tile (all bot panels share one orientation, so the last-placed one is as good as any) and the next day's order places the post
                if (hvProblem.StartsWith("No room") && !Enumerable.Range(0, sim.SlotCount(t)).Any(q => sim.IsSalvageOrdered(t, q) && sim.GetBuilding(t, q) == BuildingType.SolarPanel))
                {
                    int victim = Enumerable.Range(0, sim.SlotCount(t)).Where(q => sim.GetBuilding(t, q) == BuildingType.SolarPanel && !sim.IsUnderConstruction(t, q)).DefaultIfEmpty(-1).Max();
                    if (victim >= 0 && sim.OrderSalvage(t, victim)) hvSalvaged++;
                }
            }
            if (ordered >= most) break;
        }
        return ordered;
    }

    internal static List<int> LandByDistance(PlanetSimulation sim, HexSphere sphere, int home)
        {
            var order = new List<int>();
            var seen = new HashSet<int> { home };
            var queue = new Queue<int>();
            queue.Enqueue(home);
            while (queue.Count > 0)
            {
                int a = queue.Dequeue();
                if (!sim.GetTile(a).IsWater) order.Add(a);
                foreach (int nb in sphere.Neighbors[a]) if (seen.Add(nb)) queue.Enqueue(nb);
            }
            return order;
        }

        /// <summary>Tile-steps between two tiles over the sphere (breadth first; fine for a few hundred tiles).</summary>
        static int Hops(HexSphere sphere, int from, int to)
        {
            if (from == to) return 0;
            var seen = new HashSet<int> { from };
            var frontier = new List<int> { from };
            for (int d = 1; d < 60; d++)
            {
                var next = new List<int>();
                foreach (int a in frontier)
                    foreach (int nb in sphere.Neighbors[a])
                    {
                        if (nb == to) return d;
                        if (seen.Add(nb)) next.Add(nb);
                    }
                frontier = next;
            }
            return 99;
        }
    }
}
