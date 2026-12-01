using System.Collections.Generic;
using KardashevAscent.Simulation.Game;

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
