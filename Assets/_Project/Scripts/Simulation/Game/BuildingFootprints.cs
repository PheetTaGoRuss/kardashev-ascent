namespace KardashevAscent.Simulation.Game
{
    /// <summary>
    /// How many building slots each kind of building covers (inside one tile; decided 2026-11-09). Solar panels grow
    /// with their tier. All sizes are TBD balance placeholders.
    /// </summary>
    public static class BuildingFootprints
    {
        /// <summary>Slots a solar installation covers at each tier: field, farm, park, array, region.</summary>
        public static readonly int[] SolarByTier = { 1, 1, 3, 7, 7 };

        public const int BatteryYard = 2;
        public const int Workshop = 3;
        public const int ChargingStation = 1;
        public const int Relay = 1;
        public const int ResearchStation = 1;
        public const int RefineryModule = 1;
        public const int TidalTurbine = 1;
        public const int WindTurbine = 1;
        public const int FissionReactor = 1;
        public const int WaveConverter = 1;
        public const int TidalBarrage = 3;
        public const int PowerLine = 1;
        public const int HighVoltageLine = 1;
        public const int StorageYard = 2;
        public const int SealedStore = 1;
        public const int GasTank = 1;
        public const int AcLine = 1;
        public const int Converter = 1;
        /// <summary>A District or Metropolis (the same slots: the upgrade builds in place) [rule, TBD].</summary>
        public const int District = 4;
        /// <summary>A Mass Driver: its launch track takes a full inner ring of slots [rule, TBD].</summary>
        public const int MassDriver = 7;
        /// <summary>A rectenna: a field of dipoles, a full inner ring of slots [rule, TBD].</summary>
        public const int Rectenna = 7;
        /// <summary>Hydrogen store (W1): electrolyser, fuel cell and tank, about a battery bank's ground [rule, TBD].</summary>
        public const int HydrogenStore = 2;

        public static int SlotsFor(BuildingType type, int panelTier)
        {
            switch (type)
            {
                case BuildingType.SolarPanel:
                case BuildingType.FloatingSolar:
                    return SolarByTier[System.Math.Max(0, System.Math.Min(SolarByTier.Length - 1, panelTier))];
                default: return BuildingCatalog.Get(type)?.FootprintSlots ?? 1;
            }
        }
    }
}
