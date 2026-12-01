using System;
using System.Collections.Generic;
using KardashevAscent.Simulation.Resources;

namespace KardashevAscent.Simulation.Robots
{
    /// <summary>Upgrades fitted at the Workshop (design D14: modules are upgrade slots, not separately worn parts).</summary>
    [Flags]
    public enum RobotModule
    {
        None = 0,
        /// <summary>A bigger battery pack: capacity × <see cref="RobotTech.BigBatteryFactor"/>.</summary>
        BigBattery = 1,
        /// <summary>Stronger motors: survey, mining and Workshop work × <see cref="RobotTech.FastDriveFactor"/>.</summary>
        FastDrive = 2,
        /// <summary>Shielding against flares: flare wear × <see cref="RobotTech.ShieldingFactor"/>.</summary>
        Shielding = 4,
        /// <summary>Thermal insulation: the battery stays at least at <see cref="RobotTech.InsulatedBatteryC"/> (spec v2 §11).</summary>
        ThermalInsulation = 8,
        /// <summary>A processor upgrade: onboard AI level 2 (workforce v2 stage E). Needs colony computing to use it.</summary>
        Processor = 16,
        /// <summary>An advanced processor: onboard AI level 3. Needs <see cref="Processor"/> first.</summary>
        AdvancedProcessor = 32,
        /// <summary>
        /// A boat hull and propeller: the robot crosses open water and builds floating panels (director, 2026-11-14).
        /// Saved as a flag: add new modules after it, never before.
        /// </summary>
        Boat = 64,
    }

    /// <summary>
    /// A part a robot is assembled from (workforce v2 stage F, part 1). Saved as an int: add new kinds after the last, never before. Recipes are TBD placeholders that add up
    /// exactly to the old whole-robot recipe (<see cref="RobotTech.Robot"/>), except the Mining kind's tool kit.
    /// </summary>
    public enum ComponentKind { Frame, Drive, PowerPackLi, PowerPackNa, ControlBoard, SensorHead, ToolKit,
        // part 2: one per upgrade module (an upgrade is its component plus a fitting job)
        BatteryModule, MagnetDrive, ShieldPlate, InsulationWrap, ProcessorCore, AdvancedCore, HullKit }

    /// <summary>Saved as an int: new kinds go after the last.</summary>
    public enum JobKind { Robot, Upgrade, Refine, Rebuild, Component, Assemble, Fit }

    /// <summary>
    /// What a Workshop job takes: materials (kg), electricity (Wh, drawn from the grid while the job is worked) and
    /// robot work (hours).
    /// </summary>
    public sealed class Recipe
    {
        public readonly List<(Material Material, double Kg)> Inputs = new List<(Material, double)>();
        public double EnergyWh;
        public double WorkHours;

        public Recipe Add(Material m, double kg)
        {
            if (kg > 0.0) Inputs.Add((m, kg));
            return this;
        }
    }

    /// <summary>One job in the Workshop queue. Inputs are taken when it is ordered and given back if it is cancelled.</summary>
    public sealed class ManufacturingJob
    {
        public JobKind Kind;
        public RobotKind RobotKind;
        public bool SodiumBattery;
        public bool AluminiumWiring;
        public int RobotId;
        /// <summary>For a rebuild: the recovered wreck the robot comes back from (A2).</summary>
        public int WreckId;
        public RobotModule Module;
        /// <summary>For a Component job: the part made.</summary>
        public ComponentKind Component;
        /// <summary>The robot order a Component or Assemble job belongs to (0: a part made for stock).</summary>
        public int OrderId;
        /// <summary>For an Assemble job: the parts reserved for this robot so far.</summary>
        public List<ComponentKind> Held = new List<ComponentKind>();
        public Material Output;
        public double OutputKg;
        public Recipe Recipe;
        public double DoneHours;

        public double Progress => Recipe.WorkHours > 0.0 ? Math.Min(1.0, DoneHours / Recipe.WorkHours) : 1.0;

