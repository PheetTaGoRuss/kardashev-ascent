using System;
using System.Collections.Generic;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Robots
{
    /// <summary>Driving between tiles (spec §10, design D9): routes, terrain pace, gravity, range, charging trips.</summary>
    public class MovementTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        static PlanetSimulation Create() => new PlanetSimulation(Sphere, Surface, Earthlike) { ConstructionTimeEnabled = false };

        /// <summary>A finder that remembers only 8 searches evicts the least recently used; every answer, from memory or worked out again, equals a fresh finder's.</summary>
        [Test]
        public void ASmallRouteCache_EvictsButAlwaysGivesTheFreshAnswer()
        {
            RouteFinder small;
            RouteFinder.CacheCapacityForTests = 8;
            try { small = new RouteFinder(Sphere, Surface); }
            finally { RouteFinder.CacheCapacityForTests = null; }
            int to = Sphere.TileCount / 2;
            var sources = new List<int>();
            for (int t = 0; t < Sphere.TileCount && sources.Count < 40; t += 37) sources.Add(t);
            for (int pass = 0; pass < 3; pass++)
                foreach (int from in pass == 1 ? ((IEnumerable<int>)sources).Reverse() : sources)
                {
                    var fresh = new RouteFinder(Sphere, Surface);
                    Assert.AreEqual(fresh.HoursBetween(from, to), small.HoursBetween(from, to), $"hours {from}>{to}, pass {pass}");
                    Assert.AreEqual(fresh.Route(from, to), small.Route(from, to), $"route {from}>{to}, pass {pass}");
                }
        }

        /// <summary>A land neighbour of the base, and one two hops away (reachable by land).</summary>
        static int LandNeighbour(PlanetSimulation sim, int from, int not = -1)
        {
            foreach (int n in Sphere.Neighbors[from])
                if (!sim.GetTile(n).IsWater && n != not && n != sim.BaseTileId) return n;
            return -1;
        }

        [Test]
        public void HopHours_ByTerrain_WaterImpassable()
        {
            Assert.AreEqual(RouteFinder.FlatHopHours, RouteFinder.HopHours(TerrainType.Lowland));
            Assert.Greater(RouteFinder.HopHours(TerrainType.Mountain), RouteFinder.HopHours(TerrainType.Highland));
            Assert.IsTrue(double.IsInfinity(RouteFinder.HopHours(TerrainType.DeepOcean)));
            Assert.IsTrue(double.IsInfinity(RouteFinder.HopHours(TerrainType.ShallowOcean)));
        }

        [TestCase(9.80665, 1.0)]
        [TestCase(12.1, 1.2339)]
        [TestCase(8.0, 0.8158)]
        public void DrivePower_ScalesWithGravity(double g, double factor)
        {
            var routes = new RouteFinder(Sphere, Surface, g);
            Assert.AreEqual(RouteFinder.BaseDrivePowerW * factor, routes.DrivePowerW, 0.01 * RouteFinder.BaseDrivePowerW);
        }

        [Test]
        public void Routes_AvoidWater_AndAddUpTerrain()
        {
            var routes = new RouteFinder(Sphere, Surface);
            var sim = Create();
            int b = sim.BaseTileId;
            int n = LandNeighbour(sim, b);
            Assert.AreEqual(RouteFinder.HopHours(Surface.Terrain[n]), routes.HoursBetween(b, n), 1e-9);
            CollectionAssert.AreEqual(new[] { n }, routes.Route(b, n));
            double[] all = routes.HoursFrom(b);
            for (int t = 0; t < Sphere.TileCount; t++)
                if (Terrains.IsWater(Surface.Terrain[t]))
                    Assert.IsTrue(double.IsInfinity(all[t]), "never onto water");
            List<int> route = null;
            for (int t = 0; t < Sphere.TileCount && route == null; t++)
                if (!double.IsInfinity(all[t]) && all[t] > 3 * RouteFinder.FlatHopHours) route = routes.Route(b, t);
            Assert.IsNotNull(route);
            double sum = 0.0;
            foreach (int t in route) { Assert.IsFalse(Terrains.IsWater(Surface.Terrain[t])); sum += RouteFinder.HopHours(Surface.Terrain[t]); }
            Assert.AreEqual(all[route[route.Count - 1]], sum, 1e-9);
        }

        [Test]
        public void Survey_OnAnotherTile_TheRobotDrivesThereFirst()
        {
            var sim = Create();
            int n = LandNeighbour(sim, sim.BaseTileId);
            Robot r = sim.Workforce.Robots[0];
            Assert.IsTrue(sim.OrderSurvey(n));
            Assert.IsTrue(r.IsTravelling);
            Assert.AreEqual(n, r.Destination);
            double hop = RouteFinder.HopHours(Surface.Terrain[n]);
            sim.Tick(hop - 0.25);
            Assert.AreEqual(sim.BaseTileId, r.Tile, "still on the way");
            Assert.AreEqual(0.0, sim.SurveyProgress(n), "no work while driving");
            sim.Tick(0.25);
            Assert.AreEqual(n, r.Tile);
            Assert.IsFalse(r.IsTravelling);
            sim.Tick(RobotSpecs.SurveyWorkHours + 0.25);
            PuzzleSolving.SolveSurvey(sim, n);
            Assert.IsTrue(sim.Deposits.IsSurveyed(n), "the cores are in, and the right estimate surveys the tile");
        }

        [Test]
        public void Driving_DrawsDrivePower()
        {
            var sim = Create();
            int n = LandNeighbour(sim, sim.BaseTileId);
            Robot r = sim.Workforce.Robots[0];
            double before = r.Battery.StoredWh;
            sim.OrderSurvey(n);
            sim.Tick(1.0);
            Assert.AreEqual(before - sim.Routes.DrivePowerW / Math.Sqrt(KardashevAscent.Simulation.Energy.Battery.LithiumIonRoundTrip),
                            r.Battery.StoredWh, 1e-6);
        }

        [Test]
        public void OutOfRange_TasksAreNotTaken()
        {
            var sim = Create();
            Robot r = sim.Workforce.Robots[0];
            double[] hours = sim.Routes.HoursFrom(sim.BaseTileId);
            int far = -1;
            for (int t = 0; t < sim.TileCount; t++)
                if (!double.IsInfinity(hours[t]) && sim.Routes.DrivePowerW * 2.0 * hours[t] > 0.8 * RobotSpecs.BatteryCapacityWh) { far = t; break; }
            Assert.GreaterOrEqual(far, 0, "a tile too far for one charge");
            Assert.IsTrue(sim.OrderSurvey(far));
            Assert.IsNull(r.Task, "it couldn't get there and back with 20 % left");
        }

        [Test]
        public void FarWork_BeyondOneCharge_IsReachedThroughAChargerOnTheWay()
        {
            // A survey farther than one charge from the base charger, with a charger part of the way: the idle robot drives to that charger, charges, and takes the survey
            // from there (2026-11-29; before, work beyond one charge was only done by robots that happened to stand near it).
            var sim = Create();
            sim.WeatherEnabled = false;   // a storm on the way would send it to shelter first (that is right, but not what this test is about)
            TestColony.AddCharger(sim);
            Robot r0 = sim.Workforce.Robots[0];
            Movement mv = sim.Workforce.Movement;
            double p = sim.Routes.DrivePowerW, cap = r0.Battery.CapacityWh;
            double E(int a, int b, double h) => p * h + mv.TripClimbWh(r0, a, b);
            double[] fromBase = sim.Routes.HoursFrom(sim.BaseTileId);
            int mid = -1, far = -1;
            for (int a = 0; a < sim.TileCount && far < 0; a++)
            {
                if (a == sim.BaseTileId || sim.GetTile(a).IsWater || double.IsInfinity(fromBase[a]) || 0.2 + E(sim.BaseTileId, a, fromBase[a]) / cap > 0.75) continue;
                double[] fromA = sim.Routes.HoursFrom(a);
                for (int t = 0; t < sim.TileCount; t++)
                    if (!sim.GetTile(t).IsWater && !double.IsInfinity(fromA[t]) && 0.2 + E(a, t, 2.0 * fromA[t]) / cap < 0.9
                        && 0.2 + E(sim.BaseTileId, t, fromBase[t] + fromA[t]) / cap > 1.1) { mid = a; far = t; break; }
            }
            Assert.GreaterOrEqual(far, 0, "a tile beyond one charge, near one within reach");
            sim.MovementEnabled = false;   // the far charger is built in place (the robots cannot reach it on one charge either)
            TestColony.AddCharger(sim, mid);
            sim.MovementEnabled = true;
            Assert.IsTrue(sim.OrderSurvey(far));
            bool atMid = false, surveying = false;
            for (int i = 0; i < 4 * 400 && !surveying; i++)
            {
                sim.Tick(0.25);
                foreach (Robot q in sim.Workforce.Robots)
                {
                    atMid |= q.Tile == mid;
                    surveying |= q.Task.HasValue && q.Task.Value.Kind == TaskKind.Survey && q.Tile == far;
                }
            }
            Assert.IsTrue(atMid, "it went by the charger on the way");
            Assert.IsTrue(surveying, "it reached the survey and works on it");
            foreach (Robot q in sim.Workforce.Robots) Assert.IsFalse(q.IsShutDown, "no robot ran empty on the way");
        }

        [Test]
        public void FarWork_WithOnlyABrokenRobotInRange_IsStillReachedThroughACharger()
        {
            // As above, but a robot broken down next to the work could reach it once charged. Free robots that cannot reach it even fully charged still move
            // toward it through chargers: before, the task did not count as beyond every robot, no one moved, and it waited for ever (Mars bot 2026-12-03:
            // 14 robots idle at a far depot while the one robot in range near the pickup sat in the workshop).
            var sim = Create();
            sim.WeatherEnabled = false;
            sim.RescueEnabled = false;   // the broken robot stays where it is
            TestColony.AddCharger(sim);
            Robot r0 = sim.Workforce.Robots[0];
            Movement mv = sim.Workforce.Movement;
            double p = sim.Routes.DrivePowerW, cap = r0.Battery.CapacityWh;
            double E(int a, int b, double h) => p * h + mv.TripClimbWh(r0, a, b);
            double[] fromBase = sim.Routes.HoursFrom(sim.BaseTileId);
            int mid = -1, far = -1;
            for (int a = 0; a < sim.TileCount && far < 0; a++)
            {
                if (a == sim.BaseTileId || sim.GetTile(a).IsWater || double.IsInfinity(fromBase[a]) || 0.2 + E(sim.BaseTileId, a, fromBase[a]) / cap > 0.75) continue;
                double[] fromA = sim.Routes.HoursFrom(a);
                for (int t = 0; t < sim.TileCount; t++)
                    if (!sim.GetTile(t).IsWater && !double.IsInfinity(fromA[t]) && 0.2 + E(a, t, 2.0 * fromA[t]) / cap < 0.9
                        && 0.2 + E(sim.BaseTileId, t, fromBase[t] + fromA[t]) / cap > 1.1) { mid = a; far = t; break; }
            }
            Assert.GreaterOrEqual(far, 0, "a tile beyond one charge, near one within reach");
            sim.MovementEnabled = false;
            TestColony.AddCharger(sim, mid);
            sim.MovementEnabled = true;
            Robot broken = sim.Workforce.Robots[sim.Workforce.Robots.Count - 1];
            broken.Tile = far;
            broken.Condition = 0.0;   // shut down where the work is
            Assert.IsTrue(broken.IsShutDown);
            Assert.IsTrue(sim.OrderSurvey(far));
            bool surveying = false;
            for (int i = 0; i < 4 * 400 && !surveying; i++)
            {
                sim.Tick(0.25);
                foreach (Robot q in sim.Workforce.Robots)
                    surveying |= q != broken && q.Task.HasValue && q.Task.Value.Kind == TaskKind.Survey && q.Tile == far;
            }
            Assert.IsTrue(surveying, "a working robot reached the survey through the charger on the way");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void StrandedAtAFarCharger_HeadsBackThroughChargers_AndTakesBaseWork(bool headBack)
        {
            // Robots idle at a far charger with nothing they could do there, even fully charged, drive back charger by charger and take work at the base (2026-12-05;
            // the Mars bot left a third of its robots idle at far outposts 12 to 88 h from the base where the work was). The far task move needs a far task to name a
            // tile, so with the head-back move off they stay where they are.
            var sim = Create();
            sim.WeatherEnabled = false;
            sim.Workforce.HeadBackEnabled = headBack;
            TestColony.AddCharger(sim);
            Robot r0 = sim.Workforce.Robots[0];
            Movement mv = sim.Workforce.Movement;
            double p = sim.Routes.DrivePowerW, cap = r0.Battery.CapacityWh;
            double E(int a, int b, double h) => p * h + mv.TripClimbWh(r0, a, b);
            double[] fromBase = sim.Routes.HoursFrom(sim.BaseTileId);
            int mid = -1, far = -1;
            for (int a = 0; a < sim.TileCount && far < 0; a++)
            {
                if (a == sim.BaseTileId || sim.GetTile(a).IsWater || double.IsInfinity(fromBase[a]) || 0.2 + E(sim.BaseTileId, a, fromBase[a]) / cap > 0.75) continue;
                double[] fromA = sim.Routes.HoursFrom(a);
                for (int t = 0; t < sim.TileCount; t++)
                    if (!sim.GetTile(t).IsWater && !double.IsInfinity(fromA[t]) && 0.2 + E(a, t, 2.0 * fromA[t]) / cap < 0.9
                        && 0.2 + E(sim.BaseTileId, t, fromBase[t] + fromA[t]) / cap > 1.1) { mid = a; far = t; break; }
            }
            Assert.GreaterOrEqual(far, 0, "a tile beyond one charge, near one within reach");
            sim.MovementEnabled = false;
            TestColony.AddCharger(sim, mid);
            TestColony.AddCharger(sim, far);
            foreach (Robot q in sim.Workforce.Robots) q.Tile = far;   // all of them stranded at the far charger
            sim.MovementEnabled = true;
            bool leftFar = false, returningSeen = false;
            int offChain = 0;
            void Watch()
            {
                foreach (Robot q in sim.Workforce.Robots)
                {
                    leftFar |= q.Tile != far;
                    if (q.State == RobotState.Returning)
                    {
                        returningSeen = true;   // counted apart from idle in the robot-time breakdown (2026-12-05)
                        Assert.AreEqual(q.RelocateTo, q.ReturningVia, "a returning robot names the next charger it drives to");
                        Assert.IsTrue(q.ReturningTo.HasValue, "and where it is heading");
                    }
                    if (q.ReturnGoal.HasValue && q.RelocateTo.HasValue && q.RelocateTo.Value != mid && q.RelocateTo.Value != sim.BaseTileId) offChain++;
                }
            }
            for (int i = 0; i < 4 * 6; i++) { sim.Tick(0.25); Watch(); }   // no work anywhere: only the head-back move sends them home
            Assert.AreEqual(headBack, leftFar, headBack ? "stranded robots set off for home after the hour's wait" : "with the move off they stay at the far charger");
            Assert.AreEqual(headBack, returningSeen, headBack ? "on the way they count as returning, not idle" : "a robot that stays is idle, not returning");
            if (!headBack) return;
            int near = LandNeighbour(sim, sim.BaseTileId);
            Assert.IsTrue(sim.OrderSurvey(near), "work turns up at the base");
            bool surveying = false;
            for (int i = 0; i < 4 * 600 && !surveying; i++)
            {
                sim.Tick(0.25); Watch();
                foreach (Robot q in sim.Workforce.Robots) surveying |= q.Task.HasValue && q.Task.Value.Kind == TaskKind.Survey && q.Tile == near;
            }
            Assert.AreEqual(0, offChain, "heading back goes only along the chain far, mid, base: never into another outpost");
            Assert.IsTrue(surveying, "one got back and works on the base task");
            foreach (Robot q in sim.Workforce.Robots) Assert.IsFalse(q.IsShutDown, "no robot ran empty on the way");
        }

        [Test]
        public void LowBattery_FarFromTheLander_DrivesBackToCharge()
        {
            var sim = Create();
            KardashevAscent.Simulation.Tests.TestColony.AddCharger(sim);
            Robot r = sim.Workforce.Robots[0];
            int n = LandNeighbour(sim, sim.BaseTileId);
            sim.SendRobot(r.Id, n);
            for (int i = 0; i < 40 && r.Tile != n; i++) sim.Tick(0.25);
            Assert.AreEqual(n, r.Tile);
            r.Battery.Restore(r.Battery.DeliveredWh, 0.21 * r.Battery.CapacityWh);
            sim.Tick(0.25);
            Assert.AreEqual(RobotActivity.Charging, r.Activity, "20 % plus the drive home");
            Assert.AreEqual(sim.BaseTileId, r.Destination);
            for (int i = 0; i < 40 && r.IsTravelling; i++) sim.Tick(0.25);
            Assert.AreEqual(sim.BaseTileId, r.Tile);
            Assert.AreEqual(RobotState.Charging, r.State);
        }

        [Test]
        public void EmptyBattery_AwayFromChargers_IsStranded()
        {
            var sim = Create();
            Robot r = sim.Workforce.Robots[0];
            int n = LandNeighbour(sim, sim.BaseTileId);
            sim.SendRobot(r.Id, n);
            for (int i = 0; i < 40 && r.Tile != n; i++) sim.Tick(0.25);
            r.Battery.Restore(r.Battery.DeliveredWh, 0.0);
            sim.Tick(0.25);
            Assert.IsTrue(r.IsStranded);
            Assert.AreEqual(RobotState.Shutdown, r.State);
            sim.Tick(5.0);
            Assert.AreEqual(n, r.Tile, "it can't move: rescue is a later feature");
        }

        [Test]
        public void SendRobot_Manual_ThenBackToWork()
        {
            var sim = Create();
            Robot r = sim.Workforce.Robots[0];
            int n = LandNeighbour(sim, sim.BaseTileId);
            Assert.IsTrue(sim.SendRobot(r.Id, n));
            Assert.AreEqual(n, r.ManualTarget);
            Assert.IsFalse(r.Available, "no tasks on the way");
            for (int i = 0; i < 40 && r.ManualTarget.HasValue; i++) sim.Tick(0.25);
            Assert.AreEqual(n, r.Tile);
            Assert.IsNull(r.ManualTarget);
            Assert.IsTrue(r.Available);
            Assert.IsFalse(sim.SendRobot(r.Id, n), "already there");
        }

        [Test]
        public void SitesOnAnotherTile_NeedTheRobotThere()
        {
            var sim = Create();
            int n = LandNeighbour(sim, sim.BaseTileId);
            Assert.IsTrue(sim.PlaceBattery(n, 0));
            Assert.IsTrue(sim.IsUnderConstruction(n, 0), "the robot has to drive there first");
            for (int i = 0; i < 40 && sim.IsUnderConstruction(n, 0); i++) sim.Tick(0.25);
            Assert.IsFalse(sim.IsUnderConstruction(n, 0));
        }

        [Test]
        public void MovementOff_RobotsWorkFromWhereTheyAre()
        {
            var sim = Create();
            sim.MovementEnabled = false;
            int n = LandNeighbour(sim, sim.BaseTileId);
            Assert.IsTrue(sim.PlaceBattery(n, 0));
            Assert.IsFalse(sim.IsUnderConstruction(n, 0));
        }

        [Test]
        public void Save_KeepsRouteAndTarget()
        {
            var a = Create();
            Robot r = a.Workforce.Robots[0];
            int n = LandNeighbour(a, a.BaseTileId);
            int m = LandNeighbour(a, n, a.BaseTileId);
            a.SendRobot(r.Id, m >= 0 ? m : n);
            a.Tick(1.0);
            SimulationState state = a.CaptureState();
            Assert.AreEqual(SimulationState.CurrentVersion, state.Version);
            var b = Create();
            Assert.IsTrue(b.RestoreState(state));
            Robot c = b.Workforce.Robots[0];
            Assert.AreEqual(r.Tile, c.Tile);
            Assert.AreEqual(r.ManualTarget, c.ManualTarget);
            Assert.AreEqual(r.HopsLeft, c.HopsLeft);
        }
    }
}
