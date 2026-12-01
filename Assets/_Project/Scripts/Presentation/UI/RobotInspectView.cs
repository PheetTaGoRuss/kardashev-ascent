using System;
using System.Collections.Generic;
using System.Text;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Robots;
using UnityEngine;
using UnityEngine.UIElements;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// The robot inspection panel (workforce v2 stage G): one robot's attributes, upgrades, battery, AI and program, its
    /// current task with the reason, and its wear. It shows only what the simulation's public API exposes. The content
    /// is collected as plain rows first, so the window rebuilds the panel only when a row's text changes.
    /// </summary>
    public static class RobotInspectView
    {
        public readonly struct Row
        {
            public readonly string Label, Value, Tip;
            public readonly Color? Colour;
            public Row(string label, string value, string tip = null, Color? colour = null) { Label = label; Value = value; Tip = tip; Colour = colour; }
        }

        public sealed class Section
        {
            public string Title;
            public readonly List<Row> Rows = new List<Row>();
            public Section(string title) { Title = title; }
            public Section Add(string label, string value, string tip = null, Color? colour = null) { Rows.Add(new Row(label, value, tip, colour)); return this; }
        }

        static string Pct(double share) => $"{share * 100.0:0} %";

        /// <summary>Camel case to words: "EnergyEfficiency" becomes "Energy efficiency".</summary>
        static string Words(string name)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < name.Length; i++)
            {
                if (i > 0 && char.IsUpper(name[i])) sb.Append(' ').Append(char.ToLowerInvariant(name[i]));
                else sb.Append(name[i]);
            }
            return sb.ToString();
        }

        public static List<Section> Collect(IPlanetSimulation sim, Workforce w, Robot r)
        {
            var sections = new List<Section>();
            RobotGroup group = w.GetGroup(r.GroupId);
            int milestones = sim.MilestonesReached;

            // --- overview ---
            var state = new Section("State");
            state.Add("Kind", r.Kind.ToString());
            state.Add("Group", group != null ? group.Name : "none");
            state.Add("State", r.State + (r.OnTemporaryTask ? " (temporary task)" : ""));
            state.Add("Position", $"tile {r.Tile}" + (r.IsTravelling ? $" → tile {r.Destination} ({r.HopsLeft} to go)" : ""));
            if (r.IsShutDown) state.Add("Shut down", r.Shutdown.ToString(), null, UiPalette.Critical);
            if (r.IsStranded) state.Add("Stranded", "battery empty, out of reach of a charger", null, UiPalette.Critical);
            sections.Add(state);

            // --- attributes ---
            var attributes = new Section("Attributes (1.00 = a General robot)");
            foreach (RobotAttribute a in (RobotAttribute[])Enum.GetValues(typeof(RobotAttribute)))
            {
                double v = r.Attribute(a);
                if (a < RobotAttribute.MiningPower || Math.Abs(v - 1.0) > 0.001)
                    attributes.Add(Words(a.ToString()), $"{v:0.00}");
            }
            var does = new StringBuilder();
            foreach (TaskKind k in (TaskKind[])Enum.GetValues(typeof(TaskKind)))
            {
                double p = RobotCatalog.Productivity(r, k, milestones);
                if (p <= 0.0) continue;
                if (does.Length > 0) does.Append(" · ");
                does.Append($"{k} {p:0.00}x");
            }
            attributes.Add("Work rate now", does.Length > 0 ? does.ToString() : "no task kind", "Productivity per task kind: its attributes, upgrades and condition together.");
            sections.Add(attributes);

            // --- fitted parts (the real list the robot carries), grouped by kind ---
            var modules = new Section("Fitted parts");
            modules.Add("Battery chemistry", r.SodiumBattery ? "sodium-ion" : "lithium-ion");
            IReadOnlyList<ComponentKind> fitted = r.FittedParts;
            if (fitted.Count == 0)
                modules.Add("Parts", "none fitted", "No upgrade parts are fitted to this robot.", UiPalette.Muted);
            else
            {
                var counts = new Dictionary<ComponentKind, int>();
                var order = new List<ComponentKind>();
                foreach (ComponentKind c in fitted)
                {
                    if (!counts.ContainsKey(c)) { counts[c] = 0; order.Add(c); }
                    counts[c]++;
                }
                foreach (ComponentKind c in order)
                    modules.Add(RobotTech.ComponentName(c), (counts[c] > 1 ? $"x{counts[c]} · " : "fitted · ") + $"tier {RobotTech.ComponentTier(c)}",
                        "A part this robot actually carries. The tier is the rule's tier for this part kind.", UiPalette.Good);
            }
            sections.Add(modules);

            // --- resistance, in plain words ---
            RobotResistance res = r.Resistance;
            var resist = new Section("Resistance");
            resist.Add("Radiation shielding", res.Shielded ? "yes" : "no",
                res.Shielded ? $"Flare wear is cut to {Pct(res.FlareWearFactor)} of normal." : "Without shielding, flares wear this robot at the full rate.",
                res.Shielded ? UiPalette.Good : UiPalette.Muted);
            resist.Add("Thermal insulation", res.Insulated ? "yes" : "no",
                res.Insulated && res.InsulatedFloorC.HasValue
                    ? $"The battery is kept at {res.InsulatedFloorC.Value:0} C or warmer."
                    : $"Without insulation, it works in air from {res.ColdLimitC:0} to {res.HeatLimitC:0} C before heating.",
                res.Insulated ? UiPalette.Good : UiPalette.Muted);
            sections.Add(resist);

            // --- battery ---
            RobotBattery b = r.Battery;
            var battery = new Section("Battery");
            battery.Add("Charge", $"{b.UsableWh:0} Wh usable of {b.CapacityWh:0} Wh · {Pct(b.StateOfCharge)}", "Usable charge excludes what the cold locks away.",
                b.StateOfCharge < 0.2 ? UiPalette.Warning : (Color?)null);
            battery.Add("Health", Pct(b.Health) + (b.WornOut ? " · worn out" : ""), $"{b.EquivalentFullCycles:0} full cycles delivered, {b.ZeroDischarges} time(s) run flat.",
                b.WornOut ? UiPalette.Critical : (Color?)null);
            battery.Add("Design capacity", $"{r.DesignBatteryWh:0} Wh (cell {b.NominalWh:0} Wh when new)");
            battery.Add("Cycles", $"{b.EquivalentFullCycles:0} full · {b.ZeroDischarges} run flat");
            if (b.ColdFactor < 0.999) battery.Add("Cold", $"{(1.0 - b.ColdFactor) * 100.0:0} % of capacity locked", null, UiPalette.Warning);
            battery.Add("Cell temperature", $"{r.BatteryTempC:0} C" + (r.WarmingUp ? " · warming up" : ""));
            if (r.Activity == RobotActivity.Charging) battery.Add("Now", "charging");
            sections.Add(battery);

            // --- AI and program ---
            var ai = new Section("AI and program");
            int effective = w.EffectiveAILevel(r);
            ai.Add("AI level", effective == r.AILevel ? r.AILevel.ToString() : $"{effective} (own {r.AILevel}; colony computing is down)");
            ai.Add("Colony link", r.Connected ? "connected" : $"offline for {r.HoursOffline:0.#} h" + (r.ExchangeVia.HasValue ? $" · exchanging via R{r.ExchangeVia.Value}" : ""),
                null, r.Connected ? (Color?)null : UiPalette.Warning);
            if (r.UnsyncedFindings > 0) ai.Add("Unsynced findings", r.UnsyncedFindings.ToString());
            OperatingProgram program = w.EffectiveProgram(r);
            ai.Add("Program", program + (r.ProgramOverride.HasValue ? " (its own)" : " (its group's)"));
            if (!r.Connected) ai.Add("Cached program", r.CachedProgram.ToString(), "What it follows while it cannot reach the network.");
            sections.Add(ai);

            // --- task and reason ---
            var task = new Section("Task");
            task.Add("Doing", WorkforceView.TaskText(sim, r));
            if (r.Task.HasValue)
            {
                WorkTask t = r.Task.Value;
                TaskRecord rec = w.Tasks.Get(t);
                if (rec != null)
                {
                    task.Add("Task state", WorkforceView.StateName(rec.State) + (rec.Capacity > 1 ? $" · crew {rec.Workers}/{rec.Capacity}" : ""));
                    if (rec.Reason.Length > 0) task.Add("Why", rec.Reason);
                    task.Add("Priority", rec.Priority.ToString());
                }
                AssignmentChange? why = null;
                for (int i = w.Changes.Count - 1; i >= 0 && !why.HasValue; i--)
                    if (w.Changes[i].RobotId == r.Id && w.Changes[i].To.HasValue && w.Changes[i].To.Value.Equals(t)) why = w.Changes[i];
                if (why.HasValue) task.Add("Taken because", why.Value.Reason);
                task.Add("Wear on this task", $"x{RobotCatalog.WearFactor(t.Kind):0.0#}", "How hard this kind of work wears a robot, relative to the base rate.");
            }
            else
            {
                task.Add("Why no task", WorkforceView.TaskText(sim, r));
            }
            if (r.ReservedTask.HasValue) task.Add("Reserved for", WorkforceView.Describe(sim, r.ReservedTask.Value));
            if (r.ResumeTask.HasValue) task.Add("Goes back to", WorkforceView.Describe(sim, r.ResumeTask.Value));
            if (r.ManualTarget.HasValue) task.Add("Sent by you to", $"tile {r.ManualTarget.Value}");
            sections.Add(task);

            // --- maintenance and wear ---
            var wear = new Section("Maintenance and wear");
            double repairBelow = group != null ? group.MaintenanceBelow : 0.30;
            wear.Add("Condition", Pct(r.Condition), "Repaired at the lander with build parts when it falls below the group's repair rule.",
                r.Condition < repairBelow ? UiPalette.Warning : (Color?)null);
            wear.Add("Productivity from condition", $"x{RobotCatalog.ConditionFactor(r.Condition):0.00}");
            wear.Add("Group repair rule", $"below {Pct(repairBelow)}");
            wear.Add("Needs maintenance", r.NeedsMaintenance ? (r.Battery.WornOut ? "yes: worn-out battery" : r.CriticallyDamaged ? "yes: critical damage" : "yes") : "no",
                null, r.NeedsMaintenance ? UiPalette.Warning : (Color?)null);
            if (r.Activity == RobotActivity.Maintenance) wear.Add("Now", "being repaired");
            sections.Add(wear);

            // --- environment ---
            var env = new Section("Environment");
            env.Add("Body temperature", $"{r.BodyTempC:0} C" + (r.Sheltered ? " · sheltered" : ""));
            if (r.HeaterW > 0.0) env.Add("Heater", $"{r.HeaterW:0} W · {(double.IsInfinity(r.ThermalHoursLeft) ? "no limit" : r.ThermalHoursLeft.ToString("0.0") + " h left")}", null, UiPalette.Warning);
            if (r.Hibernating) env.Add("Hibernating", double.IsInfinity(r.HibernationHoursLeft) ? "yes" : $"{r.HibernationHoursLeft:0} h to its storage limit", null, UiPalette.Warning);
            if (r.StormHold) env.Add("Storm", "sheltering, no outdoor work");
            sections.Add(env);
            return sections;
        }

        /// <summary>One string that changes when any row does.</summary>
        public static string Key(List<Section> sections)
        {
            var sb = new StringBuilder();
            foreach (Section s in sections)
            {
                sb.Append(s.Title).Append('|');
                foreach (Row row in s.Rows) sb.Append(row.Label).Append('=').Append(row.Value).Append(';');
            }
            return sb.ToString();
        }

        public static VisualElement Render(List<Section> sections)
        {
            var root = new VisualElement();
            foreach (Section s in sections)
            {
                Label head = new Label(s.Title);
                head.AddToClassList("heading");
                head.AddToClassList("section-head");
                root.Add(head);
                foreach (Row row in s.Rows)
                {
                    var line = new VisualElement();
                    line.AddToClassList("inspect-row");
                    var label = new Label(row.Label);
                    label.AddToClassList("inspect-label");
                    label.AddToClassList(UiType.Secondary);
                    var value = new Label(row.Value);
                    value.AddToClassList("inspect-value");
                    value.AddToClassList(UiType.Secondary);
                    if (row.Colour.HasValue) value.style.color = row.Colour.Value;
                    line.tooltip = row.Tip != null ? row.Label + ": " + row.Value + "\n" + row.Tip : row.Label + ": " + row.Value;
                    line.Add(label);
                    line.Add(value);
                    root.Add(line);
                }
            }
            return root;
        }
    }
}