        public string Describe()
        {
            switch (Kind)
            {
                case JobKind.Robot:
                    return $"{RobotKind} robot ({(SodiumBattery ? "Na-ion" : "Li-ion")} battery, {(AluminiumWiring ? "aluminium" : "copper")} wiring)";
                case JobKind.Upgrade:
                    return $"{RobotTech.ModuleName(Module)} for R{RobotId}";
                case JobKind.Rebuild:
                    return $"{RobotKind} robot rebuilt from the wreck of robot {RobotId}";
                case JobKind.Component:
                    return $"{RobotTech.ComponentName(Component)}" + (OrderId > 0 ? $" for robot order {OrderId}" : " for stock");
                case JobKind.Fit:
                    return $"Fit {RobotTech.ModuleName(Module)} to R{RobotId}" + (RobotTech.HasAllParts(this) ? "" : " (waiting for the part)");
                case JobKind.Assemble:
                    return $"Assemble a {RobotKind} robot ({(SodiumBattery ? "Na-ion" : "Li-ion")} battery, {(AluminiumWiring ? "aluminium" : "copper")} wiring), order {OrderId}"
                           + (RobotTech.HasAllParts(this) ? "" : " (waiting for parts)");
                default:
                    return $"{OutputKg:0} kg {Materials.Name(Output).ToLowerInvariant()}";
            }
        }
    }

    /// <summary>
    /// Technology (design D8): milestones (energy quotas, D7) decide what the Workshop can make; recipes and module
    /// effects. Every number here is a TBD placeholder (D4) except where a source is named.
    /// </summary>
    public static class RobotTech
    {
        // ---- Unlocks by milestone (TBD) ----

        /// <summary>Milestone that unlocks making each robot kind. Transport robots (the haulers) unlock at milestone 2 with the Maintenance kind (game rule, TBD).</summary>
        public static int UnlockMilestone(RobotKind kind)
        {
            switch (kind)
            {
                case RobotKind.General: return 0;
                case RobotKind.Construction:
                case RobotKind.Mining:
                case RobotKind.Research: return 1;
                case RobotKind.Maintenance:
                case RobotKind.Transport: return 2;
                default: return int.MaxValue;
            }
        }

        public static int UnlockMilestone(RobotModule module) =>
            module == RobotModule.BigBattery || module == RobotModule.ThermalInsulation ? 2
            : module == RobotModule.FastDrive || module == RobotModule.Shielding ? 3
            : module == RobotModule.Processor ? ProcessorMilestone
            : module == RobotModule.AdvancedProcessor ? AdvancedProcessorMilestone
            : module == RobotModule.Boat ? 0 : int.MaxValue;   // boats from the start: floating solar is available from the start

        /// <summary>Milestones that unlock the processors, until research exists (game rule, TBD).</summary>
        public const int ProcessorMilestone = 4, AdvancedProcessorMilestone = 6;

        /// <summary>An insulated battery is kept at least this warm, °C. TBD.</summary>
        public const double InsulatedBatteryC = 0.0;


        /// <summary>
        /// Refining a substitute: aluminium (for copper) and sodium (for lithium) from the start (director 2026-11-15:
        /// every planet must be startable, and a planet with no copper or lithium ore still has rock).
        /// </summary>
        public static int UnlockMilestone(Material refined) =>
            refined == Material.Aluminium || refined == Material.Sodium || refined == Material.Slag ? 0 : int.MaxValue;

        /// <summary>Group capacity: the placeholder start, +2 at milestones 2, 4 and 6 (TBD).</summary>
        public static int GroupCapacity(int milestones) =>
            Workforce.DefaultGroupCapacity + 2 * ((milestones >= 2 ? 1 : 0) + (milestones >= 4 ? 1 : 0) + (milestones >= 6 ? 1 : 0));

        // ---- Module effects (TBD) ----

        /// <summary>Rare earths in a faster drive's magnets, kg (game rule, TBD).</summary>
        public const double RareEarthPerDriveKg = 2.0;

