using System;
using System.Collections.Generic;
using KardashevAscent.Simulation.Resources;

namespace KardashevAscent.Simulation.Logistics
{
    /// <summary>One haul: load some kg of a material at a tile's depot, drive, unload at another tile's depot (mission operations 3.2).</summary>
    public sealed class HaulOrder
    {
        public int Id;
        public int FromTile;
        public int ToTile;
        public Material Material;
        /// <summary>Kg planned; after loading, kg aboard.</summary>
        public double Kg;
        /// <summary>0: a robot is to load it. 1: it is loaded and the carrier is to unload it.</summary>
        public int Stage;
        /// <summary>The robot carrying it once loaded (-1 before).</summary>
        public int RobotId = -1;
        /// <summary>Mixed loads (2026-12-05): a load that rides along with another haul on the same route (the lead), picked up and dropped with it; -1 for a haul with its own task.</summary>
        public int LeadId = -1;
        /// <summary>The stops (chargers and shelters) the haul is staged through, from the plan made when it was ordered or last checked (not saved: a load re-plans).</summary>
        public List<int> Stops = new List<int>();
        /// <summary>Why the plan no longer holds (a stop lost power, no chain fits the battery), or null. A blocked haul is not offered to robots.</summary>
        public string Blocked;
        /// <summary>Recover-wreck order: load from this wreck (its stock place) instead of the depot of the from-tile; 0 for a normal haul.</summary>
        public int WreckId;
        /// <summary>The wait is a forecast storm on the route (P2), not the energy check.</summary>
        public bool WeatherWait;
        /// <summary>The player said go anyway: a forecast storm no longer holds this haul (saved; never overrides the energy check).</summary>
        public bool GoAnyway;
        /// <summary>The hour the order last stopped being startable (blocked, or no hauler's full battery could make the first segment); NaN while it is startable. Not saved.</summary>
        public double UnstartableSince = double.NaN;
        /// <summary>Unstartable for a whole day ([rule] TBD 24 h): the order is kept but no longer counts as supply on its way.</summary>
        public bool Stale;

        /// <summary>Why the order was made (statistics only, not saved; a loaded game's orders read <see cref="HaulCause.Unknown"/>).</summary>
        public HaulCause Cause;
        /// <summary>Kg when the order was made (statistics only, not saved): an order now smaller was cut by a delivery or loaded short.</summary>
        public double PlannedKg = double.NaN;

        /// <summary>True when the order counts as supply on its way: a robot has it, or it has been startable within the last day (decided 2026-11-27).</summary>
        public bool CountsAsOnTheWay => Stage == 1 || RobotId >= 0 || !Stale;
    }

    /// <summary>What made a haul order (statistics: what the small hauls are for, 2026-12-08).</summary>
    public enum HaulCause { Unknown, Site, StockTarget, MinePush, Rule, Wreck }

    /// <summary>A wish to hold at least some kg of a material at a depot: hauls are generated until it is met.</summary>
    public readonly struct StockTarget
    {
        public readonly int Tile;
        public readonly Material Material;
        public readonly double Kg;

        public StockTarget(int tile, Material material, double kg)
        {
            Tile = tile;
            Material = material;
            Kg = kg;
        }
    }

    /// <summary>
    /// The hauls under way and the stock targets set. Pure bookkeeping (architecture step M1); the simulation decides
    /// what to haul and the robots do the work. Order ids rise and are never reused.
    /// </summary>
    public sealed class HaulBook
    {
        readonly List<HaulOrder> orders = new List<HaulOrder>();
        /// <summary>The orders by id (ids are unique), so <see cref="Find"/> is a lookup: robots and tasks ask for their order many times a step.</summary>
        readonly Dictionary<int, HaulOrder> byId = new Dictionary<int, HaulOrder>();
        readonly Dictionary<(int Tile, Material Material), double> targets = new Dictionary<(int, Material), double>();
        int nextId = 1;

