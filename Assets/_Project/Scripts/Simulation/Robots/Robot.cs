using System.Collections.Generic;

namespace KardashevAscent.Simulation.Robots
{
    /// <summary>What a robot is doing for itself rather than for the colony (spec §6, §7).</summary>
    public enum RobotActivity { None, Charging, Maintenance }

    /// <summary>
    /// One robot (spec §3). Its settings come from its group unless it has its own overrides, which survive any
    /// change to the group's settings (spec §3, §5). It has its own battery and a condition (spec §6–§8).
    /// </summary>
    public sealed class Robot
    {
        internal readonly Dictionary<TaskKind, TaskPriority> PriorityOverrides = new Dictionary<TaskKind, TaskPriority>();

        internal Robot(int id, string name, RobotKind kind, int tile)
        {
            Id = id;
            Name = name;
            Kind = kind;
            Tile = tile;
        }

        public int Id { get; }
        public string Name { get; internal set; }
        public RobotKind Kind { get; }
        public int GroupId { get; internal set; }
        /// <summary>Tile the robot is on (robots don't move yet; movement is phase 2).</summary>
        public int Tile { get; internal set; }
        /// <summary>The task it is on, if any.</summary>
        public WorkTask? Task { get; internal set; }
        /// <summary>True while it does a temporary task its group was interrupted for (spec §5).</summary>
        public bool OnTemporaryTask { get; internal set; }

        /// <summary>Upgrades fitted at the Workshop.</summary>
        public RobotModule Modules { get => modules; internal set { modules = value; ModulesVersion++; } }
        RobotModule modules;
        /// <summary>Counts every change of any robot's modules: what a plan that depends on the crew's upgrades is kept against.</summary>
        internal static int ModulesVersion;

        /// <summary>The number of the range signature this robot shares with others in this pass (a lookup, so the memo needs no tuple hashing), or -1.</summary>
        internal int RangeSigId = -1;
        /// <summary>The same for the trip-charge signature (everything of the range signature but the energy held), or -1.</summary>
        internal int TripSigId = -1;

        /// <summary>True if it was built with a Na-ion battery (less capacity: <see cref="RobotTech.SodiumCapacityRatio"/>).</summary>
        public bool SodiumBattery { get; internal set; }

        public bool Has(RobotModule m) => (Modules & m) != 0;

        /// <summary>What this robot withstands, from its modules and the weather rules (read-only; no new rules).</summary>
        public RobotResistance Resistance => new RobotResistance(Has(RobotModule.Shielding), Has(RobotModule.ThermalInsulation));

        /// <summary>The parts behind each fitted module (stage F), derived from <see cref="Modules"/>: a robot built or upgraded before stage F reports the same parts. Tier by <see cref="RobotTech.ComponentTier"/>.</summary>
        public System.Collections.Generic.IReadOnlyList<ComponentKind> FittedParts
        {
            get
            {
                var parts = new System.Collections.Generic.List<ComponentKind>();
                foreach (RobotModule m in (RobotModule[])System.Enum.GetValues(typeof(RobotModule)))
                    if (m != RobotModule.None && Has(m) && RobotTech.ComponentFor(m).HasValue) parts.Add(RobotTech.ComponentFor(m).Value);
                return parts;
            }
        }

        /// <summary>Onboard AI level from its processors: 1 basic, 2 with a processor, 3 with an advanced one (stage E).</summary>
        public int AILevel => 1 + (Has(RobotModule.Processor) ? 1 : 0) + (Has(RobotModule.AdvancedProcessor) ? 1 : 0);

        /// <summary>Battery capacity when new for this robot's chemistry and upgrades, Wh.</summary>
        public double DesignBatteryWh =>
            RobotSpecs.BatteryCapacityWh * (SodiumBattery ? RobotTech.SodiumCapacityRatio : 1.0)
            * (Has(RobotModule.BigBattery) ? RobotTech.BigBatteryFactor : 1.0);

        /// <summary>Its own battery: charge and, separately, health.</summary>
        public RobotBattery Battery { get; internal set; } = new RobotBattery();

        /// <summary>Condition, 0–1 (1 = new). At 0 the robot shuts down until it is repaired (spec §7).</summary>
        public double Condition { get; internal set; } = 1.0;

        /// <summary>Charging or in maintenance at a facility, or neither.</summary>
        public RobotActivity Activity { get; internal set; }

        /// <summary>Facility it charges or is repaired at (tile, slot; slot −1 = the lander), while it has one.</summary>
        public (int Tile, int Slot)? Facility { get; internal set; }

