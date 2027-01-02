using System.Collections.Generic;
using System.Linq;
using KardashevAscent.Simulation.Robots;
using KardashevAscent.Simulation;
using KardashevAscent.Simulation.Game;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// The relay step (UI-38): the robot network reaches <see cref="ColonyNetwork.RangeTiles"/> tiles from the lander or a wired relay, and a robot past it takes no new order
    /// until it comes back. When powered tiles with buildings lie outside, one relay goes on the powered tile that brings the most of those buildings into the network.
    /// </summary>
    public static class RelayAdvice
    {
        /// <summary>Buildings outside the network before the card asks for a relay ([rule] TBD).</summary>
        public const int MinBuildings = 5;

        public static NextStepAdvisor.Advice Step(IPlanetSimulation sim)
        {
            if (sim.Network == null || !sim.WiredGrid || sim.BaseTileId < 0) return null;
            if (!Find(sim, out int tile, out int slot, out int covers)) return null;
            return new NextStepAdvisor.Advice
            {
                Text = $"{covers} buildings stand outside the robot network, and robots there take no new orders. Build a relay on tile {tile}.",
                ButtonLabel = $"Build relay on tile {tile}",
                ButtonAction = () => sim.PlaceRelay(tile, slot)
            };
        }

        /// <summary>The powered tile and free slot where a relay covers the most buildings now outside the network; false when too few are, one is being built or the stock does not pay for one.</summary>
        public static bool Find(IPlanetSimulation sim, out int tile, out int slot, out int covers)
        {
            tile = slot = -1; covers = 0;
            var outside = new SortedDictionary<int, int>();
            foreach (BuildingRecord b in sim.CaptureState().Buildings)
            {
                if (b.Type == BuildingType.Relay && (b.UnderConstruction || !sim.Network.Relays.Contains(b.Tile))) return false;   // one is on its way, or stands unwired: the wire card is next
                if (sim.IsPowered(b.Tile) && !sim.Network.IsCovered(b.Tile)) outside[b.Tile] = (outside.TryGetValue(b.Tile, out int n) ? n : 0) + 1;
            }
            int total = 0;
            foreach (int n in outside.Values) total += n;
            if (total < MinBuildings || sim.KnowledgeBlocker(BuildingType.Relay) != null) return false;
            if (!sim.BillToBuild(BuildingType.Relay).Minus(sim.Materials).IsEmpty) return false;
            var candidates = new SortedSet<int>(outside.Keys);
            foreach (int t in sim.LineTiles())
                if (sim.IsPowered(t)) candidates.Add(t);
            foreach (int t in candidates)
            {
                int got = 0;
                foreach (int near in sim.Network.TilesWithin(t, ColonyNetwork.RangeTiles))
                    if (outside.TryGetValue(near, out int n)) got += n;
                if (got <= covers) continue;
                int free = -1;
                for (int s = 0; s < sim.SlotCount(t) && free < 0; s++)
                    if (sim.GetBuilding(t, s) == BuildingType.None && sim.CanPlace(BuildingType.Relay, t, s)) free = s;
                if (free < 0) continue;
                tile = t; slot = free; covers = got;
            }
            return tile >= 0;
        }
    }
}
