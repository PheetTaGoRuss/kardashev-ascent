using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Solar;
using KardashevAscent.Simulation.Stellar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>Orbital solar power (M9, docs/design/late-milestones.md §3): launched aluminium becomes collectors that beam to a rectenna, day and night.</summary>
    public class OrbitalPowerTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        static bool Open(PlanetSimulation sim, int t) => !sim.GetTile(t).IsWater && sim.IsOpenGround(t);

        /// <summary>A wired colony at milestone 9 with a finished Mass Driver and a finished rectenna on two land neighbours of the lander.</summary>
        static (PlanetSimulation Sim, (int Tile, int Slot) Driver, (int Tile, int Slot) Rectenna) Colony()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { WiredGrid = true };
            sim.Debug.FreeBuilding = true;
            sim.SetMilestonesForTests(9);
            var land = Sphere.Neighbors[sim.BaseTileId].Where(n => Open(sim, n)).Take(2).ToArray();
            Assert.AreEqual(2, land.Length, "two land neighbours");
            foreach (int t in land) Assert.IsTrue(sim.PlaceWire(t, sim.BaseTileId, false));
            int ds = Enumerable.Range(0, sim.SlotCount(land[0])).First(s => sim.PlaceMassDriver(land[0], s));
            int rs = Enumerable.Range(0, sim.SlotCount(land[1])).First(s => sim.PlaceRectenna(land[1], s));
            sim.WireAllBuildings();
            return (sim, (land[0], ds), (land[1], rs));
        }

        /// <summary>Put launched aluminium in orbit directly (the Mass Driver tests check the launching).</summary>
        static void Launch(PlanetSimulation sim, (int Tile, int Slot) driver, double kg) => sim.SetLaunchedForTests(Material.Aluminium, kg);

        [Test]
        public void ItOpensAtMilestone9()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { WiredGrid = true };
            sim.SetMilestonesForTests(8);
            StringAssert.Contains("milestone 9", sim.KnowledgeBlocker(BuildingType.Rectenna));
            sim.SetMilestonesForTests(9);
            Assert.IsNull(sim.KnowledgeBlocker(BuildingType.Rectenna));
        }

        [Test]
        public void CollectorsComeOnlyFromLaunchedAluminium_OneKgAM2()
        {
            var (sim, d, r) = Colony();
            Assert.AreEqual(0.0, sim.AssignCollectors(r.Tile, r.Slot, 1e6), "nothing launched yet");
            Launch(sim, d, 2e5);
            double launched = sim.LaunchedKg(Material.Aluminium);
            Assert.AreEqual(2e5, launched, 1e-6);
            double added = sim.AssignCollectors(r.Tile, r.Slot, 1e9);
            Assert.AreEqual(launched / StellarStage.ArealDensityKgPerM2, added, 1e-6 * launched, "as far as the aluminium goes");
            Assert.AreEqual(0.0, sim.FreeLaunchedAluminiumKg, 1e-6);
            Assert.AreEqual(0.0, sim.LaunchedMass().AluminiumKg, 1e-6, "used collectors do not go on to the stellar stage");
        }

        [Test]
        public void OutputIsAreaTimesFluxTimesTheTwoEfficiencies_DayAndNight()
        {
            var (sim, d, r) = Colony();
            Launch(sim, d, 2e5);
            double area = sim.AssignCollectors(r.Tile, r.Slot, 1e5);
            Assert.AreEqual(1e5, area, 1e-6);
            double flux = SolarConstants.SolarLuminosity / (4.0 * Math.PI * SolarConstants.AstronomicalUnit * SolarConstants.AstronomicalUnit);
            Assert.AreEqual(flux, sim.OrbitalFluxWm2, 1e-9 * flux);
            Assert.AreEqual(area * flux * StellarStage.Efficiency * PlanetSimulation.BeamLinkEfficiency, sim.RectennaInfo(r.Tile, r.Slot).OutputW, 1e-6);
            double least = double.MaxValue, most = 0.0;
            for (int i = 0; i < 48; i++)
            {
                sim.Tick(1.0);
                double w = sim.RectennaInfo(r.Tile, r.Slot).OutputW;
                least = Math.Min(least, w); most = Math.Max(most, w);
            }
            Assert.AreEqual(most, least, 1e-9 * most, "the same at night as at noon");
            Assert.Greater(sim.OrbitalPowerW(), 0.0, "it reaches the grid");
        }

        [Test]
        public void TheRectennaCaps_At230WAm2OfItsGround()
        {
            var (sim, d, r) = Colony();
            Launch(sim, d, 2e5);
            double cap = sim.RectennaInfo(r.Tile, r.Slot).CapW;
            Assert.Greater(cap, 0.0);
            sim.SetLaunchedForTests(Material.Aluminium, cap / sim.CollectorWPerM2 * 3.0 * StellarStage.ArealDensityKgPerM2);
            sim.AssignCollectors(r.Tile, r.Slot, double.MaxValue);
            Assert.AreEqual(cap, sim.RectennaInfo(r.Tile, r.Slot).OutputW, 1e-9 * cap);
        }

        [Test]
        public void SaveAndLoad_KeepsTheRectennaAndItsCollectors()
        {
            var (sim, d, r) = Colony();
            Launch(sim, d, 2e5);
            sim.AssignCollectors(r.Tile, r.Slot, 5e4);
            var other = new PlanetSimulation(Sphere, Surface, Earthlike) { WiredGrid = true };
            Assert.IsTrue(other.RestoreState(sim.CaptureState()));
            Assert.AreEqual(BuildingType.Rectenna, other.GetBuilding(r.Tile, r.Slot));
            Assert.AreEqual(5e4, other.RectennaInfo(r.Tile, r.Slot).CollectorM2, 1e-6);
            Assert.AreEqual(sim.FreeLaunchedAluminiumKg, other.FreeLaunchedAluminiumKg, 1e-6);
        }
    }
}
