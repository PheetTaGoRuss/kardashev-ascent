using System.Collections.Generic;
using System.Runtime.CompilerServices;
using KardashevAscent.Simulation.Game;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// The advice's destructive buttons (cancel a site, salvage a building). Each is offered at most once per site per game, and it only ever removes: a cancel refunds
    /// what was paid and drops what the site owed, a salvage returns metal from a finished building, so the material owed never ends higher than before. Nothing here
    /// places a building in place of the one removed.
    /// </summary>
    public static class DestructiveGuard
    {
        static readonly ConditionalWeakTable<IPlanetSimulation, HashSet<(int, int)>> used = new ConditionalWeakTable<IPlanetSimulation, HashSet<(int, int)>>();

        /// <summary>True while the advice may still offer a destructive button for this site.</summary>
        public static bool CanOffer(IPlanetSimulation sim, int tile, int slot) => sim != null && !used.GetOrCreateValue(sim).Contains((tile, slot));

        /// <summary>Cancel a site (what was paid comes back). Marks the site as used whether or not the sim accepts it.</summary>
        public static void CancelSite(IPlanetSimulation sim, int tile, int slot, bool salvageOrder)
        {
            if (!CanOffer(sim, tile, slot)) return;
            used.GetOrCreateValue(sim).Add((tile, slot));
            if (!sim.IsUnderConstruction(tile, slot)) return;
            if (salvageOrder) sim.OrderSalvage(tile, slot);
            else sim.RemoveBuilding(tile, slot);
        }

        /// <summary>Salvage a finished building for part of its metal. Marks the site as used.</summary>
        public static void Salvage(IPlanetSimulation sim, int tile, int slot)
        {
            if (!CanOffer(sim, tile, slot)) return;
            used.GetOrCreateValue(sim).Add((tile, slot));
            sim.OrderSalvage(tile, slot);
        }
    }
}
