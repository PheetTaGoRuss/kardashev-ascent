using System.Collections.Generic;
using System.Linq;
using System.Text;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Robots;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// Orders that cannot start, counted once for the Robots header ("N orders stuck") and the NEXT STEP card. An order is stuck when its
    /// task is Blocked or needs help (the task monitor's states), or when a haul waits with a reason (HaulBlockedReason) and has no task of
    /// its own yet. Reasons come from the same task monitor text, grouped, most common first. Presentation only.
    /// </summary>
    public sealed class StallReport
    {
        public int Count;
        /// <summary>Reason and how many orders wait for it, most common first.</summary>
        public readonly List<(string Reason, int Orders)> Reasons = new List<(string, int)>();

        public static StallReport Of(IPlanetSimulation sim)
        {
            var report = new StallReport();
            Workforce w = sim?.Workforce;
            if (w == null) return report;
            var counts = new Dictionary<string, int>();
            var order = new List<string>();
            void Add(string reason)
            {
                report.Count++;
                if (string.IsNullOrEmpty(reason)) reason = "no reason given";
                if (!counts.TryGetValue(reason, out int n)) order.Add(reason);
                counts[reason] = n + 1;
            }
            var haulsWithTask = new HashSet<int>();
            foreach (WorkTask t in sim.OpenWork())
            {
                if (t.Kind == TaskKind.Haul) haulsWithTask.Add(t.Slot / 2);
                TaskRecord rec = w.Tasks.Get(t);
                if (rec != null && (rec.State == TaskState.Blocked || rec.State == TaskState.AssistanceNeeded))
                    Add(rec.Reason);
            }
            foreach (var h in sim.HaulOrders())
            {
                string why = sim.HaulBlockedReason(h.Id);
                if (why != null && !haulsWithTask.Contains(h.Id)) Add(why);
            }
            foreach (string r in order.OrderByDescending(r => counts[r]))   // OrderBy is stable: ties keep first-seen order
                report.Reasons.Add((r, counts[r]));
            return report;
        }

        /// <summary>The most common reason, cut to fit a card line.</summary>
        public string TopReasonShort => Reasons.Count == 0 ? "" : Shorten(Reasons[0].Reason, 80);

        /// <summary>The top reasons, one per line, for a tooltip.</summary>
        public string Describe(int max = 4)
        {
            if (Count == 0) return "";
            var sb = new StringBuilder();
            sb.Append(Count == 1 ? "1 order can't start:" : $"{Count} orders can't start:");
            for (int i = 0; i < Reasons.Count && i < max; i++)
                sb.Append("\n").Append(Reasons[i].Orders).Append(" × ").Append(Shorten(Reasons[i].Reason, 140));
            if (Reasons.Count > max) sb.Append("\n… and ").Append(Reasons.Count - max).Append(" more reason(s)");
            return sb.ToString();
        }

        /// <summary>Cut at a word near <paramref name="max"/> characters, with an ellipsis; the whole text is in the tooltip.</summary>
        public static string Shorten(string text, int max)
        {
            if (text == null) return "";
            text = text.Trim();
            if (text.Length <= max) return text;
            int cut = text.LastIndexOf(' ', max - 1);
            if (cut < max / 2) cut = max - 1;
            return text.Substring(0, cut).TrimEnd(' ', ',', ':', ';', '.') + "…";
        }
    }
}
