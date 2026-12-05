using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Resources;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// The copper (or aluminium in its place) the advice keeps back until an alumina plant and an electrolyser both stand: without them no more aluminium can be
    /// made, so spending the last of the stock on panels can leave a colony with no way to get wiring metal. The amounts come from the simulation's building bills.
    /// </summary>
    public static class RefineryReserve
    {
        static readonly BuildingType[] Needed = { BuildingType.AluminaPlant, BuildingType.Electrolyser };

        static double CopperEquivalent(MaterialBill bill) => bill == null ? 0.0 : bill[Material.Copper] + bill[Material.Aluminium] / StandIns.AluminiumPerCopperKg;

        public static double CopperKg(IPlanetSimulation sim)
        {
            double kg = 0.0;
            foreach (BuildingType type in Needed)
                if (sim.RefineryCount(PlanetSimulation.KindOf(type)) == 0)
                    kg += CopperEquivalent(sim.BillToBuild(type));
            return kg;
        }

        /// <summary>The part of the reserve that copper in stock does not cover, as aluminium, kg.</summary>
        public static double AluminiumKg(IPlanetSimulation sim)
        {
            double kg = CopperKg(sim) - sim.Materials[Material.Copper];
            return kg > 0.0 ? kg * StandIns.AluminiumPerCopperKg : 0.0;
        }

        /// <summary>The copper (or its aluminium) still to find before one more of this building can be ordered without eating into the reserve, kg of copper.</summary>
        public static double ShortCopperKg(IPlanetSimulation sim, BuildingType type)
        {
            if (type == BuildingType.AluminaPlant || type == BuildingType.Electrolyser) return 0.0;
            double reserve = CopperKg(sim), cost = CopperEquivalent(sim.BillToBuild(type));
            if (reserve <= 0.0 || cost <= 0.0) return 0.0;
            double stock = sim.Materials[Material.Copper] + sim.Materials[Material.Aluminium] / StandIns.AluminiumPerCopperKg;
            double kg = reserve + cost - stock;
            return kg > 1e-9 ? kg : 0.0;
        }

        public static string Note(IPlanetSimulation sim)
        {
            string what = sim.RefineryCount(PlanetSimulation.KindOf(BuildingType.AluminaPlant)) == 0 ? "alumina plant" : "electrolysis cell";
            return $"Keeping {NextStepAdvisor.MassText(CopperKg(sim) * StandIns.AluminiumPerCopperKg)} aluminium (or the copper) for the {what}.";
        }
    }
}
