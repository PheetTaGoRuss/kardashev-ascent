using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>Waste heat in play (EN-09, EN-12): the ledger balances, and heat warms the tile it is released on.</summary>
    public class WasteHeatPlayTests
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
            for (int i = 0; i < 6; i++)
            {
                int s = Enumerable.Range(0, sim.SlotCount(sim.BaseTileId)).FirstOrDefault(x => sim.CanPlace(BuildingType.SolarPanel, sim.BaseTileId, x));
                sim.PlacePanel(sim.BaseTileId, s, 0.4, Math.PI);
            }
            for (int t = 0, n = 0; t < sim.TileCount && n < 1; t++)
                if (t != sim.BaseTileId && Enumerable.Range(0, sim.SlotCount(t)).Any(s => sim.PlaceFissionReactor(t, s))) n++;
            return sim;
        }

        [Test]
        public void EveryWattGenerated_IsStored_Curtailed_OrReleasedAsHeat()
        {
            var sim = Colony();
            for (int h = 0; h < 24 * 20; h++)
            {
                sim.Tick(1.0);
                double generated = sim.GenerationW + sim.LineHeatW + sim.ConversionHeatW;
                double accounted = sim.TotalWasteHeatW + sim.CurtailedW + sim.BatteryStoredRateW;
                Assert.AreEqual(generated, accounted, 1e-6 * Math.Max(1.0, generated), "hour " + h);
            }
            Assert.Greater(sim.ConversionHeatW, 60_000.0, "the reactor's waste heat is counted");
            Assert.Greater(sim.Records.Series("energy.heat").Sum(), 0.0);
        }

        [Test]
        public void AGigawattOnOneTile_WarmsThatTile_AndNotAFarOne()
        {
            var plain = Colony(); var hot = Colony();
            int tile = plain.BaseTileId, far = (tile + plain.TileCount / 2) % plain.TileCount;
            hot.ExtraHeatForTests[tile] = 1e9;
            plain.Tick(1.0); hot.Tick(1.0);
            double warmed = hot.WeatherAt(tile).AirC - plain.WeatherAt(tile).AirC;
            Assert.Greater(warmed, 1e-4);
            Assert.Less(warmed, 0.1, "a tile is hundreds of thousands of square kilometres");
            Assert.Less(Math.Abs(hot.WeatherAt(far).AirC - plain.WeatherAt(far).AirC), 0.01 * warmed);
            var again = Colony();
            Assert.IsTrue(again.RestoreState(hot.CaptureState()));
            Assert.AreEqual(hot.TileWarmingK(tile), again.TileWarmingK(tile), 1e-12);
        }
    }
}
