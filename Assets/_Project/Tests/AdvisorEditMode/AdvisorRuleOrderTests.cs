using System;
using System.Linq;
using KardashevAscent.Presentation.UI;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using NUnit.Framework;

namespace KardashevAscent.AdvisorTests
{
    /// <summary>One guard per NEXT STEP failure seen in the Mars runs: the card shows the step, with a button that does something.</summary>
    public class AdvisorRuleOrderTests
    {
        /// <summary>A new landing on the Mars record of Data/Planets/mars.asset, after the first milestone.</summary>
        static PlanetSimulation NewMars(bool surveyAll = true, int tile = -1)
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
            var surface = PlanetSurface.Generate(sphere, r.ToSurfaceSettings());
            var sim = tile < 0 ? new PlanetSimulation(sphere, surface, r) { WiredGrid = true, LogisticsEnabled = true }
                               : new PlanetSimulation(sphere, surface, r, tile) { WiredGrid = true, LogisticsEnabled = true };
            sim.InstallStarterRulebook();
            if (surveyAll) sim.DebugSurveyAll();
            typeof(PlanetSimulation).GetProperty(nameof(PlanetSimulation.MilestonesReached)).SetValue(sim, 1);
            return sim;
        }

        static void Run(PlanetSimulation sim, Func<bool> done)
        {
            for (int h = 0; h < 90 * 24 && !done(); h += 3) sim.Tick(3.0);
            Assert.IsTrue(done(), "the setup finished in time");
        }

        static int Place(PlanetSimulation sim, BuildingType type, Func<int, bool> place)
        {
            int home = sim.BaseTileId;
            int slot = Enumerable.Range(0, sim.SlotCount(home)).First(s => sim.GetBuilding(home, s) == BuildingType.None && sim.CanPlace(type, home, s) && sim.RefineryBlocker(type, home, s) == null);
            Assert.IsTrue(place(slot), $"{type} placed");
            return slot;
        }

        static void BuildWorkshop(PlanetSimulation sim)
        {
            sim.DebugAddMaterials(5000.0);
            int shop = Place(sim, BuildingType.Workshop, s => sim.PlaceWorkshop(sim.BaseTileId, s));
            Run(sim, () => !sim.IsUnderConstruction(sim.BaseTileId, shop));
            sim.PlaceBuildingWire(sim.BaseTileId, shop);
        }

        static NextStepAdvisor.Advice Card(PlanetSimulation sim) => NextStepAdvisor.Evaluate(sim, sim.BaseTileId, _ => { }, () => { }, () => { }, () => { }, () => { }, () => { }, _ => { });

        static void Empty(PlanetSimulation sim, params Material[] materials)
        {
            foreach (Material m in materials) sim.Materials.Set(m, 0.0);
        }

        static void HasRealButton(NextStepAdvisor.Advice a)
        {
            Assert.IsNotNull(a);
            TestContext.WriteLine($"{a.Text} [{a.ButtonLabel}]");
            Assert.IsNotNull(a.ButtonAction, a.Text);
            Assert.AreNotEqual("Guide", a.ButtonLabel, a.Text);
        }

        [Test]
        public void AnUnwiredRefinery_IsWired_AheadOfTheMilestoneCard()
        {
            var sim = NewMars();
            BuildWorkshop(sim);
            int plant = Place(sim, BuildingType.AluminaPlant, s => sim.PlaceRefinery(BuildingType.AluminaPlant, sim.BaseTileId, s));
            Run(sim, () => !sim.IsUnderConstruction(sim.BaseTileId, plant));
            var a = Card(sim);
            HasRealButton(a);
            StringAssert.StartsWith("Wire", a.ButtonLabel);
            a.ButtonAction();
            Assert.AreEqual(1, sim.RefineryCount(RefineryKind.AluminaPlant));
        }

        static void FillTheBase(PlanetSimulation sim)
        {
            sim.DebugAddMaterials(200000.0);
            int home = sim.BaseTileId;
            double lat = sim.GetTile(home).Latitude;
            // yards first, so the base is full while far fewer panels are on order than the milestone needs
            for (int s = 0; s < sim.SlotCount(home); s++)
                if (sim.GetBuilding(home, s) == BuildingType.None && sim.CanPlace(BuildingType.Battery, home, s))
                    sim.PlaceBattery(home, s);
            for (int s = 0; s < sim.SlotCount(home); s++)
                if (sim.GetBuilding(home, s) == BuildingType.None && sim.CanPlace(BuildingType.SolarPanel, home, s))
                    sim.PlacePanel(home, s, Math.Abs(lat), lat >= 0.0 ? Math.PI : 0.0);
            for (int i = 0; i < 150; i++) sim.DebugAddRobot(KardashevAscent.Simulation.Robots.RobotKind.General);   // robots are not what is short here
            sim.WireAllBuildings();
            sim.DebugAddMaterials(5000.0);
        }

        [Test]
        public void ABaseTileThatIsFull_GetsAPowerLineStep_AndItsButtonWorks()
        {
            var sim = NewMars();
            FillTheBase(sim);
            Assert.IsFalse(NextStepAdvisor.FreeSpot(sim, BuildingType.SolarPanel, out _, out _));
            var a = Card(sim);
            HasRealButton(a);
            Assert.IsTrue(a.Text.Contains("power line to tile"), $"CARD [{a.ButtonLabel}] {a.Text.Replace((char)10, (char)124)}");
            Assert.AreNotEqual("Solar panel", a.ButtonLabel);
            int links = sim.WireLinks().Count();
            a.ButtonAction();
            Assert.Greater(sim.WireLinks().Count(), links, a.Text);
        }

        [Test]
        public void ThePlacementButtons_AreOnlyOfferedWithARealSpot()
        {
            var sim = NewMars();
            for (int step = 0; step < 40; step++)
            {
                bool placed = true;
                void Panel() { placed = NextStepAdvisor.FreeSpot(sim, BuildingType.SolarPanel, out int t, out int s) && sim.PlacePanel(t, s, 0.3, Math.PI); }
                void Yard() { placed = NextStepAdvisor.FreeSpot(sim, BuildingType.Battery, out int t, out int s) && sim.PlaceBattery(t, s); }
                var a = NextStepAdvisor.Evaluate(sim, sim.BaseTileId, _ => { }, Yard, () => { }, () => { }, Panel, () => { }, _ => { });
                if (a?.ButtonLabel == "Solar panel" || a?.ButtonLabel == "Storage")
                {
                    a.ButtonAction();
                    Assert.IsTrue(placed, a.Text);
                }
                else a?.ButtonAction?.Invoke();
                sim.Tick(12.0);
            }
        }

        [Test]
        public void ASecondRefinery_IsNotJustified_WhenTheOneThereIsUnwiredOrIdle()
        {
            var sim = NewMars();
            BuildWorkshop(sim);
            int plant = Place(sim, BuildingType.AluminaPlant, s => sim.PlaceRefinery(BuildingType.AluminaPlant, sim.BaseTileId, s));
            Run(sim, () => !sim.IsUnderConstruction(sim.BaseTileId, plant));
            for (int d = 0; d < 6; d++) { Assert.IsFalse(RefineryLoad.SecondJustified(sim, BuildingType.AluminaPlant), "unwired"); sim.Tick(24.0); }
            Assert.IsTrue(sim.PlaceBuildingWire(sim.BaseTileId, plant), sim.WireProblem);
            for (int d = 0; d < 8; d++) { Assert.IsFalse(RefineryLoad.SecondJustified(sim, BuildingType.AluminaPlant), "idle"); sim.Tick(24.0); }
            var a = SitesShortAdvice.CopperStep(sim, sim.BaseTileId, 100.0, _ => { }, null, null);
            Assert.IsFalse(a?.ButtonLabel?.StartsWith("Build second") == true, a?.Text);
            Assert.AreNotEqual("Build alumina plant", a?.ButtonLabel);
        }

        [Test]
        public void ABatteryShortfall_OutranksPanels()
        {
            var sim = NewMars();
            BuildWorkshop(sim);
            Assert.Less(sim.BatteryCapacityWh, NextStepAdvisor.NightGoalWh(sim));
            var a = Card(sim);
            HasRealButton(a);
            StringAssert.Contains("a night at the target", a.Text);
        }

        [Test]
        public void ARefinerySite_IsNeverBuiltTwice()
        {
            var sim = NewMars();
            BuildWorkshop(sim);
            Place(sim, BuildingType.AluminaPlant, s => sim.PlaceRefinery(BuildingType.AluminaPlant, sim.BaseTileId, s));
            var a = SitesShortAdvice.CopperStep(sim, sim.BaseTileId, 10.0, _ => { }, null, null);
            TestContext.WriteLine(a == null ? "no step" : $"{a.Text} [{a.ButtonLabel}]");
            Assert.AreNotEqual("Build alumina plant", a?.ButtonLabel);
        }

