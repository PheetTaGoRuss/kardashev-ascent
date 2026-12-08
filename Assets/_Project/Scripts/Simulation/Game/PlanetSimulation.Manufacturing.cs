using KardashevAscent.Simulation.Logistics;
using System;
using System.Collections.Generic;
using System.Numerics;
using KardashevAscent.Simulation.Civilization;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Solar;
using KardashevAscent.Simulation.Energy;
using KardashevAscent.Simulation.Robots;
using KardashevAscent.Simulation.Resources;

namespace KardashevAscent.Simulation.Game
{
    public sealed partial class PlanetSimulation
    {
        public IReadOnlyList<ManufacturingJob> Jobs => jobs;
        public IReadOnlyList<IndustrialReport> IndustrialReports => industrialReports.Reports;

        void ReportIndustry(IndustrialBlocker blocker, string message) =>
            industrialReports.Add(TimeHours, "Robot Workshop", blocker, message);

        /// <summary>Finished Workshops in a fixed order (tile, then slot): job i is worked at Workshop i.</summary>
        List<(int Tile, int Slot)> FinishedWorkshops()
        {
            var list = new List<(int Tile, int Slot)>();
            foreach (var w in workshops)
                if (!Build.IsQueued(w.Tile, w.Slot) && WiredOrOff(w))   // an unwired Workshop has no power
                    list.Add(w);
            list.Sort((a, b) => a.Tile != b.Tile ? a.Tile.CompareTo(b.Tile) : a.Slot.CompareTo(b.Slot));
            return list;
        }

        public int WorkshopCount => FinishedWorkshops().Count;

        public bool PlaceWorkshop(int tileId, int slot)
        {
            if (!CanPlace(BuildingType.Workshop, tileId, slot))
                return false;
            StartSite(tileId, slot, BuildBill(BuildingType.Workshop), BuildTimes.Hours(BuildingType.Workshop));
            workshops.Add((tileId, slot));
            Occupy(tileId, FootprintFor(BuildingType.Workshop, tileId, slot));
            Settle((tileId, slot));
            return true;
        }

        /// <summary>Copper if there is enough, else aluminium once refining it is unlocked (and there is enough).</summary>
        bool UseAluminium(double kg) =>
            Materials[Material.Copper] < kg && UnlockLevel >= RobotTech.UnlockMilestone(Material.Aluminium)
            && Materials[Material.Aluminium] >= kg;

        bool UseSodium(double lithiumKg, double sodiumKg) =>
            Materials[Material.Lithium] < lithiumKg && UnlockLevel >= RobotTech.UnlockMilestone(Material.Sodium)
            && Materials[Material.Sodium] >= sodiumKg;

        /// <summary>Take a recipe's inputs, or say what is missing (and take nothing).</summary>
        string TakeInputs(Recipe recipe)
        {
            // unlimited materials (debug) holds at once, not only from the next step: an order made while time is paused went through as refused (Play check 2026-12-01)
            if (Debug.InfiniteMaterials) ApplyDebugOptions();
            if (WorkshopCount == 0 && workshops.Count == 0)
                return "Build a Robot Workshop first.";
            string missing = MissingInputs(recipe, out var need);
            if (missing != null)
                return missing;
            foreach (var kv in need)
                using (Materials.Because(Resources.MassReason.RobotParts)) { Materials.TryTake(kv.Key, kv.Value); }
            return null;
        }

        /// <summary>"Missing ..." for what the stock lacks of a recipe's inputs, or null (read-only).</summary>
        string MissingInputs(Recipe recipe, out Dictionary<Material, double> need)
        {
            need = new Dictionary<Material, double>();
            foreach (var (m, kg) in recipe.Inputs)
                need[m] = (need.TryGetValue(m, out double n) ? n : 0.0) + kg;
            string missing = "";
            foreach (var kv in need)
                if (Materials[kv.Key] < kv.Value - 1e-9)
                    missing += (missing.Length > 0 ? ", " : "") + $"{kv.Value - Materials[kv.Key]:0.#} kg {Resources.Materials.Name(kv.Key).ToLowerInvariant()}";
            return missing.Length > 0 ? "Missing " + missing + "." : null;
        }

