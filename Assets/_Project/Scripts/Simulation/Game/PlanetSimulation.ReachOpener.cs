using System;
using System.Collections.Generic;
using System.Linq;
using KardashevAscent.Simulation.Robots;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>What kind of answer <see cref="ReachAdviceFor"/> gives, for a UI that acts on it (Workshop or a tile) instead of parsing text.</summary>
    public enum ReachKind { Nothing, InReach, OneCharger, ChargerChain, NoRoute, NoSpot, NeedsUpgrade, NeedsPowerLine }

    /// <summary>The structured form of <see cref="ReachOpener"/>: the kind, the tile to act on (-1 when none), the chargers the chain needs, and for an upgrade the energy figures (computed from the leg).</summary>
    public readonly struct ReachAdvice
    {
        public readonly ReachKind Kind; public readonly int Tile, Chargers; public readonly double NeedWh, OneChargeWh, UpgradedWh; public readonly string Text;
        public ReachAdvice(ReachKind kind, int tile, string text, int chargers = 0, double needWh = 0.0, double oneChargeWh = 0.0, double upgradedWh = 0.0)
        { Kind = kind; Tile = tile; Text = text; Chargers = chargers; NeedWh = needWh; OneChargeWh = oneChargeWh; UpgradedWh = upgradedWh; }
    }

    /// <summary>Read-only advice on reach and supply (no state changes; the UI and the bot read them).</summary>
    public sealed partial class PlanetSimulation
    {
        /// <summary>
        /// The tile where one charger (a charging station or an outpost) puts <paramref name="targetTile"/> within reach: with it standing, a chain of legs between stops fits one charge
        /// all the way to the target and back (the haul planner itself, so the same leg rule as the refusal). Tiles on the route from the nearest stop are tried; the one with the biggest margin
        /// (what is left of a charge on the tightest leg) wins. With none: tile -1 and the reason, naming the first of two chargers when two would do.
        /// </summary>
        public (int Tile, string Why) ReachOpener(int targetTile)
        {
            ReachAdvice a = ReachAdviceFor(targetTile);
            return (a.Tile, a.Text);
        }

        public ReachAdvice ReachAdviceFor(int targetTile)
        {
            if (!LogisticsEnabled || Routes == null || BaseTileId < 0 || targetTile < 0 || targetTile >= TileCount || targetTile == BaseTileId) return new ReachAdvice(ReachKind.Nothing, -1, "there is nothing to haul here");
            // the refusal itself: loads come from the base, so ask the haul planner whether the smallest load gets there (it counts the run out and the run home on one charge)
            if (ComputeHaulPlan(BaseTileId, targetTile, MinHaulLoadKg).Feasible) return new ReachAdvice(ReachKind.InReach, -1, "a load can already reach it from a charger");
            var stops = new List<int>(StagingStops());
            stops.Sort();
            int nearest = stops.OrderBy(st => Routes.HoursBetween(st, targetTile)).ThenBy(st => st).First();
            List<int> route = Routes.Route(nearest, targetTile);
            if (route == null || route.Count == 0) return new ReachAdvice(ReachKind.NoRoute, -1, "there is no route to it");
            bool CanStand(int t)
            {
                if (GetTile(t).IsWater || !IsOpenGround(t) || stops.Contains(t)) return false;
                for (int sl = 0; sl < SlotCount(t); sl++) if (CanPlace(BuildingType.ChargingStation, t, sl)) return true;
                return false;
            }
            // the loads tried, heaviest first: a tile that lets a heavier load through leaves the biggest margin
            double[] loads = { BasePayloadKg, BasePayloadKg / 2.0, BasePayloadKg / 4.0, BasePayloadKg / 8.0, BasePayloadKg / 16.0, BasePayloadKg / 32.0, MinHaulLoadKg };
            int best = -1; double bestLoad = 0.0, bestHours = double.PositiveInfinity;
            foreach (int t in route)
            {
                if (!CanStand(t)) continue;
                foreach (double load in loads)
                {
                    var plan = ComputeHaulPlan(BaseTileId, targetTile, load, t);
                    if (!plan.Feasible) continue;
                    if (load > bestLoad + 1e-9 || (Math.Abs(load - bestLoad) <= 1e-9 && (plan.Hours < bestHours - 1e-9 || (Math.Abs(plan.Hours - bestHours) <= 1e-9 && t < best)))) { best = t; bestLoad = load; bestHours = plan.Hours; }
                    break;
                }
            }
            if (best >= 0) return new ReachAdvice(ReachKind.OneCharger, best, null);

            // No single charger is enough. Walk toward the target: the standable tile nearest it that a robot can drive to and back from an existing stop on one charge (round trip, no load).
            // Tiles on the route from every stop are tried, and the tiles around each stop (a route may start through water or ground that cannot take a charger).
            bool WithinOneCharge(int t, out int from) { from = -1; foreach (int st in stops) if (LegFits(st, t, 0.0) && LegFits(t, st, 0.0)) { from = st; return true; } return false; }
            int stepping = -1, steppingFrom = -1; double steppingHours = double.PositiveInfinity;
            double closestStop = stops.Min(st => Routes.HoursBetween(st, targetTile));
            void Consider(int t)
            {
                if (!CanStand(t) || !WithinOneCharge(t, out int via)) return;
                double hours = Routes.HoursBetween(t, targetTile);
                if (hours < steppingHours - 1e-12 || (Math.Abs(hours - steppingHours) <= 1e-12 && t < stepping)) { stepping = t; steppingFrom = via; steppingHours = hours; }
            }
            foreach (int st in stops)
            {
                List<int> r = Routes.Route(st, targetTile);
                if (r != null) foreach (int t in r) Consider(t);
                var ring = new HashSet<int> { st }; var frontier = new List<int> { st };
                for (int depth = 0; depth < 2; depth++)
                {
                    var next = new List<int>();
                    foreach (int u in frontier) foreach (int v in Sphere.Neighbors[u]) if (ring.Add(v)) { next.Add(v); Consider(v); }
                    frontier = next;
                }
            }
            if (stepping >= 0 && steppingHours < closestStop - 1e-9)
            {
                // a rough count: each charger carries the robots about as far as this one does
                double leg = Math.Max(1e-6, Routes.HoursBetween(steppingFrom, stepping));
                int chargers = Math.Max(2, 1 + (int)Math.Ceiling(steppingHours / leg));
                return new ReachAdvice(ReachKind.ChargerChain, stepping, $"needs {chargers} chargers: first on tile {stepping}", chargers);
            }
            return WhyNoStep(stops, nearest, targetTile);
        }

        /// <summary>The specific reason no charger can be put on the way: what is around the stop nearest the target, and when the ground is fine but one charge is too short, the figures.</summary>
        ReachAdvice WhyNoStep(List<int> stops, int nearest, int targetTile)
        {
            int water = 0, closed = 0, noSlot = 0, unpowered = 0, total = 0;
            int toPower = -1; double toPowerHours = Routes.HoursBetween(nearest, targetTile);
            int nearestOpen = -1; double nearestOpenHours = double.PositiveInfinity;
            foreach (int v in Sphere.Neighbors[nearest])
            {
                total++;
                if (GetTile(v).IsWater) water++;
                else if (!IsOpenGround(v)) closed++;
                else if (!Enumerable.Range(0, SlotCount(v)).Any(sl => CanPlace(BuildingType.ChargingStation, v, sl)))
                {
                    // free ground the wired grid does not reach is not "full" (2026-12-04): a power line is what it lacks
                    if (WiredGrid && !IsPowered(v) && !IslandHasSource(v, true) && Enumerable.Range(0, SlotCount(v)).Any(sl => FootprintFor(BuildingType.ChargingStation, v, sl).All(f => GetBuilding(v, f) == BuildingType.None)))
                    {
                        unpowered++;
                        double h = Routes.HoursBetween(v, targetTile);
                        if ((h < toPowerHours - 1e-12 || (toPower >= 0 && Math.Abs(h - toPowerHours) <= 1e-12 && v < toPower)) && LegFits(nearest, v, 0.0) && LegFits(v, nearest, 0.0)) { toPower = v; toPowerHours = h; }
                    }
                    else noSlot++;
                }
                else
                {
                    // the open neighbour that leads toward the target (one that fits but points away is no answer; found 2026-12-01 on Mars: "needs 384 Wh, one charge gives 1368")
                    double h = Routes.HoursBetween(v, targetTile);
                    if (h < nearestOpenHours - 1e-12 || (Math.Abs(h - nearestOpenHours) <= 1e-12 && v < nearestOpen)) { nearestOpen = v; nearestOpenHours = h; }
                }
            }
            if (toPower >= 0) return new ReachAdvice(ReachKind.NeedsPowerLine, toPower, $"run a power line to tile {toPower} first");
            if (water == total) return new ReachAdvice(ReachKind.NoSpot, -1, $"the tiles next to charger {nearest} are all water");
            if (nearestOpen < 0) return new ReachAdvice(ReachKind.NoSpot, -1, $"the tiles next to charger {nearest} cannot take a charger ({water} water, {closed} blocked, {noSlot} full, {unpowered} without power)");
            // the ground is fine; the nearest tile that could take a charger is still more than one charge away and back: the figures of its tighter direction
            HaulLeg legOut = HaulLegCost(nearest, nearestOpen, 0.0), legBack = HaulLegCost(nearestOpen, nearest, 0.0);
            HaulLeg leg = legOut.TotalWh >= legBack.TotalWh ? legOut : legBack;
            double oneCharge = LegBudgetFor(leg);
            // every open tile next to the charger points away from the target, or the one toward it fits after all: not a battery problem
            if (nearestOpenHours >= Routes.HoursBetween(nearest, targetTile) - 1e-9 || (legOut.TotalWh <= LegBudgetFor(legOut) && legBack.TotalWh <= LegBudgetFor(legBack)))
                return new ReachAdvice(ReachKind.NoSpot, -1, $"no tile toward it next to charger {nearest} can take a charger ({water} water, {closed} blocked, {noSlot} full, {unpowered} without power)");
            Robot planner = PlanningHauler();
            double capacity = planner != null ? planner.Battery.CapacityWh : RobotSpecs.BatteryCapacityWh;
            // a robot with a bigger battery and an insulation wrap: the same rule with its capacity and the warmer body (the leg's lowest body temperature, never under the insulated floor)
            double upgraded = capacity * RobotTech.BigBatteryFactor * (RobotSpecs.ResumeWorkFraction - RobotSpecs.ReturnToChargeFraction)
                              * Math.Min(RobotBattery.ColdCapacityFactor(Math.Max(leg.MinBodyC, RobotTech.InsulatedBatteryC)), adviceColdShareCap);
            return new ReachAdvice(ReachKind.NeedsUpgrade, nearestOpen,
                $"needs {leg.TotalWh:0} Wh, one charge gives {oneCharge:0} Wh; a robot with a Battery module and an Insulation wrap gives {upgraded:0} Wh",
                0, leg.TotalWh, oneCharge, upgraded);
        }

        double supplyProblemsHour = double.NegativeInfinity; int supplyProblemsQueue = -1;
        List<(int Site, string Problem)> supplyProblems = new List<(int, string)>();

        /// <summary>Every waiting building site that no load can reach, with the reason. Worked out at most once a game hour (and again when the queue changes).</summary>
        public IReadOnlyList<(int Site, string Problem)> SupplyProblems()
        {
            if (TimeHours >= supplyProblemsHour && TimeHours - supplyProblemsHour < 1.0 && supplyProblemsQueue == Build.QueueCount) return supplyProblems;
            supplyProblemsHour = TimeHours; supplyProblemsQueue = Build.QueueCount;
            var list = new List<(int, string)>();
            var seen = new HashSet<int>();
            foreach (var site in Build.Sites())
            {
                if (site.Tile == BaseTileId || !seen.Add(site.Tile)) continue;
                string problem = SupplyProblem(site.Tile);
                if (problem != null) list.Add((site.Tile, problem));
            }
            list.Sort((a, b) => a.Item1.CompareTo(b.Item1));
            supplyProblems = list;
            return supplyProblems;
        }
    }
}
