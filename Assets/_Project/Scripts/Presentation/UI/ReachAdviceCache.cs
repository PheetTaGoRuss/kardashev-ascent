using System.Collections.Generic;
using KardashevAscent.Presentation.Planet;
using KardashevAscent.Simulation.Game;
using UnityEngine;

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

        /// <summary>True when the way forward is a power line to <see cref="ReachAdvice.Tile"/> (a "Wire tile X" button).</summary>
        public static bool NeedsWire(ReachAdvice a) => a.Kind == ReachKind.NeedsPowerLine && a.Tile >= 0;

        /// <summary>The label of the wire button.</summary>
        public static string WireLabel(ReachAdvice a) => $"Wire tile {a.Tile}";

        /// <summary>The click action of the wire button for this advice (see <see cref="Wire"/>).</summary>
        public static System.Action WireAction(IPlanetSimulation sim, ReachAdvice a)
        {
            int tile = a.Tile;
            return () => Wire(sim, tile);
        }

        /// <summary>
        /// One click for "run a power line to tile X": when a neighbour of the tile has power, a wire is run from it (<c>PlaceWire(powered, tile, false)</c>; a refusal shows
        /// <see cref="IWiredGrid.WireProblem"/>). With no powered neighbour the Grid wire tool is turned on with the tile as the start, so the next click on a powered tile runs the wire.
        /// Returns the message shown.
        /// </summary>
        public static string Wire(IPlanetSimulation sim, int tile)
        {
            if (sim == null || tile < 0) return null;
            string problem = null;
            if (sim.Sphere != null && !sim.IsPowered(tile))
            {
                var near = new List<int>(sim.Sphere.Neighbors[tile]);
                near.Sort();
                foreach (int n in near)
                {
                    if (!sim.IsPowered(n)) continue;
                    if (sim.PlaceWire(n, tile, false))
                    {
                        string ok = $"Wire run from tile {n} to tile {tile}: a robot builds it.";
                        Planet.WireTool.Notify(ok);
                        return ok;
                    }
                    problem = sim.WireProblem ?? "no wire there.";
                }
            }
            if (problem != null)
            {
                problem = $"Wire refused: {problem}";
                Planet.WireTool.Notify(problem, true);
                return problem;
            }
            return Planet.WireTool.BeginAt(tile)
                ? $"Wire tool on: tile {tile} is the start; click a tile with power next to it."
                : "The wire tool is not available now (X).";
        }

        /// <summary>True when the way forward is a robot upgrade (an "Upgrade a robot (G)" button that opens the Robots window, where upgrades are ordered).</summary>
        public static bool NeedsUpgrade(ReachAdvice a) => a.Kind == ReachKind.NeedsUpgrade;

        /// <summary>The sentence for this advice, or null when there is nothing to say.</summary>
        public static string Line(ReachAdvice a)
        {
            switch (a.Kind)
            {
                case ReachKind.OneCharger: return $"A charger on tile {a.Tile} would open it.";
                case ReachKind.ChargerChain:
                case ReachKind.NoRoute:
                case ReachKind.NoSpot: return Capital(a.Text);
                case ReachKind.NeedsPowerLine: return $"Run a power line to tile {a.Tile} first, then a charger can go there.";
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
