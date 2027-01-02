using KardashevAscent.Simulation.Energy;
using System;
using System.Collections.Generic;

namespace KardashevAscent.Simulation.Robots
{
    /// <summary>
    /// Robots looking after themselves each step (spec §6–§8, phase 2):
    /// <list type="number">
    /// <item><see cref="Plan"/> (before the grid runs): robots that are done charging (≥ 80 %) or repaired go back to
    /// work; robots below 20 % go to a free charger; worn robots (low condition, worn-out battery, or shut down) go to a
    /// free facility that repairs. It returns the charging power asked for: <em>critical</em> for robots still below
    /// 20 %, <em>top-up</em> for the rest (design D6 puts critical charging right after the colony and top-up after
    /// the grid battery).</item>
    /// <item><see cref="Apply"/> (after the grid): charging robots take the power the grid gave them; the others run on
    /// their own battery (idle or working draw) and wear; robots in maintenance are repaired with materials and get
    /// a new battery when theirs is worn out.</item>
    /// </list>
    /// </summary>
    public sealed class RobotUpkeep
    {
        readonly Dictionary<int, double> dockRequest = new Dictionary<int, double>();
        readonly Dictionary<int, double> criticalRequest = new Dictionary<int, double>();
        readonly Dictionary<int, double> topUpRequest = new Dictionary<int, double>();

        /// <summary>The cargo a robot carries, kg (set by the simulation); it loads the drive: heavier, so more power (MO-04).</summary>
        public System.Func<Robot, double> CargoKgOf { get; set; }
        /// <summary>The state of charge a loaded haul robot at a stop needs for its next leg (0: not at a stop, or no check due).</summary>
        public System.Func<Robot, double> LegChargeNeed { get; set; }

        /// <summary>Energy spent driving with cargo aboard since the simulation last read it, Wh (it zeroes it).</summary>
        public double HaulDriveWh { get; set; }

        /// <summary>Charging asked for at a charger on the landing tile: the lander's RTGs serve it first (D10).</summary>
        public double DockRequestW { get; private set; }
        /// <summary>Charging asked for elsewhere by robots below 20 %: served right after the colony (D6).</summary>
        public double CriticalRequestW { get; private set; }
        /// <summary>Charging asked for elsewhere by robots above 20 %: served from spare power before build parts (D6).</summary>
        public double TopUpRequestW { get; private set; }

        /// <summary>A robot holding less than this share of its capacity cannot drive and counts as stranded ([rule] TBD: 0.2 %, about 5 Wh).</summary>
        public const double StrandedBelowShare = 0.002;

        /// <summary>Charging power robots took in the last <see cref="Apply"/>, W.</summary>
        public double ChargingW { get; private set; }

        /// <summary>
        /// Take the requests of robots charging at facilities whose tile is on an island out of the lander grid's three pools (they are served from the island instead).
        /// Returns each robot's request, W; the pools and their totals no longer include them.
        /// </summary>
        public Dictionary<int, double> TakeIslandRequests(Workforce workforce, System.Func<int, bool> tileOnIsland)
        {
            var taken = new Dictionary<int, double>();
            foreach (Robot r in workforce.Robots)
            {
                if (r.Activity != RobotActivity.Charging || !r.Facility.HasValue || !tileOnIsland(r.Facility.Value.Tile)) continue;
                if (dockRequest.TryGetValue(r.Id, out double d)) { taken[r.Id] = d; dockRequest.Remove(r.Id); DockRequestW -= d; }
                else if (criticalRequest.TryGetValue(r.Id, out double c)) { taken[r.Id] = c; criticalRequest.Remove(r.Id); CriticalRequestW -= c; }
                else if (topUpRequest.TryGetValue(r.Id, out double t)) { taken[r.Id] = t; topUpRequest.Remove(r.Id); TopUpRequestW -= t; }
            }
            return taken;
        }