        /// <summary>Charging power it took in the last step at its charger, W (not saved).</summary>
        internal double LastChargeW;
        /// <summary>True once it has had a step at its present charger (not saved).</summary>
        internal bool ChargedBefore;

        // ---- Movement (spec §10) ----

        /// <summary>Tiles still to drive through, in order (empty: not driving).</summary>
        internal readonly List<int> Route = new List<int>();
        /// <summary>How far across the next tile it is, 0–1.</summary>
        internal double HopProgress;
        /// <summary>Charge it must keep to drive back to the nearest charger, as a share of capacity (set each step).</summary>
        internal double ReserveFraction;

        /// <summary>
        /// Charge to reach before a trip too long for the usual 80 %, as a share of capacity (0: none). Set when the only
        /// work it could do is that far (sea trips with a boat hull); it charges to this, then sets off (game rule, 2026-11-14).
        /// </summary>
        public double TripCharge { get; internal set; }

        public bool IsTravelling => Route.Count > 0;
        /// <summary>The tile it is driving into, while driving.</summary>
        public int? NextTile => Route.Count > 0 ? Route[0] : (int?)null;
        /// <summary>How far across into <see cref="NextTile"/> it is, 0–1.</summary>
        public double HopFraction => HopProgress;
        public int HopsLeft => Route.Count;
        public int? Destination => Route.Count > 0 ? Route[Route.Count - 1] : (int?)null;

        /// <summary>
        /// A task the player reserved for this robot (spec v2 §4): it takes it as soon as it can, and no other robot
        /// takes it automatically. Cleared when the task ends.
        /// </summary>
        public WorkTask? ReservedTask { get; internal set; }

        /// <summary>The task it left to charge or be repaired; it goes back to it when it returns (spec v2 §4).</summary>
        public WorkTask? ResumeTask { get; internal set; }

        /// <summary>A tile the player sent it to (hybrid movement); it takes no tasks until it gets there.</summary>
        public int? ManualTarget { get; internal set; }

        /// <summary>
        /// Out of charge away from any charger: it can't move. Rescue is a later feature (spec §12), so it waits for
        /// the player (a charger built on its tile brings it back).
        /// </summary>
        public bool IsStranded { get; internal set; }

        /// <summary>Critical operational damage (spec v2 §7): shuts the robot down until repaired. Nothing causes it yet (events are future).</summary>
        public bool CriticallyDamaged { get; internal set; }

        /// <summary>Why it is shut down, if it is: energy (battery 0 %), mechanical (condition 0 %) or critical damage.</summary>
        public ShutdownKind Shutdown =>
            Activity == RobotActivity.Maintenance ? ShutdownKind.None
            : CriticallyDamaged ? ShutdownKind.CriticalDamage
            : Condition <= 0.0 ? ShutdownKind.Mechanical
            : IsStranded || (Battery.UsableWh <= 1e-6 && Activity != RobotActivity.Charging) ? ShutdownKind.Energy
            : ShutdownKind.None;

        public bool IsShutDown => Shutdown != ShutdownKind.None;

        /// <summary>Its profile from <see cref="RobotCatalog"/>, with upgrades.</summary>
        public double Attribute(RobotAttribute a) => RobotCatalog.AttributeOf(this, a);

        /// <summary>
        /// Below the charge threshold (20 %, plus what it needs to drive back to a charger) and not yet charging.
        /// </summary>
        /// <summary>
        /// False while the colony has no charger anywhere (director 2026-11-15: no charger, no recharging): there is
        /// nothing to keep charge for, so the robot works on until its battery is empty.
        /// </summary>
        public bool ChargerExists { get; set; } = true;

        /// <summary>Energy that is in the battery now but will be locked once it has cooled to the operating limit outdoors, Wh (a warm battery on a cold world looks fuller than it will be).</summary>
        internal double ColdLockWh;
        /// <summary>The share of capacity the battery will really hold outdoors (its cold factor at the operating limit when the heater runs).</summary>
        internal double ExpectedColdFactor = 1.0;

        /// <summary>The state of charge a hauling robot must have before it starts the next leg of its haul (KI-46 before each leg, 2026-11-26); 0 when none is asked. Cleared when it leaves a charger.</summary>
        internal double LegChargeShare;

        /// <summary>
        /// Moving toward far work through chargers (2026-11-29): the charger this idle robot drives to next, the task it is moving toward, and the charge it needs before it
        /// sets off on that hop (0 once it has left). Not saved: the plan is made again within the hour after a load.
        /// </summary>
        internal int? RelocateTo;
        internal WorkTask? RelocateFor;
        internal double RelocateCharge;