        public const double BigBatteryFactor = 1.5;
        public const double FastDriveFactor = 1.5;
        public const double ShieldingFactor = 0.5;

        /// <summary>
        /// A Na-ion battery of the same mass holds ~160/250 of a Li-ion one (CATL gen-1 160 Wh/kg vs ~250 Wh/kg Li-ion
        /// cells: docs/physics/notes/energy_sources.md §13).
        /// </summary>
        public const double SodiumCapacityRatio = 160.0 / 250.0;

        public static string ModuleName(RobotModule m) =>
            m == RobotModule.BigBattery ? "Bigger battery" : m == RobotModule.FastDrive ? "Faster drive" : m == RobotModule.Shielding ? "Flare shielding"
            : m == RobotModule.ThermalInsulation ? "Thermal insulation"
            : m == RobotModule.Processor ? "Processor (AI 2)" : m == RobotModule.AdvancedProcessor ? "Advanced processor (AI 3)"
            : m == RobotModule.Boat ? "Boat hull (works on water)" : m.ToString();

        // ---- Recipes (TBD) ----

        /// <summary>
        /// A robot rebuilt from a recovered wreck whose structure survived (A2, decided 2026-11-25, director's delegate): the Workshop reassembles it in a quarter of the time and a tenth of the energy
        /// of a new one (game rules, TBD: the chassis, drives and wiring are there; only the boards and the cell are fitted), from the same materials, which the recovery of the wreck brought home
        /// (mass is kept: nothing is made from nothing).
        /// </summary>
        public static Recipe Rebuild(RobotKind kind, bool fastDrive)
        {
            var r = new Recipe { EnergyWh = 5_000.0, WorkHours = 6.0 };
            foreach (var kv in WreckModel.BillOf(kind, fastDrive)) r.Add(kv.Key, kv.Value);
            return r;
        }

        /// <summary>A new robot.</summary>
        public static Recipe Robot(RobotKind kind, bool sodium, bool aluminium)
        {
            var r = new Recipe { EnergyWh = 50_000.0, WorkHours = 24.0 }
                .Add(Material.Iron, 400.0).Add(Material.Rock, 200.0)
                .Add(aluminium ? Material.Aluminium : Material.Copper, 40.0)
                .Add(sodium ? Material.Sodium : Material.Lithium, sodium ? 6.0 : 2.0);
            if (kind == RobotKind.Mining) r.Add(Material.Iron, 100.0);   // heavier tools
            return r;
        }

        // ---- Components and assembly (workforce v2 stage F, part 1; placeholders, TBD) ----

        public static string ComponentName(ComponentKind c) =>
            c == ComponentKind.Frame ? "Frame" : c == ComponentKind.Drive ? "Drive" : c == ComponentKind.PowerPackLi ? "Li-ion power pack"
            : c == ComponentKind.PowerPackNa ? "Na-ion power pack" : c == ComponentKind.ControlBoard ? "Control board"
            : c == ComponentKind.SensorHead ? "Sensor head" : c == ComponentKind.ToolKit ? "Tool kit"
            : c == ComponentKind.BatteryModule ? "Battery module" : c == ComponentKind.MagnetDrive ? "Magnet drive" : c == ComponentKind.ShieldPlate ? "Shield plate"
            : c == ComponentKind.InsulationWrap ? "Insulation wrap" : c == ComponentKind.ProcessorCore ? "Processor core" : c == ComponentKind.AdvancedCore ? "Advanced core"
            : c == ComponentKind.HullKit ? "Hull kit" : c.ToString();

        /// <summary>The component each upgrade module is made from (workforce v2 stage F part 2); None for the robot parts.</summary>
        public static ComponentKind? ComponentFor(RobotModule m) =>
            m == RobotModule.BigBattery ? ComponentKind.BatteryModule : m == RobotModule.FastDrive ? ComponentKind.MagnetDrive : m == RobotModule.Shielding ? ComponentKind.ShieldPlate
            : m == RobotModule.ThermalInsulation ? ComponentKind.InsulationWrap : m == RobotModule.Processor ? ComponentKind.ProcessorCore
            : m == RobotModule.AdvancedProcessor ? ComponentKind.AdvancedCore : m == RobotModule.Boat ? ComponentKind.HullKit : (ComponentKind?)null;

