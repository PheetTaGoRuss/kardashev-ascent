namespace KardashevAscent.Simulation.Game
{
    /// <summary>Read-only warnings for the UI (no behaviour; docs/simulation-interface.md).</summary>
    public sealed partial class PlanetSimulation
    {
        /// <summary>Null when a robot can bring at least <see cref="MinHaulLoadKg"/> from the base to this tile, or there is nothing to say (no tile, or the base itself).</summary>
        public string SupplyProblem(int tile)
        {
            if (BaseTileId < 0 || tile < 0 || tile == BaseTileId) return null;
            double kg = FeasiblePayloadKg(BaseTileId, tile, BasePayloadKg);
            if (kg >= MinHaulLoadKg) return null;
            return $"No load can reach this tile: build a charger or outpost closer (best load {kg:0} kg)";
        }
    }
}