        /// <summary>The charge a safe-mode drive home needs (0: none asked). Asked again by the rule while it holds, so it is not saved.</summary>
        internal double HomeCharge;

        /// <summary>
        /// Heading back toward work (2026-12-05): an idle robot stranded at a far charger (nothing it could do within a full charge) drives charger by charger toward the
        /// nearest task it could do, or toward home when there is none. The goal tile and its task (null when the goal is home) stay fixed until a task comes into reach or it
        /// arrives, so it never re-plans into another outpost on the way; <see cref="StrandedSince"/> is when it was first seen stranded (it waits an hour first). Not saved.
        /// </summary>
        internal int? ReturnGoal;
        internal WorkTask? ReturnFor;
        internal double StrandedSince = double.NaN;

        /// <summary>
        /// Needs to go and charge. A full battery never does (it cannot take more), and a planned trip or leg is judged by the same measure as the charger's "charged enough to leave":
        /// <see cref="ChargedFor"/>. Before (found 2026-12-05, Viridia year 4): a trip plan of exactly 100 % sent robots to charge, they left at 100 %, the hour's drain put them at 99.7 %
        /// and they needed charge again, so a third of the crew cycled between charger and idle and never took work; on a cold world the cold-adjusted charge could never reach the plan at all.
        /// </summary>
        public bool NeedsCharge => Activity == RobotActivity.None && ChargerExists && !BatteryFull
                                   && (CoolSoc < RobotSpecs.ReturnToChargeFraction + ReserveFraction
                                       || !ChargedFor(TripCharge)
                                       || !ChargedFor(LegChargeShare)
                                       || (RelocateCharge > 0.0 && !IsTravelling && Battery.StateOfCharge < RelocateCharge - 1e-3));

        /// <summary>Within this share of full a battery counts as full: what it could still take is not worth a trip to a charger ([rule] TBD, 2026-12-05).</summary>
        public const double FullChargeTolerance = 0.005;

        /// <summary>Full for the present cold factor: it cannot take more charge.</summary>
        internal bool BatteryFull => Battery.CapacityWh > 0.0 && Battery.StateOfCharge >= 1.0 - FullChargeTolerance;

        /// <summary>Charged enough for a planned share of a trip or a leg: the cold-adjusted charge reaches it, or the battery is full (one measure for going to charge and for leaving).</summary>
        internal bool ChargedFor(double share) => share <= 0.0 || BatteryFull || CoolSoc >= share - 1e-6;

        /// <summary>
        /// The charger lets it go: full, or at 80 % and charged for everything <see cref="NeedsCharge"/> asks (the reserve, a planned trip, a relocation). Whatever lets a robot go means it does not
        /// need charge the moment it leaves (a leg share is dropped on leaving), so it cannot cycle between the charger and idle.
        /// </summary>
        internal bool ChargedEnoughToLeave => BatteryFull
            || (Battery.StateOfCharge >= RobotSpecs.ResumeWorkFraction - 1e-6 && CoolSoc >= RobotSpecs.ReturnToChargeFraction + ReserveFraction
                && ChargedFor(TripCharge) && (RelocateCharge <= 0.0 || Battery.StateOfCharge >= RelocateCharge - 1e-3));

        /// <summary>State of charge counting the cold lock still to come.</summary>
        double CoolSoc => Battery.CapacityWh > 0.0 && ColdLockWh > 0.0
            ? System.Math.Max(0.0, Battery.UsableWh - ColdLockWh) / System.Math.Max(1e-9, Battery.CapacityWh * ExpectedColdFactor)
            : Battery.StateOfCharge;

        /// <summary>Its group's maintenance rule: go for repair below this condition (spec v2 §8, set each step).</summary>
        internal double MaintenanceBelow = RobotSpecs.MaintenanceBelowCondition;

        public bool NeedsMaintenance => Condition < MaintenanceBelow || Battery.WornOut || CriticallyDamaged;

        // ---- Colony network (stage E) ----

        /// <summary>Reached the network at the last check. A cut-off robot keeps working on cached rules.</summary>
        public bool Connected { get; internal set; } = true;

        /// <summary>Hours it has been cut off (0 while connected).</summary>
        public double HoursOffline { get; internal set; }

        /// <summary>
        /// The program and priorities it synced last time it was connected: what it follows while cut off, however
        /// the player changes the group meanwhile. Null until the first sync.
        /// </summary>
        public OperatingProgram CachedProgram { get; internal set; }
        internal readonly System.Collections.Generic.Dictionary<TaskKind, TaskPriority> CachedPriorities =
            new System.Collections.Generic.Dictionary<TaskKind, TaskPriority>();

