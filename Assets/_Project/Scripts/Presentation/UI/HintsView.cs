using KardashevAscent.Presentation.Game;
using KardashevAscent.Presentation.Planet;
using KardashevAscent.Simulation.Civilization;
using KardashevAscent.Simulation.Game;
using UnityEngine;
using UnityEngine.UIElements;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// First steps for a new player: one hint at a time, each done by doing it (open a site, build, speed up time,
    /// open the colony overview, reach milestone 1). Waits while the planet chooser is open; Skip hides it.
    /// UI Toolkit: UI/Hints/Hints.uxml + .uss.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class HintsView : MonoBehaviour
    {
        [SerializeField] SimulationRunner runner;
        [SerializeField] TilePicker picker;
        [SerializeField] PanelPlacer placer;
        [SerializeField] ColonyView colony;
        [SerializeField] PlanetChooserView chooser;

        VisualElement panelRoot, advisorBox, firstSteps;
        Label stepLabel, textLabel, advisorText;
        Button advisorButton, advisorButton2;
        System.Action advisorAction2;
        // What the last advice button opened, so the next one can close it. Only things the advice itself opened are tracked, and only while they
        // are still as it left them (see PruneAdviceOpened): a window or selection the player opened or changed is never closed.
        readonly System.Collections.Generic.HashSet<string> adviceTabs = new System.Collections.Generic.HashSet<string>();
        string pressedLabel;   // the button label whose press opened what the advice has up
        bool adviceSky, touchedSky, touchedSlot;
        readonly System.Collections.Generic.List<int> adviceSlots = new System.Collections.Generic.List<int>();   // one slot, or the batch of panel slots a press selected
        int step;
        bool skipped, colonyOpened;
        float nextCheck;

        // NEXT STEP card: asked once per game hour, or when the selection changes (never every frame).
        const double AdvisorEveryHours = 1.0, StallDays = 2.0;
        double stepSinceHours, nextAdviceHours = double.NegativeInfinity;
        int lastStep = -1, adviceTile = int.MinValue;
        NextStepAdvisor.Advice advice;
        System.Action advisorAction;
        string advisorNote;   // what the last button press said (a refused wire), shown once under the card's line

        const int Steps = 6;

        /// <summary>The hint being shown (0–5), or 6 when they are all done.</summary>
        public int Step => step;

        void OnEnable()
        {
            VisualElement root = GetComponent<UIDocument>().rootVisualElement;
            if (root == null)
                return;
            root.pickingMode = PickingMode.Ignore;
            ScreenInput.Register(root.panel);
            panelRoot = root.Q("hints");
            advisorBox = root.Q("advisor");
            firstSteps = root.Q("first-steps");
            advisorText = root.Q<Label>("advisor-text");
            advisorButton = root.Q<Button>("advisor-button");
            advisorButton2 = root.Q<Button>("advisor-button2");
            if (advisorButton != null)
                advisorButton.clicked += () =>
                {
                    if (advice != null) advice.Result = null;
                    pressedLabel = advice?.ButtonLabel;
                    RunAdviceAction(advisorAction);
                    advisorNote = advice?.Result;
                    nextAdviceHours = double.NegativeInfinity;   // look again at once
                };
            if (advisorButton2 != null)
                advisorButton2.clicked += () =>
                {
                    advisorAction2?.Invoke();   // a side button such as "Not now": it opens nothing
                    nextAdviceHours = double.NegativeInfinity;
                };
            stepLabel = root.Q<Label>("step");
            textLabel = root.Q<Label>("text");
            Button skip = root.Q<Button>("skip");
            if (skip != null)
                skip.clicked += () => skipped = true;
        }

        void OnDisable()
        {
            UIDocument document = GetComponent<UIDocument>();
            if (document != null && document.rootVisualElement != null)
                ScreenInput.Unregister(document.rootVisualElement.panel);
        }

        void Update()
        {
            if (panelRoot == null)
                return;
            IPlanetSimulation sim = runner != null ? runner.Simulation : null;
            if ((colony != null && colony.Visible) || OverviewTabOpen())
                colonyOpened = true;   // the overview by key C, by its tab, or by any other route
            if (Time.unscaledTime >= nextCheck)
            {
                nextCheck = Time.unscaledTime + 0.25f;
                while (sim != null && step < Steps && Done(step, sim))
                    step++;
            }

            bool play = sim != null && (chooser == null || !chooser.Visible) && GameFlow.IsPlaying && !GameFlow.InSetup;
            bool hintOn = play && !skipped && step < Steps;
            bool adviceOn = play && UpdateAdvice(sim, hintOn);
            bool windowUp = SystemTabs.AnyOpen;   // only the first-steps hint gives way to a system window; the NEXT STEP card stays
            hintOn &= !windowUp;
            panelRoot.EnableInClassList("hidden", !(hintOn || adviceOn));
            if (firstSteps != null)
                firstSteps.EnableInClassList("hidden", !hintOn);
            if (advisorBox != null)
                advisorBox.EnableInClassList("hidden", !adviceOn);
            if (!hintOn)
                return;
            stepLabel.text = $"FIRST STEPS {step + 1} / {Steps}";
            textLabel.text = Text(step, sim);
        }

        /// <summary>The overview tab is open (a tab click goes through SystemTabs, not through the C key).</summary>
        static bool OverviewTabOpen()
        {
            foreach (SystemTabs.Tab t in SystemTabs.All)
                if (t.Id == "overview")
                    return t.IsOpen != null && t.IsOpen();
            return false;
        }

        /// <summary>
        /// Show the NEXT STEP card when the first steps are finished or skipped, or the current step has not moved for two game days.
        /// Re-asked once per game hour or when the selected tile changes. Returns whether the card is shown.
        /// </summary>
        bool UpdateAdvice(IPlanetSimulation sim, bool hintOn)
        {
            double hours = sim.TimeHours, dayHours = sim.DayLengthHours > 0.0 ? sim.DayLengthHours : 24.0;
            if (step != lastStep || hours < stepSinceHours)
            {
                lastStep = step;
                stepSinceHours = hours;
            }
            bool stalled = hintOn && hours - stepSinceHours >= StallDays * dayHours;
            if (hintOn && !stalled)
                return false;
            int selected = picker != null ? picker.SelectedTile : -1;
            if (hours >= nextAdviceHours + AdvisorEveryHours || hours < nextAdviceHours || selected != adviceTile)
            {
                nextAdviceHours = hours;
                adviceTile = selected;
                advice = NextStepAdvisor.Evaluate(sim, selected, picker != null ? picker.Select : (System.Action<int>)null,
                                                   placer != null ? () => BuildYards() : (System.Action)null,
                                                   placer != null ? () => placer.Mode = BuildMode.SolarPanel : (System.Action)null,
                                                   MeasureLatitude,
                                                   placer != null ? BuildPanels : (System.Action)null,
                                                   placer != null ? () => placer.Mode = BuildMode.Workshop : (System.Action)null,
                                                   placer != null ? BuildRefinery : (System.Action<BuildingType>)null);
                if (pressedLabel != null && (advice == null || advice.ButtonLabel != pressedLabel))
                {
                    CloseAdviceOpened();   // the line moved on to a different rule: take down what the old one opened
                    pressedLabel = null;
                }
                if (advice != null)
                {
                    advisorText.text = advice.Text + (advisorNote != null ? "\n" + advisorNote : "");
                    advisorNote = null;
                    advisorText.tooltip = advice.Tooltip ?? "";
                    advisorAction = advice.ButtonAction;
                    advisorButton.text = advice.ButtonLabel ?? "";
                    advisorButton.style.display = advice.ButtonAction != null ? DisplayStyle.Flex : DisplayStyle.None;
                    advisorAction2 = advice.SecondaryAction;
                    bool second = advice.SecondaryAction != null && !string.IsNullOrEmpty(advice.SecondaryLabel);
                    if (advisorButton2 != null)
                    {
                        advisorButton2.text = advice.SecondaryLabel ?? "";
                        advisorButton2.style.display = second ? DisplayStyle.Flex : DisplayStyle.None;
                    }
                }
            }
            return advice != null;
        }

        static bool TabOpen(SystemTabs.Tab t) => t.IsOpen != null && t.IsOpen();

        static SystemTabs.Tab FindTab(string id)
        {
            foreach (SystemTabs.Tab t in SystemTabs.All)
                if (t.Id == id)
                    return t;
            return null;
        }

        /// <summary>Forget what the advice opened once it is no longer so (the player closed the window, left the sky view or picked another slot).</summary>
        void PruneAdviceOpened(SiteView site, SkyView sky)
        {
            adviceTabs.RemoveWhere(id => { SystemTabs.Tab t = FindTab(id); return t == null || !TabOpen(t); });
            if (adviceSky && (sky == null || !sky.Active))
                adviceSky = false;
            if (adviceSlots.Count > 0 && !AdviceSlotsUp(site))
                adviceSlots.Clear();
        }

        /// <summary>The selection is still exactly the slots the advice picked.</summary>
        bool AdviceSlotsUp(SiteView site) => adviceSlots.Count > 0 && site != null && site.Site != null && SameSlots(site, adviceSlots);

        static bool SameSlots(SiteView site, System.Collections.Generic.List<int> slots)
        {
            if (site.Selection.Count != slots.Count) return false;
            foreach (int s in site.Selection)
                if (!slots.Contains(s)) return false;
            return true;
        }

        static System.Collections.Generic.List<int> SlotsOf(SiteView site) =>
            site != null && site.Site != null ? new System.Collections.Generic.List<int>(site.Selection) : new System.Collections.Generic.List<int>();

        /// <summary>Close what the advice opened (and is still as it left it): its windows, the sky view and the slot it picked.</summary>
        void CloseAdviceOpened()
        {
            SiteView site = FindFirstObjectByType<SiteView>();
            SkyView sky = FindFirstObjectByType<SkyView>();
            PruneAdviceOpened(site, sky);
            foreach (string id in adviceTabs)
            {
                SystemTabs.Tab t = FindTab(id);
                if (t != null && TabOpen(t)) t.SetOpen(false);
            }
            adviceTabs.Clear();
            if (adviceSky && sky != null && sky.Active) sky.Close();
            if (AdviceSlotsUp(site)) site.SetSelected(-1);
            adviceSky = false;
            adviceSlots.Clear();
        }

        /// <summary>
        /// Runs a NEXT STEP button so that only one advice view is up: the windows and views the previous button opened are closed when this one opens
        /// a different kind. A window the action targets that is already open stays (the action focuses it: scroll, tab); one the player opened
        /// is never closed except by the tab system's own switch to the new window.
        /// </summary>
        void RunAdviceAction(System.Action action)
        {
            if (action == null)
                return;
            SiteView site = FindFirstObjectByType<SiteView>();
            SkyView sky = FindFirstObjectByType<SkyView>();
            PruneAdviceOpened(site, sky);
            var tabsBefore = new System.Collections.Generic.HashSet<string>();
            foreach (SystemTabs.Tab t in SystemTabs.All)
                if (TabOpen(t))
                    tabsBefore.Add(t.Id);
            bool skyBefore = sky != null && sky.Active;
            var slotsBefore = SlotsOf(site);
            touchedSky = touchedSlot = false;
            action();

            var tabsNow = new System.Collections.Generic.List<string>();   // windows this action opened or focused
            foreach (SystemTabs.Tab t in SystemTabs.All)
                if (TabOpen(t) && (!tabsBefore.Contains(t.Id) || adviceTabs.Contains(t.Id)))
                    tabsNow.Add(t.Id);
            bool openedTab = false;
            foreach (SystemTabs.Tab t in SystemTabs.All)
                if (TabOpen(t) && !tabsBefore.Contains(t.Id))
                    openedTab = true;
            bool skyNow = sky != null && sky.Active;
            var slotsAfter = SlotsOf(site);
            bool viewTarget = touchedSky || touchedSlot;

            // A new view (sky, slot panel) closes the advice window; a new window closes the advice sky and the slot the advice picked.
            if (viewTarget && !openedTab)
                foreach (string id in new System.Collections.Generic.List<string>(adviceTabs))
                {
                    SystemTabs.Tab t = FindTab(id);
                    if (t != null && TabOpen(t))
                        t.SetOpen(false);
                    adviceTabs.Remove(id);
                }
            if (touchedSlot && !touchedSky && adviceSky && sky != null && sky.Active)
            {
                sky.Close();   // a plain slot pick (Solar panel) replaces the sky view the advice opened before
                adviceSky = false;
            }
            if (openedTab && !viewTarget)
            {
                if (adviceSky && sky != null && sky.Active)
                    sky.Close();
                if (AdviceSlotsUp(site))
                    site.SetSelected(-1);
                adviceSky = false;
                adviceSlots.Clear();
            }

            // Remember what is up from this press and was opened by it (or by the advice before it and still up).
            adviceTabs.RemoveWhere(id => !tabsNow.Contains(id));
            foreach (string id in tabsNow)
                if (!tabsBefore.Contains(id) || adviceTabs.Contains(id))
                    adviceTabs.Add(id);
            if (viewTarget && !openedTab)
            {
                if (skyNow && (!skyBefore || adviceSky)) adviceSky = true;
                if (slotsAfter.Count > 0 && (!SameSlots(site, slotsBefore) || SameSlots(site, adviceSlots)))
                {
                    adviceSlots.Clear();
                    adviceSlots.AddRange(slotsAfter);
                }
            }
        }

        /// <summary>
        /// The NEXT STEP card's Solar panel button: select the base tile, switch the build bar to Solar panel and select the first free slot there
        /// that takes a panel (the same mode switch the setup tutorial uses), so the next click or key places it.
        /// </summary>
        void BuildPanels() => BuildAt(BuildMode.SolarPanel, BuildingType.SolarPanel);

        /// <summary>The Storage button: the same for a battery yard (it takes two slots; CanPlace is what Place() asks for the whole footprint).</summary>
        void BuildYards() => BuildAt(BuildMode.Battery, BuildingType.Battery);

        /// <summary>The stand-in button: the same for a refinery module (it must touch a Robot Workshop, which RefineryBlocker checks).</summary>
        void BuildRefinery(BuildingType type) => BuildAt(type == BuildingType.AluminaPlant ? BuildMode.AluminaPlant : BuildMode.Electrolyser, type);

        void BuildAt(BuildMode mode, BuildingType type)
        {
            IPlanetSimulation sim = runner != null ? runner.Simulation : null;
            if (sim == null || picker == null || placer == null || sim.BaseTileId < 0)
                return;
            int home = sim.BaseTileId;
            if (NextStepAdvisor.FreeSpot(sim, type, out int spot, out _)) home = spot;
            picker.Select(home);
            placer.Mode = mode;
            SiteView site = FindFirstObjectByType<SiteView>();
            if (site == null || site.Site == null)
                return;
            var slots = NextStepAdvisor.BuildSlots(sim, type, home);
            if (slots.Count == 0) return;
            touchedSlot = true;
            site.SetSelection(slots);   // one slot, or several panels at once after milestone 2
        }

        /// <summary>
        /// What V does on a selected base slot: select the base tile (its site opens), select a slot (the one already selected, else the first),
        /// and open the sky view over it, where the noon sun is measured. The NEXT STEP card's "Measure latitude (V)" button runs this.
        /// </summary>
        void MeasureLatitude()
        {
            IPlanetSimulation sim = runner != null ? runner.Simulation : null;
            if (sim == null || picker == null || sim.BaseTileId < 0)
                return;
            picker.Select(sim.BaseTileId);
            SiteView site = FindFirstObjectByType<SiteView>();
            SkyView sky = FindFirstObjectByType<SkyView>();
            if (site == null || site.Site == null || sky == null)
                return;
            int slot = site.SelectedSlot >= 0 ? site.SelectedSlot : 0;
            touchedSky = touchedSlot = true;
            site.SetSelected(slot);
            sky.Open(slot);
        }

        bool Done(int i, IPlanetSimulation sim)
        {
            switch (i)
            {
                case 0: return picker != null && picker.SelectedTile >= 0;
                case 1: return AnyPanel(sim);
                case 2: return runner.Clock != null && runner.Clock.Speed >= ClockSpeed.DayPerSecond;
                case 3: return colonyOpened;
                case 4: return ChargerCount(sim) >= 2 || sim.MilestonesReached >= 1;
                case 5: return sim.MilestonesReached >= 1;
                default: return true;
            }
        }

        static int ChargerCount(IPlanetSimulation sim)
        {
            int n = 0;
            foreach (BuildingRecord r in sim.CaptureState().Buildings)
                if (r.Type == BuildingType.ChargingStation)
                    n++;
            return n;
        }

        static bool AnyPanel(IPlanetSimulation sim)
        {
            foreach (BuildingRecord r in sim.CaptureState().Buildings)
                if (r.Type == BuildingType.SolarPanel || r.Type == BuildingType.FloatingSolar)
                    return true;
            return false;
        }

        string Text(int i, IPlanetSimulation sim)
        {
            switch (i)
            {
                case 0:
                    return "Click a land tile near your base to open its building site. M shows where sunlight is best. " +
                           "R flies back to the colony.";
                case 1:
                    string key = placer != null ? placer.PlaceKey.ToString() : "P";
                    return $"Click a slot, then press {key} to build a solar panel. V opens the sky over it: measure the noon sun to find " +
                           "your latitude, which unlocks the best angle (B). Tab switches to battery yards for the night.";
                case 2:
                    return "Press 4 to run a day per second. Watch POWER at night: the battery has to carry the colony until sunrise.";
                case 3:
                    return $"Press {(colony != null ? colony.ToggleKey.ToString() : "C")} for the colony overview: a week of power, your K and the next milestone.";
                case 4:
                    return "Robots work only as far from a charger as one charge lasts: about three tiles. Ore beyond that needs a Charging station built nearer (Stations tab). The colony is wired: stations only go where wires reach, so draw wires tile to tile out from the lander tile first (X, the wire tool).";
                case 5:
                    double next = Kardashev.PowerForMilestone(1, sim.TypeITargetW);
                    return $"Reach milestone 1: {Format.Power(next)} used through a whole day. Buildings take materials: survey and mine iron, copper and lithium for more.";
                default:
                    return "";
            }
        }
    }
}
