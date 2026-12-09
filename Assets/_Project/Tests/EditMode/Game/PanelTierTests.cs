using KardashevAscent.Simulation.Energy;
using System;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>Bigger solar installations per slot as milestones unlock them.</summary>
    public class PanelTierTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));

        static PlanetSimulation Create(double luminositySun = 1.0)
        {
            var r = new PlanetRecord { id = "tiers" };
            r.solar.luminosityW = luminositySun * SolarConstants.SolarLuminosity;
            r.solar.obliquityDeg = 23.44;
            r.solar.airTemperatureC = 25.0;
            return new PlanetSimulation(Sphere, Surface, r);
        }

        /// <summary>A star 10⁵× dimmer: the lander's ~100 kW is planet K 0.4, so a day unlocks solar farms (milestone 4).</summary>
        static PlanetSimulation WithFarms()
        {
            var sim = Create(1e-5);
            sim.Tick(24.0);
            Assume.That(sim.MilestonesReached, Is.GreaterThanOrEqualTo(3));
            return sim;
        }

        static double Tilt(PlanetSimulation sim) => Math.Abs(sim.GetTile(sim.BaseTileId).Latitude);

        [TestCase(0, 0)]
        [TestCase(2, 0)]
        [TestCase(3, 1)]
        [TestCase(4, 1)]
        [TestCase(5, 2)]
        [TestCase(7, 3)]
        [TestCase(8, 4)]
        [TestCase(10, 4)]
        public void Tier_FollowsMilestones(int milestones, int tier)
        {
            Assert.AreEqual(tier, PanelTiers.For(milestones));
        }

        [TestCase(1.0, 0)]
        [TestCase(100.0, 1)]
        [TestCase(80.0, 1)]
        [TestCase(10_000.0, 2)]
        [TestCase(100_000.0, 3)]
        [TestCase(145_000.0, 3)]
        public void OfScale_FindsABuiltPanelsTier(double scale, int tier)
        {
            Assert.AreEqual(tier, PanelTiers.OfScale(scale));
        }

        [TestCase(10_000.0, "1 ha")]
        [TestCase(1e6, "1 km²")]
        [TestCase(1e8, "100 km²")]
        [TestCase(1e9, "1,000 km²")]
        public void FormatArea_HectaresThenSquareKilometres(double m2, string text)
        {
            Assert.AreEqual(text, PanelTiers.FormatArea(m2));
        }

        [Test]
        public void UnlockedAt_NamesTheNewTier()
        {
            Assert.AreEqual(1, PanelTiers.UnlockedAt(3));
            Assert.AreEqual("Solar farm", PanelTiers.All[PanelTiers.UnlockedAt(3)].Name);
            Assert.AreEqual(-1, PanelTiers.UnlockedAt(4));
            Assert.AreEqual(-1, PanelTiers.UnlockedAt(0));
        }

        [Test]
        public void StartsWithOneHectarePanels()
        {
            var sim = Create();
            Assert.AreEqual(0, sim.PanelTier);
            Assert.AreEqual(10_000.0, sim.NewPanelAreaM2(sim.BaseTileId));
            Assert.IsTrue(sim.PlacePanel(sim.BaseTileId, 0, Tilt(sim), Math.PI));
            Assert.AreEqual(10_000.0, sim.PanelAreaAt(sim.BaseTileId, 0));
            Assert.AreEqual(0.0, sim.PanelAreaAt(sim.BaseTileId, 1));
        }

        [Test]
        public void Farms_CoverAHundredTimesTheGround_AndCostAHundredTimesMore()
        {
            var small = Create();
            var big = WithFarms();
            Assert.AreEqual(1, big.PanelTier);
            int t = big.BaseTileId;
            Assert.AreEqual(1e6, big.NewPanelAreaM2(t), 1e-6);
            Assert.AreEqual(100.0 * small.BuildBill(BuildingType.SolarPanel).TotalKg, big.BuildBill(BuildingType.SolarPanel).TotalKg, 1e-3);
            // Same star: output scales with area; capacity factor, payback and EROI don't depend on size.
            PanelPreview a = Create(1e-5).PreviewPanel(t, Tilt(small), Math.PI);
            PanelPreview b = big.PreviewPanel(t, Tilt(big), Math.PI);
            Assert.Greater(b.EnergyPerYearWh, 0.0);
            Assert.AreEqual(100.0, b.EnergyPerYearWh / a.EnergyPerYearWh, 1e-6);
            Assert.AreEqual(a.CapacityFactor, b.CapacityFactor, 1e-12);
            Assert.AreEqual(a.Eroi, b.Eroi, 1e-9);
            Assert.AreEqual(a.PaybackYears, b.PaybackYears, 1e-9);
        }

        [Test]
        public void BuiltPanels_KeepTheirSize_AndSalvageWhatTheyCost()
        {
            var sim = Create(1e-5);
            sim.ConstructionTimeEnabled = false;   // about sizes, not build time
            int t = sim.BaseTileId;
            Assert.IsTrue(sim.PlacePanel(t, 0, Tilt(sim), Math.PI));   // before any milestone: 1 ha
            sim.Tick(24.0);
            Assert.GreaterOrEqual(sim.PanelTier, 1);
            Assert.AreEqual(10_000.0, sim.PanelAreaAt(t, 0), "still a panel field");
            Assert.IsFalse(sim.IsUnderConstruction(t, 0));

            var rock = KardashevAscent.Simulation.Resources.Material.Rock;
            double stock = sim.Materials[rock];
            Assert.IsTrue(sim.RemovePanel(t, 0));
            double smallCost = KardashevAscent.Simulation.Resources.BuildCosts.Panel(10_000.0)[rock];
            Assert.AreEqual(stock + KardashevAscent.Simulation.Resources.BuildCosts.SalvageShare * smallCost, sim.Materials[rock], 1e-6, "salvage at its own size");
        }

        [Test]
        public void SlotArea_IsCappedAtHalfTheSlotsShareOfTheTile()
        {
            var sim = Create();
            sim.PanelAreaM2 = 1e15;   // absurd: bigger than the tile
            int t = sim.BaseTileId;
            double tileArea = 4.0 * Math.PI * Math.Pow(6.371e6, 2) / Sphere.TileCount;
            Assert.AreEqual(PanelTiers.CoverageLimit * tileArea / sim.SlotCount(t), sim.NewPanelAreaM2(t), tileArea * 1e-9, "panels cover at most half their ground (version 85)");
        }

        [Test]
        public void ATileFilledWithRegions_IsCoveredExactlyHalf_AndTakesNoMorePanels()
        {
            var sim = Create();
            sim.Debug.FreeBuilding = true;
            sim.SetMilestonesForTests(8);
            int t = sim.BaseTileId;
            double tileArea = 4.0 * Math.PI * Math.Pow(6.371e6, 2) / Sphere.TileCount;
            int fits = sim.FillableSlots(t, 7) / 7;
            Assert.GreaterOrEqual(fits, 5, "a 61-slot tile holds several seven-slot regions");
            Assert.Less(fits * 7, sim.SlotCount(t), "and leaves slots no region can use");
            int built = 0;
            for (int pass = 0; pass < 2 && built < fits; pass++)
                for (int k = 0; k < sim.SlotCount(t) && built < fits; k++)
                {
                    int s = pass == 0 ? k : sim.SlotCount(t) - 1 - k;
                    if (sim.CanPlace(BuildingType.SolarPanel, t, s) && sim.PlacePanel(t, s, 0.35, Math.PI)) built++;
                }
            if (built < fits) Assert.Inconclusive($"the lander's own buildings left room for {built} of {fits} regions here");
            Assert.AreEqual(0.5 * tileArea, sim.PanelGroundM2(t), tileArea * 1e-9, "every fillable slot built: exactly half the tile");
            Assert.AreEqual(0.0, sim.NewPanelAreaM2(t), "nothing is left for another panel");
            for (int s = 0; s < sim.SlotCount(t); s++)
                Assert.IsFalse(sim.PlacePanel(t, s, 0.35, Math.PI), "a tile half covered takes no more panels");
        }

        [Test]
        public void TheLastPanelOnATile_GetsOnlyTheGroundLeft()
        {
            var sim = Create();
            sim.Debug.FreeBuilding = true;
            sim.SetMilestonesForTests(8);
            int t = sim.BaseTileId;
            double tileArea = 4.0 * Math.PI * Math.Pow(6.371e6, 2) / Sphere.TileCount;
            double share = 0.5 * tileArea * 7 / sim.FillableSlots(t, 7);
            Assert.AreEqual(share, sim.NewPanelAreaM2(t), tileArea * 1e-9);
            sim.PanelAreaM2 = 1e15;   // absurd tiers: the share still caps each one
            Assert.AreEqual(share, sim.NewPanelAreaM2(t), tileArea * 1e-9);
        }

        [Test]
        public void Save_KeepsEachPanelsArea()
        {
            var a = WithFarms();
            int t = a.BaseTileId;
            Assert.IsTrue(a.PlacePanel(t, 0, Tilt(a), Math.PI));
            SimulationState state = a.CaptureState();
            Assert.AreEqual(1e6, state.Buildings.Find(r => r.Slot == 0 && r.Tile == t).AreaM2, 1e-6);

            var b = Create(1e-5);   // no milestones yet: new panels would be small
            Assert.IsTrue(b.RestoreState(state));
            Assert.AreEqual(1e6, b.PanelAreaAt(t, 0), 1e-6);
            Assert.AreEqual(a.MilestonesReached, b.MilestonesReached);
        }

        static double WattsPerM2(int milestones, out PlanetSimulation sim)
        {
            sim = Create();
            sim.Debug.FreeBuilding = true;
            sim.SetMilestonesForTests(milestones);
            int t = sim.BaseTileId;
            double before = sim.GenerationW;
            Assert.IsTrue(sim.PlacePanel(t, 0, Tilt(sim), Math.PI));
            return (sim.GenerationW - before) / sim.PanelAreaAt(t, 0);
        }

        [Test]
        public void SolarRegions_HaveTandemCells_HalfTheGround_AndTheSaveKeepsThem()
        {
            double array = WattsPerM2(7, out var a7), region = WattsPerM2(8, out var a8);
            int t = a8.BaseTileId;
            Assert.Greater(array, 0.0, "mid-morning at the lander");
            Assert.AreEqual(PanelTiers.TandemEfficiencyFactor, region / array, 1e-9, "the same sun on 30 % cells instead of 20 %");
            Assert.AreEqual(1.0, a7.PanelEfficiencyFactorAt(t, 0));
            Assert.AreEqual(1.5, a8.PanelEfficiencyFactorAt(t, 0), 1e-12);
            double tileArea = 4.0 * Math.PI * Math.Pow(6.371e6, 2) / Sphere.TileCount;
            Assert.AreEqual(0.5 * 7 * tileArea / a8.FillableSlots(t, 7), a8.PanelAreaAt(t, 0), tileArea * 1e-9, "a region covers half its seven slots' share of the ground regions can fill");

            SimulationState state = a8.CaptureState();
            var b = Create();
            Assert.IsTrue(b.RestoreState(state));
            Assert.AreEqual(1.5, b.PanelEfficiencyFactorAt(t, 0), 1e-12, "built panels keep their cells");
            foreach (BuildingRecord r in state.Buildings) r.PanelEfficiencyFactor = 0.0;   // a save before version 85
            var c = Create();
            Assert.IsTrue(c.RestoreState(state));
            Assert.AreEqual(1.0, c.PanelEfficiencyFactorAt(t, 0), "older saves had the base cells");
        }

        [Test]
        public void OldSave_PanelsWithoutAreaAreBaseFields()
        {
            var a = Create();
            int t = a.BaseTileId;
            Assert.IsTrue(a.PlacePanel(t, 0, Tilt(a), Math.PI));
            SimulationState state = a.CaptureState();
            foreach (BuildingRecord r in state.Buildings) r.AreaM2 = 0.0;
            var b = Create();
            Assert.IsTrue(b.RestoreState(state));
            Assert.AreEqual(10_000.0, b.PanelAreaAt(t, 0));
        }
    }
}
