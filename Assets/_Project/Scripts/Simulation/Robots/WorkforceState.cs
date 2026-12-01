using System;
using System.Collections.Generic;

namespace KardashevAscent.Simulation.Robots
{
    /// <summary>The workforce in a saved game (save version 7). Public fields and lists so JsonUtility can write it.</summary>
    [Serializable]
    public sealed class WorkforceState
    {
        public int NextRobotId;
        public int NextGroupId;
        public int GroupCapacity;
        public List<RobotRecord> Robots = new List<RobotRecord>();
        public List<GroupRecord> Groups = new List<GroupRecord>();
        /// <summary>Version 72: the player's group templates, kept with the save (older saves have none).</summary>
        public List<GroupTemplateRecord> Templates = new List<GroupTemplateRecord>();
    }

    /// <summary>A group's settings kept as a template (workforce v2 stage G): task priorities, tie order, operating program, repair rule. The facility tile is left out.</summary>
    [Serializable]
    public sealed class GroupTemplateRecord
    {
        public string Name;
        /// <summary>One TaskPriority per TaskKind, in enum order.</summary>
        public int[] Priorities = new int[0];
        public int Program;
        public double MaintenanceBelow;
        /// <summary>Tie order as TaskKind ints; empty = the default order.</summary>
        public int[] Ranking = new int[0];
    }

    [Serializable]
    public sealed class RobotRecord
    {
        public int Id;
        public string Name;
        public RobotKind Kind;
        public int GroupId;
        public int Tile;
        public bool HasTask;
        public TaskKind TaskKind;
        public int TaskTile;
        public int TaskSlot;
        public bool OnTemporaryTask;
        /// <summary>Colony network (stage E, save version 22).</summary>
        public bool Connected = true;
        public double HoursOffline;
        /// <summary>Save version 41: the rulebook version this robot runs.</summary>
        public int SyncedRulebookVersion;
        public OperatingProgram CachedProgram;
        public List<PriorityRecord> CachedPriorities = new List<PriorityRecord>();
        public int UnsyncedFindings;
        /// <summary>Save version 49: hours outside the operating range with an empty battery.</summary>
        public double ExposedEmptyHours;
        /// <summary>Save version 50: the battery temperature, C.</summary>
        public double BatteryTempC = 15.0;
        /// <summary>Version 63: the body temperature (older saves start at 15 C).</summary>
        public double BodyTempC = 15.0;
        /// <summary>Stage E second part (save version 25): the colony's needs at the last sync.</summary>
        public bool CachedBrownoutRisk;
        public bool CachedSitesWaiting;
        public bool HasProgramOverride;
        public OperatingProgram ProgramOverride;
        public List<PriorityRecord> PriorityOverrides = new List<PriorityRecord>();
        /// <summary>True when battery, condition and activity below were saved (save version 8).</summary>
        public bool HasUpkeep;
        public double BatteryStoredWh;
        public double BatteryDeliveredWh;
        public double Condition;
        public RobotActivity Activity;
        public bool HasFacility;
        public int FacilityTile;
        public int FacilitySlot;
        /// <summary>Phase 3b (save version 10): upgrades and battery chemistry.</summary>
        public RobotModule Modules;
        public bool SodiumBattery;
        /// <summary>Movement (save version 12): the tiles still to drive, progress across the next one, and a player's target.</summary>
        public List<int> Route = new List<int>();
        public double HopProgress;
        public bool HasManualTarget;
        public int ManualTarget;
        /// <summary>Stage A (save version 13): critical operational damage.</summary>
        public bool CriticallyDamaged;
        /// <summary>Stage B (save version 14): the player's reservation and the task to go back to.</summary>
        public bool HasReserved;
        public TaskKind ReservedKind;
        public int ReservedTile;
        public int ReservedSlot;
        public bool HasResume;
        public TaskKind ResumeKind;
        public int ResumeTile;
        public int ResumeSlot;
        /// <summary>Stage D (save version 15): battery ageing by depth of discharge.</summary>
        public bool HasBatteryAgeing;
        public double BatteryDamage;
        public double BatteryCycleTop;
        public double BatteryCycleLow;
        public int BatteryZeroDischarges;
    }

    /// <summary>A Workshop job in a saved game (version 10); its recipe is rebuilt from these fields.</summary>
    [Serializable]
    public sealed class JobRecord
    {
        public JobKind Kind;
        public RobotKind RobotKind;
        public bool SodiumBattery;
        public bool AluminiumWiring;
        public int RobotId;
        /// <summary>Version 64: the wreck a rebuild comes from.</summary>
        public int WreckId;
        public RobotModule Module;
        /// <summary>Version 70: a Component job's part, the robot order it belongs to, and the parts an Assemble job holds.</summary>
        public ComponentKind Component;
        public int OrderId;
        public List<ComponentKind> Held = new List<ComponentKind>();
        public Resources.Material Output;
        public double OutputKg;
        public double DoneHours;
    }

    [Serializable]
    public sealed class GroupRecord
    {
        public int Id;
        public string Name;
        public bool Automatic;
        public RobotKind AutoKind;
        public OperatingProgram Program;
        public GroupState State;
        public bool HasInterruptTask;
        public TaskKind InterruptKind;
        public int InterruptTile;
        public int InterruptSlot;
        public List<PriorityRecord> Priorities = new List<PriorityRecord>();
        /// <summary>Phase 4 (save version 11): facility, own ranking and task queue.</summary>
        public bool HasFacility;
        public int FacilityTile;
        public List<TaskKind> Ranking = new List<TaskKind>();
        public List<QueueItemRecord> Queue = new List<QueueItemRecord>();
        /// <summary>Stage D (save version 15): the group's maintenance rule (0: default).</summary>
        public double MaintenanceBelow;
    }

    [Serializable]
    public sealed class QueueItemRecord
    {
        public TaskKind Kind;
        public int Tile;
        public int Slot;
    }

    [Serializable]
    public sealed class PriorityRecord
    {
        public TaskKind Kind;
        public TaskPriority Priority;
    }

    /// <summary>A panel the player asked a robot to turn to new angles (save version 17), radians.</summary>
    [Serializable]
    public sealed class AdjustOrderRecord
    {
        public int Tile;
        public int Slot;
        public double Tilt;
        public double Azimuth;
    }

    /// <summary>A building the player asked a robot to take down (save version 7).</summary>
    [Serializable]
    public sealed class SalvageOrderRecord
    {
        public int Tile;
        public int Slot;
    }
}
