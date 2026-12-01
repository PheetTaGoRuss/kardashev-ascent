using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>SupplyProblem: the read-only warning for tiles no robot load can reach.</summary>
    public class SupplyProblemTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        static PlanetSimulation Make() => new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, ChemistryEnabled = false };

        [Test]
        public void NextToTheBase_HasNoProblem_AndTheBaseItselfNone()
        {
            var sim = Make();
            int next = Sphere.Neighbors[sim.BaseTileId].First(n => !sim.GetTile(n).IsWater);
            Assert.IsNull(sim.SupplyProblem(next));
            Assert.IsNull(sim.SupplyProblem(sim.BaseTileId));
            Assert.IsNull(sim.SupplyProblem(-1));
        }

        [Test]
        public void AcrossThePlanet_SaysNoLoadCanReach()
        {
            var sim = Make();
            var far = Enumerable.Range(0, Sphere.TileCount).Where(t => !sim.GetTile(t).IsWater && sim.SupplyProblem(t) != null).ToList();
            Assert.IsNotEmpty(far, "some land tile is out of reach of any load");
            StringAssert.Contains("No load can reach", sim.SupplyProblem(far[0]));
        }

        [Test]
        public void WithoutLogistics_NothingIsHauled_SoNoProblem()
        {
            var sim = Make();
            int far = Enumerable.Range(0, Sphere.TileCount).First(t => !sim.GetTile(t).IsWater && sim.SupplyProblem(t) != null);
            sim.LogisticsEnabled = false;
            Assert.IsNull(sim.SupplyProblem(far));
            Assert.IsNull(sim.SupplyProblem(Sphere.TileCount));
        }
    }
}
