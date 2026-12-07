using System.Collections.Generic;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Resources;
using Material = KardashevAscent.Simulation.Resources.Material;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// How busy a refinery has been, from what the advice saw each time it was asked (game time, the last week). A second refinery is only ever suggested when
    /// exactly one of the kind stands, it is wired, and it ran for most of that time.
    /// </summary>
    public static class RefineryLoad
    {
        public const double BusyShare = 0.8;      // [rule]
        const double WindowDays = 7.0, NeededDays = 3.0;

        static IPlanetSimulation owner;
        static readonly Dictionary<BuildingType, List<(double Hours, bool Busy)>> seen = new Dictionary<BuildingType, List<(double, bool)>>();

        static List<(int Tile, int Slot, bool Site)> Of(IPlanetSimulation sim, SimulationState state, BuildingType type)
        {
            var list = new List<(int, int, bool)>();
            foreach (BuildingRecord r in state.Buildings)
                if (r.Type == type) list.Add((r.Tile, r.Slot, r.UnderConstruction));
            return list;
        }

        /// <summary>Note now whether the refineries are running a batch.</summary>
        public static void Note(IPlanetSimulation sim)
        {
            if (owner != sim) { owner = sim; seen.Clear(); }
            SimulationState state = sim.CaptureState();
            foreach (BuildingType type in new[] { BuildingType.AluminaPlant, BuildingType.Electrolyser })
            {
                var of = Of(sim, state, type);
                if (!seen.TryGetValue(type, out var samples)) seen[type] = samples = new List<(double, bool)>();
                if (of.Count != 1 || of[0].Site || !sim.IsBuildingWired(of[0].Tile, of[0].Slot)) { samples.Clear(); continue; }
                bool busy = false;
                foreach (RefineBatchRecord b in state.RefineBatches)
                    if (b.Tile == of[0].Tile && b.Slot == of[0].Slot) busy = true;
                if (samples.Count > 0 && samples[samples.Count - 1].Hours >= sim.TimeHours) samples.RemoveAt(samples.Count - 1);
                samples.Add((sim.TimeHours, busy));
                double day = sim.DayLengthHours > 0.0 ? sim.DayLengthHours : 24.0;
                while (samples.Count > 2 && sim.TimeHours - samples[1].Hours > WindowDays * day) samples.RemoveAt(0);
            }
        }

        public static bool SecondJustified(IPlanetSimulation sim, BuildingType type)
        {
            Note(sim);
            if (!seen.TryGetValue(type, out var samples) || samples.Count < 2) return false;
            double day = sim.DayLengthHours > 0.0 ? sim.DayLengthHours : 24.0, total = samples[samples.Count - 1].Hours - samples[0].Hours, busy = 0.0;
            if (total < NeededDays * day) return false;
            for (int i = 1; i < samples.Count; i++)
                if (samples[i - 1].Busy) busy += samples[i].Hours - samples[i - 1].Hours;
            return busy >= BusyShare * total;
        }

        /// <summary>" About N days at the present rate." for aluminium that is short by this much, or empty when none is being made.</summary>
        public static string AluminiumEta(IPlanetSimulation sim, double shortKg)
        {
            double rate = NextStepAdvisor.AluminiumPerDayKg(sim);
            return rate > 0.0 && shortKg > 0.0 ? $" About {System.Math.Ceiling(shortKg / rate):0} days at {NextStepAdvisor.MassText(rate)}/day." : "";
        }
    }
}
