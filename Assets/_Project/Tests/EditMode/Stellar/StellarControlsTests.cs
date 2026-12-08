using KardashevAscent.Simulation.Solar;
using KardashevAscent.Simulation.Stellar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Stellar
{
    public class StellarControlsTests
    {
        [Test]
        public void Speeds_ArePause1_5_20YearsASecond_AndAStalledFrameIsCapped()
        {
            CollectionAssert.AreEqual(new[] { 0.0, 1.0, 5.0, 20.0 }, StellarControls.YearsPerSecond);
            Assert.AreEqual(0.0, StellarControls.YearsThisFrame(0, 0.1));
            Assert.AreEqual(0.5, StellarControls.YearsThisFrame(2, 0.1), 1e-12);
            Assert.AreEqual(20.0 * StellarControls.MaxFrameSeconds, StellarControls.YearsThisFrame(3, 3.0), 1e-12);
            Assert.AreEqual(3, StellarControls.ClampSpeed(9));
        }

        [Test]
        public void Sliders_MapToTheStageAndStayInRange()
        {
            Assert.AreEqual(SolarConstants.AstronomicalUnit, StellarControls.OrbitMFromAu(1.0), 1.0);
            Assert.AreEqual(0.3, StellarControls.AuFromOrbitM(StellarControls.OrbitMFromAu(0.1)), 1e-12);
            Assert.AreEqual(1.5, StellarControls.AuFromOrbitM(StellarControls.OrbitMFromAu(9.0)), 1e-12);
            Assert.AreEqual(0.9, StellarControls.ShareFromPercent(90.0), 1e-12);
            Assert.AreEqual(1.0, StellarControls.ShareFromPercent(140.0));
        }

        [Test]
        public void TheSaveText_RoundTrips()
        {
            var s = new StellarStage(StarSystem.Sun()) { GrowthShare = 0.37, SwarmOrbitM = 0.81 * SolarConstants.AstronomicalUnit };
            s.Step(23.45);
            string json = StellarControls.ToJson(s.Capture());
            StellarState back = StellarControls.FromJson(json);
            Assert.IsNotNull(back, json);
            var t = new StellarStage(StarSystem.Sun());
            Assert.IsTrue(t.Restore(back));
            Assert.AreEqual(s.Factories, t.Factories); Assert.AreEqual(s.CollectorMassKg, t.CollectorMassKg); Assert.AreEqual(s.SwarmOrbitM, t.SwarmOrbitM);
            Assert.AreEqual(s.GrowthShare, t.GrowthShare); Assert.AreEqual(s.Years, t.Years); Assert.AreEqual(s.SourceMinedKg, t.SourceMinedKg);
            Assert.IsNull(StellarControls.FromJson("not a save"));
            Assert.IsNull(StellarControls.FromJson(json.Replace("\"Version\": 1", "\"Version\": 2")));
        }

        [Test]
        public void PauseStopsTheClock_AndKeepsTheSpeed()
        {
            Assert.AreEqual(0.0, StellarControls.YearsThisFrame(3, 0.1, paused: true));
            Assert.AreEqual(StellarControls.YearsThisFrame(3, 0.1), StellarControls.YearsThisFrame(3, 0.1, paused: false));
            Assert.Greater(StellarControls.YearsThisFrame(3, 0.1, paused: false), 0.0);
        }

        [Test]
        public void StarNeverGoesBlack_FloorAtAFaintGlow()
        {
            Assert.AreEqual(1.0, StellarControls.StarBrightness(0.0), 1e-12);
            Assert.AreEqual(0.7, StellarControls.StarBrightness(0.3), 1e-12);
            Assert.AreEqual(StellarControls.StarGlowFloor, StellarControls.StarBrightness(1.0), 1e-12);
            Assert.AreEqual(StellarControls.StarGlowFloor, StellarControls.StarBrightness(1.5), 1e-12);
        }

        [Test]
        public void StarSystemFromPlanet_UsesThePlanetsStarAndOrbit()
        {
            var mars = new KardashevAscent.Simulation.Solar.PlanetSolarParams(3.828e26 * 0.98, 1.524 * KardashevAscent.Simulation.Solar.SolarConstants.AstronomicalUnit,
                0.0934, 0.4396, 4.9, 24.66, 16487.0, 0.5, 0.3, -60.0);
            StarSystem s = StarSystem.FromPlanet(mars, 2.5e15);
            Assert.AreEqual(mars.Luminosity, s.LuminosityW);
            Assert.AreEqual(mars.SemiMajorAxis, s.HomeOrbitM);
            Assert.AreEqual(2.5e15, s.HomeTypeITargetW);
            Assert.AreEqual(StarSystem.Sun().SourceMassKg, s.SourceMassKg, "Mercury-like source kept");
            Assert.AreEqual(StarSystem.Sun().SourceOrbitM, s.SourceOrbitM);
        }
    }
}
