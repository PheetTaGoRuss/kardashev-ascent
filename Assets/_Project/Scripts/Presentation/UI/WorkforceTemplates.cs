using System;
using System.Collections.Generic;
using KardashevAscent.Simulation.Robots;
using UnityEngine;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// A group's settings as a template (workforce v2 stage G): the priority of every task kind, the tie order, the
    /// operating program and the repair rule. The facility tile is left out: it belongs to one place, not to a style of work.
    /// </summary>
    [Serializable]
    public sealed class GroupTemplate
    {
        public string Name;
        public bool BuiltIn;
        /// <summary>One TaskPriority per TaskKind, in enum order.</summary>
        public int[] Priorities;
        public int Program;
        public double MaintenanceBelow;
        /// <summary>Tie order as TaskKind ints; empty = the default order.</summary>
        public int[] Ranking = new int[0];
    }

    [Serializable]
    sealed class TemplateFile { public List<GroupTemplate> Templates = new List<GroupTemplate>(); }

    /// <summary>
    /// Built-in presets and the player's own templates. The player's templates live in PlayerPrefs (this machine, shared
    /// by every save): a template stored inside the save needs a Simulation change (see the stage G PR). Applying one
    /// uses only the existing Workforce setters.
    /// </summary>
    public static class WorkforceTemplates
    {
        const string PrefsKey = "workforce.groupTemplates.v1";
        static readonly TaskKind[] Kinds = (TaskKind[])Enum.GetValues(typeof(TaskKind));
        static TemplateFile user;

        public static GroupTemplate Capture(RobotGroup g, string name)
        {
            var t = new GroupTemplate { Name = name, Priorities = new int[Kinds.Length], Program = (int)g.Program, MaintenanceBelow = g.MaintenanceBelow };
            for (int i = 0; i < Kinds.Length; i++) t.Priorities[i] = (int)g.PriorityOf(Kinds[i]);
            if (g.HasCustomRanking)
            {
                List<TaskKind> order = g.RankedKinds();
                t.Ranking = new int[order.Count];
                for (int i = 0; i < order.Count; i++) t.Ranking[i] = (int)order[i];
            }
            return t;
        }

        /// <summary>Built-in presets first, then the player's. Game-rule placeholders (TBD): they change only which task a group prefers, never the simulation's numbers.</summary>
        public static List<GroupTemplate> All()
        {
            List<GroupTemplate> list = BuiltIns();
            Load();
            list.AddRange(user.Templates);
            return list;
        }

        static List<GroupTemplate> BuiltIns() => new List<GroupTemplate>
        {
            Preset("Balanced", 0.30, TaskPriority.Normal),
            Preset("Construction first", 0.30, TaskPriority.Low, (TaskKind.Build, TaskPriority.High), (TaskKind.Electrical, TaskPriority.High),
                (TaskKind.Salvage, TaskPriority.Normal), (TaskKind.Adjust, TaskPriority.Normal), (TaskKind.Manufacture, TaskPriority.Normal)),
            Preset("Mining and hauling", 0.30, TaskPriority.Low, (TaskKind.Mine, TaskPriority.High), (TaskKind.Excavate, TaskPriority.High),
                (TaskKind.Haul, TaskPriority.High), (TaskKind.Build, TaskPriority.Normal), (TaskKind.Survey, TaskPriority.Normal)),
            Preset("Research", 0.30, TaskPriority.Low, (TaskKind.Measure, TaskPriority.High), (TaskKind.Experiment, TaskPriority.High),
                (TaskKind.Survey, TaskPriority.High), (TaskKind.Manufacture, TaskPriority.Normal)),
            Preset("Careful (repair at 50 %)", 0.50, TaskPriority.Normal),
        };

        static GroupTemplate Preset(string name, double repairBelow, TaskPriority others, params (TaskKind Kind, TaskPriority Priority)[] set)
        {
            var t = new GroupTemplate { Name = name, BuiltIn = true, Priorities = new int[Kinds.Length], Program = (int)OperatingProgram.Priority, MaintenanceBelow = repairBelow };
            for (int i = 0; i < Kinds.Length; i++)
            {
                TaskPriority p = others;
                foreach (var s in set) if (s.Kind == Kinds[i]) p = s.Priority;
                t.Priorities[i] = (int)p;
            }
            return t;
        }

        /// <summary>Save (or replace, by name) one of the player's templates. Returns false for an empty name or a built-in's name.</summary>
        public static bool Save(GroupTemplate t)
        {
            if (t == null || string.IsNullOrWhiteSpace(t.Name)) return false;
            t.Name = t.Name.Trim();
            foreach (GroupTemplate b in BuiltIns())
                if (string.Equals(b.Name, t.Name, StringComparison.OrdinalIgnoreCase)) return false;
            Load();
            user.Templates.RemoveAll(x => string.Equals(x.Name, t.Name, StringComparison.OrdinalIgnoreCase));
            user.Templates.Add(t);
            Store();
            return true;
        }

        public static bool Delete(string name)
        {
            Load();
            bool removed = user.Templates.RemoveAll(x => x.Name == name) > 0;
            if (removed) Store();
            return removed;
        }

        /// <summary>Apply to a group through the existing setters. Returns the number of settings that changed.</summary>
        public static int Apply(Workforce w, int groupId, GroupTemplate t)
        {
            RobotGroup g = w.GetGroup(groupId);
            if (g == null || t == null || t.Priorities == null) return 0;
            int changed = 0;
            for (int i = 0; i < Kinds.Length && i < t.Priorities.Length; i++)
            {
                var p = (TaskPriority)t.Priorities[i];
                if (g.PriorityOf(Kinds[i]) != p && w.SetGroupPriority(groupId, Kinds[i], p)) changed++;
            }
            var program = (OperatingProgram)t.Program;
            if (g.Program != program && w.SetGroupProgram(groupId, program)) changed++;
            if (Math.Abs(g.MaintenanceBelow - t.MaintenanceBelow) > 1e-6 && w.SetGroupMaintenance(groupId, t.MaintenanceBelow)) changed++;
            if (t.Ranking == null || t.Ranking.Length == 0)
            {
                if (g.HasCustomRanking && w.ResetRanking(groupId)) changed++;
            }
            else
            {
                for (int target = 0; target < t.Ranking.Length; target++)
                {
                    var kind = (TaskKind)t.Ranking[target];
                    for (int guard = 0; guard < Kinds.Length; guard++)
                    {
                        if (g.RankedKinds().IndexOf(kind) <= target || !w.RaiseInRanking(groupId, kind)) break;
                        changed++;
                    }
                }
            }
            return changed;
        }

        static void Load()
        {
            if (user != null) return;
            user = new TemplateFile();
            try
            {
                string json = PlayerPrefs.GetString(PrefsKey, "");
                if (json.Length > 0)
                {
                    TemplateFile f = JsonUtility.FromJson<TemplateFile>(json);
                    if (f != null && f.Templates != null)
                        foreach (GroupTemplate t in f.Templates)
                            if (t != null && t.Priorities != null && !string.IsNullOrWhiteSpace(t.Name)) user.Templates.Add(t);
                }
            }
            catch (Exception) { /* a broken stored value just means no templates */ }
        }

        static void Store()
        {
            try { PlayerPrefs.SetString(PrefsKey, JsonUtility.ToJson(user)); PlayerPrefs.Save(); }
            catch (Exception) { /* storage unavailable: the templates last for this session */ }
        }
    }
}
