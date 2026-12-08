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
    /// Outpost kit targets (2026-12-08, Viridia new game from the record, landing 1805): the stock targets an outpost order sets for its kit outlived the outpost,
    /// so each finished outpost's depot was refilled with a kit's worth of iron and then sent a few grams every time it rusted, ~10,000 robot-hours a year.
    /// The targets now follow what the outpost still owes.
    /// </summary>
    public class KitTargetTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        static PlanetSimulation Make(out int tile)
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { WiredGrid = true, LogisticsEnabled = true, WeatherEnabled = false, ChemistryEnabled = false };
            TestColony.AddCharger(sim);
            sim.DebugAddMaterials(5000.0);
            tile = -1;
            foreach (int t in Sphere.Neighbors[sim.BaseTileId])
                if (!sim.GetTile(t).IsWater && sim.IsOpenGround(t) && !sim.IsPowered(t) && sim.OrderOutpost(t) == null) { tile = t; break; }
            Assert.GreaterOrEqual(tile, 0, "an outpost next to the base");
            return sim;
        }

        [Test]
        public void AnOutpostsKitTargets_GoWhenItOwesNothing()
        {
            var sim = Make(out int tile);
            Assert.Greater(sim.StockTarget(tile, Material.Iron), 0.0, "the kit asks for iron");
            Assert.IsTrue(sim.IsKitTargetTileForTests(tile));
            foreach (int s in Enumerable.Range(0, sim.SlotCount(tile)).Where(s => sim.GetBuilding(tile, s) != BuildingType.None).ToList()) sim.OrderSalvage(tile, s);   // the outpost is called off
            sim.Tick(1.0);
            Assert.IsEmpty(sim.StockTargets().Where(t => t.Tile == tile).ToList(), "no target is left on a tile that owes nothing");
            Assert.IsFalse(sim.IsKitTargetTileForTests(tile));
        }

        [Test]
        public void AKitTarget_IsNeverMoreThanTheOutpostOwes()
        {
            var sim = Make(out int tile);
            for (int h = 0; h < 200; h++)
            {
                sim.Tick(1.0);
                double owes = Enumerable.Range(0, sim.SlotCount(tile)).Where(s => sim.GetBuilding(tile, s) != BuildingType.None && sim.IsUnderConstruction(tile, s)).Sum(s => sim.Build.RemainingAt(tile, s)[Material.Iron]);
                Assert.LessOrEqual(sim.StockTarget(tile, Material.Iron), owes + 1e-6, $"hour {h}");
            }
        }

        [Test]
        public void ATargetThePlayerSets_OnAnOutpost_Stays()
        {
            var sim = Make(out int tile);
            Assert.IsTrue(sim.SetStockTarget(tile, Material.Iron, 50.0));
            Assert.IsFalse(sim.IsKitTargetTileForTests(tile), "the player's target takes the tile over");
            foreach (int s in Enumerable.Range(0, sim.SlotCount(tile)).Where(s => sim.GetBuilding(tile, s) != BuildingType.None).ToList()) sim.OrderSalvage(tile, s);
            sim.Tick(1.0);
            Assert.AreEqual(50.0, sim.StockTarget(tile, Material.Iron), 1e-9);
        }

        [Test]
        public void KitTargets_AreKeptThroughSaveAndLoad()
        {
            var a = Make(out int tile);
            var b = new PlanetSimulation(Sphere, Surface, Earthlike) { WiredGrid = true, LogisticsEnabled = true, WeatherEnabled = false, ChemistryEnabled = false };
            Assert.IsTrue(b.RestoreState(a.CaptureState()));
            Assert.IsTrue(b.IsKitTargetTileForTests(tile));
            Assert.AreEqual(a.StockTarget(tile, Material.Iron), b.StockTarget(tile, Material.Iron), 1e-9);
        }
    }
}