        [Test]
        public void LithiumShort_NeverEndsInAGuide()
        {
            var sim = NewMars();
            Empty(sim, Material.Lithium, Material.Sodium);
            HasRealButton(Card(sim));
        }

        [Test]
        public void PanelsThatWouldEatTheReserve_GiveWayToTheRefinery()
        {
            var sim = NewMars();
            BuildWorkshop(sim);
            Empty(sim, Material.Copper);
            sim.Materials.Set(Material.Aluminium, RefineryReserve.AluminiumKg(sim) + 1.0);
            Assert.Greater(RefineryReserve.ShortCopperKg(sim, BuildingType.SolarPanel), 0.0);
            var a = SitesShortAdvice.CopperStep(sim, sim.BaseTileId, RefineryReserve.ShortCopperKg(sim, BuildingType.SolarPanel), _ => { }, () => { }, "Solar panel");
            HasRealButton(a);
            Assert.AreNotEqual("Solar panel", a.ButtonLabel);
        }

        [Test]
        public void WithNoCopperOrAluminium_TheCopperChainStillHasAStep()
        {
            var sim = NewMars();
            int slot = Place(sim, BuildingType.ChargingStation, s => sim.PlaceChargingStation(sim.BaseTileId, s));
            for (int h = 0; h < 48 && sim.ConstructionRemainingAt(sim.BaseTileId, slot)[Material.Copper] >= sim.BuildBill(BuildingType.ChargingStation)[Material.Copper] - 1e-6; h++) sim.Tick(1.0);
            Empty(sim, Material.Copper, Material.Aluminium);
            HasRealButton(SitesShortAdvice.CopperStep(sim, sim.BaseTileId, 12.0, _ => { }, null, null));
        }

        [Test]
        public void LithiumShort_WithNoSaltKnown_AsksForASurvey()
        {
            var sim = NewMars(surveyAll: false);
            Empty(sim, Material.Lithium, Material.Sodium, Material.Salt);
            var a = SitesShortAdvice.LithiumStep(sim, sim.BaseTileId, 18.0, _ => { }, null, null);
            HasRealButton(a);
            StringAssert.StartsWith("Survey", a.ButtonLabel);
        }

        [Test]
        public void AChargerNearWork_RidesAlongWithThePanelStep_OrTakesTheMainSlotWhenPanelsCannotBePlaced()
        {
            var sim = NewMars();
            sim.DebugAddMaterials(5000.0);
            int home = sim.BaseTileId, w = Sphere(sim).Neighbors[home].First(n => !sim.GetTile(n).IsWater && sim.IsOpenGround(n));
            sim.AddChargeDrive(w, home, 100.0, 1000.0);   // robots spend 10 % of their time driving between work there and the base charger
            ChargerNearWork near = sim.ChargerNearWorkAdvice();
            Assert.AreEqual(ChargerNearWorkKind.PowerLine, near.Kind, "the simulation advises a charger near work (the wired grid does not reach the work tile yet)");
            // a new landing: the card's own step (batteries after the landing day) and the idle robots come first
            var a = Card(sim);
            StringAssert.DoesNotContain(near.Text, a.Text, "a higher rule fires: no charger line");
            // the colony growing into its power: the idle robots still come first
            sim.Colony.Restore(1e6, 1000.0, 50e6, 0.0, 0.0);
            Assert.IsTrue(sim.IsColonyGrowing);
            sim.Grid.Battery.AddCapacity(NextStepAdvisor.NightGoalWh(sim));   // a night is covered: the battery step (3a) stays quiet
            a = Card(sim);
            StringAssert.Contains("growing", a.Text);
            StringAssert.DoesNotContain(near.Text, a.Text, "idle robots outrank it");
            a.ButtonAction();   // the robots go to work

            // (a) rule 11's panel button can succeed: panels stay the main line and button, the charger is the second, and both buttons work
            bool placed = false;
            void Panel() { placed = NextStepAdvisor.FreeSpot(sim, BuildingType.SolarPanel, out int t, out int s) && sim.PlacePanel(t, s, 0.3, Math.PI); }
            a = NextStepAdvisor.Evaluate(sim, home, _ => { }, () => { }, () => { }, () => { }, Panel, () => { }, _ => { });
            HasRealButton(a);
            StringAssert.Contains("growing", a.Text);
            StringAssert.Contains("more solar panel", a.Text);
            StringAssert.Contains("Also: " + near.Text, a.Text);
            Assert.AreEqual("Solar panel", a.ButtonLabel);
            Assert.IsNotNull(a.SecondaryAction, "the charger's button is the second");
            StringAssert.StartsWith("Wire", a.SecondaryLabel);
            a.ButtonAction();
            Assert.IsTrue(placed, "the panel button places a panel");
            int links = sim.WireLinks().Count();
            a.SecondaryAction();
            Assert.Greater(sim.WireLinks().Count(), links, "the second button orders the power line toward the work tile");

            // (b) rule 11's button cannot succeed (no panel placer): the charger takes the main slot
            var sim2 = NewMars();
            sim2.DebugAddMaterials(5000.0);
            sim2.AddChargeDrive(w, home, 100.0, 1000.0);
            sim2.Colony.Restore(1e6, 1000.0, 50e6, 0.0, 0.0);
            sim2.Grid.Battery.AddCapacity(NextStepAdvisor.NightGoalWh(sim2));
            Card(sim2).ButtonAction();   // the robots go to work
            near = sim2.ChargerNearWorkAdvice();
            a = NextStepAdvisor.Evaluate(sim2, home, _ => { }, () => { }, () => { }, () => { }, null, () => { }, _ => { });
            HasRealButton(a);
            StringAssert.Contains(near.Text, a.Text);
            StringAssert.DoesNotContain("Also:", a.Text);
            StringAssert.DoesNotContain("more solar panel", a.Text);
            links = sim2.WireLinks().Count();
            a.ButtonAction();
            Assert.Greater(sim2.WireLinks().Count(), links, "the power line toward the work tile is ordered");
        }

        /// <summary>All material every site still owes, kg.</summary>
        static double Owed(PlanetSimulation sim)
        {
            double kg = 0.0;
            foreach (BuildingRecord r in sim.CaptureState().Buildings)
                if (r.UnderConstruction)
                    foreach (Material m in Enum.GetValues(typeof(Material))) kg += sim.ConstructionRemainingAt(r.Tile, r.Slot)[m];
            return kg;
        }

        static bool Destructive(string label) => label != null && (label.StartsWith("Cancel") || label.StartsWith("Salvage") || label.StartsWith("Confirm salvage") || label.StartsWith("Reorder"));

        [Test]
        public void ADestructiveButton_IsOfferedOncePerSite_AndNeverLeavesMoreOwed()
        {
            var sim = NewMars();
            int home = sim.BaseTileId;
            int slot = Place(sim, BuildingType.ChargingStation, s => sim.PlaceChargingStation(home, s));
            for (int h = 0; h < 48 && sim.ConstructionRemainingAt(home, slot)[Material.Copper] >= sim.BuildBill(BuildingType.ChargingStation)[Material.Copper] - 1e-6; h++) sim.Tick(1.0);
            Empty(sim, Material.Copper, Material.Aluminium);
            var plan = DeadEndPlan.For(sim);
            Assert.IsNotNull(plan);
            Assert.IsTrue(DestructiveGuard.CanOffer(sim, plan.Tile, plan.Slot));
            double before = Owed(sim);
            DestructiveGuard.CancelSite(sim, plan.Tile, plan.Slot, true);
            Assert.LessOrEqual(Owed(sim), before + 1e-6, "a cancel never leaves more owed");
            Assert.IsFalse(DestructiveGuard.CanOffer(sim, plan.Tile, plan.Slot), "once per site");
            // the same site again (the player rebuilds it): the advice never offers to destroy it a second time
            Assert.IsTrue(sim.PlaceChargingStation(home, slot));
            sim.Tick(1.0);
            Empty(sim, Material.Copper, Material.Aluminium);
            for (int i = 0; i < 3; i++)
            {
                var a = SitesShortAdvice.CopperStep(sim, home, 12.0, _ => { }, null, null);
                var c = Card(sim);
                TestContext.WriteLine($"{a?.Text} [{a?.ButtonLabel}] / {c?.Text} [{c?.ButtonLabel}|{c?.SecondaryLabel}]");
                Assert.IsFalse(Destructive(a?.ButtonLabel) && a.Text.Contains($"tile {home}"), a?.Text);
                Assert.IsFalse(Destructive(c?.ButtonLabel) || Destructive(c?.SecondaryLabel), c?.Text);
                sim.Tick(1.0);
            }
        }

