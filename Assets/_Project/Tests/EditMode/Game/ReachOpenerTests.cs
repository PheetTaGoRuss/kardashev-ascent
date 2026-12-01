using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Robots;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>ReachOpener and SupplyProblems: read-only advice for out-of-reach sites.</summary>
    public class ReachOpenerTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(40);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        static PlanetSimulation Colony()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, WeatherEnabled = false };
            sim.Debug.FreeBuilding = true;
            sim.PlaceChargingStation(sim.BaseTileId, 0); sim.PlacePanel(sim.BaseTileId, 1, 0.35, Math.PI); sim.PlaceBattery(sim.BaseTileId, 2); sim.WireAllBuildings();
            sim.Tick(0.5);
            return sim;
        }

        /// <summary>The nearest tile no load can reach from the base (payload under the minimum), or -1 if the whole map is in reach.</summary>
        static int OutOfReach(PlanetSimulation sim) =>
            Enumerable.Range(0, sim.TileCount).Where(t => t != sim.BaseTileId && !sim.GetTile(t).IsWater && sim.IsOpenGround(t) && sim.Routes != null
                                                           && !double.IsInfinity(sim.Routes.HoursBetween(sim.BaseTileId, t))
                                                           && sim.FeasiblePayloadKg(sim.BaseTileId, t, PlanetSimulation.BasePayloadKg) < PlanetSimulation.MinHaulLoadKg)
                      .OrderBy(t => sim.Routes.HoursBetween(sim.BaseTileId, t)).DefaultIfEmpty(-1).First();

        [Test]
        public void ReachOpener_NamesATileWhoseChargerPutsTheTargetInReach_AndChangesNothing()
        {
            var sim = Colony();
            int target = OutOfReach(sim);
            if (target < 0) Assert.Ignore("the whole map is within one charge of the base");
            string before = sim.ConstructionQueueCount + "/" + sim.TimeHours + "/" + sim.CaptureState().Buildings.Count;
            var (tile, why) = sim.ReachOpener(target);
            Assert.AreEqual(before, sim.ConstructionQueueCount + "/" + sim.TimeHours + "/" + sim.CaptureState().Buildings.Count, "nothing changed");
            TestContext.WriteLine($"target {target}: opener {tile} {why}");
            // follow the advice until the haul fits: at most a few chargers
            for (int step = 0; step < 6 && sim.FeasiblePayloadKg(sim.BaseTileId, target, PlanetSimulation.BasePayloadKg) < PlanetSimulation.MinHaulLoadKg; step++)
            {
                int place = tile;
                if (place < 0)
                {
                    StringAssert.Contains("needs 2 chargers: first on tile", why);
                    place = int.Parse(why.Substring(why.LastIndexOf(' ') + 1));
                }
                int slot = Enumerable.Range(0, sim.SlotCount(place)).First(s => sim.CanPlace(BuildingType.ChargingStation, place, s));
                Assert.IsTrue(sim.PlaceChargingStation(place, slot));
                sim.WireAllBuildings();
                sim.Tick(1.5);
                (tile, why) = sim.ReachOpener(target);
            }
            Assert.GreaterOrEqual(sim.FeasiblePayloadKg(sim.BaseTileId, target, PlanetSimulation.BasePayloadKg), PlanetSimulation.MinHaulLoadKg, "the haul is no longer refused");
        }

        [Test]
        public void ReachOpener_OnColdFarLand_GivesAChainOfChargers_ToFollowUpToSix()
        {
            double au = SolarConstants.AstronomicalUnit, lum = SolarConstants.SolarLuminosity;
            var mars = new PlanetSolarParams(lum, 1.524 * au, 0.0934, 25.19 * Math.PI / 180.0, 336.0 * Math.PI / 180.0, 24.66, 686.98 * 24.0, 0.25, 0.3, -60.0);
            var sim = new PlanetSimulation(Sphere, Surface, mars) { LogisticsEnabled = true, WeatherEnabled = false };
            sim.Debug.FreeBuilding = true;
            sim.PlaceChargingStation(sim.BaseTileId, 0); sim.PlacePanel(sim.BaseTileId, 1, 0.35, Math.PI); sim.PlaceBattery(sim.BaseTileId, 2); sim.WireAllBuildings();
            sim.Tick(0.5);
            var far = Enumerable.Range(0, sim.TileCount).Where(t => t != sim.BaseTileId && !sim.GetTile(t).IsWater && sim.IsOpenGround(t) && sim.Routes != null
                && !double.IsInfinity(sim.Routes.HoursBetween(sim.BaseTileId, t))).OrderBy(t => sim.Routes.HoursBetween(sim.BaseTileId, t)).ToList();
            // a target about three times as far as the nearest refused tile: a chain of a few chargers
            var refused = far.Where(t => sim.FeasiblePayloadKg(sim.BaseTileId, t, PlanetSimulation.BasePayloadKg) < PlanetSimulation.MinHaulLoadKg).ToList();
            Assert.IsNotEmpty(refused);
            double firstHours = sim.Routes.HoursBetween(sim.BaseTileId, refused[0]);
            int target = refused.First(t => sim.Routes.HoursBetween(sim.BaseTileId, t) >= 3.0 * firstHours);
            Assert.Less(sim.FeasiblePayloadKg(sim.BaseTileId, target, PlanetSimulation.BasePayloadKg), PlanetSimulation.MinHaulLoadKg, "a far target that is refused");
            for (int step = 0; step < 6 && sim.FeasiblePayloadKg(sim.BaseTileId, target, PlanetSimulation.BasePayloadKg) < PlanetSimulation.MinHaulLoadKg; step++)
            {
                var (tile, why) = sim.ReachOpener(target);
                TestContext.WriteLine($"step {step}: opener {tile} {why}");
                int place = tile;
                if (place < 0)
                {
                    StringAssert.Contains("chargers: first on tile", why);   // the advice is always something to do
                    place = int.Parse(why.Substring(why.LastIndexOf(' ') + 1));
                }
                int slot = Enumerable.Range(0, sim.SlotCount(place)).First(sl => sim.CanPlace(BuildingType.ChargingStation, place, sl));
                Assert.IsTrue(sim.PlaceChargingStation(place, slot));
                sim.WireAllBuildings();
                sim.Tick(1.5);
            }
            Assert.GreaterOrEqual(sim.FeasiblePayloadKg(sim.BaseTileId, target, PlanetSimulation.BasePayloadKg), PlanetSimulation.MinHaulLoadKg, "the chain made the target reachable");
        }

        [Test]
        public void AnInsulatedBigBatteryHauler_ReachesATileAPlainRobotCannot()
        {
            double au = SolarConstants.AstronomicalUnit, lum = SolarConstants.SolarLuminosity;
            var mars = new PlanetSolarParams(lum, 1.524 * au, 0.0934, 25.19 * Math.PI / 180.0, 336.0 * Math.PI / 180.0, 24.66, 686.98 * 24.0, 0.25, 0.3, -60.0);
            var sim = new PlanetSimulation(Sphere, Surface, mars) { LogisticsEnabled = true, WeatherEnabled = false };
            sim.Debug.FreeBuilding = true;
            sim.PlaceChargingStation(sim.BaseTileId, 0); sim.PlacePanel(sim.BaseTileId, 1, 0.35, Math.PI); sim.PlaceBattery(sim.BaseTileId, 2); sim.WireAllBuildings();
            sim.Tick(0.5);
            var land = Enumerable.Range(0, sim.TileCount).Where(t => t != sim.BaseTileId && !sim.GetTile(t).IsWater && sim.IsOpenGround(t) && sim.Routes != null
                && !double.IsInfinity(sim.Routes.HoursBetween(sim.BaseTileId, t))).OrderBy(t => sim.Routes.HoursBetween(sim.BaseTileId, t)).ToList();
            var refused = land.Where(t => sim.FeasiblePayloadKg(sim.BaseTileId, t, PlanetSimulation.BasePayloadKg) < PlanetSimulation.MinHaulLoadKg).ToList();
            Assert.IsNotEmpty(refused);
            double plainBudget = sim.LegBudgetWh;
            Robot hauler = sim.Workforce.Robots[0];
            hauler.Modules = RobotModule.ThermalInsulation | RobotModule.BigBattery;
            hauler.Battery = new RobotBattery(hauler.DesignBatteryWh);
            sim.Tick(1.5);   // the plans are kept for a game hour
            Assert.Greater(sim.LegBudgetWh, plainBudget - 1e-9, "the best hauler has the bigger battery");
            int nowReached = refused.Count(t => sim.FeasiblePayloadKg(sim.BaseTileId, t, PlanetSimulation.BasePayloadKg) >= PlanetSimulation.MinHaulLoadKg);
            TestContext.WriteLine($"{refused.Count} tiles refused for a plain crew; {nowReached} reachable with an insulated big-battery hauler");
            Assert.Greater(nowReached, 0, "an insulated big-battery robot reaches tiles a plain robot cannot");
        }

        [Test]
        public void CarryAndBuild_BringsTheFirstPanelsMaterials_WhereNoHaulCanGo_AndTheRobotSurvives()
        {
            double au = SolarConstants.AstronomicalUnit, lum = SolarConstants.SolarLuminosity;
            var mars = new PlanetSolarParams(lum, 1.524 * au, 0.0934, 25.19 * Math.PI / 180.0, 336.0 * Math.PI / 180.0, 24.66, 686.98 * 24.0, 0.25, 0.3, -60.0);
            // the first refused tiles, nearest first, are tried until one takes an outpost order that a robot may go to one way
            var probe = new PlanetSimulation(Sphere, Surface, mars) { WiredGrid = true, LogisticsEnabled = true, WeatherEnabled = false };
            probe.Debug.FreeBuilding = true;
            probe.PlaceChargingStation(probe.BaseTileId, 0); probe.PlacePanel(probe.BaseTileId, 1, 0.35, Math.PI); probe.PlaceBattery(probe.BaseTileId, 2); probe.WireAllBuildings();
            probe.Tick(0.5);
            var refused = Enumerable.Range(0, probe.TileCount).Where(t => t != probe.BaseTileId && !probe.GetTile(t).IsWater && probe.IsOpenGround(t) && probe.Routes != null
                && !double.IsInfinity(probe.Routes.HoursBetween(probe.BaseTileId, t))
                && probe.FeasiblePayloadKg(probe.BaseTileId, t, PlanetSimulation.BasePayloadKg) < PlanetSimulation.MinHaulLoadKg)
                .OrderBy(t => probe.Routes.HoursBetween(probe.BaseTileId, t)).Take(40).ToList();
            Assert.IsNotEmpty(refused);
            bool tested = false;
            foreach (int tile in refused)
            {
                var sim = new PlanetSimulation(Sphere, Surface, mars) { WiredGrid = true, LogisticsEnabled = true, WeatherEnabled = false };
                sim.Debug.FreeBuilding = true;
                sim.PlaceChargingStation(sim.BaseTileId, 0); sim.PlacePanel(sim.BaseTileId, 1, 0.35, Math.PI); sim.PlaceBattery(sim.BaseTileId, 2); sim.WireAllBuildings();
                sim.Tick(0.5);
                sim.Debug.FreeBuilding = false;
                foreach (KardashevAscent.Simulation.Resources.Material m in KardashevAscent.Simulation.Resources.Materials.All) sim.Materials.Add(m, 20000.0);
                string orderErr = sim.OrderOutpost(tile, 1);
                if (orderErr != null) { TestContext.WriteLine($"tile {tile}: order refused: {orderErr}"); continue; }
                Robot builder = sim.Workforce.Robots.FirstOrDefault(r => sim.OneWayVerdict(r, tile).Allowed);
                if (builder == null) { TestContext.WriteLine($"tile {tile}: no one-way: {sim.OutpostTextAtFullCharge(tile)}"); continue; }
                TestContext.WriteLine($"tile {tile}: one-way allowed for robot {builder.Id}: {sim.OneWayVerdict(builder, tile).Text}");
                int robotsBefore = sim.Workforce.Robots.Count;
                for (int h = 0; h < 600; h++) sim.Tick(1.0);
                TestContext.WriteLine($"loads started {sim.CarryLoadsStarted}, delivered {sim.CarryLoadsDelivered}; robots {robotsBefore} -> {sim.Workforce.Robots.Count}");
                Assert.GreaterOrEqual(sim.CarryLoadsStarted, 1, "a load was taken at the stop");
                Assert.GreaterOrEqual(sim.CarryLoadsDelivered, 1, "and delivered to the tile");
                Assert.AreEqual(robotsBefore, sim.Workforce.Robots.Count, "nobody was lost");
                tested = true;
                break;
            }
            if (!tested) Assert.Ignore("no refused tile among the nearest took a one-way outpost order");
        }

        [Test]
        public void ReachOpener_SaysSoWhenTheTargetIsAlreadyInReach()
        {
            var sim = Colony();
            int near = sim.Sphere.Neighbors[sim.BaseTileId][0];
            var (tile, why) = sim.ReachOpener(near);
            Assert.AreEqual(-1, tile);
            StringAssert.Contains("already", why);
        }

        [Test]
        public void SupplyProblems_ListsEveryUnreachableSite_NotJustTheFirstFew()
        {
            var sim = Colony();
            sim.Debug.FreeBuilding = false;
            int target = OutOfReach(sim);
            if (target < 0) Assert.Ignore("the whole map is within one charge of the base");
            foreach (KardashevAscent.Simulation.Resources.Material m in KardashevAscent.Simulation.Resources.Materials.All) sim.Materials.Add(m, 100000.0);
            int placed = 0;
            foreach (int t in Enumerable.Range(0, sim.TileCount).Where(q => !sim.GetTile(q).IsWater && sim.IsOpenGround(q) && sim.Routes != null
                         && sim.FeasiblePayloadKg(sim.BaseTileId, q, PlanetSimulation.BasePayloadKg) < PlanetSimulation.MinHaulLoadKg).Take(8))
            {
                if (sim.PlacePanel(t, 0, 0.35, Math.PI)) placed++;
            }
            if (placed == 0) Assert.Ignore("no far site could be placed");
            var problems = sim.SupplyProblems();
            Assert.GreaterOrEqual(problems.Count, Math.Min(placed, 6), "more than the five the UI used to check");
            foreach (var p in problems) StringAssert.Contains("No load can reach", p.Problem);
            Assert.AreSame(problems, sim.SupplyProblems(), "kept for the game hour");
        }
    }
}
