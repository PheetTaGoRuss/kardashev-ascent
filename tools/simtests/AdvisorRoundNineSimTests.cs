using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Advisor
{
    /// <summary>The two sim facts the round-9 NEXT STEP advice rests on: its wire action powers a tile, and mining salt on the record Mars base tile stocks salt.</summary>
    public class AdvisorRoundNineSimTests
    {
        /// <summary>A new landing on the Mars record of Data/Planets/mars.asset, on its own map at the game's tile frequency (Main.unity), nothing built yet.</summary>
        static PlanetSimulation NewMars(bool surveyAll = true)
        {
            var r = new PlanetRecord { id = "mars", displayName = "Mars" };
            r.solar.luminosityW = 3.828e26; r.solar.semiMajorAxisM = 227956038589.6944; r.solar.eccentricity = 0.0935;
            r.solar.yearLengthHours = 16487.52; r.solar.dayLengthHours = 24.6597; r.solar.obliquityDeg = 25.19;
            r.solar.perihelionLongitudeDeg = 250.87; r.solar.opticalDepth = 0.5; r.solar.surfacePressureEarth = 0.00628;
            r.solar.diffuseK = 0.3; r.solar.airTemperatureC = -59.0;
            r.star.teffK = 5772.0; r.star.count = 1;
            r.planet.radiusM = 3393149.2; r.planet.massKg = 6.390254e23; r.planet.surfaceGravityMs2 = 3.7044004790761145; r.planet.bondAlbedo = 0.25;
            r.flags.clouds = "none"; r.flags.surface = "rocky";
            r.look.terrainSeed = 1964534311; r.look.water = "none"; r.look.oceanFraction = 0.33;
            r.chemistry.ironMassFraction = 0.32; r.chemistry.ancientWater = true;
            var sphere = HexSphere.Create(24);
            var sim = new PlanetSimulation(sphere, PlanetSurface.Generate(sphere, r.ToSurfaceSettings()), r) { WiredGrid = true, LogisticsEnabled = true };
            sim.InstallStarterRulebook();
            if (surveyAll) sim.DebugSurveyAll();
            return sim;
        }

        static void Run(PlanetSimulation sim, int days, Func<bool> done)
        {
            for (int h = 0; h < days * 24 && !done(); h += 3) sim.Tick(3.0);
        }

        [Test]
        public void TheWireAction_FromAPoweredNeighbour_RaisesThePoweredTileCount_OnAFreshMars()
        {
            var sim = NewMars();
            int home = sim.BaseTileId, before = sim.PoweredTileCount;
            int target = sim.Sphere.Neighbors[home].OrderBy(n => n).First(n => !sim.IsPowered(n) && sim.IsOpenGround(n));
            double copper = sim.Materials[Material.Copper];
            Assert.IsTrue(sim.PlaceWire(home, target, false), sim.WireProblem);
            Assert.AreEqual(before, sim.PoweredTileCount, "a wire is a building site first: no power until it is finished");
            Assert.IsFalse(sim.PlaceWire(home, target, false), "pressing again while it is a site is refused");
            StringAssert.Contains("already wired", sim.WireProblem);
            Run(sim, 60, () => sim.PoweredTileCount > before);
            TestContext.WriteLine($"copper at the order {copper:0} kg, bill {BuildCosts.CableCopperKg:0} kg, powered {before} -> {sim.PoweredTileCount} on day {sim.TimeHours / 24.0:0.0}");
            Assert.Greater(sim.PoweredTileCount, before);
            Assert.IsTrue(sim.IsPowered(target));
        }

        [Test]
        public void WithNoCopperLeft_TheRecoveryPlanCancelsAPaidSite()
        {
            var sim = NewMars();
            int home = sim.BaseTileId;
            int slot = Enumerable.Range(0, sim.SlotCount(home)).First(s => sim.GetBuilding(home, s) == BuildingType.None && sim.CanPlace(BuildingType.ChargingStation, home, s));
            Assert.IsTrue(sim.PlaceChargingStation(home, slot));
            Run(sim, 2, () => sim.ConstructionRemainingAt(home, slot)[Material.Copper] < sim.BuildBill(BuildingType.ChargingStation)[Material.Copper] - 1e-6);
            Assert.IsTrue(sim.IsUnderConstruction(home, slot), "still a site");
            sim.Materials.Set(Material.Copper, 0.0);
            sim.Materials.Set(Material.Aluminium, 0.0);
            var plan = KardashevAscent.Presentation.UI.DeadEndPlan.For(sim);
            Assert.IsNotNull(plan, "a copper-less colony with a paid site has a way back");
            Assert.IsTrue(plan.Cancel);
            Assert.AreEqual(slot, plan.Slot);
            Assert.IsTrue(sim.OrderSalvage(plan.Tile, plan.Slot));
            Assert.Greater(sim.Materials[Material.Copper] + sim.Materials[Material.Aluminium], 0.0);
        }

        [Test]
        public void SalvagingAFinishedPanel_AndCancellingASite_PutCopperBackInStock_OnAFreshMars()
        {
            var sim = NewMars();
            int home = sim.BaseTileId;
            int slot = Enumerable.Range(0, sim.SlotCount(home)).First(s => sim.GetBuilding(home, s) == BuildingType.None && sim.CanPlace(BuildingType.SolarPanel, home, s));
            double lat = sim.GetTile(home).Latitude;
            Assert.IsTrue(sim.PlacePanel(home, slot, Math.Abs(lat), lat >= 0.0 ? Math.PI : 0.0));
            Run(sim, 60, () => !sim.IsUnderConstruction(home, slot));
            Assert.IsFalse(sim.IsUnderConstruction(home, slot));
            double copper = sim.Materials[Material.Copper];
            Assert.IsTrue(sim.OrderSalvage(home, slot));
            Run(sim, 60, () => sim.GetBuilding(home, slot) == BuildingType.None);
            double back = sim.Materials[Material.Copper] - copper;
            TestContext.WriteLine($"salvaged panel returned {back:0.##} kg copper (stock {copper:0.#} -> {sim.Materials[Material.Copper]:0.#}), day {sim.TimeHours / 24.0:0.0}");
            Assert.AreEqual(BuildingType.None, sim.GetBuilding(home, slot));
            Assert.Greater(back, 0.0);

            double before = sim.Materials[Material.Copper];
            Assert.IsTrue(sim.PlacePanel(home, slot, Math.Abs(lat), lat >= 0.0 ? Math.PI : 0.0));
            sim.Tick(3.0);
            double paid = before - sim.Materials[Material.Copper];
            Assert.IsTrue(sim.OrderSalvage(home, slot), "a site is cancelled at once");
            TestContext.WriteLine($"cancelled site: paid {paid:0.##} kg, stock after {sim.Materials[Material.Copper]:0.##} (before placing {before:0.##})");
            Assert.AreEqual(before, sim.Materials[Material.Copper], 1e-6);
        }

        [Test]
        public void SurveyingTheRecordMarsBaseTile_RevealsItsSalt()
        {
            var sim = NewMars(surveyAll: false);
            int home = sim.BaseTileId;
            Assert.Greater(sim.Deposits.GradeOf(home, Material.Salt), 0.0);
            if (!sim.Deposits.IsKnown(home, Material.Salt))
            {
                Assert.IsTrue(sim.OrderSurvey(home) || sim.IsSurveyOrdered(home) || sim.SurveyPuzzles.Any(p => p.Tile == home), "the base tile can be surveyed");
                Run(sim, 60, () => sim.Deposits.IsKnown(home, Material.Salt) || sim.SurveyPuzzles.Any(p => p.Tile == home));
            }
            TestContext.WriteLine($"base {home}: known {sim.Deposits.IsKnown(home, Material.Salt)}, cores waiting {sim.SurveyPuzzles.Any(p => p.Tile == home)}, day {sim.TimeHours / 24.0:0.0}");
            Assert.IsTrue(sim.Deposits.IsKnown(home, Material.Salt) || sim.SurveyPuzzles.Any(p => p.Tile == home));
        }

        [Test]
        public void MiningSalt_OnTheRecordMarsBaseTile_PutsSaltInStock()
        {
            var sim = NewMars();
            int home = sim.BaseTileId;
            TestContext.WriteLine($"base {home}: salt grade {sim.Deposits.GradeOf(home, Material.Salt):0.###}, blocker {sim.MiningBlocker(home, Material.Salt) ?? "none"}");
            Assert.Greater(sim.Deposits.GradeOf(home, Material.Salt), 0.0);
            Assert.IsNull(sim.MiningBlocker(home, Material.Salt));
            double before = sim.Materials[Material.Salt];
            Assert.IsTrue(sim.OrderMining(home, Material.Salt));
            Run(sim, 30, () => sim.Materials[Material.Salt] > before + 1.0);
            TestContext.WriteLine($"salt {before:0} -> {sim.Materials[Material.Salt]:0} kg on day {sim.TimeHours / 24.0:0.0}");
            Assert.Greater(sim.Materials[Material.Salt], before);
        }
    }
}
