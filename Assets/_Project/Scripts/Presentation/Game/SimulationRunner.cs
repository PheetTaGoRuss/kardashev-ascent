using KardashevAscent.Presentation.UI;
using System;
using System.Collections.Generic;
using KardashevAscent.Presentation.Planet;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Solar;
using UnityEngine;

namespace KardashevAscent.Presentation.Game
{
    /// <summary>
    /// Owns the planet's simulation and its clock: builds a <see cref="PlanetSimulation"/> for the chosen
    /// <see cref="PlanetDNA"/> (real NASA planets or hand-made ones, #11), then ticks it with game time every frame.
    /// Keys: Space pause/resume, 1–4 speed (pause, real time, 1 hour/s, 1 day/s; no faster, director 2026-11-14).
    /// </summary>
    public sealed class SimulationRunner : MonoBehaviour
    {
        [SerializeField] PlanetView planet;

        [Header("Planets")]
        [Tooltip("Planets the colony can land on, in the order the chooser lists them (Set Up Scene fills this).")]
        [SerializeField] PlanetDNA[] planets = Array.Empty<PlanetDNA>();
        [Tooltip("Index into Planets of the planet loaded at start.")]
        [Min(0)] [SerializeField] int startPlanet;

        [Header("Time")]
        [SerializeField] ClockSpeed startSpeed = ClockSpeed.HourPerSecond;

        ClockSpeed speedBeforePause = ClockSpeed.HourPerSecond;
        PlanetRecord record;

        public IPlanetSimulation Simulation { get; private set; }
        public SimClock Clock { get; private set; }
        public PlanetSolarParams SolarParams { get; private set; }
        public PlanetView Planet => planet;

        /// <summary>The planet being played (its NASA, derived and assumed values).</summary>
        public PlanetRecord Record => record;
        public double StarTemperatureK => record != null ? record.star.teffK : 5772.0;
        public IReadOnlyList<PlanetDNA> Planets => planets;
        /// <summary>Index of the current planet in <see cref="Planets"/>, or −1 for the built-in fallback.</summary>
        public int CurrentIndex { get; private set; } = -1;

        /// <summary>Tile the player chose to land on (null: the game picks flat open ground near 20° N).</summary>
        int? landingTile;

        /// <summary>
        /// The colony can still move its landing site: nothing is built yet (moving starts the colony over there).
        /// </summary>
        public bool CanMoveLanding
        {
            get
            {
                return Simulation != null && Simulation.CaptureState().Buildings.Count == 0;
            }
        }

        /// <summary>
        /// Land the colony on <paramref name="tileId"/> instead (a new colony on the same planet). Returns null if it
        /// moved, else why not. <paramref name="force"/> skips the "nothing built yet" rule (loading a save).
        /// </summary>
        /// <param name="checkGround">False when a saved game puts its colony back (older saves may sit on ground no longer allowed).</param>
        public string LandAt(int tileId, bool force = false, bool checkGround = true)
        {
            if (Simulation == null || planet == null || planet.Sphere == null)
                return "The planet isn't ready.";
            if (tileId < 0 || tileId >= Simulation.TileCount)
                return "No such tile.";
            string problem = Terrains.LandingProblem(Simulation.GetTile(tileId).Terrain);
            if (problem != null && (checkGround || Simulation.GetTile(tileId).IsWater))
                return problem;
            if (tileId == Simulation.BaseTileId)
                return null;
            if (!force && !CanMoveLanding)
                return "The colony has started building here; the lander can only move before the first building.";
            landingTile = tileId;
            CreateSimulation();
            return null;
        }

        /// <summary>Raised when a new simulation is built (at start, on a new planet, and whenever the tiles are rebuilt).</summary>
        public event Action SimulationCreated;

        void OnEnable()
        {
            if (planet != null)
                planet.Rebuilt += CreateSimulation;
        }

        void OnDisable()
        {
            if (planet != null)
                planet.Rebuilt -= CreateSimulation;
        }

        void Start()
        {
            if (planet == null)
            {
                Debug.LogError("SimulationRunner needs a PlanetView.", this);
                enabled = false;
                return;
            }
            // Pick the planet before building the tiles: EnsureBuilt raises Rebuilt, which creates the simulation.
            if (record == null)
                PickRecord(startPlanet);
            planet.SetSurface(record.ToSurfaceSettings());
            planet.EnsureBuilt();
            if (Simulation == null)
                CreateSimulation();
        }

