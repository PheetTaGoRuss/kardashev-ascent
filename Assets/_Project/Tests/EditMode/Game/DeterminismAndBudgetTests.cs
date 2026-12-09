using System;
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
            PlanetSimulation.LegacyLogisticsForTests = legacy;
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
            finally { PlanetSimulation.LegacyLogisticsForTests = false; }
        }

        [Test]
        public void TheIndexedLogistics_GiveTheSameHaulsAndTasks_AsTheOldScans()
        {
            string old = RunLogistics(true, out int oldPushes), indexed = RunLogistics(false, out int pushes);
            Assert.Greater(oldPushes, 0, "the mines pushed ore home, so the pass under test ran");
            Assert.AreEqual(oldPushes, pushes);
            Assert.AreEqual(old, indexed);
        }

        /// <summary>Haul plans between tiles out to 12 hops, with battery yards (stops) every few hops, at several loads: as text.</summary>
        static string Plans(bool legacy)
        {
            PlanetSimulation.LegacyLogisticsForTests = legacy;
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
                var sb = new StringBuilder();
                foreach (int a in ring.Prepend(b))
                    foreach (int c in ring.Prepend(b))
                        foreach (double kg in new[] { 0.0, 20.0, 80.0, 300.0 })
                        {
                            var plan = sim.PlanHaul(a, c, kg);
                            sb.Append(a).Append('>').Append(c).Append('@').Append(kg).Append(':').Append(plan.Feasible).Append(' ')
                              .Append(string.Join(",", plan.Stops)).Append(' ').Append(plan.Hours.ToString("R")).Append('\n');
                        }
                return sb.ToString();
            }
            finally { PlanetSimulation.LegacyLogisticsForTests = false; }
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