        /// <summary>The module a component is made for, or None.</summary>
        public static RobotModule ModuleOf(ComponentKind c) =>
            c == ComponentKind.BatteryModule ? RobotModule.BigBattery : c == ComponentKind.MagnetDrive ? RobotModule.FastDrive : c == ComponentKind.ShieldPlate ? RobotModule.Shielding
            : c == ComponentKind.InsulationWrap ? RobotModule.ThermalInsulation : c == ComponentKind.ProcessorCore ? RobotModule.Processor
            : c == ComponentKind.AdvancedCore ? RobotModule.AdvancedProcessor : c == ComponentKind.HullKit ? RobotModule.Boat : RobotModule.None;

        /// <summary>Component tier ([rule] TBD): 2 for the robot parts and the simple modules, 3 for magnet drives and processors. A tier-3 part needs its module's milestone.</summary>
        public static int ComponentTier(ComponentKind c) =>
            c == ComponentKind.MagnetDrive || c == ComponentKind.ProcessorCore || c == ComponentKind.AdvancedCore ? 3 : 2;

        /// <summary>The milestone that unlocks ordering a component: its module's for the upgrade parts, 0 for the robot parts.</summary>
        public static int ComponentUnlockMilestone(ComponentKind c) =>
            ModuleOf(c) == RobotModule.None ? 0 : UnlockMilestone(ModuleOf(c));

        /// <summary>Fitting a part to a robot: the rest of an upgrade (the part makes 3 kWh and 3 h of it, the fitting 2 kWh and 3 h).</summary>
        public static Recipe Fitting() => new Recipe { EnergyWh = 2_000.0, WorkHours = 3.0 };

        /// <summary>One part. With <paramref name="aluminium"/> its wiring copper is aluminium. The parts and the assembly add up to <see cref="Robot"/> (kg, Wh and hours), except the tool kit [rule] TBD.</summary>
        public static Recipe Component(ComponentKind c, bool aluminium, bool sodium = false)
        {
            RobotModule module = ModuleOf(c);
            if (module != RobotModule.None)
            {
                // an upgrade part holds the upgrade's materials; the part takes 3 kWh and 3 h of the upgrade's 5 kWh and 6 h
                Recipe up = Upgrade(module, sodium, aluminium);
                var part = new Recipe { EnergyWh = 3_000.0, WorkHours = 3.0 };
                foreach (var (m, kg) in up.Inputs) part.Add(m, kg);
                return part;
            }
            Material cu = aluminium ? Material.Aluminium : Material.Copper;
            switch (c)
            {
                case ComponentKind.Frame: return new Recipe { EnergyWh = 10_000.0, WorkHours = 4.0 }.Add(Material.Iron, 300.0).Add(Material.Rock, 150.0);
                case ComponentKind.Drive: return new Recipe { EnergyWh = 6_000.0, WorkHours = 2.0 }.Add(Material.Iron, 50.0).Add(cu, 10.0);
                case ComponentKind.PowerPackLi: return new Recipe { EnergyWh = 6_000.0, WorkHours = 2.0 }.Add(Material.Lithium, 2.0);
                case ComponentKind.PowerPackNa: return new Recipe { EnergyWh = 6_000.0, WorkHours = 2.0 }.Add(Material.Sodium, 6.0);
                case ComponentKind.ControlBoard:
                case ComponentKind.SensorHead: return new Recipe { EnergyWh = 6_000.0, WorkHours = 3.0 }.Add(cu, 10.0).Add(Material.Rock, 25.0);
                default: return new Recipe { EnergyWh = 2_000.0, WorkHours = 1.0 }.Add(Material.Iron, 100.0);   // ToolKit
            }
        }

