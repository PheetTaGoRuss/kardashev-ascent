using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>
    /// A new-game colony (starter rulebook): robots waiting at a charger outside the network used to stay in safe mode for ever, with all work off (found 2026-12-05 on record Viridia:
    /// the base mine had no crew for two years).
    /// </summary>
    public class SafeModeComeHomeTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);

        [Test]
        public void ARobotCutOffAtAFarCharger_ComesBackIntoCoverage_AndTakesWorkAgain()
        {
            var planet = new PlanetSolarParams(SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 0.409, 4.938, 24.0, 8766.0, 0.32, 0.3, 25.0);
            var sim = new PlanetSimulation(Sphere, PlanetSurface.Generate(Sphere, new SurfaceSettings(7)), planet) { LogisticsEnabled = true };
            sim.Debug.FreeBuilding = true;
            sim.PlacePanel(sim.BaseTileId, 1, 0.35, System.Math.PI);
            var network = sim.Workforce.Network;
            // the uncovered land tile nearest the base that takes a charger
            int far = Enumerable.Range(0, sim.TileCount)
                .Where(t => !network.IsCovered(t) && !sim.GetTile(t).IsWater && sim.IsOpenGround(t) && sim.Routes.Route(sim.BaseTileId, t) != null)
                .OrderBy(t => sim.Routes.HoursBetween(sim.BaseTileId, t)).First();
            Assert.IsTrue(Enumerable.Range(0, sim.SlotCount(far)).Any(sl => sim.PlaceChargingStation(far, sl)));
            Assert.IsTrue(sim.InstallStarterRulebook());
            sim.Tick(1.0);
            var robot = sim.Workforce.Robots[0];
            robot.Task = null;
            robot.Route.Clear();
            robot.Tile = far;
            bool back = false, named = false;
            for (int hour = 0; hour < 24 * 10 && !back; hour++)
            {
                sim.Tick(1.0);
                named |= sim.Workforce.RuleHold(robot, KardashevAscent.Simulation.Robots.TaskKind.Mine) == "cut off from the network (safe mode)";
                back = hour > 8 && robot.Connected && network.IsCovered(robot.Tile);
            }
            Assert.IsTrue(back, $"still on tile {robot.Tile}, cut off {robot.HoursOffline:0} h");
            Assert.IsTrue(named, "while cut off, the reason names safe mode");
            sim.Tick(1.0);
            Assert.IsNull(sim.Workforce.RuleHold(robot, KardashevAscent.Simulation.Robots.TaskKind.Mine), "nothing holds it now");
            Assert.IsNull(robot.PriorityOverride(KardashevAscent.Simulation.Robots.TaskKind.Mine), "back in contact, the safe mode lets go of its work");
        }
    }
}
