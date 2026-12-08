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
    /// <summary>
    /// The small-haul statistic (2026-12-08): robot-hours on hauls whose whole load is under a kilogram. A robot counts once however many loads ride with its haul
    /// (the bot's old counter added one per order, riders included).
    /// </summary>
    public class SmallHaulStatTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        static PlanetSimulation Make(out int robot, out int near)
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, WeatherEnabled = false };
            robot = sim.Workforce.Robots.First().Id;
            near = Sphere.Neighbors[sim.BaseTileId].First(t => !sim.GetTile(t).IsWater);
            return sim;
        }

        static HaulOrder Order(PlanetSimulation sim, int near, double kg)
        {
            int id = sim.AddHaulOrderForTests(sim.BaseTileId, near, Material.Iron, kg);
            return sim.HaulOrderForTests(id);
        }

        [Test]
        public void ARobotCarryingTwoSmallLoads_CountsOnce()
        {
            var sim = Make(out int robot, out int near);
            HaulOrder lead = Order(sim, near, 0.3);
            HaulOrder rider = Order(sim, near, 0.4);
            lead.RobotId = robot;
            rider.RobotId = robot; rider.LeadId = lead.Id; rider.Stage = 1;
            sim.CountSmallHauls(2.0);
            Assert.AreEqual(2.0, sim.SmallHaulRobotHours, 1e-9, "one robot, two hours: not one count per load");
            Assert.AreEqual(2.0, sim.SmallHaulHoursByKind.Values.Sum(), 1e-9);
            Assert.IsTrue(sim.SmallHaulHoursByKind.ContainsKey("Unknown to-pickup made-small"), string.Join(", ", sim.SmallHaulHoursByKind.Keys));
        }

        [Test]
        public void ASmallRiderOnAFullLoad_IsNotASmallHaul_NorAnOrderNoRobotHas()
        {
            var sim = Make(out int robot, out int near);
            HaulOrder lead = Order(sim, near, 5.0);
            HaulOrder rider = Order(sim, near, 0.5);
            Order(sim, near, 0.2);   // waiting for a robot
            lead.RobotId = robot;
            rider.RobotId = robot; rider.LeadId = lead.Id; rider.Stage = 1;
            sim.CountSmallHauls(2.0);
            Assert.AreEqual(0.0, sim.SmallHaulRobotHours, 0.0);
        }

        [Test]
        public void AnOrderCutBelowAKilo_IsCountedAsShrunk()
        {
            var sim = Make(out int robot, out int near);
            HaulOrder o = Order(sim, near, 4.0);
            o.Kg = 0.6;   // a delivery took the rest
            o.RobotId = robot;
            sim.CountSmallHauls(1.0);
            Assert.AreEqual(1.0, sim.SmallHaulHoursByKind["Unknown to-pickup shrunk"], 1e-9);
            Assert.AreEqual(1.0, sim.SmallHaulHoursByRoute[$"Unknown Iron {sim.BaseTileId}>{near}"], 1e-9);
        }
    }
}
