namespace KardashevAscent.Simulation.Stellar
{
    /// <summary>What a save keeps of the stellar stage.</summary>
    public sealed class StellarState
    {
        /// <summary>3: collectors are 0.16 kg/m² (older film mass is scaled to keep its area). 2: the star system is saved too (a stage started from a
        /// planet keeps that planet's star). 1: the Sun.</summary>
        public const int CurrentVersion = 3;
        public int Version = CurrentVersion;
        public double Factories, CollectorMassKg, SwarmOrbitM, GrowthShare, SourceMinedKg, Years, EnergyUsedJ, EnergyAvailableJ;

        /// <summary>The star system (version 2 and later).</summary>
        public double LuminosityW, HomeOrbitM, HomeTypeITargetW, SourceMassKg, SourceEscapeVelocityMs, SourceOrbitM;

        /// <summary>The system this state was saved with; a version 1 state was always the Sun.</summary>
        public StarSystem ToSystem() => Version < 2 ? StarSystem.Sun() : new StarSystem
        {
            LuminosityW = LuminosityW, HomeOrbitM = HomeOrbitM, HomeTypeITargetW = HomeTypeITargetW,
            SourceMassKg = SourceMassKg, SourceEscapeVelocityMs = SourceEscapeVelocityMs, SourceOrbitM = SourceOrbitM,
        };
    }
}