        /// <summary>Putting the parts together: no materials.</summary>
        public static Recipe Assembly() => new Recipe { EnergyWh = 10_000.0, WorkHours = 8.0 };

        /// <summary>The parts one robot is assembled from: a frame, two drives, a power pack, a control board, a sensor head (and a tool kit for the Mining kind).</summary>
        public static List<ComponentKind> PartsOf(RobotKind kind, bool sodium)
        {
            var parts = new List<ComponentKind> { ComponentKind.Frame, ComponentKind.Drive, ComponentKind.Drive,
                sodium ? ComponentKind.PowerPackNa : ComponentKind.PowerPackLi, ComponentKind.ControlBoard, ComponentKind.SensorHead };
            if (kind == RobotKind.Mining) parts.Add(ComponentKind.ToolKit);
            return parts;
        }

        /// <summary>True when an Assemble job holds every part its robot needs.</summary>
        public static bool HasAllParts(ManufacturingJob job)
        {
            if (job.Kind == JobKind.Fit)
            {
                ComponentKind? need1 = ComponentFor(job.Module);
                return need1.HasValue && job.Held.Contains(need1.Value);
            }
            var held = new List<ComponentKind>(job.Held);
            foreach (ComponentKind need in PartsOf(job.RobotKind, job.SodiumBattery))
                if (!held.Remove(need)) return false;
            return true;
        }

        public static Recipe Upgrade(RobotModule module, bool sodium, bool aluminium)
        {
            var r = new Recipe { EnergyWh = 5_000.0, WorkHours = 6.0 };
            switch (module)
            {
                case RobotModule.BigBattery: return r.Add(sodium ? Material.Sodium : Material.Lithium, sodium ? 3.0 : 1.0);
                // Stronger motors need NdFeB permanent magnets (about 30 % neodymium by mass): rare earths (TBD amount).
                case RobotModule.FastDrive: return r.Add(aluminium ? Material.Aluminium : Material.Copper, 10.0).Add(Material.Iron, 20.0).Add(Material.RareEarth, RareEarthPerDriveKg);
                case RobotModule.Shielding: return r.Add(Material.Iron, 50.0).Add(Material.Water, 100.0);
                case RobotModule.ThermalInsulation: return r.Add(Material.Rock, 30.0);
                // Processors: copper wiring and silicon from rock (placeholder amounts, TBD).
                case RobotModule.Processor: return r.Add(aluminium ? Material.Aluminium : Material.Copper, 5.0).Add(Material.Rock, 10.0);
                // Chip wiring and bond wire are high-purity aluminium (99.99 % and better): game amount TBD.
                case RobotModule.AdvancedProcessor: return r.Add(aluminium ? Material.Aluminium : Material.Copper, 10.0).Add(Material.Rock, 20.0).Add(Material.PureAluminium, 1.0);
                // A steel hull with sealed floats and a small motor (placeholder amounts, TBD).
                case RobotModule.Boat: return r.Add(Material.Iron, 60.0).Add(Material.Rock, 20.0).Add(aluminium ? Material.Aluminium : Material.Copper, 5.0);
                default: return r;
            }
        }

        /// <summary>Batch size of a refining job, kg.</summary>
        public static double RefineBatchKg(Material output) => output == Material.Aluminium ? 10.0 : 2.0;

        /// <summary>
        /// Aluminium from silicate rock (~16 % Al in anorthosite, so ~6 kg rock per kg; electrolysis ~15 kWh/kg: background
        /// figures, not re-sourced) and sodium from rock (~2 % Na in plagioclase; ~45 kg rock per kg). TBD.
        /// </summary>
        public static Recipe Refine(Material output)
        {
            double kg = RefineBatchKg(output);
            return output == Material.Aluminium
                ? new Recipe { EnergyWh = 15_000.0 * kg, WorkHours = 4.0 }.Add(Material.Rock, 6.0 * kg)
                : new Recipe { EnergyWh = 15_000.0 * kg, WorkHours = 4.0 }.Add(Material.Rock, 45.0 * kg);
        }
    }
}
