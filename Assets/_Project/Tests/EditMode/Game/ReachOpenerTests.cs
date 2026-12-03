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
        public void OnAWiredGrid_FreeGroundWithoutPower_AsksForAPowerLine_NotCalledFull()
        {
            var sim = Colony();
            sim.WiredGrid = true;
            int target = OutOfReach(sim);
            if (target < 0) Assert.Ignore("the whole map is within one charge of the base");
            ReachAdvice a = sim.ReachAdviceFor(target);
            Assert.AreEqual(ReachKind.NeedsPowerLine, a.Kind, a.Text);
            CollectionAssert.Contains(Sphere.Neighbors[sim.BaseTileId], a.Tile);
            Assert.AreEqual($"run a power line to tile {a.Tile} first", a.Text);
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
        public void ReachAdvice_HasAKindTheUiCanActOn_AndOnBitterColdSaysWhatAnUpgradeGives()
        {
            var near = Colony();
            Assert.AreEqual(ReachKind.InReach, near.ReachAdviceFor(near.Sphere.Neighbors[near.BaseTileId][0]).Kind);
            // robots with a tiny battery: even the tile next to the charger is more than one charge away and back
            var sim = Colony();
            foreach (Robot r in sim.Workforce.Robots) r.Battery = new RobotBattery(300.0);
            sim.Tick(1.5);
            int target = Enumerable.Range(0, sim.TileCount).Where(t => t != sim.BaseTileId && !sim.GetTile(t).IsWater && sim.IsOpenGround(t) && sim.Routes != null
                && !double.IsInfinity(sim.Routes.HoursBetween(sim.BaseTileId, t))).OrderByDescending(t => sim.Routes.HoursBetween(sim.BaseTileId, t)).First();
            var found = sim.ReachAdviceFor(target);
            TestContext.WriteLine($"{found.Kind}: {found.Text}");
            Assert.AreEqual(ReachKind.NeedsUpgrade, found.Kind);
            Assert.Greater(found.NeedWh, found.OneChargeWh);
            StringAssert.Contains("Battery module and an Insulation wrap gives", found.Text);
            Assert.Greater(found.UpgradedWh, found.OneChargeWh);
        }

        [Test]
        public void NeedsUpgrade_IsOnlySaidWhenTheLegReallyIsLongerThanOneCharge()
        {
            // found 2026-12-01 on Mars: "needs 384 Wh, one charge gives 1368 Wh" with the upgrade advice; the open tile it measured pointed away from the target
            foreach (double capacityWh in new[] { 300.0, 600.0, 1200.0 })
            {
                var sim = Colony();
                foreach (Robot r in sim.Workforce.Robots) r.Battery = new RobotBattery(capacityWh);
                sim.Tick(1.5);
                var targets = Enumerable.Range(0, sim.TileCount).Where(t => t != sim.BaseTileId && !sim.GetTile(t).IsWater && sim.Routes != null
                    && !double.IsInfinity(sim.Routes.HoursBetween(sim.BaseTileId, t))).OrderBy(t => sim.Routes.HoursBetween(sim.BaseTileId, t)).ThenBy(t => t).Take(120);
                foreach (int t in targets)
                {
                    var a = sim.ReachAdviceFor(t);
                    if (a.Kind == ReachKind.NeedsUpgrade) Assert.Greater(a.NeedWh, a.OneChargeWh, $"tile {t} at {capacityWh} Wh: {a.Text}");
                }
            }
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