        /// <summary>
        /// The lander's RTGs feed the landing-tile dock first (D10), but they make about 440 W for all the robots there: a crew of 16 charged at 26 W each and never left the dock (found by the
        /// ten-year Viridia bot). What the RTGs cannot give is asked of the grid the D6 way: a robot below 20 % asks for it as critical charging (served right after the colony), above 20 % as
        /// top-up (after critical, before the battery charges). Game rule, TBD; no robot-count threshold. A charger on the landing tile charges at its own rate (a 500 W cap there made station robots queue: Viridia five years fell from 1,023 panels to 571, 2026-11-30).
        /// </summary>
        /// <summary>Test-only switch: false turns the dock split off (balance runs compare with and without it).</summary>
        public static bool DockSplit = true;

        public void SplitDockOverflow(Workforce workforce, double rtgW)
        {
            if (!DockSplit) return;
            if (DockRequestW <= rtgW + 1e-9 || DockRequestW <= 0.0) return;
            double keep = Math.Max(0.0, rtgW) / DockRequestW;
            foreach (Robot r in workforce.Robots)
            {
                if (!dockRequest.TryGetValue(r.Id, out double d)) continue;
                double rest = d * (1.0 - keep);
                dockRequest[r.Id] = d * keep;
                if (r.Battery.StateOfCharge < RobotSpecs.ReturnToChargeFraction - 1e-6)
                {
                    criticalRequest[r.Id] = (criticalRequest.TryGetValue(r.Id, out double c0) ? c0 : 0.0) + rest;
                    CriticalRequestW += rest;
                }
                else
                {
                    topUpRequest[r.Id] = (topUpRequest.TryGetValue(r.Id, out double t0) ? t0 : 0.0) + rest;
                    TopUpRequestW += rest;
                }
            }
            DockRequestW = Math.Max(0.0, rtgW);
        }

        /// <summary>Charge a robot keeps to climb back to the nearest charger: the climb from its tile up to the charger's height, at the high end of the relief estimate.</summary>
        double ClimbReserveWh(Movement movement, Robot r)
        {
            if (movement.HeightM == null || movement.NearestChargerHeightM == null) return 0.0;
            double up = movement.AscentHomeM != null ? movement.AscentHomeM[r.Tile] : movement.NearestChargerHeightM[r.Tile] - movement.HeightM[r.Tile];
            if (up <= 0.0) return 0.0;
            return Logistics.HaulPhysics.ClimbEnergyWh(Logistics.HaulPhysics.DefaultRobotMassKg, CargoKgOf != null ? CargoKgOf(r) : 0.0, movement.GravityMs2, up, r.Attribute(RobotAttribute.EnergyEfficiency))
                   * Logistics.HaulPhysics.ClimbEffortShare * movement.ReliefReserveScale;
        }

        /// <summary>Energy to drive this many hours to a charger with what is aboard, heater and climb included, Wh.</summary>
        double ReserveWh(Movement movement, Robot r, double hours, double climbWh) =>
            movement.EnergyWh(hours) / r.Attribute(RobotAttribute.EnergyEfficiency) * Logistics.HaulPhysics.LoadFactor(Logistics.HaulPhysics.DefaultRobotMassKg, CargoKgOf != null ? CargoKgOf(r) : 0.0)
            + climbWh + r.HeaterW * hours;

        /// <summary>
        /// The same to the first charger on the route it is driving, the part of the tile already crossed counted; infinite with none on it. Before (found 2027-01-02, Mars, base 2697) only the way back to
        /// the nearest charger counted, from the last tile: a loaded robot one hour short of its next charger turned round at 41 % and lost the whole leg, again and again (KI-52).
        /// </summary>
        double ReserveAheadWh(Movement movement, Robot r)
        {
            if (!r.IsTravelling) return double.PositiveInfinity;
            double[] toCharger = movement.HoursToChargerFor(r);
            double hours = 0.0, up = 0.0, part = 1.0 - r.HopProgress;
            int at = r.Tile;
            foreach (int t in r.Route)
            {
                hours += part * movement.RoutesFor(r).HopHoursAt(t);
                part = 1.0;
                if (movement.HeightM != null) up += Math.Max(0.0, movement.HeightM[t] - movement.HeightM[at]);
                at = t;
                if (toCharger[t] > 1e-9) continue;
                double climb = up > 0.0 ? Logistics.HaulPhysics.ClimbEnergyWh(Logistics.HaulPhysics.DefaultRobotMassKg, CargoKgOf != null ? CargoKgOf(r) : 0.0, movement.GravityMs2, up, r.Attribute(RobotAttribute.EnergyEfficiency))
                                          * Logistics.HaulPhysics.ClimbEffortShare * movement.ReliefReserveScale : 0.0;
                return ReserveWh(movement, r, hours / r.Attribute(RobotAttribute.Speed), climb);
            }
            return double.PositiveInfinity;
        }

