using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>Districts and Metropolises (rule A, director 2026-12-09): load centres that use the power made within their radius along the grid.</summary>
    public class DistrictTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        static PlanetSimulation Wired(int milestones = -1)
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { WiredGrid = true };
            sim.Debug.FreeBuilding = true;
            sim.SetMilestonesForTests(milestones < 0 ? PlanetSimulation.DistrictMilestone : milestones);
            return sim;
        }

        static bool Open(PlanetSimulation sim, int t) => !sim.GetTile(t).IsWater && sim.IsOpenGround(t);

        /// <summary>Two land neighbours of the lander that are not neighbours of each other (opposite sides).</summary>
        static (int A, int B) OppositeNeighbours(PlanetSimulation sim)
        {
            var ns = Sphere.Neighbors[sim.BaseTileId].Where(n => Open(sim, n)).ToList();
            foreach (int a in ns) foreach (int b in ns) if (a < b && !Sphere.Neighbors[a].Contains(b)) return (a, b);
            Assert.Inconclusive("no two opposite land neighbours of the lander");
            return (-1, -1);
        }

        static int Panels(PlanetSimulation sim, int tile, int max = 45)
        {
            int placed = 0;
            for (int s = 0; s < sim.SlotCount(tile) && placed < max; s++) if (sim.PlacePanel(tile, s, 0.35, Math.PI)) placed++;
            return placed;
        }

        static int District(PlanetSimulation sim, int tile)
        {
            for (int s = 0; s < sim.SlotCount(tile); s++) if (sim.PlaceDistrict(tile, s)) return s;
            Assert.Fail($"no room for a District on tile {tile}");
            return -1;
        }

        static void RunToNoon(PlanetSimulation sim, Func<bool> done) { for (int i = 0; i < 48 && !done(); i++) sim.Tick(1.0); }

        /// <summary>Two neighbouring open land tiles at least five hops from the lander: an island grid that never touches it.</summary>
        static (int A, int B) FarPair(PlanetSimulation sim)
        {
            var hops = new System.Collections.Generic.Dictionary<int, int> { [sim.BaseTileId] = 0 };
            var queue = new System.Collections.Generic.Queue<int>(); queue.Enqueue(sim.BaseTileId);
            while (queue.Count > 0) { int t = queue.Dequeue(); foreach (int n in Sphere.Neighbors[t]) if (!hops.ContainsKey(n)) { hops[n] = hops[t] + 1; queue.Enqueue(n); } }
            foreach (var kv in hops.OrderBy(k => k.Value).ThenBy(k => k.Key))
                if (kv.Value >= 5 && Open(sim, kv.Key))
                    foreach (int b in Sphere.Neighbors[kv.Key])
                        if (hops[b] >= 5 && Open(sim, b)) return (kv.Key, b);
            Assert.Inconclusive("no far land pair");
            return (-1, -1);
        }

        [Test]
        public void ADistrictOnAnIslandGrid_IsServedByItsOwnPanels_AndCountsInK()
        {
            // director 2026-12-09: "a District is served by any grid it's on"; an island never wired to the lander still adds to K
            var sim = Wired();
            var (a, b) = FarPair(sim);
            Assert.IsTrue(sim.PlaceWire(b, a, false));
            Assert.Greater(Panels(sim, b), 0);
            sim.WireAllBuildings();
            int slot = District(sim, a);
            sim.WireAllBuildings();
            RunToNoon(sim, () => sim.DistrictInfo(a, slot).ServedW > 0.0);
            Assert.IsFalse(sim.IsPowered(a), "the island never touches the lander grid");
            var info = sim.DistrictInfo(a, slot);
            Assert.Greater(info.AvailableW, 0.0, "the island's panels are in its radius");
            Assert.Greater(info.ServedW, 0.0, "it is served from them");
            Assert.AreEqual(info.ServedW, sim.DistrictServedW, 1e-6 * info.ServedW);
            Assert.GreaterOrEqual(sim.KardashevPowerW, info.ServedW * 0.999, "what it uses counts in K");
            Assert.Greater(sim.IslandDistrictTakenW, 0.0);
            Assert.LessOrEqual(sim.IslandGenerationW(b), sim.GenerationW, "the take is not counted twice");
        }

        [Test]
        public void ADistrictOnAnIslandWithNoSource_CantBePlaced()
        {
            var sim = Wired();
            var (a, b) = FarPair(sim);
            Assert.IsTrue(sim.PlaceWire(b, a, false));
            sim.WireAllBuildings();
            Assert.IsFalse(Enumerable.Range(0, sim.SlotCount(a)).Any(s => sim.PlaceDistrict(a, s)), "nothing on the island to serve it");
        }

        [Test]
        public void Districts_OpenAtMilestone3_AndMetropolisesAt6()
        {
            var sim = Wired(PlanetSimulation.DistrictMilestone - 1);
            StringAssert.Contains("milestone 3", sim.KnowledgeBlocker(BuildingType.District));
            sim.SetMilestonesForTests(PlanetSimulation.DistrictMilestone);
            Assert.IsNull(sim.KnowledgeBlocker(BuildingType.District));
            int a = Sphere.Neighbors[sim.BaseTileId].First(n => Open(sim, n));
            Assert.IsTrue(sim.PlaceWire(a, sim.BaseTileId, false));
            int slot = District(sim, a);
            sim.WireAllBuildings();
            sim.Tick(0.1);
            Assert.AreEqual(BuildingType.District, sim.GetBuilding(a, slot));
            StringAssert.Contains("milestone 6", sim.MetropolisBlocker(a, slot));
            Assert.IsFalse(sim.UpgradeToMetropolis(a, slot));
            sim.SetMilestonesForTests(PlanetSimulation.MetropolisMilestone);
            Assert.IsTrue(sim.UpgradeToMetropolis(a, slot));
            sim.Tick(0.1);
            Assert.AreEqual(BuildingType.Metropolis, sim.GetBuilding(a, slot));
            Assert.AreEqual(PlanetSimulation.MetropolisRadius, sim.DistrictInfo(a, slot).Radius);
            Assert.AreEqual(sim.TypeITargetW / 20.0, sim.DistrictInfo(a, slot).CapW, 1e-6 * sim.TypeITargetW);
        }

        [Test]
        public void DistrictsOnBothSides_ServeMoreThanTheLandersLinesCouldCarry()
        {
            var sim = Wired();
            var (a, b) = OppositeNeighbours(sim);
            Assert.IsTrue(sim.PlaceWire(a, sim.BaseTileId, false));
            Assert.IsTrue(sim.PlaceWire(b, sim.BaseTileId, false));
            int da = District(sim, a), db = District(sim, b);
            Assert.GreaterOrEqual(Panels(sim, a), 30);
            Assert.GreaterOrEqual(Panels(sim, b), 30);
            sim.WireAllBuildings();
            double ceiling = PlanetSimulation.LineCapacityPlainW * 2.0;   // the two plain lines into the lander tile
            sim.SetDistrictDemandForTests(a, da, ceiling);
            sim.SetDistrictDemandForTests(b, db, ceiling);
            double best = 0.0;
            for (int i = 0; i < 48; i++)
            {
                sim.Tick(1.0);
                best = Math.Max(best, sim.DistrictServedW + sim.GenerationW);
            }
            Assert.Greater(best, ceiling * 1.2, "the Districts use their own tiles' power, so the colony serves more than two plain lines could bring to the lander");
            Assert.Greater(sim.KardashevPowerW + 0.0, 0.0);
        }

        [Test]
        public void AGeneratorInsideTwoRadii_CountsOnce_ForTheNearerDistrict()
        {
            var sim = Wired();
            var (a, b) = OppositeNeighbours(sim);
            Assert.IsTrue(sim.PlaceWire(a, sim.BaseTileId, false));
            Assert.IsTrue(sim.PlaceWire(b, sim.BaseTileId, false));
            int g = Sphere.Neighbors[a].First(n => n != sim.BaseTileId && !Sphere.Neighbors[sim.BaseTileId].Contains(n) && Open(sim, n));
            Assert.IsTrue(sim.PlaceWire(g, a, false));
            int da = District(sim, a), db = District(sim, b);
            Assert.Greater(Panels(sim, g, 10), 0);
            sim.WireAllBuildings();
            sim.SetDistrictDemandForTests(a, da, 1e9);
            sim.SetDistrictDemandForTests(b, db, 1e9);
            RunToNoon(sim, () => sim.DistrictInfo(a, da).AvailableW > 0.0);
            Assert.IsTrue(sim.DistrictServing(g, out int servingTile, out _));
            Assert.AreEqual(a, servingTile, "g is one hop from a and three from b (through the lander)");
            Assert.Greater(sim.DistrictInfo(a, da).AvailableW, 0.0);
            Assert.AreEqual(0.0, sim.DistrictInfo(b, db).AvailableW, 1e-9, "the same panels are not offered twice");
        }

        [Test]
        public void ADistrictOffTheGrid_GetsNothing_AndCantBePlacedThere()
        {
            var sim = Wired();
            int a = Sphere.Neighbors[sim.BaseTileId].First(n => Open(sim, n));
            int far = Enumerable.Range(0, sim.TileCount).First(t => Open(sim, t) && t != sim.BaseTileId && !Sphere.Neighbors[sim.BaseTileId].Contains(t) && !Sphere.Neighbors[a].Contains(t));
            Assert.IsFalse(Enumerable.Range(0, sim.SlotCount(far)).Any(s => sim.PlaceDistrict(far, s)), "a District needs the grid");
            Assert.IsTrue(sim.PlacePowerLine(a, 0, sim.BaseTileId));
            int da = District(sim, a);
            Panels(sim, a, 10);
            sim.WireAllBuildings();
            RunToNoon(sim, () => sim.DistrictInfo(a, da).ServedW > 0.0);
            Assert.Greater(sim.DistrictInfo(a, da).ServedW, 0.0);
            Assert.IsTrue(sim.RemoveBuilding(a, 0), "take the line down");
            sim.Tick(1.0);
            Assert.IsFalse(sim.IsPowered(a));
            // its own panels make it an island grid, which still serves it (director 2026-12-09); take them down too
            for (int s = 0; s < sim.SlotCount(a); s++) if (s != da && sim.GetBuilding(a, s) != BuildingType.None) sim.RemoveBuilding(a, s);
            sim.Tick(1.0);
            Assert.AreEqual(0.0, sim.DistrictInfo(a, da).AvailableW, 1e-9);
            sim.Tick(PlanetSimulation.DistrictStoreHours + 1.0);
            Assert.AreEqual(0.0, sim.DistrictInfo(a, da).ServedW, 1e-9, "off the grid it gets nothing once its store is gone");
        }

        [Test]
        public void TheLocalStore_CarriesADistrictThroughTheNight()
        {
            var sim = Wired();
            int a = Sphere.Neighbors[sim.BaseTileId].First(n => Open(sim, n));
            Assert.IsTrue(sim.PlaceWire(a, sim.BaseTileId, false));
            int da = District(sim, a);
            Panels(sim, a, 40);
            sim.WireAllBuildings();
            sim.SetDistrictDemandForTests(a, da, 1e6);
            bool sawNightServed = false;
            for (int i = 0; i < 72; i++)
            {
                sim.Tick(1.0);
                var info = sim.DistrictInfo(a, da);
                if (info.AvailableW <= 0.0 && info.StoreWh > 0.0 && info.ServedW > 0.0) sawNightServed = true;
            }
            Assert.IsTrue(sawNightServed, "after a sunny day, the store serves the District in the dark");
        }

        [Test]
        public void TheLocalStore_FillsInAFewSunnyHours_SoTheNightDoesNotBrownItOut()
        {
            var sim = Wired();
            int a = Sphere.Neighbors[sim.BaseTileId].First(n => Open(sim, n));
            Assert.IsTrue(sim.PlaceWire(a, sim.BaseTileId, false));
            int da = District(sim, a);
            Panels(sim, a, 40);
            sim.WireAllBuildings();
            double demand = 2e5;
            sim.SetDistrictDemandForTests(a, da, demand);
            double fullest = 0.0;
            for (int i = 0; i < 48; i++)
            {
                sim.Tick(1.0);
                var info = sim.DistrictInfo(a, da);
                fullest = Math.Max(fullest, info.StoreWh / info.DemandW);
            }
            Assert.Greater(fullest, 0.95 * PlanetSimulation.DistrictStoreHours, "a day of sun fills the store, not just the hours of sun at 1x demand");
        }

        [Test]
        public void SaveAndLoad_KeepsDistrictsAndMetropolises()
        {
            var sim = Wired(PlanetSimulation.MetropolisMilestone);
            var (a, b) = OppositeNeighbours(sim);
            Assert.IsTrue(sim.PlaceWire(a, sim.BaseTileId, false));
            Assert.IsTrue(sim.PlaceWire(b, sim.BaseTileId, false));
            int da = District(sim, a), db = District(sim, b);
            sim.WireAllBuildings();
            sim.Tick(0.1);
            Assert.IsTrue(sim.UpgradeToMetropolis(b, db));
            sim.SetDistrictDemandForTests(a, da, 7e6);
            sim.Tick(0.1);
            var other = new PlanetSimulation(Sphere, Surface, Earthlike) { WiredGrid = true };
            Assert.IsTrue(other.RestoreState(sim.CaptureState()));
            Assert.AreEqual(BuildingType.District, other.GetBuilding(a, da));
            Assert.AreEqual(BuildingType.Metropolis, other.GetBuilding(b, db));
            Assert.AreEqual(sim.DistrictInfo(a, da).DemandW, other.DistrictInfo(a, da).DemandW, 1e-3);
            Assert.AreEqual(2, other.Districts().Count());
            Assert.AreEqual(PlanetSimulation.MetropolisRadius, other.DistrictInfo(b, db).Radius, "a loaded Metropolis keeps radius 8");
            Assert.AreEqual(other.TypeITargetW / 20.0, other.DistrictInfo(b, db).CapW, 1e-6 * other.TypeITargetW, "and cap = Type I target / 20");
            Assert.AreEqual(PlanetSimulation.DistrictRadius, other.DistrictInfo(a, da).Radius);
            Assert.AreEqual(other.TypeITargetW / 100.0, other.DistrictInfo(a, da).CapW, 1e-6 * other.TypeITargetW);
            other.Tick(1.0);
            Assert.IsFalse(double.IsNaN(other.KardashevPowerW));
        }

        [Test]
        public void WithNoDistricts_TheFlowIsUnchanged()
        {
            var sim = Wired();
            int a = Sphere.Neighbors[sim.BaseTileId].First(n => Open(sim, n));
            Assert.IsTrue(sim.PlaceWire(a, sim.BaseTileId, false));
            Panels(sim, a, 10);
            sim.WireAllBuildings();
            RunToNoon(sim, () => sim.GenerationW > 1e5);
            Assert.AreEqual(0.0, sim.DistrictServedW);
            Assert.IsFalse(sim.DistrictServing(a, out _, out _));
        }
    }
}
