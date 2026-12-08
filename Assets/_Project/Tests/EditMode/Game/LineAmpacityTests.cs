using KardashevAscent.Simulation.Electrical;
using KardashevAscent.Simulation.Game;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>Thermal ampacity in a link's own air (the Mars strand, 2026-12-09): the flow never asks a line for more current than keeps it at 90 C.</summary>
    public class LineAmpacityTests
    {
        static (PlanetSimulation Sim, int A, int B) Link(string world)
        {
            var (sim, sphere) = BalanceBot.NewGameWorld(world, -1);
            int a = sim.BaseTileId;
            return (sim, a, sphere.Neighbors[a][0]);
        }

        [Test]
        public void EarthAir_KeepsBothLinesAtTheirNameplate()
        {
            var (sim, a, b) = Link("Viridia new game");
            Assert.AreEqual(1.0, sim.LineAmpacityShare(a, b, LineKind.Plain), 1e-12, "a 33 kV line makes about 16 W/m at 600 A: far under the limit");
            Assert.Greater(sim.LineAmpacityShare(a, b, LineKind.High), 0.9, "the four-conductor bundle is sized for 3 000 A in warm Earth air");
        }

        [Test]
        public void MarsAir_CutsTheHighVoltageLine_LeavesThePlainLine()
        {
            var (sim, a, b) = Link("Mars new game");
            Assert.AreEqual(1.0, sim.LineAmpacityShare(a, b, LineKind.Plain), 1e-12, "even by radiation alone the plain line stays cool at 600 A");
            double high = sim.LineAmpacityShare(a, b, LineKind.High);
            Assert.That(high, Is.InRange(0.4, 0.75), "thin air carries away little heat: about 32 W/m at 90 C against the bundle's 99 W/m at 3 000 A");
        }

        [Test]
        public void TheBundleAtItsNameplate_SettlesUnderTheLimitInReferenceAir()
        {
            var bundle = CableSpec.FromSquareMillimetres("4 x 500 mm2", ConductorMaterial.Copper, 2000.0, 1, PlanetSimulation.HighLineRatingA);
            double heat = CableThermal.HeatPerM(bundle, bundle.RatingA, CableThermal.MaxConductorC);
            Assert.LessOrEqual(CableThermal.SteadyCelsius(PlanetSimulation.CableReferenceAmbientC, heat), CableThermal.MaxConductorC);
        }
    }
}
