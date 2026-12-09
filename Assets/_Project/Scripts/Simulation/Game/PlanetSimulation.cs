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
    /// <summary>
    /// A working stand-in for the real simulation so Presentation can be built against <see cref="IPlanetSimulation"/> now.
    /// The star's motion, panel output and previews use the real solar model, and power flows through the
    /// colony grid (<see cref="PowerGrid"/>: battery, lander RTGs, base demand). K accounting is a placeholder
    /// until the K meter (#10).
    /// </summary>
    public sealed partial class PlanetSimulation : IPlanetSimulation
    {
        const double MaxStepHours = 0.25;
        /// <summary>The longest step with debug fast-forward on, hours.</summary>
        const double FastForwardStepHours = 1.0;
        double lastPlanHours = double.NegativeInfinity;

        /// <summary>Placeholder farm size for one placed panel, m².</summary>
        public double PanelAreaM2 { get; set; } = 10_000.0;
        public double PanelEfficiency { get; set; } = 0.20;
        /// <summary>Energy to build 1 m² of panel, Wh (modern mono-Si ≈ 266 kWh/m²; see Economics).</summary>
        public double EmbodiedWhPerM2 { get; set; } = Economics.EmbodiedWhPerM2(PanelTechnology.ModernMonoSi);
        public double PanelLifetimeYears { get; set; } = Economics.LifetimeYears;
        /// <summary>Placeholder colony demand, W.</summary>
        public double BaseDemandW { get => Grid.DemandW; set => Grid.DemandW = value; }

        public SkyNotebook Notebook { get; } = new SkyNotebook();

        /// <summary>Which planet this is (the id in planets.json); saves remember it.</summary>
        public string PlanetId { get; set; } = "";
        /// <summary>The noise seed of this planet's map: its continents and its deposits (saved, version 28).</summary>
        public int TerrainSeed { get; set; } = DefaultTerrainSeed;   // settable so tests can vary the weather

        /// <summary>The seed a map uses when nothing else sets one.</summary>
        public const int DefaultTerrainSeed = 7;

        /// <summary>
        /// Star's effective temperature, K, for the spectral match f_spec of the panels' cells (P0 item 5).
        /// 0 means "treat as the Sun" (f_spec = 1).
        /// </summary>
        public double StarTemperatureK { get; set; }

        /// <summary>Cell material of every panel; its f_spec depends on the star's temperature.</summary>
        public CellMaterial PanelMaterial { get; set; } = CellMaterial.Silicon;

        /// <summary>Weather on the panels (P1 item 13): Earth's cloud climatology on Earth-like planets, else clear sky.</summary>
        public CloudModel Clouds { get; set; } = CloudModel.None;

        /// <summary>f_spec of the panels under this star (1 for a Sun-like star).</summary>
        public double SpectralFactor =>
            StarTemperatureK > 0.0 ? SpectralMatch.FSpec(PanelMaterial, StarTemperatureK) : 1.0;

        readonly PlanetSurface surface;
        readonly PlanetSolarParams planet;
        public double PlanetAirTemperatureC => planet.AirTemperatureC;
        readonly double planetRadiusM;
        readonly double tileAreaM2;
        readonly double subStellarLongitudeAtStart;
        // Eff: cell efficiency relative to PanelEfficiency (the tier's when it was built; version 85)
        readonly Dictionary<(int Tile, int Slot), (double Tilt, double Azimuth, double Area, double Eff)> panels = new Dictionary<(int, int), (double, double, double, double)>();
        readonly Dictionary<int, int> panelsPerTile = new Dictionary<int, int>();
        bool targetReached;

        /// <summary>The colony's grid: battery, RTGs and demand (tune it here). Demand comes from <see cref="Colony"/>.</summary>
        public PowerGrid Grid { get; } = PowerGrid.Lander();

        /// <summary>How the colony's demand grows with its power supply.</summary>
        public ColonyDemand Colony { get; private set; }

        /// <summary>Build parts and construction sites: what buildings cost and how spare power pays for them.</summary>
        public Construction Build { get; } = new Construction();

        /// <summary>The colony's robots and groups; they work on construction sites and salvage orders (phase 1).</summary>
        public Workforce Workforce { get; } = new Workforce();

        /// <summary>Robots charging, wearing and being repaired (phase 2).</summary>
        public RobotUpkeep Upkeep { get; } = new RobotUpkeep();

        /// <summary>Power going into robot batteries now, W.</summary>
        public double RobotChargingW { get; private set; }

        /// <summary>True around a flaring red dwarf (Proxima Cen, TRAPPIST-1): robots wear faster (design D13).</summary>
        public bool IsFlaringStar => StarTemperatureK > 0.0 && StarTemperatureK < RobotSpecs.FlaringStarBelowK;

        /// <summary>Where robots charge and are repaired: the lander, and every finished battery yard (design D10, D12).</summary>
        public List<RobotFacility> RobotFacilities()
        {
            var list = new List<RobotFacility>(1 + batteries.Count + stations.Count) { new RobotFacility(BaseTileId, -1, ChargingCapability.Lander) };
            foreach (var b in batteries)
                if (!Build.IsQueued(b.Tile, b.Slot) && WiredOrOff(b))
                    list.Add(new RobotFacility(b.Tile, b.Slot, ChargingCapability.BatteryYard));
            foreach (var c in stations)
                if (!Build.IsQueued(c.Tile, c.Slot) && WiredOrOff(c) && StationEnabled(c) && (!WiredGrid || IsPowered(c.Tile) || IslandHasSource(c.Tile)))
                    list.Add(new RobotFacility(c.Tile, c.Slot, ChargingCapability.Station));
            return list;
        }

        /// <summary>Finished buildings the player asked a robot to take down, in the order asked.</summary>
        readonly List<(int Tile, int Slot)> salvageOrders = new List<(int, int)>();
        readonly List<(int Tile, int Slot, double Tilt, double Azimuth)> adjustOrders = new List<(int, int, double, double)>();

        readonly HashSet<(int Tile, int Slot)> batteries = new HashSet<(int, int)>();
        readonly HashSet<(int Tile, int Slot)> workshops = new HashSet<(int, int)>();
        readonly HashSet<(int Tile, int Slot)> stations = new HashSet<(int, int)>();
        readonly HashSet<(int Tile, int Slot)> relays = new HashSet<(int, int)>();
        public int BaseTileId { get; }
        public double TimeHours { get; private set; }
        public Vector3 StarDirection { get; private set; }
        public bool IsDayAtBase { get; private set; }
        public double GenerationW { get; private set; }
        public double DemandW { get; private set; }
        public double RtgW { get; private set; }
        public double BatteryPowerW { get; private set; }
        public double CurtailedW { get; private set; }
        public double KardashevPowerW { get; private set; }
        /// <summary>The main battery's round-trip loss this step, W (dissipated heat; counted as used power).</summary>
        public double BatteryLossW { get; private set; }
        /// <summary>The rate the main battery's stored energy changes this step, W.</summary>
        public double BatteryStoredRateW { get; private set; }
        public double KardashevK => Kardashev.K(KardashevPowerW);
        public double PlanetK => Kardashev.PlanetK(KardashevPowerW, TypeITargetW);
        public double TypeITargetW { get; }

        public TileInfo GetTile(int tileId) =>
            new TileInfo(tileId, Sphere.Latitude(tileId), Sphere.Longitude(tileId),
                         surface.Terrain[tileId], surface.Elevation[tileId], tileAreaM2);

        public void Tick(double hours)
        {
            if (hours <= 0.0)
                return;
            while (hours > 0.0)
            {
                double dt = Math.Min(hours, Debug.FastForward ? FastForwardStepHours : MaxStepHours);
                Step(dt);
                hours -= dt;
            }
        }

        /// <summary>True inside <see cref="Step"/>: a building finished there starts counting from the next step.</summary>
        bool stepping;

        void Step(double dt)
        {
            stepping = true;
            long pts = SimProfile.Start();
            try { StepCore(dt); CountSmallHauls(dt); }
            finally { stepping = false; SimProfile.Stop("TOTAL StepCore", pts); }
        }

        void StepCore(double dt)
        {
            ApplyDebugOptions();
            TimeHours += dt;
            { long pt = SimProfile.Start(); UpdateStar(); SimProfile.Stop("UpdateStar", pt); }

            // Robots at the lander charge from its RTGs first (D10); elsewhere, robots below 20 % charge right after the
            // colony and the rest top up from spare power (D6).
            { long pt = SimProfile.Start(); StepCircuits(dt); SimProfile.Stop("StepCircuits", pt); }   // a circuit in a charging station decides whether the station charges
            long ptm = SimProfile.Start(); Movement moving = CurrentMovement(); SimProfile.Stop("CurrentMovement", ptm);
            Workforce.Movement = moving; Workforce.HomeTile = BaseTileId;
            { long pt = SimProfile.Start(); Upkeep.Plan(Workforce, RobotFacilities(), dt, moving); SimProfile.Stop("UpkeepPlan", pt); }
            // The network hub and relays draw as a priority load: they stay up until the colony itself browns out.
            Grid.BaselineW = Colony.BaseW;
            Grid.Battery.UsableShare = BatteryUsableShare;   // a margin until the surface temperature is known
            // Chargers on an island are served from the island's own sources, before the lander grid is stepped.
            long pti = SimProfile.Start(); var islandOffers = ServeIslands(dt, out double islandGenW, out double islandServedW, out double islandCurtailedW); SimProfile.Stop("ServeIslands", pti);
            TrackStranded(islandGenW);   // the warning for generation off the colony grid
            Upkeep.SplitDockOverflow(Workforce, Grid.RtgPowerW(TimeHours / Rtg.HoursPerYear));   // what the RTGs cannot give the landing-tile dock is asked of the grid (D6 split)
            long ptg = SimProfile.Start();
            // One flow per tick (EN-64, version 88): the flow the islands asked for at this time is the grid's too. Before, it was solved again here, after the first
            // solve had heated the cables, so the lines' resistance followed their heating within the tick; now it follows one tick (15 min) later. That is inside a
            // conductor's thermal time constant (overhead lines take tens of minutes to settle after a step in current [src: IEEE Std 738-2012, transient rating]),
            // and the steady state is the same. It halves the flow's cost on a big grid (Viridia, 2026-12-09: about 90 of 228 ms a tick).
            double generated = SecondFlowForTests ? ComputeGeneration() : FlowThisTick();
            RecordMade(dt);
            LedgerGeneration();
            StepReactors(dt);
            loadCriticalW = Upkeep.CriticalRequestW; loadNetworkW = Network.PowerW; loadComputingW = ComputingLoadW(); loadWorkshopW = WorkshopPowerW; loadCircuitW = CircuitLoadW;
            loadDockW = Upkeep.DockRequestW; loadTopUpW = Upkeep.TopUpRequestW;
            Grid.Backup = HydrogenBackup();   // hydrogen stores behind the battery (W1)
            GridStep grid = Grid.Step(generated, dt, TimeHours / Rtg.HoursPerYear,
                                      loadCriticalW + loadNetworkW + loadComputingW + loadWorkshopW + loadCircuitW, loadDockW, loadTopUpW, MassDriverRequestW(dt));
            SimProfile.Stop("GridStep (generation + grid)", ptg);
            StepDistricts(dt);   // Districts are served from what they took in the flow, and from their stores (rule A)
            double driverW = StepMassDrivers(dt, grid.LastServedW);   // Mass Drivers: the last load in the order (M8, version 85)
            GenerationW = grid.GenerationW + islandGenW + IslandDistrictTakenW;
            RtgW = grid.RtgW;
            DemandW = grid.DemandW;
            BatteryPowerW = grid.ChargeW - grid.DischargeW;
            // Spare power (battery full or at its limit) tops up robots; the rest is curtailed. Buildings are made from
            // materials, not power (director, 2026-11-14).
            double topUpW = grid.TopUpServedW;   // served before the battery charges and before the colony grows (load order)
            CurtailedW = grid.CurtailedW + islandCurtailedW;
            // The network's hub and relays are served first from the priority power; robots' critical charging gets the rest.
            double networkServedW = Math.Min(Network.PowerW, grid.PriorityServedW);
            double meanAnomaly = CurrentMeanAnomaly();
            long ptu = SimProfile.Start();
            var shelter = ShelterTiles();
            Upkeep.Apply(Workforce, dt, grid.DockServedW, grid.PriorityServedW - networkServedW, topUpW, IsFlaringStar, moving,
                         Materials, LiveAirTemperatureAt(BaseTileId), LiveAirTemperatureAt, shelter.Contains, islandOffers);
            SimProfile.Stop("UpkeepApply", ptu);
            { long pt = SimProfile.Start(); RecordChargeDrives(dt); SimProfile.Stop("RecordChargeDrives", pt); }
            { long pt = SimProfile.Start(); HandleRobotWeather(); SimProfile.Stop("HandleRobotWeather", pt); }
            { long pt = SimProfile.Start(); ExposeWrecks(); SimProfile.Stop("ExposeWrecks", pt); }
            { long pt = SimProfile.Start(); StepRescue(dt); SimProfile.Stop("StepRescue", pt); }
            { long pt = SimProfile.Start(); StepChemistry(dt); SimProfile.Stop("StepChemistry", pt); }
            { long pt = SimProfile.Start(); StepKnowledge(); SimProfile.Stop("StepKnowledge", pt); }
            { long pt = SimProfile.Start(); AccumulateWeatherWaits(dt); SimProfile.Stop("AccumulateWeatherWaits", pt); }
            RobotChargingW = Upkeep.ChargingW;
            Network.SetPowered(!Grid.IsBrownout);
            { long pt = SimProfile.Start(); Workforce.UpdateConnections(dt); SimProfile.Stop("UpdateConnections", pt); }
            { long pt = SimProfile.Start(); DeliverHeldFindings(); SimProfile.Stop("DeliverHeldFindings", pt); }
            haulLedger.RecordEnergy(Upkeep.HaulDriveWh);   // what driving with cargo aboard cost
            Upkeep.HaulDriveWh = 0.0;
            { long pt = SimProfile.Start(); AdvanceFieldWork(dt); SimProfile.Stop("AdvanceFieldWork", pt); }
            AdvanceEvents();
            { long pt = SimProfile.Start(); EvaluateRules(); SimProfile.Stop("EvaluateRules", pt); }   // step 7a: rules evaluate (mission operations 5.3)
            { long pt = SimProfile.Start(); if (!Debug.FastForward || TimeHours - lastPlanHours >= DebugOptions.PlanEveryHours - 1e-9) { lastPlanHours = TimeHours; PlanHauls(); } SimProfile.Stop("PlanHauls", pt); }
            { long pt = SimProfile.Start(); Settle(null); SimProfile.Stop("Settle", pt); }
            // Used power: what reached the loads (the Workshop's included) or went into the battery; curtailed power is not used.
            // What the priority loads took beyond the network and the robots' critical charging is the Workshop's, the refineries'
            // and the colony computing's: power used all the same (found by the 60-day energy-closure runs, mission operations P5).
            double industrialServedW = Math.Max(0.0, grid.PriorityServedW - networkServedW - Upkeep.CriticalRequestW);
            // Storage is not consumption (Sagan: K is the power a civilisation uses): what went into the battery is not counted, what the battery gave back is
            // already in ServedW, and the round-trip loss (dissipated as heat) is real use (decided 2026-11-27; before, charging was counted and the same energy
            // was counted again on discharge, so K read above the generation).
            double eta = Grid.Battery.OneWayEfficiency;
            BatteryLossW = grid.ChargeW * (1.0 - eta) + grid.DischargeW * (1.0 / eta - 1.0);
            BatteryStoredRateW = grid.ChargeW * eta - grid.DischargeW / eta;
            // hydrogen stores count what they turn to heat when they charge, like the battery's loss (W1)
            KardashevPowerW = grid.ServedW + BatteryLossW + HydrogenLossW + RobotChargingW + networkServedW + industrialServedW + DistrictServedW + driverW;
            LedgerUse(KardashevPowerW - DistrictServedW - driverW - HydrogenLossW, industrialServedW);   // Districts, drivers and hydrogen stores put their own heat on their tiles
            RecordStep(dt, grid);
            // Milestones are judged on a whole day's average, so a sunny noon doesn't count.
            dayEnergyWh += KardashevPowerW * dt;
            dayHours += dt;
            dayThinWh += OverloadLossW * dt; dayDeliveredWh += GenerationW * dt;
            if (OverloadLossW > 1.0) foreach (int ot in overloadedTiles) { double of = LineFlowW(ot); if (of > dayThinFlowW) { dayThinFlowW = of; dayThinTile = ot; } }
            if (dayHours >= MilestoneDayHours - 1e-9)
            {
                DayAveragePowerW = dayEnergyWh / dayHours;
                ThinLinesShare = dayThinWh + dayDeliveredWh > 0.0 ? dayThinWh / (dayThinWh + dayDeliveredWh) : 0.0;
                ThinLinesMeanW = dayThinWh / dayHours;
                ThinLinesTile = dayThinTile; dayThinTile = -1; dayThinFlowW = 0.0;
                dayThinWh = 0.0; dayDeliveredWh = 0.0;
                dayEnergyWh = 0.0;
                dayHours = 0.0;
                CheckMilestones();
                CloseRecordDay();
            }
            { long pt = SimProfile.Start(); Colony.Step(dt, grid.GenerationW, grid.ServedW, grid.IsBrownout); SimProfile.Stop("ColonyStep", pt); }
            Grid.DemandW = Colony.DemandW;
            double soc = Grid.Battery.CapacityWh > 0.0 ? Grid.Battery.StoredWh / Grid.Battery.CapacityWh : 0.0;
            History.Add(dt, TimeHours, grid.GenerationW, grid.DemandW, grid.ServedW, WorkshopPowerW, soc, grid.IsBrownout);

            bool day = SunAt(BaseTileId).Up > 0.0;
            if (day != IsDayAtBase)
            {
                IsDayAtBase = day;
                DayNightChanged?.Invoke(day);
            }
        }

        /// <summary>Used power averaged over the last full day (see <see cref="MilestoneDayHours"/>), W.</summary>
        public double DayAveragePowerW { get; private set; }

        /// <summary>Curtailed energy so far in the current day (same boundary as <see cref="DayAveragePowerW"/>), Wh. From the daily history's running day.</summary>
        public double CurtailedWhToday => recCurtailedWh;
        /// <summary>Curtailed energy over the last complete day, Wh (the last value of "energy.curtailed"; 0 until the first day ends).</summary>
        public double CurtailedWhYesterday => Records.Latest("energy.curtailed");

        double dayThinWh, dayDeliveredWh, dayThinFlowW; int dayThinTile = -1;
        /// <summary>The tile whose too-thin line carried most over the last whole day, or -1.</summary>
        public int ThinLinesTile { get; private set; } = -1;
        /// <summary>The share of the power the generators make that the lines were too thin to carry, over the last whole day ([rule] TBD).</summary>
        public double ThinLinesShare { get; private set; }
        /// <summary>The mean power the lines could not carry over the last whole day, W.</summary>
        public double ThinLinesMeanW { get; private set; }
        /// <summary>The warning shows above this share of the generators' power ([rule] TBD).</summary>
        public const double ThinLinesWarnShare = 0.05;

        /// <summary>
        /// "Lines too thin" text when over a day more than <see cref="ThinLinesWarnShare"/> of what the generators make could not get through the lines, with the
        /// tile whose line carries most now; null otherwise. The advice is the Guide's: a high-voltage line there.
        /// </summary>
        bool HasFreeSlotFor(BuildingType type, int tile)
        {
            for (int s = 0; s < SlotCount(tile); s++) if (CanPlace(type, tile, s)) return true;
            return false;
        }

        public string LinesTooThinWarning()
        {
            if (!WiredGrid || ThinLinesShare <= ThinLinesWarnShare) return null;
            double mw = ThinLinesMeanW / 1e6;
            int worst = ThinLinesTile;
            return $"Lines too thin: about {mw:0.#} MW of power can't reach the colony." + (worst >= 0 ? $" Build a high-voltage line on tile {worst}" + (HasFreeSlotFor(BuildingType.HighVoltageLine, worst) ? "." : " (free one slot there first).") : " Build high-voltage lines on the trunk.");
        }


        /// <summary>
        /// Generation off the colony grid (2026-12-09, the Mars strand): the sources on islands, which no District serves either (Districts sit on the lander grid).
        /// The colony's demand chases only what reaches it, so this power never even shows up as demand. Taken as the peak of the last whole day and of today,
        /// so the night does not hide it. A readout only: not saved (it is back within a day of loading).
        /// </summary>
        public double StrandedGenerationW => Math.Max(strandedPeakToday, strandedPeakYesterday);
        double strandedPeakToday, strandedPeakYesterday;
        long strandedDay = -1;

        void TrackStranded(double islandGenerationW)
        {
            long dayIndex = (long)Math.Floor(TimeHours / Math.Max(1.0, Colony.DayHours));
            if (dayIndex != strandedDay) { if (strandedDay >= 0) strandedPeakYesterday = strandedPeakToday; strandedPeakToday = 0.0; strandedDay = dayIndex; }
            strandedPeakToday = Math.Max(strandedPeakToday, WiredGrid ? islandGenerationW : 0.0);
        }

        /// <summary>Share of the generation off the colony grid above which the warning shows. Game rule, TBD.</summary>
        public const double StrandedWarnShare = 0.05;

        /// <summary>"Not connected" text when more than 5 % of the generation stands off the colony grid, else null.</summary>
        public string StrandedGenerationWarning()
        {
            double w = StrandedGenerationW;
            if (!WiredGrid || w <= 1000.0 || w <= StrandedWarnShare * (w + GenerationW)) return null;
            string power = w >= 1e9 ? $"{w / 1e9:0.#} GW" : w >= 1e6 ? $"{w / 1e6:0.#} MW" : $"{w / 1e3:0} kW";
            return $"Not connected: about {power} of generation reaches neither the colony nor any District. Wire those farms to the colony grid.";
        }

        /// <summary>Highest milestone reached so far (0–10; 10 is this planet's Type I target).</summary>
        public int MilestonesReached { get; private set; }

        void CheckMilestones()
        {
            int now = Kardashev.MilestoneFor(Kardashev.PlanetK(DayAveragePowerW, TypeITargetW));
            while (MilestonesReached < now)
            {
                MilestonesReached++;
                // Technology (D8): milestones raise how many robots a group can hold.
                Workforce.GroupCapacity = Math.Max(Workforce.GroupCapacity, RobotTech.GroupCapacity(MilestonesReached));
                MilestoneReached?.Invoke(MilestonesReached);
            }
            if (!targetReached && DayAveragePowerW >= TypeITargetW)
            {
                targetReached = true;
                TargetReached?.Invoke();
            }
        }
        public PowerHistory History { get; }

        Double3 SunAt(int tileId) => PlanetFrame.ToLocal(StarDirection, Sphere.Latitude(tileId), Sphere.Longitude(tileId));

        int PickBaseTile()
        {
            // Flat open ground (lowland, desert or a dry basin; tundra only if there is nothing else) closest to
            // 20° N, longitude 0: a sunny start, and under the star on a tidally locked planet.
            Vector3 goal = PlanetFrame.FromLatLon(20.0 * Math.PI / 180.0, 0.0);
            int best = 0, bestRank = 0;
            float bestDot = float.NegativeInfinity;
            for (int t = 0; t < Sphere.TileCount; t++)
            {
                int rank = Terrains.BaseSiteRank(surface.Terrain[t]);
                if (rank == 0 || rank < bestRank)
                    continue;
                float d = Vector3.Dot(Sphere.Centers[t], goal);
                if (rank > bestRank || d > bestDot) { bestRank = rank; bestDot = d; best = t; }
            }
            return best;
        }
    }
}
