using KardashevAscent.Simulation.Logistics;
using KardashevAscent.Simulation.Electrical;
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
        public SimulationState CaptureState()
        {
            var state = new SimulationState
            {
                PlanetId = PlanetId,
                TerrainSeed = TerrainSeed,
                Notebook = Notebook.Capture(),
                MilestonesReached = MilestonesReached,
                DayAveragePowerW = DayAveragePowerW,
                DayEnergyWh = dayEnergyWh,
                DayHours = dayHours,
                DayThinWh = dayThinWh, DayDeliveredWh = dayDeliveredWh, ThinLinesShare = ThinLinesShare, ThinLinesMeanW = ThinLinesMeanW, DayThinFlowW = dayThinFlowW, DayThinTilePlusOne = dayThinTile + 1, ThinLinesTilePlusOne = ThinLinesTile + 1,
                TileCount = TileCount,
                BaseTileId = BaseTileId,
                TimeHours = TimeHours,
                BatteryStoredWh = Grid.Battery.StoredWh,
                ColonyDemandW = Colony.DemandW,
                ColonyHoursSinceBrownout = Colony.HoursSinceBrownout,
                ColonyAverageGenerationW = Colony.AverageGenerationW,
                ColonyDayEnergyWh = Colony.DayEnergyWh,
                ColonyDayClockHours = Colony.DayClockHours,
                History = History.ToList(),
                HistoryGeneratedWh = History.TotalGeneratedWh,
                HistoryDemandWh = History.TotalDemandWh,
                HistoryServedWh = History.TotalServedWh,
                HistoryBuildWh = History.TotalBuildWh,
                HistoryBrownoutHours = History.BrownoutHours,
                HistoryHours = History.TotalHours,
                Workforce = Workforce.Capture(),
            };
            foreach (int tile in Deposits.Surveyed)
                state.SurveyedTiles.Add(tile);
            state.SurveyedTiles.Sort();
            foreach (var (tile, m, kg) in Deposits.Mined)
                state.Mined.Add(new MinedRecord { Tile = tile, Material = m, Kg = kg });
            state.Mined.Sort((x, y) => x.Tile != y.Tile ? x.Tile.CompareTo(y.Tile) : x.Material.CompareTo(y.Material));
            state.SurveyOrders.AddRange(orders.Survey);
            state.MeasuredParameters = Parameters.Capture();
            state.LatitudePuzzles.AddRange(latitudePuzzles);
            state.ParameterPuzzles.AddRange(parameterPuzzles);
            state.RoughParameters = Parameters.CaptureRough();
            state.SurveyPuzzles.AddRange(surveyPuzzles);
            state.HeldFindings.AddRange(heldFindings);
            state.RoughSurveys.AddRange(roughSurveys);
            state.RoughSurveys.Sort();
            foreach (var mo in measureOrders)
                state.MeasureOrders.Add(new MeasureOrderRecord { Parameter = mo.Parameter, Tile = mo.Tile });
            foreach (var mo in orders.Mining)
                state.MiningOrders.Add(new MiningOrderRecord { Tile = mo.Tile, Material = mo.Material, TargetKg = MiningTargetKg(mo.Tile, mo.Material), PausedAtTarget = IsMiningPausedAtTarget(mo.Tile, mo.Material) });
            foreach (Material m in Resources.Materials.All)
                if (Materials[m] > 0.0)
                    state.MaterialsKg.Add(new MaterialRecord { Material = m, Kg = Materials[m] });
            CaptureLogistics(state);
            CaptureHauls(state);
            CaptureWrecks(state);
            foreach (var kv in fieldWork)
                state.FieldWork.Add(new FieldWorkRecord { Kind = kv.Key.Kind, Tile = kv.Key.Tile, Slot = kv.Key.Slot, Hours = kv.Value });
            LegacyGraph();   // makes sure every line has its electrical id before they are written
            foreach (var kv in wireBook.ElectricalIds)
            {
                bool known = wireBook.CableState.TryGetValue(kv.Key, out var cs);
                state.ElectricalLinks.Add(new ElectricalLinkRecord { Tile = kv.Key.Tile, Slot = kv.Key.Slot, ConnectionId = kv.Value, Condition = known ? cs.Condition : 1.0, Open = known && cs.Open });
            }
            state.NextElectricalConnectionId = wireBook.NextElectricalId;
            CaptureCircuits(state);
            CaptureMeters(state);
            CaptureElectricalOrders(state);
            CaptureEvents(state);
            state.RobotsDestroyed = RobotsDestroyed;
            var guardKeys = new List<(int, int)>(lineProtection.Keys);
            guardKeys.Sort();
            foreach (var gk in guardKeys)
                state.LineProtections.Add(new LineProtectionRecord { TileA = gk.Item1, TileB = gk.Item2, Kind = (int)lineProtection[gk] });
            foreach (var w in wiredBuildings)
                state.WiredBuildings.Add(new SalvageOrderRecord { Tile = w.Tile, Slot = w.Slot });
            foreach (var salvage in salvageOrders)
                state.SalvageOrders.Add(new SalvageOrderRecord { Tile = salvage.Tile, Slot = salvage.Slot });
            foreach (var adjust in adjustOrders)
                state.AdjustOrders.Add(new AdjustOrderRecord { Tile = adjust.Tile, Slot = adjust.Slot, Tilt = adjust.Tilt, Azimuth = adjust.Azimuth });
            foreach (var kv in panels)
                state.Buildings.Add(new BuildingRecord { Tile = kv.Key.Tile, Slot = kv.Key.Slot, Type = floatingPanels.Contains(kv.Key) ? BuildingType.FloatingSolar : BuildingType.SolarPanel, Tilt = kv.Value.Tilt, Azimuth = kv.Value.Azimuth, AreaM2 = kv.Value.Area, PanelEfficiencyFactor = kv.Value.Eff });
            foreach (var b in batteries)
                state.Buildings.Add(new BuildingRecord { Tile = b.Tile, Slot = b.Slot, Type = BuildingType.Battery });
            foreach (var w in workshops)
                state.Buildings.Add(new BuildingRecord { Tile = w.Tile, Slot = w.Slot, Type = BuildingType.Workshop });
            foreach (var c in stations)
                state.Buildings.Add(new BuildingRecord { Tile = c.Tile, Slot = c.Slot, Type = BuildingType.ChargingStation });
            foreach (var c in relays)
                state.Buildings.Add(new BuildingRecord { Tile = c.Tile, Slot = c.Slot, Type = BuildingType.Relay });
            state.WiredGrid = WiredGrid;
            CaptureRecords(state);
            CaptureHeat(state);
            state.ContourRouting = ContourRouting;
            state.DiurnalTemperature = DiurnalTemperature;
            state.WeatherOn = WeatherEnabled;
            state.ChemistryOn = ChemistryEnabled;
            CaptureKnowledge(state);
            CaptureRescues(state);
            CaptureConverters(state);
            foreach (var c in wireBook.AcLines)
                state.Buildings.Add(new BuildingRecord { Tile = c.Tile, Slot = c.Slot, Type = BuildingType.AcLine, LinkTo = linkTargets.TryGetValue(c, out int acTo) ? acTo : -1, AcClass = wireBook.AcClass.TryGetValue(c, out int acCls) ? acCls : 0 });
            foreach (var c in highVoltageLines)
                state.Buildings.Add(new BuildingRecord { Tile = c.Tile, Slot = c.Slot, Type = BuildingType.HighVoltageLine, LinkTo = linkTargets.TryGetValue(c, out int hvTo) ? hvTo : -1 });
            foreach (var c in powerLines)
                state.Buildings.Add(new BuildingRecord { Tile = c.Tile, Slot = c.Slot, Type = BuildingType.PowerLine, LinkTo = linkTargets.TryGetValue(c, out int plTo) ? plTo : -1 });
            foreach (var c in barrages)
                state.Buildings.Add(new BuildingRecord { Tile = c.Tile, Slot = c.Slot, Type = BuildingType.TidalBarrage });
            foreach (var c in waveConverters)
                state.Buildings.Add(new BuildingRecord { Tile = c.Tile, Slot = c.Slot, Type = BuildingType.WaveConverter });
            foreach (var c in reactors)
                state.Buildings.Add(new BuildingRecord { Tile = c.Key.Tile, Slot = c.Key.Slot, Type = BuildingType.FissionReactor, ReactorUsedHours = c.Value });
            foreach (var c in windTurbines)
                state.Buildings.Add(new BuildingRecord { Tile = c.Tile, Slot = c.Slot, Type = BuildingType.WindTurbine });
            foreach (var c in tidalTurbines)
                state.Buildings.Add(new BuildingRecord { Tile = c.Tile, Slot = c.Slot, Type = BuildingType.TidalTurbine });
            foreach (var c in research.Stations)
                state.Buildings.Add(new BuildingRecord { Tile = c.Tile, Slot = c.Slot, Type = BuildingType.ResearchStation });
            foreach (var kv in refineryModules)
                state.Buildings.Add(new BuildingRecord { Tile = kv.Key.Tile, Slot = kv.Key.Slot, Type = kv.Value });
            CaptureStorage(state);
            SaveDistricts(state);
            SaveMassDrivers(state);
            SaveRectennas(state);
            SaveHydrogenStores(state);
            foreach (BuildingRecord r in state.Buildings)
                r.StandIns = StandInsAt(r.Tile, r.Slot);
            CaptureResearch(state);
            CapturePassages(state);
            CaptureRefining(state);
            CapturePlants(state);
            CaptureRules(state);
            foreach (ManufacturingJob j in jobs)
                state.Jobs.Add(new JobRecord
                {
                    Kind = j.Kind, RobotKind = j.RobotKind, SodiumBattery = j.SodiumBattery, AluminiumWiring = j.AluminiumWiring,
                    RobotId = j.RobotId, WreckId = j.WreckId, Module = j.Module, Output = j.Output, OutputKg = j.OutputKg, DoneHours = j.DoneHours,
                    Component = j.Component, OrderId = j.OrderId, Held = new List<ComponentKind>(j.Held),
                });
            state.ComponentStock = new List<int>(componentStock);
            anglePresets.Capture(state.AnglePresets, out int nextPresetId);
            state.NextAnglePresetId = nextPresetId;
            foreach (IndustrialReport report in IndustrialReports)
                state.IndustrialReports.Add(new IndustrialReport
                {
                    TimeHours = report.TimeHours,
                    Facility = report.Facility,
                    Blocker = report.Blocker,
                    Message = report.Message,
                });
            state.Buildings.Sort((a, b) => a.Tile != b.Tile ? a.Tile.CompareTo(b.Tile) : a.Slot.CompareTo(b.Slot));
            foreach (BuildingRecord r in state.Buildings)
                if (footprintMap.TryGetFootprint(r.Tile, r.Slot, out List<int> f))
                    for (int i = 1; i < f.Count; i++) r.Covered.Add(f[i]);
            int order = 0;
            var sites = new Dictionary<(int, int), (double Paid, double Work, int Order)>();
            foreach (var site in Build.Sites())
                sites[(site.Tile, site.Slot)] = (site.Share, site.WorkDone, order++);
            foreach (BuildingRecord r in state.Buildings)
                if (sites.TryGetValue((r.Tile, r.Slot), out var site))
                {
                    r.UnderConstruction = true;
                    r.PaidShare = site.Paid;
                    r.WorkDoneHours = site.Work;
                    r.QueueOrder = site.Order;
                }
            return state;
        }

        bool restoringState;

        public bool RestoreState(SimulationState state)
        {
            restoringState = true;
            try
            {
                bool ok = RestoreStateCore(state);
                MassBook.Clear();   // the book starts again from what a loaded game holds
                if (ok) { RestoreRecords(state); RestoreHeat(state); }
                return ok;
            }
            finally { restoringState = false; }
        }

        bool RestoreStateCore(SimulationState state)
        {
            if (state == null || state.TileCount != TileCount || state.BaseTileId != BaseTileId)
                return false;
            // Saves before version 3 have no planet id; they load on any planet with the same tiles.
            if (!string.IsNullOrEmpty(state.PlanetId) && state.PlanetId != PlanetId)
                return false;
            foreach (var key in new List<(int Tile, int Slot)>(panels.Keys))
                RemoveBuilding(key.Tile, key.Slot);
            foreach (var key in new List<(int Tile, int Slot)>(batteries))
                RemoveBuilding(key.Tile, key.Slot);
            foreach (var key in new List<(int Tile, int Slot)>(massDrivers.Keys))
                RemoveMassDriver(key.Tile, key.Slot);
            foreach (var key in new List<(int Tile, int Slot)>(rectennas.Keys))
                RemoveRectenna(key.Tile, key.Slot);
            foreach (var key in new List<(int Tile, int Slot)>(hydrogenStores.Keys))
                RemoveHydrogenStore(key.Tile, key.Slot);
            foreach (var key in new List<(int Tile, int Slot)>(districts.Keys))
                RemoveBuilding(key.Tile, key.Slot);
            foreach (var key in new List<(int Tile, int Slot)>(workshops))
                RemoveBuilding(key.Tile, key.Slot);
            foreach (var key in new List<(int Tile, int Slot)>(stations))
                RemoveBuilding(key.Tile, key.Slot);
            foreach (var key in new List<(int Tile, int Slot)>(relays))
                RemoveBuilding(key.Tile, key.Slot);
            foreach (var key in new List<(int Tile, int Slot)>(converterBuildings.Keys))
                RemoveBuilding(key.Tile, key.Slot);
            foreach (var key in new List<(int Tile, int Slot)>(wireBook.AcLines))
                RemoveBuilding(key.Tile, key.Slot);
            foreach (var key in new List<(int Tile, int Slot)>(highVoltageLines))
                RemoveBuilding(key.Tile, key.Slot);
            foreach (var key in new List<(int Tile, int Slot)>(powerLines))
                RemoveBuilding(key.Tile, key.Slot);
            foreach (var key in new List<(int Tile, int Slot)>(barrages))
                RemoveBuilding(key.Tile, key.Slot);
            foreach (var key in new List<(int Tile, int Slot)>(waveConverters))
                RemoveBuilding(key.Tile, key.Slot);
            foreach (var key in new List<(int Tile, int Slot)>(reactors.Keys))
                RemoveBuilding(key.Tile, key.Slot);
            foreach (var key in new List<(int Tile, int Slot)>(windTurbines))
                RemoveBuilding(key.Tile, key.Slot);
            foreach (var key in new List<(int Tile, int Slot)>(tidalTurbines))
                RemoveBuilding(key.Tile, key.Slot);
            foreach (var key in new List<(int Tile, int Slot)>(research.Stations))
                RemoveBuilding(key.Tile, key.Slot);
            foreach (var key in new List<(int Tile, int Slot)>(refineryModules.Keys))
                RemoveBuilding(key.Tile, key.Slot);
            foreach (var key in new List<(int Tile, int Slot)>(storageBuildings.Keys))
                RemoveBuilding(key.Tile, key.Slot);
            TimeHours = state.TimeHours;
            MilestonesReached = Math.Max(0, Math.Min(10, state.MilestonesReached));
            DayAveragePowerW = Math.Max(0.0, state.DayAveragePowerW);
            dayEnergyWh = Math.Max(0.0, state.DayEnergyWh);
            dayHours = Math.Max(0.0, state.DayHours);
            dayThinWh = Math.Max(0.0, state.DayThinWh); dayDeliveredWh = Math.Max(0.0, state.DayDeliveredWh); ThinLinesShare = Math.Max(0.0, Math.Min(1.0, state.ThinLinesShare)); ThinLinesMeanW = Math.Max(0.0, state.ThinLinesMeanW); dayThinFlowW = Math.Max(0.0, state.DayThinFlowW); dayThinTile = state.DayThinTilePlusOne - 1; ThinLinesTile = state.ThinLinesTilePlusOne - 1;   // an older save has none: the first whole day sets them
            targetReached = MilestonesReached >= 10;
            Notebook.Restore(state.Notebook);
            UpdateStar();
            // Version 26 builds from materials: an older site keeps the share of its old cost in parts already paid.
            restoringVersion = state.Version;
            pendingIslandBatteries = state.IslandBatteries;
            islandBatteries.Clear(); islandBatteryWh.Clear();
            Build.Reset();
            standIns.Clear();
            var sitesInOrder = new List<BuildingRecord>();
            foreach (var r in state.Buildings)
            {
                if (r.UnderConstruction) sitesInOrder.Add(r);
                else Restore(r, false);
            }
            sitesInOrder.Sort((a, b) => a.QueueOrder.CompareTo(b.QueueOrder));
            foreach (var r in sitesInOrder)
                Restore(r, true);
            Grid.Battery.SetStored(state.BatteryStoredWh);
            History.Restore(state.History, state.HistoryGeneratedWh, state.HistoryDemandWh, state.HistoryServedWh,
                            state.HistoryBuildWh, state.HistoryBrownoutHours, state.HistoryHours);
            Colony.Restore(state.ColonyDemandW, state.ColonyHoursSinceBrownout, state.ColonyAverageGenerationW, state.ColonyDayEnergyWh, state.ColonyDayClockHours);
            RestoreLaunched(state);
            Grid.DemandW = Colony.DemandW;
            DemandW = Colony.DemandW;
            IsDayAtBase = SunAt(BaseTileId).Up > 0.0;
            // Version 7 added robots; an older save starts with the one General robot at the base.
            if (state.Version < 7 || !Workforce.Restore(state.Workforce))
                Workforce.Reset(BaseTileId);
            Workforce.Network = Network;
            RefreshNetwork();   // the relays restored above start relaying; power follows the restored grid
            RefreshBarrageBlocks();   // finished barrages dam their tiles again
            WiredGrid = state.WiredGrid;
            WeatherEnabled = state.Version >= 56 && state.WeatherOn;
            ChemistryEnabled = state.Version >= 60 && state.ChemistryOn;
            RestoreKnowledge(state);
            RestoreRescues(state);
            DiurnalTemperature = state.Version >= 54 && state.DiurnalTemperature;
            ContourRouting = state.Version >= 53 && state.ContourRouting;   // an older save keeps time-only routes
            wiredBuildings.Clear();
            if (state.WiredBuildings != null)
                foreach (SalvageOrderRecord w in state.WiredBuildings) wiredBuildings.Add((w.Tile, w.Slot));
            RestoreCircuits(state);
            RestoreMeters(state);
            RestoreElectricalOrders(state);
            RestoreEvents(state);
            RobotsDestroyed = state.Version >= 79 ? state.RobotsDestroyed : 0;
            lineProtection.Clear();
            if (state.Version >= 47 && state.LineProtections != null)
                foreach (var r in state.LineProtections) lineProtection[(r.TileA, r.TileB)] = (ProtectionKind)r.Kind;
            wireBook.ElectricalIds.Clear();
            wireBook.CableState.Clear();
            wireBook.NextElectricalId = 1;
            legacyGraph = null;
            if (state.Version >= 43 && state.ElectricalLinks != null)
            {
                foreach (ElectricalLinkRecord l in state.ElectricalLinks)
                {
                    wireBook.ElectricalIds[(l.Tile, l.Slot)] = l.ConnectionId;
                    if (l.Condition < 1.0 || l.Open) wireBook.CableState[(l.Tile, l.Slot)] = (l.Condition, l.Open);
                }
                wireBook.NextElectricalId = Math.Max(state.NextElectricalConnectionId, 1);
                foreach (int id in wireBook.ElectricalIds.Values) wireBook.NextElectricalId = Math.Max(wireBook.NextElectricalId, id + 1);
            }
            // An older save has no ids: the first graph build gives them out in tile order.
            if (state.Version < 37)
                WireAllBuildings();   // before building wires, every building counted
            wiringStamp = double.NaN;
            flowDirty = true;
            adjustOrders.Clear();
            if (state.AdjustOrders != null)   // version 17
                foreach (AdjustOrderRecord o in state.AdjustOrders)
                    if (panels.ContainsKey((o.Tile, o.Slot)))
                        adjustOrders.Add((o.Tile, o.Slot, o.Tilt, o.Azimuth));
            salvageOrders.Clear();
            if (state.SalvageOrders != null)
                foreach (SalvageOrderRecord o in state.SalvageOrders)
                    if (GetBuilding(o.Tile, o.Slot) != BuildingType.None && !Build.IsQueued(o.Tile, o.Slot) && !salvageOrders.Contains((o.Tile, o.Slot)))
                        salvageOrders.Add((o.Tile, o.Slot));
            // Version 9 added resources; older saves start with nothing surveyed or mined.
            Deposits.SetSurveyed(state.SurveyedTiles);
            var mined = new List<(int, Material, double)>();
            if (state.Mined != null)
                foreach (MinedRecord r in state.Mined)
                    if (r != null) mined.Add((r.Tile, r.Material, r.Kg));
            Deposits.SetMined(mined);
            Materials.Clear();
            inventories.ClearExcept(PlaceId.Depot(BaseTileId));
            orders.Clear();
            fieldWork.Clear();
            Parameters.Restore(state.MeasuredParameters);   // version 18
            Parameters.RestoreRough(state.RoughParameters);   // version 20
            surveyPuzzles.Clear();
            heldFindings.Clear();
            if (state.HeldFindings != null)   // version 25
                foreach (HeldFinding f in state.HeldFindings)
                    if (f != null && f.Tile >= 0 && f.Tile < TileCount)
                        heldFindings.Add(f);
            roughSurveys.Clear();
            if (state.SurveyPuzzles != null)   // version 21
                foreach (SurveyPuzzle p in state.SurveyPuzzles)
                    if (p != null && p.Tile >= 0 && p.Tile < TileCount && !Deposits.IsSurveyed(p.Tile))
                    {
                        p.Solved ??= new List<int>();        // before version 30: nothing worked out one at a time yet
                        p.RoughSolved ??= new List<int>();
                        surveyPuzzles.Add(p);
                    }
            if (state.RoughSurveys != null)
                foreach (int tile in state.RoughSurveys)
                    if (Deposits.IsSurveyed(tile))
                        roughSurveys.Add(tile);
            parameterPuzzles.Clear();
            if (state.ParameterPuzzles != null)
                foreach (ParameterPuzzle p in state.ParameterPuzzles)
                    if (p != null && p.Tile >= 0 && p.Tile < TileCount)
                        parameterPuzzles.Add(p);
            latitudePuzzles.Clear();
            if (state.LatitudePuzzles != null)   // version 19
                foreach (LatitudePuzzle p in state.LatitudePuzzles)
                    if (p != null && p.Tile >= 0 && p.Tile < TileCount)
                        latitudePuzzles.Add(p);
            RestoreResearch(state);
            RestorePassages(state);
            RestoreRefining(state);
            RestorePlants(state);
            RestoreRules(state);
            measureOrders.Clear();
            if (state.MeasureOrders != null)
                foreach (MeasureOrderRecord mo in state.MeasureOrders)
                    if (mo.Tile >= 0 && mo.Tile < TileCount && !Parameters.IsMeasured(mo.Parameter) && !IsMeasureOrdered(mo.Parameter))
                        measureOrders.Add((mo.Parameter, mo.Tile));
            if (state.MaterialsKg != null)
                foreach (MaterialRecord m in state.MaterialsKg)
                    Materials.Set(m.Material, m.Kg);
            RestoreLogistics(state);
            RestoreHauls(state);
            RestoreWrecks(state);
            // Before version 26 the colony built from parts; it gets the lander's cargo of materials instead (game rule).
            if (state.Version < 26)
                foreach (var (m, kg) in BuildCosts.LanderCargo.Items())
                    if (m != Material.Aluminium) Materials.Add(m, kg);   // the aluminium of 2026-11-26 is not granted to old saves
            if (state.SurveyOrders != null)
                foreach (int tile in state.SurveyOrders)
                    if (tile >= 0 && tile < TileCount && !Deposits.IsSurveyed(tile) && !orders.HasSurvey(tile))
                        orders.AddSurvey(tile);
            miningTargets.Clear();
            if (state.MiningOrders != null)
                foreach (MiningOrderRecord o in state.MiningOrders)
                    if (o.Tile >= 0 && o.Tile < TileCount && Deposits.IsKnown(o.Tile, o.Material) && Deposits.GradeOf(o.Tile, o.Material) > 0.0
                        && !Deposits.IsExhausted(o.Tile, o.Material)
                        && !orders.HasMining(o.Tile, o.Material))
                    {
                        orders.AddMining(o.Tile, o.Material);
                        if (o.TargetKg > 0.0) miningTargets[(o.Tile, o.Material)] = (o.TargetKg, o.PausedAtTarget);
                    }
            if (state.FieldWork != null)
                foreach (FieldWorkRecord f in state.FieldWork)
                    fieldWork[new WorkTask(f.Kind, f.Tile, f.Slot)] = Math.Max(0.0, f.Hours);
            // Version 10 added the Workshop's jobs; older saves have none.
            jobs.Clear();
            if (state.Jobs != null)
                foreach (JobRecord jr in state.Jobs)
                {
                    var j = new ManufacturingJob
                    {
                        Kind = jr.Kind, RobotKind = jr.RobotKind, SodiumBattery = jr.SodiumBattery, AluminiumWiring = jr.AluminiumWiring,
                        RobotId = jr.RobotId, WreckId = jr.WreckId, Module = jr.Module, Output = jr.Output, OutputKg = jr.OutputKg, DoneHours = Math.Max(0.0, jr.DoneHours),
                        Component = jr.Component, OrderId = jr.OrderId, Held = jr.Held != null ? new List<ComponentKind>(jr.Held) : new List<ComponentKind>(),
                    };
                    j.Recipe = RecipeOf(j);
                    if (j.Kind == JobKind.Refine)
                    {
                        // Before version 34 the Workshop refined; refining now runs in refinery modules: give the rock back.
                        foreach (var (m, kg) in j.Recipe.Inputs) Materials.Add(m, kg);
                        continue;
                    }
                    jobs.Add(j);
                }
            // Version 70: the parts in stock; an older save has none. Order numbers go on from the highest one saved.
            componentStock = new int[Enum.GetValues(typeof(ComponentKind)).Length];
            if (state.ComponentStock != null)
                for (int c = 0; c < Math.Min(componentStock.Length, state.ComponentStock.Count); c++) componentStock[c] = Math.Max(0, state.ComponentStock[c]);
            lastRobotOrderId = 0;
            foreach (ManufacturingJob qj in jobs) lastRobotOrderId = Math.Max(lastRobotOrderId, qj.OrderId);
            industrialReports.Restore(state.IndustrialReports);
            anglePresets.Restore(state.AnglePresets, state.NextAnglePresetId);
            Workforce.GroupCapacity = Math.Max(Workforce.GroupCapacity, RobotTech.GroupCapacity(MilestonesReached));
            Workforce.Movement = CurrentMovement();
            Workforce.Milestones = MilestonesReached;
            Workforce.NowHours = TimeHours;
            Workforce.Assign(OpenTasks(), Needs());
            GenerationW = ComputeGeneration() + RtgW;
            return true;
        }

        int restoringVersion = SimulationState.CurrentVersion;
        System.Collections.Generic.List<IslandBatteryRecord> pendingIslandBatteries;

        /// <summary>Work saved for a site (version 27), or null for an older save (work as far as its materials).</summary>
        double? WorkOf(BuildingRecord r) => restoringVersion >= 27 ? r.WorkDoneHours : (double?)null;

        /// <summary>Share of a saved site already paid: saved as a share since version 26, as parts (Wh) before.</summary>
        double PaidShareOf(BuildingRecord r, double areaM2)
        {
            if (restoringVersion >= 26)
                return r.PaidShare;
            double cost = LegacyCostWh(r.Type, areaM2);
            return cost > 0.0 ? Math.Max(0.0, Math.Min(1.0, r.PaidWh / cost)) : 0.0;
        }

        void Restore(BuildingRecord r, bool site)
        {
            // Its stand-ins (version 31; older saves: none).
            if (r.StandIns != StandIn.None) standIns[(r.Tile, r.Slot)] = r.StandIns;
            if (r.Type == BuildingType.SolarPanel || r.Type == BuildingType.FloatingSolar)
            {
                bool floating = r.Type == BuildingType.FloatingSolar;
                if (!CanRestorePanel(r.Tile, r.Slot, r.Tilt, r.Azimuth, floating))
                    return;
                if (floating) floatingPanels.Add((r.Tile, r.Slot));
                // Saves before version 5 have no area: their panels are base panel fields.
                double area = r.AreaM2 > 0.0 ? r.AreaM2 : PanelAreaM2;
                if (site) Build.RestoreSite(r.Tile, r.Slot, WithStandIns(PanelCost(area).Times(floating ? FloatingCostFactor : 1.0), r.Tile, r.Slot), PaidShareOf(r, area), WorkOf(r),
                                           BuildTimes.Hours(floating ? BuildingType.FloatingSolar : BuildingType.SolarPanel, area));
                // Saves before version 85 have no cell efficiency: every tier had the base cells.
                AddPanel(r.Tile, r.Slot, r.Tilt, r.Azimuth, area, r.PanelEfficiencyFactor > 0.0 ? r.PanelEfficiencyFactor : 1.0);
            }
            else if (r.Type == BuildingType.ChargingStation)
            {
                if (r.Tile < 0 || r.Tile >= TileCount || r.Slot < 0 || r.Slot >= SlotCount(r.Tile) || GetBuilding(r.Tile, r.Slot) != BuildingType.None)
                    return;
                if (site) Build.RestoreSite(r.Tile, r.Slot, WithStandIns(BuildBill(BuildingType.ChargingStation), r.Tile, r.Slot), PaidShareOf(r, 0.0), WorkOf(r), BuildTimes.Hours(BuildingType.ChargingStation));
                stations.Add((r.Tile, r.Slot));
            }
            else if (IsStorage(r.Type))
            {
                if (r.Tile < 0 || r.Tile >= TileCount || r.Slot < 0 || r.Slot >= SlotCount(r.Tile) || GetBuilding(r.Tile, r.Slot) != BuildingType.None)
                    return;
                if (site) Build.RestoreSite(r.Tile, r.Slot, WithStandIns(BuildBill(r.Type), r.Tile, r.Slot), PaidShareOf(r, 0.0), WorkOf(r), BuildTimes.Hours(r.Type));
                storageBuildings[(r.Tile, r.Slot)] = r.Type;
            }
            else if (IsRefinery(r.Type))
            {
                if (r.Tile < 0 || r.Tile >= TileCount || r.Slot < 0 || r.Slot >= SlotCount(r.Tile) || GetBuilding(r.Tile, r.Slot) != BuildingType.None)
                    return;
                if (site) Build.RestoreSite(r.Tile, r.Slot, WithStandIns(BuildBill(r.Type), r.Tile, r.Slot), PaidShareOf(r, 0.0), WorkOf(r), BuildTimes.Hours(r.Type));
                refineryModules[(r.Tile, r.Slot)] = r.Type;
            }
            else if (r.Type == BuildingType.ResearchStation)
            {
                if (r.Tile < 0 || r.Tile >= TileCount || r.Slot < 0 || r.Slot >= SlotCount(r.Tile) || GetBuilding(r.Tile, r.Slot) != BuildingType.None)
                    return;
                if (site) Build.RestoreSite(r.Tile, r.Slot, WithStandIns(BuildBill(BuildingType.ResearchStation), r.Tile, r.Slot), PaidShareOf(r, 0.0), WorkOf(r), BuildTimes.Hours(BuildingType.ResearchStation));
                research.Stations.Add((r.Tile, r.Slot));
            }
            else if (IsConverter(r.Type))
            {
                if (r.Tile < 0 || r.Tile >= TileCount || r.Slot < 0 || r.Slot >= SlotCount(r.Tile) || GetBuilding(r.Tile, r.Slot) != BuildingType.None)
                    return;
                if (site) Build.RestoreSite(r.Tile, r.Slot, WithStandIns(BuildBill(r.Type), r.Tile, r.Slot), PaidShareOf(r, 0.0), WorkOf(r), BuildTimes.Hours(r.Type));
                converterBuildings[(r.Tile, r.Slot)] = r.Type;
            }
            else if (r.Type == BuildingType.AcLine)
            {
                if (r.Tile < 0 || r.Tile >= TileCount || r.Slot < 0 || r.Slot >= SlotCount(r.Tile) || GetBuilding(r.Tile, r.Slot) != BuildingType.None)
                    return;
                if (site) Build.RestoreSite(r.Tile, r.Slot, WithStandIns(BuildBill(BuildingType.AcLine), r.Tile, r.Slot), PaidShareOf(r, 0.0), WorkOf(r), BuildTimes.Hours(BuildingType.AcLine));
                wireBook.AcLines.Add((r.Tile, r.Slot));
                wireBook.AcClass[(r.Tile, r.Slot)] = r.AcClass == VoltageLadder.Ac33k ? VoltageLadder.Ac33k : VoltageLadder.Ac500k;
                linkTargets[(r.Tile, r.Slot)] = r.LinkTo;
            }
            else if (r.Type == BuildingType.HighVoltageLine)
            {
                if (r.Tile < 0 || r.Tile >= TileCount || r.Slot < 0 || r.Slot >= SlotCount(r.Tile) || GetBuilding(r.Tile, r.Slot) != BuildingType.None)
                    return;
                if (site) Build.RestoreSite(r.Tile, r.Slot, WithStandIns(BuildBill(BuildingType.HighVoltageLine), r.Tile, r.Slot), PaidShareOf(r, 0.0), WorkOf(r), BuildTimes.Hours(BuildingType.HighVoltageLine));
                highVoltageLines.Add((r.Tile, r.Slot));
                linkTargets[(r.Tile, r.Slot)] = r.LinkTo;
            }
            else if (r.Type == BuildingType.PowerLine)
            {
                if (r.Tile < 0 || r.Tile >= TileCount || r.Slot < 0 || r.Slot >= SlotCount(r.Tile) || GetBuilding(r.Tile, r.Slot) != BuildingType.None)
                    return;
                if (site) Build.RestoreSite(r.Tile, r.Slot, WithStandIns(BuildBill(BuildingType.PowerLine), r.Tile, r.Slot), PaidShareOf(r, 0.0), WorkOf(r), BuildTimes.Hours(BuildingType.PowerLine));
                powerLines.Add((r.Tile, r.Slot));
                linkTargets[(r.Tile, r.Slot)] = r.LinkTo;
            }
            else if (r.Type == BuildingType.TidalBarrage)
            {
                if (r.Tile < 0 || r.Tile >= TileCount || r.Slot < 0 || r.Slot >= SlotCount(r.Tile) || GetBuilding(r.Tile, r.Slot) != BuildingType.None)
                    return;
                if (site) Build.RestoreSite(r.Tile, r.Slot, WithStandIns(BuildBill(BuildingType.TidalBarrage), r.Tile, r.Slot), PaidShareOf(r, 0.0), WorkOf(r), BuildTimes.Hours(BuildingType.TidalBarrage));
                barrages.Add((r.Tile, r.Slot));
            }
            else if (r.Type == BuildingType.FissionReactor)
            {
                if (r.Tile < 0 || r.Tile >= TileCount || r.Slot < 0 || r.Slot >= SlotCount(r.Tile) || GetBuilding(r.Tile, r.Slot) != BuildingType.None)
                    return;
                if (site) Build.RestoreSite(r.Tile, r.Slot, WithStandIns(BuildBill(BuildingType.FissionReactor), r.Tile, r.Slot), PaidShareOf(r, 0.0), WorkOf(r), BuildTimes.Hours(BuildingType.FissionReactor));
                reactors[(r.Tile, r.Slot)] = Math.Max(0.0, Math.Min(CoreLifeHours, r.ReactorUsedHours));
            }
            else if (r.Type == BuildingType.WindTurbine)
            {
                if (r.Tile < 0 || r.Tile >= TileCount || r.Slot < 0 || r.Slot >= SlotCount(r.Tile) || GetBuilding(r.Tile, r.Slot) != BuildingType.None)
                    return;
                if (site) Build.RestoreSite(r.Tile, r.Slot, WithStandIns(BuildBill(BuildingType.WindTurbine), r.Tile, r.Slot), PaidShareOf(r, 0.0), WorkOf(r), BuildTimes.Hours(BuildingType.WindTurbine));
                windTurbines.Add((r.Tile, r.Slot));
            }
            else if (r.Type == BuildingType.WaveConverter)
            {
                if (r.Tile < 0 || r.Tile >= TileCount || r.Slot < 0 || r.Slot >= SlotCount(r.Tile) || GetBuilding(r.Tile, r.Slot) != BuildingType.None)
                    return;
                if (site) Build.RestoreSite(r.Tile, r.Slot, WithStandIns(BuildBill(BuildingType.WaveConverter), r.Tile, r.Slot), PaidShareOf(r, 0.0), WorkOf(r), BuildTimes.Hours(BuildingType.WaveConverter));
                waveConverters.Add((r.Tile, r.Slot));
            }
            else if (r.Type == BuildingType.TidalTurbine)
            {
                if (r.Tile < 0 || r.Tile >= TileCount || r.Slot < 0 || r.Slot >= SlotCount(r.Tile) || GetBuilding(r.Tile, r.Slot) != BuildingType.None)
                    return;
                if (site) Build.RestoreSite(r.Tile, r.Slot, WithStandIns(BuildBill(BuildingType.TidalTurbine), r.Tile, r.Slot), PaidShareOf(r, 0.0), WorkOf(r), BuildTimes.Hours(BuildingType.TidalTurbine));
                tidalTurbines.Add((r.Tile, r.Slot));
            }
            else if (r.Type == BuildingType.District || r.Type == BuildingType.Metropolis)
                RestoreDistrict(r, site);
            else if (r.Type == BuildingType.MassDriver)
                RestoreMassDriver(r, site);
            else if (r.Type == BuildingType.Rectenna)
                RestoreRectenna(r, site);
            else if (r.Type == BuildingType.HydrogenStore)
                RestoreHydrogenStore(r, site);
            else if (r.Type == BuildingType.Relay)
            {
                if (r.Tile < 0 || r.Tile >= TileCount || r.Slot < 0 || r.Slot >= SlotCount(r.Tile) || GetBuilding(r.Tile, r.Slot) != BuildingType.None)
                    return;
                if (site) Build.RestoreSite(r.Tile, r.Slot, WithStandIns(BuildBill(BuildingType.Relay), r.Tile, r.Slot), PaidShareOf(r, 0.0), WorkOf(r), BuildTimes.Hours(BuildingType.Relay));
                relays.Add((r.Tile, r.Slot));
            }
            else if (r.Type == BuildingType.Workshop)
            {
                if (r.Tile < 0 || r.Tile >= TileCount || r.Slot < 0 || r.Slot >= SlotCount(r.Tile) || GetBuilding(r.Tile, r.Slot) != BuildingType.None)
                    return;
                if (site) Build.RestoreSite(r.Tile, r.Slot, WithStandIns(BuildBill(BuildingType.Workshop), r.Tile, r.Slot), PaidShareOf(r, 0.0), WorkOf(r), BuildTimes.Hours(BuildingType.Workshop));
                workshops.Add((r.Tile, r.Slot));
            }
            else if (r.Type == BuildingType.Battery)
            {
                if (r.Tile < 0 || r.Tile >= TileCount || r.Slot < 0 || r.Slot >= SlotCount(r.Tile) || GetBuilding(r.Tile, r.Slot) != BuildingType.None)
                    return;
                if (site) Build.RestoreSite(r.Tile, r.Slot, WithStandIns(BuildBill(BuildingType.Battery), r.Tile, r.Slot), PaidShareOf(r, 0.0), WorkOf(r), BuildTimes.Hours(BuildingType.Battery));
                else if (restoringVersion >= 68 && pendingIslandBatteries != null && pendingIslandBatteries.Exists(b => b.Tile == r.Tile && b.Slot == r.Slot)) { islandBatteries.Add((r.Tile, r.Slot)); islandBatteryWh[(r.Tile, r.Slot)] = pendingIslandBatteries.Find(b => b.Tile == r.Tile && b.Slot == r.Slot).StoredWh; }
                else Grid.Battery.AddCapacity(BatteryUnitWh);
                AddBattery(r.Tile, r.Slot);
            }
            // Its footprint, as saved (version 16); older saves: one slot each.
            if (GetBuildingAt(r.Tile, r.Slot) != BuildingType.None && r.Covered != null && r.Covered.Count > 0)
            {
                var f = new List<int> { r.Slot };
                foreach (int s in r.Covered)
                    if (s >= 0 && s < SlotCount(r.Tile) && GetBuilding(r.Tile, s) == BuildingType.None) f.Add(s);
                Occupy(r.Tile, f);
            }
        }
    }
}
