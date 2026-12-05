using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>
    /// "Build a charger near work" (NEXT STEP, 2026-12-05): robot time spent driving to charge from one work tile over 30 days; at 3% of all robot time or more, one charger on a tile
    /// that passes the build tool's own check (the work tile, then the next tile toward the charger), or a power line first. Never a tile that cannot take one.
    /// </summary>
    public class ChargerNearWorkTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        /// <summary>A colony with plenty in stock (the stock rule has its own test).</summary>
        static PlanetSimulation Create(bool wired = false, bool stocked = true)
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { ConstructionTimeEnabled = false, WiredGrid = wired };
            if (stocked) foreach (Material m in Materials.All) sim.Materials.Add(m, 1e6);
            return sim;
        }

        /// <summary>An open land tile next to <paramref name="from"/> that a charging station could stand on (power aside), not the base.</summary>
        static int OpenNeighbour(PlanetSimulation sim, int from, int not = -1)
        {
            foreach (int n in Sphere.Neighbors[from])
                if (!sim.GetTile(n).IsWater && sim.IsOpenGround(n) && n != not && n != sim.BaseTileId && n != from) return n;
            return -1;
        }

        static bool Fits(PlanetSimulation sim, int tile) => Enumerable.Range(0, sim.SlotCount(tile)).Any(sl => sim.CanPlace(BuildingType.ChargingStation, tile, sl));

        /// <summary>Fills every free slot of the tile with panel sites, so no charging station fits.</summary>
        static void Fill(PlanetSimulation sim, int tile)
        {
            for (int sl = 0; sl < sim.SlotCount(tile); sl++) sim.PlacePanel(tile, sl, 0.0, 0.0);
            Assert.IsFalse(Fits(sim, tile), $"tile {tile} is full");
        }

        [Test]
        public void RobotsDrivingFarToCharge_TheAdviceNamesTheWorkTile_WhenAChargerFitsThere()
        {
            var sim = Create();
            int w = OpenNeighbour(sim, sim.BaseTileId);
            Assert.GreaterOrEqual(w, 0);
            Assert.IsTrue(Fits(sim, w), "the work tile can take a charger");
            sim.AddChargeDrive(w, sim.BaseTileId, 10.0, 1000.0);   // 2% both ways: under the 3% rule
            Assert.AreEqual(ChargerNearWorkKind.Nothing, sim.ChargerNearWorkAdvice().Kind, "under 3% of robot time: no line");
            sim.AddChargeDrive(w, sim.BaseTileId, 40.0, 0.0);      // 10% both ways
            ChargerNearWork a = sim.ChargerNearWorkAdvice();
            Assert.AreEqual(ChargerNearWorkKind.Build, a.Kind);
            Assert.AreEqual(w, a.Tile, "the charger goes on the work tile");
            Assert.AreEqual(w, a.WorkTile);
            Assert.AreEqual(sim.BaseTileId, a.ChargerTile);
            Assert.AreEqual(0.10, a.DriveShare, 1e-9);
            StringAssert.StartsWith($"Build a charger at tile {w}:", a.Text);
            StringAssert.Contains($"work at tile {w}", a.Text);
            // following it: the charger stands there, so the line goes
            int slot = Enumerable.Range(0, sim.SlotCount(w)).First(sl => sim.CanPlace(BuildingType.ChargingStation, w, sl));
            Assert.IsTrue(sim.PlaceChargingStation(w, slot));
            Assert.AreEqual(ChargerNearWorkKind.Nothing, sim.ChargerNearWorkAdvice().Kind, "a charger on the work tile (even a site): the advice was followed");
        }

        [Test]
        public void TheWorkTileIsFull_TheNextTileTowardTheCharger_GetsIt()
        {
            var sim = Create();
            int mid = OpenNeighbour(sim, sim.BaseTileId);
            int w = -1;
            foreach (int n in Sphere.Neighbors[mid])
                if (n != sim.BaseTileId && !Sphere.Neighbors[sim.BaseTileId].Contains(n) && !sim.GetTile(n).IsWater && sim.IsOpenGround(n)
                    && sim.Routes.Route(n, sim.BaseTileId) is var path && path != null && path.Count == 2 && path[0] == mid) { w = n; break; }
            Assume.That(w >= 0, "a work tile two hops out whose route to the base runs through the open tile");
            Fill(sim, w);
            Assert.IsTrue(Fits(sim, mid));
            sim.AddChargeDrive(w, sim.BaseTileId, 100.0, 1000.0);
            ChargerNearWork a = sim.ChargerNearWorkAdvice();
            Assert.AreEqual(ChargerNearWorkKind.Build, a.Kind);
            Assert.AreEqual(mid, a.Tile, "the next tile on the way to the charger");
            Assert.AreEqual(w, a.WorkTile);
            StringAssert.StartsWith($"Build a charger at tile {mid}, next to the work at tile {w}:", a.Text);
        }

        [Test]
        public void NeitherTileCanTakeACharger_NoAdvice()
        {
            var sim = Create();
            int w = OpenNeighbour(sim, sim.BaseTileId);   // next to the charger: no tile between
            Fill(sim, w);
            sim.AddChargeDrive(w, sim.BaseTileId, 200.0, 1000.0);   // 40% of robot time, and still nothing to click
            Assert.AreEqual(ChargerNearWorkKind.Nothing, sim.ChargerNearWorkAdvice().Kind, "no line for a charger the build tool would refuse");
        }

        [Test]
        public void TheWiredGridDoesNotReachTheWorkTile_TheLineSaysPowerLineFirst()
        {
            var sim = Create(wired: true);
            int w = OpenNeighbour(sim, sim.BaseTileId);
            Assert.IsFalse(sim.IsPowered(w) || sim.IslandHasSource(w, true), "no wire to the work tile yet");
            Assert.IsFalse(Fits(sim, w), "the build tool refuses a charger there: no power");
            sim.AddChargeDrive(w, sim.BaseTileId, 50.0, 1000.0);
            ChargerNearWork a = sim.ChargerNearWorkAdvice();
            Assert.AreEqual(ChargerNearWorkKind.PowerLine, a.Kind);
            Assert.AreEqual(w, a.Tile);
            StringAssert.StartsWith($"Run a power line to tile {w}, then build a charger there:", a.Text);
            Fill(sim, w);
            Assert.AreEqual(ChargerNearWorkKind.Nothing, sim.ChargerNearWorkAdvice().Kind, "full as well as unpowered: no line");
        }

        [Test]
        public void ChargerCopperTheStockCannotPayNow_IsNotAdvised_RockWaitsLikeAnySite_StandInsCount()
        {
            var sim = Create(stocked: false);
            int w = OpenNeighbour(sim, sim.BaseTileId);
            MaterialBill bill = sim.BuildBill(BuildingType.ChargingStation);
            Assert.Greater(bill[Material.Copper], 0.0, "a charger takes copper");
            foreach (Material m in Materials.All) sim.Materials.Set(m, 0.0);
            sim.AddChargeDrive(w, sim.BaseTileId, 100.0, 1000.0);
            Assert.AreEqual(ChargerNearWorkKind.Nothing, sim.ChargerNearWorkAdvice().Kind, "no copper or aluminium: an efficiency tweak never sends the player mining for it");
            sim.Materials.Set(Material.Copper, bill[Material.Copper]);
            sim.AddChargeDrive(w, sim.BaseTileId, 0.0, 0.0);   // asks again
            Assert.AreEqual(ChargerNearWorkKind.Build, sim.ChargerNearWorkAdvice().Kind, "its copper in stock: advised, with no rock or iron (the site waits for those like any site)");
            sim.Debug.UnlockAll = true;   // aluminium wiring known
            sim.Materials.Set(Material.Copper, 0.0);
            sim.Materials.Set(Material.Aluminium, bill[Material.Aluminium] + bill[Material.Copper] * StandIns.AluminiumPerCopperKg * 1.01);
            sim.AddChargeDrive(w, sim.BaseTileId, 0.0, 0.0);
            Assert.AreEqual(ChargerNearWorkKind.Build, sim.ChargerNearWorkAdvice().Kind, "no copper, but aluminium stands in: advised");
        }

        [Test]
        public void OnceShown_TheLineStaysDownTo2Percent_AndGoesBelow()
        {
            var sim = Create();
            int w = OpenNeighbour(sim, sim.BaseTileId);
            sim.AddChargeDrive(w, sim.BaseTileId, 12.5, 1000.0);   // 2.5 %: not shown on its own
            Assert.AreEqual(ChargerNearWorkKind.Nothing, sim.ChargerNearWorkAdvice().Kind);
            sim.AddChargeDrive(w, sim.BaseTileId, 5.0, 0.0);       // 3.5 %: shown
            Assert.AreEqual(ChargerNearWorkKind.Build, sim.ChargerNearWorkAdvice().Kind);
            sim.AddChargeDrive(w, sim.BaseTileId, 0.0, 400.0);     // 2.5 %: kept
            Assert.AreEqual(ChargerNearWorkKind.Build, sim.ChargerNearWorkAdvice().Kind, "between 2 and 3 % a shown line stays");
            sim.AddChargeDrive(w, sim.BaseTileId, 0.0, 500.0);     // 1.8 %: gone
            Assert.AreEqual(ChargerNearWorkKind.Nothing, sim.ChargerNearWorkAdvice().Kind);
            sim.AddChargeDrive(w, sim.BaseTileId, 3.0, 0.0);       // 2.3 %: not back until 3 %
            Assert.AreEqual(ChargerNearWorkKind.Nothing, sim.ChargerNearWorkAdvice().Kind);
        }

        [Test]
        public void TheWindowRollsOn_OldDrivesStopCounting()
        {
            var sim = Create();
            sim.WeatherEnabled = false;
            int w = OpenNeighbour(sim, sim.BaseTileId);
            sim.AddChargeDrive(w, sim.BaseTileId, 100.0, 1000.0);
            Assert.AreEqual(ChargerNearWorkKind.Build, sim.ChargerNearWorkAdvice().Kind);
            for (int i = 0; i < 24 * (PlanetSimulation.ChargeDriveWindowDays + 1); i++) sim.Tick(1.0);
            Assert.AreEqual(0.0, sim.ChargeDriveShare(w), 1e-12, "drives more than 30 days old are out of the window");
            Assert.AreEqual(ChargerNearWorkKind.Nothing, sim.ChargerNearWorkAdvice().Kind);
        }
    }
}
