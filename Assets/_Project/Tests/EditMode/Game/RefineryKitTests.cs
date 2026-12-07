using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>
    /// The lander's refinery kit (2026-12-08, [rule]): the copper for the first alumina plant and the first electrolysis cell, held apart from the stock. Mars, advice-only run r19:
    /// no copper anywhere, 15 kg of aluminium, and the only cell site owed 60 kg of copper (29.6 kg of aluminium in its place); the cell is what makes aluminium, so it never came.
    /// </summary>
    public class RefineryKitTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        /// <summary>A colony with plenty of iron and rock, and no copper or aluminium at all.</summary>
        static PlanetSimulation NoCopperNoAluminium()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { WeatherEnabled = false };
            TestColony.AddCharger(sim);
            sim.DebugAddMaterials(5000.0);
            // refinery modules go next to a Robot Workshop
            int shop = -1;
            for (int s = 0; s < sim.SlotCount(sim.BaseTileId) && shop < 0; s++)
                if (sim.CanPlace(BuildingType.Workshop, sim.BaseTileId, s)) shop = s;
            Assert.IsTrue(sim.PlaceWorkshop(sim.BaseTileId, shop));
            for (int h = 0; h < 500 && sim.IsUnderConstruction(sim.BaseTileId, shop); h++) sim.Tick(1.0);
            Assert.IsFalse(sim.IsUnderConstruction(sim.BaseTileId, shop), "the workshop is built");
            sim.Materials.Set(Material.Copper, 0.0);
            sim.Materials.Set(Material.Aluminium, 0.0);
            return sim;
        }

        static int FreeSlot(PlanetSimulation sim, BuildingType type)
        {
            for (int s = 0; s < sim.SlotCount(sim.BaseTileId); s++)
                if (sim.CanPlace(type, sim.BaseTileId, s) && sim.RefineryBlocker(type, sim.BaseTileId, s) == null) return s;
            Assert.Fail("no free slot for " + type);
            return -1;
        }

        static int PlaceRefinery(PlanetSimulation sim, BuildingType type)
        {
            int s = FreeSlot(sim, type);
            Assert.IsTrue(sim.PlaceRefinery(type, sim.BaseTileId, s), type.ToString());
            return s;
        }

        [Test]
        public void TheKit_HoldsTheCopperOfOnePlantAndOneCell()
        {
            var sim = NoCopperNoAluminium();
            double kit = BuildCosts.AluminaPlant[Material.Copper] + BuildCosts.Electrolyser[Material.Copper];
            Assert.AreEqual(75.0, kit, 1e-9, "15 kg for the plant, 60 kg for the cell");
            Assert.AreEqual(kit, sim.RefineryKitCopperKg, 1e-9);
            Assert.AreEqual(0.0, sim.TotalKg(Material.Copper), 0.0, "the kit is not stock");
            Assert.AreEqual(0.0, sim.BillToBuild(BuildingType.Electrolyser)[Material.Copper], 0.0, "the build bar shows the cell without copper");
            Assert.AreEqual(0.0, sim.BillToBuild(BuildingType.Electrolyser)[Material.Aluminium], 0.0);
        }

        [Test]
        public void WithNoCopperOrAluminium_TheFirstPlantAndCell_AreBuiltFromTheKit_AndNothingElseTakesIt()
        {
            var sim = NoCopperNoAluminium();
            int charger = FreeSlot(sim, BuildingType.ChargingStation);
            Assert.IsTrue(sim.PlaceChargingStation(sim.BaseTileId, charger));   // queued first: it owes copper and must not get the kit's
            int plant = PlaceRefinery(sim, BuildingType.AluminaPlant);
            int cell = PlaceRefinery(sim, BuildingType.Electrolyser);
            foreach (int s in new[] { plant, cell })
            {
                MaterialBill owes = sim.Build.RemainingAt(sim.BaseTileId, s);
                Assert.AreEqual(0.0, owes[Material.Copper], 0.0, "the kit brings the copper");
                Assert.AreEqual(0.0, owes[Material.Aluminium], 0.0, "and no aluminium stands in for it");
                Assert.IsTrue((sim.StandInsAt(sim.BaseTileId, s) & StandIn.CopperFromRefineryKit) != 0);
            }
            Assert.AreEqual(0.0, sim.RefineryKitCopperKg, 1e-9, "both parts of the kit are in use");
            for (int h = 0; h < 1000 && (sim.IsUnderConstruction(sim.BaseTileId, plant) || sim.IsUnderConstruction(sim.BaseTileId, cell)); h++) sim.Tick(1.0);
            Assert.IsFalse(sim.IsUnderConstruction(sim.BaseTileId, plant), "the alumina plant is built");
            Assert.IsFalse(sim.IsUnderConstruction(sim.BaseTileId, cell), "the electrolysis cell is built");
            Assert.IsTrue(sim.IsUnderConstruction(sim.BaseTileId, charger), "the charging station still waits for copper");
            Assert.Greater(sim.Build.RemainingAt(sim.BaseTileId, charger)[Material.Copper], 0.0);
            // a second cell has no kit: it owes its copper
            int second = PlaceRefinery(sim, BuildingType.Electrolyser);
            Assert.AreEqual(BuildCosts.Electrolyser[Material.Copper], sim.Build.RemainingAt(sim.BaseTileId, second)[Material.Copper], 1e-9);
        }

        [Test]
        public void ACancelledKitSite_GivesTheKitBack()
        {
            var sim = NoCopperNoAluminium();
            int cell = PlaceRefinery(sim, BuildingType.Electrolyser);
            Assert.AreEqual(BuildCosts.AluminaPlant[Material.Copper], sim.RefineryKitCopperKg, 1e-9, "the cell's part is in use");
            Assert.IsTrue(sim.OrderSalvage(sim.BaseTileId, cell));   // a site is simply cancelled
            Assert.AreEqual(75.0, sim.RefineryKitCopperKg, 1e-9, "the cell's copper is back in the kit");
            int again = PlaceRefinery(sim, BuildingType.Electrolyser);
            Assert.AreEqual(0.0, sim.Build.RemainingAt(sim.BaseTileId, again)[Material.Copper], 0.0, "the next cell takes it");
        }

        [Test]
        public void AKitSite_KeepsItsKit_ThroughSaveAndLoad()
        {
            var a = NoCopperNoAluminium();
            int cell = PlaceRefinery(a, BuildingType.Electrolyser);
            var b = new PlanetSimulation(Sphere, Surface, Earthlike) { WeatherEnabled = false };
            Assert.IsTrue(b.RestoreState(a.CaptureState()));
            Assert.AreEqual(0.0, b.Build.RemainingAt(b.BaseTileId, cell)[Material.Copper], 0.0, "the loaded site still owes no copper");
            Assert.AreEqual(BuildCosts.AluminaPlant[Material.Copper], b.RefineryKitCopperKg, 1e-9, "only the plant's part is left");
        }
    }
}
