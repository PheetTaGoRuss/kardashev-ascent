namespace KardashevAscent.Simulation.Stellar
{
    /// <summary>What a save keeps of the stellar stage.</summary>
    public sealed class StellarState
    {
        public const int CurrentVersion = 1;
        public int Version = CurrentVersion;
        public double Factories, CollectorMassKg, SwarmOrbitM, GrowthShare, SourceMinedKg, Years, EnergyUsedJ, EnergyAvailableJ;
    }
}
