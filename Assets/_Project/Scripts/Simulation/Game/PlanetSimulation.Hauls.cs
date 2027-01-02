using System;
using System.Collections.Generic;
using System.Linq;
using KardashevAscent.Simulation.Climate;
using KardashevAscent.Simulation.Logistics;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>
    /// Hauls (mission operations 3.2, MO-03): hauls come from demand (a site short of a material on its tile, a depot
    /// stock target), never from player trips. Each is two stops of one robot: it loads at the source depot, drives with
    /// the cargo (more drive power, MO-04) and unloads at the target depot. The cargo is the robot's own place in the
    /// inventory, so it stays with the robot if the haul is interrupted.
    /// </summary>
    public sealed partial class PlanetSimulation
    {
        readonly HaulBook haulBook = new HaulBook();

        /// <summary>What a robot with a transport capacity of 1 can carry, kg. Candidate from the Apollo rover design payload (490 kg, NASA NSSDC; its operations handbook limit is about 440 kg); game rule, TBD.</summary>
        public const double BasePayloadKg = 490.0;

        /// <summary>Most hauls planned for one demand in a pass.</summary>
        const int MaxHaulsPerDemand = 4;

        /// <summary>Mines push their output home when it makes a full load (on by default; tests of a full store turn it off).</summary>
        public bool MinePushEnabled { get; set; } = true;

        /// <summary>Tests only: run the logistics passes the old way (a scan of the whole haul book per question) so a test can check the indexed way gives the
        /// same orders in the same order (perf, 2026-12-09).</summary>
        internal static bool LegacyPathsForTests;

        /// <summary>Loads on the same route ride along with a haul (see LoadRiders); off only for comparisons.</summary>
        public bool MixedLoadsEnabled { get; set; } = true;

        /// <summary>What this robot carries, kg: its base payload times its transport capacity.</summary>
        double PayloadKg(Robot r) => BasePayloadKg * r.Attribute(RobotAttribute.TransportCapacity);

        static WorkTask HaulTaskOf(HaulOrder o, int index = 0) =>
            new WorkTask(TaskKind.Haul, o.Stage == 0 ? o.FromTile : o.ToTile, o.Id * 2 + o.Stage, index);

        // ---- commands and read models ----

        /// <summary>Keep at least <paramref name="kg"/> of a material in a tile's depot: hauls are made until it is met. Zero removes the target.</summary>
        public bool SetStockTarget(int tileId, Material material, double kg)
        {
            if (tileId < 0 || tileId >= TileCount || kg < 0.0 || double.IsNaN(kg)) return false;
            haulBook.SetTarget(tileId, material, kg);
            kitTargetTiles.Remove(tileId);   // the player's target: the kit no longer moves the tile's targets
            return true;
        }

        public double StockTarget(int tileId, Material material) => haulBook.TargetAt(tileId, material);

        public IReadOnlyList<(int Tile, Material Material, double Kg)> StockTargets()
        {
            var list = new List<(int, Material, double)>();
            foreach (StockTarget t in haulBook.Targets()) list.Add((t.Tile, t.Material, t.Kg));
            return list;
        }

        /// <summary>The hauls under way: where from and to, what, how much, and who carries it once loaded.</summary>
        /// <summary>Why a haul is waiting (its plan no longer holds), or null; and the stops it is staged through.</summary>
        public string HaulBlockedReason(int haulId) { foreach (HaulOrder o in haulBook.Orders) if (o.Id == haulId) return o.Blocked; return null; }
        public (int Kind, double NeedWh, double BudgetWh, int StopTile) HaulWhyOf(int haulId)
        {
            foreach (HaulOrder o in haulBook.Orders)
                if (o.Id == haulId && o.WeatherWait && HaulStormWait(haulId) is var sw && sw.HasValue)
                    return ((int)HaulWhyKind.StormForecast, sw.Value.WindMs, sw.Value.ThresholdMs, sw.Value.Day);
                else if (o.Id == haulId) { var w = WhyHaul(o.FromTile, o.ToTile, o.Kg, o.Stops); return ((int)w.Kind, w.NeedWh, w.BudgetWh, w.StopTile); }
            return ((int)HaulWhyKind.Ok, 0.0, 0.0, -1);
        }

        public IReadOnlyList<int> HaulStops(int haulId) { foreach (HaulOrder o in haulBook.Orders) if (o.Id == haulId) return o.Stops; return new List<int>(); }

        public IReadOnlyList<(int Id, int From, int To, Material Material, double Kg, bool Loaded, int RobotId)> HaulOrders()
        {
            var list = new List<(int, int, int, Material, double, bool, int)>();
            foreach (HaulOrder o in haulBook.Orders) list.Add((o.Id, o.FromTile, o.ToTile, o.Material, o.Kg, o.Stage == 1, o.RobotId));
            return list;
        }

        // ---- planning (once a step) ----

        void PlanHauls()
        {
            if (!LogisticsEnabled)
                return;
            // Nothing is built, finished, wired or re-equipped while hauls are planned, so the stops, legs and planning robot are worked out once for the pass,
            // as during Settle (perf, 2026-12-09: every mine's payload check re-costed every stop-to-stop leg).
            if (LegacyPathsForTests || stagingStopsMemoOn) { PlanHaulsNow(); return; }
            stagingStopsMemoOn = true; stagingStopsMemo = null;
            try { PlanHaulsNow(); }
            finally { stagingStopsMemoOn = false; stagingStopsMemo = null; legCostMemo.Clear(); legAirMemo.Clear(); planEfficiencyMemo = null; climbScaleMemo = null; slotsUsedMemo.Clear(); }
        }

        /// <summary>Test hook: runs a question inside a planning pass (the stops, legs and the air along them are remembered for it, as when hauls are planned).</summary>
        internal T InPlanningPassForTests<T>(Func<T> question)
        {
            stagingStopsMemoOn = true; stagingStopsMemo = null;
            try { return question(); }
            finally { stagingStopsMemoOn = false; stagingStopsMemo = null; legCostMemo.Clear(); legAirMemo.Clear(); planEfficiencyMemo = null; climbScaleMemo = null; slotsUsedMemo.Clear(); }
        }

        void PlanHaulsNow()
        {
            // A carrier that is gone returns its load to where it came from; the others keep their delivery reserved.
            foreach (HaulOrder o in new List<HaulOrder>(haulBook.Orders))
            {
                if (o.Stage != 1) continue;
                if (o.LeadId >= 0 && !haulBook.Orders.Any(l => l.Id == o.LeadId && l.Stage == 1 && l.RobotId == o.RobotId && l.LeadId < 0)) o.LeadId = -1;   // its lead is gone: it is a haul of its own
                if (Workforce.GetRobot(o.RobotId) == null)
                {
                    inventories.Move(PlaceId.Cargo(o.RobotId), PlaceId.Depot(o.FromTile), o.Material, o.Kg);
                    haulBook.Remove(o.Id);
                }
                else if (o.LeadId < 0 && Workforce.ReservedRobotFor(HaulTaskOf(o)) == null)
                    Workforce.Reserve(o.RobotId, HaulTaskOf(o));
            }

            long pp0 = SimProfile.Start();
            PlanWreckRecovery();
            ClearEmptyWrecks();
            // What each tile still needs: the sites on it plus its stock targets.
            // Reservation order (decided 2026-11-26): sites under construction and plant inputs are planned first and keep stock back; stock targets are buffers, planned after and never keep stock back
            // from a site (a copper target at the base starved the first outpost kit).
            var wanted = new Dictionary<(int Tile, Material Material), double>();
            // The sites' own share, with the least dust tolerance of the sites on the tile that owe it (Construction.DustTolerance: a shortfall within it counts as there).
            var siteOnly = new Dictionary<(int Tile, Material Material), double>();
            var siteTol = new Dictionary<(int Tile, Material Material), double>();
            foreach (var site in Build.Sites())
            {
                foreach (var (m, kg) in Build.RemainingAt(site.Tile, site.Slot).Items())
                {
                    wanted[(site.Tile, m)] = (wanted.TryGetValue((site.Tile, m), out double w) ? w : 0.0) + kg;
                    siteOnly[(site.Tile, m)] = (siteOnly.TryGetValue((site.Tile, m), out double so) ? so : 0.0) + kg;
                    double tol = Construction.DustTolerance(site.Bill[m]);
                    siteTol[(site.Tile, m)] = siteTol.TryGetValue((site.Tile, m), out double st) ? Math.Min(st, tol) : tol;
                }
            }
            // An idle plant with a batch waiting wants its input at its tile (what its input buffer already holds counts).
            foreach (RefineryKind kind in new[] { RefineryKind.AluminaPlant, RefineryKind.Electrolyser, RefineryKind.Recycler })
            {
                foreach (var m in FinishedModules(kind))
                {
                    if (batches.ContainsKey(m)) continue;
                    RefineProcess? pending = PendingProcessAt(kind, m.Tile);
                    if (!pending.HasValue) continue;
                    RefineRecipe r = Refining.Of(pending.Value);
                    double need = r.InputKg - inventories.StockOf(InputOf(m))[r.Input];
                    if (need > 1e-9)
                        wanted[(m.Tile, r.Input)] = (wanted.TryGetValue((m.Tile, r.Input), out double w2) ? w2 : 0.0) + need;
                }
            }

            SimProfile.Stop("PlanHauls:wanted", pp0);
            long pp1 = SimProfile.Start();
            var siteWanted = new Dictionary<(int Tile, Material Material), double>(wanted);
            var targetWanted = new Dictionary<(int Tile, Material Material), double>();
            FollowKitTargets();
            foreach (StockTarget t in haulBook.Targets())
                targetWanted[(t.Tile, t.Material)] = (targetWanted.TryGetValue((t.Tile, t.Material), out double tw) ? tw : 0.0) + t.Kg;

            // Sources: tiles that hold a depot, nearest first by route hours. A tile keeps what its sites need itself (and, in the second phase, its own targets).
            var sources = new List<int> { BaseTileId };
            foreach (PlaceId p in inventories.Places)
                if (p.Kind == PlaceKind.Depot && !sources.Contains(p.Id)) sources.Add(p.Id);
            sources.Sort();
            double capacity = 1.0;   // plan loads the biggest hauler can carry
            foreach (Robot r in Workforce.Robots)
                if (RobotCatalog.CanDo(r.Kind, TaskKind.Haul, UnlockLevel))
                    capacity = Math.Max(capacity, r.Attribute(RobotAttribute.TransportCapacity));
            // Sources are ranked by what the haul really costs: driving hours plus the climb and the heater, as hours (logistics-routes.md).
            // A load a robot's battery cannot carry through the stops is split into smaller loads (more trips), down to the largest load that fits, at least MinHaulLoadKg (L5 2026-11-24, floor lifted 2026-11-26).
            // Memoised for this pass (2026-12-01): the planner asks every source for every demand, up to MaxHaulsPerDemand times and in both phases, and nothing
            // it reads changes during the pass; this was about half of a game year's wall time after milestone 2 (Viridia, 10-year profile). Same results.
            var payloadMemo = new Dictionary<(int, int), double>();
            var hoursMemo = new Dictionary<(int, int), double>();
            double PayloadBetween(int a, int b)
            {
                if (Routes == null) return 0.0;
                if (!payloadMemo.TryGetValue((a, b), out double kg)) payloadMemo[(a, b)] = kg = FeasiblePayloadKg(a, b, BasePayloadKg * capacity);
                return kg;
            }
            // A route with an order no hauler could start for a day is not planned again until that order moves or goes (2026-12-01): before, each stale order
            // stopped counting as on its way, so a new one was made every day; on Viridia ~3,300 orders piled up for one HV site no load could reach, held all the
            // base's iron and rock, and stopped every other build from year 5.6 (the 10-year run).
            var staleRoutes = new HashSet<(int, int)>();
            foreach (HaulOrder o in haulBook.Orders)
                if (o.Stage == 0 && o.RobotId < 0 && o.WreckId == 0 && o.Stale) staleRoutes.Add((o.FromTile, o.ToTile));
            double Hours(int a, int b)
            {
                if (Routes == null || staleRoutes.Contains((a, b))) return double.PositiveInfinity;
                if (!hoursMemo.TryGetValue((a, b), out double h)) hoursMemo[(a, b)] = h = HaulCostHours(a, b, PayloadBetween(a, b));
                return h;
            }

            // What the sites on a tile lack now (stock and loads on their way count).
            double SiteLack((int Tile, Material Material) k) =>
                (siteOnly.TryGetValue(k, out double sn) ? sn : 0.0) - StockAt(k.Tile)[k.Material] - haulBook.InFlightTo(k.Tile, k.Material);

            for (int phase = 0; phase < 2; phase++)
            {
                var allWanted = new Dictionary<(int Tile, Material Material), double>(siteWanted);
                if (phase == 1) foreach (var kv in targetWanted) allWanted[kv.Key] = (allWanted.TryGetValue(kv.Key, out double aw) ? aw : 0.0) + kv.Value;
                var keys = new List<(int Tile, Material Material)>(allWanted.Keys);
                keys.Sort((a, b) => a.Tile != b.Tile ? a.Tile.CompareTo(b.Tile) : ((int)a.Material).CompareTo((int)b.Material));
                var demands = new List<HaulDemand>();
                foreach (var k in keys)
                {
                    double need = phase == 0 ? siteWanted[k] : allWanted[k];
                    double lack = need - StockAt(k.Tile)[k.Material] - haulBook.InFlightTo(k.Tile, k.Material);
                    // Only what the depot has room for: a haul into a full store would leave the robot with its cargo.
                    double room = RoomAt(k.Tile, k.Material) - haulBook.InFlightTo(k.Tile, k.Material);
                    // The sites' part of the lack is not hauled while it is within the dust tolerance: Construction counts the material as there (2026-12-08, Viridia new game: a 5 g
                    // iron top-up every six hours to one tile for a year, ~28,000 robot-hours; this replaced the 2 g sliver loads of 2026-12-03). Holding small top-ups back while
                    // another material was missing was tried and dropped: in record-built Viridia runs it left 2 of 3 colonies stalled under 20 panels for a year.
                    double siteLack = SiteLack(k);
                    if (siteLack > 0.0 && siteLack <= siteTol[k]) lack -= siteLack;
                    lack = Math.Min(lack, room);
                    if (lack > HaulPlanner.DustKg) demands.Add(new HaulDemand(k.Tile, k.Material, lack));
                }
                if (demands.Count == 0) continue;
                var keep = phase == 0 ? siteWanted : allWanted;
                double Available(int tile, Material m) =>
                    StockAt(tile)[m] - (keep.TryGetValue((tile, m), out double kept) ? kept : 0.0) - haulBook.ReservedAt(tile, m);
                long pp2 = SimProfile.Start();
                var plannedHauls = HaulPlanner.Plan(demands, sources, Available, Hours, BasePayloadKg * capacity, MaxHaulsPerDemand, PayloadBetween);
                SimProfile.Stop("PlanHauls:Plan(routes)", pp2);
                var lackLeft = new Dictionary<(int Tile, Material Material), double>();
                foreach (HaulDemand d in demands) lackLeft[(d.Tile, d.Material)] = d.Kg;
                foreach (PlannedHaul h in plannedHauls)
                {
                    // [rule] 2026-12-08 (director): a stock-target load is at least MinHaulLoadKg unless it fills the target. Record-built Viridia 1805: the
                    // base's lithium target pulled each few grams a mine made as its own load, ~7,300 robot-hours a year on loads under 1 kg. Ore waits at the
                    // mine until it makes a load (mine push has the same floor). Sites (phase 0) are never held back by it.
                    double left = lackLeft.TryGetValue((h.To, h.Material), out double ll) ? ll : 0.0;
                    if (phase == 1 && h.Kg < MinHaulLoadKg - 1e-6 && h.Kg < left - 1e-6) continue;
                    lackLeft[(h.To, h.Material)] = left - h.Kg;
                    HaulOrder made = haulBook.Add(h.From, h.To, h.Material, h.Kg);
                    if (made != null) { made.Stops = PlanHaul(h.From, h.To, h.Kg).Stops; made.Cause = phase == 0 ? HaulCause.Site : HaulCause.StockTarget; }
                }
            }

            SimProfile.Stop("PlanHauls:demands+orders", pp1);
            long pp3 = SimProfile.Start();
            // Mines push their output (decided 2026-11-26): ore lying at a mine tile is hauled home when it makes at least one full load, or when the base has any waiting demand for it, even with no
            // stock target at the base. One haul at a time per (mine, ore), so the planner does not flood the route.
            // The book is read once into indexes (perf, 2026-12-09: three scans of every order per mine and ore were 160 ms a tick on a 35k-panel Mars);
            // the orders this pass adds update them, so every answer is the one the scans gave.
            var pushReserved = new Dictionary<(int Tile, Material Material), double>();
            var pushToBase = new Dictionary<Material, double>();
            var pushOpen = new HashSet<(int Tile, Material Material)>();
            if (MinePushEnabled)
                foreach (HaulOrder o in haulBook.Orders)
                {
                    if (o.Stage == 0 && o.WreckId == 0 && o.CountsAsOnTheWay)
                        pushReserved[(o.FromTile, o.Material)] = (pushReserved.TryGetValue((o.FromTile, o.Material), out double r) ? r : 0.0) + o.Kg;
                    if (o.ToTile != BaseTileId) continue;
                    if (o.CountsAsOnTheWay) pushToBase[o.Material] = (pushToBase.TryGetValue(o.Material, out double f) ? f : 0.0) + o.Kg;
                    if (o.WreckId == 0 && o.Stage == 0) pushOpen.Add((o.FromTile, o.Material));
                }
            foreach (int mine in MinePushEnabled ? sources : new List<int>())
            {
                if (mine == BaseTileId) continue;
                double load = double.NaN;   // the payload is worked out only for a mine that has ore to push (it was once computed for every depot every step: 40 % of a game year's wall time after milestone 2)
                foreach (Material m in Resources.Materials.Mined)
                {
                    if (m == Material.Rock) continue;
                    double kept = siteWanted.TryGetValue((mine, m), out double kw) ? kw : 0.0;
                    double rs = 0.0;
                    if (LegacyPathsForTests) rs = haulBook.ReservedAt(mine, m);
                    else pushReserved.TryGetValue((mine, m), out rs);
                    double avail = StockAt(mine)[m] - kept - rs;
                    if (avail <= 1e-6) continue;
                    if (double.IsNaN(load)) { long pq = SimProfile.Start(); load = PayloadBetween(mine, BaseTileId); SimProfile.Stop("minepush:payload", pq); }
                    if (load <= 0.0) break;
                    double toBase = LegacyPathsForTests ? haulBook.InFlightTo(BaseTileId, m) : pushToBase.TryGetValue(m, out double tb) ? tb : 0.0;
                    double baseLack = (siteWanted.TryGetValue((BaseTileId, m), out double bw) ? bw : 0.0) - StockAt(BaseTileId)[m] - toBase;
                    if (avail < load - 1e-6 && baseLack <= 1e-6) continue;
                    if (LegacyPathsForTests ? haulBook.Orders.Any(o => o.FromTile == mine && o.ToTile == BaseTileId && o.Material == m && o.WreckId == 0 && o.Stage == 0) : pushOpen.Contains((mine, m))) continue;
                    double room = RoomAt(BaseTileId, m) - toBase;
                    double kg = Math.Min(Math.Min(avail, load), room);
                    if (kg < MinHaulLoadKg - 1e-6 && kg < avail - 1e-6) continue;
                    if (kg <= HaulPlanner.DustKg) continue;
                    long po = SimProfile.Start();
                    HaulOrder made = haulBook.Add(mine, BaseTileId, m, kg);
                    if (made != null)
                    {
                        made.Stops = PlanHaul(mine, BaseTileId, kg).Stops; made.Cause = HaulCause.MinePush;
                        if (made.CountsAsOnTheWay)
                        {
                            pushReserved[(mine, m)] = rs + made.Kg;
                            pushToBase[m] = toBase + made.Kg;
                        }
                        pushOpen.Add((mine, m));
                    }
                    SimProfile.Stop("minepush:order", po);
                }
            }
            SimProfile.Stop("PlanHauls:minepush", pp3);
        }

        /// <summary>
        /// The first segment of a haul for a robot at its current tile (KI-46 at dispatch): the empty leg to the pickup plus the loaded leg to the first stop (or to the drop and then back to a charger
        /// when the haul is direct), with the lowest body temperature on it. Null for a haul already loaded (the robot is committed) or an unknown order.
        /// </summary>
        (double Wh, double MinC)? HaulSegmentNeedFor(Robot r, WorkTask t)
        {
            if (t.Slot % 2 != 0) return null;
            HaulOrder o = haulBook.Find(t.Slot / 2);
            if (o == null || o.Stage != 0 || Routes == null) return null;
            var plan = PlanHaulFor(r, o.FromTile, o.ToTile, o.Kg);
            if (!plan.Feasible) plan = PlanHaul(o.FromTile, o.ToTile, o.Kg);   // not with its battery: the shared plan's first leg says how much it lacks
            if (!plan.Feasible) return null;
            double wh = 0.0, minC = RobotThermal.ShelterBatteryC;
            if (r.Tile != o.FromTile) { var empty = HaulLegCost(r.Tile, o.FromTile, 0.0); if (!empty.Reachable) return null; wh += empty.TotalWh; minC = Math.Min(minC, empty.MinBodyC); }
            int next = plan.Stops.Count > 0 ? plan.Stops[0] : o.ToTile;
            var loaded = HaulLegCost(o.FromTile, next, o.Kg);
            if (!loaded.Reachable) return null;
            wh += loaded.TotalWh; minC = Math.Min(minC, loaded.MinBodyC);
            if (plan.Stops.Count == 0)
            {
                double back = double.MaxValue; var stops = StagingStops();
                foreach (int st in stops) { if (st == o.ToTile) { back = 0.0; break; } var leg = HaulLegCost(o.ToTile, st, 0.0); if (leg.Reachable && leg.TotalWh < back) { back = leg.TotalWh; minC = Math.Min(minC, leg.MinBodyC); } }
                if (back < double.MaxValue) wh += back;
            }
            return (wh, minC);
        }

        /// <summary>True when some hauler, with a full battery, could make the first segment of a waiting haul now (the dispatch check of KI-46 with the forecast air). An order that fails keeps waiting but is not counted as supply on its way.</summary>
        /// <summary>An order that no hauler could start for this long stops counting as supply on its way ([rule] TBD).</summary>
        /// <summary>A loaded haul with less than this left to unload (the smallest load a haul is planned for, MinHaulLoadKg) is returned to its source and ended ([rule] TBD).</summary>
        const double HaulDustKg = 5.0;

        const double HaulStaleHours = 24.0;

        bool HaulPickupReachable(HaulOrder o)
        {
            if (Routes == null || o.RobotId >= 0) return true;
            WorkTask t = HaulTaskOf(o);
            {
                foreach (Robot r in Workforce.Robots)
                {
                    if (!RobotCatalog.CanDo(r.Kind, TaskKind.Haul, UnlockLevel)) continue;
                    var need = HaulSegmentNeedFor(r, t);
                    if (!need.HasValue) continue;
                    double cap = r.Battery.CapacityWh * RobotBattery.ColdCapacityFactor(need.Value.MinC);
                    double reserve = RobotSpecs.ReturnToChargeFraction * cap;
                    if (need.Value.Wh * Workforce.HaulDispatchMargin <= cap - reserve + 1e-9) return true;
                }
                return false;
            }
        }

        /// <summary>
        /// KI-46 before each later leg (2026-11-26): a robot carrying a haul that has just reached one of the haul's stops (a charger or shelter) before the drop needs the battery for the next leg
        /// (to the next stop, or the drop and the way back to a charger) at its charge and body temperature now, 1.1 times the energy above the reserve. Returns the state of charge to charge to,
        /// or 0 when this tile is not a stop of its haul or no stop is ahead.
        /// </summary>
        /// <summary>The air anomaly (K) expected at a tile this many hours ahead: today's anomaly at a measured tile (or one in its weather region), damped by the day-to-day correlation, none beyond the forecast range.</summary>
        double ForecastAnomalyK(int tile, double hoursAhead)
        {
            if (!HasWeather) return 0.0;
            int src = ForecastSource(tile);
            if (src < 0) return 0.0;
            int k = (int)Math.Floor(Math.Max(0.0, hoursAhead) / 24.0);
            if (k > MaxForecastDays) return 0.0;
            WeatherModel.Spread s = WeatherModel.SpreadAt(Sphere.Latitude(src), YearFractionNow);
            return AnomalyAt(src).TemperatureK * Math.Pow(Math.Max(0.0, s.TemperatureRho), k);
        }

        double LegChargeShareFor(Robot r)
        {
            HaulOrder o = null;
            foreach (HaulOrder q in haulBook.Orders) if (q.Stage == 1 && q.RobotId == r.Id && q.LeadId < 0) { o = q; break; }
            if (o == null || Routes == null || r.Tile == o.ToTile) return 0.0;
            return LegShareFor(r, o, CargoKg(r));
        }

        /// <summary>
        /// The stops a loaded robot still has before the drop: those of its plan after the tile it stands on. Standing off the plan (it went to another charger, or a save from before the stops were
        /// driven), the haul is planned again from here; a charger it stands at becomes the plan's first stop, so the next leg is checked there too. Null: no plan, the quickest way.
        /// </summary>
        IReadOnlyList<int> HaulViaFor(Robot r, int tile)
        {
            HaulOrder o = null;
            foreach (HaulOrder q in haulBook.Orders) if (q.Stage == 1 && q.RobotId == r.Id && q.LeadId < 0) { o = q; break; }
            if (o == null || o.ToTile != tile || Routes == null) return null;
            int idx = o.Stops.IndexOf(r.Tile);
            if (NeedsOwnPlan(r) ? StagingStops().Contains(r.Tile) || (idx < 0 && r.Tile != o.FromTile) : idx < 0 && r.Tile != o.FromTile)
            {
                HaulPlan plan = PlanHaulFor(r, r.Tile, o.ToTile, CargoKg(r));
                if (!plan.Feasible) plan = PlanHaul(r.Tile, o.ToTile, CargoKg(r));
                if (!plan.Feasible) return null;
                o.Stops = new List<int>(plan.Stops);
                if (StagingStops().Contains(r.Tile)) { o.Stops.Insert(0, r.Tile); idx = 0; }
            }
            return o.Stops.GetRange(idx + 1, o.Stops.Count - idx - 1);
        }

        /// <summary>
        /// KI-46 for the leg that starts at the pick-up: a robot that has loaded at a charger tops up there first when its charge does not cover the leg with everything aboard. Before (found 2027-01-02,
        /// Mars, base 2697): the charge was checked for the load it was sent for, other loads were then added, and it ran low one tile out and turned back, again and again.
        /// </summary>
        void ChargeForFirstLeg(HaulOrder o, Robot r)
        {
            double[] toCharger = Workforce.Movement?.HoursToChargerFor(r);
            if (toCharger == null || toCharger[r.Tile] > 1e-9) return;
            double share = LegShareFor(r, o, CargoKg(r));
            if (share > r.Battery.StateOfCharge + 1e-6) r.LegChargeShare = share;
        }

        /// <summary>Everything the robot carries, kg (a lead haul and the loads riding with it).</summary>
        double CargoKg(Robot r) => inventories.MassAt(PlaceId.Cargo(r.Id));

        /// <summary>The share of a full battery the next leg of a loaded haul takes with this much aboard (see LegChargeShareFor), 0 when this tile is not on the haul.</summary>
        double LegShareFor(Robot r, HaulOrder o, double cargoKg)
        {
            int idx = o.Stops.IndexOf(r.Tile);
            if (idx < 0 && r.Tile != o.FromTile) return 0.0;
            // A stop with no charger (a shelter) is not where the charge is taken: the robot would drive back to the charger, fill up, and reach this stop short again, for ever
            // (Viridia bot 2026-12-05: a loaded robot went 514 to 515 and back for a year, and every panel after waited for its power line). So the check is made only at a
            // charger (or the pickup) and counts the whole way on to the next charger stop or the drop-off.
            double[] toCharger = Workforce.Movement?.HoursToChargerFor(r);
            bool Charger(int t) => toCharger == null || toCharger[t] <= 1e-9;
            if (idx >= 0 && r.Tile != o.FromTile && !Charger(r.Tile)) return 0.0;
            legAnomalyK = ForecastAnomalyK;   // the leg is checked at the forecast air where the weather is known, else the climate
            double wh = 0.0, minC = double.MaxValue;
            int at = r.Tile, i = idx, next;
            while (true)
            {
                next = i + 1 < o.Stops.Count ? o.Stops[i + 1] : o.ToTile;   // at the pick-up (not on the list) this is the first stop
                HaulLeg leg = HaulLegCost(at, next, cargoKg);
                if (!leg.Reachable) { legAnomalyK = null; return 0.0; }
                wh += leg.TotalWh; minC = Math.Min(minC, leg.MinBodyC);
                if (next == o.ToTile || Charger(next)) break;
                at = next; i++;
            }
            if (next == o.ToTile)
            {
                double back = double.MaxValue;
                foreach (int st in StagingStops()) { if (st == o.ToTile) { back = 0.0; break; } var bl = HaulLegCost(o.ToTile, st, 0.0); if (bl.Reachable && bl.TotalWh < back) { back = bl.TotalWh; minC = Math.Min(minC, bl.MinBodyC); } }
                if (back < double.MaxValue) wh += back;
            }
            legAnomalyK = null;
            double cap = r.Battery.CapacityWh * RobotBattery.ColdCapacityFactor(minC);
            if (cap <= 0.0) return 0.0;
            double need = RobotSpecs.ReturnToChargeFraction + wh * Workforce.HaulDispatchMargin / cap;
            return need > 1.0 ? 0.0 : need;   // a leg that can never be planned is not held here (the plan was refused at dispatch)
        }

        /// <summary>The open haul tasks: a load at each source, and an unload at the target of each loaded haul.</summary>
        void AddHaulTasks(List<WorkTask> tasks)
        {
            if (!LogisticsEnabled) return;
            dustOrders.Clear();
            int i = 0;
            foreach (HaulOrder o in haulBook.Orders)
            {
                if (o.LeadId >= 0) { i++; continue; }   // a load riding with another haul is moved with it
                // A robot starts only if the plan still holds: a load not yet picked up whose stops or battery chain failed waits, with its reason.
                if (o.Stage == 0)
                {
                    // under a gram there is nothing to carry: such an order never holds a robot (it leaves the book; a real lack is planned again)
                    if (o.WreckId == 0 && o.Kg <= HaulPlanner.DustKg && o.RobotId < 0) { dustOrders.Add(o.Id); i++; continue; }
                    HaulPlan plan = PlanHaul(o.FromTile, o.ToTile, o.Kg);
                    // a load planned when the battery could carry more (a warmer hour) that no longer fits: cut it to what fits now (the rest is planned again as a new haul)
                    if (!plan.Feasible && o.WreckId == 0 && o.Kg > MinHaulLoadKg)
                    {
                        double fits = FeasiblePayloadKg(o.FromTile, o.ToTile, o.Kg);
                        if (fits >= MinHaulLoadKg - 1e-9 && fits < o.Kg) { o.Kg = fits; plan = PlanHaul(o.FromTile, o.ToTile, o.Kg); }
                    }
                    string was = o.Blocked;
                    if (!plan.Feasible)
                    {
                        string stopsDown = o.Stops.Count > 0 && o.Stops.Any(s => !StagingStops().Contains(s)) ? "a stop on its route lost power or is gone" : "no chain of legs between chargers or shelters fits the battery now";
                        o.Blocked = stopsDown; o.WeatherWait = false;
                    }
                    else
                    {
                        o.Blocked = null; o.Stops = plan.Stops; o.WeatherWait = false;
                        // P2: the forecast. A storm on the route within the trip holds the haul unless the player said go anyway; the energy check above is never skipped.
                        if (!o.GoAnyway)
                        {
                            var storm = StormForecastOnRoute(o.FromTile, o.ToTile, TripHours(o.FromTile, o.ToTile));
                            if (storm.HasValue)
                            {
                                o.WeatherWait = true;
                                o.Blocked = $"a storm is forecast in {storm.Value.Day} day(s) on the route (◐ wind {storm.Value.WindMs:0} m/s ±{storm.Value.SdMs:0}, a storm is above {storm.Value.ThresholdMs:0})";
                            }
                        }
                    }
                    bool startable = (o.Blocked == null || o.WeatherWait) && HaulPickupReachable(o);
                    if (startable || o.RobotId >= 0) { o.UnstartableSince = double.NaN; o.Stale = false; }
                    else { if (double.IsNaN(o.UnstartableSince)) o.UnstartableSince = TimeHours; o.Stale = TimeHours - o.UnstartableSince >= HaulStaleHours - 1e-9; }
                    if (o.Blocked != null && was == null)
                        Log($"Haul {o.Id}", "Haul waiting", 0.0, "", $"H{o.Id}", $"Haul {o.Id} ({Resources.Materials.Name(o.Material)} {o.FromTile} to {o.ToTile}) is waiting: {o.Blocked}.", -1);
                    if (o.Blocked != null) { i++; continue; }
                }
                tasks.Add(HaulTaskOf(o, i++));
            }
            foreach (int id in dustOrders) haulBook.Remove(id);
        }

        readonly List<int> dustOrders = new List<int>();

        // ---- doing the work (called from the field work of a step) ----

        /// <summary>A crew that has finished its handling hours at a haul stop loads or unloads.</summary>
        void AdvanceHauls()
        {
            if (!LogisticsEnabled) return;
            foreach (HaulOrder o in new List<HaulOrder>(haulBook.Orders))
            {
                WorkTask t = HaulTaskOf(o);
                if (!fieldWork.TryGetValue(t, out double h) || h < RobotSpecs.HaulHandlingHours - 1e-9)
                    continue;
                fieldWork.Remove(t);
                if (o.Stage == 0)
                {
                    Robot r = Workforce.WorkerOf(t);
                    if (r == null) continue;
                    double moved = inventories.Move(o.WreckId != 0 ? PlaceId.Wreck(o.WreckId) : PlaceId.Depot(o.FromTile), PlaceId.Cargo(r.Id), o.Material, Math.Min(o.Kg, PayloadKg(r)));
                    Workforce.Release(t);
                    if (moved <= HaulPlanner.DustKg)
                    {
                        // the source ran dry, or held under a gram: what was picked up goes back and the demand is planned again (a robot never drives off with nothing)
                        if (moved > 0.0) inventories.Move(PlaceId.Cargo(r.Id), o.WreckId != 0 ? PlaceId.Wreck(o.WreckId) : PlaceId.Depot(o.FromTile), o.Material, moved);
                        haulBook.Remove(o.Id);
                        continue;
                    }
                    o.Kg = moved;
                    o.Stage = 1;
                    o.RobotId = r.Id;
                    LoadRiders(o, r);
                    Workforce.Reserve(r.Id, HaulTaskOf(o));
                    ChargeForFirstLeg(o, r);
                }
                else
                {
                    DropRiders(o);
                    double moved = inventories.Move(PlaceId.Cargo(o.RobotId), PlaceId.Depot(o.ToTile), o.Material, o.Kg);
                    if (moved > 0.0)
                    {
                        CountProgress(o.RobotId);
                        haulLedger.RecordMove(o.Material, moved, DistanceKm(o.FromTile, o.ToTile));
                        flows.Add(TimeHours, FlowStage.Hauled, -1, o.Material, moved);
                        haulBook.CancelUncounted(o.ToTile, o.Material, moved);
                    }
                    o.Kg -= moved;
                    Workforce.Release(t);
                    if (o.Kg <= 1e-9)
                    {
                        Workforce.Unreserve(o.RobotId);
                        haulBook.Remove(o.Id);
                    }
                    else if (o.Kg < HaulDustKg && o.WreckId == 0)
                    {
                        // a few kg are left and the depot has no room for them: they go back where they came from, so the carrier is free (found by the ten-year Mars bot: eight robots
                        // were tied to loaded hauls of 0.001 kg for years; the target store trickled room, so the order never ended). Mass is kept.
                        inventories.Move(PlaceId.Cargo(o.RobotId), PlaceId.Depot(o.FromTile), o.Material, o.Kg);
                        Workforce.Unreserve(o.RobotId);
                        haulBook.Remove(o.Id);
                    }
                    // else: the target depot is full; the carrier keeps what is left and tries again
                }
            }
        }

        /// <summary>
        /// Loop guard ([rule] 2026-12-05): a loaded robot that goes back to the same charger <see cref="HaulLoopLimit"/> times with no progress along its haul (no stop past the
        /// furthest it reached) gives the haul up: the loads go down where it stands and the order leaves the book so the demand is planned again; with no room there it keeps the
        /// loads and the haul is planned again from its tile (nothing is put where the robot is not). The operations log says who, where and why. A charge loop was found once (a shelter stop with no charger, 2026-12-05) and burned a year in silence;
        /// this stops the next one of its kind within a few trips. Not saved: a load starts the count again.
        /// </summary>
        public const int HaulLoopLimit = 3;
        /// <summary>Hauls given up by the loop guard (a count for reports and tests).</summary>
        public int HaulLoopsBroken { get; private set; }
        sealed class LoopWatch { public int Charger = -1, Count, Best = -1; public bool WasCharging, Left = true; }
        readonly Dictionary<int, LoopWatch> loopWatch = new Dictionary<int, LoopWatch>();

        void WatchHaulLoops()
        {
            if (!LogisticsEnabled) return;
            var live = new HashSet<int>();
            foreach (HaulOrder o in new List<HaulOrder>(haulBook.Orders))
            {
                if (o.Stage != 1 || o.RobotId < 0 || o.LeadId >= 0 || o.WreckId != 0) continue;
                Robot r = Workforce.GetRobot(o.RobotId);
                if (r == null) continue;
                live.Add(o.Id);
                if (!loopWatch.TryGetValue(o.Id, out LoopWatch w)) loopWatch[o.Id] = w = new LoopWatch();
                int at = r.Tile == o.ToTile ? o.Stops.Count : o.Stops.IndexOf(r.Tile);
                if (at > w.Best) { w.Best = at; w.Count = 0; }   // got further along the haul
                bool charging = r.Activity == RobotActivity.Charging && r.Facility.HasValue;
                int charger = charging ? r.Facility.Value.Tile : -1;
                if (w.Charger >= 0 && r.Tile != w.Charger) w.Left = true;
                if (charging && !w.WasCharging)
                {
                    if (charger == w.Charger && w.Left) w.Count++;
                    else if (charger != w.Charger) { w.Charger = charger; w.Count = 1; }
                    w.Left = false;
                    if (w.Count >= HaulLoopLimit) { BreakHaulLoop(o, r, charger, w.Count); live.Remove(o.Id); }
                }
                w.WasCharging = charging;
            }
            if (loopWatch.Count > live.Count) foreach (int id in new List<int>(loopWatch.Keys)) if (!live.Contains(id)) loopWatch.Remove(id);
        }

        void BreakHaulLoop(HaulOrder lead, Robot r, int charger, int trips)
        {
            var orders = new List<HaulOrder> { lead };
            foreach (HaulOrder q in haulBook.Orders) if (q != lead && q.LeadId == lead.Id && q.Stage == 1 && q.RobotId == lead.RobotId) orders.Add(q);
            var want = new Dictionary<Material, double>();
            foreach (HaulOrder q in orders) want[q.Material] = (want.TryGetValue(q.Material, out double k) ? k : 0.0) + q.Kg;
            bool room = true;
            foreach (var kv in want) if (inventories.FreeFor(PlaceId.Depot(r.Tile), kv.Key) < kv.Value - 1e-9) { room = false; break; }
            string what = $"{r.Name} went back to the charger at tile {charger} {trips} times on haul {lead.Id} ({Resources.Materials.Name(lead.Material)} {lead.FromTile} to {lead.ToTile}) without getting further: ";
            if (room)
            {
                foreach (HaulOrder q in orders)
                {
                    inventories.Move(PlaceId.Cargo(r.Id), PlaceId.Depot(r.Tile), q.Material, q.Kg);
                    Workforce.Release(HaulTaskOf(q));
                    haulBook.Remove(q.Id);
                }
                Workforce.Unreserve(r.Id);
                what += $"the load is left at tile {r.Tile} and the haul is planned again.";
            }
            else
            {
                // no room where it stands: nothing is put where the robot is not. It keeps the load and the haul is planned again from its tile as the new source.
                double cargo = CargoKg(r);
                HaulPlan plan = PlanHaulFor(r, r.Tile, lead.ToTile, cargo);
                foreach (HaulOrder q in orders) q.FromTile = r.Tile;
                if (plan.Feasible) lead.Stops = plan.Stops;
                what += $"no room at tile {r.Tile}, so it keeps the load and the haul is planned again from there" + (plan.Feasible ? "." : " (no chain of legs fits the battery now: it keeps the old stops).");
            }
            r.LegChargeShare = 0.0;
            loopWatch.Remove(lead.Id);
            HaulLoopsBroken++;
            Log($"Haul {lead.Id}", "Haul loop", trips, "trips", $"H{lead.Id}", what, r.Id);
        }

        /// <summary>Loads moved as riders with another haul on the same route (a count for reports).</summary>
        public int MixedLoadsCarried { get; private set; }

        /// <summary>
        /// Mixed loads ([rule] 2026-12-05): a robot that has just loaded a haul also takes the other waiting loads from the same depot to the same depot, as far as its payload and the
        /// battery's chain of legs allow, and drops them with its own. On the bot's worlds lithium and copper went to each build site as their own round trips of 5-20 kg on the same
        /// routes the rock hauls drove with a 490 kg payload: a fifth of all robot hours. A load that is short at the depot goes as far as it is (the rest is planned again); no robot waits
        /// for a load that is not there. Away from a charger or shelter a load is added only while the robot's present charge covers the next leg with it aboard.
        /// </summary>
        void LoadRiders(HaulOrder lead, Robot r)
        {
            if (!MixedLoadsEnabled || lead.WreckId != 0) return;
            double cargo = CargoKg(r);
            double limit = Math.Min(PayloadKg(r), FeasiblePayloadKg(lead.FromTile, lead.ToTile, PayloadKg(r)));
            bool atStop = StagingStops().Contains(lead.FromTile);
            bool added = false;
            foreach (HaulOrder q in new List<HaulOrder>(haulBook.Orders))
            {
                if (q == lead || q.Stage != 0 || q.RobotId >= 0 || q.WreckId != 0 || q.LeadId >= 0 || q.FromTile != lead.FromTile || q.ToTile != lead.ToTile || q.Blocked != null) continue;
                WorkTask qt = HaulTaskOf(q);
                if (Workforce.WorkerOf(qt) != null || Workforce.ReservedRobotFor(qt) != null) continue;   // another robot is on its way for it
                double room = limit - cargo;
                if (room <= HaulPlanner.DustKg) break;
                double take = Math.Min(q.Kg, room);
                if (!atStop)
                {
                    double share = LegShareFor(r, lead, cargo + take);
                    if (share <= 0.0 || share > r.Battery.StateOfCharge) continue;
                }
                if (NeedsOwnPlan(r) && !PlanHaulFor(r, lead.FromTile, lead.ToTile, cargo + take).Feasible) continue;   // too heavy for this robot's battery
                double moved = inventories.Move(PlaceId.Depot(q.FromTile), PlaceId.Cargo(r.Id), q.Material, take);
                if (moved <= 1e-9) continue;
                q.Kg = moved; q.Stage = 1; q.RobotId = r.Id; q.LeadId = lead.Id;
                cargo += moved; added = true; MixedLoadsCarried++;
            }
            if (added || NeedsOwnPlan(r)) { HaulPlan plan = PlanHaulFor(r, lead.FromTile, lead.ToTile, cargo); if (plan.Feasible) lead.Stops = new List<int>(plan.Stops); }
        }

        /// <summary>The loads riding with a haul are dropped with it; what the depot has no room for goes back where it came from (mass kept), so no robot is tied to a rider.</summary>
        void DropRiders(HaulOrder lead)
        {
            foreach (HaulOrder q in new List<HaulOrder>(haulBook.Orders))
            {
                if (q.LeadId != lead.Id || q.Stage != 1 || q.RobotId != lead.RobotId) continue;
                double moved = inventories.Move(PlaceId.Cargo(q.RobotId), PlaceId.Depot(q.ToTile), q.Material, q.Kg);
                if (moved > 0.0)
                {
                    haulLedger.RecordMove(q.Material, moved, DistanceKm(q.FromTile, q.ToTile));
                    flows.Add(TimeHours, FlowStage.Hauled, -1, q.Material, moved);
                    haulBook.CancelUncounted(q.ToTile, q.Material, moved);
                }
                q.Kg -= moved;
                if (q.Kg > 1e-9) inventories.Move(PlaceId.Cargo(q.RobotId), PlaceId.Depot(q.FromTile), q.Material, q.Kg);
                haulBook.Remove(q.Id);
            }
        }

        /// <summary>Straight-line distance between two tile centres, km (a lower bound of the route).</summary>
        double DistanceKm(int a, int b)
        {
            var ca = Sphere.Centers[a];
            var cb = Sphere.Centers[b];
            double dot = ca.X * cb.X + ca.Y * cb.Y + ca.Z * cb.Z;
            double angle = Math.Acos(Math.Max(-1.0, Math.Min(1.0, dot)));
            return angle * planetRadiusM / 1000.0;
        }

        void CaptureHauls(SimulationState state)
        {
            state.NextHaulId = haulBook.NextId;
            foreach (HaulOrder o in haulBook.Orders)
                state.HaulOrders.Add(new HaulOrderRecord { Id = o.Id, FromTile = o.FromTile, ToTile = o.ToTile, Material = o.Material, Kg = o.Kg, Stage = o.Stage, RobotId = o.RobotId, GoAnyway = o.GoAnyway, WreckId = o.WreckId, LeadId = o.LeadId });
            foreach (StockTarget t in haulBook.Targets())
                state.StockTargets.Add(new StockTargetRecord { Tile = t.Tile, Material = t.Material, Kg = t.Kg });
            state.KitTargetTiles.AddRange(kitTargetTiles);
            state.KitTargetTiles.Sort();
        }

        void RestoreHauls(SimulationState state)
        {
            var orders = new List<HaulOrder>();
            var targets = new List<StockTarget>();
            if (state.Version >= 39)
            {
                if (state.HaulOrders != null)
                    foreach (HaulOrderRecord r in state.HaulOrders)
                        if (r.FromTile >= 0 && r.FromTile < TileCount && r.ToTile >= 0 && r.ToTile < TileCount && r.Kg > 0.0)
                            orders.Add(new HaulOrder { Id = r.Id, FromTile = r.FromTile, ToTile = r.ToTile, Material = r.Material, Kg = r.Kg, Stage = r.Stage == 1 ? 1 : 0, RobotId = r.RobotId, GoAnyway = state.Version >= 57 && r.GoAnyway, WreckId = state.Version >= 59 ? r.WreckId : 0 , LeadId = state.Version >= 80 && r.Stage == 1 ? r.LeadId : -1 });
                if (state.StockTargets != null)
                    foreach (StockTargetRecord r in state.StockTargets)
                        if (r.Tile >= 0 && r.Tile < TileCount && r.Kg > 0.0)
                            targets.Add(new StockTarget(r.Tile, r.Material, r.Kg));
            }
            haulBook.Restore(orders, targets, state.NextHaulId);
            kitTargetTiles.Clear();
            if (state.Version >= 81 && state.KitTargetTiles != null)
                foreach (int t in state.KitTargetTiles) if (t >= 0 && t < TileCount) kitTargetTiles.Add(t);
        }
    }
}
