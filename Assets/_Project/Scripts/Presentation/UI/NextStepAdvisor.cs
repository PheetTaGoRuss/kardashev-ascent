using System;
using KardashevAscent.Simulation.Civilization;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// The "NEXT STEP" card of the hint box: the first rule that applies to the colony right now, as one line and at most one button
    /// that runs an action the game already has (the tile panel's Survey and Mine buttons, the Guide, selecting the base tile). It sends
    /// no new commands. Presentation only; it reads the public simulation API. The hint box asks it at most once per game hour or when
    /// the selection changes (see <see cref="HintsView"/>), never every frame.
    /// Rules, in order: (S0) a brownout now (storage or panels), (S1) buildings not wired, (S2) orders that can't start, (S3) a building site no load can reach, (S4) a day of mostly wasted solar before the milestone is met; then (a) robots idle and the home ground not surveyed, (b) robots idle and an ore there to mine, (c) a solar panel
    /// can't be afforded, (d) panels stand but the latitude is not measured, (e) build more panels toward the next milestone.
    /// </summary>
    public static class NextStepAdvisor
    {
        /// <summary>One answer: the line, and an optional button (label and what it does).</summary>
        public sealed class Advice
        {
            public string Text;
            public string ButtonLabel;
            public Action ButtonAction;
            /// <summary>Set by a button action to say what happened (a refused wire); the hint box shows it once under the line.</summary>
            public string Result;
        }

        /// <summary>The advice for this colony, or null when there is nothing to say (all ten milestones reached, no simulation).</summary>
        /// <param name="select">Selects a tile in the world (null when there is no picker).</param>
        /// <param name="showStorage">Switches the build bar to the Storage category (null when there is no placer).</param>
        /// <param name="showSolar">Switches the build bar to the Solar category (null when there is no placer).</param>
        public static Advice Evaluate(IPlanetSimulation sim, int selectedTile, Action<int> select, Action showStorage = null, Action showSolar = null)
        {
            if (sim == null)
                return null;
            Advice dark = BrownoutAdvice(sim, showStorage, showSolar);
            if (dark != null)
                return dark;
            int home = sim.BaseTileId;
            DepositMap map = sim.Deposits;
            Advice stall = StallAdvice(sim, select, showStorage);
            if (stall != null)
                return stall;
            bool idle = RobotsIdle(sim);

            if (idle && map != null && home >= 0 && !map.IsSurveyed(home))
            {
                bool cores = false;
                foreach (SurveyPuzzle p in sim.SurveyPuzzles)
                    if (p.Tile == home) { cores = true; break; }
                if (cores)
                    return new Advice
                    {
                        Text = "A robot brought back rock cores. Open Research and finish the survey to learn what is in the ground.",
                        ButtonLabel = "Research",
                        ButtonAction = () => { PuzzleShelf.Focus(PuzzleShelf.SurveyKey(home)); SystemTabs.Open("research"); }
                    };
                if (!sim.IsSurveyOrdered(home))
                    return new Advice
                    {
                        Text = "Your robots are idle. Survey your tile to find what's in the ground.",
                        ButtonLabel = "Survey",
                        ButtonAction = () => { if (!sim.IsSurveyOrdered(home)) sim.OrderSurvey(home); }
                    };
            }

            MaterialBill panel = sim.BillToBuild(BuildingType.SolarPanel);
            MaterialBill missing = panel != null ? panel.Minus(sim.Materials) : null;

            if (idle && map != null && home >= 0 && map.IsSurveyed(home))
            {
                Material? ore = MineableOre(sim, home, missing);
                if (ore.HasValue)
                {
                    Material m = ore.Value;
                    return new Advice
                    {
                        Text = $"Robots are idle. Order Mine {Materials.Name(m).ToLowerInvariant()} to get materials.",
                        ButtonLabel = $"Mine {Materials.Name(m).ToLowerInvariant()}",
                        ButtonAction = () => { if (!sim.IsMiningOrdered(home, m)) sim.OrderMining(home, m); }
                    };
                }
            }

            if (missing != null && !missing.IsEmpty)
            {
                var items = missing.Items();
                Material first = items[0].Material;
                var parts = new System.Collections.Generic.List<string>();
                foreach (var (mat, kg) in items)
                    parts.Add($"{(kg >= 10.0 ? kg.ToString("#,0") : kg.ToString("0.#"))} kg more {Materials.Name(mat).ToLowerInvariant()}");
                string text = $"Solar panels need {string.Join(", ", parts)}: mine or refine it first.";
                if (map != null && home >= 0 && CanMineHere(sim, home, first))
                    return new Advice
                    {
                        Text = text,
                        ButtonLabel = $"Mine {Materials.Name(first).ToLowerInvariant()}",
                        ButtonAction = () => { if (!sim.IsMiningOrdered(home, first)) sim.OrderMining(home, first); }
                    };
                return new Advice
                {
                    Text = text,
                    ButtonLabel = "Guide",
                    ButtonAction = () => GuideWindow.Open(Materials.Name(first))
                };
            }

            if (AnyPanel(sim) && sim.Notebook != null && !sim.Notebook.KnowsLatitude(home))
            {
                var advice = new Advice { Text = "Measure your latitude (select a slot, press V) so panels can face the sun." };
                if (select != null && selectedTile != home)
                {
                    advice.ButtonLabel = "Select base";
                    advice.ButtonAction = () => select(home);
                }
                return advice;
            }

            int n = sim.MilestonesReached;
            if (n >= 10)
                return null;
            double target = Kardashev.PowerForMilestone(n + 1, sim.TypeITargetW);
            return new Advice
            {
                Text = $"Build more solar panels to reach the next milestone ({Format.Power(sim.DayAveragePowerW)} of {Format.Power(target)})."
            };
        }

        /// <summary>
        /// The stall rules, before the idle-robot rules: (S1) buildings that are not wired and so do nothing, (S2) orders that cannot start,
        /// (S3) a waiting building site no robot can supply. Null when none applies.
        /// </summary>
        static Advice StallAdvice(IPlanetSimulation sim, Action<int> select, Action showStorage)
        {
            // S1
            var unwired = new System.Collections.Generic.List<(int Tile, int Slot, BuildingType Type)>(sim.UnwiredBuildings());
            if (unwired.Count > 0)
            {
                var first = unwired[0];
                string eg = $"{BuildingCatalog.NameOf(first.Type).ToLowerInvariant()} on tile {first.Tile}";
                string text = unwired.Count == 1
                    ? $"1 building isn't wired, so it makes or uses no power ({eg})."
                    : $"{unwired.Count} buildings aren't wired, so they make or use no power (e.g. {eg}).";
                if (unwired.Count <= OneClickWireMax)
                {
                    Advice wire = new Advice { Text = text, ButtonLabel = "Wire it" };
                    wire.ButtonAction = () =>
                    {
                        // the command the Grid window's pin click runs; the card shows why when it is refused
                        if (!sim.PlaceBuildingWire(first.Tile, first.Slot))
                            wire.Result = sim.WireProblem ?? "Could not wire it.";
                    };
                    return wire;
                }
                return new Advice { Text = text, ButtonLabel = "Grid", ButtonAction = GridSchematicWindow.OpenUnwiredOnly };
            }

            // S2: the same count as the Robots header
            StallReport stall = StallReport.Of(sim);
            if (stall.Count > 0)
            {
                string why = stall.TopReasonShort;
                string text = $"{stall.Count} order{(stall.Count == 1 ? "" : "s")} can't start: {why}{(why.EndsWith("…") ? "" : ".")}";
                // a haul refused for "no chain of legs": say where one charger would open the land (asked once per game hour, see ReachAdviceCache)
                int dest = StuckHaulDestination(sim, stall);
                if (dest >= 0)
                {
                    var reach = ReachAdviceCache.For(sim, dest);
                    int go = ReachAdviceCache.GoTile(reach);
                    string line = ReachAdviceCache.Line(reach);
                    if (reach.Kind == ReachKind.OneCharger) text += " " + line;
                    else if (line != null) text += $" To reach tile {dest}: {line}";
                    if (go >= 0 && select != null)
                        return new Advice { Text = text, ButtonLabel = $"Go to tile {go}", ButtonAction = () => select(go) };
                    if (ReachAdviceCache.NeedsUpgrade(reach))
                        return new Advice { Text = text, ButtonLabel = "Upgrade a robot (G)", ButtonAction = ReachAdviceCache.OpenUpgrades };
                }
                return new Advice { Text = text, ButtonLabel = "Show", ButtonAction = WorkforceView.ShowTasks };
            }

            // S3: every waiting site no load can reach (no cap), cached per game hour by the simulation
            (int Tile, string Why)? site = UnsuppliableSite(sim);
            if (site.HasValue)
            {
                int tile = site.Value.Tile;
                var reach = ReachAdviceCache.For(sim, tile);
                int go = ReachAdviceCache.GoTile(reach);
                string line = ReachAdviceCache.Line(reach);
                string text = reach.Kind == ReachKind.OneCharger
                    ? $"Site on tile {tile} can't be supplied. Build a charger on tile {reach.Tile} to reach it."
                    : $"Site on tile {tile} can't be supplied: {StallReport.Shorten(site.Value.Why, 100)}";
                if (reach.Kind != ReachKind.OneCharger && line != null) text += $" ({line})";
                if (ReachAdviceCache.NeedsUpgrade(reach))
                    return new Advice { Text = text, ButtonLabel = "Upgrade a robot (G)", ButtonAction = ReachAdviceCache.OpenUpgrades };
                int target = go >= 0 ? go : tile;
                return new Advice
                {
                    Text = text,
                    ButtonLabel = select != null ? "Go" : null,
                    ButtonAction = select != null ? (Action)(() => select(target)) : null
                };
            }

            // S4: most of what the panels make goes unused over a whole day, and the milestone is not met
            if (showStorage != null && sim.MilestonesReached >= 1 && sim.MilestonesReached < 10 && DayCurtailShare(sim) > WasteShare)
                return new Advice { Text = $"Over a whole day much of your solar is wasted: the batteries are full and nothing else uses it. {WasteAdvice}", ButtonLabel = "Storage", ButtonAction = showStorage };
            return null;
        }

        /// <summary>The Wire it button shows when this few buildings are unwired (more: the Grid window).</summary>
        const int OneClickWireMax = 3;
        /// <summary>Curtailed above this share of what is made counts as a lot (game rule).</summary>
        public const double WasteShare = 0.2;
        public const string WasteAdvice = "Build battery yards to carry it into the night, or industry that uses it.";

        /// <summary>The colony is in a brownout, or the battery is empty and demand exceeds generation (S0; not gated by milestone).</summary>
        public static bool BrownoutNow(IPlanetSimulation sim) =>
            sim.IsBrownout || (sim.BatteryStoredWh <= 1.0 && sim.DemandW > sim.GenerationW);

        /// <summary>
        /// The brownout line in one wording for the hint card and the red banner: storage when the last day's average made is above the average needed
        /// (the colony makes enough by day but can't store it), otherwise more panels.
        /// </summary>
        public static string BrownoutText(IPlanetSimulation sim, out bool storage)
        {
            DayFlow(sim, out double made, out double need);
            storage = made > need && made > 0.0;
            return storage
                ? $"Brownout: the battery ran empty overnight. You make enough by day ({Format.Power(made)} avg) but can't store it. Build battery yards."
                : "Brownout: the colony needs more power than it makes. Build solar panels.";
        }

        static Advice BrownoutAdvice(IPlanetSimulation sim, Action showStorage, Action showSolar)
        {
            if (!BrownoutNow(sim))
                return null;
            string text = BrownoutText(sim, out bool storage);
            Action act = storage ? showStorage : showSolar;
            return new Advice { Text = text, ButtonLabel = act != null ? (storage ? "Storage" : "Solar") : null, ButtonAction = act };
        }

        /// <summary>The History average of power made and needed over the last day, W (0 when nothing is recorded).</summary>
        static void DayFlow(IPlanetSimulation sim, out double made, out double need)
        {
            made = need = 0.0;
            PowerHistory h = sim.History;
            if (h == null || h.Count == 0)
                return;
            double day = sim.DayLengthHours > 0.0 ? sim.DayLengthHours : 24.0;
            double g = 0.0, d = 0.0; int n = 0;
            for (int i = h.Count - 1; i >= 0 && h[i].TimeHours > sim.TimeHours - day; i--) { g += h[i].GenerationW; d += h[i].DemandW; n++; }
            if (n == 0)
                return;
            made = g / n; need = d / n;
        }

        /// <summary>Power wasted over the last whole day, W: the day's average made minus the average used (what the milestone counts). 0 before a day is over.</summary>
        public static double DayWastedW(IPlanetSimulation sim)
        {
            DayFlow(sim, out double made, out _);
            return sim.DayAveragePowerW > 0.0 && made > 0.0 ? Math.Max(0.0, made - sim.DayAveragePowerW) : 0.0;
        }

        /// <summary>The share of the last day's generation that was wasted, 0 to 1.</summary>
        public static double DayCurtailShare(IPlanetSimulation sim)
        {
            DayFlow(sim, out double made, out _);
            return made > 0.0 ? DayWastedW(sim) / made : 0.0;
        }

        /// <summary>The destination (To tile) of the first haul refused with "no chain of legs" when that is the top stuck reason, else -1.</summary>
        internal static int StuckHaulDestination(IPlanetSimulation sim, StallReport stall)
        {
            const string NoChain = "no chain of legs";
            if (stall.Reasons.Count == 0 || stall.Reasons[0].Reason == null || !stall.Reasons[0].Reason.Contains(NoChain))
                return -1;
            foreach (var h in sim.HaulOrders())
            {
                string refused = sim.HaulBlockedReason(h.Id);
                if (refused != null && refused.Contains(NoChain))
                    return h.To;
            }
            return -1;
        }

        /// <summary>The first waiting building site SupplyProblems lists (the simulation works the list out at most once a game hour), or null.</summary>
        static (int Tile, string Why)? UnsuppliableSite(IPlanetSimulation sim)
        {
            var problems = sim.SupplyProblems();
            if (problems == null) return null;
            foreach (var p in problems)
                if (p.Site != sim.BaseTileId)
                    return (p.Site, p.Problem);
            return null;
        }

        /// <summary>True when the colony has robots and none of them has work or is busy charging, repairing or shut down.</summary>
        static bool RobotsIdle(IPlanetSimulation sim)
        {
            Workforce w = sim.Workforce;
            if (w == null || w.Robots.Count == 0)
                return false;
            foreach (Robot r in w.Robots)
                if (r.State != RobotState.Idle || r.Task.HasValue)
                    return false;
            return true;
        }

        /// <summary>An ore on the home tile the tile panel would offer to mine: one the panel is missing first, then any ore, then rock.</summary>
        static Material? MineableOre(IPlanetSimulation sim, int tile, MaterialBill missing)
        {
            DepositMap map = sim.Deposits;
            Material? any = null, rock = null;
            foreach (Material m in Materials.Mined)
            {
                if (!map.IsKnown(tile, m) || map.GradeOf(tile, m) <= 0.0 || !sim.IsOpenGround(tile))
                    continue;
                if (sim.IsMiningOrdered(tile, m) || sim.MiningBlocker(tile, m) != null)
                    continue;
                if (m == Material.Rock) { rock = m; continue; }
                if (m == Material.Water) continue;   // not an ore for the panel; the tile panel still offers it
                if (missing != null && missing[m] > 1e-9) return m;
                if (!any.HasValue) any = m;
            }
            return any ?? rock;
        }

        /// <summary>The tile panel would offer to mine this material here and it is not being mined already.</summary>
        static bool CanMineHere(IPlanetSimulation sim, int tile, Material m)
        {
            DepositMap map = sim.Deposits;
            return System.Array.IndexOf(Materials.Mined, m) >= 0 && map.IsKnown(tile, m) && map.GradeOf(tile, m) > 0.0
                   && sim.IsOpenGround(tile) && !sim.IsMiningOrdered(tile, m) && sim.MiningBlocker(tile, m) == null;
        }

        static bool AnyPanel(IPlanetSimulation sim)
        {
            foreach (BuildingRecord r in sim.CaptureState().Buildings)
                if (r.Type == BuildingType.SolarPanel || r.Type == BuildingType.FloatingSolar)
                    return true;
            return false;
        }
    }
}