        /// <summary>The materials a robot order of this kind would take now (copper or aluminium wiring, Li or Na battery, parts in stock left out), as OrderRobot picks them.</summary>
        Recipe RobotOrderRecipe(RobotKind kind, out bool al, out bool na, out int[] left, out List<ComponentKind> reserved, out List<ComponentKind> toMake)
        {
            al = UseAluminium(40.0); na = UseSodium(2.0, 6.0);
            // the power pack in stock decides the battery: a Li-ion one first, else a Na-ion one, else what the materials allow
            if (componentStock[(int)ComponentKind.PowerPackLi] > 0) na = false;
            else if (componentStock[(int)ComponentKind.PowerPackNa] > 0) na = true;
            // parts in stock are reserved for this robot; the others are made first (their materials are taken now, as before)
            var parts = RobotTech.PartsOf(kind, na);
            reserved = new List<ComponentKind>();
            toMake = new List<ComponentKind>();
            left = (int[])componentStock.Clone();
            foreach (ComponentKind part in parts)
                if (left[(int)part] > 0) { left[(int)part]--; reserved.Add(part); }
                else toMake.Add(part);
            var recipe = new Recipe();
            foreach (ComponentKind part in toMake) foreach (var (m, kg) in RobotTech.Component(part, al).Inputs) recipe.Add(m, kg);
            return recipe;
        }

        /// <summary>Read-only: why <see cref="OrderRobot"/> would refuse this kind now (the same text), or null when it would go through. Takes nothing.</summary>
        public string RobotOrderBlocker(RobotKind kind)
        {
            if (UnlockLevel < RobotTech.UnlockMilestone(kind))
                return $"{kind} robots unlock at milestone {RobotTech.UnlockMilestone(kind)}.";
            if (WorkshopCount == 0 && workshops.Count == 0)
                return "Build a Robot Workshop first.";
            return MissingInputs(RobotOrderRecipe(kind, out _, out _, out _, out _, out _), out _);
        }

        public string OrderRobot(RobotKind kind)
        {
            if (UnlockLevel < RobotTech.UnlockMilestone(kind))
                return RobotTech.UnlockMilestone(kind) == int.MaxValue
                    ? $"{kind} robots are not available (transport is a later feature)."
                    : $"{kind} robots unlock at milestone {RobotTech.UnlockMilestone(kind)}.";
            Recipe recipe = RobotOrderRecipe(kind, out bool al, out bool na, out int[] left, out List<ComponentKind> reserved, out List<ComponentKind> toMake);
            string why = TakeInputs(recipe);
            if (why != null) return why;
            componentStock = left;
            int orderId = ++lastRobotOrderId;
            foreach (ComponentKind part in toMake)
                jobs.Add(new ManufacturingJob { Kind = JobKind.Component, RobotKind = kind, Component = part, OrderId = orderId, SodiumBattery = na, AluminiumWiring = al, Recipe = RobotTech.Component(part, al) });
            jobs.Add(new ManufacturingJob { Kind = JobKind.Assemble, RobotKind = kind, OrderId = orderId, SodiumBattery = na, AluminiumWiring = al, Recipe = RobotTech.Assembly(), Held = reserved });
            Settle(null);
            return null;
        }

        /// <summary>Parts made and waiting for a robot order, per <see cref="ComponentKind"/> (saved).</summary>
        int[] componentStock = new int[Enum.GetValues(typeof(ComponentKind)).Length];
        int lastRobotOrderId;

        public int ComponentCount(ComponentKind kind) => componentStock[(int)kind];

