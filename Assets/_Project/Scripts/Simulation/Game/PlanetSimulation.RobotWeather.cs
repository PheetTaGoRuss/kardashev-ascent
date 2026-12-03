using System;
using System.Collections.Generic;
using System.Linq;
using KardashevAscent.Simulation.Logistics;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>
    /// Robots and the weather on the planet side (KI-43, decided 2026-11-23): where shelter is, what happens when a robot is destroyed, and the
    /// warning before it comes to that. The rules are in <see cref="RobotThermal"/> and <see cref="RobotUpkeep"/>.
    /// </summary>
    public sealed partial class PlanetSimulation : IRobotWeather
    {
        /// <summary>Rises by one each time the colony has news of a robot and the weather (a warning or a loss): the HUD shows a short toast for each.</summary>
        public int RobotWeatherNewsSerial { get; private set; }

        /// <summary>The latest of those, in a short line.</summary>
        public string RobotWeatherNews { get; private set; } = "";

        /// <summary>Robots lost to the weather so far (saved from version 79).</summary>
        public int RobotsDestroyed { get; private set; }

        /// <summary>Test hook: the inventories (so a test can load a robot with cargo).</summary>
        internal InventoryBook InventoriesForTests => inventories;

        /// <summary>The tiles where a robot is sheltered: the lander, battery yards, charging stations and Workshops (finished).</summary>
        HashSet<int> ShelterTiles()
        {
            var tiles = new HashSet<int> { BaseTileId };
            foreach (var b in batteries) if (!Build.IsQueued(b.Tile, b.Slot)) tiles.Add(b.Tile);
            foreach (var c in stations) if (!Build.IsQueued(c.Tile, c.Slot)) tiles.Add(c.Tile);
            foreach (var w in workshops) if (!Build.IsQueued(w.Tile, w.Slot)) tiles.Add(w.Tile);
            return tiles;
        }

        void HandleRobotWeather()
        {
            HandleStorms();
            // The warning: a robot outside its range whose battery will not last the night.
            foreach (Robot r in Workforce.Robots)
            {
                // Until the ground temperature is measured the warning goes by the cautious end of the estimate (decided 2026-11-23).
                double air = LiveAirTemperatureAt(r.Tile);
                double heater = r.HeaterW, hoursLeft = r.ThermalHoursLeft;
                double tempSpread = Planet.OrbitalBrief.TemperatureSpreadC * ExperimentRangeShare(Planet.ExperimentKind.SurfaceTemperature);
                bool estimated = tempSpread > 0.0;
                if (estimated && !r.Sheltered)
                {
                    double mid = (RobotThermal.OperatingMinC + RobotThermal.OperatingMaxC) / 2.0;
                    double cautious = air + (air < mid ? -tempSpread : tempSpread);
                    heater = RobotThermal.SteadyHeaterW(cautious, 1.0, r.Has(RobotModule.ThermalInsulation), 0.0);
                    hoursLeft = heater > 0.0 ? r.Battery.UsableWh / heater : double.PositiveInfinity;
                }
                if (heater > 0.0 && hoursLeft < RobotThermal.WarnWithinHours && !r.ThermalWarned)
                {
                    r.ThermalWarned = true;
                    RobotWeatherNews = estimated
                        ? $"Robot {r.Id} may be outside its range (ground temperature not measured, plus or minus {Planet.OrbitalBrief.TemperatureSpreadC:0} C): battery may last only {hoursLeft:0.0} h. It needs shelter, or measure the surface temperature."
                        : $"Robot {r.Id} is outside its range: battery lasts {hoursLeft:0.0} h. It needs shelter.";
                    RobotWeatherNewsSerial++;
                    Log($"Robot {r.Id}", "Cold or heat warning", hoursLeft, "h",
                        $"R{r.Id}", $"Robot {r.Id} is {(estimated ? "possibly " : "")}outside its operating range ({air:0} C{(estimated ? ", unmeasured" : "")}) and its battery lasts about {hoursLeft:0.0} h at the heater draw ({heater:0} W). It needs shelter.", r.Id);
                }
            }
            if (Upkeep.DestroyedRobotIds.Count == 0) return;
            foreach (int id in Upkeep.DestroyedRobotIds.ToList()) DestroyRobot(id);
            Settle(null);
        }

        /// <summary>What a lost robot was doing and how far out it was: its task, and the drive from where it stopped to the nearest charger against one charge's budget for that leg.</summary>
        string HowItWasOut(Robot r)
        {
            string task = r.Task.HasValue ? $" It was on a {r.Task.Value.Kind} task for tile {r.Task.Value.Tile}." : " It had no task.";
            if (Routes == null) return task;
            var stops = StagingStops();
            if (stops.Count == 0) return task + " There was no charger.";
            int stop = stops.OrderBy(t => Routes.HoursBetween(r.Tile, t)).ThenBy(t => t).First();
            if (stop == r.Tile) return task + " It stood at a charger.";
            double hours = Routes.HoursBetween(r.Tile, stop);
            if (double.IsInfinity(hours)) return task + " No charger could be driven to.";
            HaulLeg leg = HaulLegCost(r.Tile, stop, 0.0);
            return task + $" The nearest charger (tile {stop}) was {hours:0.0} h away: that leg needs {leg.TotalWh:0} Wh, one charge gives {LegBudgetFor(leg):0} Wh.";
        }

        internal void DestroyRobot(int robotId)
        {
            Robot r = Workforce.GetRobot(robotId);
            if (r == null) return;
            int tile = r.Tile;
            double air = AirTemperatureAt(tile, CurrentMeanAnomaly());
            string how = HowItWasOut(r);   // before the wreck is laid: the task and the way to a charger
            // A wreck lies where it stopped (OQ-9): its metals can be recovered, its electronics and cell are waste (or slag in the heat), the cargo lies in the pile.
            Wreck w = LayWreck(r, air, out int lost);
            double leftKg = WreckKg(w);
            string cause = w.Cause == DeathCause.Heat ? $"the air was {air:0} C, far above its range" : air > RobotThermal.StorageMaxC ? $"its battery ran out and its body heat-soaked past {RobotThermal.StorageMaxC:0} C in the {air:0} C air" : air < RobotThermal.StorageMinC ? $"its battery ran out and its body cold-soaked below {RobotThermal.StorageMinC:0} C in the {air:0} C air" : $"its battery ran out ({air:0} C)";
            string left = leftKg <= 0.0 ? "Nothing is left." : $"{leftKg:0} kg lie there as a wreck" + (WreckStockKg(w, Material.ElectronicWaste) > 0.0 ? $" ({WreckStockKg(w, Material.ElectronicWaste):0.0} kg electronic waste)" : "") + (WreckStockKg(w, Material.Slag) > 0.0 ? $" ({WreckStockKg(w, Material.Slag):0} kg slag)" : "") + ".";
            Log($"Robot {robotId}", "Robot destroyed", air, "C",
                $"R{robotId}", $"Robot {robotId} was destroyed on tile {tile}: {cause}. {left}"
                + (lost > 0 ? $" {lost} unsynced finding{(lost == 1 ? "" : "s")} lost with its electronics." : w.Findings.Count > 0 ? $" {w.Findings.Count} unsynced finding(s) can be read back if the wreck is recovered." : "")
                + (leftKg > 0.0 ? " Recover it with a haul." : "") + how, robotId);
            Workforce.RemoveRobot(robotId);
            RobotsDestroyed++;
            RobotWeatherNews = $"Robot {robotId} was destroyed: battery empty at {air:0} C.";
            RobotWeatherNewsSerial++;
        }
    }
}
