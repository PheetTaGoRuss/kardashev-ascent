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
    /// <summary>The Mass Driver (M8, docs/design/late-milestones.md): spare power throws material to escape, and the stellar stage starts with it.</summary>
    public class MassDriverTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        static PlanetSimulation Wired(int milestones = 8)
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { WiredGrid = true };
            sim.Debug.FreeBuilding = true;
            sim.SetMilestonesForTests(milestones);
            return sim;
        }

        static bool Open(PlanetSimulation sim, int t) => !sim.GetTile(t).IsWater && sim.IsOpenGround(t);

        /// <summary>A wired land neighbour of the lander with a finished Mass Driver on it.</summary>
        static (int Tile, int Slot) Driver(PlanetSimulation sim)
        {
            int a = Sphere.Neighbors[sim.BaseTileId].First(n => Open(sim, n));
            Assert.IsTrue(sim.PlaceWire(a, sim.BaseTileId, false));
            for (int s = 0; s < sim.SlotCount(a); s++)
                if (sim.PlaceMassDriver(a, s)) { sim.WireAllBuildings(); return (a, s); }
            Assert.Fail("no room for a Mass Driver");
            return (-1, -1);
        }

        static void Panels(PlanetSimulation sim, int tile)
        {
            using (sim.BatchPlacement())
                for (int s = 0; s < sim.SlotCount(tile); s++) sim.PlacePanel(tile, s, 0.35, Math.PI);
            sim.WireAllBuildings();
        }

        [Test]
        public void EnergyPerKg_IsHalfVEscapeSquared_OverTheLaunchEfficiency_PlusTheTransfer()
        {
            var sim = Wired();
            double v = sim.EscapeVelocityMs;
            Assert.That(v, Is.InRange(10_000.0, 12_500.0), "an Earth-like planet's escape velocity is about 11.2 km/s");
            Assert.AreEqual(0.5 * v * v / StellarStage.LaunchEfficiency * (1.0 + StellarStage.TransferExtra), sim.MassDriverEnergyPerKgJ, 1e-6 * sim.MassDriverEnergyPerKgJ);
        }

        [Test]
        public void ItOpensAtMilestone8()
        {
            var sim = Wired(7);
            StringAssert.Contains("milestone 8", sim.KnowledgeBlocker(BuildingType.MassDriver));
            int a = Sphere.Neighbors[sim.BaseTileId].First(n => Open(sim, n));
            Assert.IsTrue(sim.PlaceWire(a, sim.BaseTileId, false));
            Assert.IsFalse(Enumerable.Range(0, sim.SlotCount(a)).Any(s => sim.PlaceMassDriver(a, s)));
            sim.SetMilestonesForTests(8);
            Assert.IsNull(sim.KnowledgeBlocker(BuildingType.MassDriver));
            Assert.IsTrue(Enumerable.Range(0, sim.SlotCount(a)).Any(s => sim.PlaceMassDriver(a, s)));
        }

        [Test]
        public void OnSparePower_ItLaunchesWhatIsInStock_AndTheEnergyAddsUp()
        {
            var sim = Wired();
            var d = Driver(sim);
            Panels(sim, Sphere.Neighbors[sim.BaseTileId].First(n => n != d.Tile && Open(sim, n) && sim.PlaceWire(n, sim.BaseTileId, false)));
            Panels(sim, d.Tile);
            sim.PutMaterials(d.Tile, Material.Aluminium, 1e9);
            double before = sim.KgAt(d.Tile, Material.Aluminium);
            double usedWh = 0.0, maxUsed = 0.0;
            for (int i = 0; i < 192; i++)
            {
                sim.Tick(0.25);   // one step each, so the last step's power is the whole tick's
                usedWh += sim.MassDriverUsedW * 0.25;
                maxUsed = Math.Max(maxUsed, sim.MassDriverUsedW);
                Assert.LessOrEqual(sim.MassDriverUsedW, PlanetSimulation.MassDriverRatingW * (1 + 1e-9));
            }
            Assert.Greater(maxUsed, 0.0, "the colony's demand starts small, so a sunny day has spare power");
            double launched = sim.LaunchedKg(Material.Aluminium);
            Assert.Greater(launched, 0.0);
            Assert.AreEqual(before - launched, sim.KgAt(d.Tile, Material.Aluminium), 1e-6 * before, "the stock goes down by what was launched");
            Assert.AreEqual(usedWh * 3600.0, launched * sim.MassDriverEnergyPerKgJ, 1e-6 * usedWh * 3600.0, "energy used = mass × energy per kg");
            Assert.AreEqual(launched, sim.LaunchedMass().AluminiumKg, 1e-9);
        }

        [Test]
        public void TheLastLoad_TakesLiveGenerationBeforeTheBatteryCharges_AndNeverTheBattery()
        {
            var grid = new KardashevAscent.Simulation.Energy.PowerGrid(new KardashevAscent.Simulation.Energy.Battery(1e9, startFraction: 0.5), 50.0);
            var s = grid.Step(100.0, 1.0, 0.0, lastLoadW: 30.0);
            Assert.AreEqual(30.0, s.LastServedW, 1e-9, "spare generation: the driver gets its request");
            Assert.AreEqual(20.0, s.ChargeW, 1e-9, "before the battery charges");
            Assert.AreEqual(0.0, s.CurtailedW, 1e-9);
            s = grid.Step(60.0, 1.0, 0.0, lastLoadW: 30.0);
            Assert.AreEqual(10.0, s.LastServedW, 1e-9, "only what the colony leaves");
            Assert.AreEqual(0.0, s.DischargeW, 1e-9);
            s = grid.Step(40.0, 1.0, 0.0, lastLoadW: 30.0);
            Assert.AreEqual(0.0, s.LastServedW, "short of the colony's own load: nothing");
            Assert.AreEqual(10.0, s.DischargeW, 1e-9, "the battery covers the colony only");
            Assert.AreEqual(50.0, s.ServedW, 1e-9);
        }

        [Test]
        public void ItTakesWhatTheColonyLeaves_BeforeTheBatteryAndCurtailment_AndNeverInABrownout()
        {
            var sim = Wired();
            var d = Driver(sim);
            Panels(sim, d.Tile);
            sim.PutMaterials(d.Tile, Material.Aluminium, 1e9);
            double max = 0.0;
            for (int i = 0; i < 48; i++)
            {
                sim.Tick(1.0);
                max = Math.Max(max, sim.MassDriverUsedW);
                if (sim.MassDriverUsedW > 0.0) Assert.IsFalse(sim.IsBrownout, "a driver never runs while the colony is short");
                if (sim.MassDriverUsedW < PlanetSimulation.MassDriverRatingW * (1 - 1e-9))
                {   // below its rating it took everything the colony left: nothing curtailed, nothing into the battery
                    Assert.AreEqual(0.0, sim.CurtailedW, 1e-6 * sim.GenerationW + 1e-6, $"hour {i}");
                    Assert.LessOrEqual(sim.BatteryPowerW, 1e-6 * sim.GenerationW + 1e-6, $"hour {i}");
                }
            }
            Assert.Greater(max, 0.0);
        }

        [Test]
        public void ItTakesFromTheGeneratorsInItsRadius_BeforeTheyFlowToTheLander()
        {
            var sim = Wired();
            var d = Driver(sim);
            Panels(sim, d.Tile);   // its own tile: hop 0, no loss
            sim.PutMaterials(d.Tile, Material.Aluminium, 1e12);
            double bestLocal = 0.0, usedThen = 0.0, kThen = 0.0;
            for (int i = 0; i < 48; i++)
            {
                sim.Tick(0.5);
                double local = sim.MassDriverLocalWForTests(d.Tile, d.Slot);
                if (local > bestLocal) { bestLocal = local; usedThen = sim.MassDriverUsedW; kThen = sim.KardashevPowerW; }
            }
            Assert.Greater(bestLocal, 0.0, "in daylight it takes from its own tile's panels");
            Assert.LessOrEqual(bestLocal, PlanetSimulation.MassDriverRatingW * (1 + 1e-9));
            Assert.GreaterOrEqual(usedThen, bestLocal * (1 - 1e-9), "what it took locally is used (the stock is plenty)");
            Assert.GreaterOrEqual(kThen, usedThen * (1 - 1e-9), "and counts in K");
        }

        [Test]
        public void NoCargoOrNoStock_LaunchesNothing()
        {
            var sim = Wired();
            var d = Driver(sim);
            Panels(sim, d.Tile);
            double start = sim.KgAt(d.Tile, Material.Aluminium);   // the lander's own small stock
            for (int i = 0; i < 24; i++) sim.Tick(1.0);
            Assert.AreEqual(start, sim.LaunchedKg(Material.Aluminium), 1e-6, "it launched the little there was");
            Assert.AreEqual(0.0, sim.KgAt(d.Tile, Material.Aluminium), 1e-6, "and no more"); 
            sim.PutMaterials(d.Tile, Material.Iron, 1e9);
            Assert.IsTrue(sim.SetMassDriverCargo(d.Tile, d.Slot, Material.Aluminium, false));
            for (int i = 0; i < 24; i++) sim.Tick(1.0);
            Assert.AreEqual(0.0, sim.LaunchedMass().OtherKg, "iron is not picked");
            Assert.IsTrue(sim.SetMassDriverCargo(d.Tile, d.Slot, Material.Iron, true));
            for (int i = 0; i < 24; i++) sim.Tick(1.0);
            Assert.Greater(sim.LaunchedKg(Material.Iron), 0.0);
        }

        [Test]
        public void SaveAndLoad_KeepsTheDriverItsCargoAndTheLaunchedMass()
        {
            var sim = Wired();
            var d = Driver(sim);
            Panels(sim, d.Tile);
            sim.PutMaterials(d.Tile, Material.Aluminium, 1e9);
            sim.SetMassDriverCargo(d.Tile, d.Slot, Material.Iron, true);
            for (int i = 0; i < 24; i++) sim.Tick(1.0);
            var other = new PlanetSimulation(Sphere, Surface, Earthlike) { WiredGrid = true };
            Assert.IsTrue(other.RestoreState(sim.CaptureState()));
            Assert.AreEqual(BuildingType.MassDriver, other.GetBuilding(d.Tile, d.Slot));
            CollectionAssert.AreEquivalent(new[] { Material.Aluminium, Material.Iron }, other.MassDriverInfo(d.Tile, d.Slot).Cargo.ToArray());
            Assert.AreEqual(sim.LaunchedKg(Material.Aluminium), other.LaunchedKg(Material.Aluminium), 1e-6);
        }

        [Test]
        public void TheStellarStage_StartsWithWhatWasLaunched()
        {
            var stage = new StellarStage(StarSystem.Sun());
            double f0 = stage.Factories;
            stage.SeedFromLaunch(5e8, 3e9);
            Assert.AreEqual(0.0, stage.CollectorMassKg, "no film: launched mass is factory feedstock (EN-66)");
            Assert.AreEqual(f0 + 3.5e9 / StellarStage.FactoryMassKg, stage.Factories, 1e-9, "all of it, aluminium included, is factory mass");

            StellarStage back = StellarStage.FromState(stage.Capture());
            Assert.AreEqual(stage.Factories, back.Factories, 1e-9, "a save keeps the seeded factories");
        }

        [Test]
        public void AnOldStellarSave_KeepsItsCollectorArea_AtTheNewDensity()
        {
            var stage = new StellarStage(StarSystem.Sun()) { CollectorMassKg = 1e12 };
            StellarState old = stage.Capture();
            old.Version = 2;   // film was 1 kg/m² then: 1e12 m²
            StellarStage back = StellarStage.FromState(old);
            Assert.AreEqual(1e12, back.CollectorAreaM2, 1e3, "the swarm's area, and so its captured share, is kept");
            Assert.AreEqual(1e12 * 0.16, back.CollectorMassKg, 1e3);
            Assert.AreEqual(1e12, StellarStage.FromState(stage.Capture()).CollectorMassKg, 1e3, "a new save is kept as it is");
        }

        static double DysonYear(double seedKg)
        {
            var stage = new StellarStage(StarSystem.Sun());
            stage.SeedFromLaunch(seedKg, 0.0);
            double years = 0.0;
            while (!stage.DysonReached && years < 1000.0) { stage.Step(StellarStage.StepYears); years += StellarStage.StepYears; }
            return years;
        }

        [Test]
        public void EachTenfoldSeed_BringsTheDysonMilestone_AboutLn10OverTheGrowthRateSooner()
        {
            double perDecade = Math.Log(10.0) / StellarStage.FactoryGrowthPerYear(0.5);   // 4.6 years
            double y8 = DysonYear(1e8), y9 = DysonYear(1e9), y10 = DysonYear(1e10), y11 = DysonYear(1e11), y12 = DysonYear(1e12);
            foreach (double step in new[] { y8 - y9, y9 - y10, y10 - y11, y11 - y12 })
                Assert.AreEqual(perDecade, step, 0.3, "a tenfold seed saves about ln(10) / 0.5 years (the first decade a little less: a short energy-bound start)");
            double none = DysonYear(0.0);
            Assert.AreEqual(none - StellarStage.YearsSoonerFromSeed(StellarStage.FactoriesFromLaunch(1e10, 0.0)), y10, 1.0, "the hand-off line's estimate matches the run");
            Assert.Less(y12, none - 25.0, "1e12 kg launched: more than 25 years sooner");
        }
    }
}
