using System;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>
    /// What one building slot's solar installation grows into as the colony reaches milestones (game rule).
    /// A slot starts as a 1 ha panel field; later milestones unlock farms, parks and arrays, each covering far more
    /// ground per slot (capped at the slot's share of its tile). Built panels keep their size; rebuilding makes them
    /// the current tier. The physics per m² is unchanged: bigger tiers only mean more m².
    /// </summary>
    public static class PanelTiers
    {
        public readonly struct Tier
        {
            /// <summary>Milestone that unlocks this tier.</summary>
            public readonly int Milestone;
            public readonly string Name;
            /// <summary>Area relative to the base panel field (1 ha by default), before the coverage limit.</summary>
            public readonly double Scale;
            /// <summary>Cell efficiency relative to the base cells (<see cref="PlanetSimulation.PanelEfficiency"/>, 20 %).</summary>
            public readonly double EfficiencyFactor;

            public Tier(int milestone, string name, double scale, double efficiencyFactor = 1.0)
            {
                Milestone = milestone;
                Name = name;
                Scale = scale;
                EfficiencyFactor = efficiencyFactor;
            }
        }

        /// <summary>
        /// Most of its ground a solar installation covers (ground coverage ratio) [rule, director 2026-12-09]: rows are spaced so they don't
        /// shade each other, and 0.5 is the upper end of what fixed-tilt farms use [assumption]. With every slot built, panels cover at most
        /// half the tile, so a tile's panel power is at most η × its insolation × its area × 0.5 (docs/design/late-milestones.md, "the
        /// ground ceiling"). Rectennas follow the same rule.
        /// </summary>
        public const double CoverageLimit = 0.5;

        /// <summary>
        /// Solar region cells: perovskite/silicon tandem, 30 % for a module [assumption], under the 33.9 % certified cell record
        /// [src: LONGi 2023, NREL Best Research-Cell Efficiency Chart]: 1.5 × the base 20 %.
        /// </summary>
        public const double TandemEfficiencyFactor = 0.30 / 0.20;

        /// <summary>Panel field 1 ha → solar farm 1 km² (milestone 3) → park 100 km² (5) → array 1,000 km² (7) → region: tandem cells
        /// covering half the ground under it (8; its nominal 1,000,000 km² a slot is always above that, so the coverage limit sets it).</summary>
        public static readonly Tier[] All =
        {
            new Tier(0, "Panel field", 1.0),
            new Tier(Unlocks.OfPanelTier(1), "Solar farm", 100.0),   // milestones from the unlock table
            new Tier(Unlocks.OfPanelTier(2), "Solar park", 10_000.0),
            new Tier(Unlocks.OfPanelTier(3), "Solar array", 100_000.0),
            new Tier(Unlocks.OfPanelTier(4), "Solar region", 100_000_000.0, TandemEfficiencyFactor),
        };

        /// <summary>Index of the biggest tier unlocked with this many milestones.</summary>
        public static int For(int milestones)
        {
            int tier = 0;
            for (int i = 1; i < All.Length; i++)
                if (milestones >= All[i].Milestone)
                    tier = i;
            return tier;
        }

        /// <summary>The tier a built panel belongs to, from its area relative to the base panel field.</summary>
        public static int OfScale(double scale)
        {
            int tier = 0;
            for (int i = 1; i < All.Length; i++)
                if (scale >= All[i].Scale * 0.5)
                    tier = i;
            return tier;
        }

        /// <summary>"1 ha", "1 km²", "100 km²" …</summary>
        public static string FormatArea(double m2) =>
            m2 >= 1e6 ? $"{m2 / 1e6:#,0.##} km²" : $"{m2 / 1e4:#,0.##} ha";

        /// <summary>The tier that this milestone unlocks, or −1.</summary>
        public static int UnlockedAt(int milestone) => Array.FindIndex(All, t => t.Milestone == milestone && t.Milestone > 0);
    }
}
