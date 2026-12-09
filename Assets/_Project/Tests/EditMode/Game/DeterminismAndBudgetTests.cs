using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>
    /// Workforce v2 stage H part 1: the simulation gives the same result for the same orders (determinism), reading it through the UI getters changes nothing, and a large colony
    /// stays inside a time budget. Tests and measurement only.
    /// </summary>
    public class DeterminismAndBudgetTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        /// <summary>
        /// A wired mesh around the lander, plain lines out to three rings with full panel tiles beyond the first, so the lines overload at noon and the
        /// curtailment loop runs many rounds. Per tick: which lines overload (exact) and the flow's numbers.
        /// </summary>
        static (List<string> Discrete, List<double> Values, int OverloadTicks) FlowRun(bool legacy)
        {
            PlanetSimulation.LegacyPathsForTests = legacy;
            try
            {
                var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { WiredGrid = true };
                sim.Debug.FreeBuilding = true;
                bool Open(int t) => !sim.GetTile(t).IsWater && sim.IsOpenGround(t);
                var ring = new Dictionary<int, int> { [sim.BaseTileId] = 0 };
                var frontier = new List<int> { sim.BaseTileId };
                for (int r = 1; r <= 3; r++)
                {
                    var next = new List<int>();
                    foreach (int t in frontier)
                        foreach (int n in Sphere.Neighbors[t])
                            if (!ring.ContainsKey(n) && Open(n) && sim.PlaceWire(n, t, false)) { ring[n] = r; next.Add(n); }
                    frontier = next;
                }
                // cross links inside each ring make it a mesh, not a tree
                foreach (var kv in ring.ToList())
                    foreach (int n in Sphere.Neighbors[kv.Key])
                        if (n > kv.Key && ring.TryGetValue(n, out int rn) && rn == kv.Value && kv.Value > 0 && sim.CircuitCount(kv.Key, n, 0) == 0) sim.PlaceWire(n, kv.Key, false);
                foreach (var kv in ring) if (kv.Value >= 2) for (int s = 0; s < sim.SlotCount(kv.Key); s++) sim.PlacePanel(kv.Key, s, 0.35, Math.PI);
                sim.WireAllBuildings();
                var discrete = new List<string>(); var values = new List<double>(); int overloadTicks = 0;
                var tiles = ring.Keys.OrderBy(t => t).ToList();
                for (int i = 0; i < 96 * 2; i++)
                {
                    sim.Tick(0.25);
                    string over = string.Join(",", tiles.Where(sim.IsLineOverloaded));
                    if (over.Length > 0) overloadTicks++;
                    discrete.Add(over);
                    values.Add(sim.GenerationW); values.Add(sim.TransmissionLossW); values.Add(sim.CurtailedW); values.Add(sim.KardashevPowerW);
                }
                return (discrete, values, overloadTicks);
            }
            finally { PlanetSimulation.LegacyPathsForTests = false; }
        }

        [Test]
        public void TheAcceleratedFlow_OverloadsTheSameLines_AndGivesThePowerThePlainSolveSettlesAt()
        {
            // the old plain fixed point, given the steps to settle (with 100 it often stopped short and the flow cut every generator by 20 %)
            PlanetSimulation.LegacyFlowIterationsForTests = 5000;
            (List<string> Discrete, List<double> Values, int OverloadTicks) old;
            try { old = FlowRun(true); } finally { PlanetSimulation.LegacyFlowIterationsForTests = 100; }
            var now = FlowRun(false);
            Assert.Greater(old.OverloadTicks, 10, "the lines must overload for the curtailment rounds to run");
            CollectionAssert.AreEqual(old.Discrete, now.Discrete, "which lines overload, tick by tick");
            Assert.AreEqual(old.Values.Count, now.Values.Count);
            for (int i = 0; i < old.Values.Count; i++)
            {
                // on the scale of the tick's flow (its generation): curtailment and loss are small differences of large numbers
                double scale = Math.Max(1.0, Math.Max(Math.Abs(old.Values[i - i % 4]), Math.Abs(old.Values[i])));
                Assert.AreEqual(old.Values[i], now.Values[i], 1e-9 * scale, $"value {i % 4} at tick {i / 4}: within the solver's own 1e-10 tolerance");
            }
        }

        [Test]
        public void ThePlainSolveStoppedShort_NearTheLimits_AndCutEveryGenerator()
        {
            // what the accelerated solve fixes: with the old 100-step limit the same colony delivers less at some ticks
            var shortOld = FlowRun(true);
            var now = FlowRun(false);
            int lower = 0;
            for (int i = 0; i < now.Values.Count; i += 4) if (shortOld.Values[i] < now.Values[i] * (1.0 - 1e-6)) lower++;
            Assert.Greater(lower, 0, "the old limit cut generation at some ticks");
        }

        static List<double> SolarRun(bool legacy)
        {
            PlanetSimulation.LegacyPathsForTests = legacy;
            try
            {
                var sim = new PlanetSimulation(Sphere, Surface, Earthlike);
                int b = sim.BaseTileId;
                // two tilts and two facings sharing tiles, so the per-pass cache sees both hits and misses
                for (int s = 0; s < sim.SlotCount(b); s++) sim.PlacePanel(b, s, s % 2 == 0 ? 0.35 : 0.6, s % 3 == 0 ? 0.0 : Math.PI);
                foreach (int n in Sphere.Neighbors[b].Where(t => !sim.GetTile(t).IsWater && sim.IsOpenGround(t)))
                    for (int s = 0; s < sim.SlotCount(n); s++) sim.PlacePanel(n, s, 0.35, Math.PI);
                var power = new List<double>();
                for (int i = 0; i < 96 * 3; i++) { sim.Tick(0.25); power.Add(sim.GenerationW); power.Add(sim.KardashevPowerW); }
                return power;
            }
            finally { PlanetSimulation.LegacyPathsForTests = false; }
        }

        [Test]
        public void TheCachedPanelPower_IsTheSameToTheBit()
        {
            var old = SolarRun(true);
            Assert.Greater(old.Max(), 0.0);
            CollectionAssert.AreEqual(old, SolarRun(false));
        }

        static string LineReadingsRun(bool legacy)
        {
            PlanetSimulation.LegacyPathsForTests = legacy;
            try
            {
                var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { WiredGrid = true };
                sim.Debug.FreeBuilding = true;
                foreach (Material m in Materials.All) sim.Materials.Add(m, 1000.0);
                var chain = new List<int> { sim.BaseTileId };
                for (int i = 0; i < 3; i++)
                {
                    int next = Sphere.Neighbors[chain[chain.Count - 1]].First(n => !chain.Contains(n) && !chain.Any(c => c != chain[chain.Count - 1] && Sphere.Neighbors[c].Contains(n)) && !sim.GetTile(n).IsWater && sim.IsOpenGround(n));
                    Assert.IsTrue(sim.PlaceWire(next, chain[chain.Count - 1], false));
                    chain.Add(next);
                }
                for (int s = 1; s < 6; s++) sim.PlacePanel(chain[3], s, 0.35, Math.PI);
                sim.WireAllBuildings();
                sim.Tick(1.0);
                Assert.IsTrue(sim.InstallLineMeter(chain[3]), "a metered line");
                Assert.IsTrue(sim.InspectLine(chain[2]), "an inspected line; chain[1]'s line has neither");
                for (int d = 0; d < 5; d++) sim.Tick(24.0);
                return string.Join(",", sim.KnowledgeStore.All().Select(o => $"{o.Subject}{o.Quantity}{o.Value:R}@{o.ObservedAt:R}"));
            }
            finally { PlanetSimulation.LegacyPathsForTests = false; }
        }

        [Test]
        public void TheDailyLineReadings_FromMeteredAndInspectedLinesOnly_AreTheSameRecords()
        {
            string old = LineReadingsRun(true);
            StringAssert.Contains("LineFlow", old);
            Assert.AreEqual(old, LineReadingsRun(false));
        }

        /// <summary>A small colony with some of everything: panels, a battery, a Workshop with a robot order, a survey and a mine.</summary>
        static PlanetSimulation Colony()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike);
            foreach (Material m in Materials.All) sim.Materials.Add(m, 5000.0);
            int b = sim.BaseTileId;
            for (int s = 0; s < 5; s++) sim.PlacePanel(b, s, 0.5, 0.0);
            sim.PlaceBattery(b, 6);
            sim.PlaceWorkshop(b, 7);
            sim.OrderRobot(RobotKind.General);
            sim.OrderMining(b, Material.Rock);
            int[] near = Sphere.Neighbors[b];
            sim.OrderSurvey(near[0]);
            return sim;
        }

        /// <summary>The state that matters, as text: time, power, stock, robots, buildings, hauls and jobs. Doubles in round-trip format, so any difference shows.</summary>
        static string Digest(PlanetSimulation sim)
        {
            var sb = new StringBuilder();
            sb.Append("t=").Append(sim.TimeHours.ToString("R")).Append(" gen=").Append(sim.GenerationW.ToString("R")).Append(" dem=").Append(sim.DemandW.ToString("R")).Append('\n');
            foreach (Material m in Materials.All) sb.Append(m).Append('=').Append(sim.Materials[m].ToString("R")).Append(' ');
            sb.Append('\n');
            foreach (Robot r in sim.Workforce.Robots)
                sb.Append('R').Append(r.Id).Append('@').Append(r.Tile).Append(' ').Append(r.Activity).Append(' ')
                  .Append(r.Task.HasValue ? r.Task.Value.Kind + "/" + r.Task.Value.Tile + "/" + r.Task.Value.Slot : "none").Append(' ')
                  .Append(r.Battery.StoredWh.ToString("R")).Append(' ').Append(r.Condition.ToString("R")).Append('\n');
            for (int t = 0; t < sim.TileCount; t++)
                for (int s = 0; s < sim.SlotCount(t); s++)
                {
                    BuildingType bt = sim.GetBuilding(t, s);
                    if (bt != BuildingType.None) sb.Append(t).Append('.').Append(s).Append(':').Append(bt).Append(sim.IsUnderConstruction(t, s) ? "*" : "").Append(' ');
                }
            sb.Append('\n');
            foreach (var h in sim.HaulOrders())
                sb.Append("H").Append(h.Id).Append(' ').Append(h.Material).Append(' ').Append(h.Kg.ToString("R")).Append(' ').Append(h.From).Append('>').Append(h.To).Append(" r").Append(h.RobotId).Append('\n');
            foreach (ManufacturingJob j in sim.Jobs) sb.Append(j.Kind).Append(' ').Append(j.DoneHours.ToString("R")).Append('\n');
            return sb.ToString();
        }

        static string Run(bool readUi, double days)
        {
            PlanetSimulation sim = Colony();
            for (int h = 0; h < (int)(days * 24.0); h++)
            {
                sim.Tick(1.0);
                if (!readUi) continue;
                // the read-only getters the UI calls: none of them may change the simulation
                for (int t = 0; t < sim.TileCount; t += 7) sim.SupplyProblem(t);
                foreach (var hl in sim.HaulOrders()) sim.HaulBlockedReason(hl.Id);
                foreach (var rec in sim.Workforce.Tasks.Open) { string _ = rec.Reason; }
                _ = sim.OpenWork();
                _ = sim.Jobs.Count;
            }
            return Digest(sim);
        }

        [Test]
        public void TwoIdenticalColonies_GiveTheSameState_After30Days()
        {
            string a = Run(false, 30.0), b = Run(false, 30.0);
            Assert.AreEqual(a, b);
        }

        /// <summary>A colony with logistics on: two mines off the base whose ore is pushed home, and a stock target on a neighbour; the digest after 12 days.</summary>
        static string RunLogistics(bool legacy, out int pushes)
        {
            PlanetSimulation.LegacyPathsForTests = legacy;
            try
            {
                var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, WeatherEnabled = false, ChemistryEnabled = false };
                sim.Debug.FreeBuilding = true;
                int b = sim.BaseTileId;
                sim.DebugSurveyAll(); sim.PlaceChargingStation(b, 0); sim.PlacePanel(b, 1, 0.35, Math.PI); sim.PlaceBattery(b, 2); sim.WireAllBuildings();
                var mines = new System.Collections.Generic.HashSet<int>();
                foreach (Material m in new[] { Material.Lithium, Material.Iron })
                {
                    int tile = Enumerable.Range(0, sim.TileCount).First(q => !sim.GetTile(q).IsWater && sim.Deposits.GradeOf(q, m) > 0.0 && q != b && !mines.Contains(q)
                                                                       && sim.IsOpenGround(q) && sim.Routes.HoursBetween(b, q) < 12.0);
                    Assert.IsTrue(sim.PlaceStorage(sim.StoreFor(m), tile, 5)); sim.PlaceChargingStation(tile, 6); sim.PlacePanel(tile, 7, 0.35, Math.PI);
                    Assert.IsTrue(sim.OrderMining(tile, m));
                    mines.Add(tile);
                }
                foreach (int n in Sphere.Neighbors[b])
                    if (!sim.GetTile(n).IsWater && sim.IsOpenGround(n) && !mines.Contains(n)) { sim.SetStockTarget(n, Material.Iron, 400.0); break; }
                var pushed = new System.Collections.Generic.HashSet<int>();
                for (int h = 0; h < 12 * 24; h++)
                {
                    sim.Tick(1.0);
                    foreach (var o in sim.HaulOrders()) if (o.To == b && mines.Contains(o.From)) pushed.Add(o.Id);
                }
                pushes = pushed.Count;
                return Digest(sim);
            }
            finally { PlanetSimulation.LegacyPathsForTests = false; }
        }

        [Test]
        public void TheIndexedLogistics_GiveTheSameHaulsAndTasks_AsTheOldScans()
        {
            string old = RunLogistics(true, out int oldPushes), indexed = RunLogistics(false, out int pushes);
            Assert.Greater(oldPushes, 0, "the mines pushed ore home, so the pass under test ran");
            Assert.AreEqual(oldPushes, pushes);
            Assert.AreEqual(old, indexed);
        }

        /// <summary>Haul plans between tiles out to 12 hops, with battery yards (stops) every few hops, at several loads: as text.
        /// With inPass, they are asked inside one planning pass (remembered legs and air), as the mines' payload searches ask them.</summary>
        static string Plans(bool legacy, bool inPass = false)
        {
            PlanetSimulation.LegacyPathsForTests = legacy;
            try
            {
                var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, WeatherEnabled = false };
                sim.Debug.FreeBuilding = true;
                int b = sim.BaseTileId;
                var ring = new System.Collections.Generic.List<int>();
                var seen = new System.Collections.Generic.HashSet<int> { b };
                var frontier = new System.Collections.Generic.List<int> { b };
                for (int hop = 1; hop <= 12; hop++)
                {
                    frontier = frontier.SelectMany(t => Sphere.Neighbors[t]).Where(seen.Add).ToList();
                    int land = frontier.FirstOrDefault(t => !sim.GetTile(t).IsWater && sim.IsOpenGround(t));
                    if (land == 0 && !frontier.Contains(0)) continue;
                    ring.Add(land);
                    if (hop % 3 == 0) for (int sl = 0; sl < sim.SlotCount(land); sl++) if (sim.PlaceBattery(land, sl)) break;
                }
                sim.Tick(0.25);
                return inPass ? sim.InPlanningPassForTests(() => PlanText(sim, b, ring)) : PlanText(sim, b, ring);
            }
            finally { PlanetSimulation.LegacyPathsForTests = false; }
        }

        static string PlanText(PlanetSimulation sim, int b, List<int> ring)
        {
            {
                var sb = new StringBuilder();
                foreach (int a in ring.Prepend(b))
                    foreach (int c in ring.Prepend(b))
                        foreach (double kg in new[] { 0.0, 20.0, 80.0, 300.0 })
                        {
                            var plan = sim.PlanHaul(a, c, kg);
                            sb.Append(a).Append('>').Append(c).Append('@').Append(kg).Append(':').Append(plan.Feasible).Append(' ')
                              .Append(string.Join(",", plan.Stops)).Append(' ').Append(plan.Hours.ToString("R")).Append('\n');
                            if (kg > 0.0) sb.Append("payload ").Append(sim.FeasiblePayloadKg(a, c, kg * 4.0).ToString("R")).Append('\n');
                        }
                return sb.ToString();
            }
        }

        [Test]
        public void TheRememberedAirAlongRoutes_GivesTheSamePlansAndPayloads_AsReadingItFresh()
        {
            string old = Plans(true), inPass = Plans(false, inPass: true);
            StringAssert.Contains(":True ", old, "some hauls are possible");
            StringAssert.Contains("payload ", old);
            Assert.AreEqual(old, inPass);
        }

        [Test]
        public void TheFasterHaulPlans_EqualTheFullSearch_FarAndNear()
        {
            string old = Plans(true), fast = Plans(false);
            StringAssert.Contains(":True ", old, "some hauls are possible");
            StringAssert.Contains(":False ", old, "and some are out of reach, so both prunes are tried");
            Assert.AreEqual(old, fast);
        }

        [Test]
        public void ReadingTheUiGettersEveryHour_ChangesNothing()
        {
            string plain = Run(false, 30.0), watched = Run(true, 30.0);
            Assert.AreEqual(plain, watched);
        }

        [Test]
        public void TheRememberedRangeAnswers_EqualTheFreshOnes_OverAWorkingColonyFor48Hours()
        {
            Workforce.SelfCheckMemos = true;   // every remembered answer is also worked out afresh; a difference throws
            try { MeasureColony(true, double.PositiveInfinity, 48, 120); }
            finally { Workforce.SelfCheckMemos = false; }
        }

        [Test, Category("Performance"), Explicit("500 robots, no open work, for 48 game hours")]
        public void AColonyOf500RobotsWithNoWork_RunsInsideItsBudget() => MeasureColony(false, IdleBudgetMsPerHour);

        [Test, Category("Performance"), Explicit("500 robots with chargers, waiting sites and mining orders, for 48 game hours")]
        public void AWorkingColonyOf500Robots_RunsInsideItsBudget() => MeasureColony(true, WorkingBudgetMsPerHour);

        void MeasureColony(bool working, double budgetMsPerHour, int hoursAsked = 0, int robotCount = 500)
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { ConstructionTimeEnabled = false };
            sim.Debug.UnlockAll = true;
            sim.Debug.InfiniteMaterials = true;
            // a colony that is working, not stuck: chargers for the crew, a hundred waiting construction sites and mining orders, so robots take work, charge and queue
            if (working) for (int c = 0; c < 6; c++) KardashevAscent.Simulation.Tests.TestColony.AddCharger(sim);
            for (int i = 0; i < robotCount; i++) sim.DebugAddRobot(i % 5 == 0 ? RobotKind.Mining : RobotKind.General);
            int built = 0;
            for (int t = 0; t < sim.TileCount && built < (working ? 200 : 300); t++)
                for (int s = 0; s < 3 && built < (working ? 200 : 300); s++)
                    if (sim.PlacePanel(t, s, 0.5, 0.0)) built++;
            if (working)
            {
                sim.ConstructionTimeEnabled = true;
                for (int t = 0; t < sim.TileCount && built < 300; t++)
                    for (int s = 0; s < 3 && built < 300; s++)
                        if (sim.PlacePanel(t, s, 0.5, 0.0)) built++;   // these wait for robots
                for (int k = 0; k < 20; k++) sim.OrderMining(sim.BaseTileId, KardashevAscent.Simulation.Resources.Material.Rock);
            }
            Assert.GreaterOrEqual(built, 300, "300 buildings placed");
            sim.Tick(1.0);   // let the first assignments settle
            SimProfile.Reset();
            SimProfile.On = true;
            var watch = Stopwatch.StartNew();
            int hours = hoursAsked > 0 ? hoursAsked : int.Parse(Environment.GetEnvironmentVariable("KA_PERFHOURS") ?? "48");   // shorter or longer, to measure quickly or to attach a profiler
            for (int h = 0; h < hours; h++) sim.Tick(1.0);
            watch.Stop();
            SimProfile.On = false;
            double msPerHour = watch.Elapsed.TotalMilliseconds / hours;
            var top = SimProfile.Seconds();
            var sb = new StringBuilder($"{(working ? "Working colony" : "Colony with no work")}: {robotCount} robots, {built} buildings, {hours} game hours: {msPerHour:0.0} ms per game hour. Top sections:");
            for (int i = 0; i < Math.Min(12, top.Count); i++) sb.Append($"\n  {top[i].Key}: {top[i].Value:0.00} s");
            TestContext.WriteLine(sb.ToString());
            Assert.Less(msPerHour, budgetMsPerHour, sb.ToString());
        }

        /// <summary>2 x the time measured on the author's machine on 2026-12-01 ([rule] TBD): a regression guard, not a target.</summary>
        const double IdleBudgetMsPerHour = 110.0;   // 2 x about 52 ms per game hour measured on 2026-12-02 after the speed-ups (2134 at the start)
        const double WorkingBudgetMsPerHour = 700.0;   // 2 x about 332 ms per game hour measured on 2026-12-02 (10,527 before the range memo)
    }
}