        /// <summary>The trip-home reserve is kept this many times over (game rule, TBD): a lumpy climb is paid when a tile is entered, and the cargo makes the drive dearer; a field campaign (Weather W8) lost robots that kept the bare estimate.</summary>
        public const double ReserveSafety = 1.0;

        public void Plan(Workforce workforce, IReadOnlyList<RobotFacility> facilities, double hours, Movement movement = null)
        {
            // Each robot follows its group's maintenance rule (spec v2 §8).
            foreach (Robot r in workforce.Robots)
            {
                RobotGroup g = workforce.GetGroup(r.GroupId);
                r.MaintenanceBelow = g != null ? g.MaintenanceBelow : RobotSpecs.MaintenanceBelowCondition;
            }
            // Movement: how much charge each robot must keep to drive back, and who is stuck with an empty battery.
            foreach (Robot r in workforce.Robots)
            {
                double toCharger = movement != null ? movement.HoursToChargerFor(r)[r.Tile] / r.Attribute(RobotAttribute.Speed) : 0.0;
                double expectedCold = r.Battery.ColdFactor;   // one lumped body: the battery has the body temperature, so no cold lock is still to come
                r.ExpectedColdFactor = expectedCold; r.ColdLockWh = 0.0;
                // a cold battery holds less: the state of charge is a share of what it can hold now; the way also runs the heater (Weather W8: robots were lost on Mars driving home on an empty battery)
                r.ReserveFraction = movement != null && r.Battery.CapacityWh > 0.0 && !double.IsInfinity(toCharger)
                    ? ReserveSafety * Math.Min(ReserveWh(movement, r, toCharger, ClimbReserveWh(movement, r)), ReserveAheadWh(movement, r)) / Math.Max(1e-9, r.Battery.CapacityWh * expectedCold) : 0.0;
                // stranded: too little left to drive at all (an exactly empty battery was the old test; a robot with a fraction of a watt-hour sat at "hop 0.995" for 1 200 days in the five-year bot run)
                r.IsStranded = movement != null && r.Battery.UsableWh <= Math.Max(1e-6, StrandedBelowShare * r.Battery.CapacityWh) && (toCharger > 1e-9 || r.IsTravelling);
                r.ChargerExists = movement == null ? HasChargingFacility(facilities) : movement.HasCharger;
            }
            var byKey = new Dictionary<(int, int), RobotFacility>();
            int landerTile = -1;
            foreach (RobotFacility f in facilities)
            {
                byKey[(f.Tile, f.Slot)] = f;
                if (f.Slot < 0) landerTile = f.Tile;
            }
            var used = new Dictionary<(int, int), int>();

            foreach (Robot r in workforce.Robots)
            {
                // A facility that is gone (taken down) sends its robots back.
                if (r.Activity != RobotActivity.None && (!r.Facility.HasValue || !byKey.ContainsKey(r.Facility.Value)))
                    Leave(r);
                // A robot going to a charger that is no longer on its way there (its route was cleared, or none was found) can never plug in: it leaves; an empty one is then stranded and
                // rescued. Found 2026-11-30: a Viridia robot sat "charging" at 0 Wh two tiles from its station for four years, holding the copper haul for the next power line.
                if (r.Activity == RobotActivity.Charging && movement != null && r.Facility.HasValue && !r.IsTravelling && r.Tile != r.Facility.Value.Tile)
                    Leave(r);
                // The same for a workshop (found 2026-12-03, Mars: two robots ran dry on the way and sat "in maintenance" at 0 Wh one tile short for over a year: never repaired, and not shown as
                // shut down while in maintenance, so never rescued).
                if (r.Activity == RobotActivity.Maintenance && movement != null && r.Facility.HasValue && !r.IsTravelling && r.Tile != r.Facility.Value.Tile)
                    Leave(r);
                // Charged to 80 %, and to what a long trip needs (TripCharge, the cold-adjusted measure NeedsCharge uses), or full: a full battery cannot take more
                if (r.Activity == RobotActivity.Charging && r.ChargedEnoughToLeave)
                    Leave(r);
                // Above 20 % a robot doesn't wait at a charger that gave it nothing (no spare power): it goes back to
                // work and charges again when it is below 20 % (design decision 2026-11-08: "keep working").
                // A robot charging for a long trip, or for the next leg of a loaded haul, waits: there is nothing else it can reach.
                if (r.Activity == RobotActivity.Charging && r.Battery.StateOfCharge >= RobotSpecs.ReturnToChargeFraction
                    && r.LastChargeW <= 0.0 && r.ChargedBefore && r.TripCharge <= 0.0 && r.LegChargeShare <= 0.0 && r.RelocateCharge <= 0.0)
                    Leave(r);
                if (r.Activity == RobotActivity.Maintenance && r.Condition >= 1.0 - 1e-12 && !r.Battery.WornOut && !r.CriticallyDamaged)
                    Leave(r);
                if (r.Activity != RobotActivity.None)
                    used[r.Facility.Value] = Used(used, r.Facility.Value) + 1;
            }

            foreach (Robot r in workforce.Robots)
            {
                if (r.Activity != RobotActivity.None)
                    continue;
                if (r.IsStranded)
                    continue;
                if (r.NeedsMaintenance || r.Shutdown == ShutdownKind.Mechanical || r.Shutdown == ShutdownKind.CriticalDamage)
                {
                    RobotFacility? shop = Free(r, facilities, used, true, movement);
                    // it goes for maintenance only if its battery can drive there (a robot with nothing left sat at "hop 0.42" for 1 000 days in the five-year bot run): else it charges first
                    if (shop.HasValue && movement != null && r.Tile != shop.Value.Tile)
                    {
                        double hoursThere = movement.RoutesFor(r).HoursBetween(r.Tile, shop.Value.Tile) / r.Attribute(RobotAttribute.Speed);
                        if (double.IsInfinity(hoursThere) || movement.EnergyWh(hoursThere) / r.Attribute(RobotAttribute.EnergyEfficiency) > 0.8 * r.Battery.UsableWh) shop = null;
                    }
                    if (shop.HasValue)
                    {
                        workforce.LeftTask(r, "went for maintenance");
                        Enter(r, RobotActivity.Maintenance, shop.Value, used, movement);
                        continue;
                    }
                }
                // An empty battery (energy shutdown) still lets a robot at a charger plug in.
                if (r.NeedsCharge && (r.Shutdown == ShutdownKind.None || r.Shutdown == ShutdownKind.Energy))
                {
                    RobotFacility? charger = Free(r, facilities, used, false, movement);
                    if (charger.HasValue)
                    {
                        workforce.LeftTask(r, "went to charge");
                        Enter(r, RobotActivity.Charging, charger.Value, used, movement);
                    }
                }
            }

            dockRequest.Clear();
            criticalRequest.Clear();
            topUpRequest.Clear();
            DockRequestW = CriticalRequestW = TopUpRequestW = 0.0;
            foreach (Robot r in workforce.Robots)
            {
                if (r.Activity != RobotActivity.Charging || r.IsTravelling || (movement != null && r.Tile != r.Facility.Value.Tile))
                    continue;
                if (!RobotThermal.CanCharge(r.BatteryTempC))
                    continue;   // a battery too cold or hot to charge is warmed first and asks for no power (otherwise the grid would serve energy nobody takes)
                double req = r.Battery.ChargeRequestW(byKey[r.Facility.Value].Capability.PowerW, hours);
                // A charger on the landing tile is wired to the lander: its RTGs serve it first, so robots can always
                // recover there (D10; the lander itself no longer charges: director 2026-11-15).
                if (r.Facility.Value.Slot < 0 || r.Facility.Value.Tile == landerTile)
                {
                    dockRequest[r.Id] = req;
                    DockRequestW += req;
                }
                // A robot that has plugged in charges at priority, right after the colony, up to 80 % (or what a long
                // trip needs): director 2026-11-14, robots were leaving the charger at ~40 % because top-up power
                // only came once the grid battery was full. Top-up (after the grid battery) is only above that.
                else if (r.Battery.StateOfCharge < Math.Max(RobotSpecs.ResumeWorkFraction, r.TripCharge) - 1e-6)
                {
                    criticalRequest[r.Id] = req;
                    CriticalRequestW += req;
                }
                else
                {
                    topUpRequest[r.Id] = req;
                    TopUpRequestW += req;
                }
            }
        }

