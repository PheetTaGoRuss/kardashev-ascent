using System;
using System.Collections.Generic;
using KardashevAscent.Simulation.Energy;
using KardashevAscent.Simulation.Resources;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>
    /// Water W1, the hydrogen store (director 2026-12-09, docs/design/water.md). One building with an electrolyser, a fuel cell and a tank. It stores energy for weeks:
    /// a Mars dust storm, a polar winter, a tidally locked night side.
    /// <list type="bullet">
    /// <item>It charges only from what the battery leaves of the spare power, before the Mass Drivers take theirs. It discharges only what the battery cannot cover.
    /// Stores are dispatched by round-trip efficiency, highest first: batteries about 90 %, hydrogen about 30 %.</item>
    /// <item>Electrolysis takes 55 kWh per kg of H₂ [src: US DOE HFTO, technical targets for PEM electrolysis, 2022 status] and 8.94 kg of water (2 H₂O → 2 H₂ + O₂, molar masses).
    /// Water from stock is taken to be ice: melting it adds 334 kJ/kg [src: CRC Handbook]. A shore tile pumps sea water, and desalination (about 3.5 kWh/m³,
    /// Elimelech and Phillip 2011, Science 333:712) is under 0.1 % and left out.</item>
    /// <item>The fuel cell gives back 50 % of hydrogen's lower heating value, 33.3 kWh/kg [src: US DOE HFTO, hydrogen properties], so about 16.7 kWh/kg.
    /// That is a round trip near 30 % [src: IEA, The Future of Hydrogen, 2019]. Its water goes back to the tile's stock [assumption: condensed, all of it].</item>
    /// <item>Oxygen: on an oxygen air it is vented when charging and drawn from the air when discharging. Otherwise (Mars) it is kept in the tile's gas tanks,
    /// 7.94 kg per kg of H₂. With no tank room the store cannot charge, and with no stored oxygen it cannot discharge.</item>
    /// <item>K counts the energy the store turns to heat, at the moment it charges (like the battery's losses). What the fuel cell gives back counts as served load.</item>
    /// <item>[assumption] Like the battery bank, the stores sit on the colony grid: their power does not pass the line limits.</item>
    /// </list>
    /// </summary>
    public sealed partial class PlanetSimulation
    {
        /// <summary>Electrolyser rating, W [rule, TBD].</summary>
        public const double HydrogenElectrolyserW = 10e6;
        /// <summary>Fuel cell rating, W [rule, TBD].</summary>
        public const double HydrogenFuelCellW = 5e6;
        /// <summary>Tank, kg of H₂ [rule, TBD]: about 330 MWh back.</summary>
        public const double HydrogenTankKg = 20_000.0;
        /// <summary>Electricity per kg of H₂ made, Wh: a PEM system [src: US DOE HFTO, PEM electrolysis targets, 2022 status 55 kWh/kg].</summary>
        public const double ElectrolysisWhPerKgH2 = 55_000.0;
        /// <summary>Lower heating value of hydrogen, Wh/kg [src: US DOE HFTO, hydrogen properties: 120 MJ/kg = 33.3 kWh/kg].</summary>
        public const double HydrogenLhvWhPerKg = 33_300.0;
        /// <summary>Fuel cell electric efficiency on the lower heating value [rule, TBD; PEM stacks run about 50-60 %].</summary>
        public const double FuelCellEfficiency = 0.5;
        /// <summary>Electricity back per kg of H₂, Wh.</summary>
        public const double FuelCellWhPerKgH2 = HydrogenLhvWhPerKg * FuelCellEfficiency;
        /// <summary>Water per kg of H₂, kg: 18.015 / 2.016.</summary>
        public const double WaterKgPerKgH2 = 18.015 / 2.016;
        /// <summary>Oxygen per kg of H₂, kg: 15.999 / 2.016.</summary>
        public const double OxygenKgPerKgH2 = 15.999 / 2.016;
        /// <summary>Melting the ice for a kg of H₂, Wh: 334 kJ/kg of water [src: CRC Handbook, enthalpy of fusion].</summary>
        public const double IceMeltWhPerKgH2 = 334e3 / 3600.0 * WaterKgPerKgH2;

        sealed class HydrogenTank { public double Kg, ChargeW, DischargeW, HeatW; }

        readonly Dictionary<(int Tile, int Slot), HydrogenTank> hydrogenStores = new Dictionary<(int Tile, int Slot), HydrogenTank>();
        HydrogenBank hydrogenBank;

        /// <summary>Energy the hydrogen stores turned to heat over the last step, W (counted in K, like the battery's losses).</summary>
        public double HydrogenLossW { get; private set; }

        /// <summary>True when the air has oxygen for the fuel cells (and takes the electrolysers' oxygen).</summary>
        public bool AirHasOxygen => OxygenFraction > 0.0;

        public bool PlaceHydrogenStore(int tileId, int slot)
        {
            if (!CanPlace(BuildingType.HydrogenStore, tileId, slot) || KnowledgeBlocker(BuildingType.HydrogenStore) != null)
                return false;
            StartSite(tileId, slot, BuildBill(BuildingType.HydrogenStore), BuildTimes.Hours(BuildingType.HydrogenStore));
            hydrogenStores[(tileId, slot)] = new HydrogenTank();
            Occupy(tileId, FootprintFor(BuildingType.HydrogenStore, tileId, slot));
            Settle((tileId, slot));
            return true;
        }

        public IEnumerable<(int Tile, int Slot)> HydrogenStores() => hydrogenStores.Keys;

        /// <summary>One store now: H₂ held, power taken and given over the last step, and hours it could run at full output.</summary>
        public (double Kg, double ChargeW, double DischargeW, double HoursAtFullOutput) HydrogenStoreInfo(int tileId, int slot) =>
            hydrogenStores.TryGetValue((tileId, slot), out HydrogenTank t) ? (t.Kg, t.ChargeW, t.DischargeW, t.Kg * FuelCellWhPerKgH2 / HydrogenFuelCellW) : (0.0, 0.0, 0.0, 0.0);

        /// <summary>H₂ held in every store, kg.</summary>
        public double HydrogenStoredKg { get { double kg = 0.0; foreach (var t in hydrogenStores.Values) kg += t.Kg; return kg; } }

        /// <summary>True when the tile is on a liquid sea's shore: the store pumps sea water and never runs short.</summary>
        public bool SeaWaterAt(int tileId) => Deposits != null && Deposits.IsEndless(tileId, Material.Water);

        /// <summary>Why a store here could not charge now, or null: no water, or (with no oxygen in the air) no gas tank room for the oxygen.</summary>
        public string HydrogenStoreWarning(int tileId)
        {
            if (!SeaWaterAt(tileId) && StockAt(tileId)[Material.Water] < WaterKgPerKgH2) return "No water here: haul ice to this tile, or build on a sea shore.";
            if (!AirHasOxygen && RoomAt(tileId, Material.Oxygen) < OxygenKgPerKgH2) return "The air has no oxygen: build gas tanks here to keep the electrolysers' oxygen for the fuel cells.";
            return null;
        }

        bool HydrogenWorks((int Tile, int Slot) key) =>
            !(Build.QueueCount > 0 && Build.IsQueued(key.Tile, key.Slot)) && WiredOrOff(key) && IsPowered(key.Tile);

        bool RemoveHydrogenStore(int tileId, int slot)
        {
            if (!hydrogenStores.ContainsKey((tileId, slot))) return false;
            Dismantle(tileId, slot, BuildingType.HydrogenStore);
            hydrogenStores.Remove((tileId, slot));
            Vacate(tileId, slot);
            return true;
        }

        /// <summary>The grid's second store, or null with no stores (set before each grid step).</summary>
        IGridStore HydrogenBackup()
        {
            foreach (var t in hydrogenStores.Values) { t.ChargeW = t.DischargeW = t.HeatW = 0.0; }
            HydrogenLossW = 0.0;
            if (hydrogenStores.Count == 0) return null;
            return hydrogenBank ??= new HydrogenBank(this);
        }

        List<(int Tile, int Slot)> SortedHydrogenKeys()
        {
            var keys = new List<(int Tile, int Slot)>(hydrogenStores.Keys);
            keys.Sort();
            return keys;
        }

        internal double ChargeHydrogen(double surplusW, double hours)
        {
            double left = surplusW, used = 0.0;
            foreach (var key in SortedHydrogenKeys())
            {
                if (left <= 0.0) break;
                HydrogenTank t = hydrogenStores[key];
                if (!HydrogenWorks(key) || t.Kg >= HydrogenTankKg) continue;
                bool sea = SeaWaterAt(key.Tile);
                double whPerKg = ElectrolysisWhPerKgH2 + (sea ? 0.0 : IceMeltWhPerKgH2);
                double kg = Math.Min(Math.Min(HydrogenElectrolyserW, left) * hours / whPerKg, HydrogenTankKg - t.Kg);
                MaterialStock stock = StockAt(key.Tile);
                if (!sea) kg = Math.Min(kg, stock[Material.Water] / WaterKgPerKgH2);
                if (!AirHasOxygen) kg = Math.Min(kg, RoomAt(key.Tile, Material.Oxygen) / OxygenKgPerKgH2);
                if (kg <= 1e-12) continue;
                if (!sea) using (stock.Because(MassReason.PlantIn)) stock.Take(Material.Water, kg * WaterKgPerKgH2);
                if (!AirHasOxygen) using (stock.Because(MassReason.PlantOut)) stock.Add(Material.Oxygen, kg * OxygenKgPerKgH2);
                t.Kg += kg;
                double w = kg * whPerKg / hours;
                t.ChargeW += w;
                t.HeatW += w * (1.0 - HydrogenLhvWhPerKg / whPerKg);   // the electrolyser's heat; the fuel cell's comes when it runs
                HydrogenLossW += w * (1.0 - FuelCellWhPerKgH2 / whPerKg);   // K: what will not come back as electricity
                left -= w;
                used += w;
            }
            return used;
        }

        internal double DischargeHydrogen(double needW, double hours)
        {
            double left = needW, given = 0.0;
            foreach (var key in SortedHydrogenKeys())
            {
                if (left <= 0.0) break;
                HydrogenTank t = hydrogenStores[key];
                if (!HydrogenWorks(key) || t.Kg <= 0.0) continue;
                double kg = Math.Min(Math.Min(HydrogenFuelCellW, left) * hours / FuelCellWhPerKgH2, t.Kg);
                MaterialStock stock = StockAt(key.Tile);
                if (!AirHasOxygen) kg = Math.Min(kg, stock[Material.Oxygen] / OxygenKgPerKgH2);
                if (kg <= 1e-12) continue;
                if (!AirHasOxygen) using (stock.Because(MassReason.PlantIn)) stock.Take(Material.Oxygen, kg * OxygenKgPerKgH2);
                using (stock.Because(MassReason.PlantOut)) stock.Add(Material.Water, kg * WaterKgPerKgH2);
                t.Kg = Math.Max(0.0, t.Kg - kg);
                double w = kg * FuelCellWhPerKgH2 / hours;
                t.DischargeW += w;
                t.HeatW += w * (HydrogenLhvWhPerKg / FuelCellWhPerKgH2 - 1.0);
                left -= w;
                given += w;
            }
            return given;
        }

        /// <summary>The stores as one second store behind the battery.</summary>
        sealed class HydrogenBank : IGridStore
        {
            readonly PlanetSimulation sim;
            public HydrogenBank(PlanetSimulation sim) { this.sim = sim; }
            public double Charge(double surplusW, double hours) => sim.ChargeHydrogen(surplusW, hours);
            public double Discharge(double needW, double hours) => sim.DischargeHydrogen(needW, hours);
        }

        /// <summary>The hydrogen stores as a source: their output is what their fuel cells gave over the last step.</summary>
        sealed class HydrogenSource : IEnergySource
        {
            readonly PlanetSimulation sim;
            public HydrogenSource(PlanetSimulation sim) { this.sim = sim; }
            public string Id => "hydrogen";
            public EnergySourceKind Kind => EnergySourceKind.Hydrogen;
            public double OutputW(int tileId)
            {
                double w = 0.0;
                foreach (var kv in sim.hydrogenStores) if (kv.Key.Tile == tileId) w += kv.Value.DischargeW;
                return w;
            }
            public EnergySourceState State => new EnergySourceState(sim.hydrogenStores.Count, sim.Grid.Last.BackupDischargeW,
                sim.HydrogenStoredKg * FuelCellWhPerKgH2, sim.hydrogenStores.Count * HydrogenTankKg * FuelCellWhPerKgH2);
        }

        /// <summary>Tests: set a tile's stock of one material.</summary>
        internal void SetStockForTests(int tileId, Material m, double kg) { using (StockAt(tileId).Because(MassReason.Debug)) StockAt(tileId).Set(m, kg); }

        // ---- saves ----

        void SaveHydrogenStores(SimulationState state)
        {
            foreach (var kv in hydrogenStores)
                state.Buildings.Add(new BuildingRecord { Tile = kv.Key.Tile, Slot = kv.Key.Slot, Type = BuildingType.HydrogenStore, HydrogenKg = kv.Value.Kg });
        }

        void RestoreHydrogenStore(BuildingRecord r, bool site)
        {
            if (r.Tile < 0 || r.Tile >= TileCount || r.Slot < 0 || r.Slot >= SlotCount(r.Tile) || GetBuilding(r.Tile, r.Slot) != BuildingType.None)
                return;
            if (site) Build.RestoreSite(r.Tile, r.Slot, WithStandIns(BuildBill(BuildingType.HydrogenStore), r.Tile, r.Slot), PaidShareOf(r, 0.0), WorkOf(r), BuildTimes.Hours(BuildingType.HydrogenStore));
            hydrogenStores[(r.Tile, r.Slot)] = new HydrogenTank { Kg = Math.Max(0.0, Math.Min(HydrogenTankKg, r.HydrogenKg)) };
        }
    }
}
