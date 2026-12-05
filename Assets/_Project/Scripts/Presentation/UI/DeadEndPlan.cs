using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Resources;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// The last resort when no copper can be had: which unfinished site to cancel (what was paid comes back whole) or, failing that, which unwired panel to take
    /// down (half comes back) so the next missing refinery can be paid. Only the base tile, where the metal lands in the stock that builds. Pure: no Unity.
    /// </summary>
    public static class DeadEndPlan
    {
        public sealed class Plan
        {
            public int Tile, Slot;
            public BuildingType Type;
            /// <summary>True: a site is cancelled. False: a finished building is salvaged.</summary>
            public bool Cancel;
            /// <summary>Copper (or its aluminium) this step brings back, kg of copper.</summary>
            public double CopperKg;
            /// <summary>True when this step alone covers what the refinery lacks.</summary>
            public bool Enough;
            public BuildingType For;
        }

        static double CopperEquivalent(MaterialBill bill) => bill[Material.Copper] + bill[Material.Aluminium] / StandIns.AluminiumPerCopperKg;

        /// <summary>Where a building of this type stands, finished or as a site (a finished one first).</summary>
        public static bool Find(IPlanetSimulation sim, BuildingType type, out int tile, out int slot, out bool site)
        {
            tile = slot = -1; site = false;
            foreach (BuildingRecord r in sim.CaptureState().Buildings)
                if (r.Type == type && (tile < 0 || (site && !r.UnderConstruction)))
                {
                    tile = r.Tile; slot = r.Slot; site = r.UnderConstruction;
                }
            return tile >= 0;
        }

        /// <summary>
        /// The copper (or its aluminium) this refinery still needs: nothing when one stands (working, unwired or damaged), what is unpaid for a site, else a whole bill.
        /// </summary>
        public static double CopperStillNeededKg(IPlanetSimulation sim, BuildingType type)
        {
            if (sim.RefineryCount(PlanetSimulation.KindOf(type)) > 0) return 0.0;
            if (!Find(sim, type, out int tile, out int slot, out bool site)) return CopperEquivalent(sim.BuildBill(type));
            return site ? CopperEquivalent(sim.ConstructionRemainingAt(tile, slot)) : 0.0;
        }

        /// <summary>The next missing refinery and the copper (or its aluminium) the stock lacks for it; false when nothing is missing.</summary>
        public static bool Need(IPlanetSimulation sim, out BuildingType type, out double copperKg)
        {
            type = CopperStillNeededKg(sim, BuildingType.AluminaPlant) > 0.0 ? BuildingType.AluminaPlant : BuildingType.Electrolyser;
            double need = CopperStillNeededKg(sim, type);
            double stock = sim.Materials[Material.Copper] + sim.Materials[Material.Aluminium] / StandIns.AluminiumPerCopperKg;
            copperKg = need - stock;
            return need > 0.0 && copperKg > 1e-9;
        }

        /// <summary>The step, or null when nothing safe brings metal back.</summary>
        public static Plan For(IPlanetSimulation sim)
        {
            if (sim == null || sim.BaseTileId < 0 || !Need(sim, out BuildingType target, out double need)) return null;
            int home = sim.BaseTileId;
            Plan cancelCovers = null, cancelBiggest = null, salvage = null;
            double cancelTotal = 0.0, salvageTotal = 0.0;
            for (int slot = 0; slot < sim.SlotCount(home); slot++)
            {
                BuildingType type = sim.GetBuilding(home, slot);
                if (type == BuildingType.None || type == BuildingType.AluminaPlant || type == BuildingType.Electrolyser || sim.IsSalvageOrdered(home, slot)) continue;
                MaterialBill made = StandIns.Apply(sim.BuildBill(type), sim.StandInsAt(home, slot));
                if (sim.IsUnderConstruction(home, slot))
                {
                    double paid = CopperEquivalent(made) - CopperEquivalent(sim.ConstructionRemainingAt(home, slot));
                    if (paid <= 1e-9) continue;
                    var p = new Plan { Tile = home, Slot = slot, Type = type, Cancel = true, CopperKg = paid, Enough = paid >= need - 1e-9, For = target };
                    cancelTotal += paid;
                    if (cancelBiggest == null || paid > cancelBiggest.CopperKg) cancelBiggest = p;
                    if (p.Enough && (cancelCovers == null || paid < cancelCovers.CopperKg)) cancelCovers = p;
                }
                else if (type == BuildingType.SolarPanel && !sim.IsBuildingWired(home, slot))   // makes no power: nothing goes dark and no robot is stranded
                {
                    double back = CopperEquivalent(made) * BuildCosts.SalvageShare;
                    if (back <= 1e-9) continue;
                    salvageTotal += back;
                    if (salvage == null || (back >= need - 1e-9 && back < salvage.CopperKg) || (salvage.CopperKg < need - 1e-9 && back > salvage.CopperKg))
                        salvage = new Plan { Tile = home, Slot = slot, Type = type, CopperKg = back, Enough = back >= need - 1e-9, For = target };
                }
            }
            if (cancelCovers != null) return cancelCovers;
            if (cancelTotal >= need - 1e-9) return cancelBiggest;
            if (salvage != null && salvage.Enough) return salvage;
            if (cancelTotal + salvageTotal >= need - 1e-9) return cancelBiggest ?? salvage;
            return null;
        }

    }
}