        public string OrderUpgrade(int robotId, RobotModule module)
        {
            Robot r = Workforce.GetRobot(robotId);
            if (r == null) return "No such robot.";
            if (UnlockLevel < RobotTech.UnlockMilestone(module))
                return $"{RobotTech.ModuleName(module)} unlocks at milestone {RobotTech.UnlockMilestone(module)}.";
            if (r.Has(module)) return $"{r.Name} already has it.";
            if (module == RobotModule.AdvancedProcessor && !r.Has(RobotModule.Processor))
                return $"{r.Name} needs a processor first.";
            foreach (ManufacturingJob j in jobs)
                if ((j.Kind == JobKind.Upgrade || j.Kind == JobKind.Fit || (j.Kind == JobKind.Component && j.OrderId > 0 && RobotTech.ModuleOf(j.Component) != RobotModule.None))
                    && j.RobotId == robotId && j.Module == module)
                    return "Already ordered.";
            bool al = UseAluminium(10.0), na = UseSodium(1.0, 3.0);
            ComponentKind part = RobotTech.ComponentFor(module).Value;
            // a part in stock is reserved for this upgrade; otherwise it is made first (its materials are taken now, as before)
            bool inStock = componentStock[(int)part] > 0;
            Recipe recipe = inStock ? new Recipe() : RobotTech.Component(part, al, na);
            string why = TakeInputs(recipe);
            if (why != null) return why;
            int orderId = ++lastRobotOrderId;
            var held = new List<ComponentKind>();
            if (inStock) { componentStock[(int)part]--; held.Add(part); }
            else jobs.Add(new ManufacturingJob { Kind = JobKind.Component, Component = part, RobotId = robotId, Module = module, OrderId = orderId, SodiumBattery = na, AluminiumWiring = al, Recipe = recipe });
            jobs.Add(new ManufacturingJob { Kind = JobKind.Fit, RobotId = robotId, Module = module, OrderId = orderId, SodiumBattery = na, AluminiumWiring = al, Recipe = RobotTech.Fitting(), Held = held });
            Settle(null);
            return null;
        }

        /// <summary>Queue a batch of the usual process for this material (refinery modules do it now: director 2026-11-15).</summary>
        public string OrderRefine(Material output)
        {
            RefineProcess? p = Refining.For(output);
            if (!p.HasValue)
            {
                string no = $"{Resources.Materials.Name(output)} can't be refined.";
                ReportIndustry(IndustrialBlocker.EnvironmentUnavailable, no);
                return no;
            }
            return OrderRefine(p.Value);
        }

        public bool CancelJob(int index)
        {
            if (index < 0 || index >= jobs.Count)
                return false;
            ManufacturingJob j = jobs[index];
            jobs.RemoveAt(index);
            using (Materials.Because(Resources.MassReason.JobRefund))
                foreach (var (m, kg) in j.Recipe.Inputs)
                    Materials.Add(m, kg);
            if (j.Kind == JobKind.Assemble || j.Kind == JobKind.Fit)
                foreach (ComponentKind part in j.Held) componentStock[(int)part]++;   // the parts held for it go back to stock
            Settle(null);
            return true;
        }

        /// <summary>Rebuild a job's recipe from its fields (when a game is loaded).</summary>
        static Recipe RecipeOf(ManufacturingJob j) =>
            j.Kind == JobKind.Robot ? RobotTech.Robot(j.RobotKind, j.SodiumBattery, j.AluminiumWiring)
            : j.Kind == JobKind.Upgrade ? RobotTech.Upgrade(j.Module, j.SodiumBattery, j.AluminiumWiring)
            : j.Kind == JobKind.Rebuild ? RobotTech.Rebuild(j.RobotKind, false)
            : j.Kind == JobKind.Component ? RobotTech.Component(j.Component, j.AluminiumWiring, j.SodiumBattery)
            : j.Kind == JobKind.Fit ? RobotTech.Fitting()
            : j.Kind == JobKind.Assemble ? RobotTech.Assembly()
            : RobotTech.Refine(j.Output);

