using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Logistics;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>Hauls (MO-03, MO-04): demand makes them, robots carry them, mass is conserved, the energy is counted.</summary>
    public class LogisticsHaulTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        static PlanetSimulation Make() => new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, ChemistryEnabled = false };   // this test counts mass without the environment

        static int LandNeighbour(PlanetSimulation sim, int skip = 0) =>
            Sphere.Neighbors[sim.BaseTileId].Where(n => !sim.GetTile(n).IsWater && sim.IsOpenGround(n)).Skip(skip).First();

        static double Everything(PlanetSimulation sim) => Materials.All.Sum(m => sim.TotalKg(m));

        /// <summary>Two loads waiting on one route, and one robot allowed to haul (the others are kept off hauls).</summary>
        static PlanetSimulation TwoLoadsOneRoute(out int tile, out Robot hauler)
        {
            var sim = Make();
            sim.WeatherEnabled = false;
            tile = LandNeighbour(sim);
            hauler = sim.Workforce.Robots[0];
            foreach (Robot r in sim.Workforce.Robots.Skip(1)) sim.Workforce.SetRobotPriorityOverride(r.Id, TaskKind.Haul, TaskPriority.Disabled);
            Assert.IsTrue(sim.SetStockTarget(tile, Material.Iron, 200.0));
            Assert.IsTrue(sim.SetStockTarget(tile, Material.Rock, 100.0));
            return sim;
        }

        /// <summary>Two loads to one tile: a robot picking up one also takes the other, and both arrive in one trip (mixed loads, 2026-12-05).</summary>
        [Test]
        public void TwoLoadsOnOneRoute_GoInOneTrip()
        {
            var sim = TwoLoadsOneRoute(out int tile, out Robot hauler);
            double before = Everything(sim);
            int pickups = 0;
            bool together = false, wasCarrying = false;
            for (int i = 0; i < 4 * 300 && (sim.KgAt(tile, Material.Iron) < 200.0 - 1e-6 || sim.KgAt(tile, Material.Rock) < 100.0 - 1e-6); i++)
            {
                sim.Tick(0.25);
                var loaded = sim.HaulOrders().Where(o => o.Loaded).ToList();
                together |= loaded.Count == 2 && loaded.All(o => o.RobotId == hauler.Id);
                bool carrying = sim.Holdings().Any(h => h.Kind == PlaceKind.Cargo && h.Id == hauler.Id && h.Kg > 0.0);
                if (carrying && !wasCarrying) pickups++;
                wasCarrying = carrying;
            }
            Assert.AreEqual(200.0, sim.KgAt(tile, Material.Iron), 1e-6, "the iron arrived");
            Assert.AreEqual(100.0, sim.KgAt(tile, Material.Rock), 1e-6, "the rock arrived");
            Assert.IsTrue(together, "both loads were aboard the one robot at once");
            Assert.AreEqual(1, pickups, "one trip");
            Assert.GreaterOrEqual(sim.MixedLoadsCarried, 1);
            Assert.AreEqual(before, Everything(sim), 5.0, "no mass made or lost beyond repairs");
            for (int i = 0; i < 8; i++) sim.Tick(1.0);
            Assert.IsEmpty(sim.HaulOrders(), "nothing is left tied to the robot");
        }

        /// <summary>A robot carrying a mixed load is saved and loaded mid-trip: it still carries both loads and drops both (save v80).</summary>
        [Test]
        public void AMixedLoad_SurvivesSaveAndLoad_MidTrip()
        {
            var sim = TwoLoadsOneRoute(out int tile, out Robot hauler);
            for (int i = 0; i < 4 * 300 && sim.HaulOrders().Count(o => o.Loaded) < 2; i++) sim.Tick(0.25);
            Assert.AreEqual(2, sim.HaulOrders().Count(o => o.Loaded), "both loads aboard");
            SimulationState state = sim.CaptureState();
            Assert.AreEqual(SimulationState.CurrentVersion, state.Version);
            var other = Make();
            other.WeatherEnabled = false;
            Assert.IsTrue(other.RestoreState(state));
            Assert.AreEqual(2, other.HaulOrders().Count(o => o.Loaded && o.RobotId == hauler.Id), "both loads still aboard after the load");
            double before = Everything(other);
            for (int i = 0; i < 4 * 300 && other.HaulOrders().Count > 0; i++) other.Tick(0.25);
            Assert.IsEmpty(other.HaulOrders());
            Assert.AreEqual(200.0, other.KgAt(tile, Material.Iron), 1e-6);
            Assert.AreEqual(100.0, other.KgAt(tile, Material.Rock), 1e-6);
            Assert.AreEqual(before, Everything(other), 5.0);
        }

        [Test]
        public void ADepotTarget_MakesHaulsUntilItIsMet_ThenStops()
        {
            var sim = Make();
            int tile = LandNeighbour(sim);
            Assert.IsTrue(sim.SetStockTarget(tile, Material.Iron, 300.0));
            Assert.AreEqual(300.0, sim.StockTarget(tile, Material.Iron), 1e-12);
            for (int i = 0; i < 300 && sim.KgAt(tile, Material.Iron) < 300.0 - 1e-6; i++) sim.Tick(1.0);
            Assert.AreEqual(300.0, sim.KgAt(tile, Material.Iron), 1e-6, "the target is met");
            for (int i = 0; i < 12; i++) sim.Tick(1.0);
            Assert.IsEmpty(sim.HaulOrders(), "no more hauls once it is met");
            double after = sim.KgAt(tile, Material.Iron);
            for (int i = 0; i < 48; i++) sim.Tick(1.0);
            Assert.AreEqual(after, sim.KgAt(tile, Material.Iron), 1e-9, "and it stays put");
        }

        [Test]
        public void AHaul_NeverCreatesOrLosesMass()
        {
            var sim = Make();
            int tile = LandNeighbour(sim);
            sim.SetStockTarget(tile, Material.Rock, 800.0);
            double before = Everything(sim);
            for (int i = 0; i < 400; i++)
            {
                sim.Tick(1.0);
                Assert.LessOrEqual(Everything(sim), before + 1e-6, "no mass appears");
            }
            Assert.Greater(sim.KgAt(tile, Material.Rock), 0.0);
            Assert.GreaterOrEqual(Everything(sim), before - 5.0, "only a little goes to repairs");
            // the places add up to the total
            Assert.AreEqual(Everything(sim), sim.Holdings().Sum(h => h.Kg), 1e-6);
        }

        [Test]
        public void HaulingCostsEnergy_AndIsCountedPerKgAndKm()
        {
            var sim = Make();
            int tile = LandNeighbour(sim);
            sim.SetStockTarget(tile, Material.Iron, 200.0);
            for (int i = 0; i < 300 && sim.KgAt(tile, Material.Iron) < 200.0 - 1e-6; i++) sim.Tick(1.0);
            var totals = sim.HaulTotals;
            Assert.AreEqual(200.0, totals.KgMoved, 1e-6);
            Assert.Greater(totals.KgKm, 0.0);
            Assert.Greater(totals.Wh, 0.0, "driving loaded cost energy");
        }

        [Test]
        public void TheCargoStaysWithTheRobot_WhileItIsOnTheWay()
        {
            var sim = Make();
            int tile = LandNeighbour(sim);
            sim.SetStockTarget(tile, Material.Iron, 300.0);
            bool sawCargo = false;
            for (int i = 0; i < 300 && !sawCargo; i++)
            {
                sim.Tick(0.25);
                sawCargo = sim.Holdings().Any(h => h.Kind == KardashevAscent.Simulation.Logistics.PlaceKind.Cargo && h.Kg > 0.0);
            }
            Assert.IsTrue(sawCargo, "a robot carried the iron: it was in a cargo place, not in a depot");
            var loaded = sim.HaulOrders().First(o => o.Loaded);
            Assert.GreaterOrEqual(loaded.RobotId, 0);
        }

        [Test]
        public void ARobotThatIsGone_ReturnsItsLoadToTheDepotItCameFrom()
        {
            var sim = Make();
            int tile = LandNeighbour(sim);
            sim.SetStockTarget(tile, Material.Iron, 300.0);
            double iron = Everything(sim);
            for (int i = 0; i < 300 && !sim.HaulOrders().Any(o => o.Loaded); i++) sim.Tick(0.25);
            var order = sim.HaulOrders().First(o => o.Loaded);
            int robot = order.RobotId;
            var state = sim.CaptureState();
            state.Workforce.Robots.RemoveAll(r => r.Id == robot);
            var other = new PlanetSimulation(Sphere, Surface, Earthlike);
            Assert.IsTrue(other.RestoreState(state));
            other.Tick(0.25);
            Assert.AreEqual(iron, Everything(other), 1e-6, "nothing was lost with the robot");
            Assert.IsFalse(other.HaulOrders().Any(o => o.Id == order.Id && o.Loaded), "the haul was dropped");
        }

        /// <summary>A far order that no robot can start does not count as on the way (decided 2026-11-27): the planner supplies the site from a nearer depot, and the stale order is kept, then cut when the delivery arrives.</summary>
        [Test]
        public void AStaleFarOrderNoRobotCanStart_DoesNotStarveASiteThatANearDepotCanSupply()
        {
            var sim = Make();
            int near = LandNeighbour(sim);
            int far = Enumerable.Range(0, Sphere.TileCount).Where(t => !sim.GetTile(t).IsWater && t != sim.BaseTileId).OrderByDescending(t => Sphere.Centers[t].X * Sphere.Centers[sim.BaseTileId].X * -1.0 + Sphere.Centers[t].Y * Sphere.Centers[sim.BaseTileId].Y * -1.0 + Sphere.Centers[t].Z * Sphere.Centers[sim.BaseTileId].Z * -1.0).First();
            sim.PutMaterials(far, Material.Iron, 300.0);
            sim.SetStockTarget(near, Material.Iron, 300.0);
            var state = sim.CaptureState();
            state.HaulOrders.Add(new HaulOrderRecord { Id = 900, FromTile = far, ToTile = near, Material = Material.Iron, Kg = 300.0, Stage = 0, RobotId = -1 });
            var other = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, ChemistryEnabled = false };
            Assert.IsTrue(other.RestoreState(state));
            for (int i = 0; i < 400 && other.KgAt(near, Material.Iron) < 300.0 - 1e-6; i++) other.Tick(1.0);
            Assert.AreEqual(300.0, other.KgAt(near, Material.Iron), 1e-6, "the nearer depot supplied it within 400 hours");
        }

        /// <summary>An order no hauler can start holds no stock once stale, and its route gets no new orders (2026-12-01): on Viridia ~3,300 orders piled up
        /// for one unreachable HV site, held all the base's iron and rock, and stopped every other build from year 5.6.</summary>
        [Test]
        public void AStaleOrder_FreesItsStock_AndItsRouteIsNotFlooded()
        {
            var sim = Make();
            int home = sim.BaseTileId, near = LandNeighbour(sim);
            int far = Enumerable.Range(0, Sphere.TileCount).Where(t => !sim.GetTile(t).IsWater && t != home).OrderByDescending(t => -(Sphere.Centers[t].X * Sphere.Centers[home].X + Sphere.Centers[t].Y * Sphere.Centers[home].Y + Sphere.Centers[t].Z * Sphere.Centers[home].Z)).First();
            if (sim.KgAt(home, Material.Iron) < 300.0) sim.PutMaterials(home, Material.Iron, 300.0 - sim.KgAt(home, Material.Iron));
            sim.SetStockTarget(far, Material.Iron, 5000.0);   // a wish the planner keeps trying to meet
            sim.SetStockTarget(near, Material.Iron, 300.0);
            var state = sim.CaptureState();
            state.HaulOrders.Add(new HaulOrderRecord { Id = 900, FromTile = home, ToTile = far, Material = Material.Iron, Kg = sim.KgAt(home, Material.Iron), Stage = 0, RobotId = -1 });
            var other = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, ChemistryEnabled = false };
            Assert.IsTrue(other.RestoreState(state));
            int most = 0;
            for (int i = 0; i < 24 * 10; i++) { other.Tick(1.0); most = Math.Max(most, other.HaulOrders().Count(o => o.To == far)); }
            Assert.AreEqual(300.0, other.KgAt(near, Material.Iron), 1e-6, "the stale far order no longer holds the base's iron");
            Assert.LessOrEqual(most, 1 + 4, "no new order every day on a route no hauler could start (at most one plan's worth, MaxHaulsPerDemand)");
        }

        /// <summary>A loaded haul with a few grams left (the target depot has no room for them) does not tie its carrier up for ever: the grams go back to the source and the order ends.</summary>
        [Test]
        public void ADustLoad_GoesBackToTheSource_AndFreesTheCarrier()
        {
            var sim = Make();
            int tile = LandNeighbour(sim);
            sim.SetStockTarget(tile, Material.Iron, 300.0);
            for (int i = 0; i < 2000 && !sim.HaulOrders().Any(o => o.Loaded && o.Kg > 20.0); i++) sim.Tick(0.1);
            var load = sim.HaulOrders().First(o => o.Loaded);
            double before = Everything(sim);
            sim.OpenPileCapacityKg = sim.KgAt(tile, Material.Iron) + load.Kg - 0.3;   // room for all but 0.3 kg
            for (int i = 0; i < 600 && sim.HaulOrders().Any(o => o.Loaded); i++) sim.Tick(0.25);
            Assert.IsFalse(sim.HaulOrders().Any(o => o.Loaded && o.Material == Material.Iron && o.To == tile), "no carrier is left holding the dust");
            Assert.AreEqual(before, Everything(sim), 6.0, "mass is kept (a little goes to repairs)");
        }

        /// <summary>Debug fast-forward is a dev tool: a coarser step and a slower planner, mass still kept, results close to the normal step (the bot reports the drift on a long run).</summary>
        [Test]
        public void DebugFastForward_KeepsMass_AndStaysCloseToTheNormalStep()
        {
            var normal = Make(); var fast = Make();
            fast.Debug.FastForward = true;
            int near = LandNeighbour(normal);
            normal.SetStockTarget(near, Material.Iron, 300.0); fast.SetStockTarget(near, Material.Iron, 300.0);
            double before = Everything(fast);
            for (int i = 0; i < 400; i++) { normal.Tick(1.0); fast.Tick(1.0); Assert.LessOrEqual(Everything(fast), before + 1e-6, "no mass appears"); }
            Assert.AreEqual(300.0, normal.KgAt(near, Material.Iron), 1e-6);
            Assert.AreEqual(300.0, fast.KgAt(near, Material.Iron), 1e-6, "the same haul gets done");
            Assert.AreEqual(normal.DayAveragePowerW, fast.DayAveragePowerW, 0.05 * Math.Max(1.0, normal.DayAveragePowerW), "the day-average used power stays within 5 %");
            Assert.IsTrue(fast.Debug.EverUsed, "the screen says DEBUG");
            Assert.IsFalse(normal.Debug.AnyOn, "off by default");
        }

        [Test]
        public void SaveAndLoadInTheMiddleOfAHaul_FinishesIt()
        {
            var sim = Make();
            int tile = LandNeighbour(sim);
            sim.SetStockTarget(tile, Material.Iron, 300.0);
            for (int i = 0; i < 300 && !sim.HaulOrders().Any(o => o.Loaded); i++) sim.Tick(0.25);
            Assert.IsTrue(sim.HaulOrders().Any(o => o.Loaded));
            var other = new PlanetSimulation(Sphere, Surface, Earthlike);
            Assert.IsTrue(other.RestoreState(sim.CaptureState()));
            Assert.AreEqual(sim.StockTarget(tile, Material.Iron), other.StockTarget(tile, Material.Iron), 1e-12);
            Assert.AreEqual(sim.HaulOrders().Count, other.HaulOrders().Count);
            for (int i = 0; i < 400 && other.KgAt(tile, Material.Iron) < 300.0 - 1e-6; i++) other.Tick(1.0);
            Assert.AreEqual(300.0, other.KgAt(tile, Material.Iron), 1e-6);
        }

        [Test]
        public void Determinism_TwoRunsGiveTheSameHauls()
        {
            string Run()
            {
                var sim = Make();
                int tile = LandNeighbour(sim);
                sim.SetStockTarget(tile, Material.Iron, 400.0);
                sim.SetStockTarget(LandNeighbour(sim, 1), Material.Rock, 300.0);
                for (int i = 0; i < 200; i++) sim.Tick(1.0);
                var s = sim.CaptureState();
                return string.Join(";", s.Inventories.Select(r => $"{r.Kind}{r.Id}:" + string.Join(",", r.Stock.Select(m => $"{m.Material}={m.Kg:R}"))))
                       + "|" + string.Join(",", s.HaulOrders.Select(o => $"{o.Id}:{o.Stage}:{o.Kg:R}")) + "|" + s.HaulWh.ToString("R");
            }
            Assert.AreEqual(Run(), Run());
        }

        [Test]
        public void WithLogisticsOff_NoHaulsAreMade()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike);
            int tile = LandNeighbour(sim);
            sim.SetStockTarget(tile, Material.Iron, 300.0);
            for (int i = 0; i < 100; i++) sim.Tick(1.0);
            Assert.IsEmpty(sim.HaulOrders());
            Assert.AreEqual(0.0, sim.HaulTotals.KgMoved, 0.0);
        }

        [Test]
        public void ATransportRobot_CarriesMoreThanAGeneralOne()
        {
            Assert.Greater(RobotCatalog.Profile(RobotKind.Transport)[RobotAttribute.TransportCapacity],
                           RobotCatalog.Profile(RobotKind.General)[RobotAttribute.TransportCapacity]);
            Assert.AreEqual(1.0, RobotCatalog.Efficiency(RobotKind.Transport, TaskKind.Haul, 0) / RobotCatalog.Profile(RobotKind.Transport)[RobotAttribute.Speed], 1e-12);
            Assert.IsFalse(RobotCatalog.CanDo(RobotKind.Research, TaskKind.Haul, 10), "researchers do not haul");
        }

        [Test]
        public void LithiumHydroxideOnABatteryTile_DoesNotUseUpTheLithiumLaydownRoom()
        {
            // Viridia bot, 2026-11-29: lithium waiting on an open pile met moist air and became LiOH. LiOH is hazardous like
            // lithium, so it filled the site's laydown room; room for lithium stayed 0 and 19 battery sites starved for years.
            var sim = Make();
            int tile = LandNeighbour(sim);
            Assert.IsTrue(sim.PlaceBattery(tile, 8));
            double needLi = sim.ConstructionRemainingAt(tile, 8)[Material.Lithium];
            Assume.That(needLi, Is.GreaterThan(0.0), "a battery site needs lithium");
            Assert.AreEqual(needLi, sim.RoomAt(tile, Material.Lithium), 1e-9, "room for what the site needs");
            sim.PutMaterials(tile, Material.LithiumHydroxide, needLi * 3.0);
            Assert.AreEqual(needLi, sim.RoomAt(tile, Material.Lithium), 1e-9, "reaction products on the pile do not take the site's room");
            sim.PutMaterials(tile, Material.Lithium, needLi * 0.25);
            Assert.AreEqual(needLi * 0.75, sim.RoomAt(tile, Material.Lithium), 1e-9, "lithium already there still counts");
        }

        [Test]
        public void HazardousMassWithNoSiteNeedingIt_StillLeavesNoRoomOnATileWithoutAStore()
        {
            var sim = Make();
            int tile = LandNeighbour(sim);
            sim.PutMaterials(tile, Material.LithiumHydroxide, 10.0);
            Assert.AreEqual(0.0, sim.RoomAt(tile, Material.Lithium), 1e-9, "no site, no sealed store: no room for lithium");
        }
    }
}
