namespace KardashevAscent.Simulation.Energy
{
    /// <summary>The family a source on the grid belongs to.</summary>
    public enum EnergySourceKind { Solar, Tidal, Wave, Barrage, Wind, Rtg, Battery, Fission, Orbital, Hydrogen }

    /// <summary>A source's state now: machines standing, power made before the lines, and what it holds (batteries only).</summary>
    public readonly struct EnergySourceState
    {
        public readonly int Units;
        public readonly double OutputW, StoredWh, CapacityWh;
        public EnergySourceState(int units, double outputW, double storedWh = 0.0, double capacityWh = 0.0)
        { Units = units; OutputW = outputW; StoredWh = storedWh; CapacityWh = capacityWh; }
    }

    /// <summary>
    /// The common contract of every energy source (M7, architecture section 5.2: each source reports power as a function of world state). Output is for the world as it is now (time and environment
    /// are the simulation's), before any line loss.
    /// </summary>
    public interface IEnergySource
    {
        string Id { get; }
        EnergySourceKind Kind { get; }
        /// <summary>Power made on a tile now, before the lines, W.</summary>
        double OutputW(int tileId);
        EnergySourceState State { get; }
    }

    public enum GridEntryKind { Source, Load }

    /// <summary>One named producer or consumer on the grid over the last step: what it offered or asked for, and what flowed, W.</summary>
    public readonly struct GridEntry
    {
        public readonly string Id;
        public readonly GridEntryKind Kind;
        public readonly double RequestedW, W;
        public GridEntry(string id, GridEntryKind kind, double requestedW, double w) { Id = id; Kind = kind; RequestedW = requestedW; W = w; }
    }
}
