using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Robots;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Robots
{
    /// <summary>A trip with no way there or back used to loop for ever in the heater model: a game with an unreachable open task and an idle robot froze.</summary>
    public class TripHangTests
    {
        [Test, Timeout(10000)]
        public void TripHeater_WithAnEndlessTrip_ReturnsAtOnce()
        {
            var r = RobotThermal.TripHeater(15.0, -50.0, double.PositiveInfinity, 1.0, false, 150.0);
            Assert.IsTrue(double.IsPositiveInfinity(r.Wh));
            r = RobotThermal.TripHeater(15.0, -50.0, double.NaN, 1.0, false, 150.0);
            Assert.IsTrue(double.IsPositiveInfinity(r.Wh));
        }

        [Test, Timeout(20000)]
        public void AnUnreachableOpenTask_WithAnIdleRobot_DoesNotFreezeTheStep()
        {
            var sphere = HexSphere.Create(12);
            var surface = PlanetSurface.Generate(sphere, new SurfaceSettings(7));
            var cold = new PlanetSolarParams(SolarConstants.SolarLuminosity, 1.524 * SolarConstants.AstronomicalUnit, 0.0934, 25.19 * Math.PI / 180.0, 336.0 * Math.PI / 180.0, 24.66, 686.98 * 24.0, 0.25, 0.3, -60.0);
            var sim = new PlanetSimulation(sphere, surface, cold) { LogisticsEnabled = true, WeatherEnabled = false };
            sim.Debug.FreeBuilding = true;
            sim.PlaceChargingStation(sim.BaseTileId, 0); sim.PlacePanel(sim.BaseTileId, 1, 0.35, Math.PI); sim.WireAllBuildings();
            sim.Tick(0.5);
            sim.Debug.FreeBuilding = false;
            foreach (var m in KardashevAscent.Simulation.Resources.Materials.All) sim.Materials.Add(m, 5000.0);
            // a land tile no robot can drive to (an island), with a waiting site on it
            int island = Enumerable.Range(0, sim.TileCount).FirstOrDefault(t => !sim.GetTile(t).IsWater && sim.IsOpenGround(t) && double.IsInfinity(sim.Routes.HoursBetween(sim.BaseTileId, t)));
            if (!double.IsInfinity(sim.Routes.HoursBetween(sim.BaseTileId, island))) Assert.Ignore("this map has no unreachable land");
            TestContext.WriteLine($"island tile {island}, hours from the base {sim.Routes.HoursBetween(sim.BaseTileId, island)}");
            Assert.IsTrue(sim.PlacePanel(island, 0, 0.35, Math.PI));
            sim.ConstructionTimeEnabled = true;
            for (int h = 0; h < 5; h++) sim.Tick(1.0);   // returns: before the fix it never did
            Assert.Pass();
        }
    }
}
