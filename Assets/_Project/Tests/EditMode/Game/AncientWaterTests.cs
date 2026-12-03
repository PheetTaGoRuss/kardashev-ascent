using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>A planet that had water once keeps its salt flats; lithium brine and arc copper still need seas today (2026-12-04).</summary>
    public class AncientWaterTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);

        static PlanetRecord Mars(bool ancient)
        {
            var r = new PlanetRecord { id = "mars", displayName = "Mars" };
            r.solar.luminosityW = 3.828e26; r.solar.semiMajorAxisM = 227956038589.6944; r.solar.airTemperatureC = -59.0; r.solar.surfacePressureEarth = 0.00628;
            r.planet.radiusM = 3393149.2; r.planet.surfaceGravityMs2 = 3.7044;
            r.look.terrainSeed = 1964534311; r.look.water = "none"; r.look.oceanFraction = 0.33;
            r.chemistry.ancientWater = ancient;
            return r;
        }

        static PlanetSimulation Colony(PlanetRecord r) => new PlanetSimulation(Sphere, PlanetSurface.Generate(Sphere, r.ToSurfaceSettings()), r);

        static int Tiles(PlanetSimulation sim, Material m) => Enumerable.Range(0, sim.TileCount).Count(t => sim.Deposits.GradeOf(t, m) > 0.0);

        [Test]
        public void AncientWater_GivesSaltFlats_ButNoLithiumOrArcCopper()
        {
            var dry = Colony(Mars(false));
            var once = Colony(Mars(true));
            Assert.AreEqual(0, Tiles(dry, Material.Salt));
            Assert.Greater(Tiles(once, Material.Salt), 0);
            Assert.AreEqual(0, Tiles(once, Material.Lithium));
            Assert.AreEqual(Tiles(dry, Material.Copper), Tiles(once, Material.Copper));
        }

        [Test]
        public void SeasToday_CountAsAncientWater_WhenTheFieldIsMissing()
        {
            Assert.IsTrue(new PlanetRecord().ToChemistry().AncientWater);
            Assert.IsFalse(Mars(false).ToChemistry().AncientWater);
        }

        [Test]
        public void AnOlderMarsSave_Loads_AndFindsTheSalt()
        {
            SimulationState old = Colony(Mars(false)).CaptureState();
            var sim = Colony(Mars(true));
            Assert.IsTrue(sim.RestoreState(old));
            Assert.Greater(Tiles(sim, Material.Salt), 0);
        }
    }
}
