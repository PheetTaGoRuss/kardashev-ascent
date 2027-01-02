using System;
using System.Collections.Generic;
using System.Linq;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Solar;
using System.Numerics;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>
    /// The landing rule for metals (game rule, director 2026-12-04): a good landing tile has copper, and a battery metal (lithium, or salt for sodium cells), within one short
    /// charger chain: at most <see cref="LandingChargers"/> chargers. The default pick prefers such a tile; a player who lands elsewhere is warned, never blocked.
    /// </summary>
    public sealed partial class PlanetSimulation
    {
        /// <summary>Most chargers in the chain the landing rule allows.</summary>
        public const int LandingChargers = 2;

        /// <summary>How many tiles, nearest the usual spot first, the default pick tries (a limit on start-up time, game rule).</summary>
        const int LandingCandidates = 24;

        /// <summary>Most new charger spots kept at each step of the chain: those nearest a metal still missing (a limit on start-up time, game rule).</summary>
        const int LandingSpotsPerStep = 24;

        /// <summary>The charger tiles, in order from <paramref name="from"/>, that bring <paramref name="metal"/> in reach (empty: none needed); null when it stays out of reach.</summary>
        public IReadOnlyList<int> MetalChargerChain(int from, Material metal, int chargers = LandingChargers) =>
            ReachableMetals(from, new[] { metal }, chargers).TryGetValue(metal, out var chain) ? chain : null;

        /// <summary>
        /// Can the smallest load of <paramref name="metal"/> be brought to <paramref name="from"/> with at most <paramref name="chargers"/> chargers on the way,
        /// each leg on one charge of the planning robot? Power lines the chargers would need are not counted.
        /// </summary>
        public bool CanReachMetal(int from, Material metal, int chargers = LandingChargers) => MetalChargerChain(from, metal, chargers) != null;

        /// <summary>Which of these metals can be brought to <paramref name="from"/> (see <see cref="CanReachMetal"/>), each with its charger tiles.</summary>
        Dictionary<Material, List<int>> ReachableMetals(int from, IReadOnlyList<Material> metals, int chargers)
        {
            var found = new Dictionary<Material, List<int>>();
            if (Routes == null || from < 0 || from >= TileCount) return found;
            var wanted = metals.Select(m => (Metal: m, Tiles: Enumerable.Range(0, TileCount).Where(t => Deposits.GradeOf(t, m) > 0.0).ToList())).Where(w => w.Tiles.Count > 0).ToList();
            double capacityWh = PlanningHauler()?.Battery.CapacityWh ?? Robots.RobotSpecs.BatteryCapacityWh;
            // no leg longer than this many hours of plain driving can fit on one charge
            double maxHours = Routes.DrivePowerW > 0.0 ? capacityWh / Routes.DrivePowerW : double.PositiveInfinity;
            var parent = new Dictionary<int, int> { { from, -1 } };
            List<int> ChainTo(int s) { var c = new List<int>(); for (; s != from; s = parent[s]) c.Insert(0, s); return c; }
            var frontier = new List<int> { from };
            for (int depth = 0; frontier.Count > 0 && found.Count < wanted.Count; depth++)
            {
                foreach (int s in frontier)
                    foreach (var (metal, tiles) in wanted)
                    {
                        if (found.ContainsKey(metal)) continue;
                        foreach (int d in tiles)
                        {
                            if (d == s) { found[metal] = ChainTo(s); break; }
                            if (Routes.HoursBetween(s, d) > maxHours) continue;
                            HaulLeg there = HaulLegCost(s, d, 0.0), back = HaulLegCost(d, s, MinHaulLoadKg);   // out empty and home loaded on one charge
                            if (there.Reachable && back.Reachable && there.TotalWh + back.TotalWh <= LegBudgetFor(back)) { found[metal] = ChainTo(s); break; }
                        }
                    }
                var next = new List<int>();
                if (depth >= chargers || found.Count == wanted.Count) break;
                foreach (var (metal, tiles) in wanted)
                {
                    if (found.ContainsKey(metal)) continue;
                    var toward = Enumerable.Range(0, TileCount).Where(t => !parent.ContainsKey(t) && !GetTile(t).IsWater && IsOpenGround(t))
                        .OrderByDescending(t => tiles.Max(d => Vector3.Dot(Sphere.Centers[t], Sphere.Centers[d]))).ThenBy(t => t);
                    int kept = 0;
                    foreach (int t in toward)
                    {
                        foreach (int s in frontier)
                        {
                            if (Routes.HoursBetween(s, t) > maxHours || !LegFits(s, t, 0.0) || !LegFits(t, s, MinHaulLoadKg)) continue;
                            parent[t] = s; next.Add(t); kept++; break;
                        }
                        if (kept >= LandingSpotsPerStep) break;
                    }
                }
                frontier = next;
            }
            return found;
        }

        /// <summary>How well a landing tile meets the rule: 1 for copper in reach plus 1 for a battery metal in reach (2 meets it).</summary>
        public int LandingMetalScore(int tile)
        {
            var found = ReachableMetals(tile, new[] { Material.Copper, Material.Lithium, Material.Salt }, LandingChargers);
            return (found.ContainsKey(Material.Copper) ? 1 : 0) + (found.ContainsKey(Material.Lithium) || found.ContainsKey(Material.Salt) ? 1 : 0);
        }

        /// <summary>A warning for the landing screen: which metal cannot be reached from this tile, or null when the rule is met.</summary>
        public string LandingMetalWarning(int tile)
        {
            var found = ReachableMetals(tile, new[] { Material.Copper, Material.Lithium, Material.Salt }, LandingChargers);
            var missing = new List<string>();
            if (!found.ContainsKey(Material.Copper)) missing.Add("copper");
            if (!found.ContainsKey(Material.Lithium) && !found.ContainsKey(Material.Salt)) missing.Add("a battery metal (lithium, or salt for sodium cells)");
            return missing.Count == 0 ? null : $"Out of reach from here, even with {LandingChargers} chargers: {string.Join(" and ", missing)}. You can still land.";
        }

        /// <summary>A winter counts as dark while the noon sun stays below this, degrees ([rule]; on Mars it starts at about 55 degrees of latitude, see docs/development/balance-findings.md).</summary>
        public const double DarkWinterNoonDeg = 10.0;

        /// <summary>
        /// A warning for the landing screen: the noon sun stays very low for part of the year here, or null. In words, not numbers: the latitude itself stays hidden until the
        /// colony measures it (UI-11a; the director accepted this hint on 2027-01-02). Null on a tidally locked planet, which has no seasons, and when it lasts under two days.
        /// </summary>
        public string LandingWinterWarning(int tile)
        {
            if (tile < 0 || tile >= TileCount || planet.TidallyLocked || YearLengthHours <= 0.0) return null;
            double days = SunPath.LowNoonHours(Sphere.Latitude(tile), planet.Obliquity, planet.Eccentricity, planet.PerihelionLongitude, YearLengthHours, DarkWinterNoonDeg) / 24.0;
            if (days < 2.0) return null;
            return $"{(days >= 60.0 ? "Long, dark" : "Dark")} winters here: solar power may fail for {(days >= 60.0 ? "months" : days >= 14.0 ? "weeks" : "days")}.";
        }

        /// <summary>
        /// The default landing tile on a planet record: the usual pick when it meets the metal rule, else the nearest of the next candidates that does,
        /// else the one meeting most of it (the usual pick on a tie).
        /// </summary>
        static int RecordLanding(HexSphere sphere, PlanetSurface surface, PlanetRecord record)
        {
            var goal = PlanetFrame.FromLatLon(20.0 * Math.PI / 180.0, 0.0);
            int rank = 0;
            for (int t = 0; t < sphere.TileCount; t++) rank = Math.Max(rank, Terrains.BaseSiteRank(surface.Terrain[t]));
            var candidates = Enumerable.Range(0, sphere.TileCount).Where(t => rank > 0 && Terrains.BaseSiteRank(surface.Terrain[t]) == rank)
                .OrderByDescending(t => Vector3.Dot(sphere.Centers[t], goal)).ThenBy(t => t).Take(LandingCandidates).ToList();
            if (candidates.Count == 0) return -1;
            var probe = new PlanetSimulation(sphere, surface, record, candidates[0]);
            int best = candidates[0], bestScore = -1;
            foreach (int t in candidates)
            {
                int score = probe.LandingMetalScore(t);
                if (score > bestScore) { best = t; bestScore = score; }
                if (score == 2) break;
            }
            return best;
        }
    }
}
