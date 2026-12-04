using System.Collections.Generic;
using KardashevAscent.Presentation.Planet;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using UnityEngine;
using Material = KardashevAscent.Simulation.Resources.Material;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// "How would this land be reached?" for the tile panel and the NEXT STEP card, from <see cref="IResourceCommands.ReachAdviceFor"/>.
    /// That call tries haul plans along a route, so each tile's answer is kept for one game hour (and dropped when the game changes), and the
    /// panels only ask about the one tile that is selected or the first stuck order or site. Presentation only.
    /// </summary>
    public static class ReachAdviceCache
    {
        const int MaxEntries = 32;
        /// <summary>The window where robot upgrades (Battery module, Insulation wrap) are ordered: the Robots window (G).</summary>
        public const string UpgradeWindowId = "robots";
        static readonly Dictionary<int, (double Hour, ReachAdvice Advice)> cache = new Dictionary<int, (double, ReachAdvice)>();
        static IResourceCommands cachedFor;

        /// <summary>The advice for <paramref name="target"/>. Cached for a game hour.</summary>
        public static ReachAdvice For(IPlanetSimulation sim, int target)
        {
            if (sim == null || target < 0) return new ReachAdvice(ReachKind.Nothing, -1, null);
            if (!ReferenceEquals(sim, cachedFor)) { cache.Clear(); cachedFor = sim; }
            double now = sim.TimeHours;
            if (cache.TryGetValue(target, out var hit) && now >= hit.Hour && now - hit.Hour < 1.0) return hit.Advice;
            if (cache.Count >= MaxEntries) cache.Clear();
            ReachAdvice answer = sim.ReachAdviceFor(target);
            cache[target] = (now, answer);
            return answer;
        }

        /// <summary>The tile to send the player to (a charger spot), or -1 when this advice has none.</summary>
        public static int GoTile(ReachAdvice a) =>
            (a.Kind == ReachKind.OneCharger || a.Kind == ReachKind.ChargerChain) ? a.Tile : -1;

        /// <summary>A chain of this many chargers or more is no answer for a stand-in rule: the land counts as out of reach.</summary>
        public const int FarChargers = 3;

        /// <summary>One charger (or a chain of fewer than <see cref="FarChargers"/>) opens the way: the button builds the first one.</summary>
        public static bool IsNearCharger(ReachAdvice a) =>
            a.Tile >= 0 && (a.Kind == ReachKind.OneCharger || (a.Kind == ReachKind.ChargerChain && a.Chargers < FarChargers));

        /// <summary>A chain of <see cref="FarChargers"/> chargers or more.</summary>
        public static bool IsFarChain(ReachAdvice a) => a.Kind == ReachKind.ChargerChain && a.Chargers >= FarChargers;

        public static string ChargerLabel(ReachAdvice a) => $"Build charger on tile {a.Tile}";

        public static System.Action ChargerAction(IPlanetSimulation sim, ReachAdvice a)
        {
            int tile = a.Tile;
            return () => BuildCharger(sim, tile);
        }

        /// <summary>
        /// Select the tile, set the placer to the charging station and select the first slot where one can stand. When no slot passes (the tile has no power), the
        /// <see cref="Wire"/> path runs instead. Returns true when a slot was selected.
        /// </summary>
        public static bool BuildCharger(IPlanetSimulation sim, int tile)
        {
            if (sim == null || tile < 0) return false;
            var picker = Object.FindFirstObjectByType<TilePicker>();
            var placer = Object.FindFirstObjectByType<PanelPlacer>();
            if (picker != null) picker.Select(tile);
            if (placer != null) placer.Mode = BuildMode.ChargingStation;
            var site = Object.FindFirstObjectByType<SiteView>();
            if (site != null && site.Site != null)
                for (int s = 0; s < sim.SlotCount(tile); s++)
                    if (sim.GetBuilding(tile, s) == BuildingType.None && sim.CanPlace(BuildingType.ChargingStation, tile, s))
                    {
                        site.SetSelected(s);
                        return true;
                    }
            Wire(sim, tile);
            return false;
        }

        /// <summary>True when the way forward is a power line to <see cref="ReachAdvice.Tile"/> (see <see cref="PlanWire"/>).</summary>
        public static bool NeedsWire(ReachAdvice a) => a.Kind == ReachKind.NeedsPowerLine && a.Tile >= 0;

        /// <summary>What can be done now about "run a power line to tile X".</summary>
        public sealed class WirePlan
        {
            /// <summary>The sentence for the card.</summary>
            public string Line;
            /// <summary>The button's label, or null when no click can help now.</summary>
            public string Label;
            public System.Action Action;
            /// <summary>The next link to order (From has power), or -1 when none is to be ordered.</summary>
            public int From = -1, To = -1;
            /// <summary>The next link toward the tile is a building site already.</summary>
            public bool Building;
        }

        /// <summary>The most tiles the wire path search visits ([rule]).</summary>
        const int WireSearchCap = 600;

        /// <summary>What the last <see cref="Wire"/> click said (for the DevDriver log).</summary>
        public static string LastWireMessage;

        /// <summary>
        /// The next step of a power line from the grid to <paramref name="tile"/>. A wire is a building site (copper, iron, rock and robot work), the grid reaches its far end only when it is
        /// finished, and a second <c>PlaceWire</c> over the same link is refused. So the plan is: order the first link of the shortest path from a powered tile; "being built" while that link
        /// is a site (with a button only for mining a material it waits for); else the reason no wire can be ordered.
        /// </summary>
        public static WirePlan PlanWire(IPlanetSimulation sim, int tile)
        {
            var plan = new WirePlan();
            if (sim == null || sim.Sphere == null || tile < 0) return plan;
            if (sim.IsPowered(tile))
            {
                plan.Line = $"Tile {tile} has power now.";
                return plan;
            }
            string locked = sim.KnowledgeBlocker(BuildingType.PowerLine);
            if (locked != null) { plan.Line = $"No wire to tile {tile} yet: {locked}"; return plan; }
            var links = new Dictionary<(int, int), bool>();   // the pair of tiles -> a finished wire
            foreach (var w in sim.WireLinks())
            {
                var key = Pair(w.From, w.To);
                links[key] = w.Built || (links.TryGetValue(key, out bool built) && built);
            }
            // outward from the target to the nearest powered tile; a link that exists costs nothing, a new one costs one
            var cost = new Dictionary<int, int> { [tile] = 0 };
            var parent = new Dictionary<int, int>();
            var open = new LinkedList<int>();
            open.AddFirst(tile);
            var done = new HashSet<int>();
            int found = -1;
            while (open.Count > 0 && done.Count < WireSearchCap)
            {
                int t = open.First.Value;
                open.RemoveFirst();
                if (!done.Add(t)) continue;
                if (sim.IsPowered(t)) { found = t; break; }
                var near = new List<int>(sim.Sphere.Neighbors[t]);
                near.Sort();
                foreach (int n in near)
                {
                    if (done.Contains(n)) continue;
                    bool linked = links.ContainsKey(Pair(t, n));
                    if (!linked && !CanRun(sim, n, t)) continue;
                    int d = cost[t] + (linked ? 0 : 1);
                    if (cost.TryGetValue(n, out int old) && old <= d) continue;
                    cost[n] = d;
                    parent[n] = t;
                    if (linked) open.AddFirst(n); else open.AddLast(n);
                }
            }
            if (found < 0)
            {
                plan.Line = $"No wire can be ordered toward tile {tile} now: each way from the grid needs land or shallow sea and a free slot for the wire's post.";
                return plan;
            }
            int from = found, to = parent[found];
            string goal = to == tile ? $"to tile {tile}" : $"toward tile {tile} (tile {from} to {to})";
            if (links.TryGetValue(Pair(from, to), out bool finished))
            {
                if (finished) { plan.Line = $"The wire from tile {from} to tile {to} is finished but carries no power: check it for damage."; return plan; }
                plan.Building = true;
                plan.Line = $"Wire {goal} is being built.";
                AddWireWait(sim, from, to, plan);
                return plan;
            }
            plan.From = from;
            plan.To = to;
            plan.Line = to == tile ? $"Run a power line to tile {tile} first." : $"Run a power line toward tile {tile}, first to tile {to}.";
            plan.Label = $"Wire tile {to}";
            plan.Action = () => Wire(sim, tile);
            return plan;
        }

        static (int, int) Pair(int a, int b) => a < b ? (a, b) : (b, a);

        /// <summary>The rules <c>PlaceWire</c> checks for a new link: land or shallow sea at both ends and a slot on one of them for the post.</summary>
        static bool CanRun(IPlanetSimulation sim, int a, int b)
        {
            bool Wirable(int t) { TerrainType g = sim.GetTile(t).Terrain; return Terrains.IsBuildableLand(g) || g == TerrainType.ShallowOcean; }
            bool Post(int t)
            {
                for (int s = 0; s < sim.SlotCount(t); s++)
                    if (sim.CanPlace(BuildingType.PowerLine, t, s)) return true;
                return false;
            }
            return Wirable(a) && Wirable(b) && (Post(a) || Post(b));
        }

        /// <summary>A wire site that waits for a material says which, and offers to mine it on the base tile when that order can be given now.</summary>
        static void AddWireWait(IPlanetSimulation sim, int a, int b, WirePlan plan)
        {
            int home = sim.BaseTileId;
            foreach (BuildingRecord r in sim.CaptureState().Buildings)
            {
                if (!r.UnderConstruction || (r.Type != BuildingType.PowerLine && r.Type != BuildingType.HighVoltageLine)) continue;
                if (!((r.Tile == a && r.LinkTo == b) || (r.Tile == b && r.LinkTo == a))) continue;
                MaterialBill bill = sim.ConstructionRemainingAt(r.Tile, r.Slot);
                foreach (Material m in Materials.Mined)
                {
                    if (bill[m] <= 1e-6 || sim.Materials[m] + 1e-6 >= bill[m]) continue;
                    string name = NextStepAdvisor.Lower(m);
                    plan.Line += $" It waits for {NextStepAdvisor.MassText(bill[m])} {name} (have {NextStepAdvisor.MassText(sim.Materials[m])}).";
                    if (home >= 0 && NextStepAdvisor.MiningTile(sim, home, m) < 0 && sim.Deposits != null && sim.Deposits.IsKnown(home, m)
                        && sim.Deposits.GradeOf(home, m) > 0.0 && sim.MiningBlocker(home, m) == null)
                    {
                        Material mine = m;
                        plan.Label = $"Mine {name}";
                        plan.Action = () => { if (!sim.IsMiningOrdered(home, mine)) sim.OrderMining(home, mine); };
                    }
                    return;
                }
                return;
            }
        }

        /// <summary>
        /// One click toward "a power line to tile X": orders the next link of <see cref="PlanWire"/> (<c>PlaceWire</c>; a refusal shows <see cref="IWiredGrid.WireProblem"/>),
        /// else says why there is nothing to order. Returns the message shown.
        /// </summary>
        public static string Wire(IPlanetSimulation sim, int tile)
        {
            if (sim == null || tile < 0) return null;
            WirePlan plan = PlanWire(sim, tile);
            string message = plan.Line;
            bool problem = true;
            if (plan.From >= 0)
            {
                problem = !sim.PlaceWire(plan.From, plan.To, false);
                message = problem ? $"Wire refused: {sim.WireProblem ?? "no wire there."}" : $"Wire ordered from tile {plan.From} to tile {plan.To}: a robot builds it.";
            }
            WireTool.Notify(message, problem);
            LastWireMessage = message;
            return message;
        }

        /// <summary>True when the way forward is a robot upgrade (an "Upgrade a robot (G)" button that opens the Robots window, where upgrades are ordered).</summary>
        public static bool NeedsUpgrade(ReachAdvice a) => a.Kind == ReachKind.NeedsUpgrade;

        /// <summary>The sentence for this advice, or null when there is nothing to say.</summary>
        public static string Line(IPlanetSimulation sim, ReachAdvice a)
        {
            switch (a.Kind)
            {
                case ReachKind.OneCharger: return $"A charger on tile {a.Tile} would open it.";
                case ReachKind.ChargerChain:
                case ReachKind.NoRoute:
                case ReachKind.NoSpot: return Capital(a.Text);
                case ReachKind.NeedsPowerLine: return PlanWire(sim, a.Tile).Line;
                case ReachKind.NeedsUpgrade:
                    return $"Needs {a.NeedWh:0} Wh; one charge gives {a.OneChargeWh:0} Wh. A robot with a Battery module and an Insulation wrap gives {a.UpgradedWh:0} Wh.";
                default: return null;
            }
        }

        /// <summary>Open the window where upgrades are ordered.</summary>
        public static void OpenUpgrades() => SystemTabs.Open(UpgradeWindowId);

        static string Capital(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            s = char.ToUpperInvariant(s[0]) + s.Substring(1);
            return s.EndsWith(".") ? s : s + ".";
        }
    }
}
