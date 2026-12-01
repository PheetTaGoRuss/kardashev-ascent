using KardashevAscent.Presentation.Planet;
using KardashevAscent.Simulation.Game;
using UnityEngine;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// The "lines too thin" prompt shared by the Power window and the HUD: how much power the lines could not carry over the last whole
    /// day, the worst tile, and a click that selects that tile. Reads <see cref="IWiredGrid.ThinLinesShare"/> and <see cref="IWiredGrid.ThinLinesMeanW"/>;
    /// the worst tile is only on <see cref="PlanetSimulation"/> (not in the interface), so it is read from there when the simulation is one.
    /// </summary>
    public static class ThinLinesNote
    {
        /// <summary>True when over the warning share of the generators' power could not get through the lines.</summary>
        public static bool Active(IPlanetSimulation sim) =>
            sim != null && sim.WiredGrid && sim.ThinLinesShare > PlanetSimulation.ThinLinesWarnShare;

        /// <summary>The worst tile, or -1 when unknown.</summary>
        public static int WorstTile(IPlanetSimulation sim) => (sim as PlanetSimulation)?.ThinLinesTile ?? -1;

        /// <summary>"3.2 MW carried on lines too thin: upgrade to HV (worst at tile 41)", or null when there is nothing to say.</summary>
        public static string Text(IPlanetSimulation sim)
        {
            if (!Active(sim)) return null;
            int tile = WorstTile(sim);
            return $"{sim.ThinLinesMeanW / 1e6:0.#} MW lost on lines too thin: upgrade to HV" + (tile >= 0 ? $" (worst at tile {tile})" : "");
        }

        /// <summary>A shorter line for the HUD.</summary>
        public static string ShortText(IPlanetSimulation sim) =>
            Active(sim) ? $"⚠ {sim.ThinLinesMeanW / 1e6:0.#} MW stuck: lines too thin" : null;

        /// <summary>Select the worst tile on the planet, if there is one.</summary>
        public static void SelectWorst(IPlanetSimulation sim)
        {
            int tile = WorstTile(sim);
            if (tile < 0) return;
            var picker = Object.FindFirstObjectByType<TilePicker>();
            if (picker != null) picker.Select(tile);
        }
    }
}
