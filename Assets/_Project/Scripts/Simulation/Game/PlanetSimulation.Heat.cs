using System;
using System.Collections.Generic;
using KardashevAscent.Simulation.Climate;
using KardashevAscent.Simulation.Energy;
using KardashevAscent.Simulation.Planet;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>
    /// Waste heat in play (EN-09, EN-12): each step every watt released is put on a tile, and the tile's air warms by the local T^4 balance (<see cref="WasteHeat.LocalWarmingK"/>). Used power ends as heat;
    /// a reactor and the RTGs also reject their conversion heat; the lines their losses. [assumption] Power used off the lander tile (industry apart) is counted at the lander tile; curtailed power is never drawn.
    /// </summary>
    public sealed partial class PlanetSimulation
    {
        /// <summary>Thermal power of a fresh MMRTG, W [src: NASA MMRTG fact sheet: about 2 000 W thermal for 110 W electric].</summary>
        public const double RtgThermalW = 2000.0;

        Dictionary<int, double> tileHeatW = new Dictionary<int, double>(), nextHeatW = new Dictionary<int, double>();
        readonly Dictionary<int, double> tileWarmingK = new Dictionary<int, double>();
        double conversionHeatW, lineHeatW;
        /// <summary>Test hook: extra heat released on a tile, W.</summary>
        internal readonly Dictionary<int, double> ExtraHeatForTests = new Dictionary<int, double>();

        /// <summary>The heat released on a tile over the last step, W.</summary>
        public double TileWasteHeatW(int tileId) => tileHeatW.TryGetValue(tileId, out double w) ? w : 0.0;
        /// <summary>How much that heat warms the tile's air, K.</summary>
        public double TileWarmingK(int tileId) => tileWarmingK.TryGetValue(tileId, out double k) ? k : 0.0;
        /// <summary>All heat released by the colony over the last step, W.</summary>
        public double TotalWasteHeatW { get; private set; }
        /// <summary>Of that: the heat of conversion in reactors and RTGs, and the losses in the lines, W.</summary>
        public double ConversionHeatW => conversionHeatW;
        public double LineHeatW => lineHeatW;
        /// <summary>The tiles that released heat in the last step.</summary>
        public IReadOnlyCollection<int> HeatedTiles => tileHeatW.Keys;

        void AddHeat(int tile, double w)
        {
            if (w <= 0.0) return;
            nextHeatW[tile] = (nextHeatW.TryGetValue(tile, out double v) ? v : 0.0) + w;
        }

        /// <summary>The heat that goes with generating: read straight after the flow is computed.</summary>
        void LedgerGeneration()
        {
            nextHeatW.Clear();
            conversionHeatW = 0.0;
            foreach (var kv in rawFission)
            {
                double w = kv.Value * (1.0 - Reactor.Efficiency) / Reactor.Efficiency;
                AddHeat(kv.Key, w); conversionHeatW += w;
            }
            double years = TimeHours / Rtg.HoursPerYear;
            double rtg = Math.Max(0.0, Grid.RtgUnits * RtgThermalW * Math.Exp(-Rtg.FuelDecayPerYear * years) - Grid.RtgPowerW(years));
            AddHeat(BaseTileId, rtg); conversionHeatW += rtg;
            // line losses lie along the lines, in step with the square of what each tile's line carries (resistive loss)
            lineHeatW = WiredGrid ? flowLoss : 0.0;
            if (lineHeatW > 0.0)
            {
                double sum = 0.0;
                foreach (var kv in tileFlow) sum += kv.Value * kv.Value;
                if (sum <= 0.0) AddHeat(BaseTileId, lineHeatW);
                else foreach (var kv in tileFlow) AddHeat(kv.Key, lineHeatW * kv.Value * kv.Value / sum);
            }
        }

        readonly List<int> industryTiles = new List<int>();

        /// <summary>The heat of the power used this step, then the new warming.</summary>
        void LedgerUse(double usedW, double industrialW)
        {
            industryTiles.Clear();
            if (industrialW > 0.0)
            {
                foreach (var w in workshops) if (!(Build.QueueCount > 0 && Build.IsQueued(w.Tile, w.Slot))) industryTiles.Add(w.Tile);
                foreach (var m in refineryModules.Keys) if (!(Build.QueueCount > 0 && Build.IsQueued(m.Tile, m.Slot))) industryTiles.Add(m.Tile);
            }
            double industry = industryTiles.Count > 0 ? Math.Min(industrialW, usedW) : 0.0;
            foreach (int t in industryTiles) AddHeat(t, industry / industryTiles.Count);
            AddHeat(BaseTileId, usedW - industry);
            foreach (var kv in ExtraHeatForTests) AddHeat(kv.Key, kv.Value);
            foreach (var kv in districtHeatW) AddHeat(kv.Key, kv.Value);   // what Districts use, lose on the way and lose in their stores warms their own region
            foreach (var kv in hydrogenStores) AddHeat(kv.Key.Tile, kv.Value.HeatW);   // the electrolysers' and fuel cells' heat
            foreach (var kv in massDrivers) AddHeat(kv.Key.Tile, kv.Value.UsedW * (1.0 - Civilization.SpaceIndustry.LaunchEfficiency));   // the rest leaves the planet as the capsules' motion
            (tileHeatW, nextHeatW) = (nextHeatW, tileHeatW);
            UpdateWarming();
        }

        void UpdateWarming()
        {
            tileWarmingK.Clear();
            double total = 0.0;
            foreach (var kv in tileHeatW)
            {
                total += kv.Value;
                double k = WasteHeat.LocalWarmingK(AnnualAirTemperature(kv.Key) + 273.15, kv.Value / tileAreaM2);
                if (k > 0.0) tileWarmingK[kv.Key] = k;
            }
            TotalWasteHeatW = total;
            liveAirTime = double.NaN;   // remembered air temperatures are out of date
        }

        void CaptureHeat(SimulationState state)
        {
            state.HeatTiles = new List<int>(tileHeatW.Keys);
            state.HeatTileW = new List<double>(tileHeatW.Values);
        }

        void RestoreHeat(SimulationState state)
        {
            tileHeatW.Clear();
            if (state.Version >= 76 && state.HeatTiles != null && state.HeatTileW != null)
                for (int i = 0; i < state.HeatTiles.Count && i < state.HeatTileW.Count; i++)
                    if (state.HeatTiles[i] >= 0 && state.HeatTiles[i] < TileCount) tileHeatW[state.HeatTiles[i]] = state.HeatTileW[i];
            UpdateWarming();
        }
    }
}
