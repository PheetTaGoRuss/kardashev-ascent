using System.Collections.Generic;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using Material = KardashevAscent.Simulation.Resources.Material;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// No powered slot takes another panel: the step is a power line to a tile with room. The tile giving the most per panel wins, tiles next to the powered
    /// network first, ties to the cheaper line. A line already being built is waited for, and a line short of copper goes through the copper chain.
    /// </summary>
    public static class PanelRoom
    {
        const int Rings = 3;   // how far past the network the search looks ([rule])

        public static NextStepAdvisor.Advice Step(IPlanetSimulation sim, System.Action<int> select)
        {
            if (!sim.WiredGrid || sim.BaseTileId < 0) return null;
            foreach (var w in sim.WireLinks())
            {
                if (w.Built || sim.IsPowered(w.From) == sim.IsPowered(w.To)) continue;
                int far = sim.IsPowered(w.From) ? w.To : w.From;
                if (Room(sim, far) == 0) continue;
                return Waiting(sim, far, select);
            }
            int best = -1, bestRoom = 0;
            var seen = new HashSet<int>();
            var ring = new List<int> { sim.BaseTileId };
            foreach (int t in sim.LineTiles())
                if (sim.IsPowered(t)) ring.Add(t);
            seen.UnionWith(ring);
            for (int hop = 1; hop <= Rings && best < 0; hop++)
            {
                var next = new List<int>();
                foreach (int t in ring)
                    foreach (int n in sim.Sphere.Neighbors[t])
                        if (!sim.IsPowered(n) && seen.Add(n)) next.Add(n);
                next.Sort();
                double bestW = 0.0;
                foreach (int n in next)
                {
                    int room = Room(sim, n);
                    if (room == 0) continue;
                    double each = System.Math.Round(NextStepAdvisor.PanelDayAverageW(sim, n) / 1000.0);
                    if (each <= bestW) continue;
                    if (ReachAdviceCache.PlanWire(sim, n).From < 0) continue;
                    best = n; bestW = each; bestRoom = room;
                }
                ring = next;
            }
            if (best < 0) return null;
            int goal = best;
            string text = $" The powered tiles are full. Run a power line to tile {goal} (room for {bestRoom} panels).";
            MaterialBill bill = sim.BillToBuild(BuildingType.PowerLine);
            double copper = System.Math.Max(bill?.Minus(sim.Materials)[Material.Copper] ?? 0.0, RefineryReserve.ShortCopperKg(sim, BuildingType.PowerLine));
            if (copper > 1e-9 && SitesShortAdvice.CopperStep(sim, sim.BaseTileId, copper, select, null, null) is NextStepAdvisor.Advice metal)
                return new NextStepAdvisor.Advice { Text = text + " The line waits for copper." + metal.Text, ButtonLabel = metal.ButtonLabel, ButtonAction = metal.ButtonAction, SecondaryLabel = metal.SecondaryLabel, SecondaryAction = metal.SecondaryAction };
            WireNext(sim, goal, out string label, out System.Action action);
            return new NextStepAdvisor.Advice { Text = text, ButtonLabel = label, ButtonAction = action };
        }

        static void WireNext(IPlanetSimulation sim, int goal, out string label, out System.Action action)
        {
            ReachAdviceCache.WirePlan plan = ReachAdviceCache.PlanWire(sim, goal);
            label = plan.Label; action = plan.Action;
        }

        static NextStepAdvisor.Advice Waiting(IPlanetSimulation sim, int tile, System.Action<int> select)
        {
            string text = $" The powered tiles are full. The power line to tile {tile} is being built.";
            double owed = 0.0;
            foreach (BuildingRecord r in sim.CaptureState().Buildings)
                if (r.Type == BuildingType.PowerLine && r.UnderConstruction && (r.Tile == tile || r.LinkTo == tile))
                    owed += sim.ConstructionRemainingAt(r.Tile, r.Slot)[Material.Copper];
            owed -= sim.Materials[Material.Copper];
            if (owed > 1e-9 && SitesShortAdvice.CopperStep(sim, sim.BaseTileId, owed, select, null, null) is NextStepAdvisor.Advice metal)
                return new NextStepAdvisor.Advice { Text = text + " It waits for copper." + metal.Text, ButtonLabel = metal.ButtonLabel, ButtonAction = metal.ButtonAction, SecondaryLabel = metal.SecondaryLabel, SecondaryAction = metal.SecondaryAction };
            return new NextStepAdvisor.Advice { Text = text };
        }

        static int Room(IPlanetSimulation sim, int tile)
        {
            TerrainType g = sim.GetTile(tile).Terrain;
            if (!Terrains.IsBuildableLand(g)) return 0;
            int n = 0;
            for (int s = 0; s < sim.SlotCount(tile); s++)
                if (sim.GetBuilding(tile, s) == BuildingType.None && sim.CanPlace(BuildingType.SolarPanel, tile, s)) n++;
            return n;
        }
    }
}
