using System.Collections.Generic;
using System.Text.RegularExpressions;
using KardashevAscent.Simulation.Game;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// "Where would a charger open this land?" for the tile panel and the NEXT STEP card, from <see cref="IResourceCommands.ReachOpener"/>.
    /// That call tries haul plans along a route, so each tile's answer is kept for one game hour (and dropped when the game changes), and the
    /// panels only ask about the one tile that is selected or the first stuck order or site. Presentation only.
    /// </summary>
    public static class ReachAdvice
    {
        const int MaxEntries = 32;
        static readonly Dictionary<int, (double Hour, int Tile, string Why)> cache = new Dictionary<int, (double, int, string)>();
        static IResourceCommands cachedFor;
        static readonly Regex TileInText = new Regex(@"\btile (\d+)", RegexOptions.Compiled);

        /// <summary>The tile for one charger that opens <paramref name="target"/> (or -1 with the reason). Cached for a game hour.</summary>
        public static (int Tile, string Why) For(IPlanetSimulation sim, int target)
        {
            if (sim == null || target < 0) return (-1, null);
            if (!ReferenceEquals(sim, cachedFor)) { cache.Clear(); cachedFor = sim; }
            double now = sim.TimeHours;
            if (cache.TryGetValue(target, out var hit) && now >= hit.Hour && now - hit.Hour < 1.0) return (hit.Tile, hit.Why);
            if (cache.Count >= MaxEntries) cache.Clear();
            var answer = sim.ReachOpener(target);
            cache[target] = (now, answer.Tile, answer.Why);
            return answer;
        }

        /// <summary>The tile a reason names ("needs 2 chargers: first on tile 812"), or -1.</summary>
        public static int TileNamedIn(string why)
        {
            if (string.IsNullOrEmpty(why)) return -1;
            Match m = TileInText.Match(why);
            return m.Success && int.TryParse(m.Groups[1].Value, out int t) ? t : -1;
        }

        /// <summary>The tile to send the player to for this answer: the opener, else the tile the reason names, else -1.</summary>
        public static int GoTile((int Tile, string Why) answer) => answer.Tile >= 0 ? answer.Tile : TileNamedIn(answer.Why);
    }
}