        /// <summary>Start a new colony on planet <paramref name="index"/> of <see cref="Planets"/>. False if it cannot be landed on.</summary>
        /// <summary>The seed of the map now on screen (and in the simulation).</summary>
        public int TerrainSeed => record?.look?.terrainSeed ?? PlanetSimulation.DefaultTerrainSeed;

        readonly System.Random mapRandom = new System.Random();

        /// <summary>
        /// A new random map for the planet now chosen (director 2026-11-14: every new game is a new map). The
        /// continents and the deposits change; the planet's NASA values don't. Returns the seed.
        /// </summary>
        public int NewRandomMap()
        {
            int seed = mapRandom.Next(1, 2_000_000_000);
            UseMap(seed);
            return seed;
        }

        /// <summary>Put this map on screen and in the simulation (a saved game's map; nothing happens if it already is).</summary>
        public void UseMap(int seed)
        {
            if (record == null || planet == null || seed == TerrainSeed)
                return;
            // A copy: the planet asset keeps its own map for the chooser and for older saves.
            record = JsonUtility.FromJson<PlanetRecord>(JsonUtility.ToJson(record));
            if (record.look == null) record.look = new PlanetRecord.LookRecord();
            record.look.terrainSeed = seed;
            landingTile = null;
            if (planet.SetSurface(record.ToSurfaceSettings()))
                planet.EnsureBuilt();
            else if (planet.Sphere != null)
                CreateSimulation();
        }

        /// <summary>The planet's own map, as in its data (for saves from before random maps).</summary>
        public void UseOriginalMap()
        {
            if (CurrentIndex >= 0 && CurrentIndex < planets.Length && planets[CurrentIndex] != null)
                UseMap(planets[CurrentIndex].Record.look?.terrainSeed ?? PlanetSimulation.DefaultTerrainSeed);
        }

        public bool ChoosePlanet(int index)
        {
            if (index < 0 || index >= planets.Length || planets[index] == null || !planets[index].Record.IsPlayable)
                return false;
            SelectPlanet(index);
            return true;
        }

        /// <summary>Index of the planet with this id, or −1.</summary>
        public int IndexOf(string planetId)
        {
            for (int i = 0; i < planets.Length; i++)
                if (planets[i] != null && planets[i].Id == planetId)
                    return i;
            return -1;
        }

        void SelectPlanet(int index)
        {
            landingTile = null;
            PickRecord(index);
            if (planet == null)
                return;
            // A new surface rebuilds the tiles, and Rebuilt creates the simulation; otherwise create it here.
            if (planet.SetSurface(record.ToSurfaceSettings()))
                planet.EnsureBuilt();
            else if (planet.Sphere != null)
                CreateSimulation();
        }

        void PickRecord(int index)
        {
            if (index >= 0 && index < planets.Length && planets[index] != null && planets[index].Record.IsPlayable)
            {
                CurrentIndex = index;
                record = planets[index].Record;
            }
            else
            {
                // No planet assets yet (run Set Up Scene): an Earth twin so the scene still plays.
                CurrentIndex = -1;
                record = Fallback();
            }
        }

        static PlanetRecord Fallback()
        {
            var r = new PlanetRecord { id = "viridia", displayName = "Viridia", source = "built-in fallback" };
            r.solar.eccentricity = 0.0167;
            r.solar.obliquityDeg = 23.44;
            r.solar.perihelionLongitudeDeg = 282.94;
            r.solar.airTemperatureC = 25.0;
            r.flags.clouds = "earth";
            return r;
        }

        void CreateSimulation()
        {
            if (record == null)
                PickRecord(startPlanet);
            if (landingTile.HasValue && (landingTile.Value >= planet.Sphere.TileCount || Terrains.IsWater(planet.Surface.Terrain[landingTile.Value])))
                landingTile = null;
            Simulation = new PlanetSimulation(planet.Sphere, planet.Surface, record, landingTile ?? -1) { WiredGrid = true, LogisticsEnabled = true };   // new missions are wired (director 2026-11-20); a loaded save brings its own flags
            Simulation.InstallStarterRulebook();   // a new mission ships with the starter rulebook (v1)
            SolarParams = record.ToSolarParams();
            ClockSpeed speed = Clock?.Speed ?? startSpeed;
            double yearHours = SolarParams.YearLengthHours;
            Clock = new SimClock(SolarParams.DayLengthHours, yearHours) { Speed = speed };
            SimulationCreated?.Invoke();
        }

