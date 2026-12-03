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
    /// <summary>The last few grams a site owes are ordered, hauled and fitted: no handling floor holds a final remainder back.</summary>
    public class FinalRemainderTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        /// <summary>Mars, 2026-12-03: batteries owed under a gram of lithium (never ordered) but a few grams of iron and rock, so no payment could be made and they waited for years.</summary>
        [Test]
        public void ASiteOwingUnderAGramOfOneMaterial_AndMoreOfOthers_IsStillSuppliedAndFinishes()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, WeatherEnabled = false, ConstructionTimeEnabled = false };
            KardashevAscent.Simulation.Tests.TestColony.AddCharger(sim);
            foreach (Material m in Materials.All) sim.Materials.Add(m, 20000.0);
            foreach (Robot r in sim.Workforce.Robots) sim.Workforce.Pause(r.GroupId);
            int near = sim.Sphere.Neighbors[sim.BaseTileId].First(t => !sim.GetTile(t).IsWater && sim.IsOpenGround(t));
            Assert.IsTrue(sim.PlaceBattery(near, 0));
            MaterialBill bill = sim.Build.RemainingAt(near, 0);
            double eps = 0.0005 / bill[Material.Lithium];   // leaves half a gram of lithium, and more than a gram of what the bill has more of
            var given = new MaterialStock();
            foreach (var (m, kg) in bill.Items()) given.Add(m, kg * (1.0 - eps));
            sim.Build.Pay(_ => given, key => key.Tile == near);
            MaterialBill owed = sim.Build.RemainingAt(near, 0);
            Assert.AreEqual(0.0005, owed[Material.Lithium], 1e-7);
            Assert.IsTrue(owed.Items().Any(i => i.Kg > 2e-3), "something else is owed by more than a gram");
            foreach (Robot r in sim.Workforce.Robots) sim.Workforce.Resume(r.GroupId);
            for (int h = 0; h < 600 && sim.IsUnderConstruction(near, 0); h++) sim.Tick(1.0);
            Assert.IsFalse(sim.IsUnderConstruction(near, 0), "left: " + (sim.IsUnderConstruction(near, 0) ? string.Join(", ", sim.Build.RemainingAt(near, 0).Items().Select(i => $"{i.Material} {i.Kg:R} (tile {sim.KgAt(near, i.Material):R})")) : ""));
        }

        [Test]
        public void ASiteOwingTwentyGramsOfIron_IsHauledItFromAnotherTile_AndFinishes()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, WeatherEnabled = false, ConstructionTimeEnabled = false };
            KardashevAscent.Simulation.Tests.TestColony.AddCharger(sim);
            foreach (Material m in Materials.All) sim.Materials.Add(m, 20000.0);
            foreach (Robot r in sim.Workforce.Robots) sim.Workforce.Pause(r.GroupId);
            int near = sim.Sphere.Neighbors[sim.BaseTileId].First(t => !sim.GetTile(t).IsWater && sim.IsOpenGround(t));
            Assert.IsTrue(sim.PlaceBattery(near, 0));
            Assert.IsTrue(sim.IsUnderConstruction(near, 0));
            // the site has everything but twenty grams of iron
            var given = new MaterialStock();
            foreach (var (m, kg) in sim.Build.RemainingAt(near, 0).Items()) given.Add(m, m == Material.Iron ? kg - 0.02 : kg);
            sim.Build.Pay(_ => given, key => key.Tile == near);
            Assert.IsTrue(sim.IsUnderConstruction(near, 0));
            Assert.AreEqual(0.02, sim.Build.RemainingAt(near, 0)[Material.Iron], 1e-6);
            foreach (Robot r in sim.Workforce.Robots) sim.Workforce.Resume(r.GroupId);
            for (int h = 0; h < 600 && sim.IsUnderConstruction(near, 0); h++) sim.Tick(1.0);
            TestContext.WriteLine("remaining " + string.Join(", ", sim.IsUnderConstruction(near, 0) ? sim.Build.RemainingAt(near, 0).Items().Select(i => $"{i.Material} {i.Kg:0.000}") : new[] { "nothing" })
                + " | hauls " + string.Join("; ", sim.HaulOrders().Where(o => o.To == near).Select(o => $"{o.Material} {o.Kg:0.000} {sim.HaulBlockedReason(o.Id)}"))
                + " | tile " + sim.KgAt(near, Material.Iron).ToString("0.000"));
            Assert.IsFalse(sim.IsUnderConstruction(near, 0), "the last twenty grams arrived and the site finished");
        }
    }
}
