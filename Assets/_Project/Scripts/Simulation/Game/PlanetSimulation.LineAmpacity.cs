using System;
using System.Collections.Generic;
using KardashevAscent.Simulation.Electrical;
using KardashevAscent.Simulation.Planet;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>
    /// Thermal ampacity of a link in its own air (2026-12-09, the Mars strand). The flow curtails every line at the current it may carry, and the cable heat model
    /// (<see cref="CableThermal"/>) ages a line that runs above 90 C. Before this the flow used the nameplate alone. In thin air (Mars: about 4.7 K m/W against 0.5 in
    /// Earth air) a line run at its nameplate cooked, failed and cut the farms behind it off the colony.
    /// A link is now given the current at which its conductor settles at 90 C in the warmest month's air at its tiles, never more than the nameplate. This is the
    /// steady-state ampacity of IEC 60287, with the game's own thermal resistance [verified as the method: IEC 60287-1-1; the resistance is a game rule, TBD].
    /// It depends only on the world (climatology and pressure, no weather and no colony warming), so it is the same in a game and in its reload.
    /// </summary>
    public sealed partial class PlanetSimulation
    {
        readonly Dictionary<(int, int, LineKind), double> ampacityShare = new Dictionary<(int, int, LineKind), double>();

        /// <summary>The smallest share a link keeps when its air is at or above the conductor limit (a world hotter than 90 C), so the flow still has a path. Game rule, TBD.</summary>
        public const double MinimumAmpacityShare = 0.05;

        /// <summary>The share of its nameplate current a link of this kind between two tiles may carry, 0 to 1 (1 on Earth-like ground).</summary>
        public double LineAmpacityShare(int tileA, int tileB, LineKind kind)
        {
            var key = (Math.Min(tileA, tileB), Math.Max(tileA, tileB), kind);
            if (ampacityShare.TryGetValue(key, out double known)) return known;
            var spec = KindSpec(kind);
            double air = Math.Max(WarmestClimateAirC(tileA), WarmestClimateAirC(tileB));
            double density = CableEnvironment.RelativeAirDensity(0.5 * (PressurePaAt(tileA) + PressurePaAt(tileB)), air);
            double allowedWPerM = (CableThermal.MaxConductorC - air) / CableThermal.ThermalResistance(density);
            double ratedWPerM = CableThermal.HeatPerM(spec, spec.RatingA, CableThermal.MaxConductorC);
            double share = allowedWPerM <= 0.0 ? MinimumAmpacityShare : Math.Max(MinimumAmpacityShare, Math.Min(1.0, Math.Sqrt(allowedWPerM / ratedWPerM)));
            ampacityShare[key] = share;
            return share;
        }

        /// <summary>The warmest monthly mean air at a tile, C, from the climate alone (no weather, no colony warming).</summary>
        double WarmestClimateAirC(int tileId)
        {
            if (Clouds != CloudModel.EarthClimatology || tileId < 0 || tileId >= TileCount) return planet.AirTemperatureC;
            double lat = Sphere.Latitude(tileId), hi = double.MinValue;
            const int Months = 12;
            for (int m = 0; m < Months; m++)
                hi = Math.Max(hi, Climate.EarthAirTemperature.Celsius(lat, Climate.CloudClimate.YearFractionFromMeanAnomaly(MonthMeanAnomaly(m, Months))));
            return hi + EarthTemperatureOffsetK;
        }
    }
}