        void FinishJob(ManufacturingJob j)
        {
            if (j.Kind == JobKind.Upgrade || j.Kind == JobKind.Fit) recUpgrades++;
            switch (j.Kind)
            {
                case JobKind.Robot:
                    Robot made = Workforce.AddRobot(j.RobotKind, BaseTileId);
                    made.SodiumBattery = j.SodiumBattery;
                    made.Battery = new RobotBattery(made.DesignBatteryWh);
                    break;
                case JobKind.Component:
                {
                    // the part goes to the robot it was made for, else to stock
                    ManufacturingJob target = j.OrderId > 0 ? jobs.Find(q => (q.Kind == JobKind.Assemble || q.Kind == JobKind.Fit) && q.OrderId == j.OrderId) : null;
                    if (target != null) target.Held.Add(j.Component);
                    else componentStock[(int)j.Component]++;
                    break;
                }
                case JobKind.Assemble:
                    Robot assembled = Workforce.AddRobot(j.RobotKind, BaseTileId);
                    assembled.SodiumBattery = j.SodiumBattery;
                    assembled.Battery = new RobotBattery(assembled.DesignBatteryWh);
                    break;
                case JobKind.Rebuild:
                    Robot back = Workforce.AddRobot(j.RobotKind, BaseTileId);
                    back.Battery = new RobotBattery(back.DesignBatteryWh);
                    RemoveWreck(j.WreckId);
                    Log($"Robot {back.Id}", "Robot rebuilt", 0.0, "", $"R{back.Id}", $"The Workshop rebuilt a {j.RobotKind} robot from the wreck of robot {j.RobotId}: it is robot {back.Id} now.", back.Id);
                    break;
                case JobKind.Fit:
                case JobKind.Upgrade:
                    Robot r = Workforce.GetRobot(j.RobotId);
                    if (r == null) break;
                    r.Modules |= j.Module;
                    if (j.Module == RobotModule.BigBattery)
                    {
                        double stored = r.Battery.StoredWh;
                        r.Battery = new RobotBattery(r.DesignBatteryWh, 0.0);
                        r.Battery.Restore(0.0, stored);
                    }
                    break;
                default:
                    // Mass is conserved: the rock that went in comes out as the metal plus slag.
                    double rockInKg = 0.0;
                    foreach (var input in j.Recipe.Inputs)
                        if (input.Material == Material.Rock) rockInKg += input.Kg;
                    double slagKg = Math.Max(0.0, rockInKg - j.OutputKg);
                    using (Materials.Because(Resources.MassReason.Refined)) { Materials.Add(j.Output, j.OutputKg); }
                    using (Materials.Because(Resources.MassReason.Refined)) { if (slagKg > 0.0) Materials.Add(Material.Slag, slagKg); }
                    ReportIndustry(IndustrialBlocker.None, $"Refining completed: {j.OutputKg:0} kg {Resources.Materials.Name(j.Output).ToLowerInvariant()} is available" +
                                   (slagKg > 0.0 ? $", with {slagKg:0} kg of slag." : "."));
                    break;
            }
        }
        readonly Dictionary<int, int> batteriesPerTile = new Dictionary<int, int>();

