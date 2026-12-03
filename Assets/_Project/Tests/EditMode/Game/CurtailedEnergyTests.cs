using System;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>The daily curtailed-energy bookkeeping (read by the Colony report) matches the integral of CurtailedW over the day.</summary>
    public class CurtailedEnergyTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        [Test]
        public void CurtailedWhYesterday_EqualsTheIntegralOfCurtailedW_OverThatDay()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike);
            foreach (Material m in Materials.All) sim.Materials.Add(m, 5000.0);
            int b = sim.BaseTileId;
            for (int s = 0; s < 8; s++) sim.PlacePanel(b, s, 0.5, 0.0);
            sim.PlaceBattery(b, 9);

            const double step = 0.25;   // one simulation step per Tick, so CurtailedW * step is the step's energy
            double integralWh = 0.0, lastYesterday = 0.0, checkedDayWh = 0.0;
            int dayEnds = 0;
            for (int i = 0; i < 4 * 24 * 4; i++)
            {
                sim.Tick(step);
                integralWh += sim.CurtailedW * step;
                if (sim.CurtailedWhYesterday != lastYesterday)
                {
                    dayEnds++;
                    Assert.That(sim.CurtailedWhYesterday, Is.EqualTo(integralWh).Within(0.01 * integralWh), "day " + dayEnds);
                    checkedDayWh = Math.Max(checkedDayWh, integralWh);
                    lastYesterday = sim.CurtailedWhYesterday;
                    integralWh = 0.0;   // the next day starts here
                }
            }
            Assert.That(dayEnds, Is.GreaterThanOrEqualTo(3));
            Assert.That(checkedDayWh, Is.GreaterThan(0.0), "the colony curtailed nothing: the test proves nothing");
        }
    }
}
