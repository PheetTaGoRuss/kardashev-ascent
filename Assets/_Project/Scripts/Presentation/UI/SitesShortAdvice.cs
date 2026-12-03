using System;
using System.Collections.Generic;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Resources;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// NEXT STEP rule "sites short": building sites wait for a material the colony does not hold (<see cref="IConstructionReadout.ConstructionShortfall"/>).
    /// It names the material that is shortest against what the sites need and the next step toward it: mine it on the base tile; else go to the nearest known
    /// tile that has it and mine it there (the one-click "Go and mine", or the reach advice when robots cannot get there); once a far mine runs, keep a stock
    /// of it at the base so hauls bring it home; and, when the stand-in building is unlocked, a second button to build the refinery that makes aluminium for
    /// copper or sodium for lithium. Presentation only: it reads the public simulation API and runs commands the tile panel and the Operations window already run.
    /// </summary>
    static class SitesShortAdvice
    {
        /// <summary>The nearest-tile search visits at most this many tiles ([rule]; it is cached per game hour as well).</summary>
        const int SearchCap = 6000;

        /// <summary>Base stock a far mine's hauls keep, kg: iron 20 t, copper 1.5 t, lithium 1.5 t (as the replay bot does), other materials 1 t ([rule]).</summary>
        public static double StockTargetKg(Material m) => m == Material.Iron ? 20_000.0 : m == Material.Copper || m == Material.Lithium ? 1_500.0 : 1_000.0;

        /// <summary>The advice, or null when no site is short of anything.</summary>
        public static NextStepAdvisor.Advice For(IPlanetSimulation sim, int home, Action<int> select, Action<BuildingType> showBuild)
        {
            MaterialBill shortfall = sim.ConstructionShortfall;
            if (shortfall == null || shortfall.IsEmpty)
                return null;
            Material m = MostShort(sim, shortfall, out double need, out double have);
            string name = NextStepAdvisor.Lower(m);
            int sites = SitesWaiting(sim, m);
            var advice = new NextStepAdvisor.Advice
            {
                Text = $"{sites} site{(sites == 1 ? "" : "s")} wait{(sites == 1 ? "s" : "")} for {name} (need {NextStepAdvisor.MassText(need)}, have {NextStepAdvisor.MassText(have)})."
            };
            DepositMap map = sim.Deposits;
            bool minable = Array.IndexOf(Materials.Mined, m) >= 0 && map != null && home >= 0;
            if (minable)
                MiningStep(sim, home, m, name, select, advice);
            else
            {
                advice.Text += " It is refined, not mined.";
                advice.ButtonLabel = "Guide";
                advice.ButtonAction = () => GuideWindow.Open(Materials.Name(m));
            }
            StandInStep(sim, m, showBuild, advice);
            return advice;
        }

        /// <summary>The short material with the biggest share of its need missing (a tie goes to the larger gap).</summary>
        static Material MostShort(IPlanetSimulation sim, MaterialBill shortfall, out double need, out double have)
        {
            Material best = Material.Rock;
            double bestRatio = -1.0, bestKg = 0.0;
            need = have = 0.0;
            MaterialBill remaining = sim.ConstructionRemaining;
            foreach (var item in shortfall.Items())
            {
                double h = sim.Materials[item.Material];
                double n = Math.Max(remaining != null ? remaining[item.Material] : 0.0, h + item.Kg);
                double ratio = n > 0.0 ? item.Kg / n : 0.0;
                if (ratio > bestRatio + 1e-9 || (Math.Abs(ratio - bestRatio) <= 1e-9 && item.Kg > bestKg))
                {
                    best = item.Material; bestRatio = ratio; bestKg = item.Kg; need = n; have = h;
                }
            }
            return best;
        }

        /// <summary>Building sites still short of this material (the queue count when none can be told apart).</summary>
        static int SitesWaiting(IPlanetSimulation sim, Material m)
        {
            int n = 0;
            foreach (BuildingRecord r in sim.CaptureState().Buildings)
                if (r.UnderConstruction && sim.ConstructionRemainingAt(r.Tile, r.Slot)[m] > 1e-9)
                    n++;
            return n > 0 ? n : Math.Max(1, sim.ConstructionQueueCount);
        }

        static void MiningStep(IPlanetSimulation sim, int home, Material m, string name, Action<int> select, NextStepAdvisor.Advice advice)
        {
            DepositMap map = sim.Deposits;
            int at = NextStepAdvisor.MiningTile(sim, home, m);   // the base tile first, else the tile of an open order
            if (at >= 0)
            {
                // a mine order for it exists: paused at its target it needs the target lifted; far away it needs stock at the base; else wait
                if (sim.IsMiningPausedAtTarget(at, m))
                {
                    advice.Text += $" Its mine on tile {at} is paused at a target of {NextStepAdvisor.MassText(sim.MiningTargetKg(at, m))}: remove the target.";
                    advice.ButtonLabel = "Remove target";
                    advice.ButtonAction = () => sim.SetMiningTarget(at, m, 0.0);
                }
                else if (at != home && sim.StockTarget(home, m) <= 0.0)
                {
                    double kg = StockTargetKg(m);
                    string size = NextStepAdvisor.MassText(kg);
                    advice.Text += $" Keep {size} of {name} at the base so hauls bring it home.";
                    advice.ButtonLabel = $"Keep {size}";
                    advice.ButtonAction = () => sim.SetStockTarget(home, m, kg);
                }
                else
                    advice.Text += at == home ? $" Mining {name}: wait for it." : $" Mining {name} on tile {at}: wait for the hauls.";
                return;
            }
            bool homeHas = map.IsKnown(home, m) && map.GradeOf(home, m) > 0.0 && !map.IsExhausted(home, m) && sim.IsOpenGround(home);
            if (homeHas)
            {
                string blocker = sim.MiningBlocker(home, m);
                if (blocker == null)
                {
                    advice.Text += $" Mine {name} on your tile.";
                    advice.ButtonLabel = $"Mine {name}";
                    advice.ButtonAction = () => { if (!sim.IsMiningOrdered(home, m)) sim.OrderMining(home, m); };
                }
                else
                {
                    advice.Text += " " + blocker;
                    if (select != null) { advice.ButtonLabel = "Select base"; advice.ButtonAction = () => select(home); }
                }
                return;
            }
            if (!map.IsSurveyed(home) && !sim.IsSurveyOrdered(home))
            {
                advice.Text += $" Survey your tile to find {name}.";
                advice.ButtonLabel = "Survey";
                advice.ButtonAction = () => { if (!sim.IsSurveyOrdered(home)) sim.OrderSurvey(home); };
                return;
            }
            (int Tile, int Distance) near = Nearest(sim, home, m);
            if (near.Tile < 0)
            {
                advice.Text += $" No tile with {name} is known yet: survey more ground.";
                advice.ButtonLabel = "Guide";
                advice.ButtonAction = () => GuideWindow.Open(Materials.Name(m));
                return;
            }
            int t = near.Tile;
            string where = $"tile {t} ({near.Distance} tile{(near.Distance == 1 ? "" : "s")} away)";
            string stop = sim.MiningBlocker(t, m);
            ReachAdvice reach = ReachAdviceCache.For(sim, t);
            bool outOfReach = reach.Kind != ReachKind.Nothing && reach.Kind != ReachKind.InReach;
            if (stop != null || outOfReach)
            {
                string line = outOfReach ? ReachAdviceCache.Line(reach) : null;
                advice.Text += $" Nearest {name}: {where}. {line}{(line != null && stop != null ? " " : "")}{stop}".TrimEnd();
                int go = ReachAdviceCache.GoTile(reach);
                if (outOfReach && ReachAdviceCache.NeedsUpgrade(reach))
                {
                    advice.ButtonLabel = "Upgrade a robot (G)";
                    advice.ButtonAction = ReachAdviceCache.OpenUpgrades;
                }
                else if (select != null)
                {
                    int target = outOfReach && go >= 0 ? go : t;
                    advice.ButtonLabel = $"Go to tile {target}";
                    advice.ButtonAction = () => select(target);
                }
                return;
            }
            string warning = sim.MiningWarning(t, m);
            advice.Text += $" Nearest {name}: {where}: mine it." + (warning != null ? " " + warning : "");
            advice.ButtonLabel = "Go and mine";
            advice.ButtonAction = () =>
            {
                select?.Invoke(t);
                if (!sim.IsMiningOrdered(t, m)) sim.OrderMining(t, m);
            };
        }

        // ---- nearest known tile with the material, searched outward from the base by tile steps, cached per game hour ----

        static IPlanetSimulation cachedFor;
        static long cachedHour = long.MinValue;
        static readonly Dictionary<Material, (int Tile, int Distance)> nearestCache = new Dictionary<Material, (int, int)>();

        static (int Tile, int Distance) Nearest(IPlanetSimulation sim, int home, Material m)
        {
            long hour = (long)Math.Floor(sim.TimeHours);
            if (!ReferenceEquals(sim, cachedFor) || hour != cachedHour)
            {
                nearestCache.Clear();
                cachedFor = sim;
                cachedHour = hour;
            }
            if (nearestCache.TryGetValue(m, out var hit))
                return hit;
            (int Tile, int Distance) found = Search(sim, home, m);
            nearestCache[m] = found;
            return found;
        }

        /// <summary>Breadth-first over the tile neighbours: the first land tile, known to the colony, whose deposit of this material is not used up. At most <see cref="SearchCap"/> tiles are visited.</summary>
        static (int Tile, int Distance) Search(IPlanetSimulation sim, int home, Material m)
        {
            var sphere = sim.Sphere;
            DepositMap map = sim.Deposits;
            if (sphere == null || map == null || home < 0 || home >= sphere.TileCount)
                return (-1, 0);
            var seen = new HashSet<int> { home };
            var queue = new Queue<(int Tile, int Distance)>();
            queue.Enqueue((home, 0));
            while (queue.Count > 0 && seen.Count <= SearchCap)
            {
                var (tile, d) = queue.Dequeue();
                if (tile != home && sim.IsOpenGround(tile) && map.IsKnown(tile, m) && map.GradeOf(tile, m) > 0.0 && !map.IsExhausted(tile, m))
                    return (tile, d);
                foreach (int n in sphere.Neighbors[tile])
                    if (seen.Add(n))
                        queue.Enqueue((n, d + 1));
            }
            return (-1, 0);
        }

        // ---- the stand-in path: refine aluminium for copper, sodium for lithium ----

        static void StandInStep(IPlanetSimulation sim, Material m, Action<BuildingType> showBuild, NextStepAdvisor.Advice advice)
        {
            BuildingType[] chain = m == Material.Copper ? new[] { BuildingType.AluminaPlant, BuildingType.Electrolyser }
                                 : m == Material.Lithium ? new[] { BuildingType.Electrolyser } : null;
            if (chain == null || showBuild == null || sim.WorkshopCount == 0)
                return;
            BuildingType? next = null;
            foreach (BuildingType t in chain)
            {
                if (sim.KnowledgeBlocker(t) != null)
                    return;   // still locked: say nothing
                if (!next.HasValue && sim.RefineryCount(PlanetSimulation.KindOf(t)) == 0)
                    next = t;
            }
            if (!next.HasValue)
                return;   // the refinery stands: the stand-in is already on offer
            BuildingType build = next.Value;
            string what = m == Material.Copper ? "an alumina plant + electrolyser (aluminium stands in for copper)" : "an electrolysis cell (sodium stands in for lithium)";
            advice.Text += $" Or build {what}.";
            advice.SecondaryLabel = "Build " + BuildingCatalog.NameOf(build).ToLowerInvariant();
            advice.SecondaryAction = () => showBuild(build);
        }
    }
}
