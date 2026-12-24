using System.Collections.Generic;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Resources;
using Material = KardashevAscent.Simulation.Resources.Material;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// The milestone card's step when the lines are too thin (<see cref="IWiredGrid.ThinLinesShare"/> over <see cref="PlanetSimulation.ThinLinesWarnShare"/>): more panels
    /// at the far end of a full line add nothing, so the line is upgraded first. The replay bot does the same (BalanceBot.UpgradeThinLines): a high-voltage line beside the plain one
    /// on the worst tile; where neither end has a slot for its post, one panel makes room.
    /// </summary>
    public static class ThinLineStep
    {
        /// <summary>The step, or null when no line is too thin or none can be upgraded. No button while the upgrade is being built and nothing is short.</summary>
        public static NextStepAdvisor.Advice Step(IPlanetSimulation sim, System.Action<int> select)
        {
            if (sim == null || !sim.WiredGrid || sim.BaseTileId < 0 || sim.ThinLinesShare <= PlanetSimulation.ThinLinesWarnShare) return null;
            int worst = sim.ThinLinesTile;
            if (worst < 0 || sim.KnowledgeBlocker(BuildingType.HighVoltageLine) != null) return null;
            string text = $" {sim.ThinLinesMeanW / 1e6:0.#} MW can't get through: the power line at tile {worst} is full, so more panels behind it add nothing.";

            foreach (BuildingRecord r in sim.CaptureState().Buildings)
            {
                if (r.Type != BuildingType.HighVoltageLine || !r.UnderConstruction || (r.Tile != worst && r.LinkTo != worst)) continue;
                double owed = sim.ConstructionRemainingAt(r.Tile, r.Slot)[Material.Copper] - sim.Materials[Material.Copper];
                return WithCopper(sim, text + " Its high-voltage line is being built.", owed, select) ?? new NextStepAdvisor.Advice { Text = text + " Its high-voltage line is being built." };
            }

            int to = LinkToUpgrade(sim, worst);
            if (to < 0) return null;
            if (!HasPost(sim, worst) && !HasPost(sim, to))
                return MakeRoom(sim, text, worst, to);
            text += $" Upgrade the line between tiles {worst} and {to} to high voltage.";
            double copper = System.Math.Max(sim.BillToBuild(BuildingType.HighVoltageLine)?.Minus(sim.Materials)[Material.Copper] ?? 0.0, RefineryReserve.ShortCopperKg(sim, BuildingType.HighVoltageLine));
            if (WithCopper(sim, text, copper, select) is NextStepAdvisor.Advice metal) return metal;
            var advice = new NextStepAdvisor.Advice { Text = text, ButtonLabel = "Upgrade line" };
            advice.ButtonAction = () => { if (!sim.PlaceWire(worst, to, true)) advice.Result = sim.WireProblem; };
            return advice;
        }

        static NextStepAdvisor.Advice WithCopper(IPlanetSimulation sim, string text, double shortKg, System.Action<int> select)
        {
            if (shortKg <= 1e-9 || !(SitesShortAdvice.CopperStep(sim, sim.BaseTileId, shortKg, select, null, null) is NextStepAdvisor.Advice metal)) return null;
            metal.Text = text + " It waits for copper." + metal.Text;
            return metal;
        }

        /// <summary>The far end of the worst tile's finished plain line that has no high-voltage one beside it, the one toward the lander first; -1 when there is none.</summary>
        static int LinkToUpgrade(IPlanetSimulation sim, int worst)
        {
            var next = new Dictionary<int, List<int>>();
            var strong = new HashSet<int>();
            var plain = new List<int>();
            void Join(int a, int b) { if (!next.TryGetValue(a, out var l)) next[a] = l = new List<int>(); l.Add(b); }
            foreach (var w in sim.WireLinks())
            {
                if (w.Built) { Join(w.From, w.To); Join(w.To, w.From); }
                int other = w.From == worst ? w.To : w.To == worst ? w.From : -1;
                if (other < 0) continue;
                if (w.HighVoltage) strong.Add(other); else if (w.Built) plain.Add(other);
            }
            var hops = new Dictionary<int, int> { [sim.BaseTileId] = 0 };
            var queue = new Queue<int>();
            queue.Enqueue(sim.BaseTileId);
            while (queue.Count > 0)
            {
                int a = queue.Dequeue();
                if (next.TryGetValue(a, out var near))
                    foreach (int b in near)
                        if (!hops.ContainsKey(b)) { hops[b] = hops[a] + 1; queue.Enqueue(b); }
            }
            int best = -1;
            foreach (int u in plain)
                if (!strong.Contains(u) && hops.TryGetValue(u, out int d) && (best < 0 || d < hops[best])) best = u;
            return best;
        }

        static bool HasPost(IPlanetSimulation sim, int tile)
        {
            for (int s = 0; s < sim.SlotCount(tile); s++)
                if (sim.CanPlace(BuildingType.HighVoltageLine, tile, s)) return true;
            return false;
        }

        /// <summary>No slot for the post at either end: one panel comes down (the last one), once.</summary>
        static NextStepAdvisor.Advice MakeRoom(IPlanetSimulation sim, string text, int a, int b)
        {
            foreach (int tile in new[] { a, b })
                for (int s = 0; s < sim.SlotCount(tile); s++)
                    if (sim.GetBuilding(tile, s) == BuildingType.SolarPanel && sim.IsSalvageOrdered(tile, s))
                        return new NextStepAdvisor.Advice { Text = text + $" A panel on tile {tile} is being taken down to make room for a high-voltage line." };
            foreach (int tile in new[] { a, b })
                for (int s = sim.SlotCount(tile) - 1; s >= 0; s--)
                {
                    if (sim.GetBuilding(tile, s) != BuildingType.SolarPanel || sim.IsUnderConstruction(tile, s)) continue;
                    int t = tile, slot = s;
                    return new NextStepAdvisor.Advice
                    {
                        Text = text + $" A high-voltage line needs one free slot: take down one panel on tile {tile}.",
                        ButtonLabel = "Take down 1 panel", ButtonAction = () => sim.OrderSalvage(t, slot)
                    };
                }
            return null;
        }
    }
}