        public IReadOnlyList<HaulOrder> Orders => orders;
        public int NextId => nextId;

        public HaulOrder Add(int from, int to, Material material, double kg)
        {
            var o = new HaulOrder { Id = nextId++, FromTile = from, ToTile = to, Material = material, Kg = kg, PlannedKg = kg };
            orders.Add(o); byId.TryAdd(o.Id, o);
            return o;
        }

        public HaulOrder Find(int id)
        {
            return byId.TryGetValue(id, out HaulOrder o) ? o : null;
        }

        public bool Remove(int id)
        {
            int i = orders.FindIndex(o => o.Id == id);
            if (i < 0) return false;
            orders.RemoveAt(i); byId.Remove(id);
            return true;
        }

        /// <summary>Kg of a material on its way to a tile (planned or loaded).</summary>
        public double InFlightTo(int tile, Material m)
        {
            double t = 0.0;
            foreach (HaulOrder o in orders)
                if (o.ToTile == tile && o.Material == m && o.CountsAsOnTheWay) t += o.Kg;
            return t;
        }

        /// <summary>A delivery arrived: orders to the same tile and material that no robot has and that do not count as on the way give up the delivered kg (kept, never dropped and re-made unless emptied).</summary>
        public void CancelUncounted(int tile, Material m, double deliveredKg)
        {
            double left = deliveredKg;
            for (int i = orders.Count - 1; i >= 0 && left > 1e-9; i--)
            {
                HaulOrder o = orders[i];
                if (o.ToTile != tile || o.Material != m || o.Stage != 0 || o.RobotId >= 0 || o.WreckId != 0 || o.CountsAsOnTheWay) continue;
                double cut = Math.Min(left, o.Kg);
                o.Kg -= cut; left -= cut;
                if (o.Kg <= HaulPlanner.DustKg) { orders.RemoveAt(i); byId.Remove(o.Id); }
            }
        }

        /// <summary>Kg of a material still to be loaded at a tile (promised, not yet taken from the depot). A stale order promises nothing: it frees the stock for builds a hauler can reach.</summary>
        public double ReservedAt(int tile, Material m)
        {
            double t = 0.0;
            foreach (HaulOrder o in orders)
                if (o.Stage == 0 && o.WreckId == 0 && o.FromTile == tile && o.Material == m && o.CountsAsOnTheWay) t += o.Kg;   // a stale order holds no stock (2026-12-01)
            return t;
        }

        /// <summary>Set the wish for a depot; zero or less removes it.</summary>
        public void SetTarget(int tile, Material m, double kg)
        {
            if (kg <= 0.0) targets.Remove((tile, m));
            else targets[(tile, m)] = kg;
        }

        public double TargetAt(int tile, Material m) => targets.TryGetValue((tile, m), out double kg) ? kg : 0.0;

        /// <summary>The targets in a fixed order (tile, then material), so plans do not depend on insertion order.</summary>
        public List<StockTarget> Targets()
        {
            var list = new List<StockTarget>();
            foreach (var kv in targets) list.Add(new StockTarget(kv.Key.Tile, kv.Key.Material, kv.Value));
            list.Sort((a, b) => a.Tile != b.Tile ? a.Tile.CompareTo(b.Tile) : ((int)a.Material).CompareTo((int)b.Material));
            return list;
        }

        public void Clear()
        {
            orders.Clear(); byId.Clear();
            targets.Clear();
            nextId = 1;
        }

        /// <summary>Put back what a save held.</summary>
        public void Restore(IEnumerable<HaulOrder> saved, IEnumerable<StockTarget> savedTargets, int next)
        {
            Clear();
            foreach (HaulOrder o in saved) { orders.Add(o); byId.TryAdd(o.Id, o); }
            foreach (StockTarget t in savedTargets) SetTarget(t.Tile, t.Material, t.Kg);
            int top = 0;
            foreach (HaulOrder o in orders) top = Math.Max(top, o.Id);
            nextId = Math.Max(next, top + 1);
        }
    }

