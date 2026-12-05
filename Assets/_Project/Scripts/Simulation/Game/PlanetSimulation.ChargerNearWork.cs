using System;
using System.Collections.Generic;
using System.Linq;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>What <see cref="PlanetSimulation.ChargerNearWorkAdvice"/> asks for: nothing, a charger that can be built now, or a power line first (a wired grid that does not reach the tile).</summary>
    public enum ChargerNearWorkKind { Nothing, Build, PowerLine }

    /// <summary>
    /// A charger near work that robots keep leaving to charge: the work tile, the tile to build on (the work tile, or the next tile toward the charger they drive to), that charger,
    /// the share of all robot time spent driving between the two (both ways) and the share a charger on <see cref="Tile"/> would save.
    /// </summary>
    public readonly struct ChargerNearWork
    {
        public readonly ChargerNearWorkKind Kind; public readonly int WorkTile, Tile, ChargerTile; public readonly double DriveShare, SavedShare; public readonly string Text;
        public ChargerNearWork(ChargerNearWorkKind kind, int workTile, int tile, int chargerTile, double driveShare, double savedShare, string text)
        { Kind = kind; WorkTile = workTile; Tile = tile; ChargerTile = chargerTile; DriveShare = driveShare; SavedShare = savedShare; Text = text; }
        public static readonly ChargerNearWork None = new ChargerNearWork(ChargerNearWorkKind.Nothing, -1, -1, -1, 0.0, 0.0, null);
    }

    /// <summary>Robot time spent driving to charge, per work tile, and the one charger near work that would save the most of it (advice only; changes nothing).</summary>
    public sealed partial class PlanetSimulation
    {
        /// <summary>Days the drive-to-charge stat looks back (rolling window; [rule] TBD).</summary>
        public const int ChargeDriveWindowDays = 30;
        /// <summary>A charger near work is advised when it saves at least this share of all robot time over the window ([rule] TBD, director 2026-12-05).</summary>
        public const double ChargerNearWorkMinShare = 0.03;
        /// <summary>Once advised, the same work tile stays advised until the saving falls below this share (hysteresis: no flicker around 3 %; [rule] TBD, UI brain 2026-12-05).</summary>
        public const double ChargerNearWorkKeepShare = 0.02;

        // one bucket a day: hours robots drove toward a charger, keyed by the work they left and the charger; and all robot hours that day. Not saved: a loaded game starts the
        // window again, so the advice cannot appear in the first game day after a load (by design, not a bug; UI brain 2026-12-05).
        readonly Dictionary<(int Work, int Charger), double>[] chargeDriveHours = new Dictionary<(int, int), double>[ChargeDriveWindowDays];
        readonly double[] chargeDriveRobotHours = new double[ChargeDriveWindowDays];
        readonly Dictionary<int, int> lastWorkTile = new Dictionary<int, int>();
        int chargeDriveDay = -1;
        ChargerNearWork chargerNearWorkCache = ChargerNearWork.None;
        int chargerNearWorkShown = -1;   // the work tile last advised (hysteresis)
        long chargerNearWorkKey = long.MinValue;

        /// <summary>One step of the stat: O(robots), no allocation once the day's bucket exists.</summary>
        void RecordChargeDrives(double dt)
        {
            if (dt <= 0.0) return;
            int b = ChargeDriveBucket();
            var bucket = chargeDriveHours[b];
            int n = 0;
            foreach (Robot r in Workforce.Robots)
            {
                n++;
                if (r.Task.HasValue) lastWorkTile[r.Id] = r.Task.Value.Tile;
                if (r.Activity != RobotActivity.Charging || !r.IsTravelling || !r.Facility.HasValue) continue;
                if (!lastWorkTile.TryGetValue(r.Id, out int w)) continue;
                int g = r.Facility.Value.Tile;
                if (w == g) continue;
                var k = (w, g);
                bucket[k] = (bucket.TryGetValue(k, out double h) ? h : 0.0) + dt;
            }
            chargeDriveRobotHours[b] += n * dt;
        }

        /// <summary>Today's bucket, after clearing the days the window has moved past.</summary>
        int ChargeDriveBucket()
        {
            int day = (int)Math.Floor(TimeHours / 24.0);
            if (day != chargeDriveDay)
            {
                int from = chargeDriveDay < 0 || day - chargeDriveDay >= ChargeDriveWindowDays ? day - ChargeDriveWindowDays + 1 : chargeDriveDay + 1;
                for (int d = from; d <= day; d++)
                {
                    int i = ((d % ChargeDriveWindowDays) + ChargeDriveWindowDays) % ChargeDriveWindowDays;
                    chargeDriveHours[i]?.Clear();
                    chargeDriveRobotHours[i] = 0.0;
                }
                chargeDriveDay = day;
            }
            int b = ((day % ChargeDriveWindowDays) + ChargeDriveWindowDays) % ChargeDriveWindowDays;
            if (chargeDriveHours[b] == null) chargeDriveHours[b] = new Dictionary<(int, int), double>();
            return b;
        }

        /// <summary>Tests: add driving hours toward a charger from a work tile, and all robot hours, to today's bucket.</summary>
        internal void AddChargeDrive(int workTile, int chargerTile, double driveHours, double robotHours)
        {
            int b = ChargeDriveBucket();
            var k = (workTile, chargerTile);
            chargeDriveHours[b][k] = (chargeDriveHours[b].TryGetValue(k, out double h) ? h : 0.0) + driveHours;
            chargeDriveRobotHours[b] += robotHours;
            chargerNearWorkKey = long.MinValue;
        }

        /// <summary>Share of all robot time over the window spent driving toward a charger from work at <paramref name="workTile"/> (one way; the stat the advice uses).</summary>
        public double ChargeDriveShare(int workTile)
        {
            double all = chargeDriveRobotHours.Sum(), h = 0.0;
            if (all <= 0.0) return 0.0;
            foreach (var bucket in chargeDriveHours)
                if (bucket != null)
                    foreach (var kv in bucket)
                        if (kv.Key.Work == workTile) h += kv.Value;
            return h / all;
        }

        /// <summary>
        /// The one charger near work that saves the most robot time, or <see cref="ChargerNearWork.None"/>. The tile is real: a charging station passes <see cref="CanPlace"/> there now
        /// (the build tool's own check, the wired-grid power rule included), on the work tile first and then the next tile toward the charger the robots drive to. When neither can take one
        /// only because the wired grid does not reach it, the answer is a power line to that tile first. Cached per game hour and per change of the build queue.
        /// </summary>
        public ChargerNearWork ChargerNearWorkAdvice()
        {
            long key = (long)Math.Floor(TimeHours) * 1000003L + ConstructionQueueCount * 131L + stations.Count * 7L + batteries.Count;
            if (key == chargerNearWorkKey) return chargerNearWorkCache;
            chargerNearWorkKey = key;
            chargerNearWorkCache = FindChargerNearWork();
            chargerNearWorkShown = chargerNearWorkCache.WorkTile;
            return chargerNearWorkCache;
        }

        ChargerNearWork FindChargerNearWork()
        {
            double all = chargeDriveRobotHours.Sum();
            if (all <= 0.0) return ChargerNearWork.None;
            var byWork = new Dictionary<int, Dictionary<int, double>>();
            foreach (var bucket in chargeDriveHours)
                if (bucket != null)
                    foreach (var kv in bucket)
                    {
                        if (!byWork.TryGetValue(kv.Key.Work, out var to)) byWork[kv.Key.Work] = to = new Dictionary<int, double>();
                        to[kv.Key.Charger] = (to.TryGetValue(kv.Key.Charger, out double h) ? h : 0.0) + kv.Value;
                    }
            double show = ChargerNearWorkMinShare * all, keep = ChargerNearWorkKeepShare * all;
            HashSet<int> docks = null;
            ChargerNearWork best = ChargerNearWork.None; double bestSaved = 0.0;
            foreach (int w in byWork.Keys.OrderBy(t => t))
            {
                var to = byWork[w];
                double total = to.Values.Sum();
                double min = w == chargerNearWorkShown ? keep : show;
                if (2.0 * total < min || 2.0 * total <= bestSaved) continue;   // both ways: the drive back to work is saved too
                if (docks == null) docks = new HashSet<int>(RobotFacilities().Select(f => f.Tile));
                if (docks.Contains(w) || HasChargerSite(w)) continue;          // a charger there already (or being built): the advice has been followed
                int g = to.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).First().Key;
                int next = NextTileToward(w, g);
                if (next >= 0 && (docks.Contains(next) || HasChargerSite(next))) next = -1;
                double fraction = 0.0;
                if (next >= 0)
                {
                    double whole = Routes.HoursBetween(w, g);
                    fraction = whole > 0.0 ? Math.Max(0.0, 1.0 - Routes.HoursBetween(w, next) / whole) : 0.0;
                }
                ChargerNearWorkKind kind = ChargerNearWorkKind.Nothing; int at = -1;
                if (ChargerFits(w)) { kind = ChargerNearWorkKind.Build; at = w; }
                else if (next >= 0 && ChargerFits(next)) { kind = ChargerNearWorkKind.Build; at = next; }
                else if (RoomButNoPower(w)) { kind = ChargerNearWorkKind.PowerLine; at = w; }
                else if (next >= 0 && RoomButNoPower(next)) { kind = ChargerNearWorkKind.PowerLine; at = next; }
                if (kind == ChargerNearWorkKind.Nothing) continue;   // neither tile can take a charger: no advice that cannot be followed
                // its copper and lithium paid from stock now, after queued sites (stand-ins counted); rock and iron it waits for like any site (UI brain 2026-12-05)
                if (!PayableNow(kind == ChargerNearWorkKind.Build ? BuildBill(BuildingType.ChargingStation) : BuildBill(BuildingType.ChargingStation).Plus(BuildBill(BuildingType.PowerLine)))) continue;
                double saved = at == w ? 2.0 * total : 2.0 * to[g] * fraction;
                if (saved < min || saved <= bestSaved) continue;
                double drive = 2.0 * total / all;
                string where = at == w ? $"tile {w}" : $"tile {at}, next to the work at tile {w}";
                string why = $"robots spend {drive:P0} of all robot time driving between work at tile {w} and the charger at tile {g}";
                string text = kind == ChargerNearWorkKind.Build ? $"Build a charger at {where}: {why}." : $"Run a power line to tile {at}, then build a charger there: {why}.";
                best = new ChargerNearWork(kind, w, at, g, drive, saved / all, text);
                bestSaved = saved;
            }
            return best;
        }

        /// <summary>The scarce metals a charger near work may not take from other sites: copper and lithium, with their stand-ins aluminium and sodium (UI brain 2026-12-05: no detours for scarce metals).</summary>
        static readonly Material[] ScarceMetals = { Material.Copper, Material.Aluminium, Material.Lithium, Material.Sodium };

        /// <summary>
        /// The stock pays the scarce metals of this bill now, after what queued sites still need of them, with aluminium or sodium standing in where the ore is short (the stand-ins a new site
        /// would choose). Rock and iron are not checked: a charger waits for them like any site, and robots mine them at the base. An efficiency tweak never takes copper or lithium a battery
        /// or a wire is waiting for, and never sends the player mining for them.
        /// </summary>
        bool PayableNow(MaterialBill bill)
        {
            if (Debug.FreeBuilding || Debug.InfiniteMaterials) return true;
            MaterialBill reserved = Build.Remaining;
            MaterialBill pay = StandIns.Apply(bill, ChooseStandIns(bill, reserved));
            foreach (Material m in ScarceMetals)
                if (pay[m] > 1e-9 && Materials[m] - reserved[m] < pay[m] - 1e-9) return false;
            return true;
        }

        /// <summary>The tile after <paramref name="from"/> on the route to <paramref name="to"/>, or -1.</summary>
        int NextTileToward(int from, int to)
        {
            var path = Routes.Route(from, to);
            int next = path != null && path.Count > 0 ? path[0] : -1;   // the route leaves out the tile it starts from
            return next == to ? -1 : next;
        }

        bool HasChargerSite(int tile)
        {
            for (int sl = 0; sl < SlotCount(tile); sl++)
                if (GetBuilding(tile, sl) == BuildingType.ChargingStation) return true;
            return false;
        }

        /// <summary>A charging station passes the build tool's check on some slot of the tile now.</summary>
        bool ChargerFits(int tile)
        {
            for (int sl = 0; sl < SlotCount(tile); sl++)
                if (CanPlace(BuildingType.ChargingStation, tile, sl)) return true;
            return false;
        }

        /// <summary>The tile would take a charging station but for the wired grid's power rule.</summary>
        bool RoomButNoPower(int tile)
        {
            if (!WiredGrid || IsPowered(tile) || IslandHasSource(tile, true)) return false;
            for (int sl = 0; sl < SlotCount(tile); sl++)
                if (CanPlace(BuildingType.ChargingStation, tile, sl, false)) return true;
            return false;
        }
    }
}
