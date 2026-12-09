using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>Panels tilt toward the equator: south in the northern hemisphere, north in the southern (2026-12-09; before, the outpost kit faced south everywhere).</summary>
    public class PanelOrientationTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));

        static PlanetSimulation LandedAt(int tile)
        {
            var r = new PlanetRecord { id = "orientation" };
            r.solar.luminosityW = SolarConstants.SolarLuminosity;
            r.solar.obliquityDeg = 23.44;
            r.solar.airTemperatureC = 25.0;
            return new PlanetSimulation(Sphere, Surface, r, tile);
        }

        /// <summary>A land tile well south of the equator whose open neighbours leave room for an outpost.</summary>
        static int SouthernLand()
        {
            var probe = LandedAt(-1);
            return Enumerable.Range(0, Sphere.TileCount).First(t => Sphere.Latitude(t) < -35.0 * Math.PI / 180.0 && !probe.GetTile(t).IsWater && probe.IsOpenGround(t)
                && Sphere.Neighbors[t].Count(n => !probe.GetTile(n).IsWater && probe.IsOpenGround(n)) >= 3);
        }

        [Test]
        public void TheEquatorIsSouthInTheNorth_AndNorthInTheSouth()
        {
            Assert.AreEqual(Math.PI, PanelModel.EquatorFacingAzimuth(0.6));
            Assert.AreEqual(Math.PI, PanelModel.EquatorFacingAzimuth(0.0));
            Assert.AreEqual(0.0, PanelModel.EquatorFacingAzimuth(-0.6));
        }

        [Test]
        public void OnASouthernTile_FacingTheEquatorMakesMoreThanFacingSouth()
        {
            int t = SouthernLand();
            var sim = LandedAt(t);
            double north = sim.MonthlyEnergyWh(t, 0.35, PanelModel.EquatorFacingAzimuth(Sphere.Latitude(t))).Sum();
            double south = sim.MonthlyEnergyWh(t, 0.35, Math.PI).Sum();
            Assert.Greater(north, south * 1.05, "tilted 20° toward the pole, a southern panel loses sun");
        }

        [Test]
        public void AnOutpostOnASouthernTile_TiltsItsPanelsNorth()
        {
            int home = SouthernLand();
            var sim = LandedAt(home);
            sim.WiredGrid = true; sim.LogisticsEnabled = true; sim.WeatherEnabled = false; sim.ChemistryEnabled = false;
            TestColony.AddCharger(sim);
            sim.DebugAddMaterials(5000.0);
            int tile = -1;
            foreach (int n in Sphere.Neighbors[sim.BaseTileId])
                if (!sim.GetTile(n).IsWater && sim.IsOpenGround(n) && !sim.IsPowered(n) && sim.OrderOutpost(n) == null) { tile = n; break; }
            Assert.GreaterOrEqual(tile, 0, "an outpost was ordered next to the lander");
            int panels = 0;
            for (int s = 0; s < sim.SlotCount(tile); s++)
                if (sim.GetBuilding(tile, s) == BuildingType.SolarPanel && sim.TryGetPanelAngles(tile, s, out double tilt, out double azimuth))
                {
                    panels++;
                    Assert.Greater(tilt, 0.0);
                    Assert.AreEqual(0.0, azimuth, 1e-12, "south of the equator the kit's panels face north");
                }
            Assert.Greater(panels, 0);
        }
    }
}
