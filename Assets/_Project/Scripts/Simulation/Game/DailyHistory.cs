using System;
using System.Collections.Generic;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>One saved series of the daily history (version 75): the first day its values belong to, and one value a day from then on.</summary>
    [Serializable]
    public sealed class DailySeriesRecord
    {
        public string Name;
        public int Start;
        public List<float> Values = new List<float>();
    }

    /// <summary>
    /// The colony's daily history (phase 4, history beyond power): named series with one value per whole day, the last <see cref="Capacity"/> days kept. A series begins with its first value that is
    /// not zero; the days it has nothing for read as zero. Recording only.
    /// </summary>
    public sealed class DailyHistory
    {
        public const int Capacity = 3650;
        const int Slack = 365;   // old values are cut away a year at a time

        readonly SortedDictionary<string, DailySeriesRecord> series = new SortedDictionary<string, DailySeriesRecord>(StringComparer.Ordinal);

        /// <summary>Whole days recorded since the history began.</summary>
        public int Days { get; private set; }
        /// <summary>The day index (from 0) of the first day still kept: element 0 of every <see cref="Series"/>.</summary>
        public int FirstDay => Math.Max(0, Days - Capacity);
        /// <summary>Days kept.</summary>
        public int Count => Days - FirstDay;
        public IReadOnlyCollection<string> SeriesNames => series.Keys;

        /// <summary>A copy of a series, one value for each day kept, oldest first; empty for a name with no series.</summary>
        public double[] Series(string name)
        {
            if (!series.TryGetValue(name, out DailySeriesRecord s)) return Array.Empty<double>();
            var values = new double[Count];
            for (int i = 0; i < values.Length; i++)
            {
                int at = FirstDay + i - s.Start;
                if (at >= 0 && at < s.Values.Count) values[i] = s.Values[at];
            }
            return values;
        }

        /// <summary>Write one value of the day being closed.</summary>
        internal void Put(string name, double value)
        {
            if (!series.TryGetValue(name, out DailySeriesRecord s))
            {
                if (value == 0.0) return;
                series[name] = s = new DailySeriesRecord { Name = name, Start = Days };
            }
            while (s.Start + s.Values.Count < Days) s.Values.Add(0f);
            s.Values.Add((float)value);
        }

        /// <summary>The newest value of a series, or 0.</summary>
        public double Latest(string name)
        {
            if (!series.TryGetValue(name, out DailySeriesRecord s) || Days == 0) return 0.0;
            int at = Days - 1 - s.Start;
            return at >= 0 && at < s.Values.Count ? s.Values[at] : 0.0;
        }

        /// <summary>The day is written: move to the next.</summary>
        internal void CloseDay()
        {
            Days++;
            foreach (DailySeriesRecord s in series.Values)
            {
                int old = FirstDay - s.Start;
                if (old < Slack) continue;
                s.Values.RemoveRange(0, Math.Min(old, s.Values.Count));
                s.Start = FirstDay;
            }
        }

        internal List<DailySeriesRecord> Capture()
        {
            var list = new List<DailySeriesRecord>();
            foreach (DailySeriesRecord s in series.Values) list.Add(new DailySeriesRecord { Name = s.Name, Start = s.Start, Values = new List<float>(s.Values) });
            return list;
        }

        internal void Restore(int days, List<DailySeriesRecord> saved)
        {
            series.Clear();
            Days = Math.Max(0, days);
            if (saved == null) return;
            foreach (DailySeriesRecord s in saved)
                if (s != null && !string.IsNullOrEmpty(s.Name)) series[s.Name] = new DailySeriesRecord { Name = s.Name, Start = s.Start, Values = new List<float>(s.Values ?? new List<float>()) };
        }
    }
}
