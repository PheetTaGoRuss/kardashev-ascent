using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>A part-paid site made with a stand-in is started over with the ore when the stand-in is gone and the ore is back (2026-12-02).</summary>
    public class StandInRestartTests
    {
        double weekBefore;
        [SetUp] public void ShortWait() { weekBefore = PlanetSimulation.StandInRestartAfterHours; PlanetSimulation.StandInRestartAfterHours = 0.0; }
        [TearDown] public void RestoreWait() { PlanetSimulation.StandInRestartAfterHours = weekBefore; }

        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));

        /// <summary>A panel site on an aluminium bill, part paid, then the aluminium is gone and copper is in stock.</summary>
        static (PlanetSimulation Sim, int Slot) PartPaidAluminiumSite(double copperKg)
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { ConstructionTimeEnabled = false };
            sim.Materials.Clear();
            foreach (Material m in Materials.All) sim.Materials.Add(m, 5000.0);
            sim.Materials.Take(Material.Copper, sim.Materials[Material.Copper]);   // no copper: the panel is wired with aluminium
            int slot = Enumerable.Range(0, sim.SlotCount(sim.BaseTileId)).First(s => sim.CanPlace(BuildingType.SolarPanel, sim.BaseTileId, s));
            foreach (var r in sim.Workforce.Robots) sim.Workforce.Pause(r.GroupId);   // no robot pays the site by itself: the test pays it
            Assert.IsTrue(sim.PlacePanel(sim.BaseTileId, slot, 0.35, Math.PI));
            Assert.AreEqual(StandIn.AluminiumForCopper, sim.StandInsAt(sim.BaseTileId, slot) & StandIn.AluminiumForCopper);
            double needAl = sim.Build.RemainingAt(sim.BaseTileId, slot)[Material.Aluminium];
            Assert.Greater(needAl, 0.0, "the panel is wired with aluminium");
            sim.Materials.Take(Material.Aluminium, sim.Materials[Material.Aluminium] - 0.6 * needAl);   // the aluminium runs short at about 60 %
            sim.Build.Pay(sim.Materials, null);
            Assert.Greater(sim.Build.MaterialShare(sim.BaseTileId, slot), 0.3);
            Assert.Less(sim.Build.MaterialShare(sim.BaseTileId, slot), 1.0);
            sim.Materials.Take(Material.Aluminium, sim.Materials[Material.Aluminium]);   // none left
            sim.Materials.Add(Material.Copper, copperKg);
            return (sim, slot);
        }

        static double Total(PlanetSimulation sim, int slot, Material m)
        {
            // what is in stock plus what the site has paid in
            double paid = 0.0;
            foreach (var site in sim.Build.Sites().Where(q => q.Tile == sim.BaseTileId && q.Slot == slot)) paid += site.Bill[m] * site.Share;
            return sim.Materials[m] + paid;
        }

        [Test]
        public void APartPaidAluminiumSite_IsRebilledToCopper_KeepsItsPlace_AndEveryMaterialIsConserved()
        {
            var (sim, slot) = PartPaidAluminiumSite(1000.0);
            int indexBefore = sim.Build.Sites().ToList().FindIndex(q => q.Tile == sim.BaseTileId && q.Slot == slot);
            var before = Materials.All.ToDictionary(m => m, m => Total(sim, slot, m));
            sim.Tick(0.1);
            var site = sim.Build.Sites().First(q => q.Tile == sim.BaseTileId && q.Slot == slot);
            Assert.Greater(site.Bill[Material.Copper], 0.0, "rebilled to copper");
            Assert.AreEqual(0.0, site.Bill[Material.Aluminium], 1e-9);
            Assert.AreEqual(0.0, site.Share, 1e-9, "owed in full");
            Assert.AreEqual(StandIn.None, sim.StandInsAt(sim.BaseTileId, slot) & StandIn.AluminiumForCopper);
            Assert.AreEqual(indexBefore, sim.Build.Sites().ToList().FindIndex(q => q.Tile == sim.BaseTileId && q.Slot == slot), "queue position kept");
            Assert.GreaterOrEqual(sim.StandInRestarts, 1);
            foreach (Material m in Materials.All) Assert.AreEqual(before[m], Total(sim, slot, m), 1e-6, m + " conserved (stock + paid in)");
        }

        [Test]
        public void ARestartedSite_RunsToCompletion_AndTheBuildingExists()
        {
            var (sim, slot) = PartPaidAluminiumSite(1000.0);
            sim.Tick(0.1);
            Assert.GreaterOrEqual(sim.StandInRestarts, 1);
            foreach (var r in sim.Workforce.Robots) sim.Workforce.Resume(r.GroupId);
            for (int h = 0; h < 400 && sim.IsUnderConstruction(sim.BaseTileId, slot); h++) sim.Tick(1.0);
            Assert.IsFalse(sim.IsUnderConstruction(sim.BaseTileId, slot), "the site finished");
            Assert.AreEqual(BuildingType.SolarPanel, sim.GetBuilding(sim.BaseTileId, slot), "and the building exists");
        }

        [Test]
        public void TheRefundedStandIn_IsCountedOnce_InTheColonyStockAndTheTileStockAndTheHaulBook()
        {
            var (sim, slot) = PartPaidAluminiumSite(1000.0);
            sim.LogisticsEnabled = true;
            double alBefore = sim.Materials[Material.Aluminium];
            double paidAl = sim.Build.Sites().First(q => q.Tile == sim.BaseTileId && q.Slot == slot).Bill[Material.Aluminium] * sim.Build.MaterialShare(sim.BaseTileId, slot);
            Assert.Greater(paidAl, 0.0);
            sim.Tick(0.1);
            Assert.GreaterOrEqual(sim.StandInRestarts, 1);
            Assert.AreEqual(alBefore + paidAl, sim.Materials[Material.Aluminium], 1e-6, "the refund is in the colony stock once");
            Assert.AreEqual(sim.Materials[Material.Aluminium], sim.KgAt(sim.BaseTileId, Material.Aluminium), 1e-9, "the base tile stock is the colony stock, not a second copy");
            Assert.AreEqual(0.0, sim.HaulOrders().Where(h => h.Material == Material.Aluminium).Sum(h => h.Kg), 1e-9, "no haul for it");
        }

        [Test]
        public void NoRestart_BeforeTheSiteHasWaitedAWeekWithoutPayment()
        {
            PlanetSimulation.StandInRestartAfterHours = weekBefore;   // the real rule
            var (sim, slot) = PartPaidAluminiumSite(1000.0);
            sim.Tick(24.0);
            Assert.AreEqual(0, sim.StandInRestarts, "a day is not a stuck site");
            sim.Tick(PlanetSimulation.StandInRestartAfterHours);
            Assert.GreaterOrEqual(sim.StandInRestarts, 1, "a week later it is");
        }

        [Test]
        public void NoRestart_WhenTheCopperCannotCoverTheBill()
        {
            var (sim, slot) = PartPaidAluminiumSite(0.5);   // far less copper than the whole bill
            sim.Tick(0.1);
            var site = sim.Build.Sites().First(q => q.Tile == sim.BaseTileId && q.Slot == slot);
            Assert.Greater(site.Bill[Material.Aluminium], 0.0, "still on aluminium");
            Assert.Greater(site.Share, 0.0);
            Assert.AreEqual(0, sim.StandInRestarts);
        }

        [Test]
        public void NoRestart_WhenTheSubstituteStillCoversWhatIsOwed()
        {
            var (sim, slot) = PartPaidAluminiumSite(1000.0);
            sim.Materials.Add(Material.Aluminium, 1000.0);   // plenty of aluminium again
            sim.Tick(0.1);
            var site = sim.Build.Sites().FirstOrDefault(q => q.Tile == sim.BaseTileId && q.Slot == slot);
            Assert.AreEqual(0, sim.StandInRestarts);
        }

        /// <summary>The other way round: a panel site on a copper bill, part paid, then the copper is gone and aluminium is in stock (a share of the whole stand-in amount).</summary>
        static (PlanetSimulation Sim, int Slot, double WholeAl) PartPaidCopperSite(double aluminiumShareOfNeed)
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { ConstructionTimeEnabled = false };
            sim.Materials.Clear();
            foreach (Material m in Materials.All) sim.Materials.Add(m, 5000.0);
            int slot = Enumerable.Range(0, sim.SlotCount(sim.BaseTileId)).First(s => sim.CanPlace(BuildingType.SolarPanel, sim.BaseTileId, s));
            foreach (var r in sim.Workforce.Robots) sim.Workforce.Pause(r.GroupId);
            Assert.IsTrue(sim.PlacePanel(sim.BaseTileId, slot, 0.35, Math.PI));
            double needCu = sim.Build.RemainingAt(sim.BaseTileId, slot)[Material.Copper];
            Assert.Greater(needCu, 0.0, "the panel is wired with copper");
            double wholeAl = sim.StandInNeedKg(sim.BaseTileId, slot, Material.Aluminium);
            Assert.AreEqual(needCu * StandIns.AluminiumPerCopperKg, wholeAl, 1e-9);
            sim.Materials.Take(Material.Copper, sim.Materials[Material.Copper] - 0.6 * needCu);
            sim.Materials.Take(Material.Aluminium, sim.Materials[Material.Aluminium]);
            sim.Build.Pay(sim.Materials, null);
            Assert.Greater(sim.Build.MaterialShare(sim.BaseTileId, slot), 0.3);
            Assert.Less(sim.Build.MaterialShare(sim.BaseTileId, slot), 1.0);
            sim.Materials.Take(Material.Copper, sim.Materials[Material.Copper]);
            sim.Materials.Add(Material.Aluminium, aluminiumShareOfNeed * wholeAl);
            return (sim, slot, wholeAl);
        }

        [Test]
        public void APartPaidCopperSite_IsRebilledToAluminium_KeepsItsPlace_AndEveryMaterialIsConserved()
        {
            var (sim, slot, wholeAl) = PartPaidCopperSite(1.01);
            int indexBefore = sim.Build.Sites().ToList().FindIndex(q => q.Tile == sim.BaseTileId && q.Slot == slot);
            var before = Materials.All.ToDictionary(m => m, m => Total(sim, slot, m));
            sim.Tick(0.1);
            var site = sim.Build.Sites().First(q => q.Tile == sim.BaseTileId && q.Slot == slot);
            Assert.AreEqual(wholeAl, site.Bill[Material.Aluminium], 1e-9, "rebilled to aluminium");
            Assert.AreEqual(0.0, site.Bill[Material.Copper], 1e-9);
            Assert.AreEqual(StandIn.AluminiumForCopper, sim.StandInsAt(sim.BaseTileId, slot) & StandIn.AluminiumForCopper);
            Assert.AreEqual(0.0, sim.StandInNeedKg(sim.BaseTileId, slot, Material.Aluminium), 1e-9, "already uses it");
            Assert.AreEqual(indexBefore, sim.Build.Sites().ToList().FindIndex(q => q.Tile == sim.BaseTileId && q.Slot == slot), "queue position kept");
            Assert.AreEqual(1, sim.StandInRestarts);
            foreach (Material m in Materials.All) Assert.AreEqual(before[m], Total(sim, slot, m), 1e-6, m + " conserved (stock + paid in)");
        }

        [Test]
        public void ACopperSite_Waits_WhenTheStockHasLessThanTheWholeStandInAmount()
        {
            var (sim, slot, _) = PartPaidCopperSite(0.7);
            sim.Tick(0.1);
            Assert.AreEqual(0, sim.StandInRestarts);
            Assert.AreEqual(StandIn.None, sim.StandInsAt(sim.BaseTileId, slot) & StandIn.AluminiumForCopper);
        }

        [Test]
        public void ACopperSite_Waits_AWeekWithoutPaymentFirst()
        {
            PlanetSimulation.StandInRestartAfterHours = weekBefore;
            var (sim, _, _) = PartPaidCopperSite(1.01);
            sim.Tick(24.0);
            Assert.AreEqual(0, sim.StandInRestarts);
            sim.Tick(PlanetSimulation.StandInRestartAfterHours);
            Assert.GreaterOrEqual(sim.StandInRestarts, 1);
        }

        [Test]
        public void ACopperSite_Waits_WhileACopperHaulToItIsInFlight()
        {
            var (sim, _, _) = PartPaidCopperSite(1.01);
            var book = (KardashevAscent.Simulation.Logistics.HaulBook)typeof(PlanetSimulation)
                .GetField("haulBook", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(sim);
            book.Add(Sphere.Neighbors[sim.BaseTileId][0], sim.BaseTileId, Material.Copper, 1.0);
            sim.Tick(0.1);
            Assert.AreEqual(0, sim.StandInRestarts);
        }

        [Test]
        public void TheCrumbARestartGivesBack_DoesNotMakeTheNextSiteWaitAWeek()
        {
            PlanetSimulation.StandInRestartAfterHours = weekBefore;   // the real rule
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { ConstructionTimeEnabled = false };
            sim.Materials.Clear();
            foreach (Material m in Materials.All) sim.Materials.Add(m, 5000.0);
            foreach (var r in sim.Workforce.Robots) sim.Workforce.Pause(r.GroupId);
            var slots = new System.Collections.Generic.List<int>();
            for (int s = 0; s < sim.SlotCount(sim.BaseTileId) && slots.Count < 2; s++)
                if (sim.PlaceBattery(sim.BaseTileId, s)) slots.Add(s);
            Assert.AreEqual(2, slots.Count);
            double needLi = sim.Build.RemainingAt(sim.BaseTileId, slots[0])[Material.Lithium];
            double wholeNa = sim.StandInNeedKg(sim.BaseTileId, slots[0], Material.Sodium);
            sim.Materials.Take(Material.Lithium, sim.Materials[Material.Lithium] - 0.05 * needLi);   // a crumb of lithium
            sim.Materials.Take(Material.Sodium, sim.Materials[Material.Sodium]);
            sim.Build.Pay(sim.Materials, null);
            Assert.Greater(sim.Build.MaterialShare(sim.BaseTileId, slots[0]), 0.0);
            Assert.Less(sim.Build.MaterialShare(sim.BaseTileId, slots[0]), PlanetSimulation.StandInCrumbShare);
            sim.Materials.Add(Material.Sodium, 2.5 * wholeNa);
            sim.Tick(1.0);
            sim.Tick(24.0);   // the first gives the crumb back, the second takes it up and must not sit on it for a week
            foreach (int s in slots)
                Assert.AreEqual(StandIn.SodiumForLithium, sim.StandInsAt(sim.BaseTileId, s) & StandIn.SodiumForLithium, "slot " + s + " uses sodium within a day");
        }

        [Test]
        public void ARestartedSite_SurvivesASaveAndLoad_WithTheNewBillAndNoFlag()
        {
            var (sim, slot) = PartPaidAluminiumSite(1000.0);
            sim.Tick(0.1);
            Assert.GreaterOrEqual(sim.StandInRestarts, 1);
            SimulationState state = sim.CaptureState();
            var other = new PlanetSimulation(Sphere, Surface, Earthlike) { ConstructionTimeEnabled = false };
            Assert.IsTrue(other.RestoreState(state));
            Assert.AreEqual(StandIn.None, other.StandInsAt(other.BaseTileId, slot) & StandIn.AluminiumForCopper);
            var site = other.Build.Sites().First(q => q.Tile == other.BaseTileId && q.Slot == slot);
            Assert.Greater(site.Bill[Material.Copper], 0.0);
            Assert.AreEqual(0.0, site.Bill[Material.Aluminium], 1e-9);
        }
    }
}
