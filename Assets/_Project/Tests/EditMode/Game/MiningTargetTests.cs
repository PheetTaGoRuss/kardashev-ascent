using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>A mining order with a stock target pauses there, frees its robots, and resumes 10 % below it.</summary>
    public class MiningTargetTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        static PlanetSimulation Colony()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { ConstructionTimeEnabled = false };
            KardashevAscent.Simulation.Tests.TestColony.AddCharger(sim);
            sim.Deposits.MarkSurveyed(sim.BaseTileId);
            return sim;
        }

        static int Miners(PlanetSimulation sim) => sim.Workforce.Robots.Count(r => r.Task.HasValue && r.Task.Value.Kind == TaskKind.Mine);

        [Test]
        public void TheMine_PausesAtItsTarget_FreesItsRobots_AndResumesTenPercentBelow()
        {
            var sim = Colony();
            double target = sim.TotalKg(Material.Rock) + 200.0;
            Assert.IsTrue(sim.OrderMining(sim.BaseTileId, Material.Rock, target));
            Assert.AreEqual(target, sim.MiningTargetKg(sim.BaseTileId, Material.Rock));
            for (int h = 0; h < 600 && !sim.IsMiningPausedAtTarget(sim.BaseTileId, Material.Rock); h++) sim.Tick(1.0);
            Assert.IsTrue(sim.IsMiningPausedAtTarget(sim.BaseTileId, Material.Rock));
            sim.Tick(1.0);
            Assert.AreEqual(0, Miners(sim), "its robots are free");
            double held = sim.TotalKg(Material.Rock);
            for (int h = 0; h < 48; h++) sim.Tick(1.0);
            Assert.AreEqual(held, sim.TotalKg(Material.Rock), 1e-6, "nothing more is dug");

            sim.Materials.Take(Material.Rock, held - 0.95 * target);
            sim.Tick(1.0);
            Assert.IsTrue(sim.IsMiningPausedAtTarget(sim.BaseTileId, Material.Rock), "5 % below is not enough");
            sim.Materials.Take(Material.Rock, 0.1 * target);
            for (int h = 0; h < 48; h++) sim.Tick(1.0);
            Assert.Greater(sim.TotalKg(Material.Rock), 0.85 * target, "it digs again");
        }

        [Test]
        public void TheTarget_IsSaved_AndCanBeCleared()
        {
            var sim = Colony();
            Assert.IsTrue(sim.OrderMining(sim.BaseTileId, Material.Rock, 1.0));
            sim.Materials.Add(Material.Rock, 10.0);
            sim.Tick(1.0);
            var other = new PlanetSimulation(Sphere, Surface, Earthlike) { ConstructionTimeEnabled = false };
            Assert.IsTrue(other.RestoreState(sim.CaptureState()));
            Assert.AreEqual(1.0, other.MiningTargetKg(other.BaseTileId, Material.Rock));
            Assert.IsTrue(other.IsMiningPausedAtTarget(other.BaseTileId, Material.Rock));
            Assert.IsTrue(other.SetMiningTarget(other.BaseTileId, Material.Rock, 0.0));
            Assert.IsFalse(other.IsMiningPausedAtTarget(other.BaseTileId, Material.Rock));
        }
    }
}
