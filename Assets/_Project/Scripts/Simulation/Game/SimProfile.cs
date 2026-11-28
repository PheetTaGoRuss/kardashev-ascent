using System.Collections.Generic;
using System.Diagnostics;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>
    /// Debug and test only: wall time per part of the simulation step (a Stopwatch per call site). Off by default: <see cref="Start"/> then costs one branch and nothing is recorded.
    /// Used by the balance bot's profile test to find what makes a game year slow; it never changes a result.
    /// </summary>
    public static class SimProfile
    {
        public static bool On;
        static readonly Dictionary<string, long> ticks = new Dictionary<string, long>();

        public static long Start() => On ? Stopwatch.GetTimestamp() : 0L;

        public static void Stop(string key, long start)
        {
            if (!On) return;
            long d = Stopwatch.GetTimestamp() - start;
            ticks[key] = (ticks.TryGetValue(key, out long t) ? t : 0L) + d;
        }

        public static void Reset() => ticks.Clear();

        /// <summary>Seconds per part, largest first.</summary>
        public static List<KeyValuePair<string, double>> Seconds()
        {
            var list = new List<KeyValuePair<string, double>>();
            foreach (var kv in ticks) list.Add(new KeyValuePair<string, double>(kv.Key, kv.Value / (double)Stopwatch.Frequency));
            list.Sort((a, b) => b.Value.CompareTo(a.Value));
            return list;
        }
    }
}
