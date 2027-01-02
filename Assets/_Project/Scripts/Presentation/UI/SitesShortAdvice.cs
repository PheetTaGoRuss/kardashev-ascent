using System;
using System.Collections.Generic;
using KardashevAscent.Presentation.Planet;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// NEXT STEP rule "sites short": building sites wait for a material the colony does not hold (<see cref="IConstructionReadout.ConstructionShortfall"/>).
    /// It names the material that is shortest against what the sites need and the next step toward it: mine it on the base tile; else go to the nearest known
    /// tile that has it and mine it there (the one-click "Go and mine", or the reach advice when robots cannot get there); once a far mine runs, keep a stock
    /// of it at the base so hauls bring it home; and, when the stand-in building is unlocked, a second button to build the refinery that makes aluminium for
    /// copper or sodium for lithium. Presentation only: it reads the public simulation API and runs commands the tile panel and the Operations window already run.
    /// </summary>
    public static class SitesShortAdvice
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
            if (m == Material.Copper && sim.Materials[Material.Aluminium] > 1e-9)
                advice.Text += $" Aluminium in stock stands in for {NextStepAdvisor.MassText(sim.Materials[Material.Aluminium] / StandIns.AluminiumPerCopperKg)} of copper on sites not yet paid.";
            DepositMap map = sim.Deposits;
            bool minable = Array.IndexOf(Materials.Mined, m) >= 0 && map != null && home >= 0;
            var far = new Far { Head = advice.Text, Sites = sites, Need = need, Have = have };
            if (minable)
                MiningStep(sim, home, m, name, select, advice, far);
            else
            {
                advice.Text += " It is refined, not mined.";
                advice.ButtonLabel = "Guide";
                advice.ButtonAction = () => GuideWindow.Open(Materials.Name(m));
                RefineStep(sim, m, need - have, advice);
            }
            if (m == Material.Copper && !far.Is && !CopperNearEnough(sim, home))
            {
                // copper cannot be brought home within the landing rule's charger chain: the aluminium route leads
                far.Is = true; far.Chargers = 0; far.Line = null;
                far.Where = $"more than {PlanetSimulation.LandingChargers} chargers away";
            }
            StandInStep(sim, home, select, m, need - have, showBuild, advice, far);
            return advice;
        }

        static IPlanetSimulation copperFor;
        static int copperHome = -1;
        static bool copperNear = true;

        /// <summary>Copper can be brought to the base within <see cref="PlanetSimulation.LandingChargers"/> chargers. Worked out once per colony (it can take about 2 s on Mars).</summary>
        static bool CopperNearEnough(IPlanetSimulation sim, int home)
        {
            if (ReferenceEquals(sim, copperFor) && home == copperHome) return copperNear;
            var real = sim as PlanetSimulation;
            copperNear = real == null || home < 0 || real.CanReachMetal(home, Material.Copper);
            copperFor = sim; copperHome = home;
            return copperNear;
        }

        /// <summary>
        /// The step for anything that waits on <paramref name="shortKg"/> of copper; the first rule that can succeed wins: (a) mine a known copper deposit that is in reach;
        /// (b) aluminium in stock covers it, so go ahead (<paramref name="proceed"/>: unpaid sites take aluminium); (c) the alumina plant and the electrolyser stand, so queue a
        /// batch; (d) build the missing refinery on the base, alumina plant first (or the Workshop it must touch); (e) survey for copper. Null when none applies.
        /// The text starts with a space; a null button means "under way: wait".
        /// </summary>
        public static NextStepAdvisor.Advice CopperStep(IPlanetSimulation sim, int home, double shortKg, Action<int> select, Action proceed, string proceedLabel)
            => WithAluminaStockpile(sim, CopperChain(sim, home, shortKg, select, proceed, proceedLabel));

        /// <summary>
        /// The alumina plant is wired and idle, the cell is missing and the last day had no brownout: queue alumina anyway (second button, or the main one when the
        /// step has none), so aluminium flows from the cell's first day.
        /// </summary>
        public static NextStepAdvisor.Advice WithAluminaStockpile(IPlanetSimulation sim, NextStepAdvisor.Advice a)
        {
            double day = sim.DayLengthHours > 0.0 ? sim.DayLengthHours : 24.0;
            if (sim.RefineryCount(PlanetSimulation.KindOf(BuildingType.AluminaPlant)) == 0 || sim.RefineryCount(PlanetSimulation.KindOf(BuildingType.Electrolyser)) > 0
                || sim.HoursSinceBrownout < day) return a;
            foreach (RefineProcess q in sim.RefineQueue) if (Refining.Of(q).Output == Material.Alumina) return a;
            foreach (RefineBatchRecord rb in sim.CaptureState().RefineBatches) if (Refining.Of(rb.Process).Output == Material.Alumina) return a;
            RefineProcess pick = default; bool found = false;
            foreach (RefineRecipe r in Refining.All)
                if (r.Output == Material.Alumina && sim.RefineBlocker(r.Process) == null) { pick = r.Process; found = true; break; }
            if (!found) return a;
            Action queue = () => sim.OrderRefine(pick);
            const string text = " Stockpile alumina for the cell meanwhile.";
            if (a == null) return new NextStepAdvisor.Advice { Text = text, ButtonLabel = "Queue alumina", ButtonAction = queue };
            if (a.ButtonAction == null) { a.Text += text; a.ButtonLabel = "Queue alumina"; a.ButtonAction = queue; }
            else if (a.SecondaryAction == null) { a.Text += text; a.SecondaryLabel = "Queue alumina"; a.SecondaryAction = queue; }
            return a;
        }

        static NextStepAdvisor.Advice CopperChain(IPlanetSimulation sim, int home, double shortKg, Action<int> select, Action proceed, string proceedLabel)
        {
            DepositMap map = sim.Deposits;
            if (map == null || home < 0) return null;
            // (a) mine it
            int at = map.IsKnown(home, Material.Copper) && map.GradeOf(home, Material.Copper) > 0.0 && !map.IsExhausted(home, Material.Copper) && sim.IsOpenGround(home)
                     ? home : Nearest(sim, home, Material.Copper).Tile;
            if (at >= 0 && !sim.IsMiningOrdered(at, Material.Copper) && sim.MiningBlocker(at, Material.Copper) == null)
            {
                ReachAdvice reach = at == home ? default : ReachAdviceCache.For(sim, at);
                if (at == home || reach.Kind == ReachKind.Nothing || reach.Kind == ReachKind.InReach)
                {
                    int t = at;
                    return new NextStepAdvisor.Advice
                    {
                        Text = $" Mine copper at tile {t}.", ButtonLabel = $"Mine copper at tile {t}",
                        ButtonAction = () => { if (!sim.IsMiningOrdered(t, Material.Copper)) sim.OrderMining(t, Material.Copper); if (t != home && sim.StockTarget(home, Material.Copper) <= 0.0) sim.SetStockTarget(home, Material.Copper, StockTargetKg(Material.Copper)); }
                    };
                }
            }
            bool plant = sim.RefineryCount(PlanetSimulation.KindOf(BuildingType.AluminaPlant)) > 0;
            bool cell = sim.RefineryCount(PlanetSimulation.KindOf(BuildingType.Electrolyser)) > 0;
            NextStepAdvisor.Advice wait = null;
            // (d) build the missing refinery
            if (!plant || !cell)
            {
                BuildingType type = !plant ? BuildingType.AluminaPlant : BuildingType.Electrolyser;
                string what = BuildingCatalog.NameOf(type).ToLowerInvariant();
                NextStepAdvisor.Advice standing = Standing(sim, type);
                if (standing != null && standing.ButtonAction != null) return standing;
                wait = standing;
                MaterialBill bill = sim.BillToBuild(type);
                if (wait == null && sim.KnowledgeBlocker(type) == null && bill != null)
                {
                    MaterialBill missing = bill.Minus(sim.Materials);
                    if (missing.IsEmpty)
                    {
                        for (int slot = 0; slot < sim.SlotCount(home); slot++)
                        {
                            if (sim.GetBuilding(home, slot) != BuildingType.None || !sim.CanPlace(type, home, slot) || sim.RefineryBlocker(type, home, slot) != null) continue;
                            int s = slot;
                            return new NextStepAdvisor.Advice { Text = $" Make aluminium instead: build the {what}.", ButtonLabel = $"Build {what}", ButtonAction = () => sim.PlaceRefinery(type, home, s) };
                        }
                        if (FindWorkshopSpot(sim, home, out int shopTile, out int shopSlot))
                            return new NextStepAdvisor.Advice { Text = $" No free slot for the {what} touches a Workshop: build another Robot Workshop.", ButtonLabel = "Build Workshop", ButtonAction = () => PresetAt(sim, BuildMode.Workshop, shopTile, shopSlot) };
                    }
                    else if (missing[Material.Copper] <= 1e-9 && missing[Material.Aluminium] <= 1e-9
                             && NextStepAdvisor.MissingAdvice(sim, home, missing, bill, select) is NextStepAdvisor.Advice other && other.ButtonAction != null && other.ButtonLabel != "Guide")
                        return new NextStepAdvisor.Advice { Text = $" The {what} comes first. {other.Text}", ButtonLabel = other.ButtonLabel, ButtonAction = other.ButtonAction };
                }
            }
            // (c) standing orders when no copper is mined, else queue a batch
            else if (NextStepAdvisor.MiningTile(sim, home, Material.Copper) < 0 && KeepAluminium(sim) is NextStepAdvisor.Advice keep)
                return keep;
            else
            {
                foreach (Material output in new[] { Material.Aluminium, Material.Alumina })
                    foreach (RefineRecipe r in Refining.All)
                    {
                        if (r.Output != output || wait != null) continue;
                        foreach (RefineProcess q in sim.RefineQueue)
                            if (q == r.Process) wait = new NextStepAdvisor.Advice { Text = $" An {NextStepAdvisor.Lower(output)} batch is queued: wait." };
                        if (wait != null || sim.RefineBlocker(r.Process) != null) continue;
                        RefineProcess p = r.Process;
                        return new NextStepAdvisor.Advice { Text = $" Make aluminium instead: queue {NextStepAdvisor.Lower(output)}.", ButtonLabel = $"Queue {NextStepAdvisor.Lower(output)}", ButtonAction = () => sim.OrderRefine(p) };
                    }
            }
            // a long wait: say how long, and offer a second refinery of the bottleneck kind only when the one there runs nearly all the time
            if (wait != null && plant && cell)
            {
                double missingAl = shortKg * StandIns.AluminiumPerCopperKg + RefineryReserve.AluminiumKg(sim) - sim.Materials[Material.Aluminium];
                wait.Text += RefineryLoad.AluminiumEta(sim, missingAl);
                if (missingAl > LongWaitDays * NextStepAdvisor.AluminiumPerDayKg(sim) && SecondRefinery(sim, home) is NextStepAdvisor.Advice second)
                    return new NextStepAdvisor.Advice { Text = wait.Text + second.Text, ButtonLabel = second.ButtonLabel, ButtonAction = second.ButtonAction };
            }
            // (b) aluminium in stock above the refinery reserve
            double alNeed = shortKg * StandIns.AluminiumPerCopperKg;
            if (proceed != null && alNeed > 0.0 && sim.Materials[Material.Aluminium] - RefineryReserve.AluminiumKg(sim) >= alNeed - 1e-9)
                return new NextStepAdvisor.Advice { Text = $" Aluminium in stock covers it ({NextStepAdvisor.MassText(alNeed)}): order it, the site takes aluminium.", ButtonLabel = proceedLabel, ButtonAction = proceed };
            // (e) survey: also while a batch runs (a few kg of aluminium a day), as long as no copper is being mined
            var look = new NextStepAdvisor.Advice { Text = "" };
            var far = new Far();
            if (wait == null || (wait.ButtonAction == null && NextStepAdvisor.MiningTile(sim, home, Material.Copper) < 0))
                SurveyStep(sim, home, Material.Copper, "copper", select, look, far);
            if (wait != null && far.Is && look.ButtonLabel != null && look.ButtonLabel.StartsWith("Go to tile"))
            {
                // the first of many chargers is no step toward this metal: the aluminium on its way comes long before
                if (far.Chargers >= ReachAdviceCache.FarChargers) wait.Text += $" The nearest likely copper needs {far.Chargers} chargers, so the aluminium comes first.";
                return wait;
            }
            if (wait != null)
                return look.ButtonAction != null && look.ButtonLabel != "Guide"
                    ? new NextStepAdvisor.Advice { Text = wait.Text + " Meanwhile look for copper to mine." + look.Text, ButtonLabel = look.ButtonLabel, ButtonAction = look.ButtonAction } : wait;
            return look.ButtonAction != null && look.ButtonLabel != "Guide" ? look : Recover(sim, home);
        }

        const double LongWaitDays = 10.0;   // [rule]

        /// <summary>The standing orders of a colony that lives on aluminium, kg (BalanceBot: <c>SetAutoRefine(AluminaFromRock, 80 per plant)</c>, <c>SetAutoRefine(Aluminium, 400)</c>) [rule].</summary>
        public const double KeepAluminiumKg = 400.0, KeepAluminaKgPerPlant = 80.0;

        /// <summary>One button for both standing orders, so every free cell makes aluminium instead of one ordered batch at a time. Null once both are set.</summary>
        static NextStepAdvisor.Advice KeepAluminium(IPlanetSimulation sim)
        {
            double alumina = KeepAluminaKgPerPlant * Math.Max(1, sim.RefineryCount(PlanetSimulation.KindOf(BuildingType.AluminaPlant)));
            if (sim.AutoRefineTarget(RefineProcess.SodiumFromSalt) > 0.0 && ForwardBacklogDays(sim, out _) > 0.0)
            {
                // the batteries' sodium first: both come from the same cells. The alumina plant is free meanwhile, so it runs on its own and no cell waits for alumina later
                if (sim.AutoRefineTarget(RefineProcess.AluminaFromRock) >= alumina - 1e-9) return null;
                return new NextStepAdvisor.Advice
                {
                    Text = $" Make aluminium instead: keep {NextStepAdvisor.MassText(alumina)} of alumina in stock, so the alumina plant runs on its own while the cells make sodium.",
                    ButtonLabel = "Keep alumina", ButtonAction = () => sim.SetAutoRefine(RefineProcess.AluminaFromRock, alumina)
                };
            }
            if (sim.AutoRefineTarget(RefineProcess.Aluminium) >= KeepAluminiumKg - 1e-9 && sim.AutoRefineTarget(RefineProcess.AluminaFromRock) >= alumina - 1e-9) return null;
            return new NextStepAdvisor.Advice
            {
                Text = $" Make aluminium instead: keep {NextStepAdvisor.MassText(KeepAluminiumKg)} of it and {NextStepAdvisor.MassText(alumina)} of alumina in stock, so the refineries run on their own.",
                ButtonLabel = "Keep aluminium",
                ButtonAction = () => { sim.SetAutoRefine(RefineProcess.AluminaFromRock, alumina); sim.SetAutoRefine(RefineProcess.Aluminium, KeepAluminiumKg); }
            };
        }

        static NextStepAdvisor.Advice SecondRefinery(IPlanetSimulation sim, int home)
        {
            // the electrolyser waits for the alumina plant unless there is alumina to feed it
            BuildingType type = sim.Materials[Material.Alumina] > 50.0 ? BuildingType.Electrolyser : BuildingType.AluminaPlant;
            if (!RefineryLoad.SecondJustified(sim, type)) return null;
            MaterialBill bill = sim.BillToBuild(type);
            if (bill == null || !bill.Minus(sim.Materials).IsEmpty) return null;
            string what = BuildingCatalog.NameOf(type).ToLowerInvariant();
            for (int slot = 0; slot < sim.SlotCount(home); slot++)
            {
                if (sim.GetBuilding(home, slot) != BuildingType.None || !sim.CanPlace(type, home, slot) || sim.RefineryBlocker(type, home, slot) != null) continue;
                int s = slot;
                return new NextStepAdvisor.Advice { Text = $" The {what} runs nearly all the time: a second one would help.", ButtonLabel = $"Build second {what}", ButtonAction = () => sim.PlaceRefinery(type, home, s) };
            }
            return null;
        }

        /// <summary>
        /// Battery yard sites short of lithium: which can still take sodium and what that needs. A part-paid site keeps lithium; when sodium covers a whole yard it can
        /// be ordered again (what was paid comes back). Null when none waits, or nothing can be pressed.
        /// </summary>
        public static NextStepAdvisor.Advice WaitingYards(IPlanetSimulation sim, Action<int> select)
        {
            int home = sim.BaseTileId, unpaid = 0, partPaid = 0;
            double owed = 0.0, whole = sim.BuildBill(BuildingType.Battery)?[Material.Lithium] ?? 0.0;
            foreach (BuildingRecord r in sim.CaptureState().Buildings)
            {
                if (r.Type != BuildingType.Battery || !r.UnderConstruction) continue;
                double li = sim.ConstructionRemainingAt(r.Tile, r.Slot)[Material.Lithium];
                if (li <= 1e-9) continue;
                owed += li;
                if (li >= whole - 1e-6) unpaid++;
                else partPaid++;
            }
            if (unpaid + partPaid == 0) return null;
            double yardNa = whole * StandIns.SodiumPerLithiumKg, haveNa = sim.Materials[Material.Sodium];
            int count = unpaid + partPaid;
            string text = $" {count} battery site{(count == 1 ? " waits" : "s wait")} for lithium ({NextStepAdvisor.MassText(owed)}).";
            if (unpaid > 0) text += $" {unpaid} unpaid can take sodium: {NextStepAdvisor.MassText(yardNa)} each, have {NextStepAdvisor.MassText(haveNa)}.";
            if (partPaid > 0) text += $" {partPaid} part-paid keep lithium.";
            double shortLi = unpaid > 0 ? Math.Max(0.0, unpaid * yardNa - haveNa) / StandIns.SodiumPerLithiumKg : owed;
            if (shortLi <= 1e-9) return new NextStepAdvisor.Advice { Text = text + " The sites switch to sodium: wait." };
            NextStepAdvisor.Advice step = LithiumStep(sim, home, shortLi, select, null, null);
            return step == null ? null : new NextStepAdvisor.Advice { Text = text + step.Text, ButtonLabel = step.ButtonLabel, ButtonAction = step.ButtonAction };
        }

        /// <summary>Copper is on its way: mined at a known tile, or aluminium (its stand-in) from a batch running or queued.</summary>
        static bool CopperArriving(IPlanetSimulation sim)
        {
            if (NextStepAdvisor.MiningTile(sim, sim.BaseTileId, Material.Copper) >= 0 || NextStepAdvisor.AluminiumPerDayKg(sim) > 0.0) return true;
            foreach (RefineProcess q in sim.RefineQueue)
                if (Refining.Of(q).Output == Material.Aluminium) return true;
            return false;
        }

        /// <summary>The step for a refinery that already stands, finished or as a site, but is not working: wire it, or wait. Null when none stands.</summary>
        static NextStepAdvisor.Advice Standing(IPlanetSimulation sim, BuildingType type)
        {
            if (!DeadEndPlan.Find(sim, type, out int tile, out int slot, out bool site)) return null;
            string what = BuildingCatalog.NameOf(type).ToLowerInvariant();
            if (site)
            {
                // a "wait" only when what the site owes is arriving; a site owing copper with none coming gets the recovery card (until the sim lets it take aluminium)
                double cu = sim.ConstructionRemainingAt(tile, slot)[Material.Copper] - sim.Materials[Material.Copper];
                if (cu <= 1e-9 || CopperArriving(sim)) return new NextStepAdvisor.Advice { Text = $" The {what} is being built: wait." };
                if (!DestructiveGuard.CanOffer(sim, tile, slot)) return null;
                int t = tile, sl = slot;
                return new NextStepAdvisor.Advice
                {
                    Text = $" The {what} site on tile {t} is stuck: owes copper ({NextStepAdvisor.MassText(cu)}), none coming. Cancelling it refunds what was paid.",
                    ButtonLabel = $"Cancel {what} site", ButtonAction = () => DestructiveGuard.CancelSite(sim, t, sl, true)
                };
            }
            if (sim.IsBuildingWired(tile, slot)) return new NextStepAdvisor.Advice { Text = $" The {what} on tile {tile} is not working: check it." };
            var wire = new NextStepAdvisor.Advice { Text = $" The {what} on tile {tile} isn't wired.", ButtonLabel = $"Wire the {what}" };
            wire.ButtonAction = () => { if (!sim.IsBuildingWired(tile, slot) && !sim.PlaceBuildingWire(tile, slot)) wire.Result = sim.WireProblem ?? "Could not wire it."; };
            return wire;
        }

        /// <summary>
        /// The first step that can succeed toward lithium: mine a known reachable deposit; the sodium route (build the electrolysis cell, survey or mine salt, queue a batch);
        /// place the step from the sodium in stock; survey for lithium. Null when none can. Text starts with a space.
        /// </summary>
        public static NextStepAdvisor.Advice LithiumStep(IPlanetSimulation sim, int home, double shortKg, Action<int> select, Action proceed, string proceedLabel)
        {
            DepositMap map = sim.Deposits;
            if (map == null || home < 0) return null;
            int at = map.IsKnown(home, Material.Lithium) && map.GradeOf(home, Material.Lithium) > 0.0 && !map.IsExhausted(home, Material.Lithium) && sim.IsOpenGround(home)
                     ? home : Nearest(sim, home, Material.Lithium).Tile;
            if (at >= 0 && !sim.IsMiningOrdered(at, Material.Lithium) && sim.MiningBlocker(at, Material.Lithium) == null)
            {
                ReachAdvice reach = at == home ? default : ReachAdviceCache.For(sim, at);
                if (at == home || reach.Kind == ReachKind.Nothing || reach.Kind == ReachKind.InReach)
                {
                    int t = at;
                    return new NextStepAdvisor.Advice
                    {
                        Text = $" Mine lithium at tile {t}.", ButtonLabel = $"Mine lithium at tile {t}",
                        ButtonAction = () => { if (!sim.IsMiningOrdered(t, Material.Lithium)) sim.OrderMining(t, Material.Lithium); if (t != home && sim.StockTarget(home, Material.Lithium) <= 0.0) sim.SetStockTarget(home, Material.Lithium, StockTargetKg(Material.Lithium)); }
                    };
                }
            }
            double naNeed = shortKg * StandIns.SodiumPerLithiumKg;
            NextStepAdvisor.Advice wait = null;
            if (sim.Materials[Material.Sodium] < naNeed - 1e-9)
            {
                // salt first: finding and mining it needs no cell
                SaltState salt = SaltSource(sim, home, out int saltTile, out _);
                double saltKg = StockTargetKg(Material.Salt);
                if (salt == SaltState.Unsurveyed && SaltSurvey(sim, home, select) is NextStepAdvisor.Advice look && look.ButtonAction != null && look.ButtonLabel != "Guide")
                    return new NextStepAdvisor.Advice { Text = " Make sodium instead." + look.Text, ButtonLabel = look.ButtonLabel, ButtonAction = look.ButtonAction };
                if (salt == SaltState.Minable && sim.Materials[Material.Salt] < naNeed * 3.0)
                    return new NextStepAdvisor.Advice { Text = $" Make sodium instead: mine salt on tile {saltTile}.", ButtonLabel = "Mine salt", ButtonAction = () => MineSalt(sim, home, saltTile, select, saltKg) };
                if (sim.RefineryCount(PlanetSimulation.KindOf(BuildingType.Electrolyser)) == 0)
                {
                    NextStepAdvisor.Advice standing = Standing(sim, BuildingType.Electrolyser);
                    if (standing != null && standing.ButtonAction != null) return standing;
                    wait = standing;
                    MaterialBill bill = sim.BillToBuild(BuildingType.Electrolyser);
                    if (standing == null && sim.KnowledgeBlocker(BuildingType.Electrolyser) == null && bill != null && bill.Minus(sim.Materials).IsEmpty)
                        for (int slot = 0; slot < sim.SlotCount(home); slot++)
                        {
                            if (sim.GetBuilding(home, slot) != BuildingType.None || !sim.CanPlace(BuildingType.Electrolyser, home, slot) || sim.RefineryBlocker(BuildingType.Electrolyser, home, slot) != null) continue;
                            int s = slot;
                            return new NextStepAdvisor.Advice { Text = " Make sodium instead: build the electrolysis cell.", ButtonLabel = "Build electrolysis cell", ButtonAction = () => sim.PlaceRefinery(BuildingType.Electrolyser, home, s) };
                        }
                }
                else
                {
                    foreach (RefineProcess q in sim.RefineQueue)
                        if (Refining.Of(q).Output == Material.Sodium) wait = new NextStepAdvisor.Advice { Text = " A sodium batch is queued: wait." };
                    foreach (RefineBatchRecord rb in sim.CaptureState().RefineBatches)
                        if (Refining.Of(rb.Process).Output == Material.Sodium) wait = new NextStepAdvisor.Advice { Text = " A sodium batch is running: wait." };
                    if (wait == null)
                        foreach (RefineProcess p in new[] { RefineProcess.SodiumFromSalt, RefineProcess.SodiumFromRock })
                        {
                            if (sim.RefineBlocker(p) != null) continue;
                            RefineProcess pick = p;
                            return new NextStepAdvisor.Advice { Text = " Make sodium instead: queue a batch.", ButtonLabel = "Queue sodium", ButtonAction = () => sim.OrderRefine(pick) };
                        }
                }
            }
            else if (proceed != null)
                return new NextStepAdvisor.Advice { Text = $" Sodium in stock covers it ({NextStepAdvisor.MassText(naNeed)}): order it, the site takes sodium.", ButtonLabel = proceedLabel, ButtonAction = proceed };
            if (wait != null) return wait;
            var survey = new NextStepAdvisor.Advice { Text = "" };
            SurveyStep(sim, home, Material.Lithium, "lithium", select, survey, new Far());
            return survey.ButtonAction != null && survey.ButtonLabel != "Guide" ? survey : null;
        }

        // a salvage destroys something the player built: the first press only asks
        static (IPlanetSimulation Sim, int Tile, int Slot) confirming;

        /// <summary>The last resort when no copper can be had: cancel a site or salvage a building to pay for the next missing refinery (<see cref="DeadEndPlan"/>).</summary>
        static NextStepAdvisor.Advice Recover(IPlanetSimulation sim, int home)
        {
            for (int s = 0; s < sim.SlotCount(home); s++)
                if (sim.IsSalvageOrdered(home, s))
                    return new NextStepAdvisor.Advice { Text = " A building is being salvaged for its metal: wait." };
            DeadEndPlan.Plan p = DeadEndPlan.For(sim);
            if (p == null) return null;
            string name = BuildingCatalog.NameOf(p.Type).ToLowerInvariant(), target = BuildingCatalog.NameOf(p.For).ToLowerInvariant();
            string gain = $"recovers {NextStepAdvisor.MassText(p.CopperKg)} copper (or its aluminium), {(p.Enough ? "enough" : "a first part")} for the {target}";
            int tile = p.Tile, slot = p.Slot;
            if (!DestructiveGuard.CanOffer(sim, tile, slot)) return null;
            if (p.Cancel)
                return new NextStepAdvisor.Advice
                {
                    Text = $" No copper to be had. Cancelling the {name} site on tile {tile} {gain}.",
                    ButtonLabel = $"Cancel {name} site",
                    ButtonAction = () => DestructiveGuard.CancelSite(sim, tile, slot, true)
                };
            if (confirming.Sim == sim && confirming.Tile == tile && confirming.Slot == slot)
                return new NextStepAdvisor.Advice
                {
                    Text = $" Salvaging destroys the unwired {name} on tile {tile}; it {gain}. Confirm?",
                    ButtonLabel = "Confirm salvage", ButtonAction = () => { confirming = default; DestructiveGuard.Salvage(sim, tile, slot); },
                    SecondaryLabel = "Keep it", SecondaryAction = () => confirming = default
                };
            return new NextStepAdvisor.Advice
            {
                Text = $" No copper to be had. Salvaging the unwired {name} on tile {tile} {gain}.",
                ButtonLabel = $"Salvage {name}…", ButtonAction = () => confirming = (sim, tile, slot)
            };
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
                string line = outOfReach ? ReachAdviceCache.Line(sim, reach) : null;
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
                    ReachAdviceCache.WirePlan wire = ReachAdviceCache.PlanWire(sim, reach.Tile);
                    advice.ButtonLabel = wire.Label;
                    advice.ButtonAction = wire.Action;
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
                string line = ReachAdviceCache.Line(sim, reach);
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
                    ReachAdviceCache.WirePlan wire = ReachAdviceCache.PlanWire(sim, reach.Tile);
                    advice.ButtonLabel = wire.Label;
                    advice.ButtonAction = wire.Action;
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
            public int Sites;
            public double Need, Have;   // of the short material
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

        enum SaltState { Ordered, Minable, Blocked, Unsurveyed, None }

        /// <summary>
        /// Where salt can come from now: a mine order that exists; else the base tile or the nearest known salt tile that has no <c>MiningBlocker</c> and that robots can reach;
        /// else the first known one that is blocked; else none is known (on this world, or not yet surveyed).
        /// </summary>
        static SaltState SaltSource(IPlanetSimulation sim, int home, out int tile, out string why)
        {
            tile = -1; why = null;
            DepositMap map = sim.Deposits;
            if (map == null || home < 0) return SaltState.Unsurveyed;
            tile = NextStepAdvisor.MiningTile(sim, home, Material.Salt);
            if (tile >= 0) return SaltState.Ordered;
            bool atHome = map.IsKnown(home, Material.Salt) && map.GradeOf(home, Material.Salt) > 0.0 && !map.IsExhausted(home, Material.Salt) && sim.IsOpenGround(home);
            int blocked = -1; string blockedWhy = null;
            foreach (int t in new[] { atHome ? home : -1, Nearest(sim, home, Material.Salt).Tile })
            {
                if (t < 0) continue;
                string stop = sim.MiningBlocker(t, Material.Salt);
                if (stop == null && t != home)
                {
                    ReachAdvice reach = ReachAdviceCache.For(sim, t);
                    if (reach.Kind != ReachKind.Nothing && reach.Kind != ReachKind.InReach) stop = "Robots cannot reach it yet.";
                }
                if (stop == null) { tile = t; return SaltState.Minable; }
                if (blocked < 0) { blocked = t; blockedWhy = stop; }
            }
            if (blocked >= 0) { tile = blocked; why = blockedWhy; return SaltState.Blocked; }
            return WorldHas(sim, Material.Salt) ? SaltState.Unsurveyed : SaltState.None;
        }

        /// <summary>Order salt mining on the tile; a far mine also gets a base stock, so hauls bring the salt to the cell.</summary>
        static void MineSalt(IPlanetSimulation sim, int home, int tile, Action<int> select, double kg)
        {
            if (tile != home) select?.Invoke(tile);
            if (!sim.IsMiningOrdered(tile, Material.Salt)) sim.OrderMining(tile, Material.Salt);
            if (tile != home && sim.StockTarget(home, Material.Salt) <= 0.0) sim.SetStockTarget(home, Material.Salt, Math.Max(StockTargetKg(Material.Salt), kg));
        }

        /// <summary>
        /// What the sodium cell needs, read from the recipes and blockers (<c>Refining.Of</c>, <c>RefineryBlocker</c>): its input (salt, else rock), where that comes from, and a free slot
        /// that touches the Workshop. The first missing input comes back as a button (label and action); null when none is missing. Unlocks are not repeated here: the caller has checked them.
        /// </summary>
        static string CellNeeds(IPlanetSimulation sim, int home, Action<int> select, double sodiumKg, out string label, out Action action, out string brief)
        {
            label = null; action = null; brief = null;
            RefineRecipe salt = Refining.Of(RefineProcess.SodiumFromSalt), rock = Refining.Of(RefineProcess.SodiumFromRock);
            double saltNeed = Math.Max(sodiumKg, salt.OutputKg) * salt.InputKg / salt.OutputKg;
            double saltHave = sim.Materials[Material.Salt];
            var parts = new List<string>();
            if (saltHave >= saltNeed - 1e-9)
                parts.Add($"Salt: need {NextStepAdvisor.MassText(saltNeed)}, have {NextStepAdvisor.MassText(saltHave)}.");
            else
            {
                string line = $"Salt: need {NextStepAdvisor.MassText(saltNeed)}, have {NextStepAdvisor.MassText(saltHave)}";
                brief = line;
                DepositMap map = sim.Deposits;
                bool known = map != null && home >= 0;
                int at = -1;
                if (known && map.IsKnown(home, Material.Salt) && map.GradeOf(home, Material.Salt) > 0.0 && !map.IsExhausted(home, Material.Salt) && sim.IsOpenGround(home)) at = home;
                else if (known) at = Nearest(sim, home, Material.Salt).Tile;
                if (at >= 0)
                {
                    int t = at;
                    if (sim.IsMiningOrdered(t, Material.Salt)) { line += $"; salt is being mined on tile {t}."; brief += "; salt is being mined."; }
                    else if (sim.MiningBlocker(t, Material.Salt) != null) { line += $"; salt is on tile {t} ({sim.MiningBlocker(t, Material.Salt)})"; brief += $"; salt is on tile {t}, blocked."; }
                    else if (t == home) { line += "; there is salt on your tile."; brief += "; mine salt on your tile."; label = "Mine salt"; action = () => { if (!sim.IsMiningOrdered(t, Material.Salt)) sim.OrderMining(t, Material.Salt); }; }
                    else { line += $"; the nearest known salt is tile {t}."; brief += $"; nearest salt is tile {t}."; label = "Go and mine salt"; action = () => { select?.Invoke(t); if (!sim.IsMiningOrdered(t, Material.Salt)) sim.OrderMining(t, Material.Salt); }; }
                }
                else
                {
                    bool worldSalt = WorldHas(sim, Material.Salt);
                    brief = worldSalt ? brief + "; survey for salt."
                        : $"No salt on this world: sodium from rock, need {NextStepAdvisor.MassText(rock.InputKg)} per batch, have {NextStepAdvisor.MassText(sim.Materials[Material.Rock])}.";
                    line += worldSalt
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
            StandInStepFull(sim, home, select, m, shortKg, showBuild, advice, far);
            if (m == Material.Lithium && far.Is && showBuild != null && sim.WorkshopCount > 0 && sim.KnowledgeBlocker(BuildingType.Electrolyser) == null)
                LithiumCard(sim, home, select, showBuild, shortKg, advice, far);
        }

        /// <summary>With the stand-in's refinery standing, a "Go to tile N" that is only the first of many chargers toward the ore is no step: no button rather than a dead end.</summary>
        public static void DropFarGoTo(NextStepAdvisor.Advice advice, int chargers)
        {
            if (chargers < ReachAdviceCache.FarChargers) return;
            if (advice.ButtonLabel != null && advice.ButtonLabel.StartsWith("Go to tile")) { advice.ButtonLabel = null; advice.ButtonAction = null; }
            if (advice.SecondaryLabel != null && advice.SecondaryLabel.StartsWith("Go to tile")) { advice.SecondaryLabel = null; advice.SecondaryAction = null; }
        }

        static void DropFarGoTo(NextStepAdvisor.Advice advice, Far far) { if (far.Is) DropFarGoTo(advice, far.Chargers); }

        /// <summary>The whole stand-in advice as one long text (it becomes the tooltip of the trimmed lithium card).</summary>
        static void StandInStepFull(IPlanetSimulation sim, int home, Action<int> select, Material m, double shortKg, Action<BuildingType> showBuild, NextStepAdvisor.Advice advice, Far far)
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
                if (!next.HasValue && sim.RefineryCount(PlanetSimulation.KindOf(t)) == 0 && !DeadEndPlan.Find(sim, t, out _, out _, out _))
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
                DropFarGoTo(advice, far);
                if (needLine != null) advice.Text += " " + needLine;
                if (m == Material.Lithium && sim.Materials[standIn] < wholeNeed - 1e-9)
                {
                    string needs = CellNeeds(sim, home, select, wholeNeed, out string preLabel, out Action preAction, out _);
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
                    string needs = CellNeeds(sim, home, select, Math.Max(StandInNeed(sim, m, standIn, -1, -1, out _), shortKg * StandIns.SodiumPerLithiumKg), out string preLabel, out Action preAction, out _);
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

        // ---- the trimmed lithium card and the sodium backlog rule ----

        /// <summary>Days of sodium backlog above which the card asks for another Workshop and cell ([rule]: a slow recipe, not a physical figure).</summary>
        public const double BacklogDays = 60.0;

        /// <summary>The sodium the waiting sites still need against what the cells can make: the numbers behind the backlog line (and the DevDriver <c>backlog</c> command).</summary>
        public sealed class BacklogInfo
        {
            /// <summary>Sum of <c>StandInNeedKg</c> over the sites waiting on lithium, kg.</summary>
            public double NeedKg;
            public double HaveKg;
            /// <summary>One cell's output, kg per hour: <c>OutputKg / Hours</c> of the recipe it would run.</summary>
            public double KgPerHourPerCell;
            public int Cells;
            public RefineProcess Process;
            public double Days;
            public double MissingKg => Math.Max(0.0, NeedKg - HaveKg);
        }

        /// <summary>
        /// need = sum of <c>StandInNeedKg(tile, slot, Sodium)</c> over sites waiting on lithium, minus sodium in stock; rate = <c>Refining.Of(process).OutputKg / Hours</c> times
        /// <c>RefineryCount(Electrolyser)</c>, where the process is SodiumFromSalt when its <c>RefineBlocker</c> is null, salt is in stock, or salt is being mined or can be mined now, else SodiumFromRock;
        /// days = need / rate / 24 (0 with nothing missing, infinity with no cell).
        /// </summary>
        public static BacklogInfo SodiumBacklog(IPlanetSimulation sim)
        {
            if (sim == null) return null;
            double need = Math.Max(0.0, StandInNeed(sim, Material.Lithium, Material.Sodium, -1, -1, out _));
            SaltState source = SaltSource(sim, sim.BaseTileId, out _, out _);
            bool salt = sim.RefineBlocker(RefineProcess.SodiumFromSalt) == null || sim.Materials[Material.Salt] > 1e-9
                        || source == SaltState.Ordered || source == SaltState.Minable;
            RefineProcess process = salt ? RefineProcess.SodiumFromSalt : RefineProcess.SodiumFromRock;
            RefineRecipe r = Refining.Of(process);
            int cells = sim.RefineryCount(RefineryKind.Electrolyser);
            var info = new BacklogInfo
            {
                NeedKg = need, HaveKg = sim.Materials[Material.Sodium], Cells = cells, Process = process,
                KgPerHourPerCell = r.Hours > 0.0 ? r.OutputKg / r.Hours : 0.0
            };
            double rate = info.KgPerHourPerCell * cells;
            info.Days = info.MissingKg <= 1e-9 ? 0.0 : rate > 0.0 ? info.MissingKg / rate / 24.0 : double.PositiveInfinity;
            return info;
        }

        /// <summary>
        /// The lithium card with the stand-in path on, cut to two lines: "N sites wait for lithium (need X)" and the single current step with its numbers, one button.
        /// The long text the stand-in step built (reach, batch, sodium, salt, rock) moves to the tooltip. Steps, first missing one wins: build the cell; its inputs (salt, else rock);
        /// salt that can be mined while none is ordered; a salt batch for an idle cell; the backlog (more than <see cref="BacklogDays"/>); the running or queued batch; queue a batch (rock only when no salt can be had).
        /// </summary>
        static void LithiumCard(IPlanetSimulation sim, int home, Action<int> select, Action<BuildingType> showBuild, double shortKg, NextStepAdvisor.Advice advice, Far far)
        {
            string full = advice.Text;
            string line1 = $"{far.Sites} site{(far.Sites == 1 ? "" : "s")} wait{(far.Sites == 1 ? "s" : "")} for lithium (need {NextStepAdvisor.MassText(far.Need)}).";
            string prefix = far.None ? "No lithium on this world: make sodium."
                : far.Chargers >= ReachAdviceCache.FarChargers ? $"Lithium is {far.Chargers} chargers away: make sodium."
                : "Lithium is out of reach: make sodium.";
            BuildingType cellType = BuildingType.Electrolyser;
            string cellLabel = "Build " + BuildingCatalog.NameOf(cellType).ToLowerInvariant();
            BacklogInfo b = SodiumBacklog(sim);
            string sod = $"Sodium: need {b.NeedKg:#,0.#} kg, have {b.HaveKg:#,0.#} kg";
            string step = prefix, label = null, tip = full;
            Action action = null;
            if (b.Cells == 0 && Standing(sim, cellType) is NextStepAdvisor.Advice stood)
            {
                step += stood.Text;
                label = stood.ButtonLabel; action = stood.ButtonAction;
            }
            else if (b.Cells == 0)
            {
                step += (b.NeedKg > 1e-9 ? $" {sod}." : "") + " Build an electrolysis cell.";
                label = cellLabel; action = () => showBuild(cellType);
            }
            else if (b.NeedKg <= 1e-9)
            {
                // nothing to say beyond the prefix
            }
            else if (b.HaveKg >= b.NeedKg - 1e-9)
                step += $" {sod}: enough, the sites switch to it.";
            else
            {
                double left = -1.0;
                foreach (RefineBatchRecord rb in sim.CaptureState().RefineBatches)
                {
                    RefineRecipe br = Refining.Of(rb.Process);
                    if (br.Output != Material.Sodium) continue;
                    double h = Math.Max(0.0, br.Hours - rb.DoneHours);
                    if (left < 0.0 || h < left) left = h;
                }
                bool queued = false;
                foreach (RefineProcess q in sim.RefineQueue)
                    if (Refining.Of(q).Output == Material.Sodium) queued = true;
                SaltState salt = SaltSource(sim, home, out int saltTile, out string saltWhy);
                RefineProcess? queueable = null;
                if (sim.RefineBlocker(RefineProcess.SodiumFromSalt) == null) queueable = RefineProcess.SodiumFromSalt;
                else if (salt != SaltState.Ordered && salt != SaltState.Minable && sim.RefineBlocker(RefineProcess.SodiumFromRock) == null) queueable = RefineProcess.SodiumFromRock;
                double wholeKg = Math.Max(b.NeedKg, shortKg * StandIns.SodiumPerLithiumKg);
                string needs = CellNeeds(sim, home, select, wholeKg, out string inLabel, out Action inAction, out string brief);
                if (needs != null) tip += " " + needs;
                RefineRecipe saltRecipe = Refining.Of(RefineProcess.SodiumFromSalt);
                double saltNeed = Math.Max(b.MissingKg, saltRecipe.OutputKg) * saltRecipe.InputKg / saltRecipe.OutputKg;
                bool saltShort = sim.Materials[Material.Salt] < saltNeed - 1e-9;
                bool saltSaid = false;
                if (salt == SaltState.Minable && saltShort)
                {
                    // salt that can be mined now comes before the backlog, the batch and the queue: without it only the slow rock recipe runs
                    bool here = saltTile == home;
                    step += $" {sod}. " + (here ? "Mine salt on your tile." : $"Nearest salt is tile {saltTile}.");
                    label = here ? "Mine salt" : "Go and mine salt";
                    action = () => MineSalt(sim, home, saltTile, select, saltNeed);
                    saltSaid = true;
                }
                else if (salt == SaltState.Unsurveyed && saltShort && SaltSurvey(sim, home, select) is NextStepAdvisor.Advice look && look.ButtonAction != null)
                {
                    // no salt is known yet: surveying for it comes before the slow rock recipe, and the button does it
                    step += $" {sod}.{look.Text}";
                    label = look.ButtonLabel; action = look.ButtonAction;
                    saltSaid = true;
                }
                else if (left < 0.0 && !queued && !queueable.HasValue)
                {
                    if (salt != SaltState.Ordered)
                    {
                        step += " " + (brief ?? sim.RefineBlocker(RefineProcess.SodiumFromSalt) ?? sod + ".");
                        label = inLabel; action = inAction;
                    }
                    else if (saltTile != home && sim.StockTarget(home, Material.Salt) <= 0.0)
                    {
                        step += $" {sod}; salt is mined on tile {saltTile}: keep a stock at the base.";
                        label = "Keep salt at base"; action = () => MineSalt(sim, home, saltTile, null, saltNeed);
                    }
                    else
                        step += $" {sod}; salt is being mined on tile {saltTile}: wait.";
                    saltSaid = true;
                }
                else if (b.Days > BacklogDays && RoomForAnotherCell(sim, b.Cells) && !(left < 0.0 && !queued && queueable == RefineProcess.SodiumFromSalt))   // an idle cell with salt in stock is queued first
                {
                    // the backlog wins over "batch running / queued", and says both
                    string status = left >= 0.0 ? $"{sod}; batch running, {DaysLeft(left)}. " : queued ? $"{sod}; batch queued. " : "";
                    string days = b.Days > 999.0 ? ">999" : b.Days.ToString("0");
                    string cellsText = $"{b.Cells} cell{(b.Cells == 1 ? "" : "s")}";
                    string head = status.Length > 0 ? $"Backlog {days} days with {cellsText}:" : $"Sodium backlog: {days} days with {cellsText}.";
                    RefineRecipe rr = Refining.Of(b.Process);
                    tip += $" Backlog: need {b.NeedKg:#,0.#} kg minus {b.HaveKg:#,0.#} kg in stock; {rr.Name} makes {rr.OutputKg:0.#} kg in {rr.Hours:0.#} h per cell ({b.KgPerHourPerCell:0.###} kg/h), {cellsText}.";
                    if (WorkshopWithoutCell(sim, out int wt, out int ws, true))
                    {
                        step = status + head + (status.Length > 0 ? " build an electrolysis cell touching the new Workshop." : " Build an electrolysis cell touching the new Workshop.");
                        label = cellLabel; action = () => PlaceCellNextTo(sim, wt, ws, advice);
                    }
                    else if (FindWorkshopSpot(sim, home, out int shopTile, out int shopSlot))
                    {
                        step = status + head + (status.Length > 0 ? " build another Robot Workshop and an electrolysis cell touching it." : " Build another Robot Workshop and an electrolysis cell touching it.");
                        label = "Build Workshop"; action = () => PresetAt(sim, BuildMode.Workshop, shopTile, shopSlot);
                    }
                    else
                    {
                        ReachAdviceCache.WirePlan wire = WireForWorkshop(sim, home);
                        step = status + head + (wire != null ? " No powered tile has room for another Workshop and cell. " + wire.Line
                            : " No room for another Workshop and cell: no powered tile has the free slots, and no wire can be ordered to a tile next to the grid that has them.");
                        label = wire?.Label; action = wire?.Action;
                    }
                }
                else if (left >= 0.0)
                    step += $" {sod}; batch running, {DaysLeft(left)}.";
                else if (queued)
                    step += $" {sod}; batch queued.";
                else
                {
                    RefineProcess go = queueable.Value;
                    step += $" {sod}; queue a batch.";
                    label = "Queue sodium"; action = () => sim.OrderRefine(go);
                }
                if (!saltSaid && saltShort)
                {
                    if (salt == SaltState.Blocked) step += $" Salt on tile {saltTile} is blocked: {saltWhy}";
                    else if (salt == SaltState.Unsurveyed) step += SaltSurvey(sim, home, select).Text;   // here: under way, or nothing to press
                }
            }
            advice.Text = line1 + "\n" + step;
            advice.Tooltip = tip;
            advice.ButtonLabel = label; advice.ButtonAction = action;
            advice.SecondaryLabel = null; advice.SecondaryAction = null;
        }


        // ---- the sodium plan (r25: copy the replay bot's SodiumRule) ----

        /// <summary>Sodium kept in stock by the first cell, kg (BalanceBot SodiumRule: <c>SetAutoRefine(SodiumFromSalt, 200)</c>).</summary>
        public const double PlanSodiumKg = 200.0;
        /// <summary>Salt kept at the base by the first cell, kg (BalanceBot: <c>SetStockTarget(home, Salt, 600)</c>).</summary>
        public const double PlanSaltKg = 600.0;
        /// <summary>Extra cells (beyond the first) the backlog rule may ask for (BalanceBot: <c>naExtra &lt; 6</c>), and the sodium target's cap, kg.</summary>
        public const int PlanExtraCells = 6;
        /// <summary>
        /// The same after milestone 2 ([rule] TBD), and only while every cell standing runs a batch. Six held the colonies at seven cells from 10,000 to 20,000 h while up to 1.9 GWh a day of sun was thrown
        /// away for want of batteries. 24 was no better, and without the busy test a dark colony with few robots built cells it could not run (balance-findings 2027-01-02).
        /// </summary>
        public const int PlanExtraCellsLate = 12;
        /// <summary>Extra cells the plan counts with at this milestone.</summary>
        public static int ExtraCells(IPlanetSimulation sim) => sim.MilestonesReached >= 2 ? PlanExtraCellsLate : PlanExtraCells;

        /// <summary>One more cell may be asked for: under the limit, and past the early limit only while every cell standing runs a batch.</summary>
        public static bool RoomForAnotherCell(IPlanetSimulation sim, int cells)
        {
            if (cells - 1 < PlanExtraCells) return true;
            if (cells - 1 >= ExtraCells(sim)) return false;
            int busy = 0;
            foreach (RefineBatchRecord b in sim.CaptureState().RefineBatches)
                if (Refining.Of(b.Process).Module == RefineryKind.Electrolyser) busy++;
            return busy >= cells;
        }
        public const double PlanSodiumMaxKg = 2000.0;

        /// <summary>
        /// Lithium is out of reach: under 50 kg in stock, no lithium mine ordered, and either the world has none or the nearest known deposit cannot be reached
        /// (BalanceBot SodiumRule: <c>liStuck</c>, there after 10 days; an unsurveyed world is not "stuck").
        /// </summary>
        public static bool LithiumOutOfReach(IPlanetSimulation sim, int home)
        {
            if (sim.Materials[Material.Lithium] >= 50.0 || NextStepAdvisor.MiningTile(sim, home, Material.Lithium) >= 0) return false;
            if (!WorldHas(sim, Material.Lithium)) return true;
            var near = Nearest(sim, home, Material.Lithium);
            return near.Tile >= 0 && Unreachable(ReachAdviceCache.For(sim, near.Tile));
        }

        /// <summary>
        /// The sodium backlog looking forward (r28): what the waiting sites owe, plus the sodium of the battery yards still missing for the night the card names
        /// (<see cref="NextStepAdvisor.NightGoalWh"/>, less the capacity built and on order), minus the stock, over the cells' rate. Out: the yards still missing.
        /// The waiting sites alone never passed <see cref="BacklogDays"/> with two cells, so no third was asked for while the night stayed short.
        /// </summary>
        public static double ForwardBacklogDays(IPlanetSimulation sim, out int missingYards)
        {
            missingYards = 0;
            BacklogInfo b = SodiumBacklog(sim);
            int sites = BuildingsUnderConstruction(sim, BuildingType.Battery);
            double unit = sim.BatteryUnitWh;
            double shortWh = NextStepAdvisor.NightGoalWh(sim) - sim.BatteryCapacityWh - sites * unit;
            if (unit > 0.0 && shortWh > 0.0) missingYards = (int)Math.Ceiling(shortWh / unit);
            double yardNa = (sim.BuildBill(BuildingType.Battery)?[Material.Lithium] ?? 0.0) * StandIns.SodiumPerLithiumKg;
            double kg = b.NeedKg + missingYards * yardNa - b.HaveKg;
            double rate = b.KgPerHourPerCell * b.Cells;
            return kg <= 1e-9 ? 0.0 : rate > 0.0 ? kg / rate / 24.0 : double.PositiveInfinity;
        }

        /// <summary>
        /// The electrolysis cells' work ahead, days: the sodium (<see cref="ForwardBacklogDays"/>) and, for a colony with no copper mine, the aluminium that wires the panels still missing for the next
        /// milestone. The same cells make both, so sodium alone said "enough cells" while every panel waited for metal. The aluminium counts only while no Workshop is being built: one pair at a time.
        /// </summary>
        public static double CellBacklogDays(IPlanetSimulation sim, int home, int cells, bool livesOnAluminium, out double sodiumDays, out int missingYards)
        {
            sodiumDays = ForwardBacklogDays(sim, out missingYards);
            return livesOnAluminium && BuildingsUnderConstruction(sim, BuildingType.Workshop) == 0 ? sodiumDays + AluminiumBacklogDays(sim, home, cells) : sodiumDays;
        }

        static double AluminiumBacklogDays(IPlanetSimulation sim, int home, int cells)
        {
            double each = NextStepAdvisor.PanelDayAverageW(sim, home);
            if (!(each > 0.0) || cells <= 0) return 0.0;
            double panels = Math.Max(0.0, (Simulation.Civilization.Kardashev.PowerForMilestone(sim.MilestonesReached + 1, sim.TypeITargetW) - sim.DayAveragePowerW) / each);
            double kg = panels * (sim.BuildBill(BuildingType.SolarPanel)?[Material.Copper] ?? 0.0) * StandIns.AluminiumPerCopperKg - sim.Materials[Material.Aluminium];
            RefineRecipe smelt = Refining.Of(RefineProcess.Aluminium);
            return Math.Max(0.0, kg) / smelt.OutputKg * smelt.Hours / cells / 24.0;
        }

        /// <summary>
        /// The sodium worth keeping, kg: what the waiting sites owe, the yards still missing for the night and one yard to spare, rounded up to whole 200 kg steps and never below
        /// <see cref="PlanSodiumKg"/> [rule]. The cells that make sodium also make aluminium, so a target far above this holds back a colony that lives on aluminium.
        /// </summary>
        public static double SodiumWorthKeepingKg(IPlanetSimulation sim)
        {
            ForwardBacklogDays(sim, out int yards);
            double yardNa = (sim.BuildBill(BuildingType.Battery)?[Material.Lithium] ?? 0.0) * StandIns.SodiumPerLithiumKg;
            double kg = SodiumBacklog(sim).NeedKg + (yards + 1) * yardNa;
            return Math.Max(PlanSodiumKg, Math.Ceiling(kg / PlanSodiumKg - 1e-9) * PlanSodiumKg);
        }

        static int BuildingsUnderConstruction(IPlanetSimulation sim, BuildingType type)
        {
            int n = 0;
            foreach (BuildingRecord r in sim.CaptureState().Buildings)
                if (r.Type == type && r.UnderConstruction) n++;
            return n;
        }

        /// <summary>
        /// The sodium plan where batteries need the stand-in (lithium out of reach), as the replay bot plays it (BalanceBot.cs SodiumRule, lines ~631-674): a Workshop and electrolysis cell at home
        /// as soon as sodium is unlocked; then auto-refine sodium from salt to keep <see cref="PlanSodiumKg"/>, and a salt stock of <see cref="PlanSaltKg"/> at the base; then, while the backlog
        /// tops <see cref="BacklogDays"/> and <see cref="RoomForAnotherCell"/>, one more Workshop and cell, each extra raising the sodium target by 200 kg (to 2,000) and the salt
        /// target to 600 x (1 + extras). One card, one button. Null when none applies.
        /// </summary>
        public static NextStepAdvisor.Advice SodiumPlan(IPlanetSimulation sim, int home, Action<int> select, Action<BuildingType> showBuild)
        {
            if (home < 0 || sim.MilestonesReached < RobotTech.UnlockMilestone(Material.Sodium) || sim.WorkshopCount == 0) return null;
            if (!LithiumOutOfReach(sim, home)) return null;
            BuildingType cellType = BuildingType.Electrolyser;
            int cells = sim.RefineryCount(PlanetSimulation.KindOf(cellType));
            NextStepAdvisor.Advice card = null;
            if (cells == 0)
            {
                NextStepAdvisor.Advice standing = Standing(sim, cellType);
                if (standing != null)
                {
                    if (standing.ButtonAction == null) return null;   // being built: wait
                    standing.Text = " No lithium in reach: batteries run on sodium." + standing.Text;
                    card = standing;
                }
                else if (showBuild != null)
                    card = new NextStepAdvisor.Advice
                    {
                        Text = "No lithium in reach: batteries run on sodium. Build an electrolysis cell next to the Workshop to make it.",
                        ButtonLabel = "Build electrolysis cell", ButtonAction = () => showBuild(cellType)
                    };
            }
            else
            {
                int extras = Math.Min(cells - 1, ExtraCells(sim));
                double planNa = Math.Min(PlanSodiumMaxKg, PlanSodiumKg * (1 + extras)), wantSalt = PlanSaltKg * (1 + extras);
                double keeps = sim.AutoRefineTarget(RefineProcess.SodiumFromSalt);
                bool livesOnAluminium = NextStepAdvisor.MiningTile(sim, home, Material.Copper) < 0;
                double wantNa = livesOnAluminium ? Math.Min(planNa, SodiumWorthKeepingKg(sim)) : planNa;
                if (livesOnAluminium && keeps > wantNa + 1e-9 && sim.Materials[Material.Sodium] >= wantNa)
                    card = new NextStepAdvisor.Advice
                    {
                        Text = $"{NextStepAdvisor.MassText(sim.Materials[Material.Sodium])} of sodium is enough for the batteries still to build. Keep {NextStepAdvisor.MassText(wantNa)} instead of {NextStepAdvisor.MassText(keeps)}, so the cells make aluminium.",
                        ButtonLabel = "Keep less sodium", ButtonAction = () => sim.SetAutoRefine(RefineProcess.SodiumFromSalt, wantNa)
                    };
                else if (keeps < wantNa - 1e-9)
                    card = new NextStepAdvisor.Advice
                    {
                        Text = $"No lithium in reach: keep {NextStepAdvisor.MassText(wantNa)} of sodium in stock so the cell{(cells == 1 ? "" : "s")} run{(cells == 1 ? "s" : "")} on their own.",
                        ButtonLabel = "Keep sodium", ButtonAction = () => sim.SetAutoRefine(RefineProcess.SodiumFromSalt, wantNa)
                    };
                else if (SaltOutOfReach(sim, home) && sim.AutoRefineTarget(RefineProcess.SodiumFromRock) < wantNa - 1e-9)
                    card = new NextStepAdvisor.Advice
                    {
                        Text = $"No lithium or salt in reach: make sodium from rock instead, slowly. Keep {NextStepAdvisor.MassText(wantNa)} in stock.",
                        ButtonLabel = "Sodium from rock", ButtonAction = () => sim.SetAutoRefine(RefineProcess.SodiumFromRock, wantNa)
                    };
                else if (sim.StockTarget(home, Material.Salt) < wantSalt - 1e-9 && !SaltOutOfReach(sim, home))
                {
                    SaltState salt = SaltSource(sim, home, out int saltTile, out _);
                    if (salt == SaltState.Ordered || salt == SaltState.Minable)
                        card = new NextStepAdvisor.Advice
                        {
                            Text = $"No lithium in reach: keep {NextStepAdvisor.MassText(wantSalt)} of salt at the base for the cell{(cells == 1 ? "" : "s")}.",
                            ButtonLabel = "Keep salt",
                            ButtonAction = () =>
                            {
                                sim.SetStockTarget(home, Material.Salt, wantSalt);
                                if (saltTile >= 0 && !sim.IsMiningOrdered(saltTile, Material.Salt)) sim.OrderMining(saltTile, Material.Salt);
                            }
                        };
                    else if (salt == SaltState.Unsurveyed && SaltSurvey(sim, home, select) is NextStepAdvisor.Advice look && look.ButtonAction != null)
                        card = new NextStepAdvisor.Advice { Text = "No lithium in reach: batteries run on sodium." + look.Text, ButtonLabel = look.ButtonLabel, ButtonAction = look.ButtonAction };
                }
                else if (ForwardBacklogDays(sim, out _) is double na && na > BacklogDays
                    && LanderCellAdvice.Step(sim, home, $"Sodium backlog: {(na > 999.0 ? ">999" : na.ToString("0"))} days.") is NextStepAdvisor.Advice lander)
                    card = lander;
                else if (RoomForAnotherCell(sim, cells) && CellBacklogDays(sim, home, cells, livesOnAluminium, out double sodiumDays, out int yards) is double backlog && backlog > BacklogDays)
                {
                    bool sodiumAlone = sodiumDays > BacklogDays;
                    double shown = sodiumAlone ? sodiumDays : backlog;
                    string days = shown > 999.0 ? ">999" : shown.ToString("0");
                    string head = $"{(sodiumAlone ? "Sodium" : "Sodium and aluminium")} backlog: {days} days with {cells} cell{(cells == 1 ? "" : "s")}" + (yards > 0 ? $", {yards} battery yard{(yards == 1 ? "" : "s")} still to build for the night." : ".");
                    var more = new NextStepAdvisor.Advice { Text = head };
                    if (WorkshopWithoutCell(sim, out int wt, out int ws, true))
                    {
                        more.Text += " Build an electrolysis cell touching the new Workshop.";
                        more.ButtonLabel = "Build " + BuildingCatalog.NameOf(cellType).ToLowerInvariant(); more.ButtonAction = () => PlaceCellNextTo(sim, wt, ws, more);
                    }
                    else if (livesOnAluminium && FindWorkshopSpot(sim, home, out _, out _) && LineBeforeWorkshops(sim, home) is ReachAdviceCache.WirePlan line)
                    {
                        more.Text += " There is no metal to wire another Workshop: run the power line to the next tile first, or the Workshops take every aluminium batch. " + line.Line;
                        PressLine(sim, home, select, more, line);
                    }
                    else if (FindWorkshopSpot(sim, home, out int shopTile, out int shopSlot))
                    {
                        more.Text += " Build another Robot Workshop and an electrolysis cell touching it.";
                        more.ButtonLabel = "Build Workshop"; more.ButtonAction = () => PresetAt(sim, BuildMode.Workshop, shopTile, shopSlot);
                    }
                    else
                    {
                        ReachAdviceCache.WirePlan wire = WireForWorkshop(sim, home);
                        if (wire == null) return null;
                        more.Text += " No powered tile has room for another Workshop and cell. " + wire.Line;
                        PressLine(sim, home, select, more, wire);
                    }
                    card = more;
                }
            }
            if (card != null) card.PlanCard = true;
            return card;
        }

        /// <summary>
        /// The step that finds salt: survey the base tile when salt is really there (the yes/no ground truth, as for every survey advice), else the nearest unsurveyed tile that
        /// holds it, with the usual reach, cores and "wait" cases. The text starts with a space; the button is null when there is nothing to press.
        /// </summary>
        static NextStepAdvisor.Advice SaltSurvey(IPlanetSimulation sim, int home, Action<int> select)
        {
            var step = new NextStepAdvisor.Advice { Text = "" };
            DepositMap map = sim.Deposits;
            if (map != null && home >= 0 && !map.IsSurveyed(home) && map.GradeOf(home, Material.Salt) > 0.0 && PendingCoresTile(sim, home) != home)
            {
                if (sim.IsSurveyOrdered(home)) step.Text = " Surveying your tile for salt: wait.";
                else
                {
                    step.Text = $" Survey tile {home} (your base) for salt.";
                    step.ButtonLabel = $"Survey tile {home}";
                    step.ButtonAction = () => { if (!sim.IsSurveyOrdered(home)) sim.OrderSurvey(home); };
                }
                return step;
            }
            SurveyStep(sim, home, Material.Salt, "salt", select, step, new Far());
            return step;
        }

        /// <summary>No salt can be mined and the nearest tile likely to hold it needs a chain of chargers or has no route: rock is the only sodium source now.</summary>
        static bool SaltOutOfReach(IPlanetSimulation sim, int home)
        {
            SaltState salt = SaltSource(sim, home, out int tile, out _);
            if (salt == SaltState.None) return true;
            if (salt == SaltState.Ordered || salt == SaltState.Minable) return false;
            if (salt == SaltState.Unsurveyed)
            {
                DepositMap map = sim.Deposits;
                if (map == null || (!map.IsSurveyed(home) && map.GradeOf(home, Material.Salt) > 0.0)) return false;
                tile = Candidate(sim, home, Material.Salt).Tile;
            }
            return tile >= 0 && tile != home && Unreachable(ReachAdviceCache.For(sim, tile));
        }

        static string DaysLeft(double hours)
        {
            int d = (int)Math.Ceiling(hours / 24.0 - 1e-9);
            return d <= 0 ? "under a day left" : d == 1 ? "1 day left" : $"{d} days left";
        }

        static List<(int Tile, int Slot)> BuildingsOf(IPlanetSimulation sim, BuildingType type)
        {
            var list = new List<(int Tile, int Slot)>();
            foreach (BuildingRecord r in sim.CaptureState().Buildings)
                if (r.Type == type) list.Add((r.Tile, r.Slot));
            return list;
        }

        static HexSphere siteSphere;
        static int siteRings;
        static readonly Dictionary<int, TileSite> siteCache = new Dictionary<int, TileSite>();

        static TileSite SiteAt(IPlanetSimulation sim, int tile)
        {
            if (sim.Sphere == null || tile < 0) return null;
            if (!ReferenceEquals(siteSphere, sim.Sphere) || siteRings != sim.SiteRings)
            {
                siteCache.Clear();
                siteSphere = sim.Sphere; siteRings = sim.SiteRings;
            }
            if (!siteCache.TryGetValue(tile, out TileSite site))
                siteCache[tile] = site = TileSite.Create(sim.Sphere, tile, sim.SiteRings);
            return site;
        }

        /// <summary>The rule <c>RefineryBlocker</c> uses (a slot within 1.25 spacings), here against one named footprint.</summary>
        static bool Touching(TileSite site, IList<int> a, IList<int> b)
        {
            double reach = site.Spacing * 1.25;
            foreach (int x in a)
                foreach (int y in b)
                    if (System.Numerics.Vector2.Distance(site.SlotOffset(x), site.SlotOffset(y)) <= reach)
                        return true;
            return false;
        }

        static bool Overlap(IList<int> a, IList<int> b)
        {
            foreach (int x in a)
                if (b.Contains(x)) return true;
            return false;
        }

        /// <summary>True when a second (or later) Workshop stands, or is planned, with no electrolysis cell touching it; its tile and slot come back. With <paramref name="withRoom"/> only one that
        /// still has a free slot for a cell counts: a boxed-in first Workshop must not hide the others (KI-54: the card then asked for a new Workshop every time, 29 for 10 cells).</summary>
        public static bool WorkshopWithoutCell(IPlanetSimulation sim, out int tile, out int slot, bool withRoom = false)
        {
            tile = slot = -1;
            var shops = BuildingsOf(sim, BuildingType.Workshop);
            if (shops.Count < 2) return false;
            var cells = BuildingsOf(sim, BuildingType.Electrolyser);
            foreach (var w in shops)
            {
                TileSite site = SiteAt(sim, w.Tile);
                if (site == null) continue;
                List<int> wf = sim.FootprintFor(BuildingType.Workshop, w.Tile, w.Slot);
                bool has = false;
                foreach (var c in cells)
                    if (c.Tile == w.Tile && Touching(site, wf, sim.FootprintFor(BuildingType.Electrolyser, c.Tile, c.Slot))) { has = true; break; }
                if (!has && (!withRoom || CellSlotNextTo(sim, w.Tile, w.Slot) >= 0)) { tile = w.Tile; slot = w.Slot; return true; }
            }
            return false;
        }

        /// <summary>Select the tile, switch the placer to the mode and select the slot (the placer preset the other build buttons use).</summary>
        static void PresetAt(IPlanetSimulation sim, BuildMode mode, int tile, int slot)
        {
            var picker = UnityEngine.Object.FindFirstObjectByType<TilePicker>();
            var placer = UnityEngine.Object.FindFirstObjectByType<PanelPlacer>();
            var site = UnityEngine.Object.FindFirstObjectByType<SiteView>();
            if (picker != null) picker.Select(tile);
            if (placer != null) placer.Mode = mode;
            if (site != null && site.Site != null) site.SetSelected(slot);
        }

        /// <summary>The first slot of the Workshop's tile where a cell can be placed now touching it, or -1.</summary>
        static int CellSlotNextTo(IPlanetSimulation sim, int wTile, int wSlot)
        {
            TileSite site = SiteAt(sim, wTile);
            List<int> wf = sim.FootprintFor(BuildingType.Workshop, wTile, wSlot);
            for (int c = 0; site != null && c < sim.SlotCount(wTile); c++)
            {
                if (sim.GetBuilding(wTile, c) != BuildingType.None || !sim.CanPlace(BuildingType.Electrolyser, wTile, c) || sim.RefineryBlocker(BuildingType.Electrolyser, wTile, c) != null) continue;
                List<int> cf = sim.FootprintFor(BuildingType.Electrolyser, wTile, c);
                if (!Overlap(cf, wf) && Touching(site, wf, cf)) return c;
            }
            return -1;
        }

        static void PlaceCellNextTo(IPlanetSimulation sim, int wTile, int wSlot, NextStepAdvisor.Advice advice)
        {
            int c = CellSlotNextTo(sim, wTile, wSlot);
            if (c >= 0)
                PresetAt(sim, BuildMode.Electrolyser, wTile, c);
            else if (advice != null)
                advice.Result = $"No free slot touches the Workshop on tile {wTile}.";
        }

        /// <summary>The base tile first, then the nearest powered tile (searched outward, at most 8 tiles and 400 visited): the first tile with a Workshop slot that leaves a free cell slot touching it.</summary>
        static bool FindWorkshopSpot(IPlanetSimulation sim, int home, out int tile, out int slot)
        {
            tile = slot = -1;
            foreach (int t in Around(sim, home))
                if (sim.IsPowered(t) && BestWorkshopSlot(sim, t, true, out slot)) { tile = t; return true; }
            slot = -1;
            return false;
        }

        /// <summary>
        /// No powered tile has room: the wire step toward a tile next to the grid that would have room once powered (one whose wire is being built comes first, so a second one is not ordered),
        /// or null when there is none.
        /// </summary>
        static ReachAdviceCache.WirePlan WireForWorkshop(IPlanetSimulation sim, int home)
        {
            ReachAdviceCache.WirePlan first = null;
            foreach (int t in Around(sim, home))
            {
                if (sim.IsPowered(t) || !NextToGrid(sim, t) || !BestWorkshopSlot(sim, t, false, out _)) continue;
                ReachAdviceCache.WirePlan plan = ReachAdviceCache.PlanWire(sim, t);
                if (plan.Building) return plan;
                if (first == null && plan.Label != null) first = plan;
            }
            return first;
        }

        /// <summary>
        /// The line to the next tile, when it comes before another Workshop: the base is the only powered tile and the stock can't pay a Workshop's wiring. A site switches to aluminium only
        /// when the stock covers its whole bill, so a line of 50 kg or more never gets its metal while Workshops of 20 kg wait beside it (Mars 2027-01-02: it waited 1,500 to 2,500 h).
        /// </summary>
        static ReachAdviceCache.WirePlan LineBeforeWorkshops(IPlanetSimulation sim, int home)
        {
            MaterialBill owed = sim.BillToBuild(BuildingType.Workshop)?.Minus(sim.Materials);
            if (owed == null || (owed[Material.Copper] <= 1e-9 && owed[Material.Aluminium] <= 1e-9)) return null;
            foreach (int n in sim.Sphere.Neighbors[home]) if (sim.IsPowered(n)) return null;
            return WireForWorkshop(sim, home);
        }

        /// <summary>The line's own button; once it is ordered and waits for copper, the copper step, which is what moves it.</summary>
        static void PressLine(IPlanetSimulation sim, int home, Action<int> select, NextStepAdvisor.Advice card, ReachAdviceCache.WirePlan line)
        {
            card.ButtonLabel = line.Label; card.ButtonAction = line.Action;
            double owed = LineCopperShortKg(sim);
            if (card.ButtonAction != null || owed <= 1e-9 || !(CopperStep(sim, home, owed, select, null, null) is NextStepAdvisor.Advice metal)) return;
            card.Text += metal.Text;
            card.ButtonLabel = metal.ButtonLabel; card.ButtonAction = metal.ButtonAction;
        }

        /// <summary>Copper the power lines being built still owe beyond the stock, kg.</summary>
        static double LineCopperShortKg(IPlanetSimulation sim)
        {
            double owed = 0.0;
            foreach (BuildingRecord r in sim.CaptureState().Buildings)
                if (r.Type == BuildingType.PowerLine && r.UnderConstruction) owed += sim.ConstructionRemainingAt(r.Tile, r.Slot)[Material.Copper];
            return Math.Max(0.0, owed - sim.Materials[Material.Copper]);
        }

        static bool NextToGrid(IPlanetSimulation sim, int tile)
        {
            foreach (int n in sim.Sphere.Neighbors[tile])
                if (sim.IsPowered(n)) return true;
            return false;
        }

        /// <summary>The tiles outward from the base, nearest first (at most 8 tiles out and 400 tiles).</summary>
        static IEnumerable<int> Around(IPlanetSimulation sim, int home)
        {
            if (home < 0 || sim.Sphere == null) yield break;
            var seen = new HashSet<int> { home };
            var queue = new Queue<(int Tile, int Depth)>();
            queue.Enqueue((home, 0));
            int visited = 0;
            while (queue.Count > 0 && visited < 400)
            {
                var (t, depth) = queue.Dequeue();
                visited++;
                yield return t;
                if (depth >= 8) continue;
                var near = new List<int>(sim.Sphere.Neighbors[t]);
                near.Sort();
                foreach (int n in near)
                    if (seen.Add(n)) queue.Enqueue((n, depth + 1));
            }
        }

        static bool FreeSlots(IPlanetSimulation sim, int tile, List<int> footprint)
        {
            foreach (int s in footprint)
                if (sim.GetBuilding(tile, s) != BuildingType.None) return false;
            return true;
        }

        /// <summary>
        /// The Workshop slot of the tile with the most free cell footprints touching it (a tie goes to the lower slot); false with no room for both. The cell's room is judged by free slots,
        /// because <c>CanPlace</c> refuses a cell until a Workshop touches it. With <paramref name="powered"/> false the tile is judged as it would be once wired (free open land).
        /// </summary>
        static bool BestWorkshopSlot(IPlanetSimulation sim, int tile, bool powered, out int best)
        {
            best = -1;
            TileSite site = SiteAt(sim, tile);
            if (site == null || !Terrains.IsBuildableLand(sim.GetTile(tile).Terrain) || !sim.IsOpenGround(tile)) return false;
            var cellFoot = new List<List<int>>();
            for (int c = 0; c < sim.SlotCount(tile); c++)
            {
                List<int> cf = sim.FootprintFor(BuildingType.Electrolyser, tile, c);
                if (FreeSlots(sim, tile, cf)) cellFoot.Add(cf);
            }
            int bestCount = 0;
            for (int s = 0; s < sim.SlotCount(tile); s++)
            {
                List<int> wf = sim.FootprintFor(BuildingType.Workshop, tile, s);
                if (!FreeSlots(sim, tile, wf) || (powered && !sim.CanPlace(BuildingType.Workshop, tile, s))) continue;
                int count = 0;
                foreach (List<int> cf in cellFoot)
                    if (!Overlap(cf, wf) && Touching(site, wf, cf)) count++;
                if (count > bestCount) { bestCount = count; best = s; }
            }
            return best >= 0;
        }
    }
}
