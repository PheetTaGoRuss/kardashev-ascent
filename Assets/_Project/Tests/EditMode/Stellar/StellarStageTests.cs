using System;
using KardashevAscent.Simulation.Civilization;
using KardashevAscent.Simulation.Solar;
using KardashevAscent.Simulation.Stellar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Stellar
{
    public class StellarStageTests
    {
        const double AU = SolarConstants.AstronomicalUnit;

        static StellarStage WithShare(double share, double orbitM = AU)
        {
            var s = new StellarStage(StarSystem.Sun()) { SwarmOrbitM = orbitM };
            s.CollectorMassKg = -Math.Log(1.0 - share) * 4.0 * Math.PI * orbitM * orbitM * StellarStage.ArealDensityKgPerM2;
            return s;
        }

        static double DysonYear(StellarStage s, Func<double, double> growth, double maxYears)
        {
            while (s.Years < maxYears - 1e-9)
            {
                s.GrowthShare = growth(s.Years);
                s.Step(StellarStage.StepYears);
                if (s.DysonReached) return s.Years;
            }
            return double.PositiveInfinity;
        }

        [Test]
        public void TheDysonShare_Is1e26W_AndK2()
        {
            Assert.AreEqual(0.2612, 1e26 / SolarConstants.SolarLuminosity, 1e-4);
            Assert.AreEqual(2.000, Kardashev.K(1e26), 1e-9);
            var at = WithShare(StellarStage.DysonShare);
            Assert.AreEqual(2.000, at.K, 1e-3);
            Assert.IsTrue(at.DysonReached);
            Assert.IsFalse(WithShare(StellarStage.DysonShare - 1e-4).DysonReached);
            // the rounded 26.12 % is 9.9987e25 W, K 1.99999: the tenth 0.1-K milestone needs the full 1e26 W (26.123 %), so it comes just after the Dyson flag
            Assert.AreEqual(9, at.StageMilestones);
            Assert.AreEqual(10, WithShare(1e26 / SolarConstants.SolarLuminosity).StageMilestones, "Sun: from K 1.0 to K 2.0");
        }

        [Test]
        public void CollectorTemperature_At1AU_AndAtMercury()
        {
            var near = StellarStage.Solve(StellarStage.FluxAt(SolarConstants.SolarLuminosity, AU));
            Assert.That(near.TempK, Is.InRange(312.0, 316.0));
            Assert.AreEqual(0.187, near.Efficiency, 0.002);
            var hot = StellarStage.Solve(StellarStage.FluxAt(SolarConstants.SolarLuminosity, 0.387 * AU));
            Assert.Greater(hot.TempK, 450.0);
            Assert.Less(hot.Efficiency, 0.05);
            Assert.IsTrue(new StellarStage(StarSystem.Sun()) { SwarmOrbitM = 0.387 * AU }.HotWarning);
            Assert.IsFalse(new StellarStage(StarSystem.Sun()).HotWarning);
        }

        [Test]
        public void TheTemperature_Converges_InThreePasses()
        {
            foreach (double a in new[] { 0.387 * AU, AU })
                Assert.Less(StellarStage.Solve(StellarStage.FluxAt(SolarConstants.SolarLuminosity, a)).LastChangeK, 0.1, "orbit " + a / AU + " AU");
        }

        [Test]
        public void TheCapturedShare_NeverFalls_AsCollectorsAreAdded()
        {
            var s = new StellarStage(StarSystem.Sun()); double last = 0.0;
            for (double kg = 1e20; kg < 1e24; kg *= 1.5) { s.CollectorMassKg = kg; Assert.GreaterOrEqual(s.CapturedShare, last); last = s.CapturedShare; }
            Assert.AreEqual(8.5e22, -Math.Log(1.0 - StellarStage.DysonShare) * 4.0 * Math.PI * AU * AU, 0.02 * 8.5e22, "collector mass for Dyson at 1 AU");
        }

        [Test]
        public void EnergyPerKg_IsLaunchWithTransfer_PlusProcessing()
        {
            double expected = 18e6 * 1.2 + 90.3e6;
            Assert.AreEqual(expected, new StellarStage(StarSystem.Sun()).EnergyPerKgJ, 0.01 * expected);
        }

        [Test]
        public void MassAndEnergy_AreConservedEveryStep()
        {
            var s = new StellarStage(StarSystem.Sun()) { GrowthShare = 0.6 };
            for (int i = 0; i < 4000; i++)
            {
                s.Step(StellarStage.StepYears);
                double built = (s.Factories - 1.0) * StellarStage.FactoryMassKg + s.CollectorMassKg;
                Assert.AreEqual(s.SourceMinedKg, built, 1e-9 * Math.Max(1.0, s.SourceMinedKg), "mass at year " + s.Years);
                Assert.LessOrEqual(s.EnergyUsedJ, s.EnergyAvailableJ * (1.0 + 1e-12), "energy at year " + s.Years);
            }
        }

        [Test]
        public void AllCollectors_StaysFarFromDyson()
        {
            var s = new StellarStage(StarSystem.Sun());
            double year = DysonYear(s, _ => 0.0, 300.0);
            TestContext.Out.WriteLine($"all collectors: share {s.CapturedShare:E3} K {s.K:0.000} after {s.Years:0} yr");
            Assert.IsTrue(double.IsPositiveInfinity(year));
            Assert.Less(s.CapturedShare, 1e-6 * StellarStage.DysonShare);
        }

        [Test]
        public void GrowthUntilEnergyBound_ThenCollectors_ReachesDyson_In50To150Years()
        {
            // a sensible player: grow the factories while they, not the energy, limit the output, until they can make the Dyson mass in about 40 years; otherwise build collectors.
            // (Growing whenever factories are the limit, with no stop, buried Mercury in factories: 3.2e23 kg of them, Dyson never reached.)
            var s = new StellarStage(StarSystem.Sun());
            double enoughKgPerYear = 8.5e22 * StellarStage.ArealDensityKgPerM2 / 40.0;   // the Dyson film mass (8.5e22 m²) in 40 years
            double year = DysonYear(s, _ => s.Factories * StellarStage.FactoryKgPerYear < Math.Min(enoughKgPerYear, s.AvailableW * StellarStage.SecondsPerYear / s.EnergyPerKgJ) ? 1.0 : 0.0, 300.0);
            TestContext.Out.WriteLine($"grow while factory-bound up to 2.1e21 kg/yr, else collectors: Dyson at year {year:0.00}, factories {s.Factories:E3}, collectors {s.CollectorMassKg:E3} kg, T {s.CollectorTempK:0.0} K");
            Assert.That(year, Is.InRange(35.0, 150.0), "35: collectors became 0.16 kg/m² (director 2026-12-09), the film needs 6.25 × less mass");
        }

        [Test]
        public void TheSourceRunsOut()
        {
            var sys = StarSystem.Sun(); sys.SourceMassKg = 1e15;
            var s = new StellarStage(sys) { GrowthShare = 0.9 };
            s.Step(300.0);
            Assert.AreEqual(1e15, s.SourceMinedKg, 1.0);
            Assert.AreEqual(0.0, s.SourceLeftKg, 1.0);
            double before = s.SourceMinedKg; s.Step(10.0);
            Assert.AreEqual(before, s.SourceMinedKg, 1e-6);
        }

        [Test]
        public void AnInnerSwarm_DimsTheHomePlanet_AnOuterOneDoesNot()
        {
            var inner = WithShare(0.1, 0.7 * AU);
            Assert.AreEqual(1.0 - inner.CapturedShare, inner.HomeInsolationFactor, 1e-12);
            Assert.Less(inner.HomeInsolationFactor, 1.0);
            Assert.AreEqual(1.0, WithShare(0.1, 1.2 * AU).HomeInsolationFactor, 1e-12);
        }

        [Test]
        public void CaptureRestore_RoundTrips()
        {
            var s = new StellarStage(StarSystem.Sun()) { GrowthShare = 0.7, SwarmOrbitM = 0.8 * AU };
            s.Step(12.3);
            var state = s.Capture();
            Assert.AreEqual(StellarState.CurrentVersion, state.Version);
            var t = new StellarStage(StarSystem.Sun());
            Assert.IsTrue(t.Restore(state));
            Assert.AreEqual(s.Factories, t.Factories); Assert.AreEqual(s.CollectorMassKg, t.CollectorMassKg); Assert.AreEqual(s.SwarmOrbitM, t.SwarmOrbitM);
            Assert.AreEqual(s.GrowthShare, t.GrowthShare); Assert.AreEqual(s.SourceMinedKg, t.SourceMinedKg); Assert.AreEqual(s.Years, t.Years);
            Assert.AreEqual(s.EnergyUsedJ, t.EnergyUsedJ); Assert.AreEqual(s.EnergyAvailableJ, t.EnergyAvailableJ);
            s.Step(5.0); t.Step(5.0);
            Assert.AreEqual(s.CollectorMassKg, t.CollectorMassKg);
        }
    }
}
