using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Operations;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>
    /// The cut-off call-in is waived for a robot finishing a one-way outpost (2026-12-08, record-built Viridia 1442: the builder was called in on arrival every day for a year
    /// and the outpost never started). Guards: the kit is on the tile, the site progresses, the battery is above the floor; every other rule still applies.
    /// </summary>
    public class OutpostBuilderCutOffTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        static bool Open(PlanetSimulation sim, int t) => !sim.GetTile(t).IsWater && sim.IsOpenGround(t);

        /// <summary>A wired colony with outpost sites queued on a tile outside the network, the starter rulebook, and the first robot standing on the tile with the build task, cut off for 7 h.</summary>
        static (PlanetSimulation sim, Robot r, int tile, Rule cutOff, Rule night) Builder(bool kit)
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { WiredGrid = true, LogisticsEnabled = true, WeatherEnabled = false };
            sim.Workforce.OneWayOutpostOk = (rb, t) => true;   // the one-way verdict passed (its own tests cover it; on this small test world its panels never pass it)
            sim.Tick(0.5);
            sim.InstallStarterRulebook();
            Robot r = sim.Workforce.Robots.First();
            int tile = Enumerable.Range(0, sim.TileCount).Where(t => Open(sim, t) && !sim.Network.IsCovered(t) && sim.Routes.HoursBetween(sim.BaseTileId, t) < 60.0)
                .OrderBy(t => sim.Routes.HoursBetween(sim.BaseTileId, t)).ThenBy(t => t).First();
            Assert.IsTrue(sim.PlacePanel(tile, 0, 0.35, Math.PI)); sim.PlaceBuildingWire(tile, 0);
            Assert.IsTrue(sim.PlacePanel(tile, 1, 0.35, Math.PI)); sim.PlaceBuildingWire(tile, 1);
            Assert.IsTrue(sim.PlaceChargingStation(tile, 2)); sim.PlaceBuildingWire(tile, 2);
            if (kit) foreach (Material m in Materials.All) sim.PutMaterials(tile, m, 5000.0);
            r.Tile = tile;
            r.Task = new WorkTask(TaskKind.Build, tile, 0);
            r.Connected = false; r.HoursOffline = 7.0;
            var rules = sim.CurrentRulesForTest();
            return (sim, r, tile, rules.First(x => x.Name == "Return to the hub when cut off"), rules.First(x => x.Name == "Night safing below 25 % battery"));
        }

        [Test]
        public void ABuilderFinishingAnOutpost_IsNotCalledIn_AndTheStatusSaysWhy()
        {
            var (sim, r, tile, cutOff, night) = Builder(kit: true);
            int waived = sim.OutpostBuilderWaiver(r);
            Assert.AreEqual(tile, waived);
            Assert.IsFalse(sim.AppliesWithWaiver(cutOff, r, waived), "the cut-off call-in is waived");
            StringAssert.StartsWith($"Cut off, finishing outpost at tile {tile} (rule \"Return to the hub when cut off\" waived", sim.OutpostBuilderStatus(r));
        }

        [Test]
        public void ABuilderWhoseKitIsNotThereYet_IsCalledInAsBefore()
        {
            var (sim, r, tile, cutOff, _) = Builder(kit: false);
            int waived = sim.OutpostBuilderWaiver(r);
            Assert.AreEqual(-1, waived);
            Assert.IsTrue(sim.AppliesWithWaiver(cutOff, r, waived));
        }

        [Test]
        public void AStalledSite_EndsTheWaiver_After12Hours()
        {
            var (sim, r, tile, cutOff, _) = Builder(kit: true);
            Assert.AreEqual(tile, sim.OutpostBuilderWaiver(r));
            var w = sim.outpostBuilderWatch[r.Id];
            sim.outpostBuilderWatch[r.Id] = (w.Tile, w.Progress, w.RoseAt - PlanetSimulation.OutpostBuilderStallHours - 0.5);
            int waived = sim.OutpostBuilderWaiver(r);
            Assert.AreEqual(-1, waived, "no progress for 12 h while cut off");
            Assert.IsTrue(sim.AppliesWithWaiver(cutOff, r, waived));
        }

        [Test]
        public void ALowBattery_EndsTheWaiver_AndOtherRulesStillApply()
        {
            var (sim, r, tile, cutOff, night) = Builder(kit: true);
            int waived = sim.OutpostBuilderWaiver(r);
            Assert.AreEqual(tile, waived);
            Assert.IsTrue(sim.AppliesWithWaiver(night, r, waived), "night safing is not waived");
            r.Battery.Draw(r.Battery.UsableWh * 0.9, 1.0);
            Assert.Less(r.Battery.StateOfCharge, PlanetSimulation.OutpostBuilderMinSoc);
            Assert.AreEqual(-1, sim.OutpostBuilderWaiver(r));
        }
    }
}