        [Test]
        public void APartPaidBatterySite_IsNeverReordered()
        {
            var sim = NewMars();
            BuildWorkshop(sim);
            int slot = Place(sim, BuildingType.Battery, s => sim.PlaceBattery(sim.BaseTileId, s));
            double whole = sim.BuildBill(BuildingType.Battery)[Material.Lithium];
            sim.Materials.Set(Material.Lithium, whole * 0.5);
            for (int h = 0; h < 48 && sim.ConstructionRemainingAt(sim.BaseTileId, slot)[Material.Lithium] >= whole - 1e-6; h++) sim.Tick(1.0);
            Assert.IsTrue(sim.IsUnderConstruction(sim.BaseTileId, slot));
            sim.Materials.Set(Material.Sodium, whole * StandIns.SodiumPerLithiumKg * 3.0);
            var y = SitesShortAdvice.WaitingYards(sim, _ => { });
            var c = Card(sim);
            TestContext.WriteLine($"{y?.Text} [{y?.ButtonLabel}] / {c?.Text} [{c?.ButtonLabel}|{c?.SecondaryLabel}]");
            Assert.IsFalse(Destructive(y?.ButtonLabel));
            Assert.IsFalse(Destructive(c?.ButtonLabel) || Destructive(c?.SecondaryLabel));
        }

