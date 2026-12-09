using System;
using System.Collections.Generic;
using KardashevAscent.Simulation.Civilization;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>
    /// Orbital solar power (director 2026-12-09, item 4, M9; docs/design/late-milestones.md §3): collectors in synchronous orbit turn sunlight into a
    /// microwave beam, and a rectenna on the ground turns the beam back into power, a grid source on its tile, the same day and night.
    /// Concept: the DOE/NASA Satellite Power System reference (DOE/ER-0023, 1978): geosynchronous collectors, a 2.45 GHz link.
    /// Rules [rule, TBD]:
    /// <list type="bullet">
    /// <item>Collectors are made of launched aluminium, 0.16 kg/m² (<see cref="SpaceIndustry.CollectorArealDensityKgPerM2"/>, shared with the stellar
    /// stage; Caltech SSPP 2022), assigned to a rectenna. Rectennas save their collector area, so the change needed no planet save change.</item>
    /// <item>Output = collector area × the star's flux at the planet's mean distance × 0.20 (PV, the stellar stage's efficiency) × 0.50 (the
    /// microwave link, a placeholder until the reference report's chain figure is read). No eclipses, no night.</item>
    /// <item>A rectenna takes at most 230 W/m² over half its own ground (version 85): 23 mW/cm² is the reference system's peak beam density at
    /// the rectenna centre, its safety limit [src: DOE/ER-0023, 1978], and half the ground is the same coverage rule as panels
    /// (<see cref="PanelTiers.CoverageLimit"/>).</item>
    /// <item>Assigned collectors stay with the planet; only unassigned launched aluminium goes on to the stellar stage.</item>
    /// </list>
    /// </summary>
    public sealed partial class PlanetSimulation
    {
        /// <summary>DC → microwave → DC, whole link [rule, TBD].</summary>
        public const double BeamLinkEfficiency = 0.50;
        /// <summary>Most beam power a rectenna takes per m² of what it covers, W/m²: the reference beam's peak, its safety limit [src: DOE/ER-0023, 1978].</summary>
        public const double RectennaMaxWm2 = 230.0;

        readonly Dictionary<(int Tile, int Slot), double> rectennas = new Dictionary<(int Tile, int Slot), double>();   // collector area, m²
        readonly Dictionary<int, double> rawOrbital = new Dictionary<int, double>();

        /// <summary>The star's mean flux at the planet's orbit, W/m² (no atmosphere: the collectors are above it).</summary>
        public double OrbitalFluxWm2 => SpaceIndustry.FluxAt(planet.Luminosity, planet.SemiMajorAxis);

        /// <summary>Beam power one m² of collector gives the ground, W.</summary>
        public double CollectorWPerM2 => OrbitalFluxWm2 * SpaceIndustry.CollectorEfficiency * BeamLinkEfficiency;

        /// <summary>The most one rectenna takes, W: half its ground (its slots' share of the tile × the coverage limit) times the density limit.</summary>
        public double RectennaCapW(int tileId) => RectennaMaxWm2 * PanelTiers.CoverageLimit * FootprintSize(BuildingType.Rectenna) * tileAreaM2 / Math.Max(1, SlotCount(tileId));

        double AssignedCollectorKg()
        {
            double m2 = 0.0;
            foreach (double a in rectennas.Values) m2 += a;
            return m2 * SpaceIndustry.CollectorArealDensityKgPerM2;
        }

        /// <summary>Launched aluminium no rectenna's collectors use yet, kg (what would go on to the stellar stage).</summary>
        public double FreeLaunchedAluminiumKg => Math.Max(0.0, LaunchedKg(KardashevAscent.Simulation.Resources.Material.Aluminium) - AssignedCollectorKg());

        public bool PlaceRectenna(int tileId, int slot)
        {
            if (!CanPlace(BuildingType.Rectenna, tileId, slot) || KnowledgeBlocker(BuildingType.Rectenna) != null)
                return false;
            StartSite(tileId, slot, BuildBill(BuildingType.Rectenna), BuildTimes.Hours(BuildingType.Rectenna));
            rectennas[(tileId, slot)] = 0.0;
            Occupy(tileId, FootprintFor(BuildingType.Rectenna, tileId, slot));
            flowDirty = true;
            Settle((tileId, slot));
            return true;
        }

        /// <summary>Turn launched aluminium into collectors for this rectenna: up to <paramref name="areaM2"/> m², as far as the free aluminium goes. Returns the m² added.</summary>
        public double AssignCollectors(int tileId, int slot, double areaM2)
        {
            if (!rectennas.TryGetValue((tileId, slot), out double have) || areaM2 <= 0.0) return 0.0;
            double add = Math.Min(areaM2, FreeLaunchedAluminiumKg / SpaceIndustry.CollectorArealDensityKgPerM2);
            if (add <= 0.0) return 0.0;
            rectennas[(tileId, slot)] = have + add;
            flowDirty = true;
            if (!stepping) GenerationW = ComputeGeneration() + RtgW;
            return add;
        }

        bool RectennaWorks((int Tile, int Slot) key) =>
            !(Build.QueueCount > 0 && Build.IsQueued(key.Tile, key.Slot)) && WiredOrOff(key);   // like any generator: a tile off the grid makes nothing for it

        double RectennaOutputW((int Tile, int Slot) key) => Math.Min(rectennas[key] * CollectorWPerM2, RectennaCapW(key.Tile));

        /// <summary>One rectenna now: its collectors, what it gives the grid, and its cap.</summary>
        public (double CollectorM2, double OutputW, double CapW) RectennaInfo(int tileId, int slot)
        {
            if (!rectennas.ContainsKey((tileId, slot))) return default;
            var key = (tileId, slot);
            return (rectennas[key], RectennaWorks(key) ? RectennaOutputW(key) : 0.0, RectennaCapW(tileId));
        }

        public IEnumerable<(int Tile, int Slot)> Rectennas() => rectennas.Keys;

        /// <summary>Power the rectennas put on the grid (after the lines), W.</summary>
        public double OrbitalPowerW() { EnsureFlow(); return Delivered(rawOrbital); }

        void RawOrbitalByTile(Dictionary<int, double> map)
        {
            if (rectennas.Count == 0) return;
            foreach (var key in rectennas.Keys)
            {
                if (rectennas[key] <= 0.0 || !RectennaWorks(key)) continue;
                map[key.Tile] = (map.TryGetValue(key.Tile, out double v) ? v : 0.0) + RectennaOutputW(key);
            }
        }

        bool RemoveRectenna(int tileId, int slot)
        {
            if (!rectennas.ContainsKey((tileId, slot))) return false;
            Dismantle(tileId, slot, BuildingType.Rectenna);
            rectennas.Remove((tileId, slot));   // its collectors' aluminium is free again (it is still in orbit)
            Vacate(tileId, slot);
            flowDirty = true;
            return true;
        }

        // ---- saves ----

        void SaveRectennas(SimulationState state)
        {
            foreach (var kv in rectennas)
                state.Buildings.Add(new BuildingRecord { Tile = kv.Key.Tile, Slot = kv.Key.Slot, Type = BuildingType.Rectenna, RectennaCollectorM2 = kv.Value });
        }

        void RestoreRectenna(BuildingRecord r, bool site)
        {
            if (r.Tile < 0 || r.Tile >= TileCount || r.Slot < 0 || r.Slot >= SlotCount(r.Tile) || GetBuilding(r.Tile, r.Slot) != BuildingType.None)
                return;
            if (site) Build.RestoreSite(r.Tile, r.Slot, WithStandIns(BuildBill(BuildingType.Rectenna), r.Tile, r.Slot), PaidShareOf(r, 0.0), WorkOf(r), BuildTimes.Hours(BuildingType.Rectenna));
            rectennas[(r.Tile, r.Slot)] = Math.Max(0.0, r.RectennaCollectorM2);
        }
    }
}
