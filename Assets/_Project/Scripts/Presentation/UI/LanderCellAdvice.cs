using System.Collections.Generic;
using KardashevAscent.Simulation;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Resources;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// The lander cell step (UI-40): away from the lander a cell makes no sodium without a sealed store (KI-51), so the batteries hang on the cells of the lander's tile, and panels that could stand on
    /// any powered tile take the places there. Found 2027-01-02 (Mars): bases with two to five cells at the lander reached milestone 3 late or never, those with six early.
    /// After milestone 2, while the sodium backlog is long, the fewest panels come down for a cell beside a Workshop that stands.
    /// </summary>
    public static class LanderCellAdvice
    {
        /// <summary>The first milestone at which this step asks ([rule] TBD).</summary>
        public const int FromMilestone = 2;
        /// <summary>Cells on the lander's tile it works toward ([rule] TBD).</summary>
        public const int Cells = 6;

        /// <summary>The next step toward another cell on the lander's tile, or null: enough stand, one is on its way, or there is no place for one. The caller has checked the backlog.</summary>
        public static NextStepAdvisor.Advice Step(IPlanetSimulation sim, int home, string head)
        {
            if (sim.MilestonesReached < FromMilestone || home < 0 || !sim.LogisticsEnabled) return null;
            int cells = 0;
            foreach (RefineryLine l in sim.RefineryLines())
            {
                if (l.Kind != RefineryKind.Electrolyser || l.Tile != home) continue;
                if (!l.Built) return null;
                cells++;
            }
            if (cells >= Cells) return null;
            for (int s = 0; s < sim.SlotCount(home); s++)
            {
                if (sim.GetBuilding(home, s) != BuildingType.None || !sim.CanPlace(BuildingType.Electrolyser, home, s) || sim.RefineryBlocker(BuildingType.Electrolyser, home, s) != null) continue;
                int slot = s;
                return new NextStepAdvisor.Advice
                {
                    Text = head + " Build an electrolysis cell on the lander's tile.",
                    ButtonLabel = "Build electrolysis cell", ButtonAction = () => sim.PlaceRefinery(BuildingType.Electrolyser, home, slot)
                };
            }
            List<int> panels = PanelsInTheWay(sim, home);
            if (panels == null || panels.Exists(p => sim.IsSalvageOrdered(home, p))) return null;
            string n = panels.Count == 1 ? "1 panel" : $"{panels.Count} panels";
            return new NextStepAdvisor.Advice
            {
                Text = head + $" Cells on other tiles make no sodium without a sealed store, and panels can stand anywhere: take down {n} on the lander's tile for an electrolysis cell.",
                ButtonLabel = "Take down " + n,
                ButtonAction = () => { foreach (int p in panels) sim.OrderSalvage(home, p); }
            };
        }

        /// <summary>The panels on the cell place beside a standing Workshop that costs the fewest (one being cleared already comes first), or null when no place is only panels and free ground.</summary>
        public static List<int> PanelsInTheWay(IPlanetSimulation sim, int home)
        {
            List<int> best = null;
            for (int c = 0; c < sim.SlotCount(home); c++)
            {
                if (sim.RefineryBlocker(BuildingType.Electrolyser, home, c) != null) continue;   // it must touch a Workshop
                var inWay = new List<int>();
                bool ok = true, clearing = false;
                foreach (int s in sim.FootprintFor(BuildingType.Electrolyser, home, c))
                {
                    BuildingType b = sim.GetBuilding(home, s);
                    if (b == BuildingType.None) continue;
                    if (b != BuildingType.SolarPanel || sim.IsUnderConstruction(home, s)) { ok = false; break; }
                    inWay.Add(s);
                    clearing |= sim.IsSalvageOrdered(home, s);
                }
                if (!ok || inWay.Count == 0) continue;
                if (clearing) return inWay;
                if (best == null || inWay.Count < best.Count) best = inWay;
            }
            return best;
        }
    }
}
