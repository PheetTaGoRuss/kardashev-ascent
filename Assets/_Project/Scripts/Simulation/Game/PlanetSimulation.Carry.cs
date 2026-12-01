using System;
using System.Collections.Generic;
using System.Linq;
using KardashevAscent.Simulation.Logistics;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>
    /// Carry-and-build (stage M3 reach, D2, decided 2026-12-02): where no ordinary haul can reach an outpost tile (the round trip does not fit one charge), the robot that goes there one way
    /// to build carries the first panel's materials in its own cargo. Not a haul order: the robot leaves a staging stop with the load, the load is delivered to the tile's stock on arrival,
    /// and the existing one-way build path keeps the robot there to build the panel and charge from it. Stateless: a load belongs to the Build task its carrier holds.
    /// </summary>
    public sealed partial class PlanetSimulation
    {
        /// <summary>Loads set off with, and delivered, by carry-and-build (balance runs and tests; not saved).</summary>
        public int CarryLoadsStarted { get; private set; }
        public int CarryLoadsDelivered { get; private set; }

        /// <summary>What a robot would carry from where it stands to the outpost tile: the first queued panel site's missing materials, as far as its payload and the stock here allow. Empty when carry-and-build does not apply.</summary>
        List<(Material Material, double Kg)> CarryPlan(Robot r, int tile)
        {
            var plan = new List<(Material, double)>();
            if (!LogisticsEnabled || Routes == null || tile == r.Tile || r.Tile < 0 || !IsHaulCarrierFree(r)) return plan;
            if (!StagingStops().Contains(r.Tile)) return plan;                       // it sets off from a stop (a charger, shelter or the lander)
            if (IsPowered(tile) || !OutpostSites(tile, out _, out _)) return plan;   // an outpost that does not yet make power
            if (FeasiblePayloadKg(r.Tile, tile, BasePayloadKg) >= MinHaulLoadKg) return plan;   // an ordinary haul can go there: nothing changes
            int slot = -1;
            for (int s = 0; s < SlotCount(tile); s++)
                if (GetBuilding(tile, s) == BuildingType.SolarPanel && Build.QueueCount > 0 && Build.IsQueued(tile, s)) { slot = s; break; }
            if (slot < 0) return plan;
            double room = PayloadKg(r);
            foreach (var (m, kg) in Build.RemainingAt(tile, slot).Items())
            {
                double missing = kg - StockAt(tile)[m] - CarriedTo(tile, m);
                double here = StockAt(r.Tile)[m] - haulBook.ReservedAt(r.Tile, m);
                double take = Math.Min(Math.Min(missing, here), room);
                if (take <= 1e-6) continue;
                plan.Add((m, take));
                room -= take;
                if (room <= 1e-6) break;
            }
            return plan;
        }

        /// <summary>True when the robot carries nothing and is not on a haul (a haul carrier's load is its haul's).</summary>
        bool IsHaulCarrierFree(Robot r)
        {
            if (inventories.MassAt(PlaceId.Cargo(r.Id)) > 1e-9) return false;
            foreach (HaulOrder o in haulBook.Orders) if (o.RobotId == r.Id) return false;
            return true;
        }

        /// <summary>The mass of a plan, kg.</summary>
        static double PlanKg(List<(Material Material, double Kg)> plan) { double t = 0.0; foreach (var (_, kg) in plan) t += kg; return t; }

        /// <summary>Kg of a material that robots carrying for a Build task are bringing to a tile (counted as on the way, so the planner makes no haul for it).</summary>
        double CarriedTo(int tile, Material m)
        {
            double t = 0.0;
            foreach (Robot r in Workforce.Robots)
                if (r.Task.HasValue && r.Task.Value.Kind == TaskKind.Build && r.Task.Value.Tile == tile && IsBuildCarrier(r)) t += inventories.StockOf(PlaceId.Cargo(r.Id))[m];
            return t;
        }

        bool IsBuildCarrier(Robot r)
        {
            if (inventories.MassAt(PlaceId.Cargo(r.Id)) <= 1e-9) return false;
            foreach (HaulOrder o in haulBook.Orders) if (o.RobotId == r.Id) return false;
            return true;
        }

        /// <summary>The kg a haul and a carrier are bringing to a tile (what the planner counts as on its way).</summary>
        double OnTheWayTo(int tile, Material m) => haulBook.InFlightTo(tile, m) + CarriedTo(tile, m);

        /// <summary>After work is handed out: a robot holding a Build task at an outpost tile, standing at a stop, takes its load; one that has arrived delivers it; one with a load and no such task puts it back.</summary>
        void StepCarriers()
        {
            if (!LogisticsEnabled || Workforce == null) return;
            foreach (Robot r in Workforce.Robots)
            {
                var cargo = PlaceId.Cargo(r.Id);
                bool carrying = IsBuildCarrier(r);
                if (carrying)
                {
                    bool building = r.Task.HasValue && r.Task.Value.Kind == TaskKind.Build;
                    if (building && r.Tile == r.Task.Value.Tile)
                    {
                        bool any = false;
                        foreach (Material m in Resources.Materials.All)
                        {
                            double kg = inventories.StockOf(cargo)[m];
                            if (kg <= 1e-9) continue;
                            double moved = inventories.Move(cargo, PlaceId.Depot(r.Tile), m, Math.Min(kg, Math.Max(0.0, RoomAt(r.Tile, m))));
                            any |= moved > 1e-9;
                        }
                        if (any) CarryLoadsDelivered++;
                    }
                    else if (!building && StagingStops().Contains(r.Tile))
                    {
                        foreach (Material m in Resources.Materials.All)
                        {
                            double kg = inventories.StockOf(cargo)[m];
                            if (kg > 1e-9) inventories.Move(cargo, PlaceId.Depot(r.Tile), m, kg);   // the job is gone: the load goes back to where it stands
                        }
                    }
                    continue;
                }
                if (!r.Task.HasValue || r.Task.Value.Kind != TaskKind.Build) continue;
                int tile = r.Task.Value.Tile;
                var plan = CarryPlan(r, tile);
                if (plan.Count == 0 || !OneWayVerdict(r, tile).Allowed) continue;
                bool loaded = false;
                foreach (var (m, kg) in plan)
                    loaded |= inventories.Move(PlaceId.Depot(r.Tile), cargo, m, kg) > 1e-9;
                if (loaded) CarryLoadsStarted++;
            }
        }
    }
}
