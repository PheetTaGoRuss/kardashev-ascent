using System;
using System.Collections.Generic;
using KardashevAscent.Simulation.Energy;
using KardashevAscent.Simulation.Resources;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>Filling the daily history (phase 4). Reading only: nothing here changes the colony. A day is the milestone day (<see cref="DayAveragePowerW"/>).</summary>
    public sealed partial class PlanetSimulation
    {
        public DailyHistory Records { get; } = new DailyHistory();

        static readonly EnergySourceKind[] SourceKinds = (EnergySourceKind[])Enum.GetValues(typeof(EnergySourceKind));

        /// <summary>The series name of the energy one kind of source made in a day, Wh.</summary>
        public static string MadeSeries(EnergySourceKind kind) => "energy.made." + kind.ToString().ToLowerInvariant();
        /// <summary>The series name of a material's "mined", "used" or "held" figure, kg.</summary>
        public static string MaterialSeries(Material m, string what) => "material." + m + "." + what;

        // the day being recorded
        readonly double[] recMadeWh = new double[SourceKinds.Length];
        double recTotalWh, recUsedWh, recCurtailedWh, recStoredDeltaWh;
        double recHeatWh;
        int recUpgrades, recLost, lostSeen;
        // materials mined and used before the mass book last started, and what it showed when the day began
        readonly double[] recMinedKg = new double[KardashevAscent.Simulation.Resources.Materials.All.Length], recUsedKg = new double[KardashevAscent.Simulation.Resources.Materials.All.Length];
        readonly double[] bookMined = new double[KardashevAscent.Simulation.Resources.Materials.All.Length], bookUsed = new double[KardashevAscent.Simulation.Resources.Materials.All.Length];

        /// <summary>What each source made in this step (after the lines on the lander grid, as made on an island). Read straight after the flow is computed.</summary>
        void RecordMade(double hours)
        {
            foreach (TileSource source in TileSources)
                foreach (var kv in source.Raw)
                {
                    double share = !WiredGrid ? 1.0 : !poweredTiles.Contains(kv.Key) ? 1.0 : tileFactor.TryGetValue(kv.Key, out double f) ? f : 0.0;
                    recMadeWh[(int)source.Kind] += kv.Value * share * hours;
                }
        }

        void RecordStep(double hours, in GridStep grid)
        {
            recMadeWh[(int)EnergySourceKind.Rtg] += grid.RtgW * hours;
            recMadeWh[(int)EnergySourceKind.Battery] += grid.DischargeW * hours;
            recTotalWh += GenerationW * hours;
            recUsedWh += KardashevPowerW * hours;
            recCurtailedWh += CurtailedW * hours;
            recStoredDeltaWh += BatteryStoredRateW * hours;
            recHeatWh += TotalWasteHeatW * hours;
        }

        void BookTotals(Material m, out double mined, out double used)
        {
            mined = MassBook.CreditKg(m, MassReason.Mined) + MassBook.CreditKg(m, MassReason.Excavated);
            used = 0.0;
            foreach (MassReason r in AllReasons)
                if (r != MassReason.Transfer && r != MassReason.Debug) used += MassBook.DebitKg(m, r);
        }

        static readonly MassReason[] AllReasons = (MassReason[])Enum.GetValues(typeof(MassReason));

        void CloseRecordDay()
        {
            Records.Put("energy.made", recTotalWh);
            foreach (EnergySourceKind k in SourceKinds) Records.Put(MadeSeries(k), recMadeWh[(int)k]);
            Records.Put("energy.used", recUsedWh);
            Records.Put("energy.curtailed", recCurtailedWh);
            Records.Put("energy.stored", Grid.Battery.StoredWh);
            Records.Put("energy.heat", recHeatWh);
            Records.Put("energy.balance", recTotalWh - recUsedWh - recCurtailedWh - recStoredDeltaWh);

            var held = new double[KardashevAscent.Simulation.Resources.Materials.All.Length];
            var seen = new HashSet<MaterialStock> { Materials };
            foreach (Material m in KardashevAscent.Simulation.Resources.Materials.All) held[(int)m] = Materials[m];
            foreach (var p in inventories.Places)
            {
                MaterialStock s = inventories.StockOf(p);
                if (seen.Add(s)) foreach (Material m in KardashevAscent.Simulation.Resources.Materials.All) held[(int)m] += s[m];
            }
            foreach (Material m in KardashevAscent.Simulation.Resources.Materials.All)
            {
                int i = (int)m;
                BookTotals(m, out double mined, out double used);
                Records.Put(MaterialSeries(m, "mined"), recMinedKg[i] + mined - bookMined[i]);
                Records.Put(MaterialSeries(m, "used"), recUsedKg[i] + used - bookUsed[i]);
                Records.Put(MaterialSeries(m, "held"), held[i]);
                bookMined[i] = mined; bookUsed[i] = used; recMinedKg[i] = 0.0; recUsedKg[i] = 0.0;
            }

            Records.Put("robots.count", Workforce.Robots.Count);
            Records.Put("robots.lost", recLost + RobotsDestroyed - lostSeen);
            Records.Put("robots.upgraded", recUpgrades);
            int panelCount = 0, buildings = 0;
            foreach (var b in WireableBuildings())
            {
                if (Build.QueueCount > 0 && Build.IsQueued(b.Tile, b.Slot)) continue;
                if (b.Type == BuildingType.SolarPanel || b.Type == BuildingType.FloatingSolar) panelCount++; else buildings++;
            }
            foreach (var key in storageBuildings.Keys) if (!(Build.QueueCount > 0 && Build.IsQueued(key.Tile, key.Slot))) buildings++;
            foreach (var key in converterBuildings.Keys) if (!(Build.QueueCount > 0 && Build.IsQueued(key.Tile, key.Slot))) buildings++;
            Records.Put("panels.count", panelCount);
            Records.Put("buildings.count", buildings);
            Records.Put("milestone.level", MilestonesReached);
            Records.CloseDay();

            Array.Clear(recMadeWh, 0, recMadeWh.Length);
            recTotalWh = recUsedWh = recCurtailedWh = recStoredDeltaWh = recHeatWh = 0.0;
            recUpgrades = 0; recLost = 0; lostSeen = RobotsDestroyed;
        }

        void CaptureRecords(SimulationState state)
        {
            state.RecordDays = Records.Days;
            state.RecordDayHeatWh = recHeatWh;
            state.Records = Records.Capture();
            var day = new List<double>(recMadeWh) { recTotalWh, recUsedWh, recCurtailedWh, recStoredDeltaWh, recUpgrades, recLost + RobotsDestroyed - lostSeen };
            state.RecordDayEnergy = day;
            state.RecordDayMined = new List<double>(); state.RecordDayUsed = new List<double>();
            foreach (Material m in KardashevAscent.Simulation.Resources.Materials.All)
            {
                BookTotals(m, out double mined, out double used);
                state.RecordDayMined.Add(recMinedKg[(int)m] + mined - bookMined[(int)m]);
                state.RecordDayUsed.Add(recUsedKg[(int)m] + used - bookUsed[(int)m]);
            }
        }

        /// <summary>Called after a load, when the mass book has started again. A save from before version 75 starts with an empty history.</summary>
        void RestoreRecords(SimulationState state)
        {
            bool has = state.Version >= 75;
            Records.Restore(has ? state.RecordDays : 0, has ? state.Records : null);
            Array.Clear(recMadeWh, 0, recMadeWh.Length);
            recHeatWh = has ? state.RecordDayHeatWh : 0.0;
            recTotalWh = recUsedWh = recCurtailedWh = recStoredDeltaWh = 0.0; recUpgrades = 0; recLost = 0; lostSeen = RobotsDestroyed;
            var day = has ? state.RecordDayEnergy : null;
            int n = SourceKinds.Length;
            if (day != null && day.Count == n + 6)
            {
                for (int i = 0; i < n; i++) recMadeWh[i] = day[i];
                recTotalWh = day[n]; recUsedWh = day[n + 1]; recCurtailedWh = day[n + 2]; recStoredDeltaWh = day[n + 3]; recUpgrades = (int)day[n + 4]; recLost = (int)day[n + 5];
            }
            foreach (Material m in KardashevAscent.Simulation.Resources.Materials.All)
            {
                int i = (int)m;
                recMinedKg[i] = has && state.RecordDayMined != null && i < state.RecordDayMined.Count ? state.RecordDayMined[i] : 0.0;
                recUsedKg[i] = has && state.RecordDayUsed != null && i < state.RecordDayUsed.Count ? state.RecordDayUsed[i] : 0.0;
                BookTotals(m, out bookMined[i], out bookUsed[i]);
            }
        }
    }
}
