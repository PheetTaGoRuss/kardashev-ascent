using System;
using System.Collections.Generic;
using KardashevAscent.Simulation.Energy;
using KardashevAscent.Simulation.Planet;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>Fission reactors (EN-11): a built-in core with a finite life, output limited by what the radiator can shed here.</summary>
    public sealed partial class PlanetSimulation
    {
        /// <summary>Each reactor and the full-power hours its core has given.</summary>
        readonly Dictionary<(int Tile, int Slot), double> reactors = new Dictionary<(int Tile, int Slot), double>();
        readonly Dictionary<int, double> rawFission = new Dictionary<int, double>();

        /// <summary>The milestone after which the reactor licence can be worked on (game rule).</summary>
        public static int ReactorMilestone => Unlocks.Of(ExperimentKind.ReactorLicence);

        public static double CoreLifeHours => Reactor.CoreLifeYears * Rtg.HoursPerYear;

        double ReactorOutputW((int Tile, int Slot) key) => reactors[key] >= CoreLifeHours - 1e-6 ? 0.0 : Reactor.ElectricW(WeatherAt(key.Tile).AirC);

        bool ReactorRunning((int Tile, int Slot) key) => !(Build.QueueCount > 0 && Build.IsQueued(key.Tile, key.Slot)) && WiredOrOff(key);

        void RawFissionByTile(Dictionary<int, double> map)
        {
            if (reactors.Count == 0) return;
            foreach (var key in reactors.Keys)
            {
                if (!ReactorRunning(key)) continue;
                map[key.Tile] = (map.TryGetValue(key.Tile, out double v) ? v : 0.0) + ReactorOutputW(key);
            }
        }

        /// <summary>Burn the cores by the share of full power each one gave (it follows its radiator down).</summary>
        void StepReactors(double hours)
        {
            if (reactors.Count == 0) return;
            foreach (var key in new List<(int Tile, int Slot)>(reactors.Keys))
                if (ReactorRunning(key))
                    reactors[key] = Math.Min(CoreLifeHours, reactors[key] + hours * ReactorOutputW(key) / Reactor.RatedW);
        }

        public bool PlaceFissionReactor(int tileId, int slot)
        {
            if (!CanPlace(BuildingType.FissionReactor, tileId, slot))
                return false;
            StartSite(tileId, slot, BuildBill(BuildingType.FissionReactor), BuildTimes.Hours(BuildingType.FissionReactor));
            reactors[(tileId, slot)] = 0.0;
            Occupy(tileId, FootprintFor(BuildingType.FissionReactor, tileId, slot));
            GenerationW = ComputeGeneration() + RtgW;
            Settle((tileId, slot));
            return true;
        }

        public int FissionReactorCount(int tileId) { int n = 0; foreach (var k in reactors.Keys) if (k.Tile == tileId) n++; return n; }

        public IReadOnlyList<int> FissionReactorTiles() { var l = new List<int>(); foreach (var k in reactors.Keys) if (!l.Contains(k.Tile)) l.Add(k.Tile); l.Sort(); return l; }

        /// <summary>Full-power years left in this reactor's core (0 where there is none).</summary>
        public double ReactorCoreYearsLeft(int tileId, int slot) => reactors.TryGetValue((tileId, A(tileId, slot)), out double used) ? (CoreLifeHours - used) / Rtg.HoursPerYear : 0.0;

        /// <summary>What one fresh reactor would make on this tile now, W, before wiring.</summary>
        public double FissionReactorPowerAtW(int tileId) => Reactor.ElectricW(WeatherAt(tileId).AirC + HeatMarginC);   // a preview: planned for the warm end until the surface temperature is measured

        /// <summary>Why this reactor makes what it makes now, in a line.</summary>
        public string FissionReactorStatus(int tileId, int slot)
        {
            var key = (tileId, A(tileId, slot));
            if (!reactors.TryGetValue(key, out double used)) return "no reactor here";
            if (used >= CoreLifeHours - 1e-6) return $"shut down: the core's {Reactor.CoreLifeYears:0} full-power years are used up";
            double air = WeatherAt(tileId).AirC, p = Reactor.ElectricW(air), left = (CoreLifeHours - used) / Rtg.HoursPerYear;
            string why = p >= Reactor.RatedW - 0.5
                ? $"full output: the radiator sheds its heat into {air:0} °C surroundings"
                : $"derated: surroundings at {air:0} °C are warm, so the radiator sheds only {Reactor.RejectableW(air) / 1000.0:0} of {Reactor.WasteHeatW / 1000.0:0} kW of waste heat";
            return $"{p / 1000.0:0.0} kW of {Reactor.RatedW / 1000.0:0}: {why} · core {left:0.0} full-power years left";
        }

        public double FissionPowerW() { EnsureFlow(); return Delivered(rawFission); }
    }
}