        /// <summary>
        /// Run the robots for <paramref name="hours"/>: <paramref name="dockServedW"/>, <paramref name="criticalServedW"/>
        /// and <paramref name="topUpServedW"/> are what the grid gave the three kinds of charging (shared in proportion
        /// to what each robot asked for).
        /// </summary>
        /// <summary>The wind factor on a robot's heater at a tile (null: 1). Set by the simulation from the day's wind.</summary>
        public System.Func<int, double> WindFactorAt { get; set; }

        public void Apply(Workforce workforce, double hours, double dockServedW, double criticalServedW, double topUpServedW,
                          bool flaringStar, Movement movement = null,
                          Resources.MaterialStock materials = null, double airTemperatureC = 25.0,
                          System.Func<int, double> airTemperatureAt = null, System.Func<int, bool> isShelter = null,
                          Dictionary<int, double> islandOffers = null)
        {
            destroyed.Clear();
            // Cold locks part of each battery's capacity; insulated batteries stay warmer (spec v2 §11).
            foreach (Robot r in workforce.Robots)
            {
                double t = r.Has(RobotModule.ThermalInsulation) ? Math.Max(airTemperatureC, RobotTech.InsulatedBatteryC) : airTemperatureC;
                r.Battery.ColdFactor = RobotBattery.ColdCapacityFactor(airTemperatureAt != null ? r.BatteryTempC : t);
            }
            if (hours <= 0.0)
                return;
            double fd = DockRequestW > 0.0 ? Math.Min(1.0, Math.Max(0.0, dockServedW) / DockRequestW) : 0.0;
            double fc = CriticalRequestW > 0.0 ? Math.Min(1.0, Math.Max(0.0, criticalServedW) / CriticalRequestW) : 0.0;
            double ft = TopUpRequestW > 0.0 ? Math.Min(1.0, Math.Max(0.0, topUpServedW) / TopUpRequestW) : 0.0;
            ChargingW = 0.0;
            // A free Maintenance robot speeds up repairs (its repair efficiency, from the catalogue).
            double mechanic = 1.0;
            foreach (Robot r in workforce.Robots)
                if (r.Kind == RobotKind.Maintenance && r.Available)
                    mechanic = Math.Max(mechanic, r.Attribute(RobotAttribute.RepairEfficiency));
            foreach (Robot r in workforce.Robots)
            {
                r.ActiveW = 0.0;
                if (movement != null && r.IsTravelling)
                {
                    if (!r.IsShutDown)
                        Drive(r, hours, movement);
                }
                else switch (r.Activity)
                {
                    case RobotActivity.Charging:
                        double offer = islandOffers != null && islandOffers.TryGetValue(r.Id, out double io) ? io
                                     : (dockRequest.TryGetValue(r.Id, out double d) ? d * fd : 0.0)
                                       + (criticalRequest.TryGetValue(r.Id, out double c) ? c * fc : 0.0)
                                       + (topUpRequest.TryGetValue(r.Id, out double t) ? t * ft : 0.0);
                        // A lithium-ion battery is not charged outside 0 to 45 C: a cold robot at a charger is warmed first, then charged.
                        r.WarmingUp = airTemperatureAt != null && !RobotThermal.CanCharge(r.BatteryTempC);
                        r.LastChargeW = r.WarmingUp ? 0.0 : r.Battery.Charge(offer, hours);
                        r.ChargedBefore = true;
                        ChargingW += r.LastChargeW;
                        break;
                    case RobotActivity.Maintenance:
                        if (movement == null || r.Tile == r.Facility.Value.Tile)
                            Repair(r, hours, mechanic, materials);
                        break;
                    default:
                        if (r.IsShutDown)
                            break;
                        bool working = r.Task.HasValue;
                        double efficiency = r.Attribute(RobotAttribute.EnergyEfficiency);
                        double drawW = ((working ? RobotSpecs.WorkingPowerW(r.Task.Value.Kind) : RobotSpecs.IdlePowerW)
                                        + RobotSpecs.OnboardAIW(r.AILevel, !r.Connected)) / efficiency;
                        r.Battery.Draw(drawW, hours);
                        r.ActiveW = drawW;
                        if (working)
                            r.Condition -= RobotSpecs.WearPerWorkingHour * RobotCatalog.WearFactor(r.Task.Value.Kind) * hours
                                           / r.Attribute(RobotAttribute.Durability);
                        break;
                }
                if (airTemperatureAt != null)
                    ApplyWeather(r, hours, airTemperatureAt(r.Tile), isShelter != null && isShelter(r.Tile));
                if (flaringStar && r.Activity != RobotActivity.Maintenance)
                    r.Condition -= RobotSpecs.FlareWearPerHour * hours * (r.Has(RobotModule.Shielding) ? RobotTech.ShieldingFactor : 1.0)
                                   / r.Attribute(RobotAttribute.Durability);
                r.Condition = Math.Max(0.0, Math.Min(1.0, r.Condition));
            }
        }

