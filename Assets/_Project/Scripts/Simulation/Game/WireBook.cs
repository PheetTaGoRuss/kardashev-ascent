using System;
using System.Collections.Generic;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>
    /// The wires: which slots hold a power line or a high-voltage line, which tile each one links to, and which
    /// buildings the player has wired to the grid. Pure bookkeeping; the simulation decides what a wire does (the
    /// grid, the flow, the cost). Extracted from the orchestrator (architecture step M1).
    /// </summary>
    public sealed class WireBook
    {
        /// <summary>Slots with a power line (a wire building, finished or a site).</summary>
        public readonly HashSet<(int Tile, int Slot)> PowerLines = new HashSet<(int, int)>();

        /// <summary>Slots with a high-voltage line.</summary>
        public readonly HashSet<(int Tile, int Slot)> HighVoltageLines = new HashSet<(int, int)>();

        /// <summary>Slots with an AC line (decided 2026-11-23) and the class of each (33 000 or 500 000 V).</summary>
        public readonly HashSet<(int Tile, int Slot)> AcLines = new HashSet<(int, int)>();
        public readonly Dictionary<(int Tile, int Slot), int> AcClass = new Dictionary<(int, int), int>();

        /// <summary>A line building: the tile it links its own tile to.</summary>
        public readonly Dictionary<(int Tile, int Slot), int> LinkTargets = new Dictionary<(int, int), int>();

        /// <summary>Buildings the player has wired to their tile's grid.</summary>
        /// <summary>Stable electrical connection id of each line (version 43). Never reused; ids of lines taken down are retired.</summary>
        public readonly Dictionary<(int Tile, int Slot), int> ElectricalIds = new Dictionary<(int, int), int>();
        /// <summary>Condition (0 to 1) and open/closed of lines that are not in perfect order (version 43). A line with no entry is whole and closed.</summary>
        public readonly Dictionary<(int Tile, int Slot), (double Condition, bool Open)> CableState = new Dictionary<(int, int), (double, bool)>();
        /// <summary>The next electrical connection id to hand out (version 43).</summary>
        public int NextElectricalId = 1;

        public readonly HashSet<(int Tile, int Slot)> WiredBuildings = new HashSet<(int, int)>();

        /// <summary>The two tiles are linked by a wire of this tier (finished or a site).</summary>
        public bool Linked(int a, int b, bool highVoltage) => Circuits(a, b, highVoltage) > 0;

        /// <summary>How many lines of this tier run between the two tiles (finished or sites): parallel circuits (director 2026-12-09, up to <see cref="PlanetSimulation.MaxCircuitsPerEdge"/>).</summary>
        public int Circuits(int a, int b, bool highVoltage)
        {
            int n = 0;
            foreach (var key in highVoltage ? HighVoltageLines : PowerLines)
                if (LinkTargets.TryGetValue(key, out int to) && ((key.Tile == a && to == b) || (key.Tile == b && to == a))) n++;
            return n;
        }

        /// <summary>The two tiles are linked by an AC line of this class (finished or a site).</summary>
        public bool LinkedAc(int a, int b, int acClass) => CircuitsAc(a, b, acClass) > 0;

        /// <summary>How many AC lines of this class run between the two tiles (finished or sites).</summary>
        public int CircuitsAc(int a, int b, int acClass)
        {
            int n = 0;
            foreach (var key in AcLines)
                if (AcClass.TryGetValue(key, out int c) && c == acClass && LinkTargets.TryGetValue(key, out int to) && ((key.Tile == a && to == b) || (key.Tile == b && to == a))) n++;
            return n;
        }

        /// <summary>A line of this tier touches the tile (it stands on it or links to it) and passes <paramref name="counts"/>.</summary>
        public bool TouchesTile(int tile, bool highVoltage, Func<(int Tile, int Slot), bool> counts)
        {
            foreach (var key in highVoltage ? HighVoltageLines : PowerLines)
                if ((key.Tile == tile || (LinkTargets.TryGetValue(key, out int to) && to == tile)) && counts(key)) return true;
            return false;
        }

        /// <summary>Forget the line on this slot (it was taken down).</summary>
        public void RemoveLine((int Tile, int Slot) key)
        {
            ElectricalIds.Remove(key);
            CableState.Remove(key);
            PowerLines.Remove(key);
            HighVoltageLines.Remove(key);
            AcLines.Remove(key);
            AcClass.Remove(key);
            LinkTargets.Remove(key);
        }
    }
}
