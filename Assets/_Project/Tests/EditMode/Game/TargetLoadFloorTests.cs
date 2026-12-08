using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>
    /// [rule] 2026-12-08: a stock-target load is at least <see cref="PlanetSimulation.MinHaulLoadKg"/> unless it fills the target. Record-built Viridia 1805: the base's
    /// lithium target pulled each few grams a mine made as its own load (~7,300 robot-hours a year on loads under 1 kg).
    /// </summary>
    public class TargetLoadFloorTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        static PlanetSimulation Make(out int near)
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, WeatherEnabled = false, ChemistryEnabled = false };
            TestColony.AddCharger(sim);
            near = Sphere.Neighbors[sim.BaseTileId].First(t => !sim.GetTile(t).IsWater && sim.IsOpenGround(t));
            sim.SetDepotKgForTests(sim.BaseTileId, Material.Lithium, 0.0);
            return sim;
        }

        static bool LithiumHaul(PlanetSimulation sim, int from) => sim.HaulOrders().Any(o => o.From == from && o.To == sim.BaseTileId && o.Material == Material.Lithium);

        [Test]
        public void AFewGramsAtAMine_WaitUntilTheyMakeALoad()
        {
            var sim = Make(out int near);
            Assert.IsTrue(sim.SetStockTarget(sim.BaseTileId, Material.Lithium, 100.0));
            sim.SetDepotKgForTests(near, Material.Lithium, 0.5);
            for (int h = 0; h < 6; h++) sim.Tick(1.0);
            Assert.IsFalse(LithiumHaul(sim, near), "half a kilo is not a load for a 100 kg target");
            sim.SetDepotKgForTests(near, Material.Lithium, PlanetSimulation.MinHaulLoadKg + 1.0);
            sim.Tick(1.0);
            Assert.IsTrue(LithiumHaul(sim, near), "a full load goes");
        }

        [Test]
        public void ASmallLoadThatFillsTheTarget_Goes()
        {
            var sim = Make(out int near);
            Assert.IsTrue(sim.SetStockTarget(sim.BaseTileId, Material.Lithium, 0.5));
            sim.SetDepotKgForTests(near, Material.Lithium, 0.5);
            sim.Tick(1.0);
            Assert.IsTrue(LithiumHaul(sim, near), "the last half kilo of a small target is hauled");
        }
    }
}
