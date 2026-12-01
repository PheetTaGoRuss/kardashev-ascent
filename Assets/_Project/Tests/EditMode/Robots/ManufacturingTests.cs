using static KardashevAscent.Simulation.Tests.TestColony;
using KardashevAscent.Simulation.Energy;
using System;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Robots
{
    /// <summary>Robot Workshop, manufacturing, substitutes and upgrades (phase 3b).</summary>
    public class ManufacturingTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        static PlanetSimulation WithWorkshop()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { ConstructionTimeEnabled = false };
            sim.Workforce.Reset(sim.BaseTileId, 1);   // these tests follow one robot
            Assert.IsTrue(sim.PlaceWorkshop(sim.BaseTileId, 5));
            KardashevAscent.Simulation.Tests.TestColony.AddCharger(sim);
            RunUntil(sim, () => sim.WorkshopCount == 1);
            Assert.AreEqual(1, sim.WorkshopCount, "a starter robot builds it from the lander's cargo");
            sim.Materials.Clear();   // tests stock exactly what they need
            return sim;
        }

        /// <summary>Unlimited materials (debug) lets a robot order through, with logistics on as in play (Play check 2026-12-01: refused "Missing 98.6 kg iron").</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void UnlimitedMaterials_LetsARobotOrderThrough(bool logistics)
        {
            var sim = WithWorkshop();
            sim.LogisticsEnabled = logistics;
            sim.Debug.InfiniteMaterials = true;   // no step taken: time may be paused when the switch is turned on
            Assert.IsNull(sim.OrderRobot(RobotKind.General), "with unlimited materials on, the order goes through at once");
        }

        static void Stock(PlanetSimulation sim, double kg)
        {
            foreach (Material m in Materials.All) sim.Materials.Add(m, kg);
        }

        /// <summary>Tick until <paramref name="done"/> (robots stop to charge, so work takes longer than its hours).</summary>
        static void RunUntil(PlanetSimulation sim, Func<bool> done, double maxHours = 96.0)
        {
            for (double h = 0.0; h < maxHours && !done(); h += 0.25)
                sim.Tick(0.25);
            Assert.IsTrue(done(), "did not finish in time");
        }

        static void Unlock(PlanetSimulation sim, int milestones) =>
            typeof(PlanetSimulation).GetProperty("MilestonesReached").SetValue(sim, milestones);

        [Test]
        public void Workshop_IsABuilding_SalvagedLikeOthers()
        {
            var sim = WithWorkshop();
            Assert.AreEqual(BuildingType.Workshop, sim.GetBuilding(sim.BaseTileId, 5));
            Assert.IsTrue(sim.RemoveBuilding(sim.BaseTileId, 5));
            Assert.AreEqual(BuildCosts.SalvageShare * BuildCosts.Workshop[Material.Iron], sim.Materials[Material.Iron], 1e-6);
        }

        [Test]
        public void OrderRobot_NeedsAWorkshopAndMaterials()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { ConstructionTimeEnabled = false };
            StringAssert.Contains("Workshop", sim.OrderRobot(RobotKind.General));
            sim.PlaceWorkshop(sim.BaseTileId, 5);
            sim.Materials.Clear();
            StringAssert.StartsWith("Missing", sim.OrderRobot(RobotKind.General));
            Assert.AreEqual(0, sim.Jobs.Count);
        }

        [Test]
        public void NewRobot_TakesItsInputs_ThenTheWork_ThenJoinsTheWorkforce()
        {
            var sim = WithWorkshop();
            Stock(sim, 1000.0);
            Assert.IsNull(sim.OrderRobot(RobotKind.General));
            Assert.AreEqual(1000.0 - 400.0, sim.Materials[Material.Iron], 1e-9);
            Assert.AreEqual(1000.0 - 40.0, sim.Materials[Material.Copper], 1e-9, "copper while there is enough");
            Assert.AreEqual(1000.0 - 2.0, sim.Materials[Material.Lithium], 1e-9);
            Assert.AreEqual(TaskKind.Manufacture, sim.Workforce.Robots[0].Task.Value.Kind);
            sim.Tick(23.0);
            Assert.AreEqual(1, sim.Workforce.Robots.Count, "24 hours of work");
            RunUntil(sim, () => sim.Workforce.Robots.Count == 2);
            Assert.AreEqual(0, sim.Jobs.Count);
            Assert.AreEqual(RobotSpecs.BatteryCapacityWh, sim.Workforce.Robots[1].Battery.NominalWh, 1e-9);
        }

        [Test]
        public void WorkshopJobs_GoBeforeMining_AndLetBuildingGoFirst()
        {
            var sim = WithWorkshop();
            Stock(sim, 1000.0);
            Assert.IsTrue(sim.OrderMining(sim.BaseTileId, Material.Rock));
            Assert.AreEqual(TaskKind.Mine, sim.Workforce.Robots[0].Task.Value.Kind);
            Assert.IsNull(sim.OrderRobot(RobotKind.General));
            sim.Tick(1.0);   // the mining batch ends; ties put the Workshop before mining
            Assert.AreEqual(TaskKind.Manufacture, sim.Workforce.Robots[0].Task.Value.Kind);
            sim.Workforce.Pause(sim.Workforce.Robots[0].GroupId);
            sim.PlaceBattery(sim.BaseTileId, 0);
            sim.Workforce.Resume(sim.Workforce.Robots[0].GroupId);
            sim.Tick(1.0);   // one round of Workshop work, then the site
            Assert.IsFalse(sim.IsUnderConstruction(sim.BaseTileId, 0));
        }

        [Test]
        public void ManufactureTakesMoreIronThanARepair()
        {
            Assert.Greater(RobotTech.Robot(RobotKind.General, false, false).Inputs.Find(i => i.Material == Material.Iron).Kg,
                           RobotSpecs.RepairIronKg);
        }

        [Test]
        public void SpecialisedRobots_UnlockByMilestone_TransportWithMaintenance()
        {
            var sim = WithWorkshop();
            Stock(sim, 5000.0);
            StringAssert.Contains("milestone 1", sim.OrderRobot(RobotKind.Mining));
            Unlock(sim, 1);
            Assert.IsNull(sim.OrderRobot(RobotKind.Mining));
            StringAssert.Contains("milestone 2", sim.OrderRobot(RobotKind.Maintenance));
            StringAssert.Contains("milestone 2", sim.OrderRobot(RobotKind.Transport));
            Unlock(sim, 10);
            Assert.IsNull(sim.OrderRobot(RobotKind.Transport));
        }

        [Test]
        public void WithoutCopperOrLithium_SubstitutesAreUsed_NaIonHoldsLess()
        {
            var sim = WithWorkshop();
            Unlock(sim, 2);
            sim.Materials.Add(Material.Iron, 400.0);
            sim.Materials.Add(Material.Rock, 200.0);
            sim.Materials.Add(Material.Aluminium, 40.0);
            sim.Materials.Add(Material.Sodium, 6.0);
            Assert.IsNull(sim.OrderRobot(RobotKind.General));
            Assert.IsTrue(sim.Jobs[0].AluminiumWiring);
            Assert.IsTrue(sim.Jobs[0].SodiumBattery);
            RunUntil(sim, () => sim.Workforce.Robots.Count == 2);
            Robot made = sim.Workforce.Robots[1];
            Assert.IsTrue(made.SodiumBattery);
            Assert.AreEqual(2408.0 * 160.0 / 250.0, made.Battery.NominalWh, 1e-9);
        }

        [Test]
        public void Substitutes_AreOpenFromTheStart()
        {
            // Director 2026-11-15: a planet with no copper ore must still be playable, so aluminium wiring is open at milestone 0.
            var sim = WithWorkshop();
            sim.Materials.Take(Material.Copper, sim.Materials[Material.Copper]);
            sim.Materials.Add(Material.Iron, 400.0);
            sim.Materials.Add(Material.Rock, 200.0);
            sim.Materials.Add(Material.Aluminium, 40.0);
            sim.Materials.Add(Material.Lithium, 2.0);
            Assert.IsNull(sim.OrderRobot(RobotKind.General));
            Assert.IsTrue(sim.Jobs[sim.Jobs.Count - 1].AluminiumWiring);
        }

        [Test]
        public void Slag_IsKeptInSaves_AndOldSavesStillLoad()
        {
            var sim = WithWorkshop();
            sim.Materials.Add(Material.Slag, 12.0);
            var state = sim.CaptureState();
            var other = WithWorkshop();
            Assert.IsTrue(other.RestoreState(state));
            Assert.AreEqual(12.0, other.Materials[Material.Slag], 1e-9);
            state.MaterialsKg.RemoveAll(m => m.Material == Material.Slag);
            Assert.IsTrue(other.RestoreState(state), "a save from before slag existed has no slag record");
            Assert.AreEqual(0.0, other.Materials[Material.Slag], 1e-9);
        }

        [Test]
        public void CancelJob_GivesEverythingBack()
        {
            var sim = WithWorkshop();
            Stock(sim, 1000.0);
            sim.OrderRobot(RobotKind.General);
            Assert.IsTrue(sim.CancelJob(0));
            Assert.AreEqual(1000.0 - 400.0 + 300.0, sim.Materials[Material.Iron], 1e-9, "cancelling the frame gives its iron back");
            while (sim.Jobs.Count > 0) Assert.IsTrue(sim.CancelJob(sim.Jobs.Count - 1));
            Assert.AreEqual(1000.0, sim.Materials[Material.Iron], 1e-9);
            Assert.IsFalse(sim.CancelJob(0));
        }

        [Test]
        public void Upgrades_BigBatteryFastDriveShielding()
        {
            var sim = WithWorkshop();
            Unlock(sim, 3);
            Stock(sim, 1000.0);
            Robot r = sim.Workforce.Robots[0];
            Assert.IsNull(sim.OrderUpgrade(r.Id, RobotModule.BigBattery));
            StringAssert.Contains("Already", sim.OrderUpgrade(r.Id, RobotModule.BigBattery));
            RunUntil(sim, () => r.Has(RobotModule.BigBattery));
            Assert.AreEqual(2408.0 * 1.5, r.Battery.NominalWh, 1e-9);
            StringAssert.Contains("already", sim.OrderUpgrade(r.Id, RobotModule.BigBattery));

            Assert.IsNull(sim.OrderUpgrade(r.Id, RobotModule.FastDrive));
            RunUntil(sim, () => r.Has(RobotModule.FastDrive));
            r.Battery.Restore(r.Battery.DeliveredWh, 1e9);   // charged, so the next hour is all work
            sim.Tick(0.0);
            Assert.IsTrue(sim.OrderMining(sim.BaseTileId, Material.Rock));
            double rock = sim.Materials[Material.Rock];
            sim.Tick(1.0);
            Assert.AreEqual(rock + RobotSpecs.MiningKgPerHour, sim.Materials[Material.Rock], 1e-6, "1.5 h of work in an hour: one batch");
        }

        [Test]
        public void Shielding_HalvesFlareWear()
        {
            var w = new Workforce();
            Robot a = w.AddRobot(RobotKind.General, 0), b = w.AddRobot(RobotKind.General, 0);
            b.Modules = RobotModule.Shielding;
            var up = new RobotUpkeep();
            up.Plan(w, new System.Collections.Generic.List<RobotFacility>(), 10.0);
            up.Apply(w, 10.0, 0.0, 0.0, 0.0, true, null);
            Assert.AreEqual(1.0 - 10.0 * RobotSpecs.FlareWearPerHour, a.Condition, 1e-12);
            Assert.AreEqual(1.0 - 10.0 * RobotSpecs.FlareWearPerHour * RobotTech.ShieldingFactor, b.Condition, 1e-12);
        }

        [Test]
        public void MaintenanceRobot_SpeedsUpRepairs()
        {
            var w = new Workforce();
            Robot hurt = w.AddRobot(RobotKind.General, 0);
            hurt.Condition = 0.0;
            w.AddRobot(RobotKind.Maintenance, 0);
            var up = new RobotUpkeep();
            var lander = new System.Collections.Generic.List<RobotFacility> { new RobotFacility(0, -1, TestDock) };
            up.Plan(w, lander, 1.0);
            up.Apply(w, 1.0, 0.0, 0.0, 0.0, false, null, Plenty());
            Assert.AreEqual(RobotSpecs.RepairPerHour * RobotSpecs.SpecialistSpeed, hurt.Condition, 1e-12);
        }

        static KardashevAscent.Simulation.Resources.MaterialStock Plenty()
        {
            var s = new KardashevAscent.Simulation.Resources.MaterialStock();
            foreach (var m in KardashevAscent.Simulation.Resources.Materials.All) s.Add(m, 1e9);
            return s;
        }

        [Test]
        public void GroupCapacity_RisesWithMilestones()
        {
            Assert.AreEqual(Workforce.DefaultGroupCapacity, RobotTech.GroupCapacity(0));
            Assert.AreEqual(Workforce.DefaultGroupCapacity + 2, RobotTech.GroupCapacity(2));
            Assert.AreEqual(Workforce.DefaultGroupCapacity + 6, RobotTech.GroupCapacity(10));
        }

        [Test]
        public void Save_KeepsWorkshopJobsAndRobotUpgrades()
        {
            var a = WithWorkshop();
            Unlock(a, 3);
            Stock(a, 2000.0);
            a.OrderUpgrade(a.Workforce.Robots[0].Id, RobotModule.Shielding);
            RunUntil(a, () => a.Workforce.Robots[0].Has(RobotModule.Shielding));
            a.OrderRobot(RobotKind.Mining);
            a.Tick(5.0);
            SimulationState state = a.CaptureState();
            Assert.AreEqual(SimulationState.CurrentVersion, state.Version);

            var b = new PlanetSimulation(Sphere, Surface, Earthlike) { ConstructionTimeEnabled = false };
            Assert.IsTrue(b.RestoreState(state));
            Assert.AreEqual(1, b.WorkshopCount);
            Assert.AreEqual(a.Jobs.Count, b.Jobs.Count);
            Assert.AreEqual(a.Jobs[0].DoneHours, b.Jobs[0].DoneHours, 1e-9);
            Assert.IsTrue(b.Workforce.Robots[0].Has(RobotModule.Shielding));
            RunUntil(b, () => b.Workforce.Robots.Count == 2);
            Assert.AreEqual(RobotKind.Mining, b.Workforce.Robots[1].Kind);
        }

        // ---- components and assembly (workforce v2 stage F, part 1) ----

        [Test]
        public void ComponentsAndAssembly_AddUpToTheWholeRobotRecipe([Values(RobotKind.General, RobotKind.Mining)] RobotKind kind, [Values(false, true)] bool sodium, [Values(false, true)] bool aluminium)
        {
            Recipe whole = RobotTech.Robot(kind, sodium, aluminium);
            var sum = RobotTech.Assembly();
            var kg = new System.Collections.Generic.Dictionary<Material, double>();
            double wh = sum.EnergyWh, hours = sum.WorkHours;
            foreach (ComponentKind c in RobotTech.PartsOf(kind, sodium))
            {
                Recipe part = RobotTech.Component(c, aluminium);
                wh += part.EnergyWh; hours += part.WorkHours;
                foreach (var (m, k) in part.Inputs) kg[m] = (kg.TryGetValue(m, out double v) ? v : 0.0) + k;
            }
            var expected = new System.Collections.Generic.Dictionary<Material, double>();
            foreach (var (m, k) in whole.Inputs) expected[m] = (expected.TryGetValue(m, out double v) ? v : 0.0) + k;
            Assert.AreEqual(expected.Count, kg.Count);
            foreach (var kv in expected) Assert.AreEqual(kv.Value, kg[kv.Key], 1e-9, kv.Key.ToString());
            // the Mining kind tool kit is the one exception to the energy and hours (decided 2026-12-01, [rule] TBD)
            double extraWh = kind == RobotKind.Mining ? 2_000.0 : 0.0, extraH = kind == RobotKind.Mining ? 1.0 : 0.0;
            Assert.AreEqual(whole.EnergyWh + extraWh, wh, 1e-9);
            Assert.AreEqual(whole.WorkHours + extraH, hours, 1e-9);
        }

        [Test]
        public void OrderWithEmptyStock_QueuesTheParts_ThenOneAssembly()
        {
            var sim = WithWorkshop();
            Stock(sim, 1000.0);
            Assert.IsNull(sim.OrderRobot(RobotKind.General));
            Assert.AreEqual(7, sim.Jobs.Count);
            Assert.AreEqual(6, System.Linq.Enumerable.Count(sim.Jobs, j => j.Kind == JobKind.Component));
            Assert.AreEqual(JobKind.Assemble, sim.Jobs[6].Kind);
            Unlock(sim, 1);
            Assert.IsNull(sim.OrderRobot(RobotKind.Mining));
            Assert.AreEqual(7 + 8, sim.Jobs.Count, "seven parts with the tool kit, plus the assembly");
        }

        [Test]
        public void OrderWithPartsInStock_QueuesOnlyTheAssembly_AndCancelGivesThePartsBack()
        {
            var sim = WithWorkshop();
            Stock(sim, 1000.0);
            Assert.IsNull(sim.OrderRobot(RobotKind.General));
            // let the parts be made, then cancel the waiting assembly: its parts go back to stock
            RunUntil(sim, () => sim.Jobs.Count == 1 && sim.Jobs[0].Kind == JobKind.Assemble, 200.0);
            Assert.IsTrue(sim.CancelJob(0));
            Assert.AreEqual(1, sim.ComponentCount(ComponentKind.Frame));
            Assert.AreEqual(2, sim.ComponentCount(ComponentKind.Drive));
            double iron = sim.Materials[Material.Iron];
            Assert.IsNull(sim.OrderRobot(RobotKind.General));
            Assert.AreEqual(1, sim.Jobs.Count, "the parts are reserved: only the assembly is queued");
            Assert.AreEqual(JobKind.Assemble, sim.Jobs[0].Kind);
            Assert.AreEqual(iron, sim.Materials[Material.Iron], 1e-9, "no materials taken");
            Assert.AreEqual(0, sim.ComponentCount(ComponentKind.Frame));
        }

        [Test]
        public void AssembledRobot_HasTheSameBatteryAndKindAsBefore()
        {
            var sim = WithWorkshop();
            Unlock(sim, 1);
            Stock(sim, 1000.0);
            Assert.IsNull(sim.OrderRobot(RobotKind.Mining));
            RunUntil(sim, () => sim.Workforce.Robots.Count == 2, 200.0);
            Robot made = sim.Workforce.Robots[1];
            Assert.AreEqual(RobotKind.Mining, made.Kind);
            Assert.IsFalse(made.SodiumBattery);
            Assert.AreEqual(RobotSpecs.BatteryCapacityWh, made.Battery.NominalWh, 1e-9);
        }

        [Test]
        public void PartsAndAssemblyJobs_SurviveASaveAndLoad()
        {
            var a = WithWorkshop();
            Stock(a, 1000.0);
            Assert.IsNull(a.OrderRobot(RobotKind.General));
            a.Tick(5.0);
            SimulationState state = a.CaptureState();
            Assert.AreEqual(SimulationState.CurrentVersion, state.Version);
            var b = new PlanetSimulation(Sphere, Surface, Earthlike) { ConstructionTimeEnabled = false };
            Assert.IsTrue(b.RestoreState(state));
            Assert.AreEqual(a.Jobs.Count, b.Jobs.Count);
            for (int i = 0; i < a.Jobs.Count; i++)
            {
                Assert.AreEqual(a.Jobs[i].Kind, b.Jobs[i].Kind);
                Assert.AreEqual(a.Jobs[i].Component, b.Jobs[i].Component);
                Assert.AreEqual(a.Jobs[i].OrderId, b.Jobs[i].OrderId);
                Assert.AreEqual(a.Jobs[i].Held.Count, b.Jobs[i].Held.Count);
            }
            RunUntil(b, () => b.Workforce.Robots.Count == 2, 200.0);
            // an older save has no stock record
            state.ComponentStock = null;
            Assert.IsTrue(b.RestoreState(state));
            Assert.AreEqual(0, b.ComponentCount(ComponentKind.Frame));
        }

        [Test]
        public void ALegacyRobotJob_StillFinishes()
        {
            var a = WithWorkshop();
            Stock(a, 1000.0);
            var state = a.CaptureState();
            state.Jobs.Add(new JobRecord { Kind = JobKind.Robot, RobotKind = RobotKind.General });
            var b = new PlanetSimulation(Sphere, Surface, Earthlike) { ConstructionTimeEnabled = false };
            Assert.IsTrue(b.RestoreState(state));
            Assert.AreEqual(1, b.Jobs.Count);
            RunUntil(b, () => b.Workforce.Robots.Count == 2, 200.0);
        }

        // ---- upgrades from components (workforce v2 stage F, part 2) ----

        static readonly RobotModule[] AllModules = { RobotModule.BigBattery, RobotModule.FastDrive, RobotModule.Shielding, RobotModule.ThermalInsulation,
                                                     RobotModule.Processor, RobotModule.AdvancedProcessor, RobotModule.Boat };

        [Test]
        public void UpgradePart_AndFitting_AddUpToTheWholeUpgrade([ValueSource(nameof(AllModules))] RobotModule module, [Values(false, true)] bool sodium, [Values(false, true)] bool aluminium)
        {
            Recipe whole = RobotTech.Upgrade(module, sodium, aluminium);
            Recipe part = RobotTech.Component(RobotTech.ComponentFor(module).Value, aluminium, sodium);
            Recipe fit = RobotTech.Fitting();
            Assert.AreEqual(whole.EnergyWh, part.EnergyWh + fit.EnergyWh, 1e-9);
            Assert.AreEqual(whole.WorkHours, part.WorkHours + fit.WorkHours, 1e-9);
            Assert.AreEqual(whole.Inputs.Count, part.Inputs.Count);
            for (int i = 0; i < whole.Inputs.Count; i++)
            {
                Assert.AreEqual(whole.Inputs[i].Material, part.Inputs[i].Material);
                Assert.AreEqual(whole.Inputs[i].Kg, part.Inputs[i].Kg, 1e-9);
            }
            Assert.AreEqual(module, RobotTech.ModuleOf(RobotTech.ComponentFor(module).Value));
        }

        [Test]
        public void FittedParts_FollowTheModules_EvenForRobotsUpgradedBeforeStageF()
        {
            var sim = WithWorkshop();
            Robot r = sim.Workforce.Robots[0];
            Assert.AreEqual(0, r.FittedParts.Count);
            r.Modules = RobotModule.Shielding | RobotModule.Processor;   // as a legacy save would leave it
            CollectionAssert.AreEquivalent(new[] { ComponentKind.ShieldPlate, ComponentKind.ProcessorCore }, r.FittedParts);
            Assert.AreEqual(3, RobotTech.ComponentTier(ComponentKind.ProcessorCore));
        }

        [Test]
        public void Tiers_AreThreeForMagnetsAndProcessors_AndTwoForTheRest()
        {
            Assert.AreEqual(3, RobotTech.ComponentTier(ComponentKind.MagnetDrive));
            Assert.AreEqual(3, RobotTech.ComponentTier(ComponentKind.ProcessorCore));
            Assert.AreEqual(3, RobotTech.ComponentTier(ComponentKind.AdvancedCore));
            Assert.AreEqual(2, RobotTech.ComponentTier(ComponentKind.Frame));
            Assert.AreEqual(2, RobotTech.ComponentTier(ComponentKind.HullKit));
            Assert.AreEqual(RobotTech.UnlockMilestone(RobotModule.FastDrive), RobotTech.ComponentUnlockMilestone(ComponentKind.MagnetDrive));
        }

        [Test]
        public void TierThreeUpgrade_IsRefusedBeforeItsMilestone_NamingIt()
        {
            var sim = WithWorkshop();
            Stock(sim, 1000.0);
            Robot r = sim.Workforce.Robots[0];
            StringAssert.Contains("milestone 3", sim.OrderUpgrade(r.Id, RobotModule.FastDrive));
            Assert.AreEqual(0, sim.Jobs.Count);
        }

        [Test]
        public void UpgradeOrder_WithEmptyStock_QueuesThePartAndTheFitting_AndCancelRefunds()
        {
            var sim = WithWorkshop();
            Unlock(sim, 3);
            Stock(sim, 1000.0);
            Robot r = sim.Workforce.Robots[0];
            Assert.IsNull(sim.OrderUpgrade(r.Id, RobotModule.Shielding));
            Assert.AreEqual(2, sim.Jobs.Count);
            Assert.AreEqual(JobKind.Component, sim.Jobs[0].Kind);
            Assert.AreEqual(JobKind.Fit, sim.Jobs[1].Kind);
            Assert.AreEqual(1000.0 - 50.0, sim.Materials[Material.Iron], 1e-9);
            StringAssert.Contains("Already", sim.OrderUpgrade(r.Id, RobotModule.Shielding));
            Assert.IsTrue(sim.CancelJob(0));
            Assert.AreEqual(1000.0, sim.Materials[Material.Iron], 1e-9, "the part's materials are back");
            Assert.IsTrue(sim.CancelJob(0));
        }

        [Test]
        public void UpgradeOrder_WithThePartInStock_QueuesOnlyTheFitting()
        {
            var sim = WithWorkshop();
            Unlock(sim, 3);
            Stock(sim, 1000.0);
            Robot r = sim.Workforce.Robots[0];
            Assert.IsNull(sim.OrderUpgrade(r.Id, RobotModule.Shielding));
            RunUntil(sim, () => sim.Jobs.Count == 1 && sim.Jobs[0].Kind == JobKind.Fit, 200.0);
            Assert.IsTrue(sim.CancelJob(0));   // cancel the fitting: the part goes back to stock
            Assert.AreEqual(1, sim.ComponentCount(ComponentKind.ShieldPlate));
            double iron = sim.Materials[Material.Iron];
            Assert.IsNull(sim.OrderUpgrade(r.Id, RobotModule.Shielding));
            Assert.AreEqual(1, sim.Jobs.Count);
            Assert.AreEqual(JobKind.Fit, sim.Jobs[0].Kind);
            Assert.AreEqual(iron, sim.Materials[Material.Iron], 1e-9);
            RunUntil(sim, () => r.Has(RobotModule.Shielding), 200.0);
        }

        [Test]
        public void UpgradeJobs_SurviveASaveAndLoad_AndALegacyUpgradeJobStillFinishes()
        {
            var a = WithWorkshop();
            Unlock(a, 3);
            Stock(a, 1000.0);
            Robot r = a.Workforce.Robots[0];
            Assert.IsNull(a.OrderUpgrade(r.Id, RobotModule.Shielding));
            a.Tick(2.0);
            SimulationState state = a.CaptureState();
            var b = new PlanetSimulation(Sphere, Surface, Earthlike) { ConstructionTimeEnabled = false };
            Assert.IsTrue(b.RestoreState(state));
            Assert.AreEqual(2, b.Jobs.Count);
            Assert.AreEqual(JobKind.Fit, b.Jobs[1].Kind);
            RunUntil(b, () => b.Workforce.Robots[0].Has(RobotModule.Shielding), 200.0);

            var c = WithWorkshop();
            Unlock(c, 3);
            Stock(c, 1000.0);
            var legacy = c.CaptureState();
            legacy.Jobs.Add(new JobRecord { Kind = JobKind.Upgrade, RobotId = c.Workforce.Robots[0].Id, Module = RobotModule.Shielding });
            var d = new PlanetSimulation(Sphere, Surface, Earthlike) { ConstructionTimeEnabled = false };
            Assert.IsTrue(d.RestoreState(legacy));
            RunUntil(d, () => d.Workforce.Robots[0].Has(RobotModule.Shielding), 200.0);
        }

        [Test]
        public void SaveTypesAreSerializable()
        {
            Assert.IsTrue(typeof(JobRecord).IsSerializable);
        }
    }
}
