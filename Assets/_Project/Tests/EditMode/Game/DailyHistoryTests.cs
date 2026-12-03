using System;
using System.Linq;
using KardashevAscent.Simulation.Energy;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>The daily history (phase 4): one value a day, an energy ledger that balances, saved with the game, capped.</summary>
    public class DailyHistoryTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        static PlanetSimulation Colony()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { WiredGrid = false };
            sim.Debug.UnlockAll = true; sim.Debug.FreeBuilding = true;
            foreach (Material m in Materials.All) sim.Materials.Add(m, 100.0);
            int slot = Enumerable.Range(0, sim.SlotCount(sim.BaseTileId)).First(s => sim.CanPlace(BuildingType.SolarPanel, sim.BaseTileId, s));
            Assert.IsTrue(sim.PlacePanel(sim.BaseTileId, slot, 0.4, Math.PI));
            return sim;
        }

        [Test]
        public void EveryDay_IsRecorded_AndTheEnergyBalances()
        {
            var sim = Colony();
            for (int h = 0; h < 24 * 10; h++) sim.Tick(1.0);
            DailyHistory r = sim.Records;
            Assert.GreaterOrEqual(r.Count, 9);
            double[] made = r.Series("energy.made");
            Assert.AreEqual(r.Count, made.Length);
            Assert.Greater(made.Sum(), 0.0);
            for (int d = 0; d < r.Count; d++)
                Assert.AreEqual(0.0, r.Series("energy.balance")[d], 1e-3 * Math.Max(1000.0, made[d]), "day " + d);
            Assert.Greater(r.Series(PlanetSimulation.MadeSeries(EnergySourceKind.Solar)).Sum(), 0.0);
            Assert.AreEqual(1.0, r.Series("panels.count").Last());
            Assert.Greater(r.Series("robots.count").Last(), 0.0);
            Assert.AreEqual(sim.MassHeldKg(Material.Iron), r.Series(PlanetSimulation.MaterialSeries(Material.Iron, "held")).Last(), 1.0);
        }

        [Test]
        public void TheHistory_IsSaved_AndAnOlderSaveStartsItEmpty()
        {
            var sim = Colony();
            for (int h = 0; h < 24 * 5 + 7; h++) sim.Tick(1.0);
            SimulationState state = sim.CaptureState();
            var again = Colony();
            Assert.IsTrue(again.RestoreState(state));
            Assert.AreEqual(sim.Records.Days, again.Records.Days);
            CollectionAssert.AreEqual(sim.Records.Series("energy.made"), again.Records.Series("energy.made"));
            for (int h = 0; h < 24; h++) { sim.Tick(1.0); again.Tick(1.0); }
            Assert.AreEqual(sim.Records.Series("energy.made").Last(), again.Records.Series("energy.made").Last(), 1e-3 * sim.Records.Series("energy.made").Last());
            state.Version = 74;
            var old = Colony();
            Assert.IsTrue(old.RestoreState(state));
            Assert.AreEqual(0, old.Records.Days);
            Assert.AreEqual(0, old.Records.SeriesNames.Count);
        }

        [Test]
        public void OnlyTheLastDaysAreKept()
        {
            var h = new DailyHistory();
            for (int d = 0; d < DailyHistory.Capacity + 800; d++) { h.Put("x", d + 1); if (d >= 4000) h.Put("late", 1.0); h.CloseDay(); }
            Assert.AreEqual(DailyHistory.Capacity, h.Count);
            Assert.AreEqual(800, h.FirstDay);
            double[] x = h.Series("x");
            Assert.AreEqual(801.0, x[0]);
            Assert.AreEqual(DailyHistory.Capacity + 800, x[x.Length - 1]);
            Assert.AreEqual(0.0, h.Series("late")[0]);
            Assert.AreEqual(1.0, h.Series("late")[h.Count - 1]);
        }
    }
}
