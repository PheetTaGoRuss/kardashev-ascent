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
    /// <summary>Events v1 (IN-09): impacts from a measured flux, deterministic from the seed, and a damaged building raises a repair job.</summary>
    public class EventTests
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
            foreach (Material m in Materials.All) sim.Materials.Add(m, 5000.0);
            return sim;
        }

        [Test]
        public void TheNumberOfImpacts_IsTheRateTimesTheTime_OverManySeeds()
        {
            const double perDay = 0.65; const int days = 200, seeds = 200;
            double total = 0.0;
            for (int seed = 1; seed <= seeds; seed++)
                for (long d = 0; d < days; d++) total += PlanetSimulation.ImpactsOfDay(seed, d, perDay, 1442).Count;
            Assert.AreEqual(perDay * days, total / seeds, 0.03 * perDay * days);
        }

        [Test]
        public void TheSameSeed_GivesTheSameImpacts_AndAnotherDoesNot()
        {
            string Run(int seed) => string.Join(";", Enumerable.Range(0, 50).SelectMany(d => PlanetSimulation.ImpactsOfDay(seed, d, 1.0, 1442)).Select(i => $"{i.Tile}:{i.Pick:R}"));
            Assert.AreEqual(Run(11), Run(11));
            Assert.AreNotEqual(Run(11), Run(12));
        }

        [Test]
        public void ADamagedBuilding_StopsWorking_RaisesARepairJob_AndARobotRepairsIt()
        {
            var sim = Colony();
            sim.EventsEnabled = false;
            Assert.IsTrue(sim.DebugForceImpact(sim.BaseTileId));
            ColonyEvent e = sim.ColonyEvents.Single(x => x.Kind == ColonyEventKind.Impact);
            Assert.AreEqual(sim.BaseTileId, e.Tile);
            Assert.IsTrue(sim.IsDamaged(e.Tile, e.Slot));
            Assert.IsTrue(sim.ElectricalOrders().Any(o => o.Action == ElectricalAction.RepairImpact && o.Tile == e.Tile && o.Slot == e.Slot), "a repair job");
            Assert.IsFalse(sim.CancelElectricalOrder(ElectricalAction.RepairImpact, e.Tile, e.Slot));
            var other = new PlanetSimulation(Sphere, Surface, Earthlike) { ConstructionTimeEnabled = false };
            Assert.IsTrue(other.RestoreState(sim.CaptureState()));
            Assert.IsTrue(other.IsDamaged(e.Tile, e.Slot), "saved");
            Assert.AreEqual(e.Text, other.ColonyEvents.Last().Text);
            for (int h = 0; h < 200 && sim.IsDamaged(e.Tile, e.Slot); h++) sim.Tick(0.5);
            Assert.IsFalse(sim.IsDamaged(e.Tile, e.Slot), "repaired");
        }

        [Test]
        public void ADiscovery_OnlyShowsARicherPocketTheMapAlreadyHolds()
        {
            var sim = Colony();
            int tile = Enumerable.Range(0, sim.TileCount).First(t => !sim.GetTile(t).IsWater && Materials.Mined.Any(m => m != Material.Rock && sim.Deposits.GradeOf(t, m) > 0.0
                && Sphere.Neighbors[t].Any(n => !sim.GetTile(n).IsWater && !sim.Deposits.IsSurveyed(n) && sim.Deposits.GradeOf(n, m) > sim.Deposits.GradeOf(t, m))));
            double[] before = Materials.Mined.SelectMany(m => Sphere.Neighbors[tile].Select(n => sim.Deposits.GradeOf(n, m))).ToArray();
            Assert.IsTrue(sim.DebugForceDiscovery(tile));
            ColonyEvent e = sim.ColonyEvents.Last();
            Assert.Contains(e.Tile, Sphere.Neighbors[tile].ToList());
            Assert.IsTrue(sim.Deposits.IsSurveyed(e.Tile));
            CollectionAssert.AreEqual(before, Materials.Mined.SelectMany(m => Sphere.Neighbors[tile].Select(n => sim.Deposits.GradeOf(n, m))).ToArray(), "nothing is invented");
        }
    }
}
