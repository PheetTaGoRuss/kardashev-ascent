using System;
using System.Linq;
using System.Text;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>Phase 2 exit: the mass of every material reconciles over a year of play, and no change goes unbooked.</summary>
    public class MassLedgerTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        /// <summary>For every material: held at the start plus the book's credits less its debits is what is held now; nothing unbooked; moves between stocks add up to nothing.</summary>
        public static string Reconcile(PlanetSimulation sim, System.Collections.Generic.Dictionary<Material, double> start)
        {
            var problems = new StringBuilder();
            foreach (Material m in Materials.All)
            {
                double held = sim.MassHeldKg(m), book = start[m] + sim.MassBook.NetKg(m);
                double scale = Math.Max(1.0, start[m] + sim.MassBook.ThroughputKg(m));
                if (Math.Abs(held - book) > 1e-6 * scale) problems.Append($"{m}: held {held:R} kg, book {book:R} kg. ");
                double unbooked = sim.MassBook.CreditKg(m, MassReason.Unattributed) + sim.MassBook.DebitKg(m, MassReason.Unattributed);
                if (unbooked > 1e-6 * scale) problems.Append($"{m}: {unbooked:0.######} kg changed without a reason. ");
                double moved = sim.MassBook.CreditKg(m, MassReason.Transfer) - sim.MassBook.DebitKg(m, MassReason.Transfer);
                if (Math.Abs(moved) > 1e-6 * scale) problems.Append($"{m}: moves between stocks leave {moved:0.######} kg over. ");
            }
            return problems.ToString();
        }

        [Test]
        public void AYearOfAWorkingColony_ReconcilesToTheGram()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { LogisticsEnabled = true };
            KardashevAscent.Simulation.Tests.TestColony.AddCharger(sim);
            var start = Materials.All.ToDictionary(m => m, m => sim.MassHeldKg(m));
            sim.MassBook.Clear();
            using (sim.Materials.Because(MassReason.Debug)) foreach (Material m in Materials.All) sim.Materials.Add(m, 3000.0);
            int b = sim.BaseTileId;
            for (int s = 0; s < 6; s++) sim.PlacePanel(b, s, 0.5, 0.0);
            sim.PlaceBattery(b, 7);
            sim.PlaceWorkshop(b, 8);
            sim.OrderRobot(RobotKind.General);
            sim.OrderMining(b, Material.Rock);
            int near = sim.Sphere.Neighbors[b].First(t => !sim.GetTile(t).IsWater);
            sim.OrderMining(near, Material.Rock);
            sim.OrderSurvey(near);
            sim.PlacePanel(near, 0, 0.5, 0.0);
            for (int day = 0; day < 365; day++)
            {
                sim.Tick(24.0);
                if (day == 60) sim.RemoveBuilding(b, 0);              // a finished building is taken down
                if (day == 61) sim.PlacePanel(b, 0, 0.5, 0.0);
                if (day == 62) { sim.OrderRobot(RobotKind.General); sim.CancelJob(0); }
            }
            Assert.AreEqual("", Reconcile(sim, start));
            Assert.Greater(sim.MassBook.CreditKg(Material.Rock, MassReason.Mined), 0.0, "rock was mined");
            Assert.Greater(sim.MassBook.DebitKg(Material.Iron, MassReason.SitePaid), 0.0, "sites were paid");
        }

        [Test]
        public void DebugCheats_AreBookedAsDebug_NotAHole()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike);
            var start = Materials.All.ToDictionary(m => m, m => sim.MassHeldKg(m));
            sim.MassBook.Clear();
            sim.Debug.InfiniteMaterials = true;
            sim.Tick(24.0);
            sim.Debug.InfiniteMaterials = false;
            sim.Debug.FreeBuilding = true;
            sim.PlacePanel(sim.BaseTileId, 0, 0.5, 0.0);
            sim.Tick(24.0);
            Assert.AreEqual("", Reconcile(sim, start));
            Assert.Greater(sim.MassBook.CreditKg(Material.Iron, MassReason.Debug), 0.0);
        }
    }
}
