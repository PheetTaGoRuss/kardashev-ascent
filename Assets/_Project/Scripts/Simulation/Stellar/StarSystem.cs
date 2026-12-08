using KardashevAscent.Simulation.Civilization;
using KardashevAscent.Simulation.Solar;

namespace KardashevAscent.Simulation.Stellar
{
    /// <summary>A star, the airless body the swarm is mined from, and the home planet (docs/design/stellar-stage-dyson.md).</summary>
    public sealed class StarSystem
    {
        public double LuminosityW;

        /// <summary>The source body: its mass, kg; escape velocity, m/s; orbit radius, m.</summary>
        public double SourceMassKg, SourceEscapeVelocityMs, SourceOrbitM;

        /// <summary>The home planet: orbit radius, m; its Type I target, W.</summary>
        public double HomeOrbitM, HomeTypeITargetW;

        /// <summary>
        /// The Sun with Mercury as the source and Earth as home. Mercury: mass 3.301e23 kg, escape velocity 4.25 km/s, semi-major axis 0.387 AU
        /// (NASA Mercury fact sheet, nssdc.gsfc.nasa.gov/planetary/factsheet/mercuryfact.html). Earth: 1 AU, Type I target 1e16 W.
        /// </summary>
        /// <summary>A planet game's own star and home orbit, with the Mercury-like source body kept until a body picker exists.</summary>
        public static StarSystem FromPlanet(in PlanetSolarParams planet, double homeTypeITargetW)
        {
            StarSystem s = Sun();
            s.LuminosityW = planet.Luminosity;
            s.HomeOrbitM = planet.SemiMajorAxis;
            s.HomeTypeITargetW = homeTypeITargetW;
            return s;
        }

        public static StarSystem Sun() => new StarSystem
        {
            LuminosityW = SolarConstants.SolarLuminosity,
            SourceMassKg = 3.301e23, SourceEscapeVelocityMs = 4250.0, SourceOrbitM = 0.387 * SolarConstants.AstronomicalUnit,
            HomeOrbitM = SolarConstants.AstronomicalUnit, HomeTypeITargetW = Kardashev.TypeIW,
        };
    }
}
