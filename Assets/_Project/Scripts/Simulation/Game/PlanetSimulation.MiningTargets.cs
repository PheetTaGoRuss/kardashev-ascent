using System;
using System.Collections.Generic;
using KardashevAscent.Simulation.Resources;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>
    /// A mining order may stop at a stock target (2026-12-04: robots mined rock and iron forever, 143 t of rock piled up after milestone 1). When the colony's stock of the material reaches the
    /// target the order pauses and its robots are free; it resumes when the stock falls 10 % below the target ([rule]). No target (the default): it mines on.
    /// </summary>
    public sealed partial class PlanetSimulation
    {
        /// <summary>A paused mine resumes when the stock is down to this share of its target ([rule]).</summary>
        public const double MiningResumeShare = 0.9;

        readonly Dictionary<(int Tile, Material Material), (double TargetKg, bool Paused)> miningTargets = new Dictionary<(int, Material), (double, bool)>();

        /// <summary>Sets or clears (0) the stock at which this mining order pauses, kg. False when there is no such order or the value is not a number of kilograms.</summary>
        public bool SetMiningTarget(int tileId, Material material, double targetKg)
        {
            if (!orders.HasMining(tileId, material) || !(targetKg >= 0.0) || double.IsInfinity(targetKg)) return false;
            if (targetKg > 0.0) miningTargets[(tileId, material)] = (targetKg, false);
            else miningTargets.Remove((tileId, material));
            Settle(null);
            return true;
        }

        /// <summary>The order's stock target, kg; 0 when it has none.</summary>
        public double MiningTargetKg(int tileId, Material material) => miningTargets.TryGetValue((tileId, material), out var t) ? t.TargetKg : 0.0;

        /// <summary>True while the order waits for the stock to fall below its target.</summary>
        public bool IsMiningPausedAtTarget(int tileId, Material material) => miningTargets.TryGetValue((tileId, material), out var t) && t.Paused;

        /// <summary>Looks at the stock and pauses or resumes the order; true while paused.</summary>
        bool UpdateMiningTarget(int tileId, Material material)
        {
            if (miningTargets.Count == 0 || !miningTargets.TryGetValue((tileId, material), out var t)) return false;
            double held = TotalKg(material);
            bool paused = t.Paused ? held > MiningResumeShare * t.TargetKg : held >= t.TargetKg - 1e-9;
            if (paused != t.Paused)
            {
                miningTargets[(tileId, material)] = (t.TargetKg, paused);
                Log($"Tile {tileId}", paused ? "Mine paused at target" : "Mine resumed", held, "kg", $"T{tileId}",
                    paused ? $"The colony holds {held:0} kg of {Resources.Materials.Name(material).ToLowerInvariant()}, its target of {t.TargetKg:0} kg: the mine on tile {tileId} waits."
                           : $"The stock of {Resources.Materials.Name(material).ToLowerInvariant()} is down to {held:0} kg: the mine on tile {tileId} works again.");
            }
            return paused;
        }
    }
}
