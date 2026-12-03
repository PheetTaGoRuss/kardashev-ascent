using System;
using System.Text;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Resources;
using UnityEngine;
using UnityEngine.UIElements;
using Material = KardashevAscent.Simulation.Resources.Material;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// The Recycler's controls (RS-09): its queue, why it is stuck, the power the refineries draw, and one order button
    /// per remelt with its input and output. Shown under a selected Recycler and on the Manufacturing Refining tab.
    /// Rebuilds only when the facts it shows change.
    /// </summary>
    public sealed class RecyclerPanel
    {
        static readonly RefineProcess[] Remelts = { RefineProcess.SteelRemelt, RefineProcess.CopperRemelt, RefineProcess.AluminiumRemelt };

        public VisualElement Root { get; } = new VisualElement();
        readonly Label queueLabel, powerLabel, blockerLabel, messageLabel;
        readonly VisualElement orders = new VisualElement();
        string shape;

        public RecyclerPanel()
        {
            Root.style.marginTop = 4;
            queueLabel = Line(UiPalette.Text);
            powerLabel = Line(UiPalette.Text);
            blockerLabel = Line(UiPalette.Warning);
            messageLabel = Line(UiPalette.Muted);
            Root.Add(queueLabel);
            Root.Add(powerLabel);
            Root.Add(blockerLabel);
            Root.Add(orders);
            Root.Add(messageLabel);
        }

        static Label Line(Color colour)
        {
            var l = new Label();
            l.AddToClassList(UiType.Body);
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.color = colour;
            return l;
        }

        /// <summary>Why a remelt can't be ordered now, or null. A Recycler must stand and the batch's scrap must be held.</summary>
        public static string OrderBlocker(IPlanetSimulation sim, RefineProcess p) => sim.RefineBlocker(p);

        /// <summary>The queued remelts as words: "Iron from scrap x2, Copper from scrap", or "empty".</summary>
        public static string QueueText(IPlanetSimulation sim)
        {
            var counts = new int[Remelts.Length];
            foreach (RefineProcess q in sim.RefineQueue)
                for (int i = 0; i < Remelts.Length; i++)
                    if (q == Remelts[i]) counts[i]++;
            var sb = new StringBuilder();
            for (int i = 0; i < Remelts.Length; i++)
            {
                if (counts[i] == 0) continue;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(Refining.Of(Remelts[i]).Name).Append(counts[i] > 1 ? " ×" + counts[i] : "");
            }
            return sb.Length == 0 ? "empty" : sb.ToString();
        }

        /// <summary>The line in warning colour: what keeps the Recycler from working, in plain words, or "".</summary>
        public static string BlockerText(IPlanetSimulation sim)
        {
            if (sim.RefineryCount(RefineryKind.Recycler) == 0)
                return $"Build a {Refining.ModuleName(RefineryKind.Recycler)} next to the Robot Workshop.";
            foreach (RefineProcess q in sim.RefineQueue)
            {
                if (Refining.Of(q).Module != RefineryKind.Recycler) continue;
                string why = sim.RefineBlocker(q);
                if (why != null) return why;
            }
            if (sim.Materials[Material.IronScrap] + sim.Materials[Material.CopperScrap] + sim.Materials[Material.AluminiumScrap] <= 0.0)
                return "No scrap held: take a building down or strip a robot wreck.";
            return "";
        }

        public static string Recipe(RefineProcess p)
        {
            RefineRecipe r = Refining.Of(p);
            string slag = r.SlagKg > 0.0 ? $" + {r.SlagKg:0.#} kg slag" : "";
            return $"{r.InputKg:0.#} kg {Materials.Name(r.Input).ToLowerInvariant()} → {r.OutputKg:0.#} kg {Materials.Name(r.Output).ToLowerInvariant()}{slag}";
        }

        /// <summary>Update the facts; rebuild the buttons only when something they show changed.</summary>
        public void Refresh(IPlanetSimulation sim, Action changed = null)
        {
            if (sim == null) return;
            queueLabel.text = "Queue: " + QueueText(sim);
            powerLabel.text = $"Power: {Format.Power(sim.RefineryPowerW)} (all refineries)";
            string blocker = BlockerText(sim);
            blockerLabel.text = blocker;
            blockerLabel.style.display = blocker.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;

            var s = new StringBuilder();
            foreach (RefineProcess p in Remelts) s.Append(sim.RefineBlocker(p) ?? "ok").Append('|');
            string now = s.ToString();
            if (now == shape) return;
            shape = now;
            orders.Clear();
            foreach (RefineProcess p in Remelts)
            {
                RefineProcess process = p;
                RefineRecipe r = Refining.Of(p);
                string why = sim.RefineBlocker(p);
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.flexWrap = Wrap.Wrap;
                row.style.marginTop = 3;
                var b = new Button(() =>
                {
                    string refused = sim.OrderRefine(process);
                    messageLabel.text = refused ?? $"Queued: {Recipe(process)}.";
                    shape = null;
                    changed?.Invoke();
                }) { text = RemeltName(p) };
                b.AddToClassList("small-button");
                b.style.minWidth = 140;
                b.tooltip = why ?? Recipe(p);
                b.SetEnabled(why == null);
                row.Add(b);
                // input → output (and the slag), as chips with their own tooltips
                row.Add(MaterialChips.Chip(r.Input, r.InputKg));
                var arrow = new Label("→");
                arrow.style.marginRight = 10;
                row.Add(arrow);
                row.Add(MaterialChips.Chip(r.Output, r.OutputKg));
                if (r.SlagKg > 0.0) row.Add(MaterialChips.Chip(Material.Slag, r.SlagKg));
                orders.Add(row);
                if (why != null)
                {
                    var reason = Line(UiPalette.Warning);
                    reason.AddToClassList(UiType.Secondary);
                    reason.text = why;
                    orders.Add(reason);
                }
            }
        }

        static string RemeltName(RefineProcess p) =>
            p == RefineProcess.SteelRemelt ? "Steel remelt" : p == RefineProcess.CopperRemelt ? "Copper remelt" : "Aluminium remelt";
    }
}