        /// <summary>Survey and measurement results it found while cut off, waiting to sync (counts; the data itself lands at once in this stage).</summary>
        public int UnsyncedFindings { get; internal set; }

        /// <summary>Heater or cooler power now, W (0 inside the operating range or in shelter).</summary>
        public double HeaterW { get; internal set; }
        /// <summary>Electrical power the robot drew for driving or work in the last step, W (the body keeps a share of it as heat).</summary>
        internal double ActiveW;
        /// <summary>The robot stands at the lander, a battery yard, a charging station or a Workshop.</summary>
        public bool Sheltered { get; internal set; }
        /// <summary>Hours the battery lasts at the heater draw (infinity when there is none).</summary>
        public double ThermalHoursLeft { get; internal set; } = double.PositiveInfinity;
        /// <summary>Hours spent outside the range with an empty battery (saved from version 49); the robot is destroyed at <see cref="RobotThermal.DestroyAfterHours"/>.</summary>
        public double ExposedEmptyHours { get; internal set; }
        /// <summary>The robot's body temperature, C (saved from version 63): held at the operating limit by its heater or cooler while it has energy, following the air at tau = m cp / G while it hibernates with an empty battery (S1).</summary>
        public double BodyTempC { get; internal set; } = RobotThermal.ShelterBatteryC;
        /// <summary>True while the robot hibernates outside shelter with an empty battery.</summary>
        public bool Hibernating { get; internal set; }
        /// <summary>Hours until its body reaches the storage limit at the current air temperature (infinity when it will not).</summary>
        public double HibernationHoursLeft { get; internal set; } = double.PositiveInfinity;
        /// <summary>The battery's own temperature, C (saved from version 50). It follows the shelter, the held limit or the air.</summary>
        public double BatteryTempC { get; internal set; } = RobotThermal.ShelterBatteryC;
        /// <summary>At a charger with a battery too cold (or too hot) to take a charge: it is being warmed first.</summary>
        public bool WarmingUp { get; internal set; }
        /// <summary>The warning for this stretch of cold or heat has been given.</summary>
        public bool ThermalWarned { get; internal set; }

        /// <summary>
        /// The rulebook version the colony network last synced to this robot (0: none yet). It follows that version while cut
        /// off, whatever the player publishes meanwhile (mission operations 5.2, U2).
        /// </summary>
        public int SyncedRulebookVersion { get; internal set; }

        /// <summary>The colony's needs at its last sync: an AI level 2+ robot keeps working by them while cut off.</summary>
        public ColonyNeeds CachedNeeds { get; internal set; }

        /// <summary>While cut off: the connected robot it exchanged with at the last check (nearby exchange), or null.</summary>
        public int? ExchangeVia { get; internal set; }

        /// <summary>Free to take colony work: not shut down, charging, in maintenance or low on charge.</summary>
        public bool Available => Activity == RobotActivity.None && !IsShutDown && !NeedsCharge && !ManualTarget.HasValue && !StormHold;

        /// <summary>A storm is over this robot (wind above the local 98th percentile): it does no outdoor work and goes to shelter (Weather W5, decided 2026-11-24). Not saved: set again each step.</summary>
        public bool StormHold { get; internal set; }

        public RobotState State =>
            IsShutDown ? RobotState.Shutdown
            : Activity == RobotActivity.Charging ? RobotState.Charging
            : Activity == RobotActivity.Maintenance ? RobotState.Maintenance
            : Task.HasValue ? RobotState.Working
            : ReturningVia.HasValue ? RobotState.Returning : RobotState.Idle;

        /// <summary>On a move toward work through chargers with no task (a far-task move or heading back): the next charger it drives to; null otherwise.</summary>
        public int? ReturningVia => !Task.HasValue && !IsShutDown && Activity == RobotActivity.None ? RelocateTo : null;

        /// <summary>The tile it is moving toward on such a move: the work, or home when it heads home; null when it is not on one.</summary>
        public int? ReturningTo => !ReturningVia.HasValue ? (int?)null : ReturnGoal ?? (RelocateFor.HasValue ? RelocateFor.Value.Tile : (int?)null);

        /// <summary>The robot's own program, or null to follow its group.</summary>
        public OperatingProgram? ProgramOverride { get; internal set; }

        /// <summary>The robot's own priority for a kind of task, or null to follow its group.</summary>
        public TaskPriority? PriorityOverride(TaskKind kind) =>
            PriorityOverrides.TryGetValue(kind, out TaskPriority p) ? p : (TaskPriority?)null;

        public bool HasOverrides => ProgramOverride.HasValue || PriorityOverrides.Count > 0;
    }
}
