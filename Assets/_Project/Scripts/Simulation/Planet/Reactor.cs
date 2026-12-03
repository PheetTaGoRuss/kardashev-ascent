using System;

namespace KardashevAscent.Simulation.Planet
{
    /// <summary>
    /// A fission surface power unit (EN-11, delegated 2026-12-03), of the class NASA's Fission Surface Power project asks for. Notes and links: docs/physics/notes/energy_sources.md. Pure functions.
    /// </summary>
    public static class Reactor
    {
        /// <summary>Electric output, W, held to the end of a ten-year life [src: NASA Fission Surface Power requirement, at least 40 kWe at end of life for 10 years; NTRS 20220004670].</summary>
        public const double RatedW = 40_000.0;
        /// <summary>Life of the built-in core in full-power years [src: the same requirement; counting it as full-power-equivalent time is an assumption].</summary>
        public const double CoreLifeYears = 10.0;
        /// <summary>System efficiency with Stirling converters, about 25 % [src: KRUSTY test of the Kilopower reactor, NTRS 20180007389; the converters alone about 35 %].</summary>
        public const double Efficiency = 0.25;
        /// <summary>Reactor mass, kg [src: the 6 000 kg limit of the FSP requirement; NASA's 2022 deployable study estimated about 10 000 kg].</summary>
        public const double MassKg = 6_000.0;
        /// <summary>Radiator surface, m2, and its temperature, K, the middle of 375 (shade) to 395 (sun) [src: NASA 40 kWe deployable FSP paper, NTRS 20220004670].</summary>
        public const double RadiatorAreaM2 = 133.4, RadiatorK = 385.0;
        /// <summary>Radiator emissivity ([assumption] TBD: source; typical of space radiator coatings).</summary>
        public const double Emissivity = 0.85;
        public const double StefanBoltzmann = 5.670374419e-8;

        public static double ThermalW => RatedW / Efficiency;
        /// <summary>Heat to reject at full output, W: 120 kW.</summary>
        public static double WasteHeatW => ThermalW - RatedW;

        /// <summary>
        /// Heat the radiator can shed into surroundings at this temperature, W: Q = e s A (T^4 - T_sink^4). [assumption] The sink is the tile's air temperature, and convection is left out.
        /// </summary>
        public static double RejectableW(double sinkC)
        {
            double sink = Math.Max(0.0, sinkC + 273.15);
            return Math.Max(0.0, Emissivity * StefanBoltzmann * RadiatorAreaM2 * (Math.Pow(RadiatorK, 4) - Math.Pow(sink, 4)));
        }

        /// <summary>Electric output with this sink, W: the rating, or less when the radiator cannot shed the waste heat ([assumption] the efficiency stays the same).</summary>
        public static double ElectricW(double sinkC) => Math.Min(RatedW, RejectableW(sinkC) * Efficiency / (1.0 - Efficiency));
    }
}
