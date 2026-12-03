using System;
using System.Collections.Generic;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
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
            var far = new Far { Head = advice.Text };
            if (minable)
                MiningStep(sim, home, m, name, select, advice, far);
            else
            {
                advice.Text += " It is refined, not mined.";
                advice.ButtonLabel = "Guide";
                advice.ButtonAction = () => GuideWindow.Open(Materials.Name(m));
                RefineStep(sim, m, need - have, advice);
            }
            StandInStep(sim, home, select, m, need - have, showBuild, advice, far);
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

        static void MiningStep(IPlanetSimulation sim, int home, Material m, string name, Action<int> select, NextStepAdvisor.Advice advice, Far far)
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
            if (PendingCoresTile(sim, home) == home && CoresStep(sim, home, advice))
                return;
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
                SurveyStep(sim, home, m, name, select, advice, far);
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
                if (outOfReach && Unreachable(reach)) { far.Is = true; far.Where = where; far.Line = line; far.Chargers = reach.Chargers; }
                int go = ReachAdviceCache.GoTile(reach);
                if (outOfReach && ReachAdviceCache.NeedsUpgrade(reach))
                {
                    advice.ButtonLabel = "Upgrade a robot (G)";
                    advice.ButtonAction = ReachAdviceCache.OpenUpgrades;
                }
                else if (outOfReach && ReachAdviceCache.NeedsWire(reach))
                {
                    advice.ButtonLabel = ReachAdviceCache.WireLabel(reach);
                    advice.ButtonAction = ReachAdviceCache.WireAction(sim, reach);
                }
                else if (outOfReach && ReachAdviceCache.IsNearCharger(reach))
                {
                    advice.ButtonLabel = ReachAdviceCache.ChargerLabel(reach);
                    advice.ButtonAction = ReachAdviceCache.ChargerAction(sim, reach);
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

        // ---- no known tile: name the likeliest unsurveyed tile to survey ----

        /// <summary>The tile of the first open survey puzzle (the base tile first), or -1.</summary>
        static int PendingCoresTile(IPlanetSimulation sim, int home)
        {
            int first = -1;
            foreach (SurveyPuzzle p in sim.SurveyPuzzles)
            {
                if (p.Tile == home) return home;
                if (first < 0) first = p.Tile;
            }
            return first;
        }

        /// <summary>Rock cores wait to be assayed (the base tile first): point at Research. False when none wait.</summary>
        static bool CoresStep(IPlanetSimulation sim, int home, NextStepAdvisor.Advice advice)
        {
            int cores = PendingCoresTile(sim, home);
            if (cores < 0) return false;
            advice.Text += $" A robot brought back rock cores from tile {cores}: open Research and finish the survey to learn what is in the ground.";
            advice.ButtonLabel = "Research";
            advice.ButtonAction = () => { PuzzleShelf.Focus(PuzzleShelf.SurveyKey(cores)); SystemTabs.Open("research"); };
            return true;
        }

        static void SurveyStep(IPlanetSimulation sim, int home, Material m, string name, Action<int> select, NextStepAdvisor.Advice advice, Far far)
        {
            if (CoresStep(sim, home, advice))
                return;
            (int Tile, int Distance) cand = Candidate(sim, home, m);
            if (cand.Tile < 0 && !WorldHas(sim, m))
            {
                // no land tile anywhere holds a live deposit of it: say so, and let the stand-in rule make the cell the main advice
                Material? sub = StandInOf(m);
                string made = m == Material.Lithium ? "make sodium from salt" : m == Material.Copper ? "make aluminium from rock" : null;
                advice.Text += made != null && sub.HasValue
                    ? $" No {name} on this world: {made} ({NextStepAdvisor.Lower(sub.Value)} stands in for {name})."
                    : $" No {name} on this world.";
                far.Is = true; far.None = true; far.Where = "none on this world"; far.Line = null;
                if (made == null)
                {
                    advice.ButtonLabel = "Guide";
                    advice.ButtonAction = () => GuideWindow.Open(Materials.Name(m));
                }
                return;
            }
            if (cand.Tile < 0)
            {
                advice.Text += $" No tile with {name} is known yet: survey more ground.";
                advice.ButtonLabel = "Guide";
                advice.ButtonAction = () => GuideWindow.Open(Materials.Name(m));
                return;
            }
            int t = cand.Tile;
            string where = $"Tile {t} ({cand.Distance} tile{(cand.Distance == 1 ? "" : "s")} away, {LikelyText(sim, t)})";
            ReachAdvice reach = ReachAdviceCache.For(sim, t);
            bool outOfReach = reach.Kind != ReachKind.Nothing && reach.Kind != ReachKind.InReach;
            if (outOfReach)
            {
                string line = ReachAdviceCache.Line(reach);
                advice.Text += $" No {name} found yet. {where} is a likely spot to survey. {line}".TrimEnd();
                if (Unreachable(reach)) { far.Is = true; far.Where = where.Substring(0, 1).ToLowerInvariant() + where.Substring(1); far.Line = line; far.Chargers = reach.Chargers; }
                int go = ReachAdviceCache.GoTile(reach);
                if (ReachAdviceCache.NeedsUpgrade(reach))
                {
                    advice.ButtonLabel = "Upgrade a robot (G)";
                    advice.ButtonAction = ReachAdviceCache.OpenUpgrades;
                }
                else if (ReachAdviceCache.NeedsWire(reach))
                {
                    advice.ButtonLabel = ReachAdviceCache.WireLabel(reach);
                    advice.ButtonAction = ReachAdviceCache.WireAction(sim, reach);
                }
                else if (ReachAdviceCache.IsNearCharger(reach))
                {
                    advice.ButtonLabel = ReachAdviceCache.ChargerLabel(reach);
                    advice.ButtonAction = ReachAdviceCache.ChargerAction(sim, reach);
                }
                else if (select != null)
                {
                    int target = go >= 0 ? go : t;
                    advice.ButtonLabel = $"Go to tile {target}";
                    advice.ButtonAction = () => select(target);
                }
                return;
            }
            if (sim.IsSurveyOrdered(t))
            {
                advice.Text += $" Surveying tile {t} for {name}: wait.";
                return;
            }
            advice.Text += $" No {name} found yet. {where} is a likely spot: survey it.";
            advice.ButtonLabel = $"Survey tile {t}";
            advice.ButtonAction = () =>
            {
                select?.Invoke(t);
                if (!sim.IsSurveyOrdered(t)) sim.OrderSurvey(t);
            };
        }

        /// <summary>Does this tile look like where the material forms? The terrain list is the one the guide page prints (<see cref="GuideBook.GroundsWith"/>); lithium also needs
        /// no sea next to the tile and high ground beside it (the rule the deposit generator and the guide share, DepositMap.IsLithiumGround / IsHighNeighbour).</summary>
        static bool Likely(IPlanetSimulation sim, int tile, Material m, List<TerrainType> grounds)
        {
            if (!grounds.Contains(sim.GetTile(tile).Terrain)) return false;
            if (m != Material.Lithium) return true;
            bool high = false;
            foreach (int n in sim.Sphere.Neighbors[tile])
            {
                TerrainType nt = sim.GetTile(n).Terrain;
                if (Terrains.IsWater(nt)) return false;
                high |= DepositMap.IsHighNeighbour(nt);
            }
            return high;
        }

        /// <summary>"lowland" or, beside high ground, "lowland, inland next to highland".</summary>
        static string LikelyText(IPlanetSimulation sim, int tile)
        {
            string terrain = Terrains.Name(sim.GetTile(tile).Terrain).ToLowerInvariant();
            foreach (int n in sim.Sphere.Neighbors[tile])
                if (DepositMap.IsHighNeighbour(sim.GetTile(n).Terrain))
                    return $"{terrain}, inland next to {Terrains.Name(sim.GetTile(n).Terrain).ToLowerInvariant()}";
            return terrain;
        }

        static IPlanetSimulation candFor;
        static long candHour = long.MinValue;
        static readonly Dictionary<Material, (int Tile, int Distance)> candCache = new Dictionary<Material, (int, int)>();

        static (int Tile, int Distance) Candidate(IPlanetSimulation sim, int home, Material m)
        {
            long hour = (long)Math.Floor(sim.TimeHours);
            if (!ReferenceEquals(sim, candFor) || hour != candHour)
            {
                candCache.Clear();
                candFor = sim;
                candHour = hour;
            }
            if (candCache.TryGetValue(m, out var hit) && (hit.Tile < 0 || !sim.Deposits.IsSurveyed(hit.Tile)))
                return hit;   // a surveyed (empty) tile drops out at once and the next one is searched
            (int Tile, int Distance) found = SearchCandidate(sim, home, m);
            candCache[m] = found;
            return found;
        }

        /// <summary>Breadth-first from the base: the nearest unsurveyed land tile that really holds the material (the ground truth, used as yes/no so no grade leaks before a survey), with no cores waiting. At most <see cref="SearchCap"/> tiles are visited.</summary>
        static (int Tile, int Distance) SearchCandidate(IPlanetSimulation sim, int home, Material m)
        {
            var sphere = sim.Sphere;
            DepositMap map = sim.Deposits;
            if (sphere == null || map == null || home < 0 || home >= sphere.TileCount)
                return (-1, 0);
            var puzzleTiles = new HashSet<int>();
            foreach (SurveyPuzzle p in sim.SurveyPuzzles) puzzleTiles.Add(p.Tile);
            var seen = new HashSet<int> { home };
            var queue = new Queue<(int Tile, int Distance)>();
            queue.Enqueue((home, 0));
            while (queue.Count > 0 && seen.Count <= SearchCap)
            {
                var (tile, d) = queue.Dequeue();
                if (tile != home && !sim.GetTile(tile).IsWater && !map.IsSurveyed(tile) && !puzzleTiles.Contains(tile) && map.GradeOf(tile, m) > 0.0)   // the true deposit (DepositMap.GradeOf, a yes/no only): never a tile that only looks likely
                    return (tile, d);
                foreach (int n in sphere.Neighbors[tile])
                    if (seen.Add(n))
                        queue.Enqueue((n, d + 1));
            }
            return (-1, 0);
        }

        // ---- the stand-in path: refine aluminium for copper, sodium for lithium ----

        /// <summary>Where the primary button's advice came from when the target tile cannot be reached (no route, or no spot for a charger).</summary>
        sealed class Far
        {
            public bool Is;
            public string Head, Where, Line;
            public bool None;   // the world has no deposit of the ore at all
            public int Chargers;   // >= 3: a chain of chargers, not a missing route
        }

        /// <summary>No charger can be placed that opens the way, so a robot trip there is not coming soon.</summary>
        static bool Unreachable(ReachAdvice r) => r.Kind == ReachKind.NoRoute || r.Kind == ReachKind.NoSpot || ReachAdviceCache.IsFarChain(r);

        static IPlanetSimulation worldFor;
        static long worldHour = long.MinValue;
        static readonly Dictionary<Material, bool> worldCache = new Dictionary<Material, bool>();

        /// <summary>True when some land tile still holds a deposit of this material: the ground truth (<c>DepositMap.GradeOf</c> above 0 and not used up), whether or not the tile was surveyed. Cached per game hour.</summary>
        public static bool WorldHas(IPlanetSimulation sim, Material m)
        {
            DepositMap map = sim.Deposits;
            if (map == null) return true;   // cannot tell: do not claim the world has none
            long hour = (long)Math.Floor(sim.TimeHours);
            if (!ReferenceEquals(sim, worldFor) || hour != worldHour) { worldCache.Clear(); worldFor = sim; worldHour = hour; }
            if (worldCache.TryGetValue(m, out bool hit)) return hit;
            bool any = false;
            for (int t = 0; t < map.TileCount && !any; t++)
                any = map.GradeOf(t, m) > 0.0 && !map.IsExhausted(t, m) && !sim.GetTile(t).IsWater;
            worldCache[m] = any;
            return any;
        }

        static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        /// <summary>Queue the refine batch that makes <paramref name="output"/> (or, for aluminium, the alumina it needs): the next step once the refinery stands.</summary>
        static bool RefineStep(IPlanetSimulation sim, Material output, double missingKg, NextStepAdvisor.Advice advice)
        {
            if (missingKg <= 1e-6 || sim.WorkshopCount == 0)
                return false;
            string outName = NextStepAdvisor.Lower(output);
            RefineRecipe pick = null, firstBlocked = null;
            foreach (Material target in new[] { output, Material.Alumina })
            {
                if (target == Material.Alumina && output != Material.Aluminium) break;
                foreach (RefineRecipe r in Refining.All)
                {
                    if (r.Output != target) continue;
                    foreach (RefineProcess q in sim.RefineQueue)
                        if (q == r.Process)
                        {
                            advice.Text += $" {Cap(outName)} batch queued: wait.";
                            return true;
                        }
                    if (firstBlocked == null) firstBlocked = r;
                    if (pick == null && sim.RefineBlocker(r.Process) == null) pick = r;
                }
                if (pick != null) break;
            }
            if (pick == null)
            {
                if (firstBlocked != null)
                    advice.Text += $" {Refining.ModuleName(firstBlocked.Module)} built: {sim.RefineBlocker(firstBlocked.Process)}";
                return firstBlocked != null;
            }
            string made = NextStepAdvisor.Lower(pick.Output);
            advice.Text += $" {Refining.ModuleName(pick.Module)} built: queue {made} from {NextStepAdvisor.Lower(pick.Input)} (needs {NextStepAdvisor.MassText(pick.InputKg)} {NextStepAdvisor.Lower(pick.Input)} per batch).";
            if (!string.IsNullOrEmpty(advice.ButtonLabel) && advice.SecondaryAction == null)
            {
                advice.SecondaryLabel = advice.ButtonLabel;
                advice.SecondaryAction = advice.ButtonAction;
            }
            RefineProcess process = pick.Process;
            advice.ButtonLabel = $"Queue {made}";
            advice.ButtonAction = () => sim.OrderRefine(process);
            return true;
        }

        // ---- "sodium: need X kg, have Y kg" (and aluminium for copper) ----

        /// <summary>The stand-in material for an ore the sites wait on (sodium for lithium, aluminium for copper), or null.</summary>
        public static Material? StandInOf(Material ore) => ore == Material.Lithium ? Material.Sodium : ore == Material.Copper ? Material.Aluminium : (Material?)null;

        /// <summary>
        /// The kg of <paramref name="standIn"/> the waiting sites would take if they all switched to it (the sum of <c>PlanetSimulation.StandInNeedKg</c> over the sites that still wait on
        /// <paramref name="ore"/>), or -1 when this simulation cannot say (StandInNeedKg is on the concrete simulation, not on <see cref="IPlanetSimulation"/>). <paramref name="sites"/> is the count that
        /// has a figure. With <paramref name="tile"/> &gt;= 0 only that slot counts.
        /// </summary>
        public static double StandInNeed(IPlanetSimulation sim, Material ore, Material standIn, int tile, int slot, out int sites)
        {
            sites = 0;
            var real = sim as PlanetSimulation;
            if (real == null) return -1.0;
            double sum = 0.0;
            foreach (BuildingRecord r in sim.CaptureState().Buildings)
            {
                if (!r.UnderConstruction || sim.ConstructionRemainingAt(r.Tile, r.Slot)[ore] <= 1e-9) continue;
                if (tile >= 0 && (r.Tile != tile || r.Slot != slot)) continue;
                double kg = real.StandInNeedKg(r.Tile, r.Slot, standIn);
                if (kg <= 0.0) continue;
                sum += kg; sites++;
            }
            return sum;
        }

        /// <summary>
        /// "Sodium: need X kg, have Y kg." plus, once the stock covers it, what happens next. The rule is the one in <c>ReconsiderStandIns</c>: a site nothing has been paid into yet
        /// switches to the stand-in as soon as the stock covers it and the ore does not; a part-paid site switches (and starts over) after 7 days with no payment, when the ore it still owes
        /// is not in stock, the stock holds the whole stand-in amount and no load of the ore is on its way. Null when there is nothing to say.
        /// </summary>
        public static string StandInNeedText(IPlanetSimulation sim, Material ore, int tile = -1, int slot = -1)
        {
            Material? sub = StandInOf(ore);
            if (!sub.HasValue) return null;
            double need = StandInNeed(sim, ore, sub.Value, tile, slot, out int sites);
            if (need <= 1e-9) return null;
            double have = sim.Materials[sub.Value];
            string name = NextStepAdvisor.Lower(sub.Value);
            string head = $"{Cap(name)}: need {need:#,0.#} kg, have {have:#,0.#} kg.";
            if (have + 1e-9 < need) return head;
            return head + $" Enough {name}: the sites will switch to it after 7 days stuck (or at once when nothing is paid in yet).";
        }

        /// <summary>
        /// What the sodium cell needs, read from the recipes and blockers (<c>Refining.Of</c>, <c>RefineryBlocker</c>): its input (salt, else rock), where that comes from, and a free slot
        /// that touches the Workshop. The first missing input comes back as a button (label and action); null when none is missing. Unlocks are not repeated here: the caller has checked them.
        /// </summary>
        static string CellNeeds(IPlanetSimulation sim, int home, Action<int> select, double sodiumKg, out string label, out Action action)
        {
            label = null; action = null;
            RefineRecipe salt = Refining.Of(RefineProcess.SodiumFromSalt), rock = Refining.Of(RefineProcess.SodiumFromRock);
            double saltNeed = Math.Max(sodiumKg, salt.OutputKg) * salt.InputKg / salt.OutputKg;
            double saltHave = sim.Materials[Material.Salt];
            var parts = new List<string>();
            if (saltHave >= saltNeed - 1e-9)
                parts.Add($"Salt: need {NextStepAdvisor.MassText(saltNeed)}, have {NextStepAdvisor.MassText(saltHave)}.");
            else
            {
                string line = $"Salt: need {NextStepAdvisor.MassText(saltNeed)}, have {NextStepAdvisor.MassText(saltHave)}";
                DepositMap map = sim.Deposits;
                bool known = map != null && home >= 0;
                int at = -1;
                if (known && map.IsKnown(home, Material.Salt) && map.GradeOf(home, Material.Salt) > 0.0 && !map.IsExhausted(home, Material.Salt) && sim.IsOpenGround(home)) at = home;
                else if (known) at = Nearest(sim, home, Material.Salt).Tile;
                if (at >= 0)
                {
                    int t = at;
                    if (sim.IsMiningOrdered(t, Material.Salt)) line += $"; salt is being mined on tile {t}.";
                    else if (sim.MiningBlocker(t, Material.Salt) != null) line += $"; salt is on tile {t} ({sim.MiningBlocker(t, Material.Salt)})";
                    else if (t == home) { line += "; there is salt on your tile."; label = "Mine salt"; action = () => { if (!sim.IsMiningOrdered(t, Material.Salt)) sim.OrderMining(t, Material.Salt); }; }
                    else { line += $"; the nearest known salt is tile {t}."; label = "Go and mine salt"; action = () => { select?.Invoke(t); if (!sim.IsMiningOrdered(t, Material.Salt)) sim.OrderMining(t, Material.Salt); }; }
                }
                else
                {
                    line += WorldHas(sim, Material.Salt)
                        ? "; no salt is known yet, survey for salt."
                        : "; No salt on this world.";
                    line += $" The sim's other sodium recipe takes rock ({NextStepAdvisor.MassText(rock.InputKg)} per batch), minable at the base.";
                    if (sim.Materials[Material.Rock] < rock.InputKg && home >= 0 && !sim.IsMiningOrdered(home, Material.Rock) && sim.MiningBlocker(home, Material.Rock) == null)
                    { label = "Mine rock"; action = () => { if (!sim.IsMiningOrdered(home, Material.Rock)) sim.OrderMining(home, Material.Rock); }; }
                }
                parts.Add(line);
            }
            if (home >= 0)
            {
                string blocker = null; bool any = false;
                for (int slot = 0; slot < sim.SlotCount(home) && !any; slot++)
                {
                    if (sim.GetBuilding(home, slot) != BuildingType.None || !sim.CanPlace(BuildingType.Electrolyser, home, slot)) continue;
                    string b = sim.RefineryBlocker(BuildingType.Electrolyser, home, slot);
                    if (b == null) any = true; else blocker ??= b;
                }
                if (!any) parts.Add("Cell site: " + (blocker ?? "no free base slot next to the Workshop."));
            }
            return string.Join(" ", parts);
        }

        static void StandInStep(IPlanetSimulation sim, int home, Action<int> select, Material m, double shortKg, Action<BuildingType> showBuild, NextStepAdvisor.Advice advice, Far far)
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
            Material standIn = m == Material.Copper ? Material.Aluminium : Material.Sodium;
            string needLine = StandInNeedText(sim, m);
            if (!next.HasValue)
            {
                // the refinery stands: make the stand-in material when the colony lacks it
                double ratio = m == Material.Copper ? StandIns.AluminiumPerCopperKg : StandIns.SodiumPerLithiumKg;
                // keep queuing until the stock covers the whole stand-in need of the waiting sites, not only the part still unpaid
                double wholeNeed = Math.Max(0.0, StandInNeed(sim, m, standIn, -1, -1, out _));
                RefineStep(sim, standIn, Math.Max(Math.Max(0.0, shortKg) * ratio, wholeNeed) - sim.Materials[standIn], advice);
                if (needLine != null) advice.Text += " " + needLine;
                if (m == Material.Lithium && sim.Materials[standIn] < wholeNeed - 1e-9)
                {
                    string needs = CellNeeds(sim, home, select, wholeNeed, out string preLabel, out Action preAction);
                    if (needs != null) advice.Text += " " + needs;
                    if (preLabel != null && string.IsNullOrEmpty(advice.ButtonLabel)) { advice.ButtonLabel = preLabel; advice.ButtonAction = preAction; }
                }
                return;
            }
            BuildingType build = next.Value;
            string buildLabel = "Build " + BuildingCatalog.NameOf(build).ToLowerInvariant();
            if (far.Is)
            {
                // the ore cannot be reached: the stand-in becomes the main advice, the reach advice and the camera move to the second button
                string what2 = m == Material.Copper ? "an alumina plant + electrolyser" : "an electrolysis cell";
                string oreName = NextStepAdvisor.Lower(m);
                string away = far.None
                    ? $"No {oreName} on this world: {(m == Material.Copper ? "make aluminium from rock" : "make sodium from salt")} ({NextStepAdvisor.Lower(standIn)} stands in for {oreName})."
                    : far.Chargers >= ReachAdviceCache.FarChargers
                    ? $"{Cap(oreName)} is {far.Chargers} chargers away: build {what2}, {NextStepAdvisor.Lower(standIn)} stands in."
                    : $"{Cap(oreName)} is out of reach for now ({far.Where}). Build {what2}: {NextStepAdvisor.Lower(standIn)} stands in for {oreName}.";
                advice.Text = far.Head + " " + away
                              + (far.Chargers >= ReachAdviceCache.FarChargers || string.IsNullOrEmpty(far.Line) ? "" : " " + far.Line) + (needLine != null ? " " + needLine : "");
                advice.SecondaryLabel = advice.ButtonLabel;
                advice.SecondaryAction = advice.ButtonAction;
                advice.ButtonLabel = buildLabel;
                advice.ButtonAction = () => showBuild(build);
                if (build == BuildingType.Electrolyser)
                {
                    // what the cell takes in and where it stands: the first thing missing becomes the button
                    string needs = CellNeeds(sim, home, select, Math.Max(StandInNeed(sim, m, standIn, -1, -1, out _), shortKg * StandIns.SodiumPerLithiumKg), out string preLabel, out Action preAction);
                    if (needs != null) advice.Text += " " + needs;
                    if (preLabel != null)
                    {
                        advice.SecondaryLabel = buildLabel;
                        advice.SecondaryAction = advice.ButtonAction;
                        advice.ButtonLabel = preLabel;
                        advice.ButtonAction = preAction;
                    }
                }
                return;
            }
            string what = m == Material.Copper ? "an alumina plant + electrolyser (aluminium stands in for copper)" : "an electrolysis cell (sodium stands in for lithium)";
            advice.Text += $" Or build {what}." + (needLine != null ? " " + needLine : "");
            advice.SecondaryLabel = buildLabel;
            advice.SecondaryAction = () => showBuild(build);
        }
    }
}
