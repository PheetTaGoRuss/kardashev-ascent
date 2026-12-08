using System;
using System.Collections.Generic;
using KardashevAscent.Presentation.Game;
using KardashevAscent.Simulation.Civilization;
using KardashevAscent.Simulation.Game;
using UnityEngine;
using UnityEngine.UIElements;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// The colony overview (C): how big the colony is and why it is or isn't growing, a week of power made and needed
    /// with the battery level and brownouts, energy since landing, and what has been built where.
    /// UI Toolkit: UI/Colony/Colony.uxml + .uss.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class ColonyView : MonoBehaviour
    {
        [SerializeField] SimulationRunner runner;
        [SerializeField] KeyCode toggleKey = KeyCode.C;
        [Tooltip("Seconds between refreshes while open.")]
        [Range(0.1f, 2f)] [SerializeField] float refreshInterval = 0.5f;
        [Tooltip("Tiles listed under Buildings, busiest first.")]
        [Range(1, 10)] [SerializeField] int tilesListed = 5;

        VisualElement panelRoot;
        Label subtitle, demand, demandCaption, growth, growthCaption, supply, supplyCaption, chartCaption, energy, buildings, tiles,
              kardashev, kardashevNotes;
        PowerHistoryChart chart;
        Label robotsText, resourcesText, thinLinesText;
        // Short lines; the full numbers and notes behind "i" (director 2026-11-15, after Oxygen Not Included).
        InfoTip kardashevTip, energyTip, buildingsTip, robotsTip, resourcesTip;
        VisualElement stockChips;
        string stockShape;
        readonly Dictionary<string, List<VisualElement>> sections = new Dictionary<string, List<VisualElement>>();
        readonly Dictionary<string, Button> subTabs = new Dictionary<string, Button>();
        string section = "summary";

        /// <summary>Overview sub-categories: (id, title). Each shows part of the overview.</summary>
        static readonly (string Id, string Title)[] Sections =
            { ("summary", "Summary"), ("power", "Power"), ("robots", "Robots"), ("resources", "Resources"), ("buildings", "Buildings") };
        float nextRefresh;

        /// <summary>True while the overview is shown.</summary>
        public bool Visible { get; private set; }
        public KeyCode ToggleKey => toggleKey;

        void OnEnable()
        {
            VisualElement root = GetComponent<UIDocument>().rootVisualElement;
            if (root == null)
                return;
            root.pickingMode = PickingMode.Ignore;
            ScreenInput.Register(root.panel);

            panelRoot = root.Q("colony");
            subtitle = root.Q<Label>("subtitle");
            demand = root.Q<Label>("demand");
            demandCaption = root.Q<Label>("demand-caption");
            growth = root.Q<Label>("growth");
            growthCaption = root.Q<Label>("growth-caption");
            supply = root.Q<Label>("supply");
            supplyCaption = root.Q<Label>("supply-caption");
            chartCaption = root.Q<Label>("chart-caption");
            energy = root.Q<Label>("energy");
            buildings = root.Q<Label>("buildings");
            tiles = root.Q<Label>("tiles");
            kardashev = root.Q<Label>("kardashev");
            kardashevNotes = root.Q<Label>("kardashev-notes");
            Button close = root.Q<Button>("close");
            if (close != null)
                close.clicked += () => SetVisible(false);

            VisualElement holder = root.Q("chart");
            chart = new PowerHistoryChart();
            chart.style.flexGrow = 1;
            holder?.Add(chart);
            BuildSections(root);
            SetVisible(Visible);
            SystemTabs.Register(new SystemTabs.Tab
            {
                Id = "overview", Title = "Overview", Key = toggleKey, Order = 0,
                IsOpen = () => Visible, SetOpen = SetVisible,
            });
        }

        /// <summary>
        /// Splits the overview into sub-categories: each heading starts a section, and a row of buttons above the
        /// list shows one section at a time.
        /// </summary>
        void BuildSections(VisualElement root)
        {
            var scroll = root.Q<ScrollView>("scroll");
            if (scroll == null)
                return;
            VisualElement content = scroll.contentContainer;
            robotsText = new Label { name = "robots-text" };
            robotsText.AddToClassList("body");
            resourcesText = new Label { name = "resources-text" };
            resourcesText.AddToClassList("body");
            foreach (var (title, label) in new[] { ("ROBOTS", robotsText), ("RESOURCES", resourcesText) })
            {
                var head = new Label(title);
                head.AddToClassList("heading");
                head.AddToClassList("section");
                content.Add(head);
                content.Add(label);
            }
            stockChips = new VisualElement();
            content.Insert(content.IndexOf(resourcesText), stockChips);
            thinLinesText = new Label { name = "thin-lines-text" };
            thinLinesText.AddToClassList("body");
            thinLinesText.AddToClassList("warn");
            thinLinesText.style.display = DisplayStyle.None;
            content.Insert(0, thinLinesText);

            // "i" boxes hold what used to fill the window; the lines themselves stay short.
            if (kardashev != null) kardashevTip = InfoTip.After(kardashev, "");
            if (energy != null) energyTip = InfoTip.After(energy, "");
            if (buildings != null) buildingsTip = InfoTip.After(buildings, "");
            robotsTip = InfoTip.After(robotsText, "");
            resourcesTip = InfoTip.After(resourcesText, "");
            if (kardashevNotes != null) kardashevNotes.style.display = DisplayStyle.None;
            if (tiles != null) tiles.style.display = DisplayStyle.None;

            string current = "summary";
            foreach (VisualElement e in new List<VisualElement>(content.Children()))
            {
                if (e is Label l && l.ClassListContains("section"))
                    current = l.text == "POWER" || l.text == "ENERGY SINCE LANDING" ? "power"
                            : l.text == "BUILDINGS" ? "buildings" : l.text == "ROBOTS" ? "robots"
                            : l.text == "RESOURCES" ? "resources" : "summary";
                if (!sections.TryGetValue(current, out List<VisualElement> list))
                    sections[current] = list = new List<VisualElement>();
                list.Add(e);
            }

            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.flexWrap = Wrap.Wrap;
            row.style.marginTop = 4;
            foreach (var (id, title) in Sections)
            {
                string s = id;
                var b = new Button(() => ShowSection(s)) { text = title };
                b.AddToClassList("tab");
                subTabs[id] = b;
                row.Add(b);
            }
            scroll.parent.Insert(scroll.parent.IndexOf(scroll), row);
            ShowSection(section);
        }

        /// <summary>Show one overview sub-category.</summary>
        public void ShowSection(string id)
        {
            section = id;
            foreach (var pair in sections)
                foreach (VisualElement e in pair.Value)
                    e.style.display = pair.Key == id ? DisplayStyle.Flex : DisplayStyle.None;
            foreach (var pair in subTabs)
                pair.Value.EnableInClassList("selected", pair.Key == id);
            nextRefresh = 0f;
        }

        void OnDisable()
        {
            SystemTabs.Unregister("overview");
            UIDocument document = GetComponent<UIDocument>();
            if (document != null && document.rootVisualElement != null)
                ScreenInput.Unregister(document.rootVisualElement.panel);
        }

        public void SetVisible(bool visible)
        {
            Visible = visible;
            panelRoot?.EnableInClassList("hidden", !visible);
            nextRefresh = 0f;
        }

        void Update()
        {
            if (ScreenInput.KeyDown(toggleKey))
                SystemTabs.Toggle("overview");
            if (!Visible || panelRoot == null || Time.unscaledTime < nextRefresh)
                return;
            nextRefresh = Time.unscaledTime + refreshInterval;
            IPlanetSimulation sim = runner != null ? runner.Simulation : null;
            if (sim != null)
                Refresh(sim);
        }

        /// <summary>The grid warnings shown together, one per line (null when there are none).</summary>
        internal static string JoinWarnings(string a, string b) => a == null ? b : b == null ? a : a + System.Environment.NewLine + b;

        void Refresh(IPlanetSimulation sim)
        {
            double dayHours = sim.DayLengthHours > 0.0 ? sim.DayLengthHours : 24.0;
            int day = (int)(sim.TimeHours / dayHours) + 1;
            subtitle.text = $"Day {day} since landing · {toggleKey}: close";

            string thin = JoinWarnings(sim.LinesTooThinWarning(), sim.StrandedGenerationWarning());
            if (thinLinesText != null) { thinLinesText.text = thin ?? ""; thinLinesText.style.display = thin != null ? DisplayStyle.Flex : DisplayStyle.None; }

            demand.text = Format.Power(sim.DemandW);
            // demand chases only the power that reaches the colony: show what stands off the grid, so the player sees power that never becomes demand
            demandCaption.text = $"target {Format.Power(sim.DemandTargetW)}" + (sim.StrandedGenerationW > 1000.0 ? $" · {Format.Power(sim.StrandedGenerationW)} made off the grid" : "");

            if (sim.IsColonyGrowing)
            {
                growth.text = "Growing";
                growthCaption.text = $"toward {Format.Power(sim.DemandTargetW)}";
            }
            else if (sim.HoursSinceBrownout < dayHours)
            {
                growth.text = "Held back";
                growthCaption.text = $"1 day without brownout · {Math.Max(0.0, dayHours - sim.HoursSinceBrownout):0} h left";
            }
            else
            {
                growth.text = "At target";
                growthCaption.text = "more panels raise the target";
            }
            growth.EnableInClassList("good", growth.text == "Growing");
            growth.EnableInClassList("warn", growth.text == "Held back");

            PowerHistory h = sim.History;
            supply.text = $"{h.ServedShare * 100.0:0.0} %";
            supplyCaption.text = h.BrownoutHours > 0.0
                ? $"of demand met · {FormatHours(h.BrownoutHours, dayHours)} of brownout"
                : "of demand met · no brownouts";

            chart.SetHistory(h, sim.TimeHours, dayHours);
            RefreshRobotsAndResources(sim);
            double spanHours = h.Capacity * h.SampleHours;
            chartCaption.text = $"Last {spanHours / dayHours:0} days, one point per {FormatHours(h.SampleHours, dayHours)}";

            double curtailed = Math.Max(0.0, h.TotalGeneratedWh - h.TotalServedWh - h.TotalBuildWh);
            energy.text = $"Made {Format.Energy(h.TotalGeneratedWh)} · used {Format.Energy(h.TotalServedWh)}";
            if (energyTip != null)
                energyTip.Text =
                    $"Generated  {Format.Energy(h.TotalGeneratedWh)}\n" +
                    $"Used by the colony  {Format.Energy(h.TotalServedWh)}\n" +
                    $"Made into build parts (old saves)  {Format.Energy(h.TotalBuildWh)}\n" +
                    $"Stored or lost in the battery  {Format.Energy(curtailed)}\n" +
                    "Since landing. Power the colony can't use or store is lost (curtailed).";

            UpdateBuildings(sim);
            UpdateKardashev(sim);
        }

        /// <summary>
        /// Absolute K and planet K side by side, as docs/physics/physics-verification.md item 10 asks: the per-planet
        /// target is a game rule, and Type I is a small share of the starlight a planet gets, not all of it.
        /// </summary>
        /// <summary>Milestones reached and what the next one needs (a whole day's average, not a sunny noon).</summary>
        static string Milestones(IPlanetSimulation sim)
        {
            int n = sim.MilestonesReached;
            string reached = $"Milestones  {n} of 10";
            if (n >= 10)
                return reached + " · this planet's Type I reached";
            double next = Kardashev.PowerForMilestone(n + 1, sim.TypeITargetW);
            string day = sim.DayAveragePowerW > 0.0 ? $"last day averaged {Format.Power(sim.DayAveragePowerW)}" : "first day not over yet";
            return $"{reached} · next at {Format.Power(next)} through a whole day ({day})";
        }

        void UpdateKardashev(IPlanetSimulation sim)
        {
            if (kardashev == null)
                return;
            double p = sim.KardashevPowerW, target = sim.TypeITargetW;
            double tenfolds = Kardashev.K(target) - sim.KardashevK;
            string full =
                $"Absolute K  {sim.KardashevK:0.00} · {Format.Power(p)} used\n" +
                $"Planet K  {sim.PlanetK:0.00} · {Format.Percent(Kardashev.PlanetCompletion(p, target))} of this planet's target\n" +
                $"Target  {Format.Power(target)} (absolute K {Kardashev.K(target):0.00})" +
                (tenfolds > 0.0 ? $" · power must grow 10× about {tenfolds * 10.0:0} more times" : " · reached") + "\n" +
                Milestones(sim);
            int n = sim.MilestonesReached;
            kardashev.text = $"K {sim.KardashevK:0.00} · planet K {sim.PlanetK:0.00} · milestone {n}/10";

            double intercepted = target / Kardashev.TypeIShareOfIntercepted;
            string notes =
                $"K = (log₁₀ P − 6) / 10, so each +0.1 is ten times the power.\n" +
                $"Humanity in 2024: K ≈ {Kardashev.K(Kardashev.Humanity2024W):0.00} (≈{Kardashev.Humanity2024W / 1e12:0} TW).\n" +
                $"This planet intercepts {Format.Power(intercepted)} of starlight; its target is " +
                $"{Kardashev.TypeIShareOfIntercepted * 100.0:0.#} % of that, as Sagan's Type I is of Earth's.\n" +
                "The per-planet target is a game rule, not a scientific definition.";
            if (kardashevTip != null)
                kardashevTip.Text = full + "\n\n" + notes;
        }

        void UpdateBuildings(IPlanetSimulation sim)
        {
            int panels = 0, panelSites = 0, yards = 0, yardSites = 0;
            double panelArea = 0.0;
            var perTile = new Dictionary<int, (int Panels, int Yards)>();
            foreach (BuildingRecord r in sim.CaptureState().Buildings)
            {
                perTile.TryGetValue(r.Tile, out var n);
                if (r.Type == BuildingType.SolarPanel || r.Type == BuildingType.FloatingSolar)
                {
                    panels++;
                    panelArea += r.AreaM2;
                    if (r.UnderConstruction) panelSites++;
                    n.Panels++;
                }
                else if (r.Type == BuildingType.Battery)
                {
                    yards++;
                    if (r.UnderConstruction) yardSites++;
                    n.Yards++;
                }
                perTile[r.Tile] = n;
            }

            buildings.text = $"Panels {panels} · yards {yards} · {Format.Energy(sim.BatteryCapacityWh)} storage" +
                             (sim.ConstructionQueueCount > 0 ? $" · {sim.ConstructionQueueCount} sites" : "");
            string buildingsFull =
                $"Solar panels  {panels}{Sites(panelSites)} · {PanelTiers.FormatArea(panelArea)} of ground\n" +
                $"New panels are  {PanelTiers.All[sim.PanelTier].Name.ToLowerInvariant()}s ({PanelTiers.FormatArea(sim.NewPanelAreaM2(sim.BaseTileId))} per slot)" +
                NextTier(sim) + "\n" +
                $"Battery yards  {yards}{Sites(yardSites)} · storage {Format.Energy(sim.BatteryCapacityWh)}\n" +
                (sim.ConstructionQueueCount > 0 ? $"Sites still need  {sim.ConstructionRemaining.Describe()}" : "No sites waiting");

            if (perTile.Count == 0)
            {
                if (buildingsTip != null) buildingsTip.Text = buildingsFull + "\n\nNothing built yet. Click a tile to open its site.";
                return;
            }
            var list = new List<KeyValuePair<int, (int Panels, int Yards)>>(perTile);
            list.Sort((a, b) =>
            {
                int bySize = (b.Value.Panels + b.Value.Yards).CompareTo(a.Value.Panels + a.Value.Yards);
                return bySize != 0 ? bySize : a.Key.CompareTo(b.Key);
            });
            var lines = new List<string> { $"Built on {perTile.Count} tile{(perTile.Count == 1 ? "" : "s")}" };
            for (int i = 0; i < list.Count && i < tilesListed; i++)
            {
                var e = list[i];
                string where = e.Key == sim.BaseTileId ? " (base)" : "";
                lines.Add($"  Tile #{e.Key}{where}: {e.Value.Panels} panels, {e.Value.Yards} yards");
            }
            if (list.Count > tilesListed)
                lines.Add($"  … and {list.Count - tilesListed} more");
            if (buildingsTip != null) buildingsTip.Text = buildingsFull + "\n\n" + string.Join("\n", lines);
        }

        static string NextTier(IPlanetSimulation sim)
        {
            int next = sim.PanelTier + 1;
            return next < PanelTiers.All.Length
                ? $" · {PanelTiers.All[next].Name.ToLowerInvariant()}s at milestone {PanelTiers.All[next].Milestone}"
                : "";
        }

        static string Sites(int n) => n > 0 ? $" ({n} under construction)" : "";

        static string FormatHours(double hours, double dayHours) =>
            hours >= 2.0 * dayHours ? $"{hours / dayHours:0.#} days" : $"{hours:0.#} h";

        void RefreshRobotsAndResources(IPlanetSimulation sim)
        {
            if (robotsText == null)
                return;
            var w = sim.Workforce;
            int working = 0, charging = 0, down = 0, returning = 0;
            foreach (var r in w.Robots)
            {
                if (r.State == KardashevAscent.Simulation.Robots.RobotState.Working) working++;
                else if (r.State == KardashevAscent.Simulation.Robots.RobotState.Charging) charging++;
                else if (r.State == KardashevAscent.Simulation.Robots.RobotState.Shutdown) down++;
                else if (r.State == KardashevAscent.Simulation.Robots.RobotState.Returning) returning++;
            }
            robotsText.text = $"{w.Robots.Count} robots · {working} working" + (returning > 0 ? $" · {returning} returning" : "") + $" · {charging} charging" + (down > 0 ? $" · {down} down" : "");
            if (robotsTip != null)
                robotsTip.Text = $"{w.Robots.Count} robots in {w.Groups.Count} group{(w.Groups.Count == 1 ? "" : "s")} · {working} working · " + (returning > 0 ? $"{returning} returning toward work through chargers · " : "") +
                                 $"{charging} charging · {down} shut down. {sim.ConstructionQueueCount} construction sites waiting. " +
                                 "Details and orders: Robots (G).";
            string stock = "";
            foreach (var m in KardashevAscent.Simulation.Resources.Materials.All)
                if (sim.Materials[m] > 0.0)
                    stock += (stock.Length > 0 ? ", " : "") + $"{KardashevAscent.Simulation.Resources.Materials.Name(m).ToLowerInvariant()} {sim.Materials[m]:0} kg";
            int surveyed = 0;
            foreach (int _ in sim.Deposits.Surveyed) surveyed++;
            // Materials as icons; a line for the surveys; the rest behind "i".
            string shape = stock + "|" + sim.ConstructionShortfall.Describe();
            if (stockChips != null && shape != stockShape)
            {
                stockShape = shape;
                var shown = new List<KardashevAscent.Simulation.Resources.Material>();
                foreach (var m in KardashevAscent.Simulation.Resources.Materials.All)
                    if (sim.Materials[m] > 0.0) shown.Add(m);
                MaterialChips.FillStock(stockChips, sim.Materials, shown.ToArray());
            }
            resourcesText.text = $"{surveyed} tile{(surveyed == 1 ? "" : "s")} surveyed" +
                                 (sim.ConstructionShortfall.IsEmpty ? "" : " · sites short of materials");
            resourcesText.style.color = sim.ConstructionShortfall.IsEmpty ? StyleKeyword.Null : UiPalette.Critical;
            if (resourcesTip != null)
                resourcesTip.Text = $"Materials: {(stock.Length > 0 ? stock : "none yet")}\n" +
                                    (sim.RefineryKitCopperKg > 0.0 ? $"Refinery kit: {sim.RefineryKitCopperKg:0} kg Cu (for the first alumina plant and electrolysis cell only)\n" : "") +
                                    (sim.ConstructionShortfall.IsEmpty ? "" : $"Sites are short of {sim.ConstructionShortfall.Describe()}\n") +
                                    $"{surveyed} tile{(surveyed == 1 ? "" : "s")} surveyed. Workshops and jobs: Manufacturing (U).";
        }
    }

    /// <summary>
    /// A week of colony power: generation and demand (left axis, W) and battery charge (right axis, %),
    /// with brownout hours shaded.
    /// </summary>
    public sealed class PowerHistoryChart : VisualElement
    {
        static readonly Color GenerationColor = new Color32(143, 179, 255, 255);
        static readonly Color DemandColor = new Color32(242, 190, 80, 255);
        static readonly Color BatteryColor = new Color32(95, 211, 141, 200);
        static readonly Color BrownoutColor = new Color32(255, 120, 105, 60);
        static readonly Color GridColor = new Color(1f, 1f, 1f, 0.08f);

        const float PadLeft = 44f, PadRight = 30f, PadTop = 6f, PadBottom = 14f;

        PowerSample[] samples = Array.Empty<PowerSample>();
        double nowHours, spanHours = 1.0, dayHours = 24.0, maxW = 1.0;
        readonly Label topLabel, zeroLabel, fullLabel, emptyLabel, startLabel, endLabel;

        public PowerHistoryChart()
        {
            generateVisualContent += Draw;
            pickingMode = PickingMode.Ignore;
            topLabel = AxisLabel();
            zeroLabel = AxisLabel("0");
            fullLabel = AxisLabel("100%");
            emptyLabel = AxisLabel("0%");
            startLabel = AxisLabel();
            endLabel = AxisLabel("now");
            RegisterCallback<GeometryChangedEvent>(_ => PlaceLabels());
        }

        Label AxisLabel(string text = "")
        {
            var label = new Label(text);
            label.AddToClassList("axis-label");
            Add(label);
            return label;
        }

        public void SetHistory(PowerHistory history, double timeHours, double planetDayHours)
        {
            if (samples.Length != history.Count)
                samples = new PowerSample[history.Count];
            double peak = 0.0;
            for (int i = 0; i < history.Count; i++)
            {
                samples[i] = history[i];
                peak = Math.Max(peak, Math.Max(samples[i].GenerationW, samples[i].DemandW));
            }
            nowHours = timeHours;
            dayHours = planetDayHours;
            spanHours = history.Capacity * history.SampleHours;
            maxW = NiceCeiling(Math.Max(peak, 1.0) * 1.05);
            topLabel.text = Format.Power(maxW);
            startLabel.text = $"−{spanHours / dayHours:0} d";
            PlaceLabels();
            MarkDirtyRepaint();
        }

        float X(double t, Rect r)
        {
            double share = 1.0 - (nowHours - t) / spanHours;
            return r.xMin + PadLeft + (float)Math.Max(0.0, Math.Min(1.0, share)) * (r.width - PadLeft - PadRight);
        }

        float Y(double share, Rect r) =>
            r.yMax - PadBottom - (float)Math.Max(0.0, Math.Min(1.0, share)) * (r.height - PadBottom - PadTop);

        void PlaceLabels()
        {
            Rect r = contentRect;
            if (r.width <= 0f)
                return;
            Place(topLabel, 2f, Y(1.0, r) - 6f);
            Place(zeroLabel, PadLeft - 12f, Y(0.0, r) - 6f);
            Place(fullLabel, r.width - PadRight + 3f, Y(1.0, r) - 6f);
            Place(emptyLabel, r.width - PadRight + 3f, Y(0.0, r) - 6f);
            Place(startLabel, PadLeft, r.height - PadBottom + 1f);
            Place(endLabel, r.width - PadRight - 18f, r.height - PadBottom + 1f);
        }

        static void Place(Label label, float left, float top)
        {
            label.style.left = left;
            label.style.top = top;
        }

        void Draw(MeshGenerationContext ctx)
        {
            Rect r = contentRect;
            Painter2D p = ctx.painter2D;

            // Grid: quarters of the power axis, one line per planet day.
            p.strokeColor = GridColor;
            p.lineWidth = 1f;
            for (int i = 0; i <= 4; i++)
                Line(p, new Vector2(r.xMin + PadLeft, Y(i / 4.0, r)), new Vector2(r.xMax - PadRight, Y(i / 4.0, r)));
            for (double t = Math.Floor(nowHours / dayHours) * dayHours; t > nowHours - spanHours; t -= dayHours)
                Line(p, new Vector2(X(t, r), Y(0.0, r)), new Vector2(X(t, r), Y(1.0, r)));

            if (samples.Length == 0)
                return;

            // Brownouts: shade each sample where the colony got less than it asked for.
            p.fillColor = BrownoutColor;
            double step = samples.Length > 1 ? samples[1].TimeHours - samples[0].TimeHours : spanHours / 168.0;
            foreach (PowerSample s in samples)
            {
                if (s.ServedW >= s.DemandW * 0.999)
                    continue;
                float x0 = X(s.TimeHours - step, r), x1 = X(s.TimeHours, r);
                p.BeginPath();
                p.MoveTo(new Vector2(x0, Y(0.0, r)));
                p.LineTo(new Vector2(x1, Y(0.0, r)));
                p.LineTo(new Vector2(x1, Y(1.0, r)));
                p.LineTo(new Vector2(x0, Y(1.0, r)));
                p.ClosePath();
                p.Fill();
            }

            Series(p, r, BatteryColor, 1.5f, s => s.BatteryFraction);
            Series(p, r, DemandColor, 2f, s => s.DemandW / maxW);
            Series(p, r, GenerationColor, 2f, s => s.GenerationW / maxW);
        }

        void Series(Painter2D p, Rect r, Color color, float width, Func<PowerSample, double> value)
        {
            p.strokeColor = color;
            p.lineWidth = width;
            p.lineJoin = LineJoin.Round;
            p.BeginPath();
            for (int i = 0; i < samples.Length; i++)
            {
                var pt = new Vector2(X(samples[i].TimeHours, r), Y(value(samples[i]), r));
                if (i == 0) p.MoveTo(pt);
                else p.LineTo(pt);
            }
            p.Stroke();
        }

        static void Line(Painter2D p, Vector2 a, Vector2 b)
        {
            p.BeginPath();
            p.MoveTo(a);
            p.LineTo(b);
            p.Stroke();
        }

        /// <summary>1, 2 or 5 × a power of ten, at or above <paramref name="w"/>.</summary>
        static double NiceCeiling(double w)
        {
            double scale = Math.Pow(10.0, Math.Floor(Math.Log10(w)));
            foreach (double m in new[] { 1.0, 2.0, 5.0, 10.0 })
                if (m * scale >= w)
                    return m * scale;
            return 10.0 * scale;
        }

    }
}
