using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>Fission reactors (EN-11): 40 kW, limited by the radiator where it is warm, on a core that runs out, saved and loaded.</summary>
    public class FissionTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static PlanetSolarParams Planet(double meanC, double pressure) => new PlanetSolarParams(SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, meanC, false, pressure);

        static PlanetSimulation Make(PlanetSolarParams p)
        {
            var sim = new PlanetSimulation(Sphere, Surface, p) { WiredGrid = false };
            sim.Debug.UnlockAll = true; sim.Debug.FreeBuilding = true;
            return sim;
        }

        static (int Tile, int Slot) Put(PlanetSimulation sim)
        {
            for (int t = 0; t < sim.TileCount; t++)
                for (int s = 0; s < sim.SlotCount(t); s++)
                    if (t != sim.BaseTileId && sim.PlaceFissionReactor(t, s)) return (t, s);
            Assert.Fail("no place for a reactor");
            return default;
        }

        [Test]
        public void TheRadiator_LimitsTheReactorWhereItIsWarm()
        {
            Assert.AreEqual(120_000.0, Reactor.WasteHeatW, 1e-6);
            Assert.AreEqual(Reactor.RatedW, Reactor.ElectricW(-59.0), 1e-6, "cold: full output");
            Assert.Less(Reactor.ElectricW(15.0), 0.9 * Reactor.RatedW);
            Assert.Less(Reactor.ElectricW(60.0), Reactor.ElectricW(15.0));
            var cold = Make(Planet(-59.0, 0.006)); var hot = Make(Planet(45.0, 1.0));
            var c = Put(cold); var h = Put(hot);
            cold.Tick(1.0); hot.Tick(1.0);
            Assert.Greater(cold.FissionPowerW(), hot.FissionPowerW());
            StringAssert.Contains("full output", cold.FissionReactorStatus(c.Tile, c.Slot));
            StringAssert.Contains("derated", hot.FissionReactorStatus(h.Tile, h.Slot));
        }

        [Test]
        public void TheCoreRunsOut_AndSaysSo_AndASaveKeepsWhatIsLeft()
        {
            var sim = Make(Planet(-59.0, 0.006));
            var at = Put(sim);
            for (int d = 0; d < 100; d++) sim.Tick(24.0);
            double left = sim.ReactorCoreYearsLeft(at.Tile, at.Slot);
            Assert.AreEqual(10.0 - 2400.0 / 8766.0, left, 0.01);
            SimulationState state = sim.CaptureState();
            var again = Make(Planet(-59.0, 0.006));
            Assert.IsTrue(again.RestoreState(state));
            Assert.AreEqual(BuildingType.FissionReactor, again.GetBuilding(at.Tile, at.Slot));
            Assert.AreEqual(left, again.ReactorCoreYearsLeft(at.Tile, at.Slot), 1e-9);
            var record = state.Buildings.Single(b => b.Type == BuildingType.FissionReactor);
            record.ReactorUsedHours = PlanetSimulation.CoreLifeHours - 12.0;
            var old = Make(Planet(-59.0, 0.006));
            Assert.IsTrue(old.RestoreState(state));
            for (int h = 0; h < 48; h++) old.Tick(1.0);
            Assert.AreEqual(0.0, old.FissionPowerW(), 1e-9);
            StringAssert.Contains("used up", old.FissionReactorStatus(at.Tile, at.Slot));
        }

        [Test]
        public void TheReactorNeedsTheLicence_WhichWaitsForMilestoneTwo()
        {
            var sim = Make(Planet(-59.0, 0.006));
            sim.Debug.UnlockAll = false;
            StringAssert.Contains("licence", sim.KnowledgeBlocker(BuildingType.FissionReactor));
            Assert.IsNotNull(sim.ExperimentBlocker(ExperimentKind.ReactorLicence));
        }
    }
}
