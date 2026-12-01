using System.Collections.Generic;
using KardashevAscent.Presentation.Game;
using KardashevAscent.Simulation.Game;
using UnityEngine;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// "No load can reach this tile" for the build and tile panels, from <see cref="IConstructionReadout.SupplyProblem"/>. That call walks a
    /// route search, so it is never made per frame or over many tiles: each tile's answer is kept for <see cref="MaxAgeSeconds"/>, and the
    /// panels only ask about the one tile that is selected.
    /// </summary>
    public static class SupplyNote
    {
        /// <summary>How long an answer is reused (real seconds).</summary>
        public const float MaxAgeSeconds = 1f;
        const int MaxEntries = 16;

        static readonly Dictionary<int, (float Time, string Text)> cache = new Dictionary<int, (float, string)>();
        static IConstructionReadout cachedFor;
        static SimulationRunner runner;

        /// <summary>The warning for this tile, or null when a robot can bring a load (or there is nothing to say).</summary>
        public static string For(IConstructionReadout sim, int tile)
        {
            if (sim == null || tile < 0) return null;
            if (!ReferenceEquals(sim, cachedFor)) { cache.Clear(); cachedFor = sim; }
            float now = Time.unscaledTime;
            if (cache.TryGetValue(tile, out var hit) && now >= hit.Time && now - hit.Time < MaxAgeSeconds) return hit.Text;
            if (cache.Count >= MaxEntries) cache.Clear();
            string text = sim.SupplyProblem(tile);
            cache[tile] = (now, text);
            return text;
        }

        /// <summary>The same, for the running colony (null between games).</summary>
        public static string For(int tile)
        {
            if (runner == null) runner = Object.FindFirstObjectByType<SimulationRunner>();
            return runner != null ? For(runner.Simulation, tile) : null;
        }
    }
}
