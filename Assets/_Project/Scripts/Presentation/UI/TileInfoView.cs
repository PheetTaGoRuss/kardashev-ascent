using System;
using KardashevAscent.Presentation.Game;
using KardashevAscent.Presentation.Planet;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using Material = KardashevAscent.Simulation.Resources.Material;
using KardashevAscent.Simulation.Solar;
using UnityEngine;
using UnityEngine.UIElements;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// Tile information panel (#13), shown while a tile's site is open: where the tile is, its yearly sunlight,
    /// the best panel angle, a sun-path chart (the star's track on the solstices and the equinox, with where it is now
    /// and where the panel faces), the panel's energy month by month, and the formulas behind them.
    /// UI Toolkit: UI/TileInfo/TileInfo.uxml + .uss.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class TileInfoView : MonoBehaviour
    {
        [SerializeField] SimulationRunner runner;
        [SerializeField] TilePicker picker;
        [SerializeField] PanelPlacer placer;
        [SerializeField] LightPotentialOverlay lightMap;
        [Tooltip("Seconds between refreshes of the live parts (star position, panel angles).")]
        [Range(0.05f, 1f)] [SerializeField] float refreshInterval = 0.2f;

        static readonly string[] MonthNames = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "10", "11", "12" };

        VisualElement panelRoot, monthly, monthLabels, groundActions;
        Label heatText;   // "Waste heat: X kW, +Y mK", only where heat is released
        Label supplyText;   // "no load can reach this tile", only when true
        VisualElement reachRow; Label reachText; Button reachGo;   // where one charger would open it, with a Go button
        int reachGoTile = -1;
        bool reachGoBuild;   // the Go button builds a charger there instead of moving the camera
        Button reachWorkshop, reachWire;   // reachWire: "Wire tile X" (ReachKind.NeedsPowerLine)
        ReachAdvice reachWireAdvice;
        Label ground, landingText, weatherHead, weatherNow, weatherForecast;
        // "Storage here" and "Measured here": their own headed sections, two lines and a "more" toggle (UI/UX pass 1)
        Label storageHead, storageText, measuredHead, measuredText;
        Button storageMore, measuredMore;
        bool storageOpen, measuredOpen;
        VisualElement landingActions;
        string groundShape, landingShape;
        Label title, place, sunlight, bestLabel, bestCaption, sunPathCaption, monthlyCaption, monthlyHover, legend1, legend2;
        SunPathChart sunPath;
        // Short lines with the full story behind "i" (director 2026-11-15, after Oxygen Not Included), in two tabs.
        InfoTip placeTip, sunlightTip, bestTip, groundTip, sunTip;
        VisualElement groundChips, overviewTab, sunTab;
        Button overviewButton, sunButton;
        static bool showSunTab;
        int shownTile = -1;
        bool shownKnowsLatitude;
        double shownTilt = double.NaN, shownAzimuth = double.NaN;
        double[] months;
        float nextRefresh;

        void OnEnable()
        {
            VisualElement root = GetComponent<UIDocument>().rootVisualElement;
            if (root == null)
                return;
            root.pickingMode = PickingMode.Ignore;
            ScreenInput.Register(root.panel);

            panelRoot = root.Q("tile-info");
            PanelDrag.AddGrip(panelRoot);   // drag it anywhere (director 2026-11-14)
            title = root.Q<Label>("title");
            place = root.Q<Label>("place");
            sunlight = root.Q<Label>("sunlight");
            bestLabel = root.Q<Label>("best");
            bestCaption = root.Q<Label>("best-caption");
            sunPathCaption = root.Q<Label>("sunpath-caption");
            monthlyCaption = root.Q<Label>("monthly-caption");
            monthlyHover = root.Q<Label>("monthly-hover");
            legend1 = root.Q<Label>("legend-1");
            legend2 = root.Q<Label>("legend-2");
            monthly = root.Q("monthly");
            monthLabels = root.Q("month-labels");
            ground = root.Q<Label>("ground");
            // the weather strip sits above the ground section (Weather W6)
            if (ground != null && ground.parent != null)
            {
                VisualElement parent = ground.parent;
                int at = Math.Max(0, parent.IndexOf(ground) - 1);   // before the GROUND heading
                weatherHead = new Label("WEATHER NOW"); weatherHead.AddToClassList("heading"); weatherHead.AddToClassList("section");
                weatherNow = new Label(); weatherNow.AddToClassList("caption"); weatherNow.AddToClassList("wrap");
                weatherNow.tooltip = "Sunlight: the light reaching the ground compared with this tile's usual cloud cover. Over 100 % means a clearer sky than usual.";
                weatherForecast = new Label(); weatherForecast.AddToClassList("caption"); weatherForecast.AddToClassList("wrap");
                storageHead = new Label("STORAGE HERE"); storageHead.AddToClassList("heading"); storageHead.AddToClassList("section");
                storageText = new Label(); storageText.AddToClassList("caption"); storageText.AddToClassList("wrap");
                storageMore = new Button(() => { storageOpen = !storageOpen; shownTile = -1; }) { text = "more" }; storageMore.AddToClassList("small-button");
                measuredHead = new Label("MEASURED HERE (F7 Knowledge)"); measuredHead.AddToClassList("heading"); measuredHead.AddToClassList("section");
                measuredText = new Label(); measuredText.AddToClassList("caption"); measuredText.AddToClassList("wrap");
                measuredMore = new Button(() => { measuredOpen = !measuredOpen; shownTile = -1; }) { text = "more" }; measuredMore.AddToClassList("small-button");
                heatText = new Label(); heatText.AddToClassList("caption"); heatText.AddToClassList("wrap"); heatText.style.display = DisplayStyle.None;
                supplyText = new Label(); supplyText.AddToClassList("caption"); supplyText.AddToClassList("wrap");
                supplyText.style.color = UiPalette.Warning; supplyText.style.display = DisplayStyle.None;
                reachRow = new VisualElement(); reachRow.style.flexDirection = FlexDirection.Row; reachRow.style.alignItems = Align.Center; reachRow.style.display = DisplayStyle.None;
                reachText = new Label(); reachText.AddToClassList("caption"); reachText.AddToClassList("wrap"); reachText.style.flexShrink = 1; reachText.style.flexGrow = 1;
                reachGo = new Button(() => { if (reachGoTile < 0) return; if (reachGoBuild) ReachAdviceCache.BuildCharger(runner != null ? runner.Simulation : null, reachGoTile); else if (picker != null) picker.Select(reachGoTile); }) { text = "Go" }; reachGo.AddToClassList("small-button");
                reachWorkshop = new Button(ReachAdviceCache.OpenUpgrades) { text = "Upgrade a robot (G)" }; reachWorkshop.AddToClassList("small-button"); reachWorkshop.style.display = DisplayStyle.None;
                reachWire = new Button(() => { var sm = runner != null ? runner.Simulation : null; if (sm != null) ReachAdviceCache.PlanWire(sm, reachWireAdvice.Tile).Action?.Invoke(); }) { text = "Wire tile" }; reachWire.AddToClassList("small-button"); reachWire.style.display = DisplayStyle.None;
                reachRow.Add(reachText); reachRow.Add(reachGo); reachRow.Add(reachWorkshop); reachRow.Add(reachWire);
                foreach (VisualElement e in new VisualElement[] { measuredMore, measuredText, measuredHead, storageMore, storageText, storageHead, weatherForecast, weatherNow, weatherHead, reachRow, heatText, supplyText })
                    parent.Insert(at, e);
            }
            landingText = root.Q<Label>("landing-text");
            landingActions = root.Q("landing-actions");
            landingShape = null;
            groundActions = root.Q("ground-actions");
            groundShape = null;

            BuildTabsAndTips(root);

            VisualElement holder = root.Q("sunpath");
            sunPath = new SunPathChart();
            sunPath.style.flexGrow = 1;
            holder.Add(sunPath);

            for (int m = 0; m < 12; m++)
            {
                int month = m;
                var bar = new VisualElement();
                bar.AddToClassList("month-bar");
                bar.RegisterCallback<PointerEnterEvent>(_ => ShowMonth(month));
                bar.RegisterCallback<PointerLeaveEvent>(_ => monthlyHover.text = " ");
                monthly.Add(bar);
                var label = new Label(MonthNames[m]);
                label.AddToClassList("month-label");
                monthLabels.Add(label);
            }
            shownTile = -1;
        }

        void BuildTabsAndTips(VisualElement root)
        {
            // Two tabs under the title: Overview (sunlight, best angle, ground) and Sun (path, months, formulas).
            var tabBar = new VisualElement();
            tabBar.style.flexDirection = FlexDirection.Row;
            tabBar.style.marginTop = 8;
            overviewButton = new Button(() => { showSunTab = false; ApplyTab(); }) { text = "Overview" };
            sunButton = new Button(() => { showSunTab = true; ApplyTab(); }) { text = "Sun" };
            foreach (Button b in new[] { overviewButton, sunButton })
            {
                b.AddToClassList("tab");
                b.style.flexGrow = 1;
                tabBar.Add(b);
            }
            overviewTab = new VisualElement();
            sunTab = new VisualElement();
            VisualElement parent = landingActions.parent;
            int at = parent.IndexOf(landingActions) + 1;
            parent.Insert(at, tabBar);
            parent.Insert(at + 1, overviewTab);
            parent.Insert(at + 2, sunTab);

            VisualElement statRow = root.Q(className: "stat-row");
            Label groundHead = null;
            root.Query<Label>().ForEach(l => { if (l.text == "GROUND") groundHead = l; });
            foreach (VisualElement e in new[] { statRow, groundHead, ground, groundActions })
                if (e != null) overviewTab.Add(e);
            // the supply warning and where a charger would open the land: in the Overview, under the numbers (they were left below both tabs)
            if (statRow != null)
            {
                int under = overviewTab.IndexOf(statRow) + 1;
                if (reachRow != null) overviewTab.Insert(under, reachRow);
                if (heatText != null) overviewTab.Insert(under, heatText);
                if (supplyText != null) overviewTab.Insert(under, supplyText);
            }
            groundChips = new VisualElement();
            groundChips.style.flexDirection = FlexDirection.Row;
            groundChips.style.flexWrap = Wrap.Wrap;
            overviewTab.Insert(overviewTab.IndexOf(ground) + 1, groundChips);

            // The formulas move behind the sun path's "i".
            var formulas = root.Q<Foldout>("formulas");
            string formulaText = "";
            if (formulas != null)
            {
                formulas.Query<Label>(className: "formula").ForEach(l => formulaText += l.text + "\n");
                formulas.RemoveFromHierarchy();
            }
            foreach (string name in new[] { "sunpath-fold", "monthly-fold" })
            {
                VisualElement e = root.Q(name);
                if (e != null) sunTab.Add(e);
            }

            // The "i" boxes.
            placeTip = InfoTip.After(place, "");
            if (statRow != null)
            {
                var heads = statRow.Query<Label>(className: "heading").ToList();
                if (heads.Count > 0)
                    sunlightTip = InfoTip.After(heads[0], "Yearly starlight on one flat square metre here, in kWh, after the air and " +
                                                 "the clouds (NASA climate records where there are some). A tilted panel gets more or less.");
                if (heads.Count > 1)
                    bestTip = InfoTip.After(heads[1], "The tilt β (from flat) and facing γ (from north) that catch the most energy over a " +
                                             "year here. It needs the tile's latitude: select a slot, press V for the sky view and measure it there. Rule of thumb: tilt about " +
                                             "your latitude, facing the equator.");
            }
            if (groundHead != null)
                groundTip = InfoTip.After(groundHead, "");
            sunTip = InfoTip.After(sunPathCaption, "Looking straight up: the centre is overhead, the rim is the horizon, north at " +
                                   "the top. The lines are the star's path on the shortest day, the longest day and an equinox.\n\n" +
                                   "Formulas:\n" + formulaText.TrimEnd('\n'));
            ApplyTab();
        }

        void ApplyTab()
        {
            if (overviewTab == null) return;
            overviewTab.style.display = showSunTab ? DisplayStyle.None : DisplayStyle.Flex;
            sunTab.style.display = showSunTab ? DisplayStyle.Flex : DisplayStyle.None;
            overviewButton.EnableInClassList("selected", !showSunTab);
            sunButton.EnableInClassList("selected", showSunTab);
        }

        void OnDisable()
        {
            UIDocument document = GetComponent<UIDocument>();
            if (document != null && document.rootVisualElement != null)
                ScreenInput.Unregister(document.rootVisualElement.panel);
        }

        void Update()
        {
            IPlanetSimulation sim = runner != null ? runner.Simulation : null;
            int tile = picker != null ? picker.SelectedTile : -1;
            if (panelRoot == null)
                return;
            panelRoot.EnableInClassList("hidden", sim == null || tile < 0);
            if (sim == null || tile < 0)
            {
                shownTile = -1;
                return;
            }

            // The tile's place and sun path appear once its latitude is measured (director 2026-11-14).
            bool knows = sim.Notebook != null && sim.Notebook.KnowsLatitude(tile);
            if (tile != shownTile || knows != shownKnowsLatitude)
            {
                shownKnowsLatitude = knows;
                shownTile = tile;
                shownTilt = shownAzimuth = double.NaN;
                ShowTile(sim, tile);
                nextRefresh = 0f;
            }
            if (Time.unscaledTime < nextRefresh)
                return;
            nextRefresh = Time.unscaledTime + refreshInterval;
            Refresh(sim, tile);
            RefreshGround(sim, tile);
            RefreshLanding(sim, tile);
        }

        Label landingWarn;
        IPlanetSimulation landingWarnSim;
        readonly System.Collections.Generic.Dictionary<int, string> landingWarnCache = new System.Collections.Generic.Dictionary<int, string>();

        /// <summary>
        /// The warnings under the landing line: dark winters (<c>PlanetSimulation.LandingWinterWarning</c>, at once) and metals (<c>PlanetSimulation.LandingMetalWarning</c>). The metal one can take about 2 s on Mars, so it runs once per tile, after the panel
        /// has drawn "Checking metals", never on the per-frame refresh; the answer is cached for this landing choice. It never blocks the button.
        /// </summary>
        void ShowLandingWarning(IPlanetSimulation sim, int tile, bool choosing, string shape)
        {
            if (landingWarn == null)
            {
                if (landingText.parent == null) return;
                landingWarn = new Label();
                landingWarn.AddToClassList(UiType.Body);
                landingWarn.style.whiteSpace = WhiteSpace.Normal;
                landingWarn.style.color = new Color(1f, 0.74f, 0.3f);
                landingText.parent.Insert(landingText.parent.IndexOf(landingText) + 1, landingWarn);
            }
            var real = sim as PlanetSimulation;
            if (!ReferenceEquals(sim, landingWarnSim)) { landingWarnSim = sim; landingWarnCache.Clear(); }
            if (!choosing || real == null) { landingWarn.style.display = DisplayStyle.None; return; }
            if (landingWarnCache.TryGetValue(tile, out string known)) { SetLandingWarning(known); return; }
            string winter = real.LandingWinterWarning(tile);
            SetLandingWarning(Lines(winter, "Checking metals in reach…"));
            landingWarn.schedule.Execute(() =>
            {
                if (landingShape != shape || !ReferenceEquals(sim, landingWarnSim)) return;   // another tile was picked meanwhile
                string warning = Lines(winter, real.LandingMetalWarning(tile));
                landingWarnCache[tile] = warning;
                SetLandingWarning(warning);
            }).StartingIn(80);
        }

        static string Lines(string a, string b) => a == null ? b : b == null ? a : a + "\n" + b;

        void SetLandingWarning(string text)
        {
            landingWarn.text = text ?? "";
            landingWarn.style.display = string.IsNullOrEmpty(text) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        /// <summary>
        /// While choosing where to land (time stopped), a button to land on this tile; once landed, where the colony is.
        /// The colony can't move after landing (decided 2026-11-14).
        /// </summary>
        void RefreshLanding(IPlanetSimulation sim, int tile)
        {
            if (landingText == null || landingActions == null)
                return;
            bool here = tile == sim.BaseTileId, water = sim.GetTile(tile).IsWater;
            bool landing = GameFlow.Phase == GamePhase.Landing;
            string shape = $"{tile}|{sim.BaseTileId}|{landing}";
            if (shape == landingShape)
                return;
            landingShape = shape;
            landingActions.Clear();
            ShowLandingWarning(sim, tile, landing && Terrains.LandingProblem(sim.GetTile(tile).Terrain) == null, shape);
            string problem = Terrains.LandingProblem(sim.GetTile(tile).Terrain);
            if (landing && problem != null)
                landingText.text = problem + " Pick another tile.";
            else if (landing)
            {
                landingText.text = "Land here? The colony can't move later.";
                var b = new Button(() =>
                {
                    string why = runner.LandAt(tile, true);
                    landingShape = null;
                    if (why != null)
                    {
                        landingText.text = why;
                        return;
                    }
                    GameFlow.Landed(tile);
                }) { text = "LAND HERE" };
                // Big and bright so it can't be missed (director 2026-11-15).
                b.AddToClassList("primary-button");
                b.AddToClassList("land-here");
                b.style.flexGrow = 1;
                b.style.height = 48;
                b.AddToClassList(UiType.Value);
                b.style.marginTop = 6;
                b.style.unityFontStyleAndWeight = FontStyle.Bold;
                b.style.letterSpacing = 2;
                landingActions.Add(b);
            }
            else if (here)
                landingText.text = "Landing site · R: fly back";
            else
                landingText.text = "";
            landingText.EnableInClassList("hidden", landingText.text.Length == 0);
        }

        /// <summary>
        /// What is known about the tile's ground (phase 3a): rock always; the rest after a robot surveys it. Buttons
        /// order a survey or keep robots mining a material here (click again to stop).
        /// </summary>
        static bool CoresWaiting(IPlanetSimulation sim, int tile)
        {
            foreach (KardashevAscent.Simulation.Resources.SurveyPuzzle p in sim.SurveyPuzzles)
                if (p.Tile == tile) return true;
            return false;
        }

        /// <summary>"42 t of 50 t left", "used up" or "never runs out" (director 2026-11-15: deposits run out).</summary>
        /// <summary>A grade as the colony knows it: a range ("0.31 ± 0.08") until the ore assay, exact after. Rock is always exact.</summary>
        static string GradeText(IPlanetSimulation sim, int tile, Deposit d, bool rough)
        {
            if (d.Material == Material.Rock) return d.Grade.ToString("0.00");
            var e = sim.GradeEstimate(tile, d.Material);
            if (e.IsExact) return Marks.Glyph(Mark.Measured) + " " + (rough ? "±" : "") + d.Grade.ToString("0.00");
            return $"{Marks.Glyph(Mark.Estimated)} about {e.Value:0.00} ({e.Low:0.00} to {e.High:0.00})";
        }

        static string Left(DepositMap map, int tile, Material m)
        {
            if (map.IsEndless(tile, m)) return "never runs out (sea water)";
            if (map.IsExhausted(tile, m)) return "used up";
            return $"{Tonnes(map.RemainingKg(tile, m))} of {Tonnes(map.ReserveKg(tile, m))} left";
        }

        static string Tonnes(double kg) => kg >= 10_000.0 ? $"{kg / 1000.0:0} t" : kg >= 1000.0 ? $"{kg / 1000.0:0.0} t" : $"{kg:0} kg";

        void RefreshGround(IPlanetSimulation sim, int tile)
        {
            if (ground == null || groundActions == null)
                return;
            DepositMap map = sim.Deposits;
            TileInfo info = sim.GetTile(tile);
            bool water = info.IsWater;
            bool surveyed = map.IsSurveyed(tile) || KardashevAscent.Presentation.Planet.GodMode.Active;   // god mode: view only
            string text;
            if (water)
                text = "Sea floor: robots can't reach it yet (copper and zinc ores form at sea-floor vents).";
            else if (!surveyed)
                text = sim.IsSurveyOrdered(tile)
                    ? $"Survey under way: {sim.SurveyProgress(tile) * 100.0:0} % (a robot takes cores and scans the ground).\nRock: yes, everywhere on land."
                    : CoresWaiting(sim, tile)
                    ? "Cores are in: estimate the grades in Research (T) to finish the survey.\nRock: yes, everywhere on land."
                    : "Not surveyed: only rock is known. Survey to find iron, water ice, copper or lithium.";
            else
            {
                text = "";
                bool rough = sim.IsRoughSurvey(tile);
                foreach (Deposit d in map.Known(tile))
                    text += $"{Materials.Name(d.Material)}: grade {GradeText(sim, tile, d, rough)}, {Left(map, tile, d.Material)}" +
                            $"{(sim.IsMiningOrdered(tile, d.Material) ? " · being mined" : "")}\n";
                text += "Deposits run out: what robots mine comes out of the ground. Sea water from a shore never runs out.\n";
                if (rough)
                    text += "± : surveyed from a rough estimate (the mine pays by the real grade).\n";
                if (map.Known(tile).Count <= 2)
                    text += "No water, copper or lithium here.\n";
                if (sim.KnowsCave(tile))
                    text += "A cave: it reaches deep rock (more rare earths), and a tunnel here takes half the work and steel.\n";
                if (KardashevAscent.Simulation.Resources.DepositMap.IsDeepGround(info.Terrain) && !map.DeepScanned)
                    text += "Deep ore (rare earths) can only be seen after a seismic survey (Research).\n";
                text += $"Grade 1 = an ordinary deposit on Earth. This planet: metals ×{map.Chemistry.MetalFactor:0.00} " +
                        $"(star [Fe/H] {map.Chemistry.MetallicityDex:+0.00;-0.00}), iron ×{map.Chemistry.IronFactor:0.00}" +
                        (map.Chemistry.IronMeasured ? " (measured iron fraction)" : "") +
                        (map.Chemistry.LiquidWaterToday ? "" : ". No seas: no copper or lithium ores");
            }
            if (sim.IsBarrier(tile))
                text += "\n" + (sim.IsOpenGround(tile)
                    ? $"Opened: {KardashevAscent.Simulation.Resources.Passages.Name(sim.PassageAt(tile)).ToLowerInvariant()}. Robots can cross, build and mine here."
                    : sim.ClosedGroundReason(tile) + " Until then robots can't cross it, build or mine on it; they can survey it from the edge.");
            text += sim.LogisticsEnabled ? $"\nDepot on this tile: {DepotText(sim, tile)}" : $"\nOn hand: {Stock(sim)}";
            // Short line here; the whole story behind "i" (director 2026-11-15).
            if (groundTip != null)
                groundTip.Text = text.Trim();
            ground.text = water ? "Sea floor · can't reach yet"
                : !surveyed ? (sim.IsSurveyOrdered(tile) ? $"Surveying {sim.SurveyProgress(tile) * 100.0:0} %"
                               : CoresWaiting(sim, tile) ? "Cores waiting" : Marks.Glyph(Mark.Unknown) + " unknown · not surveyed, only rock known")
                : sim.IsRoughSurvey(tile) ? "Surveyed (rough ±)" : "Surveyed";
            RefreshWeather(sim, tile);

            string shape = $"{tile}|{water}|{surveyed}|{sim.IsSurveyOrdered(tile)}|{CoresWaiting(sim, tile)}|{map.DeepScanned}" +
                           $"|{sim.PassageAt(tile)}|{sim.PassageOrdered(tile)}|{(int)(sim.PassageProgress(tile) * 100.0)}|{(int)(sim.Materials[Material.Iron] / 100.0)}";
            foreach (Material m in Materials.Mined)
                shape += (sim.IsMiningOrdered(tile, m) ? "1" : "0") + (int)(map.RemainingShare(tile, m) * 100.0)
                         + $"t{(long)sim.MiningTargetKg(tile, m)}{(sim.IsMiningPausedAtTarget(tile, m) ? "p" : "")}";
            if (shape == groundShape)
                return;
            groundShape = shape;
            groundActions.Clear();
            // Deposits as icons with their grade (1 = an ordinary deposit on Earth).
            groundChips.Clear();
            if (surveyed && !water)
                foreach (Deposit d in map.Known(tile))
                {
                    var chip = new VisualElement();
                    chip.style.flexDirection = FlexDirection.Row;
                    chip.style.alignItems = Align.Center;
                    chip.style.marginRight = 10;
                    chip.style.marginTop = 3;
                    chip.Add(MaterialChips.Icon(d.Material, 18f));
                    bool rough = sim.IsRoughSurvey(tile) && d.Material != Material.Rock;
                    bool empty = map.IsExhausted(tile, d.Material);
                    string share = map.IsEndless(tile, d.Material) ? "" : empty ? " · empty" : $" · {map.RemainingShare(tile, d.Material) * 100.0:0}%";
                    var g = new Label($"×{GradeText(sim, tile, d, rough)}{share}{(sim.IsMiningOrdered(tile, d.Material) ? " · mining" : "")}");
                    g.style.marginLeft = 4;
                    g.AddToClassList(UiType.Secondary);
                    if (empty) g.style.color = UiPalette.Muted;
                    chip.Add(g);
                    chip.tooltip = $"{Materials.Name(d.Material)}: grade {GradeText(sim, tile, d, rough)} (1 = an ordinary deposit on Earth); {Left(map, tile, d.Material)}";
                    groundChips.Add(chip);
                }
            if (water)
                return;
            if (!surveyed && CoresWaiting(sim, tile))
            {
                // The cores are in and the survey waits on the player (director 2026-11-15: say so, with a way there).
                var go = new Button(() =>
                {
                    PuzzleShelf.Focus(PuzzleShelf.SurveyKey(tile));
                    SystemTabs.Open("research");
                }) { text = "! Cores waiting: finish the survey (Research)" };
                go.AddToClassList("primary-button");
                go.style.flexGrow = 1;
                go.style.height = 30;
                go.AddToClassList(UiType.Secondary);
                go.style.marginTop = 4;
                go.tooltip = "A robot brought back rock cores. Work out each material's grade to finish surveying this tile.";
                groundActions.Add(go);
            }
            if (!surveyed && !CoresWaiting(sim, tile))
            {
                bool ordered = sim.IsSurveyOrdered(tile);
                AddGroundButton(ordered ? "Cancel survey" : "Survey (robot)", ordered,
                                () => { if (sim.IsSurveyOrdered(tile)) sim.CancelSurvey(tile); else sim.OrderSurvey(tile); groundShape = null; });
            }
            // A mountain or canyon: open it first (director 2026-11-15).
            if (sim.IsBarrier(tile) && !sim.IsOpenGround(tile))
            {
                KardashevAscent.Simulation.Resources.PassageKind ordered = sim.PassageOrdered(tile);
                if (ordered != KardashevAscent.Simulation.Resources.PassageKind.None)
                {
                    var o = ordered;
                    AddGroundButton($"Cancel {KardashevAscent.Simulation.Resources.Passages.Name(o).ToLowerInvariant()} · {sim.PassageProgress(tile) * 100.0:0} %", true,
                                    () => { sim.CancelPassage(tile); groundShape = null; });
                }
                else
                    foreach (var k in KardashevAscent.Simulation.Resources.Passages.For(info.Terrain))
                    {
                        var kind = k;
                        string why = sim.PassageBlocker(tile, kind);
                        var bill = sim.PassageBill(tile, kind);
                        var b = new Button(() => { sim.OrderPassage(tile, kind); groundShape = null; })
                        { text = $"{KardashevAscent.Simulation.Resources.Passages.Name(kind)} · {sim.PassageHours(tile, kind):0} h" };
                        b.AddToClassList("ground-button");
                        b.tooltip = KardashevAscent.Simulation.Resources.Passages.What(kind) + "\nTakes " + bill.Describe() + (why != null ? "\n" + why : "");
                        b.SetEnabled(why == null);
                        // The button and what it takes on one line.
                        var line = new VisualElement();
                        line.style.flexDirection = FlexDirection.Row;
                        line.style.alignItems = Align.Center;
                        line.style.width = Length.Percent(100);
                        line.Add(b);
                        var cost = new VisualElement();
                        MaterialChips.Fill(cost, bill, sim.Materials);
                        cost.style.marginLeft = 6;
                        line.Add(cost);
                        groundActions.Add(line);
                    }
            }
            foreach (Material m in Materials.Mined)
            {
                if (!map.IsKnown(tile, m) || map.GradeOf(tile, m) <= 0.0 || !sim.IsOpenGround(tile))
                    continue;
                string noStore = sim.IsMiningOrdered(tile, m) ? null : sim.MiningBlocker(tile, m);
                if (noStore != null)
                {
                    // a Why? chain: the game does not let robots mine what the tile cannot store
                    Material blockedMaterial = m;
                    AddGroundButton($"Mine {Materials.Name(m).ToLowerInvariant()}: {noStore} · build it here", false, () =>
                    {
                        for (int slot = 0; slot < sim.SlotCount(tile); slot++) if (sim.PlaceStorage(sim.StoreFor(blockedMaterial), tile, slot)) break;
                        groundShape = null;
                    });
                    continue;
                }
                Material material = m;
                bool on = sim.IsMiningOrdered(tile, m);
                var rate = sim.MiningRateEstimate(tile, m);
                var oreG = sim.OreGradeEstimate(tile, m);
                double left = sim.DepositShareLeft(tile, m);
                string gradeText = oreG.Value < 0.999 ? (oreG.IsExact ? $" · {Marks.Glyph(Mark.Measured)} grade {oreG.Value * 100.0:0.##} %" : $" · {Marks.Glyph(Mark.Estimated)} grade about {oreG.Value * 100.0:0.##} %") : "";
                var crush = sim.ComminutionEstimate(tile, m);
                if (crush.Value > 0.0) gradeText += $" · crushing {crush.Value:0} kWh/t";
                string haulWarn = sim.IsMiningOrdered(tile, m) ? null : sim.MiningWarning(tile, m);
                string leftText = left < 0.999 ? $" · {(rate.IsExact ? "" : "≈ ")}{left * 100.0:0} % left" : "";
                string shortRate = rate.IsExact ? $"{Marks.Glyph(Mark.Measured)} {rate.Value:0.#} kg/h" : $"{Marks.Glyph(Mark.Estimated)} about {rate.Value:0.#} kg/h";
                string detail = (gradeText + leftText).TrimStart(' ', '·');
                if (!rate.IsExact) detail += (detail.Length > 0 ? " · " : "") + $"range {rate.Low:0.#} to {rate.High:0.#} kg/h";
                Button mineButton = AddGroundButton(on ? $"Stop mining {Materials.Name(m).ToLowerInvariant()}" : $"Mine {Materials.Name(m).ToLowerInvariant()} · {shortRate}", on,
                                () => { if (sim.IsMiningOrdered(tile, material)) sim.CancelMining(tile, material); else sim.OrderMining(tile, material); groundShape = null; });
                if (!on && detail.Length > 0) mineButton.tooltip = detail;
                if (on) AddMiningTargetRow(sim, tile, material);
                // the grade, crushing and what is left, and the haul warning, each on its own wrapped line under the button
                if (!on && detail.Length > 0) AddGroundNote(detail, UiPalette.Warning, false, -1);
                if (haulWarn != null) AddGroundWarning(sim, haulWarn, tile);
            }
            // A storage yard can be given a charging bay: robots recharge at the depot and hauls can be staged through it (L2, 2026-11-24).
            if (sim.ChargingBayBlocker(tile) == null)
            {
                int bayTile = tile;
                AddGroundButton("Add charging bay to this depot (iron 60, rock 10, copper 12)", false, () =>
                {
                    for (int slot = 0; slot < sim.SlotCount(bayTile); slot++) if (sim.PlaceChargingBay(bayTile, slot)) break;
                    groundShape = null;
                });
            }
            // A mining or survey order out of a robot's one-charge range is never worked: say so (balance pass 2026-11-20).
            string reach = groundActions.childCount > 0 ? sim.WorkReachProblem(tile) : null;
            if (reach != null)
            {
                var warn = new Label(reach);
                warn.style.whiteSpace = WhiteSpace.Normal;
                warn.style.color = new Color(1f, 0.47f, 0.41f);
                warn.style.marginTop = 4;
                groundActions.Add(warn);
            }
        }

        /// <summary>The stock targets the "Mine until" row steps through, t ([rule]); the preset buttons are the first four.</summary>
        static readonly double[] TargetStepsT = { 1.0, 5.0, 20.0, 100.0, 500.0, 2000.0 };

        /// <summary>
        /// "Mine until [-] 20 t [+]  1 5 20 100": the stock at which this mine order pauses (SetMiningTarget; 0 = no limit). Shown for a running order.
        /// The stock counts the whole colony's, not only this tile's. A paused order says so under the row.
        /// </summary>
        void AddMiningTargetRow(IPlanetSimulation sim, int tile, Material material)
        {
            double target = sim.MiningTargetKg(tile, material);
            void Set(double kg) { sim.SetMiningTarget(tile, material, kg); groundShape = null; }
            double Down() { for (int i = TargetStepsT.Length - 1; i >= 0; i--) if (TargetStepsT[i] * 1000.0 < target - 1e-6) return TargetStepsT[i] * 1000.0; return 0.0; }
            double Up() { foreach (double t in TargetStepsT) if (t * 1000.0 > target + 1e-6) return t * 1000.0; return target; }

            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.flexWrap = Wrap.Wrap;
            row.style.alignItems = Align.Center;
            row.style.width = Length.Percent(100);
            row.style.marginBottom = 2;
            var label = new Label("Mine until");
            label.AddToClassList("caption");
            label.style.marginRight = 6;
            row.Add(label);
            var less = new Button(() => Set(Down())) { text = "−" };
            less.AddToClassList("small-button");
            less.SetEnabled(target > 0.0);
            row.Add(less);
            var value = new Label(target > 0.0 ? FormatKg(target) : "no limit");
            value.AddToClassList("caption");
            value.style.minWidth = 56;
            value.style.unityTextAlign = TextAnchor.MiddleCenter;
            row.Add(value);
            var more = new Button(() => Set(Up())) { text = "+" };
            more.AddToClassList("small-button");
            row.Add(more);
            for (int i = 0; i < 4; i++)
            {
                double kg = TargetStepsT[i] * 1000.0;
                var preset = new Button(() => Set(kg)) { text = $"{TargetStepsT[i]:0} t" };
                preset.AddToClassList("small-button");
                preset.EnableInClassList("on", Math.Abs(target - kg) < 1e-6);
                preset.style.marginLeft = i == 0 ? 8 : 2;
                row.Add(preset);
            }
            groundActions.Add(row);
            if (sim.IsMiningPausedAtTarget(tile, material))
                AddGroundNote($"paused at target ({FormatKg(target)}): the colony holds {FormatKg(sim.TotalKg(material))}", UiPalette.Warning, false, -1);
        }

        Button AddGroundButton(string text, bool on, Action onClick)
        {
            var b = new Button(onClick) { text = text };
            b.AddToClassList("ground-button");
            b.EnableInClassList("on", on);
            groundActions.Add(b);
            return b;
        }

        /// <summary>A full-width wrapped line under a ground button, with an optional Go button that selects <paramref name="go"/>.</summary>
        void AddGroundNote(string text, Color color, bool warning, int go, bool workshop = false, ReachAdvice wire = default)
        {
            var line = new VisualElement();
            line.style.flexDirection = FlexDirection.Row;
            line.style.alignItems = Align.Center;
            line.style.width = Length.Percent(100);
            line.style.marginBottom = 4;
            var label = new Label((warning ? "⚠ " : "") + text);
            label.AddToClassList("caption"); label.AddToClassList("wrap");
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.flexShrink = 1; label.style.flexGrow = 1;
            label.style.color = warning ? color : new Color(0.7f, 0.74f, 0.8f);
            line.Add(label);
            if (go >= 0)
            {
                bool build = ReachAdviceCache.IsNearCharger(wire);
                IPlanetSimulation goSim = runner != null ? runner.Simulation : null;
                var b = build
                    ? new Button(ReachAdviceCache.ChargerAction(goSim, wire)) { text = ReachAdviceCache.ChargerLabel(wire) }
                    : new Button(() => { if (picker != null) picker.Select(go); }) { text = $"Go to tile {go}" };
                b.AddToClassList("small-button");
                line.Add(b);
            }
            if (workshop)
            {
                var w = new Button(ReachAdviceCache.OpenUpgrades) { text = "Upgrade a robot (G)" };
                w.AddToClassList("small-button");
                line.Add(w);
            }
            IPlanetSimulation wireSim = runner != null ? runner.Simulation : null;
            ReachAdviceCache.WirePlan plan = ReachAdviceCache.NeedsWire(wire) ? ReachAdviceCache.PlanWire(wireSim, wire.Tile) : null;
            if (plan != null && plan.Label != null)
            {
                var w = new Button(plan.Action) { text = plan.Label };
                w.AddToClassList("small-button");
                line.Add(w);
            }
            groundActions.Add(line);
        }

        /// <summary>The haul warning of a mine order (ore can't get home), with where one charger would open the way when ReachOpener has an answer.</summary>
        void AddGroundWarning(IPlanetSimulation sim, string warning, int tile)
        {
            int go = -1;
            bool upgrade = false;
            ReachAdvice wire = default;
            try
            {
                var answer = ReachAdviceCache.For(sim, tile);
                wire = answer;
                go = ReachAdviceCache.GoTile(answer);
                upgrade = ReachAdviceCache.NeedsUpgrade(answer);
                string line = ReachAdviceCache.Line(sim, answer);
                if (line != null) warning += " " + line;
            }
            catch (Exception e) { Debug.LogWarning("ReachOpener failed for tile " + tile + ": " + e.Message); }
            AddGroundNote(warning, UiPalette.Warning, true, go, upgrade, wire);
        }

        /// <summary>What this tile's own depot holds and the stock targets set for it (mission operations MO-02).</summary>
        static string DepotText(IPlanetSimulation sim, int tile)
        {
            var parts = new System.Collections.Generic.List<string>();
            foreach (Material m in Materials.All)
            {
                double kg = sim.KgAt(tile, m);
                if (kg >= 0.5) parts.Add($"{Materials.Name(m).ToLowerInvariant()} {kg:0} kg");
            }
            foreach (var t in sim.StockTargets())
                if (t.Tile == tile) parts.Add($"target {t.Kg:0} kg {Materials.Name(t.Material).ToLowerInvariant()}");
            return parts.Count == 0 ? "empty (set targets in Operations, I)" : string.Join(", ", parts);
        }

        static string Stock(IPlanetSimulation sim)
        {
            string s = "";
            foreach (Material m in Materials.All)
                if (sim.Materials[m] > 0.0)
                    s += (s.Length > 0 ? " · " : "") + $"{Materials.Name(m)} {FormatKg(sim.Materials[m])}";
            return s.Length > 0 ? s : "no materials yet";
        }

        static string FormatKg(double kg) => kg >= 1000.0 ? $"{kg / 1000.0:0.##} t" : $"{kg:0} kg";

        void ShowTile(IPlanetSimulation sim, int tile)
        {
            TileInfo info = sim.GetTile(tile);
            double latDeg = info.Latitude * Mathf.Rad2Deg, lonDeg = info.Longitude * Mathf.Rad2Deg;
            title.text = $"Tile #{tile} · {Pretty(info.Terrain)}";
            // Where the tile is stays unknown until the colony measures a latitude (sky view, V): the map then gives it.
            bool knowsLatitude = sim.Notebook != null && sim.Notebook.KnowsLatitude(tile);
            place.text = (knowsLatitude
                             ? $"{Math.Abs(latDeg):0.0}° {(latDeg >= 0 ? "N" : "S")}, {Math.Abs(lonDeg):0.0}° {(lonDeg >= 0 ? "E" : "W")}"
                             : "Latitude ? (not measured yet)") +
                         (!info.IsBuildableLand ? (Terrains.AllowsFloating(info.Terrain) ? (info.Terrain == TerrainType.ShallowOcean ? " · floating, tidal, wave" + (sim.BarrageBlocker(tile) == null ? ", barrage bay" : "") + (sim.IsExperimentKnown(KardashevAscent.Simulation.Planet.ExperimentKind.TideGauge) ? $" · tide {sim.TidalRangeAtM(tile):0.0} m" : "") + (sim.IsExperimentKnown(KardashevAscent.Simulation.Planet.ExperimentKind.WaveBuoy) ? $" · waves {sim.MeanWaveHeightAtM(tile):0.0} m" : "") : " · floating only") : " · water") : $" · {sim.SlotCount(tile)} slots" + (sim.WiredGrid ? (sim.IsPowered(tile) ? (sim.HasLineOn(tile, true) ? $" · line {Format.Power(sim.LineFlowW(tile))} of {Format.Power(sim.LineCapacityW(tile))}" + (sim.IsLineOverloaded(tile) ? " (overloaded)" : "") : " · on grid") : " · off grid") : ""));
            if (placeTip != null)
                placeTip.Text = (knowsLatitude ? "Latitude and longitude of the tile's centre." :
                                    "Where the tile is stays unknown until you measure its latitude. To do it: select a building slot on this site, press V to open the sky view, and solve the noon-sun puzzle there. Then the map gives every tile's.") +
                                (!info.IsBuildableLand
                                    ? (Terrains.AllowsFloating(info.Terrain) ? (info.Terrain == TerrainType.ShallowOcean ? $" Shallow sea: floating solar and tidal turbines can go here. {(sim.IsExperimentKnown(KardashevAscent.Simulation.Planet.ExperimentKind.TideGauge) ? $"Tide here: {sim.TidalRangeAtM(tile):0.0} m range, peak stream {sim.PeakStreamAtMs(tile):0.0} m/s (a turbine needs {KardashevAscent.Simulation.Planet.Tides.CutInMs:0.0} m/s)." : "Tide unknown: run the tide gauge experiment (Research, T).")}" : " Wetland: only floating solar can go here.") : " Deep water: nothing can be built here.")
                                    : $" A site has {sim.SlotCount(tile)} building slots; bigger buildings cover several.");

            PlanetSolarParams planet = runner.SolarParams;
            if (planet.TidallyLocked)
            {
                sunPathCaption.text = "Locked: the star stands still";
                sunPath.SetPaths(null, null, null, info.Latitude);
                return;
            }
            if (!knowsLatitude)
            {
                sunPathCaption.text = "Needs latitude: select a slot, press V (sky view)";
                sunPath.SetPaths(null, null, null, 0.0);
                return;
            }
            // "June" solstice = the northern summer one: δ = +ε. Name them by what they are here.
            bool north = info.Latitude >= 0.0;
            legend1.text = north ? "Winter solstice" : "Summer solstice";
            legend2.text = north ? "Summer solstice" : "Winter solstice";
            sunPathCaption.text = $"Noon {SunPath.NoonElevationDeg(info.Latitude, planet.Obliquity):0}° summer · " +
                                  $"{SunPath.NoonElevationDeg(info.Latitude, -planet.Obliquity):0}° winter";
            double day = planet.DayLengthHours;
            sunPath.SetPaths(SunPath.Day(info.Latitude, -planet.Obliquity, day),
                             SunPath.Day(info.Latitude, planet.Obliquity, day),
                             SunPath.Day(info.Latitude, 0.0, day),
                             info.Latitude);
        }

        /// <summary>Today's weather and a forecast, with the marks: ● measured (the lander, a Research Station, a robot on the tile), ◐ climatology or forecast with its range.</summary>
        /// <summary>What the colony knows about this tile from the store (K3): each record with its mark, source, age and stale flag.</summary>
        static System.Collections.Generic.List<string> KnownHere(IPlanetSimulation sim, int tile)
        {
            var kb = sim.KnowledgeStore;
            var lines = new System.Collections.Generic.List<string>();
            foreach (var key in kb.Keys())
            {
                if (key.Subject.Kind != KardashevAscent.Simulation.Knowledge.SubjectKind.Tile || key.Subject.A != tile) continue;
                var o = kb.Shown(key.Subject, key.Quantity);
                if (!o.HasValue) continue;
                lines.Add(Marks.Glyph(KnowledgeWindow.MarkOf(o.Value)) + " " + KardashevAscent.Simulation.Knowledge.Quantities.Name(key.Quantity) + ": " + KnowledgeWindow.Describe(o.Value, sim.TimeHours));
                if (lines.Count >= 6) break;
            }
            return lines;
        }

        /// <summary>A section of items: the first two lines, then a "more" toggle for the rest.</summary>
        static void FoldedSection(Label head, Label text, Button more, System.Collections.Generic.IReadOnlyList<string> items, bool open, bool show, string empty)
        {
            head.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            text.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (!show) { more.style.display = DisplayStyle.None; return; }
            if (items.Count == 0) { text.text = empty; text.style.maxHeight = StyleKeyword.None; more.style.display = DisplayStyle.None; return; }
            const int Collapsed = 2;   // items shown while folded
            bool folds = items.Count > Collapsed;
            bool showAll = open || !folds;
            text.text = string.Join("\n", showAll ? items : System.Linq.Enumerable.ToList(System.Linq.Enumerable.Take(items, Collapsed)));
            text.style.maxHeight = showAll ? StyleKeyword.None : 40;   // about two lines
            text.style.overflow = showAll ? Overflow.Visible : Overflow.Hidden;
            more.style.display = folds ? DisplayStyle.Flex : DisplayStyle.None;
            more.text = open ? "less" : $"more (+{items.Count - Collapsed})";
        }

        void RefreshWeather(IPlanetSimulation sim, int tile)
        {
            if (weatherNow == null) return;
            bool show = sim.HasWeather && !sim.GetTile(tile).IsWater;
            foreach (VisualElement e in new VisualElement[] { weatherHead, weatherNow, weatherForecast }) e.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (!show)
            {
                FoldedSection(storageHead, storageText, storageMore, System.Array.Empty<string>(), false, false, "");
                FoldedSection(measuredHead, measuredText, measuredMore, System.Array.Empty<string>(), false, false, "");
                return;
            }
            WeatherKnowledge k = sim.WeatherKnownAt(tile);
            string Mk(KardashevAscent.Simulation.Planet.KnowledgeEstimate e) => Marks.Glyph(Marks.Of(e));
            string Rng(KardashevAscent.Simulation.Planet.KnowledgeEstimate e, string f) => e.IsExact ? "" : $" ±{e.HalfRange.ToString(f)}";
            weatherNow.text = $"Now {Mk(k.AirC)} {k.AirC.Value:0.#} °C{Rng(k.AirC, "0.#")} · wind {Mk(k.WindMs)} {k.WindMs.Value:0.#} m/s{Rng(k.WindMs, "0.#")} · sunlight {Mk(k.CloudFactor)} {k.CloudFactor.Value * 100.0:0} % of usual{Rng(k.CloudFactor, "0.00")} · humidity {Mk(k.Humidity)} {k.Humidity.Value:0} %{Rng(k.Humidity, "0")}" +
                              (sim.StormAt(tile) && k.Measured ? "\nSTORM: robots shelter" : "") + (k.Measured ? "" : "\n◐ climatology: measure it with a robot or a Research Station on this tile.") +
                              (sim.WindTurbineCount(tile) > 0 ? "\nWind turbine: " + sim.WindTurbineStatus(tile) + (sim.WindTurbineStatus(tile).Contains("hub wind") ? "" : $" · hub wind {sim.HubWindAt(tile):0.#} m/s · turbine {Format.Power(sim.WindTurbinePowerAtW(tile))}") : "") +
                              "";
            FoldedSection(storageHead, storageText, storageMore, sim.StorageNotes(tile), storageOpen, true, "Nothing stored on this tile.");
            FoldedSection(measuredHead, measuredText, measuredMore, KnownHere(sim, tile), measuredOpen, true, "Nothing measured here yet: send a robot or build a Research Station.");
            var lines = new System.Collections.Generic.List<string>();
            for (int d = 1; d <= PlanetSimulation.MaxForecastDays; d++)
            {
                WeatherKnowledge? f = sim.ForecastAt(tile, d);
                if (!f.HasValue) break;
                lines.Add($"+{d} d {Marks.Glyph(Mark.Estimated)} {f.Value.AirC.Value:0} ±{f.Value.AirC.HalfRange:0.#} °C · wind {f.Value.WindMs.Value:0.#} ±{f.Value.WindMs.HalfRange:0.#}");
            }
            weatherForecast.text = lines.Count == 0 ? (k.Measured ? "" : "Forecast: needs today measured here.") : "Forecast (one standard deviation):\n" + string.Join("\n", lines);
            weatherForecast.style.display = show && weatherForecast.text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>Under the supply warning: the tile where one charger would open this land (ReachAdviceCache keeps the answer for a game hour; never asked unless the warning shows).</summary>
        void RefreshReach(IPlanetSimulation sim, int tile, bool stuck)
        {
            if (reachRow == null) return;
            string text = null;
            reachGoTile = -1;
            reachGoBuild = false;
            bool upgrade = false;
            bool wire = false;
            string wireLabel = null;
            if (stuck)
            {
                try
                {
                    var answer = ReachAdviceCache.For(sim, tile);
                    reachWireAdvice = answer;
                    reachGoBuild = ReachAdviceCache.IsNearCharger(answer);
                    wireLabel = ReachAdviceCache.NeedsWire(answer) ? ReachAdviceCache.PlanWire(sim, answer.Tile).Label : null;
                    wire = wireLabel != null;
                    reachGoTile = ReachAdviceCache.GoTile(answer);
                    upgrade = ReachAdviceCache.NeedsUpgrade(answer);
                    text = answer.Kind == ReachKind.OneCharger ? "Out of reach. " + ReachAdviceCache.Line(sim, answer) : ReachAdviceCache.Line(sim, answer);
                }
                catch (Exception e) { Debug.LogWarning("ReachOpener failed for tile " + tile + ": " + e.Message); }
            }
            reachText.text = text ?? "";
            reachRow.style.display = string.IsNullOrEmpty(text) ? DisplayStyle.None : DisplayStyle.Flex;
            reachGo.text = reachGoTile >= 0 ? (reachGoBuild ? $"Build charger on tile {reachGoTile}" : $"Go to tile {reachGoTile}") : "Go";
            reachGo.style.display = reachGoTile >= 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (reachWorkshop != null) reachWorkshop.style.display = upgrade && !string.IsNullOrEmpty(text) ? DisplayStyle.Flex : DisplayStyle.None;
            if (reachWire != null)
            {
                reachWire.style.display = wire && !string.IsNullOrEmpty(text) ? DisplayStyle.Flex : DisplayStyle.None;
                if (wire) reachWire.text = wireLabel;
            }
        }

        /// <summary>"Waste heat: X kW, &lt;1 mK" (below 1 mK), "+Y mK" (from 1 mK to under 0.1 K) or "+Y K" (from 0.1 K up).</summary>
        static string HeatLine(double watts, double warmingK)
        {
            string warm = warmingK >= 0.1 ? $"+{warmingK:0.##} K" : warmingK >= 0.001 ? $"+{warmingK * 1000.0:0.##} mK" : "<1 mK";
            return $"Waste heat: {watts / 1000.0:0.##} kW, {warm}";
        }

        void Refresh(IPlanetSimulation sim, int tile)
        {
            TileInfo info = sim.GetTile(tile);

            if (supplyText != null)
            {
                // asked of the one selected tile; SupplyNote keeps the answer for a second (the call searches routes)
                string unreachable = SupplyNote.For(sim, tile);   // null before landing and without logistics
                supplyText.text = unreachable != null ? "⚠ " + unreachable : "";
                supplyText.style.display = unreachable != null ? DisplayStyle.Flex : DisplayStyle.None;
                RefreshReach(sim, tile, unreachable != null && tile != sim.BaseTileId);
            }

            if (heatText != null)
            {
                double heatW = sim.TileWasteHeatW(tile);
                heatText.text = heatW > 0.0 ? HeatLine(heatW, sim.TileWarmingK(tile)) : "";
                heatText.style.display = heatW > 0.0 ? DisplayStyle.Flex : DisplayStyle.None;
            }

            double kwh = lightMap != null ? lightMap.ValueAt(tile) : double.NaN;
            sunlight.text = double.IsNaN(kwh) ? "–" : $"{kwh:N0}";

            if (placer != null && placer.Tile == tile && placer.TryGetBest(out PanelAngles best))
            {
                bestLabel.text = $"{best.Tilt * Mathf.Rad2Deg:0}° · {best.Azimuth * Mathf.Rad2Deg:0}°";
                bestCaption.text = "tilt · facing";
            }
            else if (!info.IsWater && placer != null && placer.Tile == tile && !placer.BestAngleUnlocked)
            {
                bestLabel.text = "?";
                bestCaption.text = "measure latitude first: select a slot, press V (sky view)";
            }
            else
            {
                bestLabel.text = info.IsWater ? "–" : "…";
                bestCaption.text = !info.IsBuildableLand ? (Terrains.AllowsFloating(info.Terrain) ? "floating solar only" : "no panels on deep water") : "searching";
            }

            // Where the star is now, in this tile's sky.
            Double3 sun = PlanetFrame.ToLocal(sim.StarDirection, info.Latitude, info.Longitude);
            sunPath.SetNow(SunPosition.AzimuthDegrees(sun), 90.0 - SunPosition.ZenithDegrees(sun));

            // The panel being planned or selected: where it faces, and its months.
            if (placer != null && placer.Tile == tile && placer.TryGetAngles(out double tilt, out double azimuth))
            {
                sunPath.SetPanel(azimuth * Mathf.Rad2Deg, 90.0 - tilt * Mathf.Rad2Deg);
                if (tilt != shownTilt || azimuth != shownAzimuth)
                {
                    shownTilt = tilt;
                    shownAzimuth = azimuth;
                    months = sim.MonthlyEnergyWh(tile, tilt, azimuth);
                    monthlyCaption.text = $"One panel at tilt {tilt * Mathf.Rad2Deg:0}°, facing {azimuth * Mathf.Rad2Deg:0}°";
                    ShowMonths();
                }
            }
        }

        void ShowMonths()
        {
            double max = 0.0;
            if (months != null)
                foreach (double m in months)
                    max = Math.Max(max, m);
            for (int i = 0; i < monthly.childCount; i++)
            {
                double share = months != null && max > 0.0 ? months[i] / max : 0.0;
                monthly[i].style.height = Length.Percent((float)(share * 100.0));
            }
            if (months == null)
                monthlyCaption.text = "No panels here";
            // Months split this planet's own year; say how long that is when it isn't Earth's.
            double yearDays = runner != null ? runner.SolarParams.YearLengthHours / 24.0 : 365.256;
            string year = Math.Abs(yearDays - 365.256) < 1.0 ? "year" : $"planet year ({yearDays:0.#} days)";
            monthlyHover.text = months != null ? $"Best month {Format.Energy(max)} · {year} {Format.Energy(Sum(months))}" : " ";
        }

        void ShowMonth(int month)
        {
            if (months == null)
                return;
            monthlyHover.text = $"Month {month + 1}: {Format.Energy(months[month])}";
        }

        static double Sum(double[] values)
        {
            double sum = 0.0;
            foreach (double v in values)
                sum += v;
            return sum;
        }

        static string Pretty(TerrainType terrain) => Terrains.Name(terrain);
    }

    /// <summary>
    /// The sky seen from above (director 2026-11-15: the flat chart looked broken where the sun passes overhead): the
    /// centre is straight up, the rim is the horizon, rings every 30°, north at the top and east to the right. Three
    /// day-tracks, the star now (filled dot) and where the panel faces (open diamond). Any path draws as one smooth
    /// curve, tropics and midnight sun included.
    /// </summary>
    public sealed class SunPathChart : VisualElement
    {
        static readonly Color[] SeriesColors =
        {
            new Color32(57, 135, 229, 255),    // winter / first
            new Color32(217, 89, 38, 255),     // summer / second
            new Color32(25, 158, 112, 255),    // equinox
        };
        static readonly Color GridColor = new Color(1f, 1f, 1f, 0.10f);
        static readonly Color HorizonColor = new Color(1f, 1f, 1f, 0.28f);
        static readonly Color NowColor = new Color32(255, 214, 120, 255);
        static readonly Color PanelColor = new Color32(230, 236, 255, 255);
        const float Margin = 16f;

        SunPathPoint[][] paths = new SunPathPoint[3][];
        double nowAz = double.NaN, nowEl = double.NaN, panelAz = double.NaN, panelEl = double.NaN;
        readonly Label[] compass = new Label[4];
        readonly Label[] rings = new Label[3];

        public SunPathChart()
        {
            generateVisualContent += Draw;
            pickingMode = PickingMode.Ignore;
            string[] names = { "N", "E", "S", "W" };
            for (int i = 0; i < 4; i++)
            {
                compass[i] = new Label(names[i]);
                compass[i].AddToClassList("axis-label");
                Add(compass[i]);
            }
            int[] els = { 0, 30, 60 };
            for (int i = 0; i < 3; i++)
            {
                rings[i] = new Label($"{els[i]}°");
                rings[i].AddToClassList("axis-label");
                rings[i].userData = els[i];
                Add(rings[i]);
            }
            RegisterCallback<GeometryChangedEvent>(_ => PlaceLabels());
        }

        public void SetPaths(SunPathPoint[] first, SunPathPoint[] second, SunPathPoint[] third, double latitude)
        {
            paths = new[] { first, second, third };
            MarkDirtyRepaint();
        }

        public void SetNow(double azimuthDeg, double elevationDeg)
        {
            nowAz = azimuthDeg;
            nowEl = elevationDeg;
            MarkDirtyRepaint();
        }

        public void SetPanel(double azimuthDeg, double elevationDeg)
        {
            panelAz = azimuthDeg;
            panelEl = elevationDeg;
            MarkDirtyRepaint();
        }

        static Vector2 Centre(Rect r) => r.center;
        static float Radius(Rect r) => Mathf.Max(10f, Mathf.Min(r.width, r.height) / 2f - Margin);

        /// <summary>A sky direction on the chart: the lower the elevation, the farther from the centre.</summary>
        static Vector2 At(double azimuthDeg, double elevationDeg, Rect r)
        {
            float d = (float)((90.0 - Math.Max(0.0, Math.Min(90.0, elevationDeg))) / 90.0) * Radius(r);
            double a = azimuthDeg * Math.PI / 180.0;
            return Centre(r) + new Vector2((float)Math.Sin(a) * d, -(float)Math.Cos(a) * d);
        }

        void PlaceLabels()
        {
            Rect r = contentRect;
            if (r.width <= 0f)
                return;
            float rad = Radius(r);
            Vector2 c = Centre(r);
            Vector2[] at = { new Vector2(-4f, -rad - 14f), new Vector2(rad + 4f, -7f), new Vector2(-4f, rad + 1f), new Vector2(-rad - 13f, -7f) };
            for (int i = 0; i < 4; i++)
            {
                compass[i].style.left = c.x + at[i].x;
                compass[i].style.top = c.y + at[i].y;
            }
            foreach (Label l in rings)
            {
                Vector2 p = At(135.0, (int)l.userData, r);   // along the south-east diagonal
                l.style.left = p.x + 2f;
                l.style.top = p.y - 2f;
            }
        }

        void Draw(MeshGenerationContext ctx)
        {
            Rect r = contentRect;
            Painter2D p = ctx.painter2D;
            Vector2 c = Centre(r);
            float rad = Radius(r);

            // Rings at 0° (the horizon), 30° and 60°, and the compass cross.
            p.lineWidth = 1f;
            for (int el = 0; el < 90; el += 30)
            {
                p.strokeColor = el == 0 ? HorizonColor : GridColor;
                p.BeginPath();
                p.Arc(c, rad * (90f - el) / 90f, 0f, 360f);
                p.Stroke();
            }
            p.strokeColor = GridColor;
            Line(p, c + new Vector2(0f, -rad), c + new Vector2(0f, rad));
            Line(p, c + new Vector2(-rad, 0f), c + new Vector2(rad, 0f));

            // Day tracks, only above the horizon.
            for (int s = 0; s < paths.Length; s++)
            {
                SunPathPoint[] path = paths[s];
                if (path == null)
                    continue;
                p.strokeColor = SeriesColors[s];
                p.lineWidth = 2f;
                p.lineJoin = LineJoin.Round;
                bool drawing = false;
                foreach (SunPathPoint pt in path)
                {
                    bool up = pt.ElevationDeg > 0.0;
                    Vector2 at = At(pt.AzimuthDeg, pt.ElevationDeg, r);
                    if (up && !drawing)
                    {
                        p.BeginPath();
                        p.MoveTo(at);
                        drawing = true;
                    }
                    else if (up)
                        p.LineTo(at);
                    else if (drawing)
                    {
                        p.LineTo(at);   // down to the horizon ring
                        p.Stroke();
                        drawing = false;
                    }
                }
                if (drawing)
                    p.Stroke();
            }

            // Where the panel faces: an open diamond.
            if (!double.IsNaN(panelAz))
            {
                Vector2 d = At(panelAz, panelEl, r);
                p.strokeColor = PanelColor;
                p.lineWidth = 2f;
                p.BeginPath();
                p.MoveTo(d + new Vector2(0f, -6f));
                p.LineTo(d + new Vector2(6f, 0f));
                p.LineTo(d + new Vector2(0f, 6f));
                p.LineTo(d + new Vector2(-6f, 0f));
                p.ClosePath();
                p.Stroke();
            }

            // The star now, when it is up: a filled dot with a dark ring so it reads over the lines.
            if (!double.IsNaN(nowAz) && nowEl > 0.0)
            {
                Vector2 n = At(nowAz, nowEl, r);
                p.fillColor = new Color(0.04f, 0.06f, 0.1f, 1f);
                p.BeginPath();
                p.Arc(n, 6f, 0f, 360f);
                p.Fill();
                p.fillColor = NowColor;
                p.BeginPath();
                p.Arc(n, 4f, 0f, 360f);
                p.Fill();
            }
        }

        static void Line(Painter2D p, Vector2 a, Vector2 b)
        {
            p.BeginPath();
            p.MoveTo(a);
            p.LineTo(b);
            p.Stroke();
        }
    }
}
