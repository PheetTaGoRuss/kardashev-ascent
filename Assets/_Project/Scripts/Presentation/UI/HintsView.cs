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
        Button advisorButton;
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
            if (advisorButton != null)
                advisorButton.clicked += () =>
                {
                    if (advice != null) advice.Result = null;
                    advisorAction?.Invoke();
                    advisorNote = advice?.Result;
                    nextAdviceHours = double.NegativeInfinity;   // look again at once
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
                                                   placer != null ? () => placer.Mode = BuildMode.Battery : (System.Action)null,
                                                   placer != null ? () => placer.Mode = BuildMode.SolarPanel : (System.Action)null,
                                                   MeasureLatitude,
                                                   placer != null ? BuildPanels : (System.Action)null,
                                                   placer != null ? () => placer.Mode = BuildMode.Workshop : (System.Action)null);
                if (advice != null)
                {
                    advisorText.text = advice.Text + (advisorNote != null ? "\n" + advisorNote : "");
                    advisorNote = null;
                    advisorAction = advice.ButtonAction;
                    advisorButton.text = advice.ButtonLabel ?? "";
                    advisorButton.style.display = advice.ButtonAction != null ? DisplayStyle.Flex : DisplayStyle.None;
                }
            }
            return advice != null;
        }

        /// <summary>
        /// The NEXT STEP card's Solar panel button: select the base tile, switch the build bar to Solar panel and select the first free slot there
        /// that takes a panel (the same mode switch the setup tutorial uses), so the next click or key places it.
        /// </summary>
        void BuildPanels()
        {
            IPlanetSimulation sim = runner != null ? runner.Simulation : null;
            if (sim == null || picker == null || placer == null || sim.BaseTileId < 0)
                return;
            int home = sim.BaseTileId;
            picker.Select(home);
            placer.Mode = BuildMode.SolarPanel;
            SiteView site = FindFirstObjectByType<SiteView>();
            if (site == null || site.Site == null)
                return;
            for (int s = 0; s < sim.SlotCount(home); s++)
                if (sim.GetBuilding(home, s) == BuildingType.None && sim.CanPlace(BuildingType.SolarPanel, home, s))
                {
                    site.SetSelected(s);
                    return;
                }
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
