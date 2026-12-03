using System;
using System.Collections.Generic;
using System.Linq;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>What happened (saved as integers: append only).</summary>
    public enum ColonyEventKind { Impact = 1, Discovery = 2 }

    /// <summary>One entry of the event log; the UI's Go button takes the player to the tile (and slot, when one building is meant; -1 otherwise).</summary>
    [Serializable]
    public sealed class ColonyEvent
    {
        public int Id;
        public double TimeHours;
        public ColonyEventKind Kind;
        public int Tile;
        public int Slot;
        public string Text;
    }

    /// <summary>Events (IN-09 v1, decided 2026-12-04): small meteorite impacts from a measured flux, and survey discoveries drawn from the deposit map itself. Deterministic from the colony's event seed.</summary>
    public sealed partial class PlanetSimulation
    {
        /// <summary>New craters at least 3.9 m across on Mars, per km2 per Earth year [verified: Daubar et al. 2013, Icarus 225, 506].</summary>
        public const double MarsSmallImpactsPerKm2Year = 1.65e-6;
        /// <summary>The air the Mars rate was measured under, Pa; thicker air stops more small bodies: the rate falls as this over the pressure, and is never raised for thinner air ([rule]).</summary>
        public const double ImpactReferencePressurePa = 600.0;
        /// <summary>The share of its building bill an impact repair takes, and the robot hours ([rule]).</summary>
        public const double ImpactRepairShare = 0.1, ImpactRepairHours = 4.0;
        /// <summary>The most likely a survey is to give away a richer pocket next door ([rule]).</summary>
        public const double MaxDiscoveryChance = 0.25;
        const int EventLogCap = 200;

        /// <summary>Off for tests that need nothing to fall on them.</summary>
        public bool EventsEnabled { get; set; } = true;
        /// <summary>The seed every event is drawn from (saved).</summary>
        public int EventSeed { get; set; }
        /// <summary>Impacts anywhere on the planet since the colony began.</summary>
        public int PlanetImpacts { get; private set; }

        long lastEventDay = long.MinValue;
        int nextEventId = 1;
        readonly List<ColonyEvent> colonyEvents = new List<ColonyEvent>();
        readonly HashSet<(int Tile, int Slot)> damaged = new HashSet<(int, int)>();

        public IReadOnlyList<ColonyEvent> ColonyEvents => colonyEvents;
        public bool IsDamaged(int tileId, int slot) => damaged.Contains((tileId, A(tileId, slot)));
        public int DamagedBuildingCount => damaged.Count;

        /// <summary>Small impacts per km2 per Earth year here.</summary>
        public double ImpactsPerKm2Year =>
            MarsSmallImpactsPerKm2Year * ImpactReferencePressurePa / Math.Max(ImpactReferencePressurePa, planet.SurfacePressureEarth * Electrical.CableEnvironment.StandardPressurePa);

        /// <summary>The expected number of small impacts on the whole planet in a day.</summary>
        public double ImpactsPerDay => ImpactsPerKm2Year * 4.0 * Math.PI * planetRadiusM * planetRadiusM / 1e6 / 365.25;

        static ulong Mix(ulong x)
        {
            x += 0x9E3779B97F4A7C15UL;
            x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
            x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
            return x ^ (x >> 31);
        }

        static double Draw(ref ulong state) { state = Mix(state); return (state >> 11) * (1.0 / 9007199254740992.0); }

        /// <summary>The impacts of one day: a Poisson number of them, each on a tile (equal shares) with a number to choose a building by. The same seed and day give the same ones.</summary>
        public static List<(int Tile, double Pick)> ImpactsOfDay(int seed, long day, double perDay, int tileCount)
        {
            var list = new List<(int, double)>();
            ulong s = Mix((ulong)(uint)seed ^ Mix((ulong)day));
            double limit = Math.Exp(-Math.Min(perDay, 500.0)), p = Draw(ref s);
            while (p > limit && list.Count < 10000)
            {
                int tile = Math.Min(tileCount - 1, (int)(Draw(ref s) * tileCount));
                list.Add((tile, Draw(ref s)));
                p *= Draw(ref s);
            }
            return list;
        }

        void AdvanceEvents()
        {
            long today = (long)Math.Floor(TimeHours / 24.0);
            if (lastEventDay == long.MinValue || !EventsEnabled) { lastEventDay = today; return; }
            while (lastEventDay < today)
            {
                lastEventDay++;
                foreach (var (tile, pick) in ImpactsOfDay(EventSeed, lastEventDay, ImpactsPerDay, TileCount))
                {
                    PlanetImpacts++;
                    Strike(tile, pick);
                }
            }
        }

        /// <summary>The buildings an impact can put out of work: whatever takes or gives power by a wire (battery stores excepted).</summary>
        List<(int Tile, int Slot)> Breakable(int tileId)
        {
            var list = new List<(int, int)>();
            for (int s = 0; s < SlotCount(tileId); s++)
            {
                BuildingType type = GetBuilding(tileId, s);
                if (type == BuildingType.None || type == BuildingType.Battery || A(tileId, s) != s || IsUnderConstruction(tileId, s) || damaged.Contains((tileId, s))) continue;
                if (IsWireOutput(type) || IsWireInput(type)) list.Add((tileId, s));
            }
            return list;
        }

        /// <summary>A fresh crater on a tile: noticed only where the colony has buildings, and then one of them is damaged ([rule]: a tile is far larger than a crater; this is the game's scale).</summary>
        void Strike(int tileId, double pick)
        {
            if (GetTile(tileId).IsWater) return;
            var targets = Breakable(tileId);
            if (targets.Count == 0) return;
            var (tile, slot) = targets[Math.Min(targets.Count - 1, (int)(pick * targets.Count))];
            damaged.Add((tile, slot));
            electricalOrders.Add(new ElectricalOrder { Action = ElectricalAction.RepairImpact, Tile = tile, Slot = slot });
            Record(ColonyEventKind.Impact, tile, slot, $"A fresh crater on tile {tile}: a small meteorite damaged a {BuildingCatalog.NameOf(GetBuilding(tile, slot)).ToLowerInvariant()}. It stands idle until a robot repairs it.");
            wiringStamp = double.NaN; flowDirty = true;
            Settle(null);
        }

        void Record(ColonyEventKind kind, int tile, int slot, string text)
        {
            colonyEvents.Add(new ColonyEvent { Id = nextEventId++, TimeHours = TimeHours, Kind = kind, Tile = tile, Slot = slot, Text = text });
            if (colonyEvents.Count > EventLogCap) colonyEvents.RemoveAt(0);
            Log($"Tile {tile}", kind == ColonyEventKind.Impact ? "Meteorite impact" : "Discovery", 0.0, "", $"T{tile}", text);
        }

        public Resources.MaterialBill ImpactRepairBill(int tileId, int slot) => BuildBill(GetBuilding(tileId, slot)).Times(ImpactRepairShare);

        string RepairImpact(int tileId, int slot)
        {
            var bill = ImpactRepairBill(tileId, slot);
            if (!bill.CoveredBy(Materials)) { electricalOrders.Add(new ElectricalOrder { Action = ElectricalAction.RepairImpact, Tile = tileId, Slot = slot }); return "The stock is short for the repair."; }
            foreach (var (m, kg) in bill.Items()) using (Materials.Because(MassReason.Upkeep)) Materials.Take(m, kg);
            damaged.Remove((tileId, slot));
            wiringStamp = double.NaN; flowDirty = true;
            return null;
        }

        void ForgetDamage(int tileId, int slot)
        {
            if (!damaged.Remove((tileId, slot))) return;
            int i = electricalOrders.FindIndex(o => o.Action == ElectricalAction.RepairImpact && o.Tile == tileId && o.Slot == slot);
            if (i < 0) return;
            WorkTask t = ElectricalTask(electricalOrders[i]);
            electricalOrders.RemoveAt(i);
            Workforce.Tasks.MarkCancelled(t);
            fieldWork.Remove(t);
        }

        /// <summary>The chance a survey of this tile also gives away a richer pocket next door: a tenth of how much the grades around vary (standard deviation over mean), capped ([rule]).</summary>
        public double DiscoveryChance(int tileId, Material material)
        {
            var g = new List<double> { Deposits.GradeOf(tileId, material) };
            foreach (int n in Sphere.Neighbors[tileId]) g.Add(Deposits.GradeOf(n, material));
            double mean = g.Average();
            if (mean <= 0.0) return 0.0;
            double sd = Math.Sqrt(g.Sum(x => (x - mean) * (x - mean)) / g.Count);
            return Math.Min(MaxDiscoveryChance, 0.1 * sd / mean);
        }

        /// <summary>After a survey or assay: the richest neighbouring pocket the map really holds, richer than this tile's and not yet surveyed, may show itself.</summary>
        void RollDiscovery(int tileId, bool force = false)
        {
            if (!EventsEnabled && !force) return;
            int best = -1; Material ore = Material.Rock; double bestRatio = 1.0;
            foreach (Material m in Resources.Materials.Mined)
            {
                if (m == Material.Rock) continue;
                double here = Deposits.GradeOf(tileId, m);
                foreach (int n in Sphere.Neighbors[tileId])
                {
                    double there = Deposits.GradeOf(n, m);
                    if (here <= 0.0 || there <= here || Deposits.IsSurveyed(n) || GetTile(n).IsWater) continue;
                    if (there / here > bestRatio) { bestRatio = there / here; best = n; ore = m; }
                }
            }
            if (best < 0) return;
            ulong s = Mix((ulong)(uint)EventSeed ^ Mix((ulong)tileId * 1000003UL + 7UL));
            if (!force && Draw(ref s) >= DiscoveryChance(tileId, ore)) return;
            Deposits.MarkSurveyed(best);
            Record(ColonyEventKind.Discovery, best, -1, $"Working tile {tileId}, a robot traced a richer pocket of {Resources.Materials.Name(ore).ToLowerInvariant()} onto tile {best}.");
            TileSurveyed?.Invoke(best);
        }

        /// <summary>Debug: an impact on this tile now. False when there is nothing there to damage.</summary>
        public bool DebugForceImpact(int tileId)
        {
            if (tileId < 0 || tileId >= TileCount || GetTile(tileId).IsWater || Breakable(tileId).Count == 0) return false;
            PlanetImpacts++;
            Strike(tileId, 0.0);
            return true;
        }

        /// <summary>Debug: the discovery next to this tile, if the map holds one. True when something was revealed.</summary>
        public bool DebugForceDiscovery(int tileId)
        {
            int before = nextEventId;
            if (tileId >= 0 && tileId < TileCount) RollDiscovery(tileId, true);
            return nextEventId > before;
        }

        void CaptureEvents(SimulationState state)
        {
            state.EventSeed = EventSeed; state.LastEventDay = lastEventDay; state.PlanetImpacts = PlanetImpacts;
            state.ColonyEvents.AddRange(colonyEvents);
            foreach (var (t, s) in damaged.OrderBy(d => d.Tile).ThenBy(d => d.Slot)) { state.DamagedTiles.Add(t); state.DamagedSlots.Add(s); }
        }

        void RestoreEvents(SimulationState state)
        {
            colonyEvents.Clear(); damaged.Clear(); nextEventId = 1; PlanetImpacts = 0; lastEventDay = long.MinValue;
            if (state.Version < 78) return;
            EventSeed = state.EventSeed; lastEventDay = state.LastEventDay; PlanetImpacts = state.PlanetImpacts;
            if (state.ColonyEvents != null) colonyEvents.AddRange(state.ColonyEvents);
            if (colonyEvents.Count > 0) nextEventId = colonyEvents[colonyEvents.Count - 1].Id + 1;
            for (int i = 0; state.DamagedTiles != null && i < state.DamagedTiles.Count; i++) damaged.Add((state.DamagedTiles[i], state.DamagedSlots[i]));
            wiringStamp = double.NaN; flowDirty = true;
        }
    }
}
