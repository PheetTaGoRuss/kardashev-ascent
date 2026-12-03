using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>Knowledge dividends (CO-09 v1): planners use the cautious end of what the colony believes, and measuring gains exactly the margin removed.</summary>
    public class KnowledgeDividendTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));

        static PlanetSimulation Colony(double meanC = -5.0)
        {
            var p = new PlanetSolarParams(SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0, 282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, meanC);
            var sim = new PlanetSimulation(Sphere, Surface, p) { ConstructionTimeEnabled = false, WeatherEnabled = false };
            KardashevAscent.Simulation.Tests.TestColony.AddCharger(sim);
            return sim;
        }

        static Dividend[] Learn(PlanetSimulation sim, ExperimentKind kind)
        {
            Assert.IsEmpty(sim.Dividends(kind), "nothing is told before measuring");
            sim.LearnExperimentForTests(kind);
            Dividend[] d = sim.Dividends(kind).ToArray();
            Assert.IsNotEmpty(d);
            foreach (Dividend x in d) { TestContext.WriteLine($"{kind}: {x.What} {x.Before:0.###} -> {x.After:0.###} {x.Unit}"); Assert.GreaterOrEqual(x.Gain, 0.0); }
            return d;
        }

        [Test]
        public void TheCableRating_IsPlannedAtTheLowEndOfThePressureEstimate_AndMeasuringGivesItBack()
        {
            var sim = Colony();
            double before = sim.CableDesignShare;
            Assert.Less(before, 1.0);
            double pa = sim.PressurePaAt(sim.BaseTileId);
            Assert.Less(sim.PressureEstimate.Low, pa, "the cautious end is thinner than the truth");
            Dividend d = Learn(sim, ExperimentKind.AirPressure)[0];
            Assert.AreEqual(1.0, sim.CableDesignShare, 1e-12);
            Assert.AreEqual(before * d.After, d.Before, 1e-9);
            Assert.Greater(d.After, d.Before);
        }

        [Test]
        public void TheClimb_IsPlannedAtTheHighEndOfTheRelief_UntilSurveyed()
        {
            var sim = Colony();
            double expected = 100.0 * sim.HighestPointEstimate.High / sim.HighestPointEstimate.Value;
            Dividend d = Learn(sim, ExperimentKind.ReliefSurvey)[0];
            Assert.AreEqual(expected, d.Before, 1e-9);
            Assert.AreEqual(100.0, d.After, 1e-9);
            Assert.Greater(d.Before, 100.0);
        }

        [Test]
        public void UnobservedCold_IsPlannedAtTheColdEnd_UntilTheSurfaceTemperatureIsMeasured()
        {
            var sim = Colony(-5.0);
            Assert.Greater(sim.ColdMarginC, 0.0);
            double winter = sim.WinterColdShare(), reactor = sim.FissionReactorPowerAtW(sim.BaseTileId);
            Dividend[] d = Learn(sim, ExperimentKind.SurfaceTemperature);
            Assert.AreEqual(0.0, sim.ColdMarginC);
            Assert.AreEqual(0.0, sim.HeatMarginC);
            Assert.Greater(sim.WinterColdShare(), winter, "the same hour, replanned with the measurement");
            Assert.GreaterOrEqual(sim.FissionReactorPowerAtW(sim.BaseTileId), reactor);
            Assert.AreNotEqual(d[0].Before, d[0].After, d[0].What);
            Assert.Greater(d[2].After, d[2].Before, d[2].What);
            var cold = Colony(-45.0);
            Dividend heater = Learn(cold, ExperimentKind.SurfaceTemperature)[3];
            Assert.Greater(heater.Before, heater.After, "less heater energy has to be kept back for a night out");
        }

        [Test]
        public void TheHeatingRatingOfLines_CarriesAMargin_UntilTheSurfaceTemperatureIsMeasured()
        {
            Assert.AreEqual(1.0, Colony(-45.0).CableThermalShare, "cold air stays under the rating's 30 C reference");
            var sim = Colony(30.0);
            Assert.Less(sim.CableThermalShare, 1.0);
            Assert.Greater(sim.CableThermalShare, 0.5);
            sim.LearnExperimentForTests(ExperimentKind.SurfaceTemperature);
            Assert.AreEqual(1.0, sim.CableThermalShare);
        }

        [Test]
        public void AnUnmappedWorldsReliefScale_CarriesTheGravityDoubt_UntilGravityIsMeasured()
        {
            var sim = Colony();
            KnowledgeEstimate before = sim.HighestPointEstimate;
            sim.LearnExperimentForTests(ExperimentKind.Gravity);
            KnowledgeEstimate after = sim.HighestPointEstimate;
            Assert.Greater(before.HalfRange / before.Value, after.HalfRange / after.Value);
            Assert.AreEqual(PlanetSimulation.ReliefSpreadAssumed * sim.Relief.MaxM, after.HalfRange, 1e-6);
        }

        [Test]
        public void TheReliefSurvey_ReportsTheTilesInOneChargeReach()
        {
            var sim = Colony(15.0);
            sim.LogisticsEnabled = true;
            Dividend reach = Learn(sim, ExperimentKind.ReliefSurvey)[1];
            Assert.AreEqual("tiles", reach.Unit);
            Assert.GreaterOrEqual(reach.After, reach.Before);
            Assert.Greater(reach.After, 0.0);
        }

        [Test]
        public void MiningIsPlannedAtTheLowEndOfTheGrade_UntilTheAssay()
        {
            var sim = Colony();
            int tile = Enumerable.Range(0, sim.TileCount).First(t => !sim.GetTile(t).IsWater && sim.Deposits.GradeOf(t, Material.Iron) > 0.0);
            sim.Deposits.MarkSurveyed(tile);
            double truth = KardashevAscent.Simulation.Robots.RobotSpecs.MiningKgPerHour * sim.Deposits.EffectiveGrade(tile, Material.Iron);
            Assert.Less(sim.PlannedMiningKgPerHour(tile, Material.Iron), truth);
            Dividend d = Learn(sim, ExperimentKind.OreAssay)[0];
            Assert.Greater(d.After, d.Before);
            Assert.AreEqual(truth, sim.PlannedMiningKgPerHour(tile, Material.Iron), 1e-9);
        }
    }
}
