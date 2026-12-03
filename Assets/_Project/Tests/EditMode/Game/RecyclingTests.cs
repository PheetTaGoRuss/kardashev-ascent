using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>Recycling v1 (RS-09): taking a building down leaves its unsalvaged metals as scrap; a Recycler remelts scrap into metal and slag.</summary>
    public class RecyclingTests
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

        static int Free(PlanetSimulation sim, BuildingType type) =>
            Enumerable.Range(0, sim.SlotCount(sim.BaseTileId)).First(s => sim.CanPlace(type, sim.BaseTileId, s));

        static void Build(PlanetSimulation sim, int slot)
        {
            for (int h = 0; h < 400 && sim.IsUnderConstruction(sim.BaseTileId, slot); h++) sim.Tick(1.0);
            Assert.IsFalse(sim.IsUnderConstruction(sim.BaseTileId, slot), "built");
        }

        [Test]
        public void TakingABuildingDown_GivesBackTheSalvagedShare_AndTheRestOfItsMetalsAsScrap()
        {
            var sim = Colony();
            int slot = Free(sim, BuildingType.Workshop);
            Assert.IsTrue(sim.PlaceWorkshop(sim.BaseTileId, slot));
            Build(sim, slot);
            MaterialBill bill = sim.BuildBill(BuildingType.Workshop);
            double iron = sim.Materials[Material.Iron], copper = sim.Materials[Material.Copper];
            Assert.IsTrue(sim.RemoveBuilding(sim.BaseTileId, slot));
            Assert.AreEqual(iron + BuildCosts.SalvageShare * bill[Material.Iron], sim.Materials[Material.Iron], 1e-6);
            Assert.AreEqual(5000.0 + (1.0 - BuildCosts.SalvageShare) * bill[Material.Iron], sim.Materials[Material.IronScrap], 1e-6);
            Assert.AreEqual(5000.0 + (1.0 - BuildCosts.SalvageShare) * bill[Material.Copper], sim.Materials[Material.CopperScrap], 1e-6);
            Assert.AreEqual(bill[Material.Copper], sim.Materials[Material.Copper] - copper + sim.Materials[Material.CopperScrap] - 5000.0, 1e-6, "all of the copper is accounted for");
        }

        [Test]
        public void ARecycler_RemeltsScrap_KeepingTheMass_AndDrawingItsEnergyFromTheGrid()
        {
            var sim = Colony();
            sim.Debug.UnlockAll = true;
            int shop = Free(sim, BuildingType.Workshop);
            Assert.IsTrue(sim.PlaceWorkshop(sim.BaseTileId, shop));
            Build(sim, shop);
            int slot = Enumerable.Range(0, sim.SlotCount(sim.BaseTileId)).First(s => sim.CanPlace(BuildingType.Recycler, sim.BaseTileId, s) && sim.RefineryBlocker(BuildingType.Recycler, sim.BaseTileId, s) == null);
            Assert.IsTrue(sim.PlaceRefinery(BuildingType.Recycler, sim.BaseTileId, slot));
            Build(sim, slot);
            sim.RefineryPowerForTests = true;   // power to spare: what is checked is the batch
            RefineRecipe r = Refining.Of(RefineProcess.SteelRemelt);
            Assert.AreEqual(r.InputKg, r.OutputKg + r.SlagKg, 1e-9, "the recipe keeps the mass");
            Assert.AreEqual(440.0 * r.InputKg, r.EnergyWh, 1e-6);
            double scrap = sim.MassHeldKg(Material.IronScrap), iron = sim.MassHeldKg(Material.Iron), slag = sim.MassHeldKg(Material.Slag);
            var start = Materials.All.ToDictionary(m => m, m => sim.MassHeldKg(m));
            sim.MassBook.Clear();
            Assert.IsNull(sim.OrderRefine(RefineProcess.SteelRemelt));
            double drawn = 0.0;
            for (int h = 0; h < 400 && sim.MassBook.CreditKg(Material.Iron, MassReason.PlantOut) <= 0.0; h++) { sim.Tick(1.0); drawn = Math.Max(drawn, sim.RefineryPowerW); }
            Assert.AreEqual(r.OutputKg, sim.MassBook.CreditKg(Material.Iron, MassReason.PlantOut), 1e-6, "the metal came out");
            Assert.AreEqual(r.SlagKg, sim.MassBook.CreditKg(Material.Slag, MassReason.PlantOut), 1e-6, "and the slag");
            Assert.AreEqual(r.InputKg, sim.MassBook.DebitKg(Material.IronScrap, MassReason.PlantIn), 1e-6, "from that much scrap");
            Assert.AreEqual(r.EnergyWh / r.Hours, drawn, 1e-6, "the furnace drew its recipe energy over its hours, as a grid load");
            Assert.AreEqual("", MassLedgerTests.Reconcile(sim, start));
            Assert.Greater(scrap, 0.0);
        }

        [Test]
        public void CopperScrap_TakesThePublishedSecondaryCopperEnergy()
        {
            RefineRecipe r = Refining.Of(RefineProcess.CopperRemelt);
            Assert.AreEqual(5600.0 * r.InputKg, r.EnergyWh, 1e-6, "20 MJ per kg, refining included");
        }

        [Test]
        public void ScrapAndARecycler_SurviveASaveAndLoad()
        {
            var sim = Colony();
            sim.Debug.UnlockAll = true;
            int shop = Free(sim, BuildingType.Workshop);
            sim.PlaceWorkshop(sim.BaseTileId, shop);
            Build(sim, shop);
            int slot = Enumerable.Range(0, sim.SlotCount(sim.BaseTileId)).First(s => sim.CanPlace(BuildingType.Recycler, sim.BaseTileId, s) && sim.RefineryBlocker(BuildingType.Recycler, sim.BaseTileId, s) == null);
            Assert.IsTrue(sim.PlaceRefinery(BuildingType.Recycler, sim.BaseTileId, slot));
            Build(sim, slot);
            SimulationState state = sim.CaptureState();
            var other = new PlanetSimulation(Sphere, Surface, Earthlike) { ConstructionTimeEnabled = false };
            Assert.IsTrue(other.RestoreState(state));
            Assert.AreEqual(BuildingType.Recycler, other.GetBuilding(other.BaseTileId, slot));
            Assert.AreEqual(sim.Materials[Material.IronScrap], other.Materials[Material.IronScrap], 1e-9);
        }

        [Test]
        public void TheRecycler_UnlocksAtMilestoneTwo()
        {
            var sim = Colony();
            Assert.IsNotNull(sim.RefineryBlocker(BuildingType.Recycler, sim.BaseTileId, 5));
            StringAssert.Contains("milestone 2", sim.RefineryBlocker(BuildingType.Recycler, sim.BaseTileId, 5));
        }
    }
}