        readonly System.Collections.Generic.List<int> destroyed = new System.Collections.Generic.List<int>();

        /// <summary>Robots whose body left the storage range while they hibernated with an empty battery (cold soak or heat soak).</summary>
        public System.Collections.Generic.IReadOnlyList<int> DestroyedRobotIds => destroyed;

        /// <summary>
        /// One lumped body (decided 2026-11-26): the robot's temperature follows C dT/dt = -G (T - T_air) + P_internal + P_heater. The heater or cooler runs only when the body would pass a hold limit and
        /// draws what holds it there; with an empty battery the robot hibernates and the body follows the air. The battery has the body temperature. Shelter sets the air to its own temperature.
        /// </summary>
        void ApplyWeather(Robot r, double hours, double airC, bool sheltered)
        {
            bool insulated = r.Has(RobotModule.ThermalInsulation);
            double wind = WindFactorAt != null ? WindFactorAt(r.Tile) : 1.0;
            bool awake = r.Battery.UsableWh > 1e-6;
            r.Sheltered = sheltered;
            var lr = RobotThermal.Step(r.BodyTempC, airC, hours, wind, insulated, r.ActiveW, awake, sheltered);
            double heater = lr.HeaterW;
            if (heater > 0.0 && !sheltered)
            {
                double delivered = r.Battery.Draw(heater, hours);
                if (r.Battery.UsableWh <= 1e-6 && delivered < heater - 1e-9)
                    lr = RobotThermal.Step(r.BodyTempC, airC, hours, wind, insulated, r.ActiveW, false, sheltered);   // it ran dry in this step: it hibernates for the step
            }
            r.HeaterW = heater;
            r.BodyTempC = lr.BodyC;
            r.BatteryTempC = lr.BodyC;
            if (r.Activity != RobotActivity.Charging) r.WarmingUp = false;
            double steady = RobotThermal.SteadyHeaterW(airC, wind, insulated, r.ActiveW);
            r.ThermalHoursLeft = steady > 0.0 && !sheltered ? r.Battery.UsableWh / steady : double.PositiveInfinity;
            if (sheltered)
            {
                r.Hibernating = false; r.ExposedEmptyHours = 0.0; r.HibernationHoursLeft = double.PositiveInfinity; r.ThermalWarned = false;
                return;
            }
            if (r.Battery.UsableWh > 1e-6)
            {
                r.Hibernating = false; r.ExposedEmptyHours = 0.0; r.HibernationHoursLeft = double.PositiveInfinity;
                if (steady <= 0.0) r.ThermalWarned = false;
                return;
            }
            // an empty battery outside shelter: it hibernates and cold-soaks (or heat-soaks) toward the air; it is destroyed only past the storage limit
            double tau = RobotThermal.BodyHeatCapacityJPerK / RobotThermal.Conductance(wind, insulated) / 3600.0;
            r.Hibernating = true;
            r.ExposedEmptyHours += hours;
            r.HibernationHoursLeft = RobotThermal.HibernationHoursUntilLimit(r.BodyTempC, airC, tau);
            if (r.BodyTempC < RobotThermal.StorageMinC || r.BodyTempC > RobotThermal.StorageMaxC) destroyed.Add(r.Id);
        }

