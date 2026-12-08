using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Energy;
using System;
using System.Numerics;
using KardashevAscent.Simulation.Planet;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>
    /// What the Presentation layer may ask of, and hear from, the simulation of one planet.
    /// Presentation sends commands down (Tick, panel commands) and reads state and events back;
    /// the simulation never references Unity or Presentation.
    /// Units: SI except time (hours) and energy (Wh). Angles in radians.
    /// Directions use the planet frame described in <see cref="PlanetFrame"/>.
    /// </summary>
    public interface IPlanetSimulation : IPlanetReadout, IEnergyReadout, IConstructionReadout, IBuildingCommands, IRobotCommands, IResourceCommands, IManufacturingCommands, ISolarAdvice, IColonyKnowledge, IResearchCommands, IPassageCommands, IAnglePresets, IDebugTools, ITidalPower, IWavePower, ITidalBarrage, IWiredGrid, IElectricalNetworks, ICircuitCommands, IElectricalMeters, IRobotWeather, IFlowsheetCommands, IRulebookCommands, ISimulationSave, ISimulationEvents, IDistricts, IMassDrivers, IHydrogenStores, IOrbitalPower
    {
        /// <summary>Advance the simulation by <paramref name="hours"/> of game time.</summary>
        void Tick(double hours);


    }

    /// <summary>What a building slot holds.</summary>
    public enum BuildingType
    {
        None,
        SolarPanel,
        Battery,
        /// <summary>Robot Workshop (phase 3b): makes robots, upgrades and refined materials.</summary>
        Workshop,
        /// <summary>Dedicated robot charging station (spec v2 §7).</summary>
        ChargingStation,
        /// <summary>Network relay (workforce v2 stage E): extends the colony network's reach; needs grid power.</summary>
        Relay,
        /// <summary>Solar panels on pontoons over shallow sea or wetland (decided 2026-11-13): 1.5 times the cost, cooler cells.</summary>
        FloatingSolar,
        /// <summary>Research Station (director 2026-11-14): where robots measure the planet's values and run experiments.</summary>
        ResearchStation,
        /// <summary>Refinery module (director 2026-11-15): makes alumina, step 1 of aluminium. Next to a Workshop.</summary>
        AluminaPlant,
        /// <summary>Refinery module: electrolysis (aluminium, high-purity aluminium, sodium). Next to a Workshop.</summary>
        Electrolyser,
        /// <summary>Free-flow tidal turbine on shallow sea (director 2026-11-19: free-flow first): power follows the tide cycle.</summary>
        TidalTurbine,
        /// <summary>Wave-energy converter line on shallow sea (director 2026-11-19): power follows the sea state.</summary>
        WaveConverter,
        /// <summary>Tidal barrage across a bay (director 2026-11-19): a late, big tidal source that changes the coast.</summary>
        TidalBarrage,
        /// <summary>Power line (director 2026-11-20, wired grid): wires a tile into the colony grid; chains of tiles with lines carry power from the lander tile.</summary>
        PowerLine,
        /// <summary>High-voltage line: the same wiring with a far higher capacity (opens at milestone 1).</summary>
        HighVoltageLine,
        /// <summary>Storage yard: bulk solids (mission operations, MO-05).</summary>
        StorageYard,
        /// <summary>Sealed store: liquids and hazardous solids such as sodium and lithium.</summary>
        SealedStore,
        /// <summary>Gas tank: pressurised gas such as oxygen.</summary>
        GasTank,
        /// <summary>AC line (decided 2026-11-23): three-phase, 33 kV or 500 kV at 50 Hz; joins the DC grid only through a Rectifier or Inverter (opens at the AC milestone).</summary>
        AcLine,
        /// <summary>Transformer: joins the 33 kV and 500 kV AC classes on a tile.</summary>
        Transformer,
        /// <summary>Inverter: at the generating end, sends DC generation onto an AC line.</summary>
        Inverter,
        /// <summary>Rectifier: where an AC line comes into the DC grid.</summary>
        Rectifier,
        /// <summary>Wind turbine (T2, 2026-11-25): a 100 kW class machine on land; power follows the wind and the air density. Append-only enum.</summary>
        WindTurbine,
        /// <summary>Recycler (RS-09, 2026-12-03): a refinery module that remelts iron, copper and aluminium scrap. Append-only enum.</summary>
        Recycler,
        FissionReactor,
        /// <summary>District (director 2026-12-09, rule A): a load centre that uses the power made within 4 grid hops. Milestone 3. Append-only enum.</summary>
        District,
        /// <summary>Metropolis: a District upgraded at milestone 6, radius 8 hops, a higher cap. Append-only enum.</summary>
        Metropolis,
        /// <summary>Mass Driver (director 2026-12-09, M8): launches refined material to escape on spare power; it starts the stellar stage. Append-only enum.</summary>
        MassDriver,
        /// <summary>Rectenna (director 2026-12-09, M9): receives the beam from orbital solar collectors; a grid source day and night. Append-only enum.</summary>
        Rectenna,
        /// <summary>Hydrogen store (director 2026-12-09, W1 water): electrolyser, fuel cell and tank; a long store behind the battery. Milestone 3. Append-only enum.</summary>
        HydrogenStore,
    }

    /// <summary>Static facts about one tile.</summary>
    public readonly struct TileInfo
    {
        public readonly int Id;
        /// <summary>Radians, + north.</summary>
        public readonly double Latitude;
        /// <summary>Radians, −π..π, + east.</summary>
        public readonly double Longitude;
        public readonly TerrainType Terrain;
        /// <summary>Relative to sea level, about −1..1.</summary>
        public readonly float Elevation;
        /// <summary>Tile area on the real planet, m².</summary>
        public readonly double AreaM2;

        public TileInfo(int id, double latitude, double longitude, TerrainType terrain, float elevation, double areaM2)
        {
            Id = id;
            Latitude = latitude;
            Longitude = longitude;
            Terrain = terrain;
            Elevation = elevation;
            AreaM2 = areaM2;
        }

        public bool IsWater => Terrains.IsWater(Terrain);

        /// <summary>Ground a normal building can stand on (not open water, not wetland).</summary>
        public bool IsBuildableLand => Terrains.IsBuildableLand(Terrain);
    }

    /// <summary>What one panel on one tile would produce; shown before placing.</summary>
    public readonly struct PanelPreview
    {
        public readonly bool CanPlace;
        /// <summary>Why the panel cannot be placed (empty when it can).</summary>
        public readonly string Reason;
        /// <summary>Energy per Earth year (365.256 days, <see cref="Solar.SolarConstants.EarthYearHours"/>), Wh, on any planet.</summary>
        public readonly double EnergyPerYearWh;
        public readonly double CapacityFactor;
        public readonly double Eroi;
        public readonly double PaybackYears;

        public PanelPreview(bool canPlace, string reason, double energyPerYearWh, double capacityFactor, double eroi, double paybackYears)
        {
            CanPlace = canPlace;
            Reason = reason ?? "";
            EnergyPerYearWh = energyPerYearWh;
            CapacityFactor = capacityFactor;
            Eroi = eroi;
            PaybackYears = paybackYears;
        }
    }
}
