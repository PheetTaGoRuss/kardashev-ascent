using System;

namespace KardashevAscent.Simulation.Civilization
{
    /// <summary>
    /// The numbers the planet's late milestones (the M8 Mass Driver, the M9 orbital collectors) share with the stellar stage. They live here, below both,
    /// because the Game layer may not use the Stellar layer (tools/check_layers.py). <c>StellarStage</c> reads the same values.
    /// </summary>
    public static class SpaceIndustry
    {
        /// <summary>Mass driver efficiency [rule]; transfer to the swarm orbit adds this share to the launch energy [rule].</summary>
        public const double LaunchEfficiency = 0.5, TransferExtra = 0.20;
        /// <summary>Collector areal density, kg/m² [rule] (physics notes Q4, Armstrong and Sandberg 2013).</summary>
        public const double CollectorArealDensityKgPerM2 = 1.0;
        /// <summary>Collector electric efficiency at 300 K [rule]: thin-film PV class.</summary>
        public const double CollectorEfficiency = 0.20;

        /// <summary>Starlight at a distance from the star, W/m²: L / (4 pi r²).</summary>
        public static double FluxAt(double luminosityW, double orbitM) => luminosityW / (4.0 * Math.PI * orbitM * orbitM);
    }
}
