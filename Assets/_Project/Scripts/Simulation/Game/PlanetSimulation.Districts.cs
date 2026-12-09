using System;
using System.Collections.Generic;
using KardashevAscent.Simulation.Energy;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>
    /// Districts and Metropolises (director 2026-12-09, rule A): load centres away from the lander. The god-mode audit found that every watt had to reach the
    /// lander tile through about six links, which caps the colony near 15 GW, far below the late milestones. A District stands on any wired, powered tile
    /// and uses the power made within its service radius along the grid's links directly. That stands for a regional distribution network the tile model
    /// does not draw (a tile is about 300 km across) [rule]. What no District takes flows to the lander as before.
    /// Rules [rule, TBD]:
    /// <list type="bullet">
    /// <item>District: milestone 3, radius 4 hops (61 tiles), cap Type I target / 100.</item>
    /// <item>Metropolis: an upgrade of a District at milestone 6, radius 8 hops (217 tiles), cap Type I target / 20.</item>
    /// <item>A generator feeds its nearest District (ties: the lower tile id). Loss is 2 % per hop (LineLossPerHop). There is no line limit inside the radius.</item>
    /// <item>Demand grows like the colony's (<see cref="ColonyDemand"/>), per District.</item>
    /// <item>A District keeps a local store (abstracted, like its network): up to <see cref="DistrictStoreHours"/> hours of its demand, so a
    /// solar District gets through the night. It charges at up to <see cref="DistrictStoreHours"/> / <see cref="DistrictStoreFillHours"/> times its
    /// demand, so a few hours of sun fill it (at 1x demand it never filled before a long night: the District browned out, cut its demand and never grew).</item>
    /// <item>Off the grid, or not wired: nothing.</item>
    /// </list>
    /// </summary>
    public sealed partial class PlanetSimulation
    {
        public static int DistrictMilestone => Unlocks.Of(BuildingType.District);
        public static int MetropolisMilestone => Unlocks.Of(BuildingType.Metropolis);
        public const int DistrictRadius = 4;
        public const int MetropolisRadius = 8;
        public const double DistrictCapShare = 1.0 / 100.0;
        public const double MetropolisCapShare = 1.0 / 20.0;
        /// <summary>What a new District asks for, W [rule, TBD].</summary>
        public const double DistrictBaseDemandW = 1e6;
        /// <summary>Hours of its demand a District's local store holds [rule, TBD].</summary>
        public const double DistrictStoreHours = 16.0;
        /// <summary>Hours of full sun that fill the local store from empty: it charges at up to <see cref="DistrictStoreHours"/> / this times its demand
        /// [rule, TBD; grid batteries commonly charge at C/4, a quarter of their capacity an hour].</summary>
        public const double DistrictStoreFillHours = 4.0;
        /// <summary>Round-trip efficiency of the local store, charged on the way in [rule, TBD; grid Li-ion is about 0.85–0.9].</summary>
        public const double DistrictStoreEfficiency = 0.85;

        sealed class DistrictLoad
        {
            public bool Metropolis;   // the upgrade was ordered (it counts once its site is finished)
            public ColonyDemand Demand;
            public double StoreWh;
            // set by the flow (what the radius offers and what the District takes from it), W
            public double AvailableW, TakeW, LossW;
            // set by the step, W
            public double ServedW;
            public bool Brownout;
        }

        readonly Dictionary<(int Tile, int Slot), DistrictLoad> districts = new Dictionary<(int Tile, int Slot), DistrictLoad>();
        readonly Dictionary<int, (int Tile, int Slot)> districtOfTile = new Dictionary<int, (int Tile, int Slot)>();
        readonly Dictionary<int, double> districtHeatW = new Dictionary<int, double>();

        /// <summary>Power served to Districts at the last step, W (counted in K).</summary>
        public double DistrictServedW { get; private set; }

        /// <summary>Power the Districts took from the generators in their radius at the last flow, before their own 2 %-a-hop loss, W.</summary>
        public double DistrictTakenW { get; private set; }

        /// <summary>The cap of one District or Metropolis on this planet, W.</summary>
        public double DistrictCapW(bool metropolis) => TypeITargetW * (metropolis ? MetropolisCapShare : DistrictCapShare);

        bool DistrictWorks((int Tile, int Slot) key) =>
            WiredGrid && !(Build.QueueCount > 0 && Build.IsQueued(key.Tile, key.Slot) && !districts[key].Metropolis) && WiredOrOff(key)
            && (IsPowered(key.Tile) || OnIslandWithSource(key.Tile));

        // A District is served by whatever grid it is on (director 2026-12-09): an island grid with its own source runs its Districts, and what they use counts
        // in K like any other use. Only DC island grids for now: with AC in the colony the island networks are not traced (EN-58).
        readonly Dictionary<int, bool> islandSourceMemo = new Dictionary<int, bool>();
        readonly Dictionary<int, double> islandDistrictTakeW = new Dictionary<int, double>();

        /// <summary>Raw island generation the island's Districts took this step, W (it no longer reaches the island's chargers).</summary>
        public double IslandDistrictTakenW { get; private set; }

        bool OnIslandWithSource(int tile)
        {
            if (AcActive) return false;
            int id = IslandIdOf(tile);
            if (id < 0) return false;
            if (!islandSourceMemo.TryGetValue(id, out bool has)) islandSourceMemo[id] = has = IslandHasSource(tile);
            return has;
        }

        /// <summary>A Metropolis counts once its upgrade is finished; while the upgrade is a site the District goes on working as a District.</summary>
        bool IsMetropolisNow((int Tile, int Slot) key) => districts[key].Metropolis && !(Build.QueueCount > 0 && Build.IsQueued(key.Tile, key.Slot));

        public bool PlaceDistrict(int tileId, int slot)
        {
            if (!CanPlace(BuildingType.District, tileId, slot) || KnowledgeBlocker(BuildingType.District) != null)
                return false;
            StartSite(tileId, slot, BuildBill(BuildingType.District), BuildTimes.Hours(BuildingType.District));
            districts[(tileId, slot)] = NewDistrict();
            Occupy(tileId, FootprintFor(BuildingType.District, tileId, slot));
            flowDirty = true;
            Settle((tileId, slot));
            return true;
        }

        DistrictLoad NewDistrict() => new DistrictLoad { Demand = new ColonyDemand(DistrictBaseDemandW, Colony.DayHours) };

        /// <summary>Why this District can't become a Metropolis now, or null.</summary>
        public string MetropolisBlocker(int tileId, int slot)
        {
            if (!districts.TryGetValue((tileId, slot), out DistrictLoad d)) return "Only a District can grow into a Metropolis.";
            if (d.Metropolis) return "This is a Metropolis already.";
            if (Build.QueueCount > 0 && Build.IsQueued(tileId, slot)) return "Finish building the District first.";
            if (UnlockLevel < MetropolisMilestone) return $"Metropolises open at milestone {MetropolisMilestone}.";
            return null;
        }

        /// <summary>Order the upgrade of a finished District to a Metropolis: a site with the Metropolis bill on the same slots; the District keeps working meanwhile.</summary>
        public bool UpgradeToMetropolis(int tileId, int slot)
        {
            if (MetropolisBlocker(tileId, slot) != null) return false;
            districts[(tileId, slot)].Metropolis = true;
            StartSite(tileId, slot, BuildBill(BuildingType.Metropolis), BuildTimes.Hours(BuildingType.Metropolis));
            flowDirty = true;
            Settle((tileId, slot));
            return true;
        }

        /// <summary>Districts and Metropolises with where they stand (a Metropolis whose upgrade is still a site counts as one here).</summary>
        public IEnumerable<(int Tile, int Slot, bool Metropolis)> Districts()
        {
            foreach (var kv in districts) yield return (kv.Key.Tile, kv.Key.Slot, kv.Value.Metropolis);
        }

        /// <summary>One District's numbers now: demand, served, what its radius offers, its store, and whether it browned out at the last step.</summary>
        public (double DemandW, double ServedW, double AvailableW, double StoreWh, double CapW, int Radius, bool Brownout) DistrictInfo(int tileId, int slot)
        {
            if (!districts.TryGetValue((tileId, slot), out DistrictLoad d)) return default;
            bool metro = IsMetropolisNow((tileId, slot));
            return (d.Demand.DemandW, d.ServedW, d.AvailableW, d.StoreWh, DistrictCapW(metro), metro ? MetropolisRadius : DistrictRadius, d.Brownout);
        }

        /// <summary>The District or Metropolis this tile's generators feed (its tile and slot), or false when none reaches it.</summary>
        public bool DistrictServing(int tileId, out int districtTile, out int districtSlot)
        {
            EnsureFlow();
            if (districtOfTile.TryGetValue(tileId, out var k)) { districtTile = k.Tile; districtSlot = k.Slot; return true; }
            districtTile = districtSlot = -1;
            return false;
        }

        /// <summary>Tests: set a District's demand (and give it a settled day, so it neither grows nor waits).</summary>
        internal void SetDistrictDemandForTests(int tileId, int slot, double demandW)
        {
            if (districts.TryGetValue((tileId, slot), out DistrictLoad d)) d.Demand.Restore(demandW, d.Demand.DayHours, d.Demand.AverageGenerationW, 0.0, 0.0);
        }

        bool RemoveDistrict(int tileId, int slot)
        {
            if (!districts.TryGetValue((tileId, slot), out DistrictLoad d)) return false;
            Dismantle(tileId, slot, d.Metropolis ? BuildingType.Metropolis : BuildingType.District);
            districts.Remove((tileId, slot));
            Vacate(tileId, slot);
            flowDirty = true;
            return true;
        }

        /// <summary>
        /// Inside the flow, before the lander network is solved: each District takes what it needs (and what its store can still hold) from the generators in
        /// its radius, nearest District first; the rest stays in <paramref name="own"/> for the lander. Fills the Districts' Available, Take and Loss.
        /// </summary>
        void TakeForDistricts(Dictionary<int, double> own)
        {
            districtOfTile.Clear();
            DistrictTakenW = 0.0;
            IslandDistrictTakenW = 0.0;
            islandDistrictTakeW.Clear();
            foreach (var d in districts.Values) { d.AvailableW = d.TakeW = d.LossW = 0.0; }
            if (districts.Count == 0 || !WiredGrid) return;

            // neighbours along finished links between powered tiles
            var adj = new Dictionary<int, List<int>>();
            foreach (var e in edgeCapacity.Keys)
            {
                if (!poweredTiles.Contains(e.Item1) || !poweredTiles.Contains(e.Item2)) continue;
                if (!adj.TryGetValue(e.Item1, out var a)) adj[e.Item1] = a = new List<int>();
                if (!adj.TryGetValue(e.Item2, out var b)) adj[e.Item2] = b = new List<int>();
                a.Add(e.Item2); b.Add(e.Item1);
            }
            // island grids: their own links, and their own generation to take from (the lander flow never sees it)
            var islandRaw = new Dictionary<int, double>();
            if (!AcActive)
            {
                foreach (var kv in islandAdjacent)
                    if (!poweredTiles.Contains(kv.Key)) adj[kv.Key] = kv.Value;
                foreach (TileSource source in TileSources)
                    foreach (var kv in source.Raw)
                        if (kv.Value > 0.0 && !poweredTiles.Contains(kv.Key) && IslandIdOf(kv.Key) >= 0)
                            islandRaw[kv.Key] = (islandRaw.TryGetValue(kv.Key, out double r) ? r : 0.0) + kv.Value;
            }
            bool PoolAt(int t, out double p) => own.TryGetValue(t, out p) || islandRaw.TryGetValue(t, out p);

            // each working District's breadth-first search to its radius; a tile goes to the nearest one (ties: the lower tile, then the lower slot)
            var best = new Dictionary<int, (int Hops, (int Tile, int Slot) Key)>();
            var keys = new List<(int Tile, int Slot)>(districts.Keys);
            keys.Sort();
            foreach (var key in keys)
            {
                if (!DistrictWorks(key)) continue;
                int radius = IsMetropolisNow(key) ? MetropolisRadius : DistrictRadius;
                var seen = new HashSet<int> { key.Tile };
                var frontier = new List<int> { key.Tile };
                for (int hops = 0; frontier.Count > 0 && hops <= radius; hops++)
                {
                    var next = new List<int>();
                    foreach (int t in frontier)
                    {
                        if (t != BaseTileId && (!best.TryGetValue(t, out var have) || hops < have.Hops)) best[t] = (hops, key);
                        if (hops == radius || !adj.TryGetValue(t, out var ns)) continue;
                        foreach (int n in ns) if (seen.Add(n)) next.Add(n);
                    }
                    frontier = next;
                }
            }

            // what each District's tiles offer, after 2 % a hop
            foreach (var kv in best)
            {
                districtOfTile[kv.Key] = kv.Value.Key;
                if (PoolAt(kv.Key, out double p) && p > 0.0)
                    districts[kv.Value.Key].AvailableW += p * Math.Max(0.0, 1.0 - LineLossPerHop * kv.Value.Hops);
            }
            // what each District takes: its demand, plus its store's charge rate while the store has room
            var share = new Dictionary<(int, int), double>();
            foreach (var key in keys)
            {
                DistrictLoad d = districts[key];
                if (d.AvailableW <= 0.0) continue;
                double room = Math.Max(0.0, DistrictStoreHours * d.Demand.DemandW - d.StoreWh);
                double want = d.Demand.DemandW + (room > 0.0 ? DistrictStoreHours / DistrictStoreFillHours * d.Demand.DemandW : 0.0);
                d.TakeW = Math.Min(d.AvailableW, want);
                share[key] = d.TakeW / d.AvailableW;
            }
            // take it from the generators, each in proportion (the loss on the way is the generators' power too)
            foreach (var kv in best)
            {
                if (!PoolAt(kv.Key, out double p) || p <= 0.0 || !share.TryGetValue(kv.Value.Key, out double f)) continue;
                double raw = p * f;
                if (own.ContainsKey(kv.Key)) own[kv.Key] = p - raw;
                else
                {
                    int id = IslandIdOf(kv.Key);
                    islandDistrictTakeW[id] = (islandDistrictTakeW.TryGetValue(id, out double had) ? had : 0.0) + raw;
                    IslandDistrictTakenW += raw;
                }
                DistrictTakenW += raw;
                districts[kv.Value.Key].LossW += raw * Math.Min(1.0, LineLossPerHop * kv.Value.Hops);
            }
        }

        /// <summary>The step's part: serve each District from what it took and from its store, grow or cut its demand, and note the heat.</summary>
        void StepDistricts(double dt)
        {
            DistrictServedW = 0.0;
            districtHeatW.Clear();
            if (districts.Count == 0) return;
            var keys = new List<(int Tile, int Slot)>(districts.Keys);
            keys.Sort();
            foreach (var key in keys)
            {
                DistrictLoad d = districts[key];
                double demand = d.Demand.DemandW;
                bool works = DistrictWorks(key);
                double fromGen = works ? Math.Min(d.TakeW, demand) : 0.0;
                double charge = works ? Math.Max(0.0, d.TakeW - fromGen) : 0.0;
                double capWh = DistrictStoreHours * demand;
                d.StoreWh = Math.Min(capWh, d.StoreWh + charge * DistrictStoreEfficiency * dt);
                double draw = works && fromGen < demand ? Math.Min(demand - fromGen, d.StoreWh / Math.Max(dt, 1e-9)) : 0.0;
                d.StoreWh = Math.Max(0.0, d.StoreWh - draw * dt);
                d.ServedW = fromGen + draw;
                d.Brownout = d.ServedW < demand * 0.999;
                // demand grows toward 85 % of what the radius offers on average, never past the cap
                bool metro = IsMetropolisNow(key);
                double offer = works ? Math.Min(d.AvailableW, DistrictCapW(metro) / ColonyDemand.UsableShare) : 0.0;
                d.Demand.Step(dt, offer, d.ServedW, d.Brownout);
                DistrictServedW += d.ServedW;
                double heat = d.ServedW + d.LossW + charge * (1.0 - DistrictStoreEfficiency);   // all of it ends as heat in the District's region
                if (heat > 0.0) districtHeatW[key.Tile] = (districtHeatW.TryGetValue(key.Tile, out double h) ? h : 0.0) + heat;
            }
        }

        // ---- saves ----

        void SaveDistricts(SimulationState state)
        {
            foreach (var kv in districts)
            {
                DistrictLoad d = kv.Value;
                state.Buildings.Add(new BuildingRecord
                {
                    Tile = kv.Key.Tile, Slot = kv.Key.Slot, Type = d.Metropolis ? BuildingType.Metropolis : BuildingType.District,
                    DistrictDemandW = d.Demand.DemandW, DistrictHoursSinceBrownout = d.Demand.HoursSinceBrownout, DistrictAverageGenerationW = d.Demand.AverageGenerationW,
                    DistrictDayEnergyWh = d.Demand.DayEnergyWh, DistrictDayClockHours = d.Demand.DayClockHours, DistrictStoreWh = d.StoreWh,
                });
            }
        }

        void RestoreDistrict(BuildingRecord r, bool site)
        {
            if (r.Tile < 0 || r.Tile >= TileCount || r.Slot < 0 || r.Slot >= SlotCount(r.Tile) || GetBuilding(r.Tile, r.Slot) != BuildingType.None)
                return;
            if (site) Build.RestoreSite(r.Tile, r.Slot, WithStandIns(BuildBill(r.Type), r.Tile, r.Slot), PaidShareOf(r, 0.0), WorkOf(r), BuildTimes.Hours(r.Type));
            DistrictLoad d = NewDistrict();
            d.Metropolis = r.Type == BuildingType.Metropolis;
            d.Demand.Restore(Math.Max(DistrictBaseDemandW, r.DistrictDemandW), Math.Max(0.0, r.DistrictHoursSinceBrownout), Math.Max(0.0, r.DistrictAverageGenerationW),
                             Math.Max(0.0, r.DistrictDayEnergyWh), Math.Max(0.0, r.DistrictDayClockHours));
            d.StoreWh = Math.Max(0.0, r.DistrictStoreWh);
            districts[(r.Tile, r.Slot)] = d;
        }
    }
}
