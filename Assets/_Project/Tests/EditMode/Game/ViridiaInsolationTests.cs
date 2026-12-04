using System;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>
    /// The yearly sunlight reaching the ground at record Viridia's landing latitude against NASA POWER's 25-year climatology (2001-2025), 20 deg N, mean of 8 longitudes
    /// (tools/nasa_power/cache/cloud_points.json): all-sky 5.64, clear-sky 6.58 kWh/m2/day. https://power.larc.nasa.gov
    /// </summary>
    public class ViridiaInsolationTests
    {
        const double PowerAllSky = 5.637, PowerClearSky = 6.579;   // kWh/m2/day

        [Test]
        public void TheSunlightAtTheLandingLatitude_MatchesNasaPower_WithAndWithoutClouds()
        {
            var r = new PlanetRecord { id = "viridia", displayName = "Viridia" };
            r.solar.luminosityW = 3.828e26; r.solar.semiMajorAxisM = 149597870700.0; r.solar.eccentricity = 0.0167; r.solar.yearLengthHours = 8766.144;
            r.solar.dayLengthHours = 24.0; r.solar.obliquityDeg = 23.44; r.solar.perihelionLongitudeDeg = 282.94; r.solar.opticalDepth = 0.32;
            r.solar.surfacePressureEarth = 1.0; r.solar.diffuseK = 0.3; r.solar.airTemperatureC = 25.0;
            r.flags.clouds = "earth"; r.look.terrainSeed = 7; r.look.water = "liquid"; r.look.oceanFraction = 0.62;
            var sphere = HexSphere.Create(24);
            var sim = new PlanetSimulation(sphere, PlanetSurface.Generate(sphere, r.ToSurfaceSettings()), r);
            var p = r.ToSolarParams();
            double latitude = 20.0 * Math.PI / 180.0;
            int tile = sim.BaseTileId;
            for (int i = 0; i < sphere.TileCount; i++)
                if (Math.Abs(sphere.Latitude(i) - latitude) < Math.Abs(sphere.Latitude(tile) - latitude)) tile = i;
            double clear = 0.0, ground = 0.0;
            const int days = 365, steps = 96;
            for (int d = 0; d < days; d++)
            {
                double mean = 2.0 * Math.PI * (d + 0.5) / days;
                double nu = Orbit.TrueAnomaly(Orbit.SolveKepler(mean, p.Eccentricity), p.Eccentricity);
                double dec = SunPosition.Declination(p.Obliquity, nu + p.PerihelionLongitude);
                double g0 = Orbit.ExtraterrestrialIrradiance(p.Luminosity, Orbit.Distance(p.SemiMajorAxis, p.Eccentricity, nu));
                double tau = sim.OpticalDepthAt(tile, mean), cloud = sim.CloudFactor(tile, mean);
                for (int k = 0; k < steps; k++)
                {
                    double hour = 2.0 * Math.PI * ((k + 0.5) / steps - 0.5);
                    double up = Math.Sin(latitude) * Math.Sin(dec) + Math.Cos(latitude) * Math.Cos(dec) * Math.Cos(hour);
                    if (up <= 0.0) continue;
                    double air = Atmosphere.AirMassKastenYoung(Math.Acos(up) * 180.0 / Math.PI, 1.0);
                    double ghi = Atmosphere.GlobalHorizontal(Atmosphere.DirectNormal(g0, tau, air), Atmosphere.DiffuseHorizontal(g0, up, tau, air, p.DiffuseK), up);
                    clear += ghi * 24.0 / steps / days / 1000.0;
                    ground += ghi * cloud * 24.0 / steps / days / 1000.0;
                }
            }
            Assert.AreEqual(PowerClearSky, clear, PowerClearSky * 0.05, "clear sky");
            Assert.AreEqual(PowerAllSky, ground, PowerAllSky * 0.05, "with Earth's clouds");
        }
    }
}
