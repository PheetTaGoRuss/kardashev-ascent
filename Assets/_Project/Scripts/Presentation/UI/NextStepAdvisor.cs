using KardashevAscent.Simulation.Energy;
using System;
using System.Collections.Generic;
using System.Linq;
using KardashevAscent.Simulation.Civilization;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;
using KardashevAscent.Simulation.Solar;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// The "NEXT STEP" card of the hint box: the first rule that applies to the colony right now, as one line and at most one button
    /// that runs an action the game already has (the tile panel's Survey and Mine buttons, the Guide, selecting the base tile). It sends
    /// no new commands. Presentation only; it reads the public simulation API. The hint box asks it at most once per game hour or when
    /// the selection changes (see <see cref="HintsView"/>), never every frame.
    /// Rules, in order: (S0) a brownout now (storage or panels), (S1) buildings not wired, (S2) orders that can't start, (S3) a building site no load can reach, (S3d) the sodium plan where lithium is out of reach (a cell at home, then 200 kg sodium and 600 kg salt targets, more cells while the backlog tops 60 days; see <see cref="SitesShortAdvice.SodiumPlan"/>; ahead of S3b and the panel advice, but with panels first before M1 when a panel can be built now), (S3b) sites short of a material (see <see cref="SitesShortAdvice"/>; it silences S4 and the panel and battery advice while it applies), (S4) a day of mostly wasted solar before the milestone is met; then (a) robots idle and the home ground not surveyed, (b) robots idle and an ore there to mine, (c) a solar panel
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
            /// <summary>An optional second, smaller button (for example "Not now"); the hint box shows it only when both are set.</summary>
            public string SecondaryLabel;
            public Action SecondaryAction;
            /// <summary>Set by a button action to say what happened (a refused wire); the hint box shows it once under the line.</summary>
            public string Result;
            /// <summary>Optional longer detail for the card's hover tooltip (the short line stays on the card).</summary>
            public string Tooltip;
            /// <summary>Rule 11 (more panels toward the milestone): it applies whenever the milestone is not met, so a lower line may take its place under the card.</summary>
            /// <summary>The sodium-plan card (S3d): it leads the milestone card's own steps, like the other stall cards.</summary>
            internal bool PlanCard;
            internal bool MorePanels;
        }

        // RULE PRIORITY, first match wins (Evaluate, then MilestoneCard or EvaluateRules):
        //  1. Brownout now: the brownout line alone (Storage or Solar).
        //  After milestone 1, with no brownout now:
        //  2. A building is unwired and can be wired here: Wire (outranks the milestone card).
        //  3. Milestone card:
        //     3a. battery capacity under a night at the target x 1.15: batteries (waiting yard sites and their sodium route, else a yard or its material);
        //     3a'. else, with demand short of the target, a power line too thin for its panels (ThinLineStep): its high-voltage upgrade, its copper, or one slot for its post;
        //     3b. else a brownout within the last day: Storage;
        //     3c. demand short of the target and 3a/3b gave nothing: panels: no powered slot takes one = a power line to a tile with room (and its copper),
        //         else their material's step, else Solar panel (only with a real spot);
        //     3d. colony growing: say so (the button below stays);
        //     3e. else the EvaluateRules line below, under the milestone header.
        //     3f. under 3d or a card with no step, when the line below would be rule 11 (more panels) or nothing: a charger near work that robots keep driving away from
        //         to charge (3 % of robot time or more over 30 days), with Build charger, or the power line first. When rule 11's panel button can succeed now, rule 11
        //         stays the main line and button and the charger is the second ("Also: ..."); else the charger takes the main slot. Never before milestone 1.
        //     A material step that would offer only a Guide is no step: the card goes on to the next rule.
        //     Material steps: copper = mine, wire or build the missing refinery, queue aluminium, spend aluminium above the refinery reserve, survey, cancel or salvage.
        //     lithium = mine, survey or mine salt, wire or build the cell, queue sodium, use sodium in stock, survey.
        //     A refinery that stands, finished or as a site, is never built twice.
        //  EvaluateRules (alone before milestone 1):
        //  4. Brownout line.  5. Stalls: unwired; orders that cannot start (one more robot first); unreachable sites; sites short of a material; wasted solar.
        //  6. Robot needed, only when work waits and every robot is busy.  7. Idle robots: finish or order the base survey.  8. Idle robots: mine what the next panel lacks.
        //  9. Next panel's missing material.  10. Measure the latitude.  11. More panels.
        //  After any of these: a surplus note (rules 6-11 only), and a power line waiting for copper is explained, with Cancel as the second button.
        /// <summary>The advice for this colony, or null when there is nothing to say (all ten milestones reached, no simulation).</summary>
        /// <param name="select">Selects a tile in the world (null when there is no picker).</param>
        /// <param name="showStorage">Switches the build bar to the Storage category (null when there is no placer).</param>
        /// <param name="showSolar">Switches the build bar to the Solar category (null when there is no placer).</param>
        /// <param name="buildPanels">Selects the base tile and its first free slot with the Solar panel build mode on (null when there is no placer).</param>
        /// <param name="showWorkshop">Switches the build bar to the Workshop mode (null when there is no placer).</param>
        /// <param name="measureLatitude">Does what V does on a selected base slot: selects the base tile and a slot and opens the sky view (null when there is no site view).</param>
        /// <param name="showBuild">Selects the base tile and a free slot with that building's build mode on (the refinery of a stand-in; null when there is no placer).</param>
        public static Advice Evaluate(IPlanetSimulation sim, int selectedTile, Action<int> select, Action showStorage = null, Action showSolar = null, Action measureLatitude = null,
                                      Action buildPanels = null, Action showWorkshop = null, Action<BuildingType> showBuild = null)
        {
            if (sim == null)
                return null;
            RefineryLoad.Note(sim);
            double keptShort = RefineryReserve.ShortCopperKg(sim, BuildingType.SolarPanel);
            Action allPanels = buildPanels;
            if (keptShort > 0.0) buildPanels = null;   // one more panel would eat the refinery's metal
            // a button only where it can succeed
            if (!FreeSpot(sim, BuildingType.SolarPanel, out _, out _)) buildPanels = allPanels = null;
            if (!FreeSpot(sim, BuildingType.Battery, out _, out _)) showStorage = null;
            Advice a = EvaluateRules(sim, selectedTile, select, showStorage, showSolar, measureLatitude, buildPanels, showWorkshop, showBuild, out bool afterStall);
            if (a != null && a.PlanCard)
                return WithLineCancel(sim, a);   // S3d leads; only S0-S3 come before it, and they returned first
            if (!BrownoutNow(sim) && sim.MilestonesReached >= 1 && sim.MilestonesReached < 10)
                return UnwiredAdvice(sim) is Advice wireFirst && wireFirst.ButtonLabel != "Grid" ? WithLineCancel(sim, wireFirst) : WithLineCancel(sim, MilestoneCard(sim, a, showStorage, allPanels, select));
            if (!afterStall)
                return WithLineCancel(sim, a);   // a brownout or a stall comes alone
            // Too much of a mined material: the main line when nothing else applies, else one note line under the main line (its button stays the main line's).
            Advice surplus = SurplusAdvice(sim, sim.BaseTileId, sim.BillToBuild(BuildingType.SolarPanel));
            if (surplus == null)
                return WithLineCancel(sim, a);
            if (a == null)
                return surplus;
            a.Text += "\n" + surplus.Text;
            return WithLineCancel(sim, a);
        }

        /// <summary>What the colony's demand takes over a night (half a day), Wh.</summary>
        public static double NightNeedWh(IPlanetSimulation sim) => sim.DemandTargetW * (sim.DayLengthHours > 0.0 ? sim.DayLengthHours : 24.0) / 2.0;

        public const double NightMargin = 1.15;   // [rule]

        /// <summary>The battery capacity to aim for: a night at the demand the colony is heading for (its target, or the next milestone's if higher), with a margin.</summary>
        public static double NightGoalWh(IPlanetSimulation sim)
        {
            double goal = sim.DemandTargetW;
            if (sim.MilestonesReached < 10) goal = Math.Max(goal, Kardashev.PowerForMilestone(sim.MilestonesReached + 1, sim.TypeITargetW));
            return goal * (sim.DayLengthHours > 0.0 ? sim.DayLengthHours : 24.0) / 2.0 * NightMargin;
        }

        /// <summary>The battery step when the capacity is short of the goal: the waiting yard sites first, else a new yard or its missing material. Null when neither can be pressed.</summary>
        /// <summary>Days within which a battery yard must be payable for batteries to lead the milestone card.</summary>
        public const double YardPayableDays = 5.0;

        public static Advice NightStep(IPlanetSimulation sim, string head, Advice other, Action showStorage, Action<int> selectTile, out Advice supply)
        {
            supply = null;
            if (sim.BatteryCapacityWh >= NightGoalWh(sim)) return null;
            string why = $" Batteries hold {sim.BatteryCapacityWh / 1e6:0} MWh; a night at the target needs about {NightGoalWh(sim) / 1e6:0} MWh.";
            if (!YardPayableSoon(sim, out double shortLi, out double days))
            {
                // batteries can't be paid soon: panels lead, and the card names the supply step that would pay a yard
                supply = YardSupply(sim, shortLi, days, selectTile);
                return null;
            }
            if (SitesShortAdvice.WaitingYards(sim, selectTile) is Advice yards)
            {
                yards.Text = head + why + yards.Text;
                return yards.ButtonAction != null ? yards : null;
            }
            if (StuckOnMaterial(sim, BuildingType.Battery, "Batteries", head + why, other, selectTile) is Advice stuck)
            {
                if (stuck.ButtonAction != null || !CanBuildNow(sim, BuildingType.SolarPanel)) return stuck;
                // the battery's material is on its way and the stock pays for a panel: panels lead, the wait is the second line
                supply = new Advice { Text = (stuck.Text.StartsWith(head) ? stuck.Text.Substring(head.Length) : stuck.Text).Trim() };
                return null;
            }
            if (showStorage != null && CanBuildNow(sim, BuildingType.Battery))
                return new Advice { Text = head + why + " Build battery yards.", ButtonLabel = "Storage", ButtonAction = showStorage };
            return null;
        }

        /// <summary>
        /// True when one battery yard's lithium can be paid within <see cref="YardPayableDays"/>: from lithium in stock, sodium in stock (the stand-in) or sodium batches
        /// already running or queued. Sites that already wait take first call on it. Out: the lithium still short, and days to cover it at the present sodium rate (or
        /// infinity when no sodium is being made).
        /// </summary>
        public static bool YardPayableSoon(IPlanetSimulation sim, out double shortLi, out double days)
        {
            double yard = sim.BuildBill(BuildingType.Battery)?[Material.Lithium] ?? 0.0, owed = 0.0;
            foreach (BuildingRecord r in sim.CaptureState().Buildings)
                if (r.Type == BuildingType.Battery && r.UnderConstruction) owed += sim.ConstructionRemainingAt(r.Tile, r.Slot)[Material.Lithium];
            double ratio = StandIns.SodiumPerLithiumKg > 0.0 ? StandIns.SodiumPerLithiumKg : 1.0;
            double have = sim.Materials[Material.Lithium] + sim.Materials[Material.Sodium] / ratio;
            shortLi = Math.Max(0.0, (owed > 1e-9 ? owed : yard) - have);
            if (shortLi <= 1e-9) { days = 0.0; return true; }
            double rate = SodiumPerDayKg(sim) / ratio;
            days = rate > 0.0 ? shortLi / rate : double.PositiveInfinity;
            return days <= YardPayableDays;
        }

        /// <summary>Sodium the batches running and queued make per day, kg (a queued batch counts at the rate it will run).</summary>
        public static double SodiumPerDayKg(IPlanetSimulation sim)
        {
            double day = sim.DayLengthHours > 0.0 ? sim.DayLengthHours : 24.0, kg = 0.0;
            bool running = false;
            foreach (RefineBatchRecord rb in sim.CaptureState().RefineBatches)
            {
                RefineRecipe r = Refining.Of(rb.Process);
                if (r.Output == Material.Sodium && r.Hours > 0.0) { kg += r.OutputKg / r.Hours * day; running = true; }
            }
            if (!running)
                foreach (RefineProcess q in sim.RefineQueue)
                {
                    RefineRecipe r = Refining.Of(q);
                    if (r.Output == Material.Sodium && r.Hours > 0.0) { kg = r.OutputKg / r.Hours * day; break; }
                }
            return kg;
        }

        /// <summary>The step that would pay a battery yard (mine salt, queue sodium, another cell when the cells are busy), with an ETA. Null when there is none.</summary>
        static Advice YardSupply(IPlanetSimulation sim, double shortLi, double days, Action<int> selectTile)
        {
            string eta = double.IsPositiveInfinity(days) ? " No sodium is being made." : $" Sodium for a yard in about {Math.Ceiling(days):0} days.";
            string lead = $"Battery yards wait for supply ({MassText(shortLi)} lithium or its sodium).{eta}";
            if (sim.RefineryCount(PlanetSimulation.KindOf(BuildingType.Electrolyser)) > 0 && RefineryLoad.SecondJustified(sim, BuildingType.Electrolyser))
                return new Advice { Text = lead + " The electrolysis cell is busy: build another." };
            Advice step = SitesShortAdvice.LithiumStep(sim, sim.BaseTileId, shortLi, selectTile, null, null);
            if (step == null) return new Advice { Text = lead };
            return new Advice { Text = lead + step.Text, ButtonLabel = step.ButtonLabel, ButtonAction = step.ButtonAction };
        }

        /// <summary>The battery supply step rides along with the card: second line, and its button when the card has a free slot.</summary>
        static Advice WithSupply(Advice card, Advice supply)
        {
            if (card == null || supply == null) return card;
            card.Text += "\n" + supply.Text;
            if (supply.ButtonAction == null) return card;
            if (card.ButtonAction == null) { card.ButtonLabel = supply.ButtonLabel; card.ButtonAction = supply.ButtonAction; }
            else if (card.SecondaryAction == null) { card.SecondaryLabel = supply.ButtonLabel; card.SecondaryAction = supply.ButtonAction; }
            return card;
        }

        /// <summary>Aluminium the batches running now make per day, kg.</summary>
        public static double AluminiumPerDayKg(IPlanetSimulation sim)
        {
            double day = sim.DayLengthHours > 0.0 ? sim.DayLengthHours : 24.0, kg = 0.0;
            foreach (RefineBatchRecord rb in sim.CaptureState().RefineBatches)
            {
                RefineRecipe r = Refining.Of(rb.Process);
                if (r.Output == Material.Aluminium && r.Hours > 0.0) kg += r.OutputKg / r.Hours * day;
            }
            return kg;
        }

        static string LineWait(IPlanetSimulation sim, int tile, int slot, int to, double owed)
        {
            double al = owed * StandIns.AluminiumPerCopperKg, rate = AluminiumPerDayKg(sim);
            string supply = rate > 0.0 ? $"aluminium arrives at {MassText(rate)}/day" : "no aluminium batch is running";
            supply += RefineryLoad.AluminiumEta(sim, al - sim.Materials[Material.Aluminium]).TrimEnd('.');
            string held = RefineryReserve.AluminiumKg(sim) > 0.0 ? " The aluminium in stock is held for the refineries." : "";
            int far = to == tile ? tile : to;
            string powers = null;
            for (int s = 0; s < sim.SlotCount(far) && powers == null; s++)
            {
                BuildingType t = sim.GetBuilding(far, s);
                if (t != BuildingType.None && t != BuildingType.PowerLine) powers = BuildingCatalog.NameOf(t).ToLowerInvariant();
            }
            string use = powers != null ? $"It would connect the {powers} there." : "Nothing stands at its far end yet.";
            return $"The power line to tile {to} waits for {MassText(owed)} copper or ≈{MassText(al)} aluminium; {supply}.{held} {use}";
        }

        /// <summary>A power line site that waits for copper nobody can bring gets a second button to cancel it (never the only one).</summary>
        static Advice WithLineCancel(IPlanetSimulation sim, Advice a)
        {
            if (a == null) return a;
            foreach (BuildingRecord r in sim.CaptureState().Buildings)
            {
                if (r.Type != BuildingType.PowerLine || !r.UnderConstruction) continue;
                double owed = sim.ConstructionRemainingAt(r.Tile, r.Slot)[Material.Copper];
                if (owed <= 1e-9 || owed <= sim.Materials[Material.Copper]) continue;
                int tile = r.Tile, slot = r.Slot, to = tile;
                foreach (var w in sim.WireLinks())
                    if (!w.Built && (w.From == tile || w.To == tile)) { to = w.From == tile ? w.To : w.From; break; }
                a.Text += "\n" + LineWait(sim, tile, slot, to, owed);
                if (a.ButtonAction != null && a.SecondaryAction == null && !CopperComing(sim) && DestructiveGuard.CanOffer(sim, tile, slot))
                {
                    a.SecondaryLabel = $"Cancel line to tile {to} ({MassText(owed)} Cu)";
                    a.SecondaryAction = () => DestructiveGuard.CancelSite(sim, tile, slot, false);
                }
                break;
            }
            return a;
        }

        static bool CopperComing(IPlanetSimulation sim) => MiningTile(sim, sim.BaseTileId, Material.Copper) >= 0;

        /// <summary>
        /// After the first milestone the card leads with the next one: its target, what is used now, and the step that lifts the limit. The colony's demand grows to
        /// <c>ColonyDemand.UsableShare</c> of the mean generation of a whole day, only after a day without a brownout (<c>ColonyDemand</c>). So: a brownout in the last
        /// day asks for batteries; a colony that has caught up with its supply asks for panels. Only a step that can be done now takes the button; the rule that applied
        /// before stays as a second line and a second button.
        /// </summary>
        static Advice MilestoneCard(IPlanetSimulation sim, Advice other, Action showStorage, Action buildPanels, Action<int> selectTile)
            => WithSupply(MilestoneBody(sim, other, showStorage, buildPanels, selectTile, out Advice supply), supply);

        static Advice MilestoneBody(IPlanetSimulation sim, Advice other, Action showStorage, Action buildPanels, Action<int> selectTile, out Advice supply)
        {
            int n = sim.MilestonesReached, home = sim.BaseTileId;
            double target = Kardashev.PowerForMilestone(n + 1, sim.TypeITargetW);
            string head = $"Milestone {n + 1}: {Format.Power(target)} used (now {Format.Power(sim.DayAveragePowerW)}).";
            double day = sim.DayLengthHours > 0.0 ? sim.DayLengthHours : 24.0;
            string step = null, label = null;
            Action action = null;
            if (n >= 2 && RelayAdvice.Step(sim) is Advice relay)
            {
                supply = null;
                relay.Text = head + " " + relay.Text;
                return relay;
            }
            if (NightStep(sim, head, other, showStorage, selectTile, out supply) is Advice night)
                return night;
            if (sim.DemandTargetW < target && ThinLineStep.Step(sim, selectTile) is Advice thin)
            {
                thin.Text = head + thin.Text;
                if (thin.ButtonAction == null && other != null && !other.MorePanels) { thin.ButtonLabel = other.ButtonLabel; thin.ButtonAction = other.ButtonAction; thin.Text += "\n" + other.Text; }
                return thin;
            }
            if (sim.HoursSinceBrownout < day && supply == null && showStorage != null && CanBuildNow(sim, BuildingType.Battery))
            {
                step = "A brownout in the last day stops the colony growing: build battery yards.";
                label = "Storage"; action = showStorage;
            }
            if (step == null && sim.DemandTargetW < target)
            {
                double each = home >= 0 ? PanelDayAverageW(sim, home) : 0.0;
                int sites = 0;
                foreach (BuildingRecord r in sim.CaptureState().Buildings)
                    if (r.Type == BuildingType.SolarPanel && r.UnderConstruction) sites++;
                double short_ = target / ColonyDemand.UsableShare - sim.DemandTargetW / ColonyDemand.UsableShare;
                if (each > 0.0 && short_ > 0.0)
                {
                    int count = (int)Math.Max(1.0, Math.Ceiling(short_ / each));
                    double copperKg = (count - sites) * (sim.BillToBuild(BuildingType.SolarPanel)?[Material.Copper] ?? 0.0);
                    if (count > sites && !FreeSpot(sim, BuildingType.SolarPanel, out _, out _) && PanelRoom.Step(sim, selectTile) is Advice room)
                    {
                        room.Text = head + room.Text;
                        if (room.ButtonAction != null) return room;
                        if (other != null) { room.ButtonLabel = other.ButtonLabel; room.ButtonAction = other.ButtonAction; room.Text += "\n" + other.Text; }
                        return room;
                    }
                    string total = $"Need about {count - sites} more panels (≈ {MassText(copperKg)} copper or its aluminium equivalent).";
                    if (count > sites && StuckOnMaterial(sim, BuildingType.SolarPanel, total + " They", head, other, selectTile, buildPanels, "Solar panel") is Advice stuckPanel)
                        return stuckPanel;
                    if (count > sites && buildPanels != null && CanBuildNow(sim, BuildingType.SolarPanel))
                    {
                        step = $"The colony grows to {ColonyDemand.UsableShare * 100.0:0} % of your average generation (day and night): build about {count - sites} more solar panel{(count - sites == 1 ? "" : "s")}"
                               + (sites > 0 ? $" ({sites} being built)." : ".");
                        label = "Solar panel"; action = buildPanels;
                    }
                }
            }
            bool growing = false;
            if (step == null && sim.HoursSinceBrownout >= day && sim.IsColonyGrowing)
            {
                step = "The colony is growing into its power: keep the nights free of brownouts.";
                growing = true;
            }
            // 3f. a charger near work, only under a growing card or one with no step, when the line below is rule 11 (more panels) or nothing. Rule 11 is the road to the
            //     milestone: when its panel button can succeed now it stays, and the charger rides along as the second line and button; else the charger takes its place.
            if ((step == null || growing) && (other == null || other.MorePanels) && ChargerNearWorkLine(sim) is Advice near)
            {
                if (other != null && other.ButtonAction != null && CanBuildNow(sim, BuildingType.SolarPanel))
                {
                    other.Text += "\nAlso: " + near.Text;
                    other.SecondaryLabel = near.ButtonLabel; other.SecondaryAction = near.ButtonAction;
                }
                else
                    other = near;
            }

            if (step == null)
            {
                if (other == null) return new Advice { Text = head };
                other.Text = head + "\n" + other.Text;
                return other;
            }
            var card = new Advice { Text = head + " " + step, ButtonLabel = label, ButtonAction = action };
            if (other == null) return card;
            if (label == null)
            {
                card.ButtonLabel = other.ButtonLabel; card.ButtonAction = other.ButtonAction;
                if (other.MorePanels) { card.SecondaryLabel = other.SecondaryLabel; card.SecondaryAction = other.SecondaryAction; }   // the charger near work riding along (3f)
            }
            else if (other.ButtonLabel != null)
            {
                card.SecondaryLabel = other.ButtonLabel; card.SecondaryAction = other.ButtonAction;
            }
            card.Text += "\n" + other.Text;
            card.Tooltip = other.Tooltip;
            return card;
        }

        /// <summary>
        /// The step the card would ask for is short of a material: the card shows the step toward that material instead (mine it, survey for it, go to it), or the stand-in
        /// route the sites advice leads with for copper and lithium. Null when nothing is missing, or there is nothing to press (the rule that applied before then stays).
        /// </summary>
        static Advice StuckOnMaterial(IPlanetSimulation sim, BuildingType type, string what, string head, Advice other, Action<int> select, Action proceed = null, string proceedLabel = null)
        {
            MaterialBill bill = sim.BillToBuild(type);
            MaterialBill missing = bill != null ? bill.Minus(sim.Materials) : null;
            if (missing == null) return null;
            double kept = RefineryReserve.ShortCopperKg(sim, type);
            if (missing.IsEmpty && kept <= 0.0) return null;
            double copperShort = Math.Max(missing[Material.Copper], kept);
            Advice blocker = copperShort > 1e-9 ? SitesShortAdvice.CopperStep(sim, sim.BaseTileId, copperShort, select, proceed, proceedLabel) : null;
            if (blocker != null)
            {
                string note = kept > 0.0 ? " " + RefineryReserve.Note(sim) : "";
                return new Advice { Text = $"{head} {what} wait for copper.{note}{blocker.Text}", ButtonLabel = blocker.ButtonLabel, ButtonAction = blocker.ButtonAction, SecondaryLabel = blocker.SecondaryLabel, SecondaryAction = blocker.SecondaryAction };
            }
            if (missing[Material.Lithium] > 1e-9 && SitesShortAdvice.LithiumStep(sim, sim.BaseTileId, missing[Material.Lithium], select, proceed, proceedLabel) is Advice li)
                return new Advice { Text = $"{head} {what} wait for lithium.{li.Text}", ButtonLabel = li.ButtonLabel, ButtonAction = li.ButtonAction };
            if (missing.IsEmpty) return new Advice { Text = $"{head} {RefineryReserve.Note(sim)}\n{other?.Text}", ButtonLabel = other?.ButtonLabel, ButtonAction = other?.ButtonAction };
            blocker = MissingAdvice(sim, sim.BaseTileId, missing, bill, select);
            if (!HasStep(blocker))
                blocker = other;   // nothing to press for the missing material: the earlier rule (sites, stand-ins) has the working step
            if (!HasStep(blocker)) return null;   // only a Guide is no step: the card goes on to its next rule
            string names = string.Join(" and ", missing.Items().Select(i => Lower(i.Material)));
            return new Advice
            {
                Text = $"{head} {what} wait for {names}.\n{blocker.Text}",
                ButtonLabel = blocker.ButtonLabel, ButtonAction = blocker.ButtonAction,
                SecondaryLabel = blocker.SecondaryLabel, SecondaryAction = blocker.SecondaryAction, Tooltip = blocker.Tooltip
            };
        }

        static bool HasStep(Advice a) => a != null && a.ButtonAction != null && (a.ButtonLabel != "Guide" || a.SecondaryAction != null);

        /// <summary>One more of this building can be ordered now: its materials are in stock and the base tile has a free slot for it.</summary>
        static bool CanBuildNow(IPlanetSimulation sim, BuildingType type)
        {
            if (RefineryReserve.ShortCopperKg(sim, type) > 0.0) return false;
            MaterialBill bill = sim.BillToBuild(type);
            if (bill == null || !bill.Minus(sim.Materials).IsEmpty) return false;
            return FreeSpot(sim, type, out _, out _);
        }

        /// <summary>A free slot for this building where it gets power: the base tile first; a solar panel may also go on another powered line tile.</summary>
        /// <summary>Free home-tile slots kept for refinery buildings on a cold world: panel and battery advice leaves the last ones alone (BalanceBot refSlots: Take(8) when the air is below 0 °C).</summary>
        public const int HomeReserveSlots = 8;

        static int EmptySlots(IPlanetSimulation sim, int tile)
        {
            int n = 0;
            for (int s = 0; s < sim.SlotCount(tile); s++)
                if (sim.GetBuilding(tile, s) == BuildingType.None) n++;
            return n;
        }

        /// <summary>The sodium-plan card, ranked after S0-S2: once milestone 1 is met it leads; before it, panels lead when one can be built now.</summary>
        static Advice PlanAdvice(IPlanetSimulation sim, int home, Action<int> select, Action<BuildingType> showBuild)
        {
            if (sim.MilestonesReached < 1 && FreeSpot(sim, BuildingType.SolarPanel, out _, out _) && CanBuildNow(sim, BuildingType.SolarPanel))
                return null;
            return SitesShortAdvice.SodiumPlan(sim, home, select, showBuild);
        }

        public static bool FreeSpot(IPlanetSimulation sim, BuildingType type, out int tile, out int slot)
        {
            tile = slot = -1;
            int home = sim.BaseTileId;
            if (home < 0) return false;
            bool reserve = (type == BuildingType.SolarPanel || type == BuildingType.Battery) && sim.PlanetAirTemperatureC < 0.0;
            var tiles = new System.Collections.Generic.List<int> { home };
            if (type == BuildingType.SolarPanel || type == BuildingType.Battery)
                foreach (int t in sim.LineTiles())
                    if (t != home && sim.IsPowered(t)) tiles.Add(t);
            foreach (int t in tiles)
            {
                if (reserve && t == home && EmptySlots(sim, t) <= HomeReserveSlots) continue;   // the last free home slots are for refinery buildings
                for (int s = 0; s < sim.SlotCount(t); s++)
                    if (sim.GetBuilding(t, s) == BuildingType.None && sim.CanPlace(type, t, s) && sim.RefineryBlocker(type, t, s) == null)
                    {
                        tile = t; slot = s;
                        return true;
                    }
            }
            return false;
        }

        /// <summary>How many panels the card's button selects slots for once milestone 2 is met ([rule] TBD).</summary>
        public const int PanelBatchMax = 3;

        /// <summary>
        /// The slots the card's build button selects: one, or for solar panels after milestone 2 as many free slots of that tile as the stock pays for, up to <see cref="PanelBatchMax"/>. Milestone 3
        /// takes some 300 more small panels; one press then builds them all at the angle the player set, and "Wire N buildings" wires them.
        /// </summary>
        public static System.Collections.Generic.List<int> BuildSlots(IPlanetSimulation sim, BuildingType type, int tile)
        {
            int most = 1;
            if (type == BuildingType.SolarPanel && sim.MilestonesReached >= 2 && sim.FootprintSize(type) == 1)
            {
                most = PanelBatchMax;
                MaterialBill bill = sim.BillToBuild(type);
                while (most > 1 && !bill.Times(most).Minus(sim.Materials).IsEmpty) most--;
                if (tile == sim.BaseTileId && sim.PlanetAirTemperatureC < 0.0) most = Math.Max(1, Math.Min(most, EmptySlots(sim, tile) - HomeReserveSlots));
            }
            var slots = new System.Collections.Generic.List<int>();
            for (int s = 0; s < sim.SlotCount(tile) && slots.Count < most; s++)
                if (sim.GetBuilding(tile, s) == BuildingType.None && sim.CanPlace(type, tile, s) && sim.RefineryBlocker(type, tile, s) == null)
                    slots.Add(s);
            return slots;
        }

        static Advice EvaluateRules(IPlanetSimulation sim, int selectedTile, Action<int> select, Action showStorage, Action showSolar, Action measureLatitude,
                                    Action buildPanels, Action showWorkshop, Action<BuildingType> showBuild, out bool afterStall)
        {
            afterStall = false;
            Advice dark = BrownoutAdvice(sim, showStorage, buildPanels ?? showSolar, buildPanels != null ? "Solar panel" : "Solar");
            if (dark != null)
                return dark;
            int home = sim.BaseTileId;
            DepositMap map = sim.Deposits;
            Advice stall = StallAdvice(sim, select, showStorage, showBuild, () => PlanAdvice(sim, home, select, showBuild));
            if (stall != null)
            {
                // Orders that can't start for want of a robot (all busy: "short of workers") are best answered by one more robot, when it can be built now.
                Advice build = RobotAdvice(sim, home, select, showWorkshop, true);
                return build ?? stall;
            }
            afterStall = true;
            Advice robot = RobotAdvice(sim, home, select, showWorkshop);
            if (robot != null)
                return robot;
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
                return MissingAdvice(sim, home, missing, panel, select);

            if (AnyPanel(sim) && sim.Notebook != null && !sim.Notebook.KnowsLatitude(home) && LatitudeAdviceDue(sim))
            {
                var advice = new Advice { Text = "Measure your latitude (select a slot, press V) so panels can face the sun." };
                if (measureLatitude != null)
                {
                    advice.ButtonLabel = "Measure latitude (V)";
                    advice.ButtonAction = measureLatitude;
                }
                else if (select != null && selectedTile != home)
                {
                    advice.ButtonLabel = "Select base";
                    advice.ButtonAction = () => select(home);
                }
                return advice;
            }

            if (!FreeSpot(sim, BuildingType.SolarPanel, out _, out _) && PanelRoom.Step(sim, select) is Advice line)
            {
                line.Text = line.Text.TrimStart();
                return line;
            }
            return NightlyBrownout(sim, showStorage) ?? PanelsAdvice(sim, home, buildPanels);
        }

        const double NearlyThere = 0.95;   // [rule]

        /// <summary>
        /// The panels already carry the next milestone, but a brownout in the last planet day keeps the colony from growing (<see cref="KardashevAscent.Simulation.Energy.ColonyDemand"/>): storage is
        /// what is missing, not another panel. Shown also in the hours without a brownout, when nothing else would tell the player about it.
        /// </summary>
        public static Advice NightlyBrownout(IPlanetSimulation sim, Action showStorage)
        {
            int n = sim.MilestonesReached;
            if (n >= 10 || showStorage == null || sim.TimeHours <= 0.0) return null;
            double target = Kardashev.PowerForMilestone(n + 1, sim.TypeITargetW), day = sim.DayLengthHours > 0.0 ? sim.DayLengthHours : 24.0;
            if (sim.DemandTargetW < target || sim.DayAveragePowerW >= target || sim.TimeHours < 2.0 * day || sim.HoursSinceBrownout >= day) return null;
            // nearly there: one more panel tips it, while a yard may wait weeks for its lithium or sodium
            if (sim.DayAveragePowerW >= NearlyThere * target && !YardPayableSoon(sim, out _, out _)) return null;
            return new Advice
            {
                Text = $"The battery ran empty in the last day, so the colony stops growing. Your panels make enough for milestone {n + 1} (now {Format.Power(sim.DayAveragePowerW)} of {Format.Power(target)}). Build a battery yard.",
                ButtonLabel = "Storage", ButtonAction = showStorage
            };
        }

        /// <summary>
        /// Rule e: more panels toward the next milestone, with a count. One new panel's day-average power is the tile preview's yearly energy
        /// (<see cref="IPlanetSimulation.PreviewPanel"/> at the base tile, the panel tier now unlocked: PanelTier is part of NewPanelAreaM2) over the hours of an Earth year.
        /// </summary>
        static Advice PanelsAdvice(IPlanetSimulation sim, int home, Action buildPanels)
        {
            int n = sim.MilestonesReached;
            if (n >= 10)
                return null;
            double target = Kardashev.PowerForMilestone(n + 1, sim.TypeITargetW);
            double now = sim.DayAveragePowerW;
            double each = home >= 0 ? PanelDayAverageW(sim, home) : 0.0;
            if (!(each > 0.0))
                return new Advice { MorePanels = true, Text = $"Build more solar panels to reach milestone {n + 1} ({Format.Power(now)} of {Format.Power(target)})." };
            int count = (int)Math.Max(1.0, Math.Ceiling((target - now) / each));
            return new Advice
            {
                MorePanels = true,
                Text = $"Build about {count} more solar panel{(count == 1 ? "" : "s")} (≈ {Format.Power(each)} each, day average) to reach milestone {n + 1} (now {Format.Power(now)} of {Format.Power(target)}).",
                ButtonLabel = buildPanels != null ? "Solar panel" : null,
                ButtonAction = buildPanels
            };
        }

        /// <summary>What one more panel on the base tile adds to the day-average power, W (0 when a panel cannot go there). Tilt at the latitude, facing the equator.</summary>
        public static double PanelDayAverageW(IPlanetSimulation sim, int tile)
        {
            double lat = sim.GetTile(tile).Latitude;
            PanelPreview p = sim.PreviewPanel(tile, Math.Min(Math.Abs(lat), Math.PI / 2.0), lat >= 0.0 ? Math.PI : 0.0);
            return p.CanPlace ? p.EnergyPerYearWh / KardashevAscent.Simulation.Solar.SolarConstants.EarthYearHours : 0.0;
        }

        // The latitude line shows for LatitudeShowDays; if nothing changed it steps aside for LatitudeAsideDays so later advice can show, then returns.
        const double LatitudeShowDays = 2.0, LatitudeAsideDays = 1.0;
        static double latitudeSinceHours = double.NaN;

        /// <summary>False while the latitude line is stepping aside (it has shown for more than two game days). Call only when the rule applies.</summary>
        static bool LatitudeAdviceDue(IPlanetSimulation sim)
        {
            double hours = sim.TimeHours, day = sim.DayLengthHours > 0.0 ? sim.DayLengthHours : 24.0;
            if (double.IsNaN(latitudeSinceHours) || hours < latitudeSinceHours)
                latitudeSinceHours = hours;
            double days = (hours - latitudeSinceHours) / day;
            if (days >= LatitudeShowDays + LatitudeAsideDays)
            {
                latitudeSinceHours = hours;
                return true;
            }
            return days < LatitudeShowDays;
        }

        internal static string MassText(double kg) => kg >= 1000.0 ? $"{kg / 1000.0:0.#} t" : kg >= 10.0 ? $"{kg:#,0} kg" : $"{kg:0.#} kg";

        static MaterialBill RobotBill()
        {
            var b = new MaterialBill();
            foreach (var kv in WreckModel.BillOf(RobotKind.General, false))
                b = b.Add(kv.Key, kv.Value);
            return b;
        }

        internal static string Lower(Material m) => Materials.Name(m).ToLowerInvariant();

        /// <summary>The tile where this material is being mined: the base tile if it is ordered there, else the tile of an open mining order for it, else -1.</summary>
        internal static int MiningTile(IPlanetSimulation sim, int home, Material m)
        {
            if (home >= 0 && sim.IsMiningOrdered(home, m))
                return home;
            foreach (WorkTask t in sim.OpenWork())
                if (t.Kind == TaskKind.Mine && t.Slot == (int)m && sim.IsMiningOrdered(t.Tile, m))
                    return t.Tile;
            return -1;
        }

        /// <summary>
        /// A material is being mined that the colony already holds at least 3x what the next panel and the next robot need, while another needed
        /// material is short and can be mined on the base tile: say so, and swap the orders (the tile panel's Stop mining, then Mine).
        /// </summary>
        static Advice SurplusAdvice(IPlanetSimulation sim, int home, MaterialBill panel)
        {
            DepositMap map = sim.Deposits;
            if (map == null || home < 0 || panel == null)
                return null;
            MaterialBill need = panel.Plus(RobotBill());
            Material? surplus = null;
            foreach (Material m in Materials.Mined)
                if (sim.IsMiningOrdered(home, m) && sim.Materials[m] > 0.0 && sim.Materials[m] >= 3.0 * need[m]
                    && (!surplus.HasValue || sim.Materials[m] > sim.Materials[surplus.Value]))
                    surplus = m;
            Material? flood = null;
            int floodTile = -1;
            foreach (Material m in Materials.Mined)
            {
                if (need[m] <= 0.0 || sim.Materials[m] < 10.0 * need[m] || (flood.HasValue && sim.Materials[m] <= sim.Materials[flood.Value]))
                    continue;
                int at = MiningTile(sim, home, m);
                if (at < 0 || sim.MiningTargetKg(at, m) > 0.0) continue;   // a target is set already: the order pauses itself
                flood = m; floodTile = at;
            }
            if (flood.HasValue && need.Minus(sim.Materials).IsEmpty)
            {
                Material f = flood.Value;
                int at = floodTile;
                double targetKg = SurplusTargetKg(need[f]);
                return new Advice
                {
                    Text = $"You have plenty of {Lower(f)} ({MassText(sim.Materials[f])}): set a target so the mine pauses at {MassText(targetKg)} and robots can build" + (at == home ? "." : $" (it is mined on tile {at})."),
                    ButtonLabel = $"Mine {Lower(f)} until {MassText(targetKg)}",
                    ButtonAction = () => { if (sim.IsMiningOrdered(at, f)) sim.SetMiningTarget(at, f, targetKg); }
                };
            }
            if (!surplus.HasValue)
                return null;
            foreach (var (s, kg) in need.Items())
            {
                if (s == surplus.Value || sim.Materials[s] >= kg || !CanMineHere(sim, home, s))
                    continue;
                Material over = surplus.Value, want = s;
                return new Advice
                {
                    Text = $"You have plenty of {Lower(over)} ({MassText(sim.Materials[over])}). Switch the robots to {Lower(want)}.",
                    ButtonLabel = $"Mine {Lower(want)}",
                    ButtonAction = () =>
                    {
                        if (sim.IsMiningOrdered(home, over)) sim.CancelMining(home, over);
                        if (!sim.IsMiningOrdered(home, want)) sim.OrderMining(home, want);
                    }
                };
            }
            return null;
        }

        /// <summary>The stock target the surplus advice sets: three times what the next panel and robot need, rounded up to whole tonnes, at least 1 t ([rule]).</summary>
        public static double SurplusTargetKg(double needKg) => Math.Max(1000.0, Math.Ceiling(3.0 * needKg / 1000.0) * 1000.0);

        /// <summary>
        /// Rule c: the panel is short of something. Names the first short material that is not already being mined and the step toward it:
        /// mine it here, survey the base tile, or go to the nearest known tile with it. All short materials already being mined: wait, no button.
        /// </summary>
        internal static Advice MissingAdvice(IPlanetSimulation sim, int home, MaterialBill missing, MaterialBill need, Action<int> select, Func<Material, string> reason = null)
        {
            DepositMap map = sim.Deposits;
            var notMined = new System.Collections.Generic.List<Material>();
            var mining = new System.Collections.Generic.List<string>();
            foreach (var item in missing.Items())
            {
                if (map != null && home >= 0 && sim.IsMiningOrdered(home, item.Material)) mining.Add(Lower(item.Material));
                else notMined.Add(item.Material);
            }
            if (notMined.Count == 0)
                return new Advice { Text = $"Mining {string.Join(", ", mining)}: wait for it." };

            if (notMined.Contains(Material.Copper) && SitesShortAdvice.CopperStep(sim, home, missing[Material.Copper], select, null, null) is Advice copper)
            {
                copper.Text = (reason != null ? reason(Material.Copper) : ReasonText(sim, Material.Copper, need)) + copper.Text.TrimStart();
                return copper;
            }

            if (notMined.Contains(Material.Lithium) && SitesShortAdvice.LithiumStep(sim, home, missing[Material.Lithium], select, null, null) is Advice lithium)
            {
                lithium.Text = (reason != null ? reason(Material.Lithium) : ReasonText(sim, Material.Lithium, need)) + lithium.Text.TrimStart();
                return lithium;
            }

            // the first one there is a step to take for; otherwise the first one (refine it: the Guide)
            foreach (Material m in notMined)
            {
                Advice step = StepToward(sim, home, m, map, select, out string note);
                if (step != null)
                {
                    step.Text = (reason != null ? reason(m) : ReasonText(sim, m, need)) + note;
                    return step;
                }
            }
            Material pick = notMined[0];
            return new Advice
            {
                Text = (reason != null ? reason(pick) : ReasonText(sim, pick, need)) + "mine or refine it first.",
                ButtonLabel = "Guide",
                ButtonAction = () => GuideWindow.Open(Materials.Name(pick))
            };
        }

        /// <summary>Debug text for replays: why the build-a-robot rule did or did not fire (open tasks by state and reason, jobs, workshops, the General bill against the stock).</summary>
        public static string DescribeRobotRule(IPlanetSimulation sim)
        {
            Workforce w = sim.Workforce;
            var counts = new System.Collections.Generic.Dictionary<string, int>();
            int open = 0;
            foreach (WorkTask t in sim.OpenWork())
            {
                open++;
                TaskRecord rec = w?.Tasks.Get(t);
                string key = rec == null ? "no record" : $"{rec.State}/{rec.Reason}";
                counts[key] = counts.TryGetValue(key, out int c) ? c + 1 : 1;
            }
            MaterialBill bill = RobotBill(sim, RobotKind.General);
            return $"robotrule: open={open} waiting={TasksWaitingForRobot(sim)} jobs={sim.Jobs.Count} workshops={sim.WorkshopCount} billShort={(bill.Minus(sim.Materials)?.IsEmpty == false)} | "
                   + string.Join("; ", counts.Select(kv => $"{kv.Value}x {kv.Key}"));
        }

        /// <summary>The task monitor's reason for an open task no robot has taken yet (Workforce.WhyWaiting, state Available).</summary>
        const string WaitingForRobot = "waiting for a free robot";

        /// <summary>
        /// What a robot ordered now would take: copper and lithium when the stock has them, else aluminium and sodium when it has those (the same choice as <c>OrderRobot</c>). With
        /// neither in stock it is the copper and lithium bill. Before 2027-01-02 the card only knew that one and asked for copper with 400 kg of aluminium in stock.
        /// </summary>
        public static MaterialBill RobotBill(IPlanetSimulation sim, RobotKind kind)
        {
            bool StandsIn(Material ore, Material sub)
            {
                double oreKg = 0.0, subKg = 0.0;
                foreach (var (m, kg) in RobotTech.Robot(kind, false, false).Inputs) if (m == ore) oreKg += kg;
                foreach (var (m, kg) in RobotTech.Robot(kind, true, true).Inputs) if (m == sub) subKg += kg;
                return sim.Materials[ore] < oreKg && sim.MilestonesReached >= RobotTech.UnlockMilestone(sub) && sim.Materials[sub] >= subKg;
            }
            var bill = new MaterialBill();
            foreach (var (m, kg) in RobotTech.Robot(kind, StandsIn(Material.Lithium, Material.Sodium), StandsIn(Material.Copper, Material.Aluminium)).Inputs) bill = bill.Add(m, kg);
            return bill;
        }

        /// <summary>Open orders the task monitor says wait for a free robot.</summary>
        public static int TasksWaitingForRobot(IPlanetSimulation sim)
        {
            Workforce w = sim.Workforce;
            if (w == null) return 0;
            int n = 0;
            foreach (WorkTask t in sim.OpenWork())
            {
                TaskRecord rec = w.Tasks.Get(t);
                if (rec == null || rec.Reason == null) continue;
                bool open = rec.State == TaskState.Available || rec.State == TaskState.AssistanceNeeded;
                bool shortOfWorkers = rec.Reason.StartsWith("short of workers") && !rec.Reason.Contains(DisabledEverywhere) && !rec.Reason.Contains("can't reach");
                if (open && (rec.Reason.Contains(WaitingForRobot) || shortOfWorkers))
                    n++;
            }
            return n;
        }

        /// <summary>
        /// Orders wait for a free robot: build a General robot when the stock covers its real bill (RobotTech.Robot(General) inputs; its 50 kWh is drawn from the
        /// grid while it is made, not taken from stock). A short material is named, and the mining or Guide step for it is offered. Skipped while a robot is already on order.
        /// </summary>
        static Advice RobotAdvice(IPlanetSimulation sim, int home, Action<int> select, Action showWorkshop, bool onlyBuild = false)
        {
            int waiting = TasksWaitingForRobot(sim);
            if (waiting == 0 || sim.MilestonesReached < RobotTech.UnlockMilestone(RobotKind.General))
                return null;
            if (sim.Workforce.Robots.Count > 0 && AllBusyText(sim) == null)
                return null;   // a robot is free: robots are not the bottleneck
            foreach (ManufacturingJob job in sim.Jobs)
                if (job.Kind == JobKind.Robot || job.Kind == JobKind.Component || job.Kind == JobKind.Assemble)
                    return null;   // one is on its way
            string head = waiting == 1 ? "1 task waits" : $"{waiting} tasks wait";
            if (onlyBuild && sim.WorkshopCount == 0)
                return null;
            if (sim.WorkshopCount == 0)
                return new Advice
                {
                    Text = $"{head} for a free robot: build a Robot Workshop to make one.",
                    ButtonLabel = showWorkshop != null ? "Robot Workshop" : null,
                    ButtonAction = showWorkshop
                };
            MaterialBill bill = RobotBill(sim, RobotKind.General);
            MaterialBill missing = bill.Minus(sim.Materials);
            if (missing != null && !missing.IsEmpty && onlyBuild)
                return null;
            if (missing != null && !missing.IsEmpty)
                return MissingAdvice(sim, home, missing, bill, select,
                    m => $"{head} for a free robot, but a robot needs {MassText(bill[m])} {Lower(m)} (you have {MassText(sim.Materials[m])}): ");
            string busy = AllBusyText(sim);
            return new Advice
            {
                Text = busy ?? $"{head} for a free robot: build a General robot.",
                ButtonLabel = "Build robot",
                ButtonAction = ManufacturingWindow.ShowRobots
            };
        }

        /// <summary>"All N robots are busy (mining rock, mining iron): ..." when every robot has a task, else null.</summary>
        static string AllBusyText(IPlanetSimulation sim)
        {
            Workforce w = sim.Workforce;
            if (w == null || w.Robots.Count == 0) return null;
            var doing = new System.Collections.Generic.List<string>();
            foreach (Robot r in w.Robots)
            {
                if (!r.Task.HasValue) return null;
                WorkTask t = r.Task.Value;
                string what = t.Kind == TaskKind.Mine ? $"mining {Lower((Material)t.Slot)}" : t.Kind.ToString().ToLowerInvariant();
                if (!doing.Contains(what)) doing.Add(what);
            }
            if (doing.Count > 3) doing.RemoveRange(3, doing.Count - 3);
            return $"All {w.Robots.Count} robots are busy ({string.Join(", ", doing)}): build another robot so orders can start.";
        }

        static string ReasonText(IPlanetSimulation sim, Material m, MaterialBill panel) =>
            $"Panels wait for {Lower(m)} ({MassText(sim.Materials[m])}, need {MassText(panel[m])}): ";

        /// <summary>Mine it on the base tile; else survey the base tile; else go to the nearest surveyed tile that has it. Null when none of those can be done.</summary>
        static Advice StepToward(IPlanetSimulation sim, int home, Material m, DepositMap map, Action<int> select, out string note)
        {
            note = "";
            if (map == null || home < 0 || System.Array.IndexOf(Materials.Mined, m) < 0)
                return null;
            string name = Lower(m);
            if (CanMineHere(sim, home, m))
            {
                note = $"mine {name}.";
                return new Advice { ButtonLabel = $"Mine {name}", ButtonAction = () => { if (!sim.IsMiningOrdered(home, m)) sim.OrderMining(home, m); } };
            }
            if (!map.IsSurveyed(home))
            {
                if (sim.IsSurveyOrdered(home)) { note = "the survey of your tile is under way."; return new Advice(); }
                note = $"survey your tile to find {name}.";
                return new Advice { ButtonLabel = "Survey", ButtonAction = () => { if (!sim.IsSurveyOrdered(home)) sim.OrderSurvey(home); } };
            }
            if (select == null)
                return null;
            int best = -1; double bestDot = -2.0;
            TileInfo h = sim.GetTile(home);
            foreach (int t in map.Surveyed)
            {
                if (t == home || !map.IsKnown(t, m) || map.GradeOf(t, m) <= 0.0 || !sim.IsOpenGround(t))
                    continue;
                TileInfo ti = sim.GetTile(t);
                double dot = Math.Sin(h.Latitude) * Math.Sin(ti.Latitude) + Math.Cos(h.Latitude) * Math.Cos(ti.Latitude) * Math.Cos(h.Longitude - ti.Longitude);
                if (dot > bestDot) { bestDot = dot; best = t; }
            }
            if (best < 0)
                return null;
            int go = best;
            note = $"no {name} on your tile; the nearest is tile {go}.";
            return new Advice { ButtonLabel = $"Go to the nearest {name} tile", ButtonAction = () => select(go) };
        }

        /// <summary>
        /// Buildings without a wire make and use nothing (an unwired refinery does not even count as built). Drop cables are instant and free: one press wires all
        /// that stand on powered tiles (all of them when only a few exist). Only when many are all off the grid is the Grid window offered. Null when all are wired.
        /// </summary>
        static Advice UnwiredAdvice(IPlanetSimulation sim)
        {
            var unwired = new System.Collections.Generic.List<(int Tile, int Slot, BuildingType Type)>(sim.UnwiredBuildings());
            if (unwired.Count == 0) return null;
            var first = unwired[0];
            string eg = $"{BuildingCatalog.NameOf(first.Type).ToLowerInvariant()} on tile {first.Tile}";
            string text = unwired.Count == 1
                ? $"1 building isn't wired, so it makes or uses no power ({eg})."
                : $"{unwired.Count} buildings aren't wired, so they make or use no power (e.g. {eg}).";
            var todo = unwired.Count <= OneClickWireMax ? unwired : unwired.FindAll(b => sim.IsPowered(b.Tile));
            if (todo.Count == 0)
                return new Advice { Text = text, ButtonLabel = "Grid", ButtonAction = GridSchematicWindow.OpenUnwiredOnly };
            var wire = new Advice { Text = text, ButtonLabel = todo.Count == 1 ? "Wire it" : $"Wire {todo.Count} buildings" };
            wire.ButtonAction = () =>
            {
                foreach (var b in todo)
                    if (!sim.IsBuildingWired(b.Tile, b.Slot) && !sim.PlaceBuildingWire(b.Tile, b.Slot))
                        wire.Result = sim.WireProblem ?? "Could not wire it.";
            };
            return wire;
        }

        /// <summary>
        /// The stall rules, before the idle-robot rules: (S1) buildings that are not wired and so do nothing, (S2) orders that cannot start,
        /// (S3) a waiting building site no robot can supply. Null when none applies.
        /// </summary>
        static Advice StallAdvice(IPlanetSimulation sim, Action<int> select, Action showStorage, Action<BuildingType> showBuild, Func<Advice> plan = null)
        {
            // S1
            Advice unwiredStep = UnwiredAdvice(sim);
            if (unwiredStep != null)
                return unwiredStep;

            Advice waiting = null;   // a "wire is being built" line, shown only when no rule down to the sites rule has something to say
            // S2: the same count as the Robots header
            StallReport stall = StallReport.Of(sim);
            if (stall.Count > 0)
            {
                WorkTask? noOne = NobodyAllowedKind(sim, stall);
                if (noOne.HasValue)
                {
                    WorkTask bad = noOne.Value;
                    TaskKind k = bad.Kind;
                    string kind = k.ToString().ToLowerInvariant();
                    string text2 = $"Nobody is allowed to do {kind} orders: turn {kind} on for a robot group.";
                    if (k == TaskKind.Mine)
                    {
                        string mat = Lower((Material)bad.Slot);
                        text2 = IsDuplicateMine(sim, bad)
                            ? $"An extra mine order for {mat} on tile {bad.Tile} is blocked (another {mat} order is running). Nobody is allowed to do mine orders there: turn mine on for a robot group."
                            : $"Nobody is allowed to do mine orders: the order to mine {mat} on tile {bad.Tile} is blocked. Turn mine on for a robot group.";
                    }
                    return new Advice { Text = text2, ButtonLabel = "Robot priorities", ButtonAction = () => WorkforceView.ShowPriority(k) };
                }
                string why = stall.TopReasonShort;
                string text = $"{stall.Count} order{(stall.Count == 1 ? "" : "s")} can't start: {why}{(why.EndsWith("…") ? "" : ".")}";
                // a haul refused for "no chain of legs": say where one charger would open the land (asked once per game hour, see ReachAdviceCache)
                int dest = StuckHaulDestination(sim, stall);
                if (dest >= 0)
                {
                    var reach = ReachAdviceCache.For(sim, dest);
                    int go = ReachAdviceCache.GoTile(reach);
                    string line = ReachAdviceCache.Line(sim, reach);
                    if (reach.Kind == ReachKind.OneCharger) text += " " + line;
                    else if (line != null) text += $" To reach tile {dest}: {line}";
                    if (ReachAdviceCache.IsNearCharger(reach))
                        return new Advice { Text = text, ButtonLabel = ReachAdviceCache.ChargerLabel(reach), ButtonAction = ReachAdviceCache.ChargerAction(sim, reach) };
                    if (go >= 0 && select != null)
                        return new Advice { Text = text, ButtonLabel = $"Go to tile {go}", ButtonAction = () => select(go) };
                    if (ReachAdviceCache.NeedsUpgrade(reach))
                        return new Advice { Text = text, ButtonLabel = "Upgrade a robot (G)", ButtonAction = ReachAdviceCache.OpenUpgrades };
                    if (ReachAdviceCache.NeedsWire(reach))
                    {
                        var wire = ReachAdviceCache.PlanWire(sim, reach.Tile);
                        var wired = new Advice { Text = text, ButtonLabel = wire.Label, ButtonAction = wire.Action };
                        if (!wire.Building || wire.Label != null) return wired;
                        waiting = wired;   // nothing to click while the wire is built: a later rule with something to do goes first
                    }
                }
                if (waiting == null)
                    return new Advice { Text = text, ButtonLabel = "Show", ButtonAction = WorkforceView.ShowTasks };
            }

            // S3: every waiting site no load can reach (no cap), cached per game hour by the simulation
            (int Tile, string Why)? site = waiting == null ? UnsuppliableSite(sim) : null;
            if (site.HasValue)
            {
                int tile = site.Value.Tile;
                var reach = ReachAdviceCache.For(sim, tile);
                int go = ReachAdviceCache.GoTile(reach);
                string line = ReachAdviceCache.Line(sim, reach);
                string text = reach.Kind == ReachKind.OneCharger
                    ? $"Site on tile {tile} can't be supplied. Build a charger on tile {reach.Tile} to reach it."
                    : $"Site on tile {tile} can't be supplied: {StallReport.Shorten(site.Value.Why, 100)}";
                if (reach.Kind != ReachKind.OneCharger && line != null) text += $" ({line})";
                if (ReachAdviceCache.NeedsUpgrade(reach))
                    return new Advice { Text = text, ButtonLabel = "Upgrade a robot (G)", ButtonAction = ReachAdviceCache.OpenUpgrades };
                if (ReachAdviceCache.NeedsWire(reach))
                {
                    var wire = ReachAdviceCache.PlanWire(sim, reach.Tile);
                    var wired = new Advice { Text = text, ButtonLabel = wire.Label, ButtonAction = wire.Action };
                    if (!wire.Building || wire.Label != null) return wired;
                    waiting = wired;
                }
                else
                {
                    if (ReachAdviceCache.IsNearCharger(reach))
                        return new Advice { Text = text, ButtonLabel = ReachAdviceCache.ChargerLabel(reach), ButtonAction = ReachAdviceCache.ChargerAction(sim, reach) };
                    int target = go >= 0 ? go : tile;
                    return new Advice
                    {
                        Text = text,
                        ButtonLabel = select != null ? "Go" : null,
                        ButtonAction = select != null ? (Action)(() => select(target)) : null
                    };
                }
            }

            // S3d: the sodium plan (a cell early, its targets, more cells), where lithium is out of reach
            if (plan?.Invoke() is Advice sodium)
                return sodium;

            // S3b: sites wait for a material the colony lacks. Before S4 and the panel and battery advice, which stay silent meanwhile (day 306: "build 1 more battery yard" 545 times with 20 sites short of lithium)
            Advice sites = SitesShortAdvice.For(sim, sim.BaseTileId, select, showBuild);
            if (sites != null)
                return sites;
            if (waiting != null)
                return waiting;

            // S4: most of what the panels make goes unused over a whole day, and the milestone is not met (snoozed by "Not now")
            if (showStorage != null && sim.MilestonesReached >= 1 && sim.MilestonesReached < 10 && DayCurtailShare(sim) > WasteShare && !WasteSnoozed(sim)
                && (sim.ConstructionShortfall == null || sim.ConstructionShortfall.IsEmpty))
                return new Advice
                {
                    Text = WasteText(sim), ButtonLabel = "Storage", ButtonAction = showStorage,
                    SecondaryLabel = "Not now", SecondaryAction = () => wasteSnoozeUntilHours = sim.TimeHours + WasteSnoozeDays * DayHours(sim)
                };
            return null;
        }

        const string DisabledEverywhere = "disabled in the priorities of every robot";

        /// <summary>The kind of the first open order blocked by "disabled in the priorities of every robot that could do it", when that is the top stuck reason.</summary>
        static bool IsDuplicateMine(IPlanetSimulation sim, WorkTask bad)
        {
            Workforce w = sim.Workforce;
            foreach (WorkTask t in sim.OpenWork())
            {
                if (t.Kind != TaskKind.Mine || t.Slot != bad.Slot || t.Tile == bad.Tile) continue;
                TaskRecord rec = w?.Tasks.Get(t);
                if (rec != null && rec.State != TaskState.Blocked) return true;
            }
            return false;
        }

        static WorkTask? NobodyAllowedKind(IPlanetSimulation sim, StallReport stall)
        {
            if (stall.Reasons.Count == 0 || stall.Reasons[0].Reason == null || !stall.Reasons[0].Reason.Contains(DisabledEverywhere))
                return null;
            Workforce w = sim.Workforce;
            foreach (WorkTask t in sim.OpenWork())
            {
                TaskRecord rec = w?.Tasks.Get(t);
                if (rec != null && rec.State == TaskState.Blocked && rec.Reason != null && rec.Reason.Contains(DisabledEverywhere))
                    return t;
            }
            return null;
        }

        /// <summary>The Wire it button shows when this few buildings are unwired (more: the Grid window).</summary>
        const int OneClickWireMax = 3;
        /// <summary>Curtailed above this share of what is made counts as a lot (game rule).</summary>
        public const double WasteShare = 0.2;
        /// <summary>"Not now" on the wasted-solar line hides it for this many game days (kept here, not saved).</summary>
        public const double WasteSnoozeDays = 3.0;
        static double wasteSnoozeUntilHours = double.NegativeInfinity;
        const int WasteYardsMax = 10;

        static double DayHours(IPlanetSimulation sim) => sim.DayLengthHours > 0.0 ? sim.DayLengthHours : 24.0;

        static bool WasteSnoozed(IPlanetSimulation sim)
        {
            double now = sim.TimeHours;
            if (now < wasteSnoozeUntilHours - WasteSnoozeDays * DayHours(sim))
                wasteSnoozeUntilHours = double.NegativeInfinity;   // time went back (a new or loaded game): the snooze is stale
            return now < wasteSnoozeUntilHours;
        }

        /// <summary>
        /// S4 line with numbers: yesterday's curtailed energy (the last closed day of the "energy.curtailed" daily series, else CurtailedWhYesterday),
        /// what one battery yard stores (BatteryUnitWh) and how many more yards that makes, rounded up, at most ten.
        /// </summary>
        static string WasteText(IPlanetSimulation sim)
        {
            double wasted = sim.Records != null ? sim.Records.Latest("energy.curtailed") : 0.0;
            if (wasted <= 0.0)
                wasted = sim.CurtailedWhYesterday;
            double yard = sim.BatteryUnitWh;
            if (wasted <= 0.0 || yard <= 0.0)
                return $"Over a whole day much of your solar is wasted: the batteries are full and nothing else uses it. {WasteAdvice}";
            int n = (int)Math.Max(1.0, Math.Min(WasteYardsMax, Math.Ceiling(wasted / yard)));
            return $"Yesterday {wasted / 1e6:0.#} MWh of solar was wasted (batteries full). One battery yard stores about {yard / 1e6:0.#} MWh: build about {n} more.";
        }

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
            storage = false;
            if (PolarNight(sim))
                return PolarNightText;
            DayFlow(sim, out double made, out double need);
            storage = made > need && made > 0.0;
            return storage
                ? $"Brownout: the battery ran empty overnight. You make enough by day ({Format.Power(made)} avg) but can't store it. Build battery yards."
                : "Brownout: the colony needs more power than it makes. Build solar panels.";
        }

        public const string PolarNightText = "Brownout: the sun doesn't rise here at this time of the year, so more solar panels would make nothing. "
                                             + "Speed up time until it comes back, or start a new colony where it rises.";

        /// <summary>
        /// The sun stays below the horizon all day on every tile of the colony that holds a building (<see cref="SunPath.DaylightFraction"/> = 0). It says only what the player can see:
        /// not the latitude, which stays hidden until it is measured. False on a tidally locked planet, which has no days.
        /// </summary>
        public static bool PolarNight(IPlanetSimulation sim)
        {
            if (sim.BaseTileId < 0 || !NoSunrise(sim, sim.BaseTileId))
                return false;
            var seen = new HashSet<int> { sim.BaseTileId };
            foreach (var b in sim.WireableBuildings())
                if (seen.Add(b.Tile) && !NoSunrise(sim, b.Tile))
                    return false;
            return true;
        }

        static bool NoSunrise(IPlanetSimulation sim, int tile)
        {
            const double rad = Math.PI / 180.0;
            SkyReport sky = sim.DescribeSky(tile, 0.0, 0.0);
            return sky.Valid && !sky.TidallyLocked && SunPath.DaylightFraction(sky.LatitudeDeg * rad, sky.DeclinationDeg * rad) <= 0.0;
        }

        static Advice BrownoutAdvice(IPlanetSimulation sim, Action showStorage, Action showSolar, string solarLabel)
        {
            if (!BrownoutNow(sim))
                return null;
            string text = BrownoutText(sim, out bool storage);
            if (!storage && text != PolarNightText && PanelsOnOrderCover(sim, out int ordered))
                return new Advice { Text = $"Brownout: the colony needs more power than it makes. {ordered} solar panel{(ordered == 1 ? " is" : "s are")} on order, enough to cover it. "
                                           + "Robots take no orders while the power is out: speed up time until there is enough sun." };
            Action act = storage ? showStorage : text == PolarNightText ? null : showSolar;
            return new Advice { Text = text, ButtonLabel = act != null ? (storage ? "Storage" : solarLabel) : null, ButtonAction = act };
        }

        /// <summary>Margin on the panels ordered against a brownout: the 30 % the landing setup's Skip button uses (KI-36) [rule].</summary>
        const double BrownoutPanelMargin = 1.3;

        /// <summary>The panels still being built make up for what the last day lacked, by their yearly average. More would only use up the free slots: the robot network is down in a brownout.</summary>
        static bool PanelsOnOrderCover(IPlanetSimulation sim, out int ordered)
        {
            ordered = 0;
            double watts = 0.0;
            foreach (BuildingRecord b in sim.CaptureState().Buildings)
                if (b.Type == BuildingType.SolarPanel && b.UnderConstruction)
                {
                    ordered++;
                    watts += PanelDayAverageW(sim, b.Tile);
                }
            if (ordered == 0)
                return false;
            DayFlow(sim, out double made, out double need);
            return watts >= BrownoutPanelMargin * Math.Max(0.0, Math.Max(need, sim.DemandW) - made);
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

        /// <summary>
        /// A charger near work that robots keep leaving to charge (at least 3% of all robot time over 30 days, the biggest saving): the build tool's own button on a tile that passes its
        /// check now, or the power line first on a tile the wired grid does not reach. No line when neither can be done now (no button that cannot succeed).
        /// </summary>
        static Advice ChargerNearWorkLine(IPlanetSimulation sim)
        {
            ChargerNearWork c = sim.ChargerNearWorkAdvice();
            int tile = c.Tile;
            if (c.Kind == ChargerNearWorkKind.Build)
                return new Advice { Text = c.Text, ButtonLabel = $"Build charger on tile {tile}", ButtonAction = () => ReachAdviceCache.BuildCharger(sim, tile) };
            if (c.Kind != ChargerNearWorkKind.PowerLine)
                return null;
            var wire = ReachAdviceCache.PlanWire(sim, tile);
            if (wire.Action == null)
                return null;   // no wire can be ordered toward it now, or one is being built: nothing to click
            string text = wire.To == tile ? c.Text : c.Text + " " + wire.Line;
            return new Advice { Text = text, ButtonLabel = wire.Label, ButtonAction = wire.Action };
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