    /// <summary>A material a tile lacks: kg wanted there (a site's shortfall, or a stock target not yet met).</summary>
    public readonly struct HaulDemand
    {
        public readonly int Tile;
        public readonly Material Material;
        public readonly double Kg;

        public HaulDemand(int tile, Material material, double kg)
        {
            Tile = tile;
            Material = material;
            Kg = kg;
        }
    }

    /// <summary>One haul the planner chose.</summary>
    public readonly struct PlannedHaul
    {
        public readonly int From;
        public readonly int To;
        public readonly Material Material;
        public readonly double Kg;

        public PlannedHaul(int from, int to, Material material, double kg)
        {
            From = from;
            To = to;
            Material = material;
            Kg = kg;
        }
    }

    /// <summary>
    /// Matches each demand with the nearest known holding (mission operations 3.2): nearest by route hours, then by
    /// tile id, so the same inputs always give the same plan. Pure: the simulation supplies what is where.
    /// </summary>
    public static class HaulPlanner
    {
        /// <summary>The least a haul order may ask for, kg: under a gram there is nothing to carry.</summary>
        public const double DustKg = 1e-3;

        /// <param name="demands">What tiles lack, in the order to serve them.</param>
        /// <param name="sourceTiles">Tiles with a depot, in id order.</param>
        /// <param name="availableKg">Kg of a material a tile can give away (its stock less what it keeps and has promised).</param>
        /// <param name="hoursBetween">Route hours from one tile to another (infinity: no way).</param>
        /// <param name="payloadKg">The most one haul carries.</param>
        /// <param name="maxPerDemand">At most this many hauls are planned for one demand in one pass.</param>
        public static List<PlannedHaul> Plan(IEnumerable<HaulDemand> demands, IReadOnlyList<int> sourceTiles,
                                             Func<int, Material, double> availableKg, Func<int, int, double> hoursBetween,
                                             double payloadKg, int maxPerDemand = 4, Func<int, int, double> payloadBetween = null)
        {
            var plan = new List<PlannedHaul>();
            var taken = new Dictionary<(int, Material), double>();
            if (payloadKg <= 0.0) return plan;
            foreach (HaulDemand d in demands)
            {
                double remaining = d.Kg;
                for (int k = 0; k < maxPerDemand && remaining > DustKg; k++)
                {
                    int best = -1;
                    double bestHours = double.PositiveInfinity, bestAvail = 0.0;
                    foreach (int s in sourceTiles)
                    {
                        if (s == d.Tile) continue;
                        double avail = availableKg(s, d.Material) - (taken.TryGetValue((s, d.Material), out double t) ? t : 0.0);
                        if (avail <= 1e-6) continue;
                        double h = hoursBetween(s, d.Tile);
                        if (double.IsInfinity(h) || double.IsNaN(h)) continue;
                        if (h < bestHours - 1e-12) { best = s; bestHours = h; bestAvail = avail; }
                    }
                    if (best < 0) break;
                    double pairPayload = payloadBetween != null ? Math.Min(payloadKg, payloadBetween(best, d.Tile)) : payloadKg;
                    if (pairPayload <= 1e-9) break;
                    double kg = Math.Min(Math.Min(remaining, pairPayload), bestAvail);
                    // under a gram there is nothing to carry (orders of 0.0 kg tied up haulers): such a source is passed over
                    if (kg <= DustKg) { if (bestAvail > DustKg) break; taken[(best, d.Material)] = (taken.TryGetValue((best, d.Material), out double ts) ? ts : 0.0) + bestAvail; k--; continue; }
                    plan.Add(new PlannedHaul(best, d.Tile, d.Material, kg));
                    taken[(best, d.Material)] = (taken.TryGetValue((best, d.Material), out double t0) ? t0 : 0.0) + kg;
                    remaining -= kg;
                }
            }
            return plan;
        }
    }
}
