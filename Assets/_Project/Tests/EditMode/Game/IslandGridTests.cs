using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Robots;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>Island grids (2026-11-25): a connected network with a wired source, not joined to the lander, serves the chargers on it.</summary>
    public class IslandGridTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        static (PlanetSimulation sim, int far) Wired()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { WiredGrid = true, WeatherEnabled = false };
            sim.Debug.FreeBuilding = true;
            int far = Sphere.Neighbors[sim.BaseTileId].SelectMany(n => Sphere.Neighbors[n]).First(t => t != sim.BaseTileId && !Sphere.Neighbors[sim.BaseTileId].Contains(t) && !sim.GetTile(t).IsWater && sim.IsOpenGround(t));
            return (sim, far);
        }

        [Test]
        public void PanelsOffTheColonyGrid_ShowAsStrandedGeneration_WithAWarning()
        {
            var (sim, far) = Wired();
            sim.Tick(24.0);
            Assert.AreEqual(0.0, sim.StrandedGenerationW, 1e-9, "nothing stands off the grid yet");
            Assert.IsNull(sim.StrandedGenerationWarning());
            for (int s = 0; s < 6; s++) { sim.PlacePanel(far, s, 0.35, Math.PI); sim.PlaceBuildingWire(far, s); }
            sim.Tick(24.0);
            Assert.Greater(sim.StrandedGenerationW, 0.0, "the island's panels make power the colony never sees");
            StringAssert.StartsWith("Not connected", sim.StrandedGenerationWarning());
        }

        [Test]
        public void AStationCannotBeBuiltOffTheGrid_UntilASourceStandsThere()
        {
            var (sim, far) = Wired();
            Assert.IsFalse(sim.PlaceChargingStation(far, 1), "no source on the tile: not allowed");
            Assert.IsTrue(sim.PlacePanel(far, 0, 0.35, Math.PI));
            Assert.IsTrue(sim.PlaceBuildingWire(far, 0));
            Assert.IsTrue(sim.IslandHasSource(far));
            Assert.IsTrue(sim.PlaceChargingStation(far, 1), "an island with a wired panel may have a charger");
            Assert.IsTrue(sim.PlaceBattery(far, 2), "a battery on an island belongs to the island");
        }

        [Test]
        public void ARobotCharges_AtAChargerOnAnIsland_FromTheIslandsOwnPanels()
        {
            var (sim, far) = Wired();
            for (int s = 0; s < 6; s++) { sim.PlacePanel(far, s, 0.35, Math.PI); sim.PlaceBuildingWire(far, s); }
            Assert.IsTrue(sim.PlaceChargingStation(far, 10));
            sim.PlaceBuildingWire(far, 10);
            double colonyBefore = sim.BatteryStoredWh;
            var r = sim.Workforce.AddRobot(RobotKind.General, far);
            r.Battery.Draw(r.Battery.UsableWh * 0.9, 1.0);
            double before = r.Battery.UsableWh;
            for (int h = 0; h < 8; h++) sim.Tick(1.0);
            Assert.Greater(sim.IslandGenerationW(far), 0.0, "the island's panels make power by day");
            Assert.Greater(r.Battery.UsableWh, before, "the robot charged");
        }

        [Test]
        public void AnIslandBattery_FillsFromTheIslandsPanels_IsNotPartOfTheColonyBattery_AndIsSaved()
        {
            var (sim, far) = Wired();
            double colonyCap = sim.BatteryCapacityWh;
            for (int s = 0; s < 6; s++) { sim.PlacePanel(far, s, 0.35, Math.PI); sim.PlaceBuildingWire(far, s); }
            Assert.IsTrue(sim.PlaceBattery(far, 10)); sim.PlaceBuildingWire(far, 10);
            Assert.AreEqual(colonyCap, sim.BatteryCapacityWh, 1e-9, "an island battery is not added to the colony battery");
            double made = 0.0; for (int h = 0; h < 12; h++) { sim.Tick(1.0); made += sim.IslandGenerationW(far) * 1.0; }
            var (stored, cap) = sim.IslandBatteryOf(far);
            Assert.AreEqual(sim.BatteryUnitWh, cap, 1e-6);
            Assert.Greater(stored, 0.0, "the panels charged it"); TestContext.WriteLine($"made about {made:0} Wh, stored {stored:0} Wh"); Assert.LessOrEqual(stored, 1.15 * made + 1.0, "energy is kept: the battery cannot hold more than the panels made (end-of-hour samples, a margin for the day shape)");
            var again = new PlanetSimulation(Sphere, Surface, Earthlike) { WiredGrid = true, WeatherEnabled = false };
            again.RestoreState(sim.CaptureState());
            Assert.AreEqual(stored, again.IslandBatteryOf(far).StoredWh, 1e-6);
            Assert.AreEqual(colonyCap, again.BatteryCapacityWh, 1e-9);
        }

        [Test]
        public void AnOutpostTrip_IsOneWayOnlyWhenTheBatteryCoversItAndThePanelsWillChargeTheRobot()
        {
            var (sim, far) = Wired();
            sim.Debug.FreeBuilding = false;
            sim.Tick(0.5);
            var r = sim.Workforce.Robots.First();
            Assert.IsFalse(sim.OneWayVerdict(r, far).IsOutpost, "no sites there: not an outpost");
            sim.PlacePanel(far, 0, 0.35, Math.PI); sim.PlaceBuildingWire(far, 0);
            Assert.IsTrue(sim.PlaceChargingStation(far, 1)); sim.PlaceBuildingWire(far, 1);
            var v = sim.OneWayVerdict(r, far);
            TestContext.WriteLine(v.Text);
            Assert.IsTrue(v.IsOutpost);
            StringAssert.StartsWith(v.Allowed ? "one-way: the outpost will charge it by sol" : "refused:", v.Text);
            r.Battery.Draw(r.Battery.UsableWh * 0.95, 1.0);
            var low = sim.OneWayVerdict(r, far);
            Assert.IsFalse(low.Allowed, "a nearly empty robot is refused");
            StringAssert.StartsWith("refused:", low.Text);
        }

        [Test]
        public void TheOutpostPlanningCheck_StartsFromTheChargerNearestTheTile_NotFromWhereTheFirstRobotStands()
        {
            // 2026-12-08 (record-built Viridia 5265): the check used the first robot's current tile, so a tile one hop past the end of a charger chain was refused
            // whenever that robot was back at the base, and the copper chain never reached its ore.
            var (sim, _) = Wired();
            sim.Tick(0.5);
            Robot r = sim.Workforce.Robots.First();
            int home = sim.BaseTileId;
            bool Open(int t) => !sim.GetTile(t).IsWater && sim.IsOpenGround(t);
            int charger = -1, tile = -1;
            foreach (int c in Enumerable.Range(0, sim.TileCount).Where(t => t != home && Open(t)).OrderByDescending(t => sim.Routes.HoursBetween(home, t)))
            {
                if (double.IsInfinity(sim.Routes.HoursBetween(home, c)) || sim.Routes.HoursBetween(home, c) > 80.0) continue;
                int t2 = Sphere.Neighbors[c].Where(Open).Where(n => sim.Routes.HoursBetween(home, n) > sim.Routes.HoursBetween(home, c)).DefaultIfEmpty(-1).First();
                if (t2 >= 0) { charger = c; tile = t2; break; }
            }
            Assert.GreaterOrEqual(tile, 0, "a far tile one hop past a far charger");
            sim.PlacePanel(charger, 0, 0.35, Math.PI); sim.PlaceBuildingWire(charger, 0);
            Assert.IsTrue(sim.PlaceChargingStation(charger, 1)); sim.PlaceBuildingWire(charger, 1);
            sim.Debug.FreeBuilding = false;
            sim.PlacePanel(tile, 0, 0.35, Math.PI); sim.PlaceBuildingWire(tile, 0);
            Assert.IsTrue(sim.PlaceChargingStation(tile, 1)); sim.PlaceBuildingWire(tile, 1);

            Assert.AreEqual(home, r.Tile);
            StringAssert.StartsWith("refused: its battery would run out", sim.OneWayVerdict(r, tile).Text, "from the base the trip does not fit one charge");
            string planned = sim.OutpostTextAtFullCharge(tile);
            TestContext.WriteLine($"charger {charger} tile {tile}: {planned}");
            Assert.IsFalse(planned.StartsWith("refused: its battery would run out"), "planning starts the builder at the charger next to the tile, charged");
            r.Tile = charger;
            Assert.AreEqual(planned, sim.OutpostTextAtFullCharge(tile), "the answer does not change with where the first robot stands");
        }

        [Test]
        public void MiningAnOreTheTileCannotStore_IsRefusedUpFront_WithTheReason_AndWorksOnceTheStoreStands()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, WeatherEnabled = false };
            sim.Debug.FreeBuilding = true;
            var li = KardashevAscent.Simulation.Resources.Material.Lithium;
            int t = sim.BaseTileId;
            int tile = Enumerable.Range(0, sim.TileCount).First(q => !sim.GetTile(q).IsWater && sim.Deposits.GradeOf(q, li) > 0.0 && q != t && sim.IsOpenGround(q) && sim.Routes.HoursBetween(t, q) < 12.0);
            sim.DebugSurveyAll(); sim.PlaceChargingStation(t, 0); sim.PlacePanel(t, 1, 0.35, Math.PI); sim.PlaceBattery(t, 2); sim.WireAllBuildings();
            StringAssert.Contains("sealed store", sim.MiningBlocker(tile, li));
            Assert.IsFalse(sim.OrderMining(tile, li), "no robot hours are spent on a tile that cannot store the ore");
            Assert.AreEqual(KardashevAscent.Simulation.Game.BuildingType.SealedStore, sim.StoreFor(li));
            Assert.IsTrue(sim.PlaceStorage(sim.StoreFor(li), tile, 5)); sim.PlaceChargingStation(tile, 6); sim.PlacePanel(tile, 7, 0.35, Math.PI);
            Assert.IsNull(sim.MiningBlocker(tile, li));
            Assert.IsTrue(sim.OrderMining(tile, li));
            for (int h = 0; h < 800; h++) sim.Tick(1.0);
            TestContext.WriteLine("mined " + sim.Deposits.MinedKg(tile, li) + " room " + sim.RoomAt(tile, li)); foreach (var tq in sim.Workforce.Tasks.Open) TestContext.WriteLine($"{tq.Task.Kind}@{tq.Task.Tile} {tq.State} {tq.Reason}"); foreach (var rb in sim.Workforce.Robots) TestContext.WriteLine($"R{rb.Id} tile {rb.Tile} act {rb.Activity} soc {rb.Battery.StateOfCharge:0.00} trav {rb.IsTravelling}");
            Assert.Greater(sim.Deposits.MinedKg(tile, li), 0.0, "with the store standing the ore is mined");
        }

        [Test]
        public void ALoadThatDoesNotFit_IsSplitToTheLargestLoadThatDoes_DownToTheMinimum_AndMoreTripsAreTheCost()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, WeatherEnabled = false };
            sim.Debug.FreeBuilding = true;
            sim.PlaceChargingStation(sim.BaseTileId, 0); sim.PlacePanel(sim.BaseTileId, 1, 0.35, Math.PI); sim.PlaceBattery(sim.BaseTileId, 2); sim.WireAllBuildings();
            sim.Tick(0.5);
            int far = Enumerable.Range(0, sim.TileCount).Where(q => !sim.GetTile(q).IsWater && q != sim.BaseTileId && sim.IsOpenGround(q) && sim.Routes != null && sim.Routes.HoursBetween(sim.BaseTileId, q) > 12.0 && sim.Routes.HoursBetween(sim.BaseTileId, q) < 40.0).OrderBy(q => sim.Routes.HoursBetween(sim.BaseTileId, q)).First();
            double full = PlanetSimulation.BasePayloadKg;
            double load = sim.FeasiblePayloadKg(sim.BaseTileId, far, full);
            TestContext.WriteLine($"tile {far}: full {full} kg -> {load:0.0} kg");
            if (load >= full) Assert.Pass("the full load fits here");
            Assert.AreEqual(load > 0.0, sim.PlanHaul(sim.BaseTileId, far, Math.Max(load, PlanetSimulation.MinHaulLoadKg)).Feasible, "a positive answer is a feasible plan");
            if (load > 0.0)
            {
                Assert.GreaterOrEqual(load, PlanetSimulation.MinHaulLoadKg);
                Assert.IsTrue(sim.PlanHaul(sim.BaseTileId, far, load).Feasible);
                Assert.IsFalse(sim.PlanHaul(sim.BaseTileId, far, load * 1.2 + 1.0).Feasible, "a heavier load does not fit");
                Assert.Less(load, 0.25 * full + 1e-6, "below the old quarter-load floor: loads that used to be refused now go in smaller pieces");
            }
        }

        [Test]
        public void AHaulPlannedForAWarmHour_IsCutToWhatFitsNow_NotLeftBlockedForever()
        {
            var cold = new PlanetSolarParams(SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit * 1.524, 0.0934, 25.19 * Math.PI / 180.0, 336.0 * Math.PI / 180.0, 24.66, 686.98 * 24.0, 0.25, 0.3, -60.0);
            var sim = new PlanetSimulation(Sphere, Surface, cold) { LogisticsEnabled = true };
            sim.Debug.FreeBuilding = true;
            sim.PlaceChargingStation(sim.BaseTileId, 0); sim.PlacePanel(sim.BaseTileId, 1, 0.35, Math.PI); sim.PlaceBattery(sim.BaseTileId, 2); sim.WireAllBuildings();
            sim.Materials.Add(KardashevAscent.Simulation.Resources.Material.Rock, 5000.0);
            sim.Tick(0.5);
            int far = Enumerable.Range(0, sim.TileCount).Where(q => !sim.GetTile(q).IsWater && q != sim.BaseTileId && sim.IsOpenGround(q) && sim.Routes != null && sim.Routes.HoursBetween(sim.BaseTileId, q) > 10.0 && sim.Routes.HoursBetween(sim.BaseTileId, q) < 40.0).OrderBy(q => sim.Routes.HoursBetween(sim.BaseTileId, q)).First();
            sim.SetStockTarget(far, KardashevAscent.Simulation.Resources.Material.Rock, 600.0);
            for (int h = 0; h < 24 * 6; h++) sim.Tick(1.0);
            foreach (var o in sim.HaulOrders())
            {
                double fits = sim.FeasiblePayloadKg(o.From, o.To, 490.0);
                string why = sim.HaulBlockedReason(o.Id);
                if (why != null && why.Contains("chain of legs")) Assert.Less(fits, PlanetSimulation.MinHaulLoadKg + 1e-6, $"haul {o.Id} of {o.Kg:0} kg is blocked although {fits:0} kg fits now");
            }
        }

        [Test]
        public void AMineOrderWhoseOreCannotBeHauledHome_IsAcceptedWithAWarning_AndALogEntry()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, WeatherEnabled = false };
            sim.Debug.FreeBuilding = true;
            sim.PlaceChargingStation(sim.BaseTileId, 0); sim.PlacePanel(sim.BaseTileId, 1, 0.35, Math.PI); sim.PlaceBattery(sim.BaseTileId, 2); sim.WireAllBuildings();
            sim.DebugSurveyAll();
            sim.Tick(0.5);
            var iron = KardashevAscent.Simulation.Resources.Material.Iron;
            Assert.IsNull(sim.MiningWarning(sim.BaseTileId, iron), "the lander tile uses the colony stock");
            int far = Enumerable.Range(0, sim.TileCount).Where(q => !sim.GetTile(q).IsWater && q != sim.BaseTileId && sim.IsOpenGround(q) && sim.Deposits.GradeOf(q, iron) > 0.0 && sim.Routes != null && sim.Routes.HoursBetween(sim.BaseTileId, q) > 40.0 && !double.IsInfinity(sim.Routes.HoursBetween(sim.BaseTileId, q))).OrderBy(q => sim.Routes.HoursBetween(sim.BaseTileId, q)).First();
            double fits = sim.FeasiblePayloadKg(far, sim.BaseTileId, PlanetSimulation.BasePayloadKg);
            string warning = sim.MiningWarning(far, iron);
            Assert.AreEqual(fits <= 0.0, warning != null, "a warning exactly when not even a minimum load can be hauled home");
            if (warning != null)
            {
                StringAssert.Contains("No haul route home", warning);
                Assert.IsTrue(sim.OrderMining(far, iron), "the order is still accepted");
                Assert.IsTrue(sim.OperationsLog.Any(o => o.Quantity == "Mining warning"));
            }
        }

        [Test, Explicit("where is anorthosite on the Mars-like seed")]
        public void PrintAnorthosite()
        {
            double au = SolarConstants.AstronomicalUnit, lum = SolarConstants.SolarLuminosity;
            var cold = new PlanetSolarParams(lum, 1.524 * au, 0.0934, 25.19 * Math.PI / 180.0, 336.0 * Math.PI / 180.0, 24.66, 686.98 * 24.0, 0.25, 0.3, -60.0);
            var sim = new PlanetSimulation(Sphere, Surface, cold) { LogisticsEnabled = true };
            var an = KardashevAscent.Simulation.Resources.Material.Anorthosite;
            var tiles = Enumerable.Range(0, sim.TileCount).Where(q => sim.Deposits.GradeOf(q, an) > 0.0).OrderBy(q => sim.Routes.HoursBetween(sim.BaseTileId, q)).Take(5).ToList();
            Assert.Fail("\nnearest anorthosite: " + string.Join(" | ", tiles.Select(q => $"tile {q} {sim.Routes.HoursBetween(sim.BaseTileId, q):0.0} h grade {sim.Deposits.GradeOf(q, an):0.00} terrain {sim.GetTile(q).Terrain}")) + $" ; rock grade at base {sim.Deposits.GradeOf(sim.BaseTileId, KardashevAscent.Simulation.Resources.Material.Rock):0.00}");
        }

        [Test]
        public void ARescueThatNeverFinishes_IsEndedAfterItsMaximum_AndTheHelperIsReleased()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { WeatherEnabled = false };
            sim.Debug.FreeBuilding = true;
            sim.PlaceChargingStation(sim.BaseTileId, 0); sim.PlacePanel(sim.BaseTileId, 1, 0.35, Math.PI); sim.WireAllBuildings();
            sim.Tick(0.5);
            var s = sim.Workforce.Robots[0]; var h = sim.Workforce.Robots[1];
            int shelter = Enumerable.Range(0, sim.TileCount).First(q => !sim.GetTile(q).IsWater && q != sim.BaseTileId && System.Array.IndexOf(Sphere.Neighbors[sim.BaseTileId], q) < 0);
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var list = (System.Collections.Generic.List<RescueOrder>)typeof(PlanetSimulation).GetField("rescues", flags).GetValue(sim);
            list.Add(new RescueOrder { Id = 99, StrandedId = s.Id, RescuerId = h.Id, Stage = 2, Shelter = shelter, Method = RescueMethod.Tow, DeadlineHours = double.PositiveInfinity });
            for (int i = 0; i < (int)PlanetSimulation.RescueMaxHours + 10; i++) sim.Tick(1.0);
            Assert.AreEqual(0, list.Count, "the order ends after its maximum: no helper is re-sent for ever");
            Assert.IsFalse(h.ManualTarget.HasValue && h.IsTravelling && sim.TimeHours > PlanetSimulation.RescueMaxHours + 20, "the helper is released");
        }

        [Test]
        public void ARobotWithAFractionOfAWattHourLeft_FarFromACharger_IsStranded_SoARescueCanBeAsked()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { WeatherEnabled = false };
            sim.Debug.FreeBuilding = true;
            sim.PlaceChargingStation(sim.BaseTileId, 0); sim.PlacePanel(sim.BaseTileId, 1, 0.35, Math.PI); sim.WireAllBuildings();
            int far = Enumerable.Range(0, sim.TileCount).First(q => !sim.GetTile(q).IsWater && q != sim.BaseTileId && System.Array.IndexOf(Sphere.Neighbors[sim.BaseTileId], q) < 0);
            var r = sim.Workforce.AddRobot(RobotKind.General, far);
            r.Battery.Draw(r.Battery.UsableWh - 0.3, 1.0);
            sim.Tick(0.1);
            Assert.Less(r.Battery.UsableWh, 5.0);
            Assert.IsTrue(r.IsStranded, "a robot with 0.3 Wh cannot drive: it is stranded, not 'travelling'");
        }

        [Test]
        public void ARobotThatNeedsMaintenanceButHasNoChargeToDriveToTheWorkshop_ChargesFirst_AndDoesNotSitOnTheRoad()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { WeatherEnabled = false };
            sim.Debug.FreeBuilding = true;
            sim.PlaceChargingStation(sim.BaseTileId, 0); sim.PlacePanel(sim.BaseTileId, 1, 0.35, Math.PI); sim.PlaceWorkshop(sim.BaseTileId, 3); sim.WireAllBuildings();
            sim.Tick(0.5);
            int far = Enumerable.Range(0, sim.TileCount).First(q => !sim.GetTile(q).IsWater && q != sim.BaseTileId && System.Array.IndexOf(Sphere.Neighbors[sim.BaseTileId], q) < 0 && sim.Routes != null && sim.Routes.HoursBetween(sim.BaseTileId, q) < 12.0);
            var r = sim.Workforce.AddRobot(RobotKind.General, far);
            r.Condition = 0.1;   // wants maintenance
            r.Battery.Draw(r.Battery.UsableWh - 3.0, 1.0);
            for (int h = 0; h < 12; h++) sim.Tick(1.0);
            Assert.IsFalse(r.Activity == RobotActivity.Maintenance && r.IsTravelling && r.Battery.UsableWh < 5.0, "it must not set out for the workshop on an empty battery");
        }

        [Test]
        public void AMineWhoseStoreIsFull_Pauses_WithTheReasonInTheLog_AndResumesWhenThereIsRoom()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, WeatherEnabled = false, MinePushEnabled = false };
            sim.Debug.FreeBuilding = true;
            var li = KardashevAscent.Simulation.Resources.Material.Lithium;
            int t = sim.BaseTileId;
            int tile = Enumerable.Range(0, sim.TileCount).First(q => !sim.GetTile(q).IsWater && sim.Deposits.GradeOf(q, li) > 0.0 && q != t && sim.IsOpenGround(q) && sim.Routes.HoursBetween(t, q) < 12.0);
            sim.DebugSurveyAll(); sim.PlaceChargingStation(t, 0); sim.PlacePanel(t, 1, 0.35, Math.PI); sim.PlaceBattery(t, 2); sim.WireAllBuildings();
            Assert.IsTrue(sim.PlaceStorage(sim.StoreFor(li), tile, 5)); sim.PlaceChargingStation(tile, 6); sim.PlacePanel(tile, 7, 0.35, Math.PI);
            Assert.IsTrue(sim.OrderMining(tile, li));
            for (int h = 0; h < 900 && sim.RoomAt(tile, li) > 1e-9; h++) sim.Tick(1.0);
            Assert.AreEqual(0.0, sim.RoomAt(tile, li), 1e-6, "the store filled");
            for (int h = 0; h < 6; h++) sim.Tick(1.0);
            Assert.IsFalse(sim.Workforce.Tasks.Open.Any(q => q.Task.Kind == KardashevAscent.Simulation.Robots.TaskKind.Mine && q.Task.Tile == tile), "no mine task is open while the store is full");
            Assert.IsTrue(sim.OperationsLog.Any(o => o.Quantity == "Mine paused" && o.Text.Contains("Store full at tile")));
            double mined = sim.Deposits.MinedKg(tile, li);
            for (int h = 0; h < 24; h++) sim.Tick(1.0);
            Assert.AreEqual(mined, sim.Deposits.MinedKg(tile, li), 1e-6, "nothing is mined while it is paused");
        }

        [Test]
        public void ALoadedHaulOnAColdWorld_IsOnlyDispatchedWhenTheBatteryCoversTheWholeFirstSegment()
        {
            var cold = new PlanetSolarParams(SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit * 1.524, 0.0934, 25.19 * Math.PI / 180.0, 336.0 * Math.PI / 180.0, 24.66, 686.98 * 24.0, 0.25, 0.3, -60.0);
            var sim = new PlanetSimulation(Sphere, Surface, cold) { LogisticsEnabled = true };
            sim.Debug.FreeBuilding = true;
            sim.PlaceChargingStation(sim.BaseTileId, 0); sim.PlacePanel(sim.BaseTileId, 1, 0.35, Math.PI); sim.PlaceBattery(sim.BaseTileId, 2); sim.WireAllBuildings();
            sim.Debug.FreeBuilding = false;
            sim.Tick(0.5);
            var rock = KardashevAscent.Simulation.Resources.Material.Rock;
            sim.Materials.Add(rock, 3000.0);
            int far = Enumerable.Range(0, sim.TileCount).Where(q => !sim.GetTile(q).IsWater && q != sim.BaseTileId && sim.IsOpenGround(q) && sim.Routes.HoursBetween(sim.BaseTileId, q) > 6.0 && sim.Routes.HoursBetween(sim.BaseTileId, q) < 14.0).OrderBy(q => sim.Routes.HoursBetween(sim.BaseTileId, q)).First();
            foreach (var r in sim.Workforce.Robots) r.Battery.Draw(r.Battery.UsableWh * 0.6, 1.0);   // low charge
            sim.SetStockTarget(far, rock, 400.0);
            int dispatched = 0;
            for (int h = 0; h < 96; h++)
            {
                sim.Tick(0.5);
                foreach (var r in sim.Workforce.Robots)
                    if (r.Task.HasValue && r.Task.Value.Kind == KardashevAscent.Simulation.Robots.TaskKind.Haul && r.Task.Value.Slot % 2 == 0 && !r.IsTravelling)
                    {
                        var need = sim.Workforce.HaulSegmentNeed(r, r.Task.Value);
                        if (!need.HasValue) continue;
                        dispatched++;
                        double lock_ = r.Battery.CapacityWh * Math.Max(0.0, r.Battery.ColdFactor - KardashevAscent.Simulation.Robots.RobotBattery.ColdCapacityFactor(need.Value.MinC));
                        double reserve = KardashevAscent.Simulation.Robots.RobotSpecs.ReturnToChargeFraction * r.Battery.CapacityWh * KardashevAscent.Simulation.Robots.RobotBattery.ColdCapacityFactor(need.Value.MinC);
                        Assert.GreaterOrEqual(r.Battery.UsableWh - lock_ - reserve, need.Value.Wh * 0.99, "a robot takes a loaded haul only with enough battery for the whole first segment");
                    }
            }
            Assert.Greater(sim.Workforce.Robots.Count(r => r.Battery.StateOfCharge > 0.0), 0);
            Assert.AreEqual(0, sim.RobotsDestroyed, "nobody is sent out to die");
        }

        [Test]
        public void AMineWhoseStoreHoldsAFullLoad_GetsAHaulHome_EvenWithNoStockTarget()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, WeatherEnabled = false };
            sim.Debug.FreeBuilding = true;
            var li = KardashevAscent.Simulation.Resources.Material.Lithium;
            int t = sim.BaseTileId;
            int tile = Enumerable.Range(0, sim.TileCount).First(q => !sim.GetTile(q).IsWater && sim.Deposits.GradeOf(q, li) > 0.0 && q != t && sim.IsOpenGround(q) && sim.Routes.HoursBetween(t, q) < 12.0);
            sim.DebugSurveyAll(); sim.PlaceChargingStation(t, 0); sim.PlacePanel(t, 1, 0.35, Math.PI); sim.PlaceBattery(t, 2); sim.WireAllBuildings();
            Assert.IsTrue(sim.PlaceStorage(sim.StoreFor(li), tile, 5)); sim.PlaceChargingStation(tile, 6); sim.PlacePanel(tile, 7, 0.35, Math.PI); sim.WireAllBuildings();
            double start = sim.KgAt(t, li);
            Assert.IsTrue(sim.OrderMining(tile, li));
            bool hauled = false;
            for (int h = 0; h < 1500 && !hauled; h++) { sim.Tick(1.0); hauled = sim.HaulOrders().Any(o => o.Material == li && o.From == tile && o.To == t) || sim.KgAt(t, li) > start + 1e-6; }
            Assert.IsTrue(hauled, "no stock target at the base, yet the mine's output is hauled home once it makes a load");
        }

        [Test]
        public void ManySitesAtOneDestination_AreServedByLoadsAsBigAsThePayload_NotOneHaulPerSite()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, WeatherEnabled = false };
            sim.Debug.FreeBuilding = true;
            sim.PlaceChargingStation(sim.BaseTileId, 0); sim.PlacePanel(sim.BaseTileId, 1, 0.35, Math.PI); sim.PlaceBattery(sim.BaseTileId, 2); sim.WireAllBuildings();
            sim.Debug.FreeBuilding = false;
            sim.Materials.Add(KardashevAscent.Simulation.Resources.Material.Iron, 20000.0);
            int near = Sphere.Neighbors[sim.BaseTileId].First(q => !sim.GetTile(q).IsWater && sim.IsOpenGround(q));
            int sites = 0;
            for (int s2 = 0; s2 < 19; s2++) if (sim.PlaceBattery(near, s2)) sites++;
            Assert.GreaterOrEqual(sites, 8);
            sim.Tick(0.1);
            var fe = KardashevAscent.Simulation.Resources.Material.Iron;
            var orders = sim.HaulOrders().Where(o => o.Material == fe && o.To == near).ToList();
            double total = orders.Sum(o => o.Kg);
            Assert.LessOrEqual(orders.Count, 4, "at most the per-destination limit, not one per site");
            Assert.GreaterOrEqual(total, Math.Min(PlanetSimulation.BasePayloadKg, 0.9 * orders.Count * PlanetSimulation.BasePayloadKg) * 0.5, "loads are as big as the payload allows");
        }

        static double LegShare(double airC, out int stopTile)
        {
            var planet = new PlanetSolarParams(SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0, 282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, airC);
            var sim = new PlanetSimulation(Sphere, Surface, planet) { LogisticsEnabled = true, WeatherEnabled = false, DiurnalTemperature = false };
            sim.Debug.FreeBuilding = true;
            sim.PlaceChargingStation(sim.BaseTileId, 0); sim.PlacePanel(sim.BaseTileId, 1, 0.35, Math.PI); sim.PlaceBattery(sim.BaseTileId, 2); sim.WireAllBuildings();
            sim.Tick(0.5);
            int far = Enumerable.Range(0, sim.TileCount).Where(q => !sim.GetTile(q).IsWater && q != sim.BaseTileId && sim.IsOpenGround(q) && sim.Routes.HoursBetween(sim.BaseTileId, q) > 8.0 && sim.Routes.HoursBetween(sim.BaseTileId, q) < 20.0).OrderBy(q => sim.Routes.HoursBetween(sim.BaseTileId, q)).First();
            sim.PlaceChargingStation(far, 0); sim.PlacePanel(far, 1, 0.35, Math.PI); sim.WireAllBuildings();
            sim.Debug.FreeBuilding = false;
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var book = typeof(PlanetSimulation).GetField("haulBook", flags).GetValue(sim);
            var add = book.GetType().GetMethod("Add");
            var order = (KardashevAscent.Simulation.Logistics.HaulOrder)add.Invoke(book, new object[] { far, sim.BaseTileId, KardashevAscent.Simulation.Resources.Material.Rock, 300.0 });
            var r = sim.Workforce.Robots[0];
            order.Stage = 1; order.RobotId = r.Id; order.Stops = new System.Collections.Generic.List<int> { far };
            r.Tile = far;
            stopTile = far;
            return (double)typeof(PlanetSimulation).GetMethod("LegChargeShareFor", flags).Invoke(sim, new object[] { r });
        }

        [Test]
        public void AStopWithNoCharger_AsksNoCharge_TheChargerBeforeItCountsTheWayThrough()
        {
            // Viridia bot 2026-12-05: a loaded robot checked its next leg at a shelter stop with no charger, drove back to the charger before it, filled up, reached the
            // shelter short again, and did that for a year. The check is now made at the charger and counts the whole way on to the next charger or the drop-off.
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, WeatherEnabled = false, DiurnalTemperature = false };
            sim.Debug.FreeBuilding = true;
            sim.PlaceChargingStation(sim.BaseTileId, 0); sim.PlacePanel(sim.BaseTileId, 1, 0.35, Math.PI); sim.PlaceBattery(sim.BaseTileId, 2); sim.WireAllBuildings();
            sim.Tick(0.5);
            int far = Enumerable.Range(0, sim.TileCount).Where(q => !sim.GetTile(q).IsWater && q != sim.BaseTileId && sim.IsOpenGround(q) && sim.Routes.HoursBetween(sim.BaseTileId, q) > 8.0 && sim.Routes.HoursBetween(sim.BaseTileId, q) < 20.0).OrderBy(q => sim.Routes.HoursBetween(sim.BaseTileId, q)).First();
            sim.PlaceChargingStation(far, 0); sim.PlacePanel(far, 1, 0.35, Math.PI); sim.WireAllBuildings();
            sim.Debug.FreeBuilding = false;
            sim.Tick(0.1);
            int mid = Sphere.Neighbors[far].Where(q => !sim.GetTile(q).IsWater && q != sim.BaseTileId && !double.IsInfinity(sim.Routes.HoursBetween(q, sim.BaseTileId)))
                                           .OrderBy(q => sim.Routes.HoursBetween(q, sim.BaseTileId)).First();   // the next stop on, with no charger
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var book = typeof(PlanetSimulation).GetField("haulBook", flags).GetValue(sim);
            var order = (KardashevAscent.Simulation.Logistics.HaulOrder)book.GetType().GetMethod("Add").Invoke(book, new object[] { far, sim.BaseTileId, KardashevAscent.Simulation.Resources.Material.Rock, 300.0 });
            var r = sim.Workforce.Robots[0];
            order.Stage = 1; order.RobotId = r.Id;
            double Share(int at, params int[] stops) { order.Stops = new System.Collections.Generic.List<int>(stops); r.Tile = at; return (double)typeof(PlanetSimulation).GetMethod("LegChargeShareFor", flags).Invoke(sim, new object[] { r }); }
            double direct = Share(far, far), through = Share(far, far, mid), atShelter = Share(mid, far, mid);
            Assert.Greater(direct, 0.0, "the leg home from the far charger asks for charge");
            Assert.AreEqual(0.0, atShelter, 1e-12, "no charge is asked where the robot cannot charge");
            Assert.GreaterOrEqual(through, direct * 0.95, $"at the charger it counts the way through the shelter to the drop, not only to the shelter (direct {direct:0.000}, through {through:0.000})");
        }

        [Test]
        public void ALoadedRobot_DrivesThroughTheChargersItsHaulWasPlannedThrough()
        {
            // Found 2027-01-02 (Mars, tile 1011): the plan's stops were checked but never driven. The robots took the quickest way past them, turned back for charge halfway and set out again for ever.
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, WeatherEnabled = false, DiurnalTemperature = false };
            sim.Debug.FreeBuilding = true;
            sim.PlaceChargingStation(sim.BaseTileId, 0); sim.PlacePanel(sim.BaseTileId, 1, 0.35, Math.PI); sim.PlaceBattery(sim.BaseTileId, 2); sim.WireAllBuildings();
            sim.Debug.FreeBuilding = false;
            sim.Tick(0.1);
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var r = sim.Workforce.Robots[0];
            int home = sim.BaseTileId;
            var ways = sim.Workforce.Movement.RoutesFor(r);
            int far = Enumerable.Range(0, sim.TileCount).First(q => ways.Route(home, q) is System.Collections.Generic.List<int> w && w.Count == 2);
            int mid = Sphere.Neighbors[home].First(q => ways.Route(home, q) != null && ways.Route(q, far) != null && !ways.Route(home, far).Contains(q));
            var book = typeof(PlanetSimulation).GetField("haulBook", flags).GetValue(sim);
            var order = (KardashevAscent.Simulation.Logistics.HaulOrder)book.GetType().GetMethod("Add").Invoke(book, new object[] { home, far, KardashevAscent.Simulation.Resources.Material.Rock, 100.0 });
            order.Stage = 1; order.RobotId = r.Id;
            System.Collections.Generic.List<int> Drive(int at, int from, params int[] stops)
            {
                order.FromTile = from; order.Stops = new System.Collections.Generic.List<int>(stops);
                r.Activity = RobotActivity.None; r.Tile = at; r.Route.Clear(); r.Task = new WorkTask(TaskKind.Haul, far, 0);
                typeof(Workforce).GetMethod("Head", flags).Invoke(sim.Workforce, new object[] { r, far });
                return new System.Collections.Generic.List<int>(r.Route);
            }
            var planned = Drive(home, home, mid);
            CollectionAssert.Contains(planned, mid, "it calls at the planned charger");
            Assert.AreEqual(far, planned[planned.Count - 1], "and ends at the drop");
            CollectionAssert.DoesNotContain(Drive(mid, home, mid), mid, "a stop it stands at is behind it");
            CollectionAssert.AreEqual(ways.Route(home, far), Drive(home, home), "with no stops it drives the quickest way");
            Drive(home, mid);   // charging off the plan, as in saves from before this change
            Assert.AreEqual(home, order.Stops[0], "a charger off the plan becomes the first stop of a new plan");
        }

        [Test]
        public void ARobotThatLoadedAtACharger_ChargesForTheLegWithEverythingAboard_AndWaitsForPower()
        {
            // Found 2027-01-02 (Mars, base 2697): the charge was checked for the load a robot was sent for, other loads were added, and it left too low: it turned back one tile out, again and again.
            // With no spare power it left the charger early as well.
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, WeatherEnabled = false, DiurnalTemperature = false };
            sim.Debug.FreeBuilding = true;
            sim.PlaceChargingStation(sim.BaseTileId, 0); sim.PlacePanel(sim.BaseTileId, 1, 0.35, Math.PI); sim.PlaceBattery(sim.BaseTileId, 2); sim.WireAllBuildings();
            sim.Debug.FreeBuilding = false;
            var rock = KardashevAscent.Simulation.Resources.Material.Rock;
            sim.Materials.Add(rock, 400.0);
            sim.Tick(0.1);
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            Robot r = sim.Workforce.Robots[0];
            int home = sim.BaseTileId;
            int near = Sphere.Neighbors[home].First(q => sim.Routes.Route(home, q) != null);
            var book = typeof(PlanetSimulation).GetField("haulBook", flags).GetValue(sim);
            var order = (KardashevAscent.Simulation.Logistics.HaulOrder)book.GetType().GetMethod("Add").Invoke(book, new object[] { home, near, rock, 400.0 });
            order.Stage = 1; order.RobotId = r.Id;
            var inventories = typeof(PlanetSimulation).GetField("inventories", flags).GetValue(sim);
            inventories.GetType().GetMethod("Move").Invoke(inventories, new object[] { KardashevAscent.Simulation.Logistics.PlaceId.Depot(home), KardashevAscent.Simulation.Logistics.PlaceId.Cargo(r.Id), rock, 400.0 });
            void Loaded(int at, double charge)
            {
                r.Activity = RobotActivity.None; r.Facility = null; r.Task = null; r.Route.Clear(); r.Tile = at; r.LegChargeShare = 0.0; r.Battery = new RobotBattery(r.Battery.CapacityWh, charge);
                typeof(PlanetSimulation).GetMethod("ChargeForFirstLeg", flags).Invoke(sim, new object[] { order, r });
            }
            Loaded(home, 1.0);
            Assert.AreEqual(0.0, r.LegChargeShare, "charged enough: it goes at once");
            Loaded(home, 0.21);
            Assert.Greater(r.LegChargeShare, 0.21, "it charges for the leg first");
            Assert.IsTrue(r.NeedsCharge);
            double leg = r.LegChargeShare;
            // a haul too long for one battery, staged through a charger next door: the first leg is checked, not the whole way (which never fits, so nothing was asked)
            sim.Debug.FreeBuilding = true;
            sim.PlaceChargingStation(near, 0); sim.PlacePanel(near, 1, 0.35, Math.PI); sim.PlaceBattery(near, 2); sim.WireAllBuildings();
            sim.Debug.FreeBuilding = false;
            sim.Tick(0.1);
            order.ToTile = Enumerable.Range(0, Sphere.TileCount).Where(q => sim.Routes.Route(near, q) != null).OrderByDescending(q => sim.Routes.HoursBetween(near, q)).First();
            order.Stops = new System.Collections.Generic.List<int> { near };
            Loaded(home, 0.21);
            Assert.AreEqual(leg, r.LegChargeShare, 0.2, "the first leg of a staged haul is checked");
            Assert.Greater(r.LegChargeShare, 0.21);
            order.ToTile = near; order.Stops.Clear();
            bool StaysWithNoSparePower(double share)
            {
                r.Activity = RobotActivity.Charging; r.Facility = (home, 0); r.LastChargeW = 0.0; r.ChargedBefore = true; r.LegChargeShare = share; r.Task = null; r.Route.Clear();
                sim.Upkeep.Plan(sim.Workforce, sim.RobotFacilities(), 0.01, sim.Workforce.Movement);
                return r.Activity == RobotActivity.Charging;
            }
            Assert.IsTrue(StaysWithNoSparePower(leg), "it waits for the charge its loaded leg needs");
            r.LegChargeShare = 0.0;
            Assert.IsFalse(StaysWithNoSparePower(0.0), "a robot with no such leg goes back to work, as before");
        }

        [Test]
        public void ARobotNearTheNextChargerOnItsRoute_DrivesOn_InsteadOfTurningBack()
        {
            // Found 2027-01-02 (Mars, base 2697): one hour short of the next charger a robot turned back to the one it had left, because only the way back counted in the charge it keeps.
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, WeatherEnabled = false, DiurnalTemperature = false };
            sim.Debug.FreeBuilding = true;
            int home = sim.BaseTileId;
            var line = new System.Collections.Generic.List<int> { home };
            while (line.Count < 4) line.Add(Sphere.Neighbors[line[line.Count - 1]].First(q => !line.Contains(q) && sim.Routes.Route(line[line.Count - 1], q) != null && !Sphere.Neighbors[q].Any(z => z != line[line.Count - 1] && line.Contains(z))));
            sim.PlaceChargingStation(home, 0); sim.PlacePanel(home, 1, 0.35, Math.PI); sim.PlaceBattery(home, 2);
            sim.PlaceChargingStation(line[3], 0); sim.PlacePanel(line[3], 1, 0.35, Math.PI); sim.PlaceBattery(line[3], 2);
            sim.WireAllBuildings();
            sim.Debug.FreeBuilding = false;
            sim.Tick(0.1);
            Robot r = sim.Workforce.Robots[0];
            Assert.AreEqual(0.0, sim.Workforce.Movement.HoursToChargerFor(r)[line[3]], 1e-9, "the far charger counts");
            void At(double part, params int[] route)
            {
                r.Activity = RobotActivity.None; r.Facility = null; r.Task = null; r.Tile = line[2]; r.Route.Clear(); r.Route.AddRange(route); r.HopProgress = part;
                sim.Upkeep.Plan(sim.Workforce, sim.RobotFacilities(), 0.01, sim.Workforce.Movement);
            }
            At(0.0, line[3]);
            double start = r.ReserveFraction;
            At(0.9, line[3]);
            double near = r.ReserveFraction;
            At(0.9, line[1]);
            double away = r.ReserveFraction;
            Assert.Greater(start, 0.0);
            Assert.AreEqual(0.1 * start, near, 0.02 * start, "the nearer the next charger, the less charge it must keep");
            Assert.Greater(away, near, "with no charger on the route it keeps the whole way back");
        }

        [Test]
        public void ARobotWithASmallerBattery_GetsItsOwnPlanThroughTheChargers()
        {
            // Found 2027-01-02 (Mars, base 4310): one plan for the biggest battery of the colony sent sodium robots on direct legs they could not drive; they turned back halfway, for ever.
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, WeatherEnabled = false, DiurnalTemperature = false };
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            int home = sim.BaseTileId;
            sim.Tick(0.1);
            Robot big = sim.Workforce.Robots[0], small = sim.Workforce.AddRobot(RobotKind.General, home);
            var ways = sim.Workforce.Movement.RoutesFor(big);
            int far = Enumerable.Range(0, sim.TileCount).First(q => ways.Route(home, q) is System.Collections.Generic.List<int> w && w.Count == 2);
            int mid = Sphere.Neighbors[home].First(q => ways.Route(home, q) != null && ways.Route(q, far) != null && !ways.Route(home, far).Contains(q) && !sim.GetTile(q).IsWater && sim.IsOpenGround(q));
            sim.Debug.FreeBuilding = true;
            sim.PlaceChargingStation(home, 0); sim.PlacePanel(home, 1, 0.35, Math.PI); sim.PlaceBattery(home, 2);
            Assert.IsTrue(sim.PlaceChargingStation(mid, 0)); sim.WireAllBuildings();
            sim.Debug.FreeBuilding = false;
            sim.Tick(0.1);
            double kg = 100.0, tooSmall = 0.0;
            foreach (Robot r in sim.Workforce.Robots) r.Battery = new RobotBattery(20000.0);
            for (double wh = 20000.0; wh > 200.0 && tooSmall == 0.0; wh *= 0.93)
            {
                small.Battery = new RobotBattery(wh);
                typeof(PlanetSimulation).GetField("ownHaulPlanCache", flags).FieldType.GetMethod("Clear").Invoke(typeof(PlanetSimulation).GetField("ownHaulPlanCache", flags).GetValue(sim), null);
                var p = sim.PlanHaulFor(small, home, far, kg);
                if (p.Feasible && p.Stops.Contains(mid)) tooSmall = wh;
            }
            Assert.Greater(tooSmall, 0.0, "some battery can only make it through the charger");
            CollectionAssert.IsEmpty(sim.PlanHaul(home, far, kg).Stops, "the colony's biggest battery drives direct");
            CollectionAssert.IsEmpty(sim.PlanHaulFor(big, home, far, kg).Stops);
            // a direct plan already in the book (an older save) is made again when the small robot sets out
            var book = typeof(PlanetSimulation).GetField("haulBook", flags).GetValue(sim);
            var order = (KardashevAscent.Simulation.Logistics.HaulOrder)book.GetType().GetMethod("Add").Invoke(book, new object[] { home, far, KardashevAscent.Simulation.Resources.Material.Rock, kg });
            order.Stage = 1; order.RobotId = small.Id; order.Stops = new System.Collections.Generic.List<int>();
            sim.Materials.Add(KardashevAscent.Simulation.Resources.Material.Rock, kg);
            var inventories = typeof(PlanetSimulation).GetField("inventories", flags).GetValue(sim);
            inventories.GetType().GetMethod("Move").Invoke(inventories, new object[] { KardashevAscent.Simulation.Logistics.PlaceId.Depot(home), KardashevAscent.Simulation.Logistics.PlaceId.Cargo(small.Id), KardashevAscent.Simulation.Resources.Material.Rock, kg });
            small.Activity = RobotActivity.None; small.Tile = home; small.Route.Clear(); small.Task = new WorkTask(TaskKind.Haul, far, 0);
            typeof(Workforce).GetMethod("Head", flags).Invoke(sim.Workforce, new object[] { small, far });
            CollectionAssert.Contains(small.Route, mid, "it drives through the charger");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ALoadedRobotGoingBackToTheSameChargerThreeTimes_GivesTheHaulUp_AndTheLogSaysWhy(bool roomWhereItStands)
        {
            // Loop guard (2026-12-05): whatever makes a loaded robot go back to the same charger again and again without getting further, the third time it leaves the load
            // where it stands, the haul is planned again, and the operations log names the robot, the tile and the reason. Mass is kept. With no room where it stands it keeps
            // the load and the haul is planned again from its tile: nothing is put where the robot is not.
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true, WeatherEnabled = false, DiurnalTemperature = false };
            sim.Debug.FreeBuilding = true;
            sim.PlaceChargingStation(sim.BaseTileId, 0); sim.PlacePanel(sim.BaseTileId, 1, 0.35, Math.PI); sim.PlaceBattery(sim.BaseTileId, 2); sim.WireAllBuildings();
            sim.Debug.FreeBuilding = false;
            var rock = KardashevAscent.Simulation.Resources.Material.Rock;
            sim.Materials.Add(rock, 300.0);
            sim.Tick(0.1);
            int near = Sphere.Neighbors[sim.BaseTileId].First(q => !sim.GetTile(q).IsWater && sim.IsOpenGround(q));
            int dest = Enumerable.Range(0, sim.TileCount).First(q => !sim.GetTile(q).IsWater && q != sim.BaseTileId && q != near && sim.IsOpenGround(q) && !Sphere.Neighbors[sim.BaseTileId].Contains(q));
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var book = typeof(PlanetSimulation).GetField("haulBook", flags).GetValue(sim);
            var order = (KardashevAscent.Simulation.Logistics.HaulOrder)book.GetType().GetMethod("Add").Invoke(book, new object[] { sim.BaseTileId, dest, rock, 100.0 });
            var r = sim.Workforce.Robots[0];
            var inv = (KardashevAscent.Simulation.Logistics.InventoryBook)typeof(PlanetSimulation).GetField("inventories", flags).GetValue(sim);
            var cargo = KardashevAscent.Simulation.Logistics.PlaceId.Cargo(r.Id);
            double loaded = inv.Move(KardashevAscent.Simulation.Logistics.PlaceId.Depot(sim.BaseTileId), cargo, rock, 100.0);
            if (!roomWhereItStands)
            {
                var nearDepot = KardashevAscent.Simulation.Logistics.PlaceId.Depot(near);
                var cap = inv.Capacity;
                inv.Capacity = pl => pl.Equals(nearDepot) ? 0.0 : cap?.Invoke(pl);   // the tile where the robot stands is full
            }
            Assert.AreEqual(100.0, loaded, 1e-9, "the robot carries the load");
            order.Stage = 1; order.RobotId = r.Id;
            double before = sim.KgAt(sim.BaseTileId, rock) + sim.KgAt(near, rock) + loaded;
            int slot = Enumerable.Range(0, sim.SlotCount(sim.BaseTileId)).First(sl => sim.GetBuilding(sim.BaseTileId, sl) == BuildingType.ChargingStation);
            var watch = typeof(PlanetSimulation).GetMethod("WatchHaulLoops", flags);
            for (int trip = 1; trip <= 3; trip++)
            {
                r.Tile = near; r.Activity = RobotActivity.None; r.Facility = null; watch.Invoke(sim, null);   // out on the way, no further than before
                Assert.AreEqual(0, sim.HaulLoopsBroken, "not before the third trip back");
                r.Activity = RobotActivity.Charging; r.Facility = (sim.BaseTileId, slot); watch.Invoke(sim, null);   // and back to the same charger
            }
            Assert.AreEqual(1, sim.HaulLoopsBroken, "the third trip back gives the haul up");
            Assert.IsTrue(sim.OperationsLog.Any(e => e.Text.Contains("went back to the charger at tile " + sim.BaseTileId) && e.Text.Contains(r.Name) && e.Text.Contains("tile " + near)), "the log names the robot, the charger and where the load is");
            if (roomWhereItStands)
            {
                Assert.IsFalse(sim.HaulOrders().Any(o => o.Id == order.Id), "the order left the book: the demand is planned again");
                Assert.AreEqual(100.0, sim.KgAt(near, rock), 1e-6, "the load went down where the robot stood");
                Assert.AreEqual(before, sim.KgAt(sim.BaseTileId, rock) + sim.KgAt(near, rock), 1e-6, "mass kept");
            }
            else
            {
                Assert.AreEqual(near, order.FromTile, "no room where it stands: the haul is planned again from the robot's tile as its source");
                Assert.AreEqual(100.0, inv.MassAt(cargo), 1e-6, "the robot keeps the load: nothing is put where the robot is not");
                Assert.AreEqual(before - 100.0, sim.KgAt(sim.BaseTileId, rock) + sim.KgAt(near, rock), 1e-6, "nothing went to the source or the full tile");
                Assert.IsTrue(sim.OperationsLog.Any(e => e.Text.Contains("no room at tile " + near)), "the log says it kept the load");
            }
        }

        [Test]
        public void BeforeEachLaterLeg_TheNextLegIsCheckedAtTheAirOfThatHour_ColderAirAsksForMoreCharge()
        {
            double mild = LegShare(15.0, out _), cold = LegShare(-60.0, out _);
            TestContext.WriteLine($"charge asked for the next leg: mild {mild:0.00}, cold {cold:0.00}");
            Assert.Greater(mild, 0.2, "a leg of several hours needs more than the reserve");
            Assert.GreaterOrEqual(cold, mild, "the same leg in colder air asks for at least as much (the heater and the cold battery)");
        }
        [Test]
        public void WhenTheWeatherTurnsColder_ALegCostsMore_AndTheForecastAnomalyFadesWithDays()
        {
            var planet = new PlanetSolarParams(SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0, 282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, -40.0);
            var sim = new PlanetSimulation(Sphere, Surface, planet) { LogisticsEnabled = true, WeatherEnabled = true, DiurnalTemperature = false };
            sim.Tick(0.5);
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            int far = Enumerable.Range(0, sim.TileCount).Where(q => !sim.GetTile(q).IsWater && q != sim.BaseTileId && sim.IsOpenGround(q) && sim.Routes.HoursBetween(sim.BaseTileId, q) > 8.0).First();
            var field = typeof(PlanetSimulation).GetField("legAnomalyK", flags);
            double normal = sim.HaulLegCost(sim.BaseTileId, far, 300.0).TotalWh;
            field.SetValue(sim, (Func<int, double, double>)((t, h) => -40.0));
            double colder = sim.HaulLegCost(sim.BaseTileId, far, 300.0).TotalWh;
            field.SetValue(sim, null);
            TestContext.WriteLine($"leg energy: {normal:0} Wh normal, {colder:0} Wh with the air 40 K colder");
            Assert.Greater(colder, normal, "colder air means more heater energy on the same leg");
            var anomaly = typeof(PlanetSimulation).GetMethod("ForecastAnomalyK", flags);
            double a0 = (double)anomaly.Invoke(sim, new object[] { sim.BaseTileId, 0.0 });
            double a3 = (double)anomaly.Invoke(sim, new object[] { sim.BaseTileId, 72.0 });
            double a9 = (double)anomaly.Invoke(sim, new object[] { sim.BaseTileId, 24.0 * 9 });
            Assert.LessOrEqual(Math.Abs(a3), Math.Abs(a0) + 1e-9, "the anomaly fades day by day");
            Assert.AreEqual(0.0, a9, 1e-12, "no forecast beyond its range");
        }
        [Test]
        public void AHighVoltageLine_IsBilledInAluminium_WhenTheCopperIsOut()
        {
            var planet = new PlanetSolarParams(SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0, 282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 15.0);
            var sim = new PlanetSimulation(Sphere, Surface, planet) { WeatherEnabled = false };
            sim.Debug.UnlockAll = true;
            sim.Materials.Set(KardashevAscent.Simulation.Resources.Material.Copper, 0.0);
            sim.Materials.Set(KardashevAscent.Simulation.Resources.Material.Aluminium, 1000.0);
            int next = Sphere.Neighbors[sim.BaseTileId].First(n => !sim.GetTile(n).IsWater && sim.IsOpenGround(n));
            Assert.IsTrue(sim.PlaceWire(sim.BaseTileId, next, true), sim.WireProblem);
            int slot = Enumerable.Range(0, sim.SlotCount(sim.BaseTileId)).First(sl => sim.GetBuilding(sim.BaseTileId, sl) == BuildingType.HighVoltageLine);
            Assert.AreNotEqual(KardashevAscent.Simulation.Resources.StandIn.None, sim.StandInsAt(sim.BaseTileId, slot) & KardashevAscent.Simulation.Resources.StandIn.AluminiumForCopper, "the high-voltage line's copper is paid in aluminium");
        }
        [Test]
        public void IslandCharging_IsCountedOnceInUsedPower_TheEnergyClosesWithTheIslandInside()
        {
            var (sim, far) = Wired();
            for (int sl = 0; sl < 6; sl++) { sim.PlacePanel(far, sl, 0.35, Math.PI); sim.PlaceBuildingWire(far, sl); }
            Assert.IsTrue(sim.PlaceChargingStation(far, 10));
            sim.PlaceBuildingWire(far, 10);
            var r = sim.Workforce.AddRobot(RobotKind.General, far);
            r.Battery.Draw(r.Battery.UsableWh * 0.9, 1.0);
            double worst = 0.0, islandUse = 0.0;
            for (int h = 0; h < 12; h++)
            {
                sim.Tick(1.0);
                worst = Math.Max(worst, Math.Abs(sim.GenerationW - (sim.KardashevPowerW + sim.CurtailedW + sim.BatteryStoredRateW)));
                islandUse = Math.Max(islandUse, sim.RobotChargingW);
            }
            Assert.Greater(islandUse, 0.0, "the island charger charged the robot");
            Assert.Less(worst, 1.0, "generation (island included) = used + curtailed + stored: the island's charging is counted once, W");
        }
        [Test]
        public void ALineThatCannotCarryTheSolar_RaisesTheLinesTooThinWarning_AfterADay_AndItIsSaved()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { WiredGrid = true, WeatherEnabled = false };
            sim.Debug.FreeBuilding = true;
            int next = Sphere.Neighbors[sim.BaseTileId].First(n => !sim.GetTile(n).IsWater && sim.IsOpenGround(n));
            Assert.IsTrue(sim.PlaceWire(sim.BaseTileId, next, false), sim.WireProblem);
            for (int sl = 0, n = 0; sl < sim.SlotCount(next) && n < 40; sl++) if (sim.PlacePanel(next, sl, 0.35, Math.PI)) { sim.PlaceBuildingWire(next, sl); n++; }
            Assert.IsNull(sim.LinesTooThinWarning(), "no day has passed yet");
            sim.Tick(60.0);
            TestContext.WriteLine($"thin share {sim.ThinLinesShare:0.00}, mean {sim.ThinLinesMeanW / 1e6:0.0} MW: {sim.LinesTooThinWarning()}");
            Assert.Greater(sim.ThinLinesShare, PlanetSimulation.ThinLinesWarnShare);
            string text = sim.LinesTooThinWarning();
            StringAssert.Contains("Lines too thin", text);
            StringAssert.Contains("high-voltage line", text);
            var again = new PlanetSimulation(Sphere, Surface, Earthlike) { WiredGrid = true, WeatherEnabled = false };
            again.RestoreState(sim.CaptureState());
            Assert.AreEqual(sim.ThinLinesShare, again.ThinLinesShare, 1e-12);
            Assert.AreEqual(sim.ThinLinesMeanW, again.ThinLinesMeanW, 1e-6); Assert.AreEqual(sim.ThinLinesTile, again.ThinLinesTile); Assert.AreEqual(next, sim.ThinLinesTile, "the line on that tile is the one that is too thin"); StringAssert.Contains($"tile {next}", text);
        }
        [Test]
        public void TheBotsTrunkUpgrade_OrdersAHighVoltageLineNextToAThinLine_AndMoreSolarGetsThrough()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { WiredGrid = true, WeatherEnabled = false };
            sim.Debug.FreeBuilding = true;
            int next = Sphere.Neighbors[sim.BaseTileId].First(n => !sim.GetTile(n).IsWater && sim.IsOpenGround(n));
            Assert.IsTrue(sim.PlaceWire(sim.BaseTileId, next, false), sim.WireProblem);
            for (int sl = 0, n = 0; sl < sim.SlotCount(next) && n < 40; sl++) if (sim.PlacePanel(next, sl, 0.35, Math.PI)) { sim.PlaceBuildingWire(next, sl); n++; }
            sim.Tick(60.0);
            var st = sim.CaptureState(); st.MilestonesReached = 1;   // milestone 1 reached (a state saved just after it)
            var after1 = new PlanetSimulation(Sphere, Surface, Earthlike) { WiredGrid = true, WeatherEnabled = false };
            after1.RestoreState(st); after1.Debug.FreeBuilding = true; sim = after1;
            var links = sim.WireLinks().ToList();
            TestContext.WriteLine($"guards: milestone level ok, thin tile {sim.ThinLinesTile} (base {sim.BaseTileId}, panels on {next}), thin share {sim.ThinLinesShare:0.00}, plain links {links.Count(l => !l.HighVoltage && l.Built)}, HV links {links.Count(l => l.HighVoltage)}, unlocked {sim.MilestonesReached}");
            double thinBefore = sim.ThinLinesMeanW;
            int ordered = BalanceBot.UpgradeThinLines(sim, sim.BaseTileId, 2);
            TestContext.WriteLine($"ordered {ordered}, wire problem '{sim.WireProblem}', HV links now {sim.WireLinks().Count(l => l.HighVoltage)}");
            Assert.GreaterOrEqual(ordered, 1, "a thin line gets a high-voltage line beside it");
            Assert.IsTrue(sim.WireLinks().Any(l => l.HighVoltage && l.Built), "built (free building: at once)");
            sim.Tick(60.0);
            TestContext.WriteLine($"thin before {thinBefore / 1e6:0.0} MW, after {sim.ThinLinesMeanW / 1e6:0.0} MW");
            Assert.Less(sim.ThinLinesMeanW, thinBefore * 0.2, "the high-voltage line carries what the plain one could not");
        }
    }
}