        void Update()
        {
            if (Simulation == null)
                return;
            ReadKeys();
            if (UnityEngine.Debug.isDebugBuild)   // true in the Editor and development builds only
            {
                // Dev only (never in a shipped build): F8 toggles debug fast-forward, as many 6-hour steps a frame as fit in 12 ms (used for forecasts and diagnosis; the coarser step and planner are in DebugOptions.FastForward).
                if (ScreenInput.KeyDown(KeyCode.F8))
                {
                    Simulation.Debug.FastForward = !Simulation.Debug.FastForward;
                    UnityEngine.Debug.Log("Debug fast-forward " + (Simulation.Debug.FastForward ? "ON" : "off"));
                }
                if (Simulation.Debug.FastForward)
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    while (watch.ElapsedMilliseconds < 12)
                        Simulation.Tick(6.0);
                    return;
                }
            }
            double dtReal = Time.unscaledDeltaTime;
            double hours = Clock.Advance(dtReal);
            double stepped = 0.0;
            if (hours > 0.0)
            {
                // Step in chunks while the frame budget lasts; drop what does not fit (not banked, so a heavy colony cannot spiral).
                // Chunks equal the sim's own step (PlanetSimulation.MaxStepHours, 0.25 h), so a light load steps exactly as before.
                stepWatch.Restart();
                while (stepped < hours)
                {
                    double chunk = Math.Min(ChunkHours, hours - stepped);
                    Simulation.Tick(chunk);
                    stepped += chunk;
                    if (stepWatch.Elapsed.TotalMilliseconds >= StepBudgetMs) break;
                }
            }
            // The speed actually reached, smoothed over about a second, for the HUD's "running at … (max)" note.
            if (dtReal > 0.0)
            {
                double rate = stepped / dtReal;
                double k = Math.Min(1.0, dtReal / 1.0);
                ReachedHoursPerSecond += (rate - ReachedHoursPerSecond) * k;
            }
        }

        /// <summary>Game rule: the most real time the game steps the simulation per frame, ms; the rest of a frame's game time is dropped.</summary>
        const double StepBudgetMs = 25.0;
        /// <summary>The sim's own step length (PlanetSimulation.MaxStepHours), so chunking keeps the same step sizes.</summary>
        const double ChunkHours = 0.25;
        readonly System.Diagnostics.Stopwatch stepWatch = new System.Diagnostics.Stopwatch();

        /// <summary>Game hours actually stepped per real second, smoothed over about a second.</summary>
        public double ReachedHoursPerSecond { get; private set; }

        /// <summary>The clock is running but the simulation cannot keep up: reached below 90 % of the chosen speed.</summary>
        public bool FallingBehind => Clock != null && Clock.Speed != ClockSpeed.Paused && Clock.HoursPerSecond > 0.0
                                     && ReachedHoursPerSecond < 0.9 * Clock.HoursPerSecond;

        void ReadKeys()
        {
            if (ScreenInput.KeyDown(KeyCode.Space))
                SetSpeed(Clock.Speed == ClockSpeed.Paused ? speedBeforePause : ClockSpeed.Paused);
            if (ScreenInput.KeyDown(KeyCode.Alpha1)) SetSpeed(ClockSpeed.Paused);
            if (ScreenInput.KeyDown(KeyCode.Alpha2)) SetSpeed(ClockSpeed.RealTime);
            if (ScreenInput.KeyDown(KeyCode.Alpha3)) SetSpeed(ClockSpeed.HourPerSecond);
            if (ScreenInput.KeyDown(KeyCode.Alpha4)) SetSpeed(ClockSpeed.DayPerSecond);
        }

        public void SetSpeed(ClockSpeed speed)
        {
            if (Clock == null)
                return;
            // The fastest speed is a day per second (director, 2026-11-14).
            if (speed > ClockSpeed.DayPerSecond)
                speed = ClockSpeed.DayPerSecond;
            if (Clock.Speed != ClockSpeed.Paused)
                speedBeforePause = Clock.Speed;
            Clock.Speed = speed;
        }

        /// <summary>Local solar time (0–24 h) at a tile; NaN on a tidally locked planet.</summary>
        public double LocalTimeAt(int tileId)
        {
            if (Simulation == null || SolarParams.TidallyLocked)
                return double.NaN;
            double subStellar = PlanetFrame.Longitude(Simulation.StarDirection);
            return SimClock.LocalTime24(Simulation.Sphere.Longitude(tileId) - subStellar);
        }
    }
}