        public PlanetSimulation(HexSphere sphere, PlanetSurface surface, PlanetSolarParams planet,
                                    double planetRadiusM = Kardashev.EarthRadiusM, int baseTileId = -1)
        {
            for (int i = 0; surface != null && i < surface.Elevation.Length; i += 97) EventSeed = unchecked(EventSeed * 31 + BitConverter.ToInt32(BitConverter.GetBytes(surface.Elevation[i]), 0));
            Sphere = sphere ?? throw new ArgumentNullException(nameof(sphere));
            this.surface = surface ?? throw new ArgumentNullException(nameof(surface));
            this.planet = planet;
            this.planetRadiusM = planetRadiusM;
            tileAreaM2 = 4.0 * Math.PI * planetRadiusM * planetRadiusM / sphere.TileCount;
            BaseTileId = baseTileId >= 0 ? baseTileId : PickBaseTile();
            Workforce.Reset(BaseTileId);
            inventories.Ledger = MassBook;
            inventories.Adopt(PlaceId.Depot(BaseTileId), Materials);   // the lander depot is the colony's old single stock
            inventories.ClassCapacity = ClassCapacityKg;
            Upkeep.CargoKgOf = r => inventories.MassAt(PlaceId.Cargo(r.Id)) + TowedKgBy(r.Id);   // cargo loads the drive
            // The lander's cargo: materials for the first buildings (game rule, TBD).
            using (Materials.Because(Resources.MassReason.Starting))
                foreach (var (m, kg) in BuildCosts.LanderCargo.Items())
                    Materials.Add(m, kg);
            Workforce.CapacityOf = t => FacilityStaffing.CapacityFor(t.Kind);
            Workforce.RuleHold = RuleHoldWords;
            Network = new ColonyNetwork(sphere, BaseTileId);
            Workforce.Network = Network;
            Deposits = new DepositMap(sphere, surface, PlanetChemistry.EarthLike, 7);
            Routes = new RouteFinder(sphere, surface);

            // Start mid-morning at the base: hour angle −0.4π. A tidally locked planet has the star fixed over
            // longitude 0, as in LightPotential and AnnualYield, so the base (picked near longitude 0) is in daylight.
            subStellarLongitudeAtStart = planet.TidallyLocked ? 0.0 : Sphere.Longitude(BaseTileId) + 0.4 * Math.PI;
            Grid.BrownoutChanged += on => BrownoutChanged?.Invoke(on);
            Colony = new ColonyDemand(Grid.DemandW, planet.DayLengthHours);
            // One sample per planet "hour" (a 24th of the day), a week of them.
            History = new PowerHistory(planet.DayLengthHours > 0.0 ? planet.DayLengthHours / 24.0 : 1.0, 24 * 7);

            double g0 = Orbit.ExtraterrestrialIrradiance(planet.Luminosity, planet.SemiMajorAxis);
            TypeITargetW = Kardashev.TypeITargetW(g0, planetRadiusM);

            UpdateStar();
            IsDayAtBase = SunAt(BaseTileId).Up > 0.0;
            GenerationW = ComputeGeneration() + Grid.RtgPowerW(0.0);
            RtgW = Grid.RtgPowerW(0.0);
            DemandW = BaseDemandW;
            KardashevPowerW = Math.Min(GenerationW, DemandW);
        }

        /// <summary>A colony on a planet from planets.json: its orbit and star, size, star colour and weather.</summary>
        public PlanetSimulation(HexSphere sphere, PlanetSurface surface, PlanetRecord record, int baseTileId = -1)
            : this(sphere, surface, (record ?? throw new ArgumentNullException(nameof(record))).ToSolarParams(),
                   record.planet.radiusM > 0.0 ? record.planet.radiusM : Kardashev.EarthRadiusM,
                   baseTileId >= 0 || sphere == null || surface == null ? baseTileId : RecordLanding(sphere, surface, record))
        {
            PlanetId = record.id ?? "";
            TerrainSeed = record.look?.terrainSeed ?? DefaultTerrainSeed;
            StarTemperatureK = record.star.teffK;
            Clouds = record.Clouds;
            Deposits = new DepositMap(sphere, surface, record.ToChemistry(), record.look?.terrainSeed ?? 7);
            if (record.planet.surfaceGravityMs2 > 0.0)
            {
                Routes = new RouteFinder(sphere, surface, record.planet.surfaceGravityMs2);
                SurfaceGravityMs2 = record.planet.surfaceGravityMs2;
            }
            else if (record.planet.massKg > 0.0 && record.planet.radiusM > 0.0)
                SurfaceGravityMs2 = GravitationalConstant * record.planet.massKg / (record.planet.radiusM * record.planet.radiusM);
        }
    }
}
