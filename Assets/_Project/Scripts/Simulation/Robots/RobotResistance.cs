namespace KardashevAscent.Simulation.Robots
{
    /// <summary>
    /// A robot's resistance to flares and weather, read from its modules and the existing rules: flare wear (shielding halves it), the air temperature range it works in
    /// without its heater, and the floor insulation keeps its battery above. Presentation only: it derives from <see cref="RobotTech"/> and <see cref="RobotThermal"/>.
    /// </summary>
    public readonly struct RobotResistance
    {
        public RobotResistance(bool shielded, bool insulated)
        {
            Shielded = shielded;
            Insulated = insulated;
        }

        public bool Shielded { get; }
        public bool Insulated { get; }

        /// <summary>Flare wear per hour of flare, as a share of condition (shielding multiplies it by <see cref="RobotTech.ShieldingFactor"/>).</summary>
        public double FlareWearPerHour => RobotSpecs.FlareWearPerHour * FlareWearFactor;

        /// <summary>1 with no shielding.</summary>
        public double FlareWearFactor => Shielded ? RobotTech.ShieldingFactor : 1.0;

        /// <summary>The coldest air the robot works in without heating, C.</summary>
        public double ColdLimitC => RobotThermal.OperatingMinC;

        /// <summary>The hottest air the robot works in, C.</summary>
        public double HeatLimitC => RobotThermal.OperatingMaxC;

        /// <summary>With insulation, the battery is kept at least this warm (the air it feels is never below it), C; null without insulation.</summary>
        public double? InsulatedFloorC => Insulated ? RobotTech.InsulatedBatteryC : (double?)null;
    }
}
