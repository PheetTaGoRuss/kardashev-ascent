using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Robots;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Robots
{
    /// <summary>A task nobody takes although robots are free says they cannot reach it on their charge, not that it waits for a free robot.</summary>
    public class WhyWaitingRangeTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        [Test]
        public void FreeRobotsOutOfRangeOnTheirCharge_AreNamedAsSuch()
        {
            PlanetSimulation Fresh()
            {
                var s = new PlanetSimulation(Sphere, Surface, Earthlike) { WeatherEnabled = false };
                KardashevAscent.Simulation.Tests.TestColony.AddCharger(s);
                foreach (Robot r in s.Workforce.Robots) r.Battery.Restore(0.0, 0.6 * r.Battery.CapacityWh);
                return s;
            }
            var first = Fresh();
            var byDistance = Enumerable.Range(0, first.TileCount)
                .Where(t => !first.GetTile(t).IsWater && t != first.BaseTileId && !double.IsInfinity(first.Routes.HoursBetween(first.BaseTileId, t)))
                .OrderBy(t => first.Routes.HoursBetween(first.BaseTileId, t)).ToList();
            foreach (int tile in byDistance)
            {
                var sim = Fresh();   // a fresh colony for each tile: its robots stand at the base with 60 % of a charge
                if (!sim.OrderSurvey(tile)) continue;
                TaskRecord rec = sim.Workforce.Tasks.Open.FirstOrDefault(q => q.Task.Kind == TaskKind.Survey && q.Task.Tile == tile);
                if (rec == null) continue;
                if (rec.Reason == "free robots can't reach it on one charge")
                {
                    Assert.IsTrue(sim.Workforce.Robots.All(r => !r.Task.HasValue), "nobody took it");
                    return;
                }
                if (rec.Reason.StartsWith("too far")) break;   // past the reach of a full charge
            }
            Assert.Fail("no survey tile was out of reach of the half-charged robots but within a full charge");
        }
    }
}