        [Test]
        public void BatteriesThatCannotBePaidSoon_GiveWayToPanels_AndTheCardNamesTheSupplyStep()
        {
            var sim = NewMars();
            BuildWorkshop(sim);
            Empty(sim, Material.Lithium, Material.Sodium);
            Assert.Less(sim.BatteryCapacityWh, NextStepAdvisor.NightGoalWh(sim));
            Assert.IsFalse(NextStepAdvisor.YardPayableSoon(sim, out _, out double days));
            Assert.IsTrue(double.IsPositiveInfinity(days));
            var a = Card(sim);
            HasRealButton(a);
            Assert.AreNotEqual("Storage", a.ButtonLabel);
            StringAssert.DoesNotContain("a night at the target", a.Text);
            // r26: with no lithium in reach and milestone 1 met, the sodium plan leads (S3d) and names the supply step itself: build the cell
            StringAssert.Contains("batteries run on sodium", a.Text);
            Assert.AreEqual("Build electrolysis cell", a.ButtonLabel);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void WhileASodiumBatchRuns_ForTheNextBattery_PanelsTheStockPaysForLead(bool metalForPanels)
        {
            var sim = NewMars();
            BuildWorkshop(sim);
            int cell = Place(sim, BuildingType.Electrolyser, s => sim.PlaceRefinery(BuildingType.Electrolyser, sim.BaseTileId, s));
            Run(sim, () => !sim.IsUnderConstruction(sim.BaseTileId, cell));
            sim.PlaceBuildingWire(sim.BaseTileId, cell);
            sim.Materials.Set(Material.Salt, 1000.0);
            Assert.IsNull(sim.OrderRefine(RefineProcess.SodiumFromSalt));
            sim.Tick(0.25);
            Assert.IsTrue(sim.CaptureState().RefineBatches.Any(b => b.Process == RefineProcess.SodiumFromSalt), "the batch runs");
            Empty(sim, Material.Lithium);
            sim.Materials.Set(Material.Sodium, sim.BuildBill(BuildingType.Battery)[Material.Lithium] * StandIns.SodiumPerLithiumKg - 1.0);
            if (!metalForPanels) Empty(sim, Material.Copper, Material.Aluminium);
            Assert.IsTrue(NextStepAdvisor.YardPayableSoon(sim, out _, out _), "the battery can be paid within days");
            NextStepAdvisor.Advice a = NextStepAdvisor.NightStep(sim, "Milestone 2.", null, () => { }, _ => { }, out NextStepAdvisor.Advice supply);
            TestContext.WriteLine($"{a?.Text} [{a?.ButtonLabel}] / {supply?.Text}");
            if (metalForPanels)
            {
                Assert.IsNull(a, "the batteries give way to the panel step");
                StringAssert.Contains("sodium batch is running", supply.Text, "the wait rides along as the second line");
                StringAssert.DoesNotContain("Milestone 2.", supply.Text);
            }
            else
            {
                StringAssert.Contains("sodium batch is running", a.Text, "nothing else to build: wait");
                Assert.IsNull(supply);
            }
        }

        [Test]
        public void ASiteOwingCopper_WithNoneComing_NeverGetsAWaitWithNoButton()
        {
            var sim = NewMars();
            BuildWorkshop(sim);
            int plant = Place(sim, BuildingType.AluminaPlant, s => sim.PlaceRefinery(BuildingType.AluminaPlant, sim.BaseTileId, s));
            Run(sim, () => !sim.IsUnderConstruction(sim.BaseTileId, plant));
            sim.PlaceBuildingWire(sim.BaseTileId, plant);
            Empty(sim, Material.Copper, Material.Aluminium);
            int slot = Place(sim, BuildingType.Electrolyser, s => sim.PlaceRefinery(BuildingType.Electrolyser, sim.BaseTileId, s));
            sim.Tick(1.0);
            Assert.IsTrue(sim.IsUnderConstruction(sim.BaseTileId, slot));
            bool owesCopper = sim.ConstructionRemainingAt(sim.BaseTileId, slot)[Material.Copper] > 1e-9;   // the lander's refinery kit can pay the first cell
            if (!owesCopper) return;   // paid in stock: "being built: wait" is true
            foreach (var a in new[] { SitesShortAdvice.CopperStep(sim, sim.BaseTileId, 10.0, _ => { }, null, null), Card(sim) })
            {
                TestContext.WriteLine($"{a?.Text} [{a?.ButtonLabel}]");
                Assert.IsFalse(a != null && a.ButtonAction == null && a.Text.Contains("being built: wait"), a?.Text);
            }
            var c = SitesShortAdvice.CopperStep(sim, sim.BaseTileId, 10.0, _ => { }, null, null);
            HasRealButton(c);
            StringAssert.Contains("stuck: owes copper", c.Text);
        }

        [Test]
        public void AnIdleAluminaPlant_WithTheCellMissing_IsOfferedAluminaToStockpile()
        {
            var sim = NewMars();
            BuildWorkshop(sim);
            int plant = Place(sim, BuildingType.AluminaPlant, s => sim.PlaceRefinery(BuildingType.AluminaPlant, sim.BaseTileId, s));
            Run(sim, () => !sim.IsUnderConstruction(sim.BaseTileId, plant));
            FillTheBase(sim);   // panels in every other slot, all wired: a day without a brownout
            for (int h = 0; h < 30 * 24 && sim.HoursSinceBrownout < sim.DayLengthHours; h++) sim.Tick(1.0);
            Assert.GreaterOrEqual(sim.HoursSinceBrownout, sim.DayLengthHours, "a day without a brownout");
            Empty(sim, Material.Copper, Material.Aluminium);
            var a = SitesShortAdvice.CopperStep(sim, sim.BaseTileId, 10.0, _ => { }, null, null);
            string why = $"plants={sim.RefineryCount(PlanetSimulation.KindOf(BuildingType.AluminaPlant))} sinceBrownout={sim.HoursSinceBrownout:0} blockers="
                + string.Join(",", Refining.All.Where(r => r.Output == Material.Alumina).Select(r => sim.RefineBlocker(r.Process) ?? "none"));
            Assert.IsNotNull(a, why);
            Assert.IsTrue(a.ButtonLabel == "Queue alumina" || a.SecondaryLabel == "Queue alumina", a.Text);
            int queued = sim.RefineQueue.Count();
            (a.ButtonLabel == "Queue alumina" ? a.ButtonAction : a.SecondaryAction)();
            Assert.Greater(sim.RefineQueue.Count() + sim.CaptureState().RefineBatches.Count, queued);
        }

        static HexSphere Sphere(PlanetSimulation sim) => sim.Sphere;

        // ---- the sodium plan (r26) ----

        /// <summary>Lithium used up everywhere and out of stock (so batteries need the sodium stand-in), a workshop at home, milestone 1.</summary>
        static PlanetSimulation NoLithium()
        {
            var sim = NewMars();
            BuildWorkshop(sim);
            var map = sim.Deposits;
            var used = new System.Collections.Generic.List<(int, Material, double)>();
            for (int t = 0; t < map.TileCount; t++)
                if (map.GradeOf(t, Material.Lithium) > 0.0) used.Add((t, Material.Lithium, map.ReserveKg(t, Material.Lithium) + 1.0));
            map.SetMined(used);
            Assert.IsFalse(SitesShortAdviceWorldHasLithium(sim), "no lithium left in the world");
            Empty(sim, Material.Lithium, Material.Sodium, Material.Salt);
            return sim;
        }

        static bool SitesShortAdviceWorldHasLithium(PlanetSimulation sim) => SitesShortAdvice.WorldHas(sim, Material.Lithium);

        static void BuildCell(PlanetSimulation sim)
        {
            int cell = Place(sim, BuildingType.Electrolyser, s => sim.PlaceRefinery(BuildingType.Electrolyser, sim.BaseTileId, s));
            Run(sim, () => !sim.IsUnderConstruction(sim.BaseTileId, cell));
            sim.PlaceBuildingWire(sim.BaseTileId, cell);
        }

        [Test]
        public void NoLithiumInReach_AsksForASodiumCell_AheadOfMorePanels()
        {
            var sim = NoLithium();
            var a = Card(sim);
            HasRealButton(a);
            Assert.AreEqual("Build electrolysis cell", a.ButtonLabel, a.Text);
            StringAssert.Contains("No lithium in reach", a.Text);
        }

        [Test]
        public void ASodiumCellWithNoTargets_IsToldToKeep200KgSodium_ThenSalt()
        {
            var sim = NoLithium();
            BuildCell(sim);
            var a = Card(sim);
            HasRealButton(a);
            Assert.AreEqual("Keep sodium", a.ButtonLabel, a.Text);
            StringAssert.Contains("200 kg", a.Text);
            a.ButtonAction();
            Assert.AreEqual(200.0, sim.AutoRefineTarget(RefineProcess.SodiumFromSalt), 1e-6);
            var b = Card(sim);
            TestContext.WriteLine($"{b?.Text} [{b?.ButtonLabel}]");
            Assert.AreNotEqual("Keep sodium", b?.ButtonLabel, b?.Text);
        }

        [Test]
        public void ASodiumBacklogOver60Days_WithOneCell_AsksForAnotherCell()
        {
            var sim = NoLithium();
            BuildCell(sim);
            sim.SetAutoRefine(RefineProcess.SodiumFromSalt, 200.0);
            sim.SetStockTarget(sim.BaseTileId, Material.Salt, 600.0);
            for (int i = 0; i < 14 && SitesShortAdvice.SodiumBacklog(sim).Days <= SitesShortAdvice.BacklogDays; i++)
            {
                int yard = Place(sim, BuildingType.Battery, s => sim.PlaceBattery(sim.BaseTileId, s));
                sim.PlaceBuildingWire(sim.BaseTileId, yard);
            }
            Assert.Greater(SitesShortAdvice.SodiumBacklog(sim).Days, SitesShortAdvice.BacklogDays, "a backlog over 60 days");
            var a = Card(sim);
            TestContext.WriteLine($"{a?.Text} [{a?.ButtonLabel}]");
            StringAssert.Contains("Sodium backlog", a.Text);
            Assert.IsNotNull(a.ButtonAction, a.Text);
        }

        [Test]
        public void OnAColdWorld_PanelAdviceLeavesTheLast8HomeSlotsForRefineries()
        {
            var sim = NewMars();
            Assert.Less(sim.PlanetAirTemperatureC, 0.0, "Mars is cold");
            int home = sim.BaseTileId;
            int Empty8() => Enumerable.Range(0, sim.SlotCount(home)).Count(sl => sim.GetBuilding(home, sl) == BuildingType.None);
            sim.DebugAddMaterials(5000.0);
            for (int sl = 0; sl < sim.SlotCount(home) && Empty8() > NextStepAdvisor.HomeReserveSlots; sl++)
                if (sim.GetBuilding(home, sl) == BuildingType.None) sim.PlacePanel(home, sl, 0.35, Math.PI);
            Assert.LessOrEqual(Empty8(), NextStepAdvisor.HomeReserveSlots + 1);
            bool spot = NextStepAdvisor.FreeSpot(sim, BuildingType.SolarPanel, out int tile, out _);
            Assert.IsFalse(spot && tile == home, "no panel is placed on a home tile with 8 or fewer free slots");
        }

        [Test]
        public void ABrownout_StillRanksAheadOfTheSodiumPlan()
        {
            var sim = NoLithium();
            sim.Grid.DemandW = 1e9;
            sim.Grid.Step(0.0, 10.0, 0.0);
            Assert.IsTrue(NextStepAdvisor.BrownoutNow(sim));
            var a = Card(sim);
            Assert.IsNotNull(a);
            Assert.AreNotEqual("Build electrolysis cell", a.ButtonLabel, a.Text);
            StringAssert.StartsWith(NextStepAdvisor.BrownoutText(sim, out _).Substring(0, 12), a.Text);
        }

        // ---- the forward sodium backlog (r28) ----

        /// <summary>No lithium, a workshop, this many cells with the targets those cells need already set (so only the backlog rule is left).</summary>
        static PlanetSimulation CellsWithTargets(int cells)
        {
            var sim = NoLithium();
            for (int i = 0; i < 9; i++) sim.DebugAddRobot(KardashevAscent.Simulation.Robots.RobotKind.General);   // robots are not what is short here
            for (int i = 0; i < cells; i++) { sim.DebugAddMaterials(20000.0); BuildCellAnywhere(sim); }
            Assert.AreEqual(cells, sim.RefineryCount(RefineryKind.Electrolyser));
            int extras = Math.Min(cells - 1, SitesShortAdvice.PlanExtraCells);
            sim.SetAutoRefine(RefineProcess.SodiumFromSalt, Math.Min(2000.0, 200.0 * (1 + extras)));
            sim.SetStockTarget(sim.BaseTileId, Material.Salt, 600.0 * (1 + extras));
            Empty(sim, Material.Lithium, Material.Sodium, Material.Salt);
            return sim;
        }

        static void BuildCellAnywhere(PlanetSimulation sim)
        {
            int home = sim.BaseTileId;
            bool TryCell(out int cell)
            {
                for (cell = 0; cell < sim.SlotCount(home); cell++)
                    if (sim.RefineryBlocker(BuildingType.Electrolyser, home, cell) == null && sim.PlaceRefinery(BuildingType.Electrolyser, home, cell)) return true;
                return false;
            }
            if (!TryCell(out int slot))
            {
                for (int ws = 0; ws < sim.SlotCount(home); ws++)
                {
                    if (!sim.CanPlace(BuildingType.Workshop, home, ws) || !sim.PlaceWorkshop(home, ws)) continue;
                    Run(sim, () => !sim.IsUnderConstruction(home, ws));
                    sim.PlaceBuildingWire(home, ws);
                    if (TryCell(out slot)) break;
                }
                Assert.Less(slot, sim.SlotCount(home), "a cell placed");
            }
            int c = slot;
            Run(sim, () => !sim.IsUnderConstruction(home, c));
            sim.PlaceBuildingWire(home, c);
        }

        [Test]
        public void TwoCellsAndNoWaitingSite_ButAShortNight_AsksForAnotherCell()
        {
            var sim = CellsWithTargets(2);
            Assert.AreEqual(0.0, SitesShortAdvice.SodiumBacklog(sim).NeedKg, 1e-6, "no site waits");
            Assert.Greater(NextStepAdvisor.NightGoalWh(sim), sim.BatteryCapacityWh + 4 * sim.BatteryUnitWh);
            Assert.Greater(SitesShortAdvice.ForwardBacklogDays(sim, out _), SitesShortAdvice.BacklogDays);
            var a = Card(sim);
            TestContext.WriteLine($"{a?.Text} [{a?.ButtonLabel}]");
            StringAssert.Contains("Sodium backlog", a.Text);
            Assert.IsNotNull(a.ButtonAction, a.Text);
        }

        [Test]
        public void ANightAlreadyCovered_AsksForNoExtraCell()
        {
            var sim = CellsWithTargets(2);
            while (sim.BatteryCapacityWh < NextStepAdvisor.NightGoalWh(sim)) sim.Grid.Battery.AddCapacity(sim.BatteryUnitWh);
            Assert.AreEqual(0.0, SitesShortAdvice.ForwardBacklogDays(sim, out int yards));
            Assert.AreEqual(0, yards);
            var a = Card(sim);
            StringAssert.DoesNotContain("Sodium backlog", a?.Text ?? "");
        }

        [Test]
        public void WithTheNightCovered_TheAluminiumForThePanels_StillAsksForAnotherCell()
        {
            var sim = CellsWithTargets(1);
            while (sim.BatteryCapacityWh < NextStepAdvisor.NightGoalWh(sim)) sim.Grid.Battery.AddCapacity(sim.BatteryUnitWh);
            Empty(sim, Material.Aluminium);
            Assert.AreEqual(0.0, SitesShortAdvice.CellBacklogDays(sim, sim.BaseTileId, 1, false, out _, out _), "with a copper mine only the sodium counts");
            double days = SitesShortAdvice.CellBacklogDays(sim, sim.BaseTileId, 1, true, out double sodium, out _);
            Assert.AreEqual(0.0, sodium);
            Assert.Greater(days, SitesShortAdvice.BacklogDays);
            Assert.AreEqual(days / 2.0, SitesShortAdvice.CellBacklogDays(sim, sim.BaseTileId, 2, true, out _, out _), 1e-6, "twice the cells, half the days");
            var a = SitesShortAdvice.SodiumPlan(sim, sim.BaseTileId, _ => { }, _ => { });
            StringAssert.Contains("Sodium and aluminium backlog", a?.Text);
            Assert.IsNotNull(a.ButtonAction, a.Text);
        }

        [Test]
        public void WithNoMetalForAWorkshop_TheLineToTheNextTileComesFirst()
        {
            var sim = CellsWithTargets(2);
            sim.Debug.FreeBuilding = false;
            foreach (Material m in new[] { Material.Copper, Material.Aluminium }) sim.Materials.TryTake(m, sim.Materials[m]);
            var a = SitesShortAdvice.SodiumPlan(sim, sim.BaseTileId, _ => { }, _ => { });
            TestContext.WriteLine($"{a?.Text} [{a?.ButtonLabel}]");
            StringAssert.Contains("first", a.Text);
            Assert.AreNotEqual("Build Workshop", a.ButtonLabel);
            StringAssert.StartsWith("Wire tile", a.ButtonLabel);
        }

        [Test]
        public void SixExtraCells_AskForNoMore()
        {
            var sim = CellsWithTargets(1 + SitesShortAdvice.PlanExtraCells);
            var a = Card(sim);
            TestContext.WriteLine(a?.Text);
            StringAssert.DoesNotContain("Sodium backlog", a?.Text ?? "");
        }

        [Test]
        public void AfterMilestoneTwo_WithEveryCellBusy_TheBacklogAsksForMoreCells()
        {
            var sim = CellsWithTargets(1 + SitesShortAdvice.PlanExtraCells);
            sim.SetMilestonesForTests(1);
            Assert.AreEqual(SitesShortAdvice.PlanExtraCells, SitesShortAdvice.ExtraCells(sim));
            StringAssert.DoesNotContain("Sodium backlog", SitesShortAdvice.SodiumPlan(sim, sim.BaseTileId, _ => { }, _ => { })?.Text ?? "", "before milestone 2 the old limit holds");
            sim.SetMilestonesForTests(2);
            Assert.AreEqual(SitesShortAdvice.PlanExtraCellsLate, SitesShortAdvice.ExtraCells(sim));
            int cells = 1 + SitesShortAdvice.PlanExtraCells;
            Assert.IsFalse(SitesShortAdvice.RoomForAnotherCell(sim, cells), "the cells stand idle: another would too");
            sim.Materials.Add(Material.Salt, 20000.0);
            Run(sim, () => sim.CaptureState().RefineBatches.Count >= cells);
            Assert.IsTrue(SitesShortAdvice.RoomForAnotherCell(sim, cells), "all cells run");
            Assert.IsFalse(SitesShortAdvice.RoomForAnotherCell(sim, 1 + SitesShortAdvice.PlanExtraCellsLate));
            var a = SitesShortAdvice.SodiumPlan(sim, sim.BaseTileId, _ => { }, _ => { });
            TestContext.WriteLine($"{a?.Text} [{a?.ButtonLabel}]");
            StringAssert.Contains("Sodium backlog", a?.Text);
            Assert.IsNotNull(a.ButtonAction, a.Text);
        }

        /// <summary>The first Workshop has panels all round it, the second has room: the cell goes to the second (KI-54: the card asked for another Workshop each time).</summary>
        [Test]
        public void ABoxedInWorkshop_DoesNotHideOneWithRoomForACell()
        {
            var sim = NewMars();
            sim.LogisticsEnabled = false;
            sim.DebugAddMaterials(500000.0);
            int home = sim.BaseTileId;
            bool CellFits(int s) => sim.GetBuilding(home, s) == BuildingType.None && sim.CanPlace(BuildingType.Electrolyser, home, s) && sim.RefineryBlocker(BuildingType.Electrolyser, home, s) == null;
            var all = Enumerable.Range(0, sim.SlotCount(home)).ToList();
            if (!sim.CaptureState().Buildings.Any(b => b.Type == BuildingType.Workshop))
                Assert.IsTrue(all.Any(s => sim.CanPlace(BuildingType.Workshop, home, s) && sim.PlaceWorkshop(home, s)));
            for (int guard = 0; guard < 200 && all.Any(CellFits); guard++)
            {
                int cell = all.First(CellFits);
                Assert.IsTrue(sim.FootprintFor(BuildingType.Electrolyser, home, cell).Any(s => sim.CanPlace(BuildingType.SolarPanel, home, s) && sim.PlacePanel(home, s, 0.0, 0.0)), "the cell's place is taken");
            }
            var old = sim.CaptureState().Buildings.Where(b => b.Type == BuildingType.Workshop).Select(b => b.Slot).ToList();
            int second = all.First(s => sim.CanPlace(BuildingType.Workshop, home, s) && TryShop(s));
            Assert.IsTrue(SitesShortAdvice.WorkshopWithoutCell(sim, out _, out int first));
            Assert.Contains(first, old, "the setup: the boxed-in Workshop comes first");
            Assert.IsTrue(SitesShortAdvice.WorkshopWithoutCell(sim, out int tile, out int slot, true));
            Assert.AreEqual((home, second), (tile, slot));

            bool TryShop(int s)
            {
                if (!sim.PlaceWorkshop(home, s)) return false;
                if (all.Any(CellFits)) return true;
                sim.RemoveBuilding(home, s);
                return false;
            }
        }

        /// <summary>The lander's tile is full of panels: after milestone 2 one place beside a Workshop is cleared, then a cell goes there; never past the target (UI-40).</summary>
        [Test]
        public void PanelsOnTheLanderTile_MakeRoomForACell_AfterMilestoneTwo()
        {
            var sim = CellsWithTargets(2);
            int home = sim.BaseTileId;
            sim.DebugAddMaterials(20000.0);
            sim.ConstructionTimeEnabled = false;   // the panels stand at once
            for (int s = 0; s < sim.SlotCount(home); s++)
                if (sim.CanPlace(BuildingType.SolarPanel, home, s)) sim.PlacePanel(home, s, 0.0, 0.0);
            Run(sim, () => !sim.CaptureState().Buildings.Any(b => b.Tile == home && b.UnderConstruction));
            sim.ConstructionTimeEnabled = true;    // but a robot has to take one down
            sim.SetMilestonesForTests(1);
            Assert.IsNull(LanderCellAdvice.Step(sim, home, "x"), "not before milestone 2");
            sim.SetMilestonesForTests(2);
            var clear = LanderCellAdvice.Step(sim, home, "x");
            HasRealButton(clear);
            StringAssert.StartsWith("Take down", clear.ButtonLabel);
            var panels = LanderCellAdvice.PanelsInTheWay(sim, home);
            clear.ButtonAction();
            // a robot standing on the tile takes it down at once, otherwise it is ordered: then no second place is asked for
            TestContext.WriteLine(string.Join(", ", panels.Select(p => $"{p}: {sim.GetBuilding(home, p)}, ordered {sim.IsSalvageOrdered(home, p)}")));
            Assert.IsTrue(panels.All(p => sim.IsSalvageOrdered(home, p) || sim.GetBuilding(home, p) == BuildingType.None));
            if (panels.Any(p => sim.IsSalvageOrdered(home, p))) Assert.IsNull(LanderCellAdvice.Step(sim, home, "x"), "one place at a time");
            Run(sim, () => panels.All(p => sim.GetBuilding(home, p) == BuildingType.None));
            sim.DebugAddMaterials(5000.0);
            var build = LanderCellAdvice.Step(sim, home, "x");
            Assert.AreEqual("Build electrolysis cell", build?.ButtonLabel);
            build.ButtonAction();
            Assert.AreEqual(3, sim.RefineryLines().Count(l => l.Tile == home && l.Kind == RefineryKind.Electrolyser));
            Assert.IsNull(LanderCellAdvice.Step(sim, home, "x"), "the cell is being built");
        }

        [Test]
        public void WithEnoughCellsAtTheLander_NoPanelComesDown()
        {
            var sim = CellsWithTargets(LanderCellAdvice.Cells);
            sim.SetMilestonesForTests(2);
            int atHome = sim.RefineryLines().Count(l => l.Tile == sim.BaseTileId && l.Kind == RefineryKind.Electrolyser);
            Assert.AreEqual(LanderCellAdvice.Cells, atHome, "the setup");
            Assert.IsNull(LanderCellAdvice.Step(sim, sim.BaseTileId, "x"));
        }

        /// <summary>A full base with one finished plain wire to a neighbouring tile, whose line was too thin for its panels over the last day.</summary>
        static PlanetSimulation ThinLineColony(out int far)
        {
            var sim = NewMars();
            FillTheBase(sim);
            int home = sim.BaseTileId;
            far = sim.Sphere.Neighbors[home].First(n => sim.GetTile(n).IsBuildableLand && sim.PlaceWire(home, n, false));
            int to = far;
            Run(sim, () => sim.IsPowered(to) && sim.BatteryCapacityWh >= NextStepAdvisor.NightGoalWh(sim));
            sim.WireAllBuildings();
            sim.DebugAddMaterials(5000.0);
            void Set(string name, object value) => typeof(PlanetSimulation).GetProperty(name).SetValue(sim, value);
            Set(nameof(PlanetSimulation.ThinLinesShare), 0.4); Set(nameof(PlanetSimulation.ThinLinesMeanW), 20e6); Set(nameof(PlanetSimulation.ThinLinesTile), far);
            Assert.Less(sim.DemandTargetW, KardashevAscent.Simulation.Civilization.Kardashev.PowerForMilestone(2, sim.TypeITargetW), "milestone 2 is still ahead");
            return sim;
        }

        [Test]
        public void ALineTooThinForItsPanels_IsUpgraded_BeforeMorePanels()
        {
            var sim = ThinLineColony(out int far);
            var a = Card(sim);
            HasRealButton(a);
            Assert.AreEqual("Upgrade line", a.ButtonLabel, a.Text);
            a.ButtonAction();
            Assert.IsNull(a.Result);
            Assert.IsTrue(sim.WireLinks().Any(w => w.HighVoltage && (w.From == far || w.To == far)), "the high-voltage line is ordered");
            var next = Card(sim);
            StringAssert.Contains("high-voltage line is being built", next.Text);
            Assert.AreNotEqual("Upgrade line", next.ButtonLabel, "it is not ordered twice");
        }

        /// <summary>A line of powered tiles running straight away from the lander, with panels on the last one: past three tiles the card asks for one relay, once.</summary>
        [TestCase(3, false)]
        [TestCase(5, true)]
        public void PoweredBuildingsPastTheRobotNetwork_AskForOneRelay(int tiles, bool asks)
        {
            var sim = NewMars();
            FillTheBase(sim);
            sim.LogisticsEnabled = false;   // one colony stock: the line's sites are paid without hauls
            sim.ConstructionTimeEnabled = false;
            sim.DebugAddMaterials(500000.0);
            int home = sim.BaseTileId, at = home;
            for (int hop = 1; hop <= tiles; hop++)
            {
                int from = at, d = hop;
                at = sim.Sphere.Neighbors[from].First(n => !sim.Network.Within(home, n, d - 1) && sim.GetTile(n).IsBuildableLand && sim.PlaceWire(from, n, false));
                int to = at;
                Run(sim, () => sim.IsPowered(to));
                // a charger on every tile of the line, or the next one is out of the robots' reach
                int bay = Enumerable.Range(0, sim.SlotCount(to)).First(k => sim.CanPlace(BuildingType.ChargingStation, to, k));
                Assert.IsTrue(sim.PlaceChargingStation(to, bay));
                Run(sim, () => !sim.IsUnderConstruction(to, bay));
                sim.PlaceBuildingWire(to, bay);
            }
            int placed = 0;
            for (int s = 0; s < sim.SlotCount(at) && placed < RelayAdvice.MinBuildings; s++)
                if (sim.CanPlace(BuildingType.SolarPanel, at, s) && sim.PlacePanel(at, s, 0.0, 0.0)) placed++;
            Assert.AreEqual(asks, !sim.Network.IsCovered(at));
            var a = RelayAdvice.Step(sim);
            if (!asks) { Assert.IsNull(a, a?.Text); return; }
            HasRealButton(a);
            StringAssert.StartsWith("Build relay on tile", a.ButtonLabel);
            a.ButtonAction();
            BuildingRecord relay = sim.CaptureState().Buildings.Single(b => b.Type == BuildingType.Relay);
            Assert.IsNull(RelayAdvice.Step(sim), "not asked twice while it is being built or waits for its wire");
            Run(sim, () => !sim.IsUnderConstruction(relay.Tile, relay.Slot));
            sim.PlaceBuildingWire(relay.Tile, relay.Slot);
            Run(sim, () => sim.Network.IsCovered(at));
            Assert.IsNull(RelayAdvice.Step(sim), "everything is inside the network now");
        }

        [Test]
        public void ALineWithRoomToSpare_IsNotUpgraded()
        {
            var sim = ThinLineColony(out _);
            typeof(PlanetSimulation).GetProperty(nameof(PlanetSimulation.ThinLinesShare)).SetValue(sim, PlanetSimulation.ThinLinesWarnShare);
            Assert.AreNotEqual("Upgrade line", Card(sim)?.ButtonLabel);
        }

        [Test]
        public void ThinLineWithNoSlotForThePost_TakesDownOnePanel_Once()
        {
            var sim = ThinLineColony(out int far);
            sim.DebugAddMaterials(200000.0);
            for (int s = 0; s < sim.SlotCount(far); s++)
                if (sim.GetBuilding(far, s) == BuildingType.None && sim.CanPlace(BuildingType.SolarPanel, far, s)) sim.PlacePanel(far, s, 0.0, 0.0);
            int home = sim.BaseTileId;
            for (int s = 0; s < sim.SlotCount(home); s++)
                if (sim.GetBuilding(home, s) == BuildingType.None && sim.CanPlace(BuildingType.SolarPanel, home, s)) sim.PlacePanel(home, s, 0.0, 0.0);
            var a = ThinLineStep.Step(sim, _ => { });
            HasRealButton(a);
            Assert.AreEqual("Take down 1 panel", a.ButtonLabel, a.Text);
            int Standing() => new[] { home, far }.Sum(t => Enumerable.Range(0, sim.SlotCount(t)).Count(s => sim.GetBuilding(t, s) == BuildingType.SolarPanel && !sim.IsSalvageOrdered(t, s)));
            int before = Standing();
            a.ButtonAction();
            Assert.AreEqual(before - 1, Standing(), "one panel is taken down (at once when a robot stands there) or ordered down");
            Assert.AreNotEqual("Take down 1 panel", ThinLineStep.Step(sim, _ => { })?.ButtonLabel, "one panel is enough");
        }

        [TestCase(0.0, 0.0)]
        [TestCase(200.0, 0.0)]
        [TestCase(0.0, 200.0)]
        [TestCase(200.0, 200.0)]
        public void TheRobotBillOnTheCard_IsWhatTheOrderTakes(double copper, double aluminium)
        {
            var sim = NewMars();
            BuildWorkshop(sim);
            foreach (Material m in new[] { Material.Copper, Material.Aluminium, Material.Lithium, Material.Sodium }) sim.Materials.TryTake(m, sim.Materials[m]);
            sim.Materials.Add(Material.Iron, 1000.0); sim.Materials.Add(Material.Rock, 1000.0);
            sim.Materials.Add(Material.Copper, copper); sim.Materials.Add(Material.Aluminium, aluminium);
            sim.Materials.Add(copper > 0.0 ? Material.Lithium : Material.Sodium, 50.0);
            MaterialBill bill = NextStepAdvisor.RobotBill(sim, KardashevAscent.Simulation.Robots.RobotKind.General);
            var before = new[] { Material.Iron, Material.Rock, Material.Copper, Material.Aluminium, Material.Lithium, Material.Sodium }.ToDictionary(m => m, m => sim.Materials[m]);
            string why = sim.OrderRobot(KardashevAscent.Simulation.Robots.RobotKind.General);
            if (copper + aluminium <= 0.0)
            {
                StringAssert.Contains("copper", why);
                Assert.AreEqual(40.0, bill[Material.Copper], 1e-9, "with neither metal it asks for copper, as the order does");
                return;
            }
            Assert.IsNull(why);
            foreach (var kv in before) Assert.AreEqual(kv.Value - sim.Materials[kv.Key], bill[kv.Key], 1e-6, kv.Key.ToString());
        }

        [TestCase(1, 100, 1)]
        [TestCase(2, 100, NextStepAdvisor.PanelBatchMax)]
        [TestCase(2, 2, 2)]
        [TestCase(2, 0, 1)]
        public void TheSolarPanelButton_SelectsSeveralSlotsOnlyAfterMilestone2_AndOnlyWhatTheStockPays(int milestones, int panelsPaid, int slots)
        {
            var sim = NewMars();
            sim.SetMilestonesForTests(milestones);
            MaterialBill one = sim.BuildBill(BuildingType.SolarPanel);
            foreach (Material m in System.Enum.GetValues(typeof(Material)))
            {
                sim.Materials.TryTake(m, sim.Materials[m]);
                if (one[m] > 0.0 && panelsPaid > 0) sim.Materials.Add(m, one[m] * (panelsPaid + 0.01));
            }
            int tile = sim.BaseTileId;
            var picked = NextStepAdvisor.BuildSlots(sim, BuildingType.SolarPanel, tile);
            Assert.AreEqual(slots, picked.Count);
            CollectionAssert.AllItemsAreUnique(picked);
            foreach (int s in picked) Assert.IsTrue(sim.CanPlace(BuildingType.SolarPanel, tile, s), "slot " + s);
            Assert.AreEqual(1, NextStepAdvisor.BuildSlots(sim, BuildingType.Battery, tile).Count, "only panels come in batches");
        }

        [Test]
        public void WhileAluminiumIsOnItsWay_TheCopperStepStillOffersASurvey()
        {
            var sim = NewMars(surveyAll: false);
            BuildWorkshop(sim);
            Place(sim, BuildingType.AluminaPlant, s => sim.PlaceRefinery(BuildingType.AluminaPlant, sim.BaseTileId, s));
            var a = SitesShortAdvice.CopperStep(sim, sim.BaseTileId, 10.0, _ => { }, null, null);
            HasRealButton(a);
            StringAssert.Contains("is being built: wait", a.Text);
            StringAssert.Contains("Meanwhile look for copper to mine", a.Text);
        }

        [TestCase("Go to tile 7", 17, null)]
        [TestCase("Go to tile 7", 1, "Go to tile 7")]
        [TestCase("Queue aluminium", 17, "Queue aluminium")]
        public void WithTheStandInRefineryUp_AFarGoToButtonIsDropped(string label, int chargers, string left)
        {
            var a = new NextStepAdvisor.Advice { Text = "", ButtonLabel = label, ButtonAction = () => { }, SecondaryLabel = "Go to tile 7", SecondaryAction = () => { } };
            SitesShortAdvice.DropFarGoTo(a, chargers);
            Assert.AreEqual(left, a.ButtonLabel);
            Assert.AreEqual(left == null, a.ButtonAction == null);
            Assert.AreEqual(chargers >= ReachAdviceCache.FarChargers, a.SecondaryAction == null);
        }

        [TestCase(4613)]
        [TestCase(1714)]
        public void CopperManyChargersAway_IsNamedButNeverTheButton_WhileAluminiumIsOnItsWay(int tile)
        {
            var sim = NewMars(surveyAll: false, tile: tile);
            BuildWorkshop(sim);
            Place(sim, BuildingType.AluminaPlant, s => sim.PlaceRefinery(BuildingType.AluminaPlant, sim.BaseTileId, s));
            sim.DebugAddMaterials(5000.0);
            NextStepAdvisor.Advice Step() => SitesShortAdvice.CopperStep(sim, sim.BaseTileId, 1e6, _ => { }, null, null);
            var a = Step();
            StringAssert.StartsWith("Wire tile", a.ButtonLabel, a.Text);
            int next = int.Parse(a.ButtonLabel.Substring("Wire tile ".Length));
            a.ButtonAction();
            Run(sim, () => sim.IsPowered(next));
            Assert.IsTrue(sim.IsPowered(next));
            if (sim.RefineryCount(PlanetSimulation.KindOf(BuildingType.Electrolyser)) == 0) Place(sim, BuildingType.Electrolyser, s => sim.PlaceRefinery(BuildingType.Electrolyser, sim.BaseTileId, s));
            a = Step();
            for (int i = 0; i < 4 && a.ButtonLabel != null && a.ButtonLabel.StartsWith("Wire the"); i++) { a.ButtonAction(); a = Step(); }   // the finished plant wants its wire first
            TestContext.WriteLine($"{a?.Text} [{a?.ButtonLabel}]");
            StringAssert.Contains("nearest likely copper needs", a.Text);
            StringAssert.Contains("wait", a.Text);
            Assert.IsNull(a.ButtonAction, a.Text);
        }

        [Test]
        public void ACellLineWaitingForCopper_OffersTheCopperStep()
        {
            var sim = CellsWithTargets(2);
            int home = sim.BaseTileId;
            // panels only (FillTheBase puts yards first, and then the night is covered and no cell is asked for)
            for (int s = 0; s < sim.SlotCount(home); s++)
                if (sim.GetBuilding(home, s) == BuildingType.None && sim.CanPlace(BuildingType.SolarPanel, home, s)) sim.PlacePanel(home, s, 0.0, 0.0);
            var a = SitesShortAdvice.SodiumPlan(sim, home, _ => { }, _ => { });
            HasRealButton(a);
            StringAssert.StartsWith("Wire tile", a.ButtonLabel, a.Text);
            Empty(sim, Material.Copper, Material.Aluminium);
            a.ButtonAction();
            Assert.IsTrue(sim.WireLinks().Any(w => !w.Built), "the line is ordered and unpaid");
            var next = SitesShortAdvice.SodiumPlan(sim, home, _ => { }, _ => { });
            HasRealButton(next);
            StringAssert.Contains("No powered tile has room", next.Text);
            Assert.IsFalse(next.ButtonLabel.StartsWith("Wire tile"), "not ordered twice");
        }

        // ---- polar night ----

        /// <summary>A buildable tile near a pole of Mars (84 degrees); the sun stays down there for the first months after landing.</summary>
        const int PolarTile = 381;

        static void BlackOut(PlanetSimulation sim)
        {
            sim.Grid.DemandW = 1e9;
            sim.Grid.Step(0.0, 10.0, 0.0);
            Assert.IsTrue(NextStepAdvisor.BrownoutNow(sim));
        }

        [Test]
        public void InPolarNight_TheBrownoutCardDoesNotAskForSolarPanels()
        {
            var sim = NewMars(tile: PolarTile);
            Assert.IsNull(Terrains.LandingProblem(sim.GetTile(PolarTile).Terrain), "a player can land here");
            BlackOut(sim);
            Assert.IsTrue(NextStepAdvisor.PolarNight(sim));
            var a = Card(sim);
            Assert.AreEqual(NextStepAdvisor.PolarNightText, a.Text);
            Assert.IsNull(a.ButtonAction, "no panel button while the sun is down");
        }

        [Test]
        public void WhereTheSunRises_TheBrownoutCardIsUnchanged_AlsoAtNight()
        {
            var sim = NewMars();
            for (int h = 0; h < 25; h++)
            {
                Assert.IsFalse(NextStepAdvisor.PolarNight(sim), $"hour {h}");
                sim.Tick(1.0);
            }
            BlackOut(sim);
            Assert.AreNotEqual(NextStepAdvisor.PolarNightText, Card(sim).Text);
        }

        [Test]
        public void PolarNight_IsTrueExactlyWhileTheSunNeverRises()
        {
            var sim = NewMars(tile: PolarTile);
            int dark = 0, light = 0;
            for (int day = 0; day < 340 && light < 20; day++)
            {
                bool night = NextStepAdvisor.PolarNight(sim);
                bool sun = false;
                for (int h = 0; h < 25; h++)
                {
                    sun |= sim.DescribeSky(PolarTile, 0.0, 0.0).SunAltitudeDeg > 0.0;
                    sim.Tick(sim.DayLengthHours / 25.0);
                }
                bool after = NextStepAdvisor.PolarNight(sim);
                if (night != after) continue;   // the day the season turns
                Assert.AreEqual(!sun, night, $"day {day}");
                if (night) dark++; else light++;
            }
            Assert.Greater(dark, 100, "months of darkness");
            Assert.AreEqual(20, light, "then the sun comes back");
        }

        [Test]
        public void InABrownout_TheCardStopsAskingForPanelsOnceEnoughAreOnOrder()
        {
            var sim = NewMars();
            sim.DebugAddMaterials(5000.0);
            double each = NextStepAdvisor.PanelDayAverageW(sim, sim.BaseTileId);
            sim.Grid.DemandW = 2.0 * each;   // with the 30 % margin: three panels
            typeof(PlanetSimulation).GetProperty(nameof(PlanetSimulation.DemandW)).SetValue(sim, sim.Grid.DemandW);   // the simulation copies it on its next tick
            sim.Grid.Step(0.0, 1e6, 0.0);
            Assert.IsTrue(NextStepAdvisor.BrownoutNow(sim));
            bool pressed = false;
            NextStepAdvisor.Advice Ask() => NextStepAdvisor.Evaluate(sim, sim.BaseTileId, _ => { }, () => { }, () => { }, () => { }, () => pressed = true, () => { }, _ => { });

            for (int i = 0; i < 3; i++)
            {
                var a = Ask();
                Assert.AreEqual("Solar panel", a.ButtonLabel, $"{i} ordered, need {sim.DemandW:0} W, each {each:0} W: {a.Text}");
                a.ButtonAction();
                Assert.IsTrue(pressed, "the button picks a free spot, as on the milestone card");
                Place(sim, BuildingType.SolarPanel, s => sim.PlacePanel(sim.BaseTileId, s, 0.35, Math.PI));
            }
            var enough = Ask();
            Assert.IsNull(enough.ButtonAction, enough.Text);
            StringAssert.Contains("3 solar panels are on order", enough.Text);
        }

        // ---- sodium and aluminium share the cells ----

        static void SetCapacity(PlanetSimulation sim, double wh) => sim.Grid.Battery.GetType().GetProperty("CapacityWh").SetValue(sim.Grid.Battery, wh);

        /// <summary>Lithium and copper out of reach, this many cells, the night covered: nothing more needs sodium.</summary>
        static PlanetSimulation NightCovered(double sodiumTarget, int cells = 7)
        {
            var sim = CellsWithTargets(cells);
            SetCapacity(sim, NextStepAdvisor.NightGoalWh(sim) + sim.BatteryUnitWh);
            sim.SetAutoRefine(RefineProcess.SodiumFromSalt, sodiumTarget);
            Assert.IsFalse(sim.IsMiningOrdered(sim.BaseTileId, Material.Copper), "no copper is mined");
            return sim;
        }

        [Test]
        public void WithTheBatteriesBuilt_TheCardLowersTheSodiumTarget()
        {
            var sim = NightCovered(1400.0);
            sim.Materials.Set(Material.Sodium, 900.0);
            double worth = SitesShortAdvice.SodiumWorthKeepingKg(sim);
            Assert.Less(worth, 900.0);
            var a = SitesShortAdvice.SodiumPlan(sim, sim.BaseTileId, _ => { }, _ => { });
            Assert.AreEqual("Keep less sodium", a.ButtonLabel, a.Text);
            a.ButtonAction();
            Assert.AreEqual(worth, sim.AutoRefineTarget(RefineProcess.SodiumFromSalt), 1e-6);
            var b = SitesShortAdvice.SodiumPlan(sim, sim.BaseTileId, _ => { }, _ => { });
            Assert.IsFalse(b?.ButtonLabel == "Keep less sodium" || b?.ButtonLabel == "Keep sodium", "pressed once, neither raised nor lowered again");
        }

        [Test]
        public void WithLittleSodiumInStock_TheTargetIsNotLowered()
        {
            var sim = NightCovered(1400.0);
            sim.Materials.Set(Material.Sodium, 10.0);
            Assert.AreNotEqual("Keep less sodium", SitesShortAdvice.SodiumPlan(sim, sim.BaseTileId, _ => { }, _ => { })?.ButtonLabel);
        }

        [Test]
        public void AluminiumIsKeptInStock_OnlyOnceTheBatteriesHaveTheirSodium()
        {
            var sim = NightCovered(200.0, 1);
            sim.Materials.Set(Material.Sodium, 200.0);
            if (sim.RefineryCount(PlanetSimulation.KindOf(BuildingType.AluminaPlant)) == 0)
            {
                sim.DebugAddMaterials(5000.0);
                int plant = Place(sim, BuildingType.AluminaPlant, s => sim.PlaceRefinery(BuildingType.AluminaPlant, sim.BaseTileId, s));
                Run(sim, () => !sim.IsUnderConstruction(sim.BaseTileId, plant));
                sim.PlaceBuildingWire(sim.BaseTileId, plant);
            }
            Empty(sim, Material.Copper, Material.Aluminium);
            sim.Materials.Set(Material.Sodium, 200.0);
            Assert.AreEqual(0.0, SitesShortAdvice.ForwardBacklogDays(sim, out _), "the batteries have their sodium");
            var a = SitesShortAdvice.CopperStep(sim, sim.BaseTileId, 100.0, _ => { }, null, null);
            Assert.AreEqual("Keep aluminium", a.ButtonLabel, a.Text);

            SetCapacity(sim, sim.BatteryUnitWh);   // the night is short again: sodium first
            sim.Materials.Set(Material.Sodium, 0.0);
            Assert.Greater(SitesShortAdvice.ForwardBacklogDays(sim, out _), 0.0);
            var early = SitesShortAdvice.CopperStep(sim, sim.BaseTileId, 100.0, _ => { }, null, null);
            Assert.AreEqual("Keep alumina", early?.ButtonLabel, early?.Text);   // the alumina plant is not one of the cells: it can run already
            early.ButtonAction();
            Assert.AreEqual(SitesShortAdvice.KeepAluminaKgPerPlant, sim.AutoRefineTarget(RefineProcess.AluminaFromRock), 1e-6);
            Assert.AreEqual(0.0, sim.AutoRefineTarget(RefineProcess.Aluminium), 1e-6, "the cells keep making sodium");
            var after = SitesShortAdvice.CopperStep(sim, sim.BaseTileId, 100.0, _ => { }, null, null);
            Assert.AreNotEqual("Keep alumina", after?.ButtonLabel, "asked for once");
            Assert.AreNotEqual("Keep aluminium", after?.ButtonLabel, after?.Text);

            a.ButtonAction();
            Assert.AreEqual(SitesShortAdvice.KeepAluminiumKg, sim.AutoRefineTarget(RefineProcess.Aluminium), 1e-6);
            Assert.Greater(sim.AutoRefineTarget(RefineProcess.AluminaFromRock), 0.0);
        }

        [Test]
        public void WithSaltManyChargersAway_ThePlanMakesSodiumFromRock_InsteadOfPointingAtTheSaltForever()
        {
            var sim = NewMars(false, 2511);   // the likely salt is six tiles away, five chargers
            BuildWorkshop(sim);
            sim.DebugAddMaterials(20000.0);
            BuildCellAnywhere(sim);
            Empty(sim, Material.Lithium, Material.Sodium, Material.Salt);
            sim.SetAutoRefine(RefineProcess.SodiumFromSalt, 200.0);
            NextStepAdvisor.Advice a = null;
            for (int d = 0; d < 40 && a?.ButtonLabel != "Sodium from rock"; d++)   // the first step is a power line; the charger chain shows once it stands
            {
                if (a?.ButtonLabel != null && a.ButtonLabel.StartsWith("Wire")) a.ButtonAction();
                sim.Grid.Battery.SetStored(sim.BatteryCapacityWh);   // power is not what is short here
                for (int h = 0; h < 24; h += 3) { sim.Tick(3.0); sim.Grid.Battery.SetStored(sim.BatteryCapacityWh); }
                a = SitesShortAdvice.SodiumPlan(sim, sim.BaseTileId, _ => { }, _ => { });
            }
            Assert.AreEqual("Sodium from rock", a?.ButtonLabel, a?.Text);
            a.ButtonAction();
            Assert.Greater(sim.AutoRefineTarget(RefineProcess.SodiumFromRock), 0.0);
            var b = SitesShortAdvice.SodiumPlan(sim, sim.BaseTileId, _ => { }, _ => { });
            Assert.IsFalse(b != null && (b.ButtonLabel == "Sodium from rock" || b.Text.Contains("likely spot to survey")), b?.Text);
        }

        // ---- brownouts between two looks at the card ----

        /// <summary>Panels for twice the next milestone, this share of it used, the last brownout this many hours ago.</summary>
        static PlanetSimulation BlackedOut(double usedShare, double hoursSince)
        {
            var sim = NewMars();
            for (int d = 0; d < 3; d++) sim.Tick(24.0);
            double target = KardashevAscent.Simulation.Civilization.Kardashev.PowerForMilestone(sim.MilestonesReached + 1, sim.TypeITargetW);
            sim.Colony.Restore(usedShare * target, hoursSince, 2.0 * target, 0.0, 0.0);
            typeof(PlanetSimulation).GetProperty(nameof(PlanetSimulation.DayAveragePowerW)).SetValue(sim, usedShare * target);
            return sim;
        }

        [Test]
        public void EnoughPanelsButABrownoutLastNight_AsksForStorage()
        {
            var a = NextStepAdvisor.NightlyBrownout(BlackedOut(0.9, 5.0), () => { });
            Assert.AreEqual("Storage", a?.ButtonLabel);
            Assert.IsNull(NextStepAdvisor.NightlyBrownout(BlackedOut(0.9, 100.0), () => { }), "no brownout in the last day");
        }

        [Test]
        public void NearlyAtTheMilestone_AYardThatCannotBePaid_IsNotAskedFor()
        {
            var sim = BlackedOut(0.98, 5.0);
            Empty(sim, Material.Lithium, Material.Sodium);
            Assert.IsNull(NextStepAdvisor.NightlyBrownout(sim, () => { }));
            sim.Materials.Set(Material.Sodium, 500.0);
            Assert.AreEqual("Storage", NextStepAdvisor.NightlyBrownout(sim, () => { })?.ButtonLabel);
        }
    }
}
