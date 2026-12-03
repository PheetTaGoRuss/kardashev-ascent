using KardashevAscent.Simulation.Resources;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>Scrap (RS-09, 2026-12-03): the iron, copper and aluminium that taking something apart does not give back whole stay as scrap of the same mass, for a Recycler.</summary>
    public sealed partial class PlanetSimulation
    {
        static readonly (Material Metal, Material Scrap)[] Scraps =
        {
            (Material.Iron, Material.IronScrap), (Material.Copper, Material.CopperScrap), (Material.Aluminium, Material.AluminiumScrap),
        };

        /// <summary>A building of this bill was taken down: the salvaged share came back whole (<see cref="Construction.Salvage"/>); the rest of its metals is left as scrap on the spot.</summary>
        void LeaveScrap(MaterialBill bill, MaterialStock stock)
        {
            using (stock.Because(MassReason.Salvage))
                foreach (var (metal, scrap) in Scraps)
                {
                    double kg = bill[metal] * (1.0 - BuildCosts.SalvageShare);
                    if (kg > 0.0) stock.Add(scrap, kg);
                }
        }

        /// <summary>A robot's wreck pile: of its structural iron and copper only the salvaged share stays whole; the rest is scrap in the same pile.</summary>
        void ScrapWreckPile(MaterialStock pile)
        {
            using (pile.Because(MassReason.Wreck))
                foreach (var (metal, scrap) in Scraps)
                {
                    if (metal == Material.Aluminium) continue;   // v1: iron and copper from wrecks
                    double kg = pile[metal] * (1.0 - BuildCosts.SalvageShare);
                    if (kg <= 0.0) continue;
                    pile.Take(metal, kg);
                    pile.Add(scrap, kg);
                }
        }
    }
}