        /// <summary>Drive along the route: draw drive power and cross tiles at their terrain's pace.</summary>
        void Drive(Robot r, double hours, Movement movement)
        {
            double cargoKg = CargoKgOf != null ? CargoKgOf(r) : 0.0;
            double want = (cargoKg > 0.0 ? movement.DrivePowerWithCargoW(cargoKg) : movement.DrivePowerW) / r.Attribute(RobotAttribute.EnergyEfficiency);
            double got = r.Battery.Draw(want, hours);
            r.ActiveW = got;
            if (cargoKg > 0.0)
                HaulDriveWh += got * hours;
            double moved = (want > 0.0 ? hours * got / want : hours) * r.Attribute(RobotAttribute.Speed);
            double climbWh = 0.0;
            while (moved > 0.0 && r.Route.Count > 0)
            {
                double hop = movement.RoutesFor(r).HopHoursAt(r.Route[0]);
                double left = (1.0 - r.HopProgress) * hop;
                if (moved < left - 1e-12)
                {
                    r.HopProgress += moved / hop;
                    break;
                }
                moved -= left;
                // climbing: potential energy m g dh over the drive efficiency, uphill only, no regeneration (KI-42)
                if (movement.HeightM != null)
                    climbWh += Logistics.HaulPhysics.ClimbEffortShare * Logistics.HaulPhysics.ClimbEnergyWh(Logistics.HaulPhysics.DefaultRobotMassKg, cargoKg, movement.GravityMs2,
                                                                   movement.HeightM[r.Route[0]] - movement.HeightM[r.Tile], r.Attribute(RobotAttribute.EnergyEfficiency));
                r.Tile = r.Route[0];
                r.Route.RemoveAt(0);
                r.HopProgress = 0.0;
                // KI-46 before each later leg: on reaching a charger or shelter with a haul still to go, the leg to the next one is checked at the robot's charge and body temperature now; if it fails
                // the robot stops here and charges for it (a leg always starts at a charger or shelter)
                if (r.Route.Count > 0 && LegChargeNeed != null)
                {
                    double share = LegChargeNeed(r);
                    if (share > 0.0 && share > r.Battery.StateOfCharge + 1e-6) { r.LegChargeShare = share; moved = 0.0; break; }
                }
            }
            if (climbWh > 0.0 && hours > 0.0)
            {
                r.Battery.Draw(climbWh / hours, hours);
                ClimbDriveWh += climbWh;
            }
            if (r.Route.Count == 0 && r.ManualTarget.HasValue && r.Tile == r.ManualTarget.Value)
                r.ManualTarget = null;
        }

