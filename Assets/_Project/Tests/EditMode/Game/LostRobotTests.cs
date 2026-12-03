using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>A lost robot is counted across a save, and its log line says what it was doing and how far from a charger it was (2026-12-04).</summary>
    public class LostRobotTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        static PlanetSimulation Colony() => new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true };

        [Test]
        public void TheDestroyedCount_SurvivesASaveAndLoad_AndAnOlderSaveStartsAtZero()
        {
            var sim = Colony();
            sim.DestroyRobot(sim.Workforce.Robots[0].Id);
            Assert.AreEqual(1, sim.RobotsDestroyed);
            SimulationState state = sim.CaptureState();
            var other = Colony();
            Assert.IsTrue(other.RestoreState(state));
            Assert.AreEqual(1, other.RobotsDestroyed);
            state.Version = 78;
            Assert.IsTrue(other.RestoreState(state));
            Assert.AreEqual(0, other.RobotsDestroyed);
        }

        [Test]
        public void TheLogLine_SaysTheTaskAndTheWayToTheNearestCharger()
        {
            var sim = Colony();
            sim.Debug.FreeBuilding = true;
            sim.PlaceChargingStation(sim.BaseTileId, 0);
            sim.PlacePanel(sim.BaseTileId, 1, 0.35, Math.PI);
            sim.Tick(0.5);
            var robot = sim.Workforce.Robots[0];
            robot.Task = null;
            robot.Tile = Sphere.Neighbors[Sphere.Neighbors[sim.BaseTileId][0]].First(t => t != sim.BaseTileId && !Sphere.Neighbors[sim.BaseTileId].Contains(t));
            sim.DestroyRobot(robot.Id);
            string text = sim.OperationsLog.Last(o => o.Quantity == "Robot destroyed").Text;
            StringAssert.Contains("It had no task.", text);
            StringAssert.Contains("The nearest charger (tile ", text);
            StringAssert.Contains("Wh, one charge gives", text);
        }
    }
}
