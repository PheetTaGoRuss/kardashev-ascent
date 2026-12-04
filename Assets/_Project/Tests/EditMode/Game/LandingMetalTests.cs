using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>The landing rule for metals (2026-12-04): copper and a battery metal within two chargers; the default pick prefers it, other tiles are warned.</summary>
    public class LandingMetalTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(24);

        static PlanetRecord Mars(bool ancientWater)
        {
            var r = new PlanetRecord { id = "mars", displayName = "Mars" };
            r.solar.luminosityW = 3.828e26; r.solar.semiMajorAxisM = 227956038589.6944; r.solar.eccentricity = 0.0935; r.solar.yearLengthHours = 16487.52;
            r.solar.dayLengthHours = 24.6597; r.solar.obliquityDeg = 25.19; r.solar.perihelionLongitudeDeg = 250.87; r.solar.opticalDepth = 0.5;
            r.solar.surfacePressureEarth = 0.00628; r.solar.airTemperatureC = -59.0;
            r.planet.radiusM = 3393149.2; r.planet.surfaceGravityMs2 = 3.7044;
            r.look.terrainSeed = 1964534311; r.look.water = "none"; r.look.oceanFraction = 0.33;
            r.chemistry.ancientWater = ancientWater;
            return r;
        }

        static PlanetSimulation Colony(PlanetRecord r) => new PlanetSimulation(Sphere, PlanetSurface.Generate(Sphere, r.ToSurfaceSettings()), r) { LogisticsEnabled = true };

        [Test]
        public void TheDefaultMarsLanding_MeetsTheRule_AndTheChargerChainReallyReachesCopper()
        {
            var sim = Colony(Mars(true));
            Assert.AreEqual(2, sim.LandingMetalScore(sim.BaseTileId));
            Assert.IsNull(sim.LandingMetalWarning(sim.BaseTileId));
            var chain = sim.MetalChargerChain(sim.BaseTileId, Material.Copper);
            Assert.IsNotNull(chain);
            Assert.LessOrEqual(chain.Count, PlanetSimulation.LandingChargers);
            sim.Debug.FreeBuilding = true;
            foreach (int t in chain)
                Assert.IsTrue(Enumerable.Range(0, sim.SlotCount(t)).Any(slot => sim.PlaceChargingStation(t, slot)), $"charger on tile {t}");
            sim.Tick(0.5);
            Assert.IsTrue(Enumerable.Range(0, sim.TileCount).Where(t => sim.Deposits.GradeOf(t, Material.Copper) > 0.0)
                .Any(t => sim.ReachAdviceFor(t).Kind == ReachKind.InReach), "no copper tile is in reach through the chain");
        }

        [Test]
        public void ATileThatFailsTheRule_IsWarned_NamingTheMetal()
        {
            var sim = Colony(Mars(false));   // no salt and no lithium anywhere
            string warning = sim.LandingMetalWarning(sim.BaseTileId);
            StringAssert.Contains("battery metal", warning);
            StringAssert.Contains("You can still land.", warning);
            Assert.Less(sim.LandingMetalScore(sim.BaseTileId), 2);
        }
    }
}