        /// <summary>Energy robots spent climbing so far, Wh (not saved; a readout).</summary>
        public double ClimbDriveWh { get; private set; }

        /// <summary>
        /// Repairs are paid in materials (director, 2026-11-14): a new battery takes the cells' materials
        /// (<see cref="Resources.BuildCosts.BatteryCells"/>), minor battery ageing a share of them, and basic maintenance iron.
        /// </summary>
        static void Repair(Robot r, double hours, double speed, Resources.MaterialStock materials)
        {
            if (materials == null)
                return;
            if (r.Battery.WornOut)
            {
                Resources.MaterialBill cells = Resources.BuildCosts.BatteryCells(r.Battery.NominalWh);
                if (cells.CoveredBy(materials))
                {
                    Take(materials, cells);
                    r.Battery.Replace();
                }
            }
            // Minor battery ageing is put right while it is here (spec v2 §7), paid like a share of a new battery.
            if (!r.Battery.WornOut && r.Battery.Health < 1.0)
            {
                double health = Math.Min(1.0 - r.Battery.Health, RobotSpecs.MinorBatteryRepairPerHour * hours);
                Resources.MaterialBill cost = Resources.BuildCosts.BatteryCells(r.Battery.NominalWh).Times(health);
                if (health > 0.0 && cost.CoveredBy(materials) && r.Battery.RepairMinor(health) > 0.0)
                    Take(materials, cost);
            }
            double want = Math.Min(1.0 - r.Condition, RobotSpecs.RepairPerHour * speed * hours);
            if (want <= 0.0)
                return;
            // Basic maintenance uses iron; without it, repairs go slower (spec v2 §8).
            double ironNeed = want * RobotSpecs.RepairIronKg;
            double iron;
            using (materials.Because(Resources.MassReason.Upkeep)) iron = materials.Take(Resources.Material.Iron, ironNeed);
            double share = ironNeed > 0.0 ? iron / ironNeed : 1.0;
            want *= RobotSpecs.RepairWithoutIronRate + (1.0 - RobotSpecs.RepairWithoutIronRate) * share;
            r.Condition += want;
            if (r.Condition >= 1.0 - 1e-12)
                r.CriticallyDamaged = false;   // a full repair also fixes critical damage
        }

