using System;
using System.Collections.Generic;
using KardashevAscent.Simulation.Energy;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Resources;
using UnityEngine;
using UnityEngine.UIElements;
using Material = KardashevAscent.Simulation.Resources.Material;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// The History tab of the Reports window: a picker for one daily-history series (Energy, Materials, Robots, Colony), a range (30 d, 1 y, all) and
    /// one chart. Units come from how <c>PlanetSimulation.Records.cs</c> writes the series: energy in Wh over one planet day (shown as kWh per day;
    /// "stored" is the battery level at the end of the day, kWh), materials in kg (mined and used per day, held at the end of the day), the rest are counts.
    /// The chart is rebuilt only when the series, the range or the day count changes.
    /// </summary>
    public sealed class HistoryPanel
    {
        sealed class Entry
        {
            public string Label, Series, Unit;
            public double Divisor = 1.0;
            public bool Stacked;
            public Color Color = UiPalette.Cool;
        }

        // Distinct colours for the source kinds (one per EnergySourceKind, in enum order).
        static readonly Color[] KindColors =
        {
            UiPalette.Accent,                    // Solar
            new Color(0.47f, 0.75f, 1f),         // Tidal
            new Color(0.35f, 0.85f, 0.85f),      // Wave
            new Color(0.40f, 0.52f, 0.95f),      // Barrage
            UiPalette.Good,                      // Wind
            new Color(0.70f, 0.70f, 0.75f),      // Rtg
            new Color(0.85f, 0.55f, 0.90f),      // Battery
            UiPalette.Critical,                  // Fission
        };

        const string Kwh = "kWh per day";
        static readonly string[] Groups = { "Energy", "Materials", "Robots", "Colony" };
        static readonly string[] MaterialWhat = { "mined", "used", "held" };

        readonly VisualElement root;
        readonly VisualElement pickerRow, rangeRow, legend;
        readonly HistoryChart chart;
        readonly List<Button> groupButtons = new List<Button>(), rangeButtons = new List<Button>();

        int group;            // index into Groups
        string entryKey = "energy.made";
        string material;      // Material name chosen in the Materials group
        int what = 0;         // index into MaterialWhat
        int rangeDays = 30;   // 0 = all
        string builtKey;
        string builtPicker;

        public VisualElement Root => root;

        public HistoryPanel()
        {
            root = new VisualElement();
            var groupRow = new VisualElement { style = { flexDirection = FlexDirection.Row, flexWrap = Wrap.Wrap, marginBottom = 4 } };
            for (int i = 0; i < Groups.Length; i++)
            {
                int g = i;
                Button b = Make(Groups[i], () => { group = g; entryKey = null; builtKey = null; });
                groupButtons.Add(b);
                groupRow.Add(b);
            }
            root.Add(groupRow);
            pickerRow = new VisualElement { style = { flexDirection = FlexDirection.Row, flexWrap = Wrap.Wrap, alignItems = Align.Center, marginBottom = 4 } };
            root.Add(pickerRow);
            rangeRow = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
            foreach (var (text, days) in new[] { ("30 d", 30), ("1 y", 365), ("All", 0) })
            {
                int d = days;
                Button b = Make(text, () => { rangeDays = d; builtKey = null; });
                b.userData = d;
                rangeButtons.Add(b);
                rangeRow.Add(b);
            }
            root.Add(rangeRow);
            chart = new HistoryChart();
            root.Add(chart);
            legend = new VisualElement { style = { flexDirection = FlexDirection.Row, flexWrap = Wrap.Wrap, marginTop = 4 } };
            root.Add(legend);
        }

        static Button Make(string text, Action click)
        {
            var b = new Button(click) { text = text };
            b.AddToClassList("small-button");
            return b;
        }

        static string MaterialLabel(Material m) => Materials.Name(m);

        // ---- the series that exist ----

        static bool Has(HashSet<string> names, string s) => names.Contains(s);

        List<Entry> EntriesFor(int g, HashSet<string> names)
        {
            var list = new List<Entry>();
            void Add(string label, string series, string unit, double div = 1.0, bool stacked = false, Color? color = null)
            {
                if (!stacked && !Has(names, series)) return;
                list.Add(new Entry { Label = label, Series = series, Unit = unit, Divisor = div, Stacked = stacked, Color = color ?? UiPalette.Cool });
            }
            if (g == 0)
            {
                bool anyKind = false;
                foreach (EnergySourceKind k in Enum.GetValues(typeof(EnergySourceKind))) anyKind |= IsGenerator(k) && Has(names, PlanetSimulation.MadeSeries(k));
                if (anyKind) list.Add(new Entry { Label = "Made", Series = "energy.made", Unit = Kwh, Divisor = 1000.0, Stacked = true });
                Add("Made (total)", "energy.made", Kwh, 1000.0, false, UiPalette.Accent);
                Add("Used", "energy.used", Kwh, 1000.0, false, UiPalette.Cool);
                Add("Waste heat", "energy.heat", Kwh, 1000.0, false, UiPalette.Critical);
                Add("Curtailed", "energy.curtailed", Kwh, 1000.0, false, UiPalette.Warning);
                Add("Stored", "energy.stored", "kWh", 1000.0, false, UiPalette.Good);
                Add("Balance", "energy.balance", Kwh, 1000.0, false, UiPalette.Cool);
                foreach (EnergySourceKind k in Enum.GetValues(typeof(EnergySourceKind)))
                    Add(k == EnergySourceKind.Battery ? "Battery out" : "By " + KindName(k).ToLowerInvariant(), PlanetSimulation.MadeSeries(k), Kwh, 1000.0, false, KindColors[(int)k % KindColors.Length]);
            }
            else if (g == 2)
            {
                Add("Count", "robots.count", "robots", 1.0, false, UiPalette.Cool);
                Add("Lost", "robots.lost", "robots lost per day", 1.0, false, UiPalette.Critical);
                Add("Upgraded", "robots.upgraded", "upgrades per day", 1.0, false, UiPalette.Accent);
            }
            else if (g == 3)
            {
                Add("Panels", "panels.count", "panels", 1.0, false, UiPalette.Accent);
                Add("Buildings", "buildings.count", "buildings", 1.0, false, UiPalette.Cool);
                Add("Milestone level", "milestone.level", "milestones reached", 1.0, false, UiPalette.Good);
            }
            return list;
        }

        /// <summary>Battery is a store: its discharge was already counted when a generator made it, so it is never a layer of the stack.</summary>
        static bool IsGenerator(EnergySourceKind k) => k != EnergySourceKind.Battery;

        static string KindName(EnergySourceKind k) => k == EnergySourceKind.Rtg ? "RTG" : k.ToString();

        List<Material> MaterialsPresent(HashSet<string> names)
        {
            var list = new List<Material>();
            foreach (Material m in Materials.All)
                foreach (string w in MaterialWhat)
                    if (names.Contains(PlanetSimulation.MaterialSeries(m, w))) { list.Add(m); break; }
            return list;
        }

        // ---- refresh ----

        public void Refresh(IPlanetSimulation sim)
        {
            DailyHistory rec = sim.Records;
            var names = new HashSet<string>(rec.SeriesNames);
            for (int i = 0; i < groupButtons.Count; i++) groupButtons[i].EnableInClassList("selected", i == group);
            foreach (Button b in rangeButtons) b.EnableInClassList("selected", (int)b.userData == rangeDays);

            // rebuild the picker only when the set of series changes
            string pickerKey = group + "|" + names.Count + "|" + material + "|" + what + "|" + entryKey;
            List<Entry> entries = null;
            List<Material> mats = null;
            if (group == 1)
            {
                mats = MaterialsPresent(names);
                if (mats.Count > 0 && (material == null || !mats.Exists(m => m.ToString() == material))) material = mats[0].ToString();
            }
            else
            {
                entries = EntriesFor(group, names);
                if (entries.Count > 0 && !entries.Exists(e => e.Label == entryKey)) entryKey = entries[0].Label;
            }
            if (pickerKey != builtPicker)
            {
                builtPicker = pickerKey;
                BuildPicker(entries, mats);
            }

            Entry entry = null;
            if (group == 1)
            {
                if (mats.Count > 0 && Enum.TryParse(material, out Material m))
                {
                    string w = MaterialWhat[what];
                    entry = new Entry { Label = MaterialLabel(m) + " " + w, Series = PlanetSimulation.MaterialSeries(m, w), Unit = w == "held" ? "kg" : "kg per day", Color = UiPalette.Cool };
                }
            }
            else if (entries.Count > 0) entry = entries.Find(e => e.Label == entryKey);

            string key = group + "|" + (entry == null ? "-" : entry.Label + entry.Series) + "|" + rangeDays + "|" + rec.Count + "|" + rec.Days + "|" + names.Count;
            if (key == builtKey) return;   // nothing changed: the chart keeps its geometry
            builtKey = key;
            Rebuild(rec, entry);
        }

        void BuildPicker(List<Entry> entries, List<Material> mats)
        {
            pickerRow.Clear();
            if (group == 1)
            {
                if (mats.Count == 0) { pickerRow.Add(Caption("No material has been recorded yet.")); return; }
                var choices = new List<string>();
                foreach (Material m in mats) choices.Add(MaterialLabel(m));
                var drop = new DropdownField(choices, mats.FindIndex(m => m.ToString() == material));
                drop.style.marginRight = 8;
                drop.RegisterValueChangedCallback(_ => { material = mats[drop.index].ToString(); builtKey = null; });
                pickerRow.Add(drop);
                for (int i = 0; i < MaterialWhat.Length; i++)
                {
                    int w = i;
                    Button b = Make(MaterialWhat[i], () => { what = w; builtKey = null; });
                    b.EnableInClassList("selected", i == what);
                    pickerRow.Add(b);
                }
                return;
            }
            if (entries.Count == 0) { pickerRow.Add(Caption("Nothing recorded here yet.")); return; }
            foreach (Entry e in entries)
            {
                string label = e.Label;
                Button b = Make(label, () => { entryKey = label; builtKey = null; });
                b.EnableInClassList("selected", label == entryKey);
                pickerRow.Add(b);
            }
        }

        static Label Caption(string text)
        {
            var l = new Label(text);
            l.AddToClassList("caption");
            l.AddToClassList("wrap");
            return l;
        }

        void Rebuild(DailyHistory rec, Entry entry)
        {
            legend.Clear();
            int count = rec.Count;
            int from = rangeDays == 0 ? 0 : Math.Max(0, count - rangeDays);
            int length = count - from;
            int firstDayNumber = rec.FirstDay + from + 1;   // the first closed day is "Day 1", like the report pages
            if (entry == null || length < 2)
            {
                chart.Show(entry == null ? "" : entry.Unit, firstDayNumber, Array.Empty<HistoryChart.Layer>(), false);
                return;
            }
            var layers = new List<HistoryChart.Layer>();
            if (entry.Stacked)
            {
                foreach (EnergySourceKind k in Enum.GetValues(typeof(EnergySourceKind)))
                {
                    if (!IsGenerator(k)) continue;
                    double[] v = Slice(rec.Series(PlanetSimulation.MadeSeries(k)), from, entry.Divisor);
                    if (!Any(v)) continue;
                    layers.Add(new HistoryChart.Layer { Name = KindName(k), Color = KindColors[(int)k % KindColors.Length], Values = v });
                }
                if (layers.Count == 0) { chart.Show(entry.Unit, firstDayNumber, Array.Empty<HistoryChart.Layer>(), false); return; }
                for (int i = layers.Count - 1; i >= 0; i--) legend.Add(Swatch(layers[i]));
            }
            else
                layers.Add(new HistoryChart.Layer { Name = entry.Label, Color = entry.Color, Values = Slice(rec.Series(entry.Series), from, entry.Divisor) });
            chart.Show(entry.Unit, firstDayNumber, layers, entry.Stacked);
        }

        static double[] Slice(double[] all, int from, double divisor)
        {
            var v = new double[Math.Max(0, all.Length - from)];
            for (int i = 0; i < v.Length; i++) v[i] = all[from + i] / divisor;
            return v;
        }

        static bool Any(double[] v)
        {
            foreach (double d in v) if (d != 0.0) return true;
            return false;
        }

        static VisualElement Swatch(HistoryChart.Layer layer)
        {
            var row = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, marginRight = 12 } };
            var box = new VisualElement { style = { width = 12, height = 12, marginRight = 4, backgroundColor = layer.Color } };
            var text = new Label(layer.Name);
            text.AddToClassList(UiType.Secondary);
            text.style.color = UiPalette.Text;
            row.Add(box);
            row.Add(text);
            return row;
        }
    }
}
