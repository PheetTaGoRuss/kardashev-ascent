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

        static int TileNear(double latDeg) => Enumerable.Range(0, Sphere.TileCount).OrderBy(t => System.Math.Abs(Sphere.Latitude(t) * 180.0 / System.Math.PI - latDeg)).ThenBy(t => t).First();

        [Test]
        public void HighLatitudesOnMars_AreWarnedOfDarkWinters_WithoutANumber()
        {
            var sim = Colony(Mars(true));
            foreach (double lat in new[] { 0.0, 40.0, -50.0, 53.0 }) Assert.IsNull(sim.LandingWinterWarning(TileNear(lat)), $"{lat}");
            foreach (double lat in new[] { 60.0, -60.0, 84.0 })
            {
                string warning = sim.LandingWinterWarning(TileNear(lat));
                StringAssert.Contains("Long, dark winters", warning);
                Assert.IsFalse(warning.Any(char.IsDigit), "the latitude stays hidden (UI-11a)");
            }
        }

        [Test]
        public void WithoutSeasons_NoWinterWarning()
        {
            var flat = Mars(true); flat.solar.obliquityDeg = 0.0;
            Assert.IsNull(Colony(flat).LandingWinterWarning(TileNear(60.0)));
            var locked = Mars(true); locked.flags.tidallyLocked = true;
            Assert.IsNull(Colony(locked).LandingWinterWarning(TileNear(84.0)));
        }

        [Test]
        public void LowNoonHours_OnACircularOrbit_MatchesTheClosedForm()
        {
            // noon below 10 deg at 60 deg N with a tilt of 25.19 deg: declination under -20 deg, so cos x > sin 20 / sin 25.19 either side of the solstice
            const double rad = System.Math.PI / 180.0;
            double share = System.Math.Acos(System.Math.Sin(20.0 * rad) / System.Math.Sin(25.19 * rad)) / System.Math.PI;
            double hours = KardashevAscent.Simulation.Solar.SunPath.LowNoonHours(60.0 * rad, 25.19 * rad, 0.0, 0.0, 1000.0, 10.0, 3600);
            Assert.AreEqual(1000.0 * share, hours, 1.0);
        }
    }
}
