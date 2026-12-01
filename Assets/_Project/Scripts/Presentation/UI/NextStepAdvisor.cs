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
    /// Rules, in order: (a) robots idle and the home ground not surveyed, (b) robots idle and an ore there to mine, (c) a solar panel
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
        }

        /// <summary>The advice for this colony, or null when there is nothing to say (all ten milestones reached, no simulation).</summary>
        /// <param name="select">Selects a tile in the world (null when there is no picker).</param>
        public static Advice Evaluate(IPlanetSimulation sim, int selectedTile, Action<int> select)
        {
            if (sim == null)
                return null;
            int home = sim.BaseTileId;
            DepositMap map = sim.Deposits;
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
