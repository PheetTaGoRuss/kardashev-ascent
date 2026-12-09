using System;
using System.Collections.Generic;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>What an unlock opens.</summary>
    public enum UnlockGroup { Building, Robot, Module, Capability, PanelTier, Experiment, Material, GroupSize }

    /// <summary>One row of the unlock table: what opens, at which milestone, in words for the UI.</summary>
    public readonly struct Unlock
    {
        public readonly string Key;
        public readonly UnlockGroup Group;
        public readonly int Milestone;
        public readonly string Name;
        public readonly string Summary;

        public Unlock(UnlockGroup group, string id, int milestone, string name, string summary)
        {
            Group = group; Key = Unlocks.KeyOf(group, id); Milestone = milestone; Name = name; Summary = summary;
        }
    }

    /// <summary>
    /// Every milestone unlock in one table (director 2026-12-09, item 4): the simulation's gates, the UI's "what opens next" and the tests all
    /// read it. All milestones are game rules (TBD). Something with no row is open from the start, except robot kinds, modules and refined
    /// substitutes, which stay closed without a row (they are opt-in). Knowledge gates (experiments needed first) are not milestones and stay
    /// in KnowledgeBlocker.
    /// </summary>
    public static class Unlocks
    {
        public static readonly Unlock[] All =
        {
            // milestone 0: open from the start (listed so the opt-in groups have a row)
            new Unlock(UnlockGroup.Robot, nameof(RobotKind.General), 0, "General robots", "The all-rounders you land with."),
            new Unlock(UnlockGroup.Module, nameof(RobotModule.Boat), 0, "Boat hull", "Robots work on water (floating solar)."),
            new Unlock(UnlockGroup.Material, nameof(Material.Aluminium), 0, "Aluminium refining", "Stands in for copper in wires."),
            new Unlock(UnlockGroup.Material, nameof(Material.Sodium), 0, "Sodium refining", "Stands in for lithium in batteries."),
            new Unlock(UnlockGroup.Material, nameof(Material.Slag), 0, "Slag", "What refining leaves behind."),

            // milestone 1
            new Unlock(UnlockGroup.Building, nameof(BuildingType.HighVoltageLine), 1, "High-voltage lines", "500 kV: far more power along a link."),
            new Unlock(UnlockGroup.Building, nameof(BuildingType.TidalBarrage), 1, "Tidal barrages", "Dam a surveyed bay for tidal power."),
            new Unlock(UnlockGroup.Robot, nameof(RobotKind.Construction), 1, "Construction robots", "Specialist builders."),
            new Unlock(UnlockGroup.Robot, nameof(RobotKind.Mining), 1, "Mining robots", "Specialist miners."),
            new Unlock(UnlockGroup.Robot, nameof(RobotKind.Research), 1, "Research robots", "Specialist surveyors."),

            // milestone 2
            new Unlock(UnlockGroup.Building, nameof(BuildingType.AcLine), 2, "AC lines", "Alternating current, with converters to join the DC grid."),
            new Unlock(UnlockGroup.Building, nameof(BuildingType.Transformer), 2, "Transformers", "Join the two AC classes."),
            new Unlock(UnlockGroup.Building, nameof(BuildingType.Inverter), 2, "Inverters", "DC to AC."),
            new Unlock(UnlockGroup.Building, nameof(BuildingType.Rectifier), 2, "Rectifiers", "AC to DC."),
            new Unlock(UnlockGroup.Building, nameof(BuildingType.Recycler), 2, "The Recycler", "Turns scrap back into materials."),
            new Unlock(UnlockGroup.Experiment, nameof(ExperimentKind.ReactorLicence), 2, "The reactor licence", "The experiment that allows fission reactors."),
            new Unlock(UnlockGroup.Robot, nameof(RobotKind.Maintenance), 2, "Maintenance robots", "Keep the colony repaired."),
            new Unlock(UnlockGroup.Robot, nameof(RobotKind.Transport), 2, "Transport robots", "The haulers."),
            new Unlock(UnlockGroup.Module, nameof(RobotModule.BigBattery), 2, "Big battery module", "Robots work longer between charges."),
            new Unlock(UnlockGroup.Module, nameof(RobotModule.ThermalInsulation), 2, "Thermal insulation module", "Batteries stay warm in the cold."),
            new Unlock(UnlockGroup.GroupSize, "2", 2, "Bigger robot groups", "Two more robots per group."),

            // milestone 3
            new Unlock(UnlockGroup.Building, nameof(BuildingType.HydrogenStore), 3, "Hydrogen store", "Water split on spare power; a fuel cell gives about 30 % back, for weeks."),
            new Unlock(UnlockGroup.Building, nameof(BuildingType.District), 3, "Districts", "Load centres that use the power made within their radius."),
            new Unlock(UnlockGroup.PanelTier, "1", 3, "Solar farms", "Each slot's panels cover 1 km²."),
            new Unlock(UnlockGroup.Module, nameof(RobotModule.FastDrive), 3, "Fast drive module", "Stronger motors."),
            new Unlock(UnlockGroup.Module, nameof(RobotModule.Shielding), 3, "Shielding module", "Less wear from flares."),

            // milestone 4
            new Unlock(UnlockGroup.Module, nameof(RobotModule.Processor), 4, "Processor upgrade", "Onboard AI level 2."),
            new Unlock(UnlockGroup.Capability, "Mining.Salvage", CapabilityMilestone(RobotKind.Mining, TaskKind.Salvage), "Mining robots salvage", "A second job for miners."),
            new Unlock(UnlockGroup.Capability, "Research.Mine", CapabilityMilestone(RobotKind.Research, TaskKind.Mine), "Research robots mine", "A second job for surveyors."),
            new Unlock(UnlockGroup.GroupSize, "4", 4, "Bigger robot groups", "Two more robots per group."),

            // milestone 5
            new Unlock(UnlockGroup.PanelTier, "2", 5, "Solar parks", "Each slot's panels cover 100 km²."),
            new Unlock(UnlockGroup.Capability, "Construction.Survey", CapabilityMilestone(RobotKind.Construction, TaskKind.Survey), "Construction robots survey", "A second job for builders."),
            new Unlock(UnlockGroup.Capability, "Maintenance.Build", CapabilityMilestone(RobotKind.Maintenance, TaskKind.Build), "Maintenance robots build", "A second job for repairers."),

            // milestone 6
            new Unlock(UnlockGroup.Building, nameof(BuildingType.Metropolis), 6, "Metropolises", "A District grows into one: 8-hop radius, five times the cap."),
            new Unlock(UnlockGroup.Module, nameof(RobotModule.AdvancedProcessor), 6, "Advanced processor", "Onboard AI level 3."),
            new Unlock(UnlockGroup.GroupSize, "6", 6, "Bigger robot groups", "Two more robots per group."),

            // milestone 7
            new Unlock(UnlockGroup.PanelTier, "3", 7, "Solar arrays", "Each slot's panels cover 1,000 km²."),

            // milestone 8
            new Unlock(UnlockGroup.Building, nameof(BuildingType.MassDriver), 8, "The Mass Driver", "Launches material to orbit (up to 10 GW each); it starts the stellar stage."),
            new Unlock(UnlockGroup.PanelTier, "4", 8, "Solar regions", "Tandem cells (30 %) covering half the ground under them."),

            // milestone 9
            new Unlock(UnlockGroup.Building, nameof(BuildingType.Rectenna), 9, "Orbital solar power", "Launched aluminium becomes collectors in orbit, beaming to a rectenna day and night."),
        };

        static Dictionary<string, Unlock> byKey;

        static Dictionary<string, Unlock> ByKey
        {
            get
            {
                if (byKey != null) return byKey;
                var d = new Dictionary<string, Unlock>();
                foreach (var u in All)
                {
                    if (d.ContainsKey(u.Key)) throw new InvalidOperationException($"Unlock table: {u.Key} twice");
                    d[u.Key] = u;
                }
                return byKey = d;
            }
        }

        public static string KeyOf(UnlockGroup group, string id) => group + ":" + id;

        /// <summary>The row for a key, if there is one.</summary>
        public static bool TryGet(UnlockGroup group, string id, out Unlock row) => ByKey.TryGetValue(KeyOf(group, id), out row);

        static int Open(UnlockGroup g, string id) => TryGet(g, id, out var r) ? r.Milestone : 0;
        static int OptIn(UnlockGroup g, string id) => TryGet(g, id, out var r) ? r.Milestone : int.MaxValue;

        /// <summary>Milestone that opens a building (0 when it has no row).</summary>
        public static int Of(BuildingType type) => Open(UnlockGroup.Building, type.ToString());
        /// <summary>Milestone that opens making a robot kind (never, without a row).</summary>
        public static int Of(RobotKind kind) => OptIn(UnlockGroup.Robot, kind.ToString());
        /// <summary>Milestone that opens a robot module (never, without a row).</summary>
        public static int Of(RobotModule module) => OptIn(UnlockGroup.Module, module.ToString());
        /// <summary>Milestone that opens refining a substitute material (never, without a row).</summary>
        public static int Of(Material refined) => OptIn(UnlockGroup.Material, refined.ToString());
        /// <summary>Milestone that opens an experiment (0 when it has no row).</summary>
        public static int Of(ExperimentKind kind) => Open(UnlockGroup.Experiment, kind.ToString());
        /// <summary>Milestone that opens a robot's secondary job (0 when it has no row).</summary>
        /// <summary>A secondary job's milestone as the robot catalogue states it (Robots sits below Game, so the catalogue keeps the number and the table reads it).</summary>
        static int CapabilityMilestone(RobotKind robot, TaskKind task)
        {
            foreach (var c in RobotCatalog.Capabilities) if (c.Robot == robot && c.Task == task && c.UnlockMilestone > 0) return c.UnlockMilestone;
            throw new System.InvalidOperationException($"no secondary job {robot}.{task} in the robot catalogue");
        }
        public static int Of(RobotKind robot, TaskKind task) => Open(UnlockGroup.Capability, robot + "." + task);
        /// <summary>Milestone that opens a panel tier (tier 0 is the start).</summary>
        public static int OfPanelTier(int tier) => tier == 0 ? 0 : OptIn(UnlockGroup.PanelTier, tier.ToString());

        /// <summary>How many group-size steps these milestones have opened.</summary>
        public static int GroupSizeSteps(int milestones)
        {
            int n = 0;
            foreach (var u in All) if (u.Group == UnlockGroup.GroupSize && milestones >= u.Milestone) n++;
            return n;
        }

        /// <summary>What a milestone opens, in table order (for the milestone toast and the guide's "what opens next").</summary>
        public static IEnumerable<Unlock> At(int milestone)
        {
            foreach (var u in All) if (u.Milestone == milestone) yield return u;
        }
    }
}
