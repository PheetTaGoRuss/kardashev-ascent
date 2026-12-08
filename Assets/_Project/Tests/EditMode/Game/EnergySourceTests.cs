using System.Linq;
using KardashevAscent.Simulation.Energy;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;
using System;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>M7: every source answers one contract, and the grid's named loads and sources add up.</summary>
    public class EnergySourceTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        [Test]
        public void TheNamedEntries_BalanceEveryStep()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { WiredGrid = false };
            sim.Debug.UnlockAll = true; sim.Debug.FreeBuilding = true;
            int slot = Enumerable.Range(0, sim.SlotCount(sim.BaseTileId)).First(s => sim.CanPlace(BuildingType.SolarPanel, sim.BaseTileId, s));
            Assert.IsTrue(sim.PlacePanel(sim.BaseTileId, slot, 0.4, Math.PI));
            for (int h = 0; h < 72; h++)
            {
                sim.Tick(1.0);
                var e = sim.GridEntries();
                double made = e.Where(x => x.Kind == GridEntryKind.Source).Sum(x => x.W);
                double used = e.Where(x => x.Kind == GridEntryKind.Load).Sum(x => x.W);
                Assert.AreEqual(made, used, 1e-6 * Math.Max(1.0, made), "hour " + h);
            }
            Assert.AreEqual(10, sim.EnergySources.Count);
            CollectionAssert.AllItemsAreUnique(sim.EnergySources.Select(s => s.Id));
            Assert.AreEqual(1, sim.EnergySources.Single(s => s.Kind == EnergySourceKind.Solar).State.Units);
        }
    }
}
