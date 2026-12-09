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
    /// <summary>Water W1, the hydrogen store (docs/design/water.md): water split on spare power, a fuel cell behind the battery.</summary>
    public class HydrogenStoreTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        static PlanetSimulation Wired(bool oxygenAir, int milestones = 3)
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { WiredGrid = true };
            if (oxygenAir) sim.Clouds = CloudModel.EarthClimatology;
            sim.Debug.FreeBuilding = true;
            sim.SetMilestonesForTests(milestones);
            return sim;
        }

        /// <summary>A finished, wired store on the nearest inland land tile (not a shore: its water comes from stock), wired back to the lander.</summary>
        static (int Tile, int Slot) Store(PlanetSimulation sim)
        {
            bool Land(int t) => !sim.GetTile(t).IsWater && sim.IsOpenGround(t);
            var parent = new System.Collections.Generic.Dictionary<int, int> { [sim.BaseTileId] = -1 };
            var queue = new System.Collections.Generic.Queue<int>();
            queue.Enqueue(sim.BaseTileId);
            int found = -1;
            while (queue.Count > 0 && found < 0)
            {
                int u = queue.Dequeue();
                foreach (int n in Sphere.Neighbors[u])
                {
                    if (parent.ContainsKey(n) || !Land(n)) continue;
                    parent[n] = u;
                    if (!sim.SeaWaterAt(n)) { found = n; break; }
                    queue.Enqueue(n);
                }
            }
            Assert.GreaterOrEqual(found, 0, "an inland tile");
            for (int t = found; parent[t] >= 0; t = parent[t]) Assert.IsTrue(sim.PlaceWire(t, parent[t], false));
            for (int s = 0; s < sim.SlotCount(found); s++)
                if (sim.PlaceHydrogenStore(found, s)) { sim.WireAllBuildings(); sim.Tick(0.25); return (found, s); }
            Assert.Fail("no room for a hydrogen store");
            return (-1, -1);
        }

        [Test]
        public void ItOpensAtMilestone3()
        {
            var sim = Wired(true, 2);
            int a = Sphere.Neighbors[sim.BaseTileId].First(n => !sim.GetTile(n).IsWater && sim.IsOpenGround(n));
            Assert.IsFalse(sim.PlaceHydrogenStore(a, 0));
            Assert.AreEqual(3, Unlocks.Of(BuildingType.HydrogenStore));
        }

        [Test]
        public void Charging_TakesTheWaterAndTheEnergyPerKg_AndDischargingGivesTheWaterBack()
        {
            var sim = Wired(true);
            var k = Store(sim);
            sim.PutMaterials(k.Tile, Material.Water, 1000.0);
            double water = sim.KgAt(k.Tile, Material.Water);
            double perKg = PlanetSimulation.ElectrolysisWhPerKgH2 + PlanetSimulation.IceMeltWhPerKgH2;   // stock water is ice
            Assert.AreEqual(perKg, sim.ChargeHydrogen(perKg, 1.0), 1e-6, "takes all it is offered while there is room and water");
            Assert.AreEqual(1.0, sim.HydrogenStoreInfo(k.Tile, k.Slot).Kg, 1e-9, "55 kWh and the melt make one kg");
            Assert.AreEqual(water - 18.015 / 2.016, sim.KgAt(k.Tile, Material.Water), 1e-9, "8.94 kg of water a kg");
            Assert.AreEqual(PlanetSimulation.FuelCellWhPerKgH2, sim.DischargeHydrogen(1e9, 1.0), 1e-6, "the fuel cell gives 16.65 kWh a kg back");
            Assert.AreEqual(0.0, sim.HydrogenStoreInfo(k.Tile, k.Slot).Kg, 1e-12);
            Assert.AreEqual(water, sim.KgAt(k.Tile, Material.Water), 1e-9, "its water goes back to the stock");
            Assert.That(PlanetSimulation.FuelCellWhPerKgH2 / PlanetSimulation.ElectrolysisWhPerKgH2, Is.InRange(0.29, 0.32), "a round trip near 30 %");
        }

        [Test]
        public void WithoutWater_ItCannotCharge()
        {
            var sim = Wired(true);
            var k = Store(sim);
            sim.SetStockForTests(k.Tile, Material.Water, 0.0);
            Assert.AreEqual(0.0, sim.ChargeHydrogen(1e6, 1.0));
            StringAssert.StartsWith("No water", sim.HydrogenStoreWarning(k.Tile));
        }

        [Test]
        public void OnAnAirlessWorld_TheOxygenIsKept_AndTheFuelCellNeedsIt()
        {
            var sim = Wired(false);
            Assert.IsFalse(sim.AirHasOxygen);
            var k = Store(sim);
            sim.PutMaterials(k.Tile, Material.Water, 1000.0);
            double perKg = PlanetSimulation.ElectrolysisWhPerKgH2 + PlanetSimulation.IceMeltWhPerKgH2;
            sim.ChargeHydrogen(perKg, 1.0);
            Assert.AreEqual(15.999 / 2.016, sim.KgAt(k.Tile, Material.Oxygen), 1e-9, "7.94 kg of oxygen kept a kg of hydrogen");
            sim.SetStockForTests(k.Tile, Material.Oxygen, 0.0);
            Assert.AreEqual(0.0, sim.DischargeHydrogen(1e9, 1.0), "no oxygen, no power");
            Assert.AreEqual(1.0, sim.HydrogenStoreInfo(k.Tile, k.Slot).Kg, 1e-9);
        }

        [Test]
        public void SaveAndLoad_KeepsTheHydrogenHeld()
        {
            var sim = Wired(true);
            var k = Store(sim);
            sim.PutMaterials(k.Tile, Material.Water, 1000.0);
            sim.ChargeHydrogen(3.0 * (PlanetSimulation.ElectrolysisWhPerKgH2 + PlanetSimulation.IceMeltWhPerKgH2), 1.0);
            var other = new PlanetSimulation(Sphere, Surface, Earthlike) { WiredGrid = true, Clouds = CloudModel.EarthClimatology };
            Assert.IsTrue(other.RestoreState(sim.CaptureState()));
            Assert.AreEqual(BuildingType.HydrogenStore, other.GetBuilding(k.Tile, k.Slot));
            Assert.AreEqual(3.0, other.HydrogenStoreInfo(k.Tile, k.Slot).Kg, 1e-9);
        }

        sealed class FakeStore : IGridStore
        {
            public double Charged, Gave, Holds = 1e12;
            public double Charge(double surplusW, double hours) { Charged += surplusW; return surplusW; }
            public double Discharge(double needW, double hours) { double w = Math.Min(needW, Holds); Gave += w; return w; }
        }

        [Test]
        public void TheGrid_UsesTheBatteryFirst_BothWays()
        {
            var grid = new PowerGrid(new Battery(1000.0, startFraction: 0.0), 100.0);
            var store = new FakeStore();
            grid.Backup = store;
            GridStep up = grid.Step(10_100.0, 1.0, 0.0);
            Assert.Greater(up.ChargeW, 0.0, "the battery charges first");
            Assert.AreEqual(10_000.0 - up.ChargeW, up.BackupChargeW, 1e-6, "the store takes what the battery leaves");
            Assert.AreEqual(0.0, up.CurtailedW, 1e-6);
            GridStep down = grid.Step(0.0, 1.0, 0.0);
            Assert.Greater(down.DischargeW, 0.0, "the battery gives first");
            Assert.AreEqual(100.0 - down.DischargeW, down.BackupDischargeW, 1e-6, "the store covers the rest");
            Assert.IsFalse(down.IsBrownout);
        }
    }
}
