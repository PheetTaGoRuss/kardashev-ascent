using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>
    /// The zero-gram haul loop (Viridia new game from the record, landing 1805, 2026-12-08): a site's depot held its iron but no rock; the iron rusted a few grams at a
    /// time and each loss sent a 5 g haul from the base, every six hours for a year (490 orders, ~28,000 robot-hours). The rules: a haul under a gram never holds a robot;
    /// a shortfall within the dust tolerance counts as there and is not hauled.
    /// </summary>
    public class ZeroGramHaulTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        static PlanetSimulation Make(out int near)
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, WeatherEnabled = false, ChemistryEnabled = false, ConstructionTimeEnabled = false };
            TestColony.AddCharger(sim);
            foreach (Material m in Materials.All) sim.Materials.Add(m, 20000.0);
            int home = sim.BaseTileId;
            near = Sphere.Neighbors[home].First(t => !sim.GetTile(t).IsWater && sim.IsOpenGround(t));
            return sim;
        }

        /// <summary>No rock anywhere, nor slag (which stands in for it).</summary>
        static void NoRock(PlanetSimulation sim)
        {
            sim.Materials.Set(Material.Rock, 0.0);
            sim.Materials.Set(Material.Slag, 0.0);
        }

        /// <summary>A panel site next to the base with all it owes in its depot but rock (none of it), and iron <paramref name="ironShortKg"/> short.</summary>
        static MaterialBill PanelWaitingForRock(PlanetSimulation sim, int near, double ironShortKg, bool withRock)
        {
            Assert.IsTrue(sim.PlacePanel(near, 0, 0.3, Math.PI));
            MaterialBill bill = sim.Build.RemainingAt(near, 0);
            Assert.Greater(bill[Material.Rock], PlanetSimulation.MinHaulLoadKg, "the panel owes a real load of rock");
            foreach (var (m, kg) in bill.Items())
                if (m != Material.Rock || withRock)
                    sim.SetDepotKgForTests(near, m, m == Material.Iron ? kg - ironShortKg : kg);
            return bill;
        }

        [Test]
        public void AHaulOfUnderAGram_NeverHoldsARobot()
        {
            var sim = Make(out int near);
            int id = sim.AddHaulOrderForTests(sim.BaseTileId, near, Material.Iron, 0.0005);
            sim.Tick(1.0);
            Assert.IsFalse(sim.HaulOrders().Any(o => o.Id == id), "the order of half a gram left the book");
            Assert.IsFalse(sim.Holdings().Any(h => h.Kind == KardashevAscent.Simulation.Logistics.PlaceKind.Cargo && h.Kg > 0.0), "no robot carries anything");
        }

        [Test]
        public void APickupOfUnderAGram_GoesBack_AndTheRobotIsFree()
        {
            var sim = Make(out int near);
            sim.SetDepotKgForTests(near, Material.Copper, 0.0005);   // the source holds half a gram
            int id = sim.AddHaulOrderForTests(near, sim.BaseTileId, Material.Copper, 100.0);
            double baseCopper = sim.KgAt(sim.BaseTileId, Material.Copper);
            for (int h = 0; h < 96 && sim.HaulOrders().Any(o => o.Id == id); h++) sim.Tick(1.0);
            Assert.IsFalse(sim.HaulOrders().Any(o => o.Id == id), "the order ended at the pickup");
            Assert.AreEqual(0.0005, sim.KgAt(near, Material.Copper), 1e-12, "the half gram is back at its depot");
            Assert.AreEqual(baseCopper, sim.KgAt(sim.BaseTileId, Material.Copper), 1e-9, "nothing was driven home");
            Assert.IsFalse(sim.Holdings().Any(h => h.Kind == KardashevAscent.Simulation.Logistics.PlaceKind.Cargo && h.Kg > 0.0), "no robot keeps the dust");
        }

        [Test]
        public void ASiteShortByRustedGrams_WithinTheTolerance_IsNotSentAHaul_AndFinishes()
        {
            var sim = Make(out int near);
            double tol = Construction.DustTolerance(0.0);
            MaterialBill bill = PanelWaitingForRock(sim, near, 0.0, withRock: true);
            double shortKg = Construction.DustTolerance(bill[Material.Iron]) / 2.0;
            Assert.Greater(shortKg, tol, "grams, more than the one-gram dust");
            sim.SetDepotKgForTests(near, Material.Iron, bill[Material.Iron] - shortKg);
            for (int h = 0; h < 200 && sim.IsUnderConstruction(near, 0); h++)
            {
                sim.Tick(1.0);
                Assert.IsFalse(sim.HaulOrders().Any(o => o.To == near), $"hour {h}: no haul for rusted grams");
            }
            Assert.IsFalse(sim.IsUnderConstruction(near, 0), "the panel is built with what is there");
        }


        [Test]
        public void ASiteWaitingForRock_IsNotSentTheGramsOfIronThatRustedAway()
        {
            // the trace: the depot holds the site's iron but no rock comes; a few grams of the iron rust away
            var sim = Make(out int near);
            NoRock(sim);
            foreach (Robot r in sim.Workforce.Robots) sim.Workforce.SetRobotPriorityOverride(r.Id, TaskKind.Mine, TaskPriority.Disabled);
            MaterialBill bill = PanelWaitingForRock(sim, near, 0.005, withRock: false);
            Assert.Greater(Construction.DustTolerance(bill[Material.Iron]), 0.005, "five grams are within the tolerance of the panel's iron");
            for (int h = 0; h < 72; h++)
            {
                sim.Tick(1.0);
                Assert.IsFalse(sim.HaulOrders().Any(o => o.To == near && o.Material == Material.Iron), $"hour {h}: no haul for rusted grams of iron");
            }
        }
    }
}
