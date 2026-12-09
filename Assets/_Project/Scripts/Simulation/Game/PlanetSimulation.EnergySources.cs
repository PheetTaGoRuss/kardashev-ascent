using System;
using System.Collections.Generic;
using KardashevAscent.Simulation.Energy;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>The grid's sources under one contract, and its named loads (M7). Reading only: nothing here changes what flows.</summary>
    public sealed partial class PlanetSimulation
    {
        /// <summary>A generator family that fills a raw power per tile map.</summary>
        sealed class TileSource : IEnergySource
        {
            readonly Action<Dictionary<int, double>> fill;
            readonly Func<int> units;
            readonly Action ensure;
            public readonly Dictionary<int, double> Raw;
            public TileSource(string id, EnergySourceKind kind, Dictionary<int, double> raw, Action<Dictionary<int, double>> fill, Func<int> units, Action ensure)
            { Id = id; Kind = kind; Raw = raw; this.fill = fill; this.units = units; this.ensure = ensure; }
            public string Id { get; }
            public EnergySourceKind Kind { get; }
            public void Refill() { Raw.Clear(); fill(Raw); }
            public double OutputW(int tileId) { ensure(); return Raw.TryGetValue(tileId, out double w) ? w : 0.0; }
            public EnergySourceState State { get { ensure(); double t = 0.0; foreach (var kv in Raw) t += kv.Value; return new EnergySourceState(units(), t); } }
        }

        sealed class RtgSource : IEnergySource
        {
            readonly PlanetSimulation sim;
            public RtgSource(PlanetSimulation sim) { this.sim = sim; }
            public string Id => "rtg";
            public EnergySourceKind Kind => EnergySourceKind.Rtg;
            double Now => sim.Grid.RtgPowerW(sim.TimeHours / Rtg.HoursPerYear);
            public double OutputW(int tileId) => tileId == sim.BaseTileId ? Now : 0.0;
            public EnergySourceState State => new EnergySourceState(sim.Grid.RtgUnits, Now);
        }

        /// <summary>The battery bank as a source: its output is what it gave the loads in the last step.</summary>
        sealed class BatterySource : IEnergySource
        {
            readonly PlanetSimulation sim;
            public BatterySource(PlanetSimulation sim) { this.sim = sim; }
            public string Id => "battery";
            public EnergySourceKind Kind => EnergySourceKind.Battery;
            public double OutputW(int tileId) => tileId == sim.BaseTileId ? sim.Grid.Last.DischargeW : 0.0;
            public EnergySourceState State => new EnergySourceState(1, sim.Grid.Last.DischargeW, sim.Grid.Battery.StoredWh, sim.Grid.Battery.CapacityWh);
        }

        TileSource[] tileSources;
        IEnergySource[] energySources;

        /// <summary>The sources whose power is placed on tiles, in the order the flow adds them up (the order is part of the determinism).</summary>
        TileSource[] TileSources => tileSources ?? (tileSources = new[]
        {
            new TileSource("solar", EnergySourceKind.Solar, rawPanels, RawPanelsByTile, () => panels.Count, EnsureFlow),
            new TileSource("tidal", EnergySourceKind.Tidal, rawTidal, RawTidalByTile, () => tidalTurbines.Count, EnsureFlow),
            new TileSource("wave", EnergySourceKind.Wave, rawWave, RawWaveByTile, () => waveConverters.Count, EnsureFlow),
            new TileSource("barrage", EnergySourceKind.Barrage, rawBarrage, RawBarrageByTile, () => barrages.Count, EnsureFlow),
            new TileSource("wind", EnergySourceKind.Wind, rawWind, RawWindByTile, () => windTurbines.Count, EnsureFlow),
            new TileSource("fission", EnergySourceKind.Fission, rawFission, RawFissionByTile, () => reactors.Count, EnsureFlow),
            new TileSource("orbital", EnergySourceKind.Orbital, rawOrbital, RawOrbitalByTile, () => rectennas.Count, EnsureFlow),
        });

        /// <summary>Every source on the grid under the common contract.</summary>
        public IReadOnlyList<IEnergySource> EnergySources
        {
            get
            {
                if (energySources == null)
                {
                    var list = new List<IEnergySource>(TileSources) { new RtgSource(this), new BatterySource(this), new HydrogenSource(this) };
                    energySources = list.ToArray();
                }
                return energySources;
            }
        }

        // what the loads of the last step asked for and got
        double loadNetworkW, loadCriticalW, loadComputingW, loadWorkshopW, loadCircuitW, loadDockW, loadTopUpW;

        /// <summary>
        /// The grid's named producers and consumers over the last step. Priority power goes to the network first, then robots charging below 20 %, then computing, the workshop
        /// and plants, then circuits (the split among the last three is only for reading: the grid serves them as one).
        /// </summary>
        public IReadOnlyList<GridEntry> GridEntries()
        {
            GridStep g = Grid.Last;
            var list = new List<GridEntry>();
            foreach (IEnergySource s in EnergySources)
            {
                double w = s.Kind == EnergySourceKind.Rtg ? g.RtgW : s.Kind == EnergySourceKind.Battery ? g.DischargeW : s.State.OutputW;
                list.Add(new GridEntry(s.Id, GridEntryKind.Source, w, w));
            }
            double left = g.PriorityServedW;
            void Priority(string id, double asked) { double got = Math.Min(asked, left); left -= got; list.Add(new GridEntry(id, GridEntryKind.Load, asked, got)); }
            double baseline = Math.Min(g.DemandW, Math.Max(0.0, Grid.BaselineW));
            list.Add(new GridEntry("colony.baseline", GridEntryKind.Load, baseline, g.BaselineServedW));
            list.Add(new GridEntry("colony.growth", GridEntryKind.Load, g.DemandW - baseline, g.ServedW - g.BaselineServedW));
            Priority("network", loadNetworkW);
            Priority("robots.critical", loadCriticalW);
            Priority("computing", loadComputingW);
            Priority("workshop", loadWorkshopW);
            Priority("circuits", loadCircuitW);
            list.Add(new GridEntry("robots.dock", GridEntryKind.Load, loadDockW, g.DockServedW));
            list.Add(new GridEntry("robots.topup", GridEntryKind.Load, loadTopUpW, g.TopUpServedW));
            list.Add(new GridEntry("battery.charge", GridEntryKind.Load, g.ChargeW, g.ChargeW));
            list.Add(new GridEntry("hydrogen.charge", GridEntryKind.Load, g.BackupChargeW, g.BackupChargeW));
            list.Add(new GridEntry("curtailed", GridEntryKind.Load, g.CurtailedW, g.CurtailedW));
            return list;
        }
    }
}
