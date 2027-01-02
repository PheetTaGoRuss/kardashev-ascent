using System;
using System.Collections.Generic;
using System.Linq;
using KardashevAscent.Simulation.Logistics;
using KardashevAscent.Simulation.Robots;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>
    /// What a haul really costs a robot (logistics on the climb and weather costs, decided 2026-11-24, director delegated;
    /// docs/design/logistics-routes.md). The planner chooses sources by this cost, not by driving hours alone: a source up a mountain or in the
    /// cold costs more than one on the flat in mild air. All numbers are game rules, TBD, built on the climb term (KI-42) and the robot
    /// weather rules (KI-43).
    /// </summary>
    public sealed partial class PlanetSimulation
    {
        /// <summary>The energy of one leg of a haul, Wh, split by cause.</summary>
        public readonly struct HaulLeg
        {
            public readonly double Hours, DriveWh, ClimbWh, HeaterWh;
            /// <summary>The lowest body (and battery) temperature on the leg, C: the battery keeps the capacity share of that temperature (one lumped body).</summary>
            public readonly double MinBodyC;
            public HaulLeg(double hours, double drive, double climb, double heater, double minBodyC = RobotThermal.ShelterBatteryC) { Hours = hours; DriveWh = drive; ClimbWh = climb; HeaterWh = heater; MinBodyC = minBodyC; }
            public double TotalWh => DriveWh + ClimbWh + HeaterWh;
            public bool Reachable => !double.IsInfinity(Hours);
        }

        /// <summary>One leg of a haul from one tile to another with this much cargo (loaded out, empty back).</summary>
        public HaulLeg HaulLegCost(int from, int to, double cargoKg)
        {
            if (Routes == null || from == to) return new HaulLeg(0.0, 0.0, 0.0, 0.0);
            bool memo = stagingStopsMemoOn && legAnomalyK == null;
            var key = (from, to, BitConverter.DoubleToInt64Bits(cargoKg));
            if (memo && legCostMemo.TryGetValue(key, out HaulLeg known)) return known;
            List<int> route = Routes.Route(from, to);
            HaulLeg leg = route == null ? new HaulLeg(double.PositiveInfinity, 0.0, 0.0, 0.0) : LegAlong(from, route, cargoKg);
            if (memo) legCostMemo[key] = leg;
            return leg;
        }

        /// <summary>Legs worked out during one robot assignment (the same game hour, nothing built or moved, no forecast air): each one is the same every time it is asked for.</summary>
        readonly Dictionary<(int, int, long), HaulLeg> legCostMemo = new Dictionary<(int, int, long), HaulLeg>();
        /// <summary>The air at a tile at an exact game time, during the same memo window. Routes from one start share their first tiles and reach them at the same
        /// times (the same hop hours summed in the same order), so the air there is read once (perf 2026-12-09: Viridia's hourly payload searches read the
        /// air 2.2 million times in one tick, each a Kepler solve).</summary>
        readonly Dictionary<(int, long), double> legAirMemo = new Dictionary<(int, long), double>();

        /// <summary>The energy of driving a given route (the tiles after the start, in order) with this much cargo.</summary>
        /// <summary>When set, the air along a leg is the climate plus this forecast anomaly (K) for the tile and the hours ahead (the per-leg check of KI-46 uses the forecast where it is known).</summary>
        Func<int, double, double> legAnomalyK;

        HaulLeg LegAlong(int from, List<int> route, double cargoKg, double startDelayHours = 0.0)
        {
            double clock = TimeHours + startDelayHours;
            double hours = 0.0, drive = 0.0, climb = 0.0, heater = 0.0;
            double power = cargoKg > 0.0 ? Routes.DrivePowerW * HaulPhysics.LoadFactor(HaulPhysics.DefaultRobotMassKg, cargoKg) : Routes.DrivePowerW;
            double[] heights = ClimbEnabled ? TileHeightsM() : null;
            // the climb is planned at the high end of the relief range until the terrain is surveyed (decided 2026-11-24)
            double scale = ClimbScale();
            bool insulated = AnyInsulatedRobot() && (PlanningHauler()?.Has(RobotModule.ThermalInsulation) ?? false);   // plans are made for the colony's best hauler (insulated or not), not a plain robot
            int at = from;
            double bodyC = RobotThermal.ShelterBatteryC, minBodyC = bodyC;
            foreach (int t in route)
            {
                double step = Routes.HopHoursAt(t);
                hours += step;
                drive += power * step;
                if (heights != null)
                    climb += HaulPhysics.ClimbEnergyWh(HaulPhysics.DefaultRobotMassKg, cargoKg, SurfaceGravityMs2, heights[t] - heights[at], 1.0) * HaulPhysics.ClimbEffortShare * scale;
                // one lumped body: a leg starts at a charger or shelter (body at the shelter temperature) and the body cools along the way, so the heater only runs once it would pass its limit
                double airC;
                if (!stagingStopsMemoOn || LegacyPathsForTests) airC = DiurnalAirTemperatureAt(t, clock);
                else
                {
                    var airKey = (t, BitConverter.DoubleToInt64Bits(clock));
                    if (!legAirMemo.TryGetValue(airKey, out airC)) legAirMemo[airKey] = airC = DiurnalAirTemperatureAt(t, clock);
                }
                var lump = RobotThermal.Step(bodyC, airC + (legAnomalyK != null ? legAnomalyK(t, clock - TimeHours) : 0.0), step, 1.0, insulated, power, true, false);
                heater += lump.HeaterW * step; bodyC = lump.BodyC; minBodyC = Math.Min(minBodyC, lump.MinC);
                clock += step;
                at = t;
            }
            // the battery pays the drive and the climb over the robot's drive efficiency (the planner assumes the least efficient robot)
            double eff = PlanningEfficiency;
            return new HaulLeg(hours, drive / eff, climb / eff, heater, minBodyC);
        }

        public string HaulCostText(int from, int to, double cargoKg)
        {
            var (o, back) = HaulTripCost(from, to, cargoKg);
            if (!o.Reachable) return "no route";
            HaulPlan plan = PlanHaul(from, to, cargoKg);
            string staging = !plan.Feasible ? " · REFUSED: no chain of legs between chargers or shelters fits the battery"
                           : plan.Stops.Count == 0 ? " · direct" : " · staged via tile " + string.Join(", ", plan.Stops);
            double drive = o.DriveWh + back.DriveWh, climb = o.ClimbWh + back.ClimbWh, heater = o.HeaterWh + back.HeaterWh;
            string legInfo = "";
            if (plan.Feasible)
            {
                var (a, b, wh) = LongestLeg(from, to, plan.Stops, cargoKg);
                legInfo = $" · longest leg tile {a} to {b}: {wh:0} Wh of {LegBudgetFor(HaulLegCost(a, b, cargoKg)):0} Wh the battery gives per leg (a longer leg leaves less for the load)";
            }
            var (delay, saved) = BestHaulStart(from, to, cargoKg);
            string start = delay > 0.0 && saved > 0.05 * Math.Max(1.0, heater) && saved > 20.0 ? $" · starting in {delay:0} h would save {saved:0} Wh of heater" : "";
            return $"{o.Hours + back.Hours:0} h, {drive + climb + heater:0} Wh round trip (driving {drive:0}, climbing {climb:0}, heater {heater:0}){staging}{start}{legInfo}";
        }

        /// <summary>The longest loaded leg of a planned haul, with its tiles and energy: drive energy scales with the carried mass, so the longest leg sets how much load a trip can take.</summary>
        public (int From, int To, double Wh) LongestLeg(int from, int to, IReadOnlyList<int> stops, double cargoKg)
        {
            var nodes = new List<int> { from };
            if (stops != null) nodes.AddRange(stops);
            nodes.Add(to);
            int bestA = from, bestB = to; double best = 0.0;
            for (int i = 0; i + 1 < nodes.Count; i++)
            {
                double wh = HaulLegCost(nodes[i], nodes[i + 1], cargoKg).TotalWh;
                if (wh > best) { best = wh; bestA = nodes[i]; bestB = nodes[i + 1]; }
            }
            return (bestA, bestB, best);
        }

        /// <summary>
        /// How a haul gets there (L2, decided 2026-11-24): the stops (chargers and shelters) it is staged through, and whether any chain of legs fits the battery.
        /// A leg fits when its energy (driving, climb at the high end of the relief range, heater) is at most the usable charge of the biggest battery
        /// in the workforce above the return-to-charge level. Robots recharge at the stops with the existing charging rules.
        /// </summary>
        public readonly struct HaulPlan
        {
            public readonly bool Feasible;
            public readonly List<int> Stops;
            public readonly double Hours;
            public HaulPlan(bool feasible, List<int> stops, double hours) { Feasible = feasible; Stops = stops; Hours = hours; }
        }

        /// <summary>The stops a haul can be staged through: the lander, workshops and battery yards, and charging stations (and bays) that have power.</summary>
        HashSet<int> StagingStops()
        {
            if (stagingStopsMemoOn) return stagingStopsMemo ??= BuildStagingStops();
            return BuildStagingStops();
        }

        /// <summary>
        /// While robots are assigned (Settle), nothing is built, finished or wired, so the stops are worked out once for the whole assignment instead of on every haul check
        /// (a profile of a ten-year Viridia run had three quarters of the step in this set, rebuilt for every robot and order).
        /// </summary>
        bool stagingStopsMemoOn; HashSet<int> stagingStopsMemo;

        HashSet<int> BuildStagingStops()
        {
            var tiles = new HashSet<int> { BaseTileId };
            foreach (var b in batteries) if (!Build.IsQueued(b.Tile, b.Slot)) tiles.Add(b.Tile);
            foreach (var c in stations) if (!Build.IsQueued(c.Tile, c.Slot) && WiredOrOff(c)) tiles.Add(c.Tile);
            foreach (var w in workshops) if (!Build.IsQueued(w.Tile, w.Slot)) tiles.Add(w.Tile);
            return tiles;
        }

        /// <summary>The smallest load worth sending, kg (game rule, TBD, decided 2026-11-26): below this a trip is not worth the handling.</summary>
        public const double MinHaulLoadKg = 5.0;

        readonly Dictionary<(int From, int To, long Full), (double Stamp, double Kg)> payloadCache = new Dictionary<(int, int, long), (double, double)>();

        /// <summary>
        /// The most cargo one robot can take from one tile to another through the stops, kg: the full load if it fits, else the largest load that does, down to
        /// <see cref="MinHaulLoadKg"/>, else 0 (decided 2026-11-26: the old floor of a quarter load made far kits unhaulable; drive power scales with the carried mass, so a smaller
        /// load always costs less energy, down to the empty robot, and more trips are the honest cost). 0 means even the minimum load does not fit: the empty round trip is out of reach.
        /// </summary>
        public double FeasiblePayloadKg(int from, int to, double fullKg)
        {
            var key = (from, to, (long)Math.Round(fullKg * 100.0));
            if (payloadCache.TryGetValue(key, out var c) && TimeHours - c.Stamp < 1.0 && TimeHours >= c.Stamp) return c.Kg;
            double result = SearchPayload(from, to, fullKg);
            payloadCache[key] = (TimeHours, result);
            return result;
        }

        double SearchPayload(int from, int to, double fullKg)
        {
            if (fullKg <= 0.0) return 0.0;
            if (PlanHaul(from, to, fullKg).Feasible) return fullKg;
            double bad = fullKg;
            double good = -1.0;
            while (bad / 2.0 >= MinHaulLoadKg)
            {
                double x = bad / 2.0;
                if (PlanHaul(from, to, x).Feasible) { good = x; break; }
                bad = x;
            }
            if (good < 0.0)
            {
                double min = Math.Min(MinHaulLoadKg, fullKg);
                if (!PlanHaul(from, to, min).Feasible) return 0.0;
                good = min;
            }
            for (int k = 0; k < 8; k++)   // bisect between the load that fits and the one that does not (a heavier load never needs less energy)
            {
                double mid = 0.5 * (good + bad);
                if (PlanHaul(from, to, mid).Feasible) good = mid; else bad = mid;
            }
            return good;
        }

        /// <summary>Why a haul can or cannot be done: a small structured reason the interface turns into a why? chain (UI stage 5), not text to parse.</summary>
        public enum HaulWhyKind { Ok, NoRoute, NoStartStop, NoEndStop, LegTooLong, StopLost, StormForecast }

        public readonly struct HaulWhy
        {
            public readonly HaulWhyKind Kind;
            /// <summary>The energy of the longest leg the haul needs (the loaded leg from pick-up to drop), Wh, and what one charge gives, Wh.</summary>
            public readonly double NeedWh, BudgetWh;
            /// <summary>The planned stop that lost power or is gone, for <see cref="HaulWhyKind.StopLost"/>.</summary>
            public readonly int StopTile;
            public HaulWhy(HaulWhyKind kind, double need, double budget, int stop = -1) { Kind = kind; NeedWh = need; BudgetWh = budget; StopTile = stop; }
        }

        /// <summary>The reason behind a haul's plan. <paramref name="plannedStops"/> are the stops it was planned through, to tell a stop that was lost.</summary>
        public HaulWhy WhyHaul(int from, int to, double cargoKg, IReadOnlyList<int> plannedStops = null)
        {
            double budget = LegBudgetWh;
            if (Routes == null || Routes.Route(from, to) == null) return new HaulWhy(HaulWhyKind.NoRoute, 0.0, budget);
            var stops = StagingStops();
            if (plannedStops != null)
                foreach (int s in plannedStops)
                    if (!stops.Contains(s)) return new HaulWhy(HaulWhyKind.StopLost, 0.0, budget, s);
            if (PlanHaul(from, to, cargoKg).Feasible) return new HaulWhy(HaulWhyKind.Ok, 0.0, budget);
            bool Fits(int a, int b2, double kg) => LegFits(a, b2, kg);
            bool startOk = false, endOk = false;
            foreach (int st in stops) { startOk |= Fits(st, from, 0.0); endOk |= Fits(to, st, 0.0); }
            // what one charge must cover with no stop at the pick-up or the drop: the run out empty, the loaded leg, the run home (cheapest stop each way)
            double runOut = double.MaxValue, runHome = double.MaxValue;
            foreach (int st in stops) { runOut = Math.Min(runOut, st == from ? 0.0 : HaulLegCost(st, from, 0.0).TotalWh); runHome = Math.Min(runHome, st == to ? 0.0 : HaulLegCost(to, st, 0.0).TotalWh); }
            double need = HaulLegCost(from, to, cargoKg).TotalWh + (double.IsInfinity(runOut) || runOut == double.MaxValue ? 0.0 : runOut) + (runHome == double.MaxValue ? 0.0 : runHome);
            return new HaulWhy(!startOk ? HaulWhyKind.NoStartStop : !endOk ? HaulWhyKind.NoEndStop : HaulWhyKind.LegTooLong, need, budget);
        }

        /// <summary>The drive efficiency a plan assumes: the lowest of the colony's robots (1 with none).</summary>
        double PlanningEfficiency
        {
            get
            {
                if (stagingStopsMemoOn && planEfficiencyMemo.HasValue) return planEfficiencyMemo.Value;   // robots do not change while work is handed out
                double e = 1.0; bool any = false;
                foreach (Robot r in Workforce.Robots) { double x = r.Attribute(RobotAttribute.EnergyEfficiency); if (x > 0.0) { e = any ? Math.Min(e, x) : x; any = true; } }
                double result = Math.Max(0.05, e);
                if (stagingStopsMemoOn) planEfficiencyMemo = result;
                return result;
            }
        }

        /// <summary>The climb is planned at the high end of the relief range until the terrain is surveyed; the factor is the same for every leg of one assignment pass.</summary>
        double ClimbScale()
        {
            if (stagingStopsMemoOn && climbScaleMemo.HasValue) return climbScaleMemo.Value;
            var high = HighestPointEstimate;
            double scale = ReliefPlanningScale(high);
            if (stagingStopsMemoOn) climbScaleMemo = scale;
            return scale;
        }

        double? planEfficiencyMemo, climbScaleMemo;

        long coldShareHour = long.MinValue; double coldShare = 1.0, coldShareMargin = -1.0;

        /// <summary>
        /// The share of a battery that is usable out in the cold (Weather W8): a battery loses capacity when cold, and a heater only holds it at the
        /// operating limit (-20 C), so in the coldest hour of the next day at the base a leg gets the capacity factor at that limit. 1 in mild air.
        /// A field campaign on Mars lost robots whose legs were planned against the full capacity.
        /// </summary>
        double ColdCapacityShare()
        {
            long hour = (long)Math.Floor(TimeHours);
            double margin = ColdMarginC;
            if (hour == coldShareHour && margin == coldShareMargin) return coldShare;
            coldShareHour = hour; coldShareMargin = margin;
            double coldest = double.MaxValue;
            if (HasWeather && ForecastPlanningEnabled) coldest = PessimisticLowC();   // P2: the forecast low for today and tomorrow at the pessimistic bound
            else for (int k = 0; k < 12; k++) coldest = Math.Min(coldest, DiurnalAirTemperatureAt(BaseTileId, TimeHours + k * 2.0) - margin);
            coldShare = RobotBattery.ColdCapacityFactor(Math.Max(RobotThermal.OperatingMinC, coldest));
            return coldShare;
        }

        int insulatedVersion = -1, insulatedCount = -1; bool anyInsulated;

        /// <summary>True when some robot has the thermal insulation module (kept against the crew's module changes, so plain colonies pay nothing).</summary>
        bool AnyInsulatedRobot()
        {
            var robots = Workforce.Robots;
            if (insulatedVersion == Robot.ModulesVersion && insulatedCount == robots.Count) return anyInsulated;
            anyInsulated = false;
            foreach (Robot r in robots) if (r.Has(RobotModule.ThermalInsulation)) { anyInsulated = true; break; }
            insulatedVersion = Robot.ModulesVersion; insulatedCount = robots.Count;
            return anyInsulated;
        }

        /// <summary>
        /// The robot hauls are planned for ([rule] TBD, decided 2026-12-02): the one with the most usable charge in the cold, its battery (as it is now) times its cold capacity share (an insulated robot
        /// keeps its battery warmer). With no insulated robot this is the one with the biggest battery, the first of equals, exactly as before. Null with no robots.
        /// </summary>
        Robot PlanningHauler()
        {
            if (planningFor != null) return planningFor;
            bool insulatedColony = AnyInsulatedRobot();
            Robot best = null; double bestWh = double.NegativeInfinity;
            foreach (Robot r in Workforce.Robots)
            {
                double wh = r.Battery.CapacityWh;
                if (insulatedColony)
                {
                    double bodyC = r.Has(RobotModule.ThermalInsulation) ? Math.Max(RobotThermal.OperatingMinC, RobotTech.InsulatedBatteryC) : RobotThermal.OperatingMinC;
                    wh *= RobotBattery.ColdCapacityFactor(bodyC);
                }
                if (wh > bestWh) { bestWh = wh; best = r; }
            }
            return best;
        }

        /// <summary>
        /// Usable charge for one leg given the temperature the body reaches on it (one lumped body, 2026-11-26): the battery has the body temperature, so a short leg out of shelter keeps
        /// most of its capacity and only a leg long enough for the body to reach its cold limit gets the cold-limit share. Infinity when the colony has no robots.
        /// </summary>
        public double LegBudgetFor(HaulLeg leg)
        {
            double best = PlanningHauler()?.Battery.CapacityWh ?? 0.0;
            if (best <= 0.0) return double.PositiveInfinity;
            return best * (RobotSpecs.ResumeWorkFraction - RobotSpecs.ReturnToChargeFraction) * Math.Min(RobotBattery.ColdCapacityFactor(leg.MinBodyC), adviceColdShareCap);
        }

        /// <summary>Usable charge for one leg between stops, Wh (infinity when the colony has no robots: nothing to limit).</summary>
        public double LegBudgetWh
        {
            get
            {
                double best = PlanningHauler()?.Battery.CapacityWh ?? 0.0;
                return best <= 0.0 ? double.PositiveInfinity : best * (RobotSpecs.ResumeWorkFraction - RobotSpecs.ReturnToChargeFraction) * Math.Min(ColdCapacityShare(), adviceColdShareCap);   // a robot sets off from the 80 % charge and keeps its 20 % floor
            }
        }

        readonly Dictionary<(int, int, int), HaulPlan> haulPlanCache = new Dictionary<(int, int, int), HaulPlan>();
        int haulPlanStamp = int.MinValue, haulPlanStops = -1;

        public HaulPlan PlanHaul(int from, int to, double cargoKg)
        {
            // plans are remembered for a game hour (the heater follows the weather) and while the stops are the same
            long pk = SimProfile.Start();
            int stamp = (int)TimeHours, stopCount = StagingStops().Count * 1000 + StagingStops().Sum();
            SimProfile.Stop("PlanHaul:stops", pk);
            if (stamp != haulPlanStamp || stopCount != haulPlanStops) { haulPlanCache.Clear(); haulPlanStamp = stamp; haulPlanStops = stopCount; }
            var key = (from, to, (int)Math.Round(cargoKg / 10.0));
            pk = SimProfile.Start();
            if (!haulPlanCache.TryGetValue(key, out HaulPlan plan)) { haulPlanCache[key] = plan = ComputeHaulPlan(from, to, cargoKg); SimProfile.Stop("PlanHaul:compute", pk); }
            return plan;
        }

        /// <summary>A battery this much smaller than the one hauls are planned for gets its own plan ([rule] TBD).</summary>
        const double OwnPlanBelowShare = 0.95;
        Robot planningFor;
        readonly Dictionary<(int, int, int, int), HaulPlan> ownHaulPlanCache = new Dictionary<(int, int, int, int), HaulPlan>();

        /// <summary>True when this robot's battery is clearly smaller than the one <see cref="PlanHaul"/> plans for (a sodium battery beside lithium ones, or a worn one).</summary>
        bool NeedsOwnPlan(Robot r)
        {
            Robot big = PlanningHauler();
            return r != null && big != null && r.Battery.CapacityWh < OwnPlanBelowShare * big.Battery.CapacityWh;
        }

        /// <summary>
        /// The plan for the robot that carries the load. The shared plan is made for the biggest battery of the colony; a robot with a smaller one could not drive its legs, turned back halfway to
        /// charge and set out again, for ever (found 2027-01-02, Mars: sodium robots on a 24 h direct leg beside a line of chargers 4 h apart).
        /// </summary>
        public HaulPlan PlanHaulFor(Robot r, int from, int to, double cargoKg)
        {
            HaulPlan shared = PlanHaul(from, to, cargoKg);   // also clears the remembered plans when the hour or the stops changed
            if (ownPlanStamp != haulPlanStamp || ownPlanStops != haulPlanStops) { ownHaulPlanCache.Clear(); ownPlanStamp = haulPlanStamp; ownPlanStops = haulPlanStops; }
            if (!shared.Feasible || !NeedsOwnPlan(r)) return shared;
            var key = (from, to, (int)Math.Round(cargoKg / 10.0), r.Id);
            if (ownHaulPlanCache.TryGetValue(key, out HaulPlan own)) return own;
            planningFor = r;
            try { own = ComputeHaulPlan(from, to, cargoKg); }
            finally { planningFor = null; }
            return ownHaulPlanCache[key] = own;
        }

        int ownPlanStamp = int.MinValue, ownPlanStops = -1;

        /// <summary>The leg rule behind every haul refusal: one charge (with its reserve and the heater) covers the drive from one tile to another carrying this much.</summary>
        bool LegFits(int a, int b, double kg) { if (a == b) return true; var leg = HaulLegCost(a, b, kg); return leg.Reachable && leg.TotalWh <= LegBudgetFor(leg); }

        /// <summary>How much of one charge is left over on a leg (negative: it does not fit); -infinity when there is no route.</summary>
        double LegMarginWh(int a, int b, double kg)
        {
            if (a == b) return double.PositiveInfinity;
            var leg = HaulLegCost(a, b, kg);
            return leg.Reachable ? LegBudgetFor(leg) - leg.TotalWh : double.NegativeInfinity;
        }

        HaulPlan ComputeHaulPlan(int from, int to, double cargoKg, int extraStop = -1)
        {
            if (Routes == null) return new HaulPlan(false, new List<int>(), double.PositiveInfinity);
            double budget = LegBudgetWh;
            var stops = new List<int>(StagingStops());
            if (extraStop >= 0 && !stops.Contains(extraStop)) stops.Add(extraStop);   // a charger that is not built yet (advice only)
            stops.Sort();
            bool Fits(int a, int b2, double kg) => LegFits(a, b2, kg);
            // the robot starts at a stop and must be able to reach the pick-up, and to get back to a stop after the drop
            bool startOk = false, endOk = false;
            foreach (int st in stops) { startOk |= Fits(st, from, 0.0); endOk |= Fits(to, st, 0.0); }
            if (!startOk || !endOk) return new HaulPlan(false, new List<int>(), double.PositiveInfinity);
            // A safety rule (KI-46, decided 2026-11-25): a robot is on one charge from the stop it leaves until the next stop. The empty run to the pick-up counts with the
            // first loaded leg when the pick-up is not itself a stop, and the run home from the drop counts with the last loaded leg when the drop is not a stop.
            double startWh = double.MaxValue, endWh = double.MaxValue;
            foreach (int st in stops) { startWh = Math.Min(startWh, st == from ? 0.0 : HaulLegCost(st, from, 0.0).TotalWh); endWh = Math.Min(endWh, st == to ? 0.0 : HaulLegCost(to, st, 0.0).TotalWh); }
            // shortest chain from the pick-up to the drop over the stops, loaded legs only
            var nodes = new List<int> { from };
            foreach (int st in stops) if (st != from && st != to) nodes.Add(st);
            nodes.Add(to);
            int n = nodes.Count;
            var dist = new double[n]; var prev = new int[n]; var done = new bool[n];
            for (int i = 0; i < n; i++) { dist[i] = double.PositiveInfinity; prev[i] = -1; }
            dist[0] = 0.0;
            // An energy floor for a leg (perf, 2026-12-09, exact): its drive alone is the loaded drive power over its route's hours (the same route), and no leg's
            // budget is above one full charge at full cold capacity; a leg whose floor is above that ceiling can't fit, so its full cost is not worked out.
            double bestCapWh = PlanningHauler()?.Battery.CapacityWh ?? 0.0;
            double budgetCeilingWh = bestCapWh <= 0.0 ? double.PositiveInfinity
                : bestCapWh * (RobotSpecs.ResumeWorkFraction - RobotSpecs.ReturnToChargeFraction) * Math.Min(1.0, adviceColdShareCap);
            double loadedPowerW = cargoKg > 0.0 ? Routes.DrivePowerW * HaulPhysics.LoadFactor(HaulPhysics.DefaultRobotMassKg, cargoKg) : Routes.DrivePowerW;
            double driveEff = PlanningEfficiency;
            for (int iter = 0; iter < n; iter++)
            {
                int u = -1;
                for (int i = 0; i < n; i++) if (!done[i] && (u < 0 || dist[i] < dist[u])) u = i;
                if (u < 0 || double.IsInfinity(dist[u])) break;
                done[u] = true;
                // perf (2026-12-09), both exact: the drop's distance and path are final once it is settled; and a leg can't improve a node when its driving hours alone
                // (the same route, cargo-free, climb and heater only add) already reach that node's best, so its energy is not worked out
                if (u == n - 1 && !LegacyPathsForTests) break;
                for (int v = 0; v < n; v++)
                {
                    if (done[v]) continue;
                    if (!LegacyPathsForTests)
                    {
                        double hb = Routes.HoursBetween(nodes[u], nodes[v]);
                        if (dist[u] + hb * (1.0 - 1e-9) >= dist[v]) continue;
                        double floorWh = loadedPowerW * hb / driveEff * (1.0 - 1e-9) + (u == 0 ? startWh : 0.0) + (v == n - 1 ? endWh : 0.0);
                        if (floorWh > budgetCeilingWh) continue;
                    }
                    var leg = HaulLegCost(nodes[u], nodes[v], cargoKg);
                    double carried = leg.TotalWh + (u == 0 ? startWh : 0.0) + (v == n - 1 ? endWh : 0.0);
                    if (!leg.Reachable || carried > LegBudgetFor(leg)) continue;
                    double nd = dist[u] + leg.Hours + (Routes.DrivePowerW > 0.0 ? (leg.ClimbWh + leg.HeaterWh) / Routes.DrivePowerW : 0.0);
                    if (nd < dist[v]) { dist[v] = nd; prev[v] = u; }
                }
            }
            if (double.IsInfinity(dist[n - 1])) return new HaulPlan(false, new List<int>(), double.PositiveInfinity);
            var via = new List<int>();
            for (int i = prev[n - 1]; i > 0; i = prev[i]) via.Add(nodes[i]);
            via.Reverse();
            return new HaulPlan(true, via, dist[n - 1]);
        }

        /// <summary>
        /// When to start a haul to spend the least heater energy (decided 2026-11-24): the delay in hours, within one day, that minimises the heater
        /// energy of the whole round trip, and what it saves against starting now. Zero delay and zero saving when no start is better.
        /// </summary>
        public (double DelayHours, double SavedWh) BestHaulStart(int from, int to, double cargoKg)
        {
            if (Routes == null || DayLengthHours <= 0.0) return (0.0, 0.0);
            List<int> there = Routes.Route(from, to), back = Routes.Route(to, from);
            if (there == null || back == null) return (0.0, 0.0);
            double Heater(double delay)
            {
                var o = LegAlong(from, there, cargoKg, delay);
                return o.HeaterWh + LegAlong(to, back, 0.0, delay + o.Hours).HeaterWh;
            }
            double now = Heater(0.0), best = now, bestDelay = 0.0;
            for (int k = 1; k < 12; k++)
            {
                double d = DayLengthHours * k / 12.0, h = Heater(d);
                if (h < best - 1e-9) { best = h; bestDelay = d; }
            }
            return (bestDelay, now - best);
        }

        /// <summary>The round trip of a haul: loaded out, empty back.</summary>
        public (HaulLeg Out, HaulLeg Back) HaulTripCost(int from, int to, double cargoKg) => (HaulLegCost(from, to, cargoKg), HaulLegCost(to, from, 0.0));

        /// <summary>
        /// The cost the planner ranks sources by, in hours: the driving hours plus the extra energy of the climb and of the heater, as hours of
        /// flat driving at the drive power (Wh over W). Equal to the driving hours on flat ground in mild air.
        /// </summary>
        public double HaulCostHours(int from, int to, double cargoKg)
        {
            var plan = PlanHaul(from, to, cargoKg);
            return plan.Feasible ? plan.Hours : double.PositiveInfinity;
        }
    }
}