        static void Take(Resources.MaterialStock stock, Resources.MaterialBill bill)
        {
            foreach (var (m, kg) in bill.Items())
                using (stock.Because(Resources.MassReason.Upkeep)) { stock.Take(m, kg); }
        }

        static int Used(Dictionary<(int, int), int> used, (int, int) key) => used.TryGetValue(key, out int n) ? n : 0;

        /// <summary>
        /// A facility with a free place: one that repairs, or a charger. With movement, the nearest one it can reach
        /// (then the most powerful); without, the most powerful.
        /// </summary>
        static bool HasChargingFacility(IReadOnlyList<RobotFacility> facilities)
        {
            foreach (RobotFacility f in facilities)
                if (f.Capability.Charges) return true;
            return false;
        }

        static RobotFacility? Free(Robot r, IReadOnlyList<RobotFacility> facilities, Dictionary<(int, int), int> used, bool repair, Movement movement)
        {
            RobotFacility? best = null;
            double bestHours = double.PositiveInfinity;
            foreach (RobotFacility f in facilities)
            {
                if ((repair && !f.Capability.Repairs) || (!repair && !f.Capability.Charges) || !f.Capability.Allows(r.Kind))
                    continue;
                if (Used(used, (f.Tile, f.Slot)) >= f.Capability.Slots)
                    continue;
                double h = movement != null ? movement.RoutesFor(r).HoursBetween(r.Tile, f.Tile) : 0.0;
                if (double.IsInfinity(h))
                    continue;
                if (!best.HasValue || h < bestHours - 1e-9
                    || (Math.Abs(h - bestHours) <= 1e-9 && f.Capability.PowerW > best.Value.Capability.PowerW))
                {
                    best = f;
                    bestHours = h;
                }
            }
            return best;
        }

        static void Enter(Robot r, RobotActivity activity, RobotFacility f, Dictionary<(int, int), int> used, Movement movement)
        {
            Workforce.Trace(r, $"Enter {activity} at {f.Tile}.{f.Slot}");
            r.Activity = activity;
            r.Facility = (f.Tile, f.Slot);
            r.Task = null;
            r.OnTemporaryTask = false;
            r.ManualTarget = null;
            used[(f.Tile, f.Slot)] = Used(used, (f.Tile, f.Slot)) + 1;
            r.Route.Clear();
            r.HopProgress = 0.0;
            if (movement != null && r.Tile != f.Tile)
            {
                List<int> route = movement.RoutesFor(r).Route(r.Tile, f.Tile);
                if (route != null) r.Route.AddRange(route);
            }
        }

        static void Leave(Robot r)
        {
            r.LegChargeShare = 0.0;
            Workforce.Trace(r, "Leave");
            r.Activity = RobotActivity.None;
            r.Facility = null;
            r.LastChargeW = 0.0;
            r.ChargedBefore = false;
        }
    }
}
