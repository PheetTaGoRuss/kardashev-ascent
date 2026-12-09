using System;
using System.Collections.Generic;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Civilization;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>
    /// The Mass Driver (director 2026-12-09, item 4, M8; docs/design/late-milestones.md): a linear launcher that throws refined material to escape.
    /// What it launches waits in space and starts the stellar stage: aluminium as collector film, the rest as factories.
    /// Rules [rule, TBD]:
    /// <list type="bullet">
    /// <item>It is a normal load (director 2026-12-09, version 85; before: spare power only): it draws its rating whenever it has cargo in
    /// stock. It takes first from the generators within <see cref="MassDriverRadius"/> tiles, after the Districts have taken theirs (rule A's
    /// path, 2 % a hop; director 2026-12-09, version 86), and the rest from the lander grid as the last load in its order: live generation the
    /// colony's loads leave, before the battery charges. It never draws the stores, so a brownout sheds it first. Launch energy is real
    /// energy use: what it uses counts in K.</item>
    /// <item>Energy per kg = ½ v_esc² / η × (1 + transfer), the same form and constants as the stellar stage (StellarStage.EnergyPerKgJ).
    /// v_esc = √(2 g R) [src: Newtonian escape velocity]. Drag in the air is not modelled.</item>
    /// <item>It launches the materials the player picked, from the stock on its tile, in equal shares.</item>
    /// </list>
    /// </summary>
    public sealed partial class PlanetSimulation
    {
        /// <summary>Most power one Mass Driver uses, W [rule, director 2026-12-09; was 1 GW].</summary>
        public const double MassDriverRatingW = 1e10;

        /// <summary>How far a Mass Driver reaches for generators, tile hops (the District radius) [rule, director 2026-12-09].</summary>
        public const int MassDriverRadius = DistrictRadius;

        sealed class MassDriverLoad
        {
            public readonly List<Material> Cargo = new List<Material>();
            public double UsedW, KgPerS;
            /// <summary>What it took from the generators in its radius at the last flow (after the loss on the way), W.</summary>
            public double LocalW;
        }

        double driverStepHours = 0.25;

        /// <summary>Tests: what a driver took from the generators in its radius at the last flow, W.</summary>
        internal double MassDriverLocalWForTests(int tileId, int slot) => massDrivers.TryGetValue((tileId, slot), out MassDriverLoad d) ? d.LocalW : 0.0;   // the last step's length: a driver asks only for what its stock can use

        /// <summary>What one working driver asks for, W: its rating, or less when its stock would run out in a step.</summary>
        double DriverRequestW((int Tile, int Slot) key, MassDriverLoad d)
        {
            double perKgJ = MassDriverEnergyPerKgJ, seconds = driverStepHours * 3600.0;
            if (d.Cargo.Count == 0 || perKgJ <= 0.0 || seconds <= 0.0 || !MassDriverWorks(key)) return 0.0;
            MaterialStock stock = StockAt(key.Tile);
            double share = MassDriverRatingW * seconds / perKgJ / d.Cargo.Count, kg = 0.0;
            foreach (Material m in d.Cargo) kg += Math.Min(share, stock[m]);
            return kg * perKgJ / seconds;
        }

        /// <summary>
        /// In the flow, after the Districts: each working driver (in tile order) takes what it asks for from the generators within its radius
        /// on the lander grid, each in proportion, after 2 % a hop, as a District does.
        /// </summary>
        void TakeForDrivers(Dictionary<int, double> own)
        {
            foreach (var d in massDrivers.Values) d.LocalW = 0.0;
            if (massDrivers.Count == 0 || !WiredGrid) return;
            var adj = new Dictionary<int, List<int>>();
            foreach (var e in edgeCapacity.Keys)
            {
                if (!poweredTiles.Contains(e.Item1) || !poweredTiles.Contains(e.Item2)) continue;
                if (!adj.TryGetValue(e.Item1, out var a)) adj[e.Item1] = a = new List<int>();
                if (!adj.TryGetValue(e.Item2, out var b)) adj[e.Item2] = b = new List<int>();
                a.Add(e.Item2); b.Add(e.Item1);
            }
            var keys = new List<(int Tile, int Slot)>(massDrivers.Keys);
            keys.Sort();
            var reach = new List<(int Tile, int Hops)>();
            foreach (var key in keys)
            {
                MassDriverLoad d = massDrivers[key];
                double want = DriverRequestW(key, d);
                if (want <= 0.0) continue;
                reach.Clear();
                var seen = new HashSet<int> { key.Tile };
                var frontier = new List<int> { key.Tile };
                for (int hops = 0; frontier.Count > 0 && hops <= MassDriverRadius; hops++)
                {
                    var next = new List<int>();
                    foreach (int t in frontier)
                    {
                        if (t != BaseTileId) reach.Add((t, hops));
                        if (hops == MassDriverRadius || !adj.TryGetValue(t, out var ns)) continue;
                        foreach (int n in ns) if (seen.Add(n)) next.Add(n);
                    }
                    frontier = next;
                }
                double available = 0.0;
                foreach (var (t, hops) in reach)
                    if (own.TryGetValue(t, out double p) && p > 0.0) available += p * Math.Max(0.0, 1.0 - LineLossPerHop * hops);
                if (available <= 0.0) continue;
                double take = Math.Min(want, available), f = take / available;
                foreach (var (t, _) in reach)
                    if (own.TryGetValue(t, out double p) && p > 0.0) own[t] = p - p * f;
                d.LocalW = take;
            }
        }

        readonly Dictionary<(int Tile, int Slot), MassDriverLoad> massDrivers = new Dictionary<(int Tile, int Slot), MassDriverLoad>();
        readonly double[] launchedKg = new double[KardashevAscent.Simulation.Resources.Materials.All.Length];

        /// <summary>Power the Mass Drivers used at the last step, W (counted in K).</summary>
        public double MassDriverUsedW { get; private set; }

        /// <summary>The planet's escape velocity, m/s: √(2 g R).</summary>
        public double EscapeVelocityMs => Math.Sqrt(2.0 * SurfaceGravityMs2 * planetRadiusM);

        /// <summary>Energy to throw one kg to escape and on toward the swarm orbit, J.</summary>
        public double MassDriverEnergyPerKgJ =>
            0.5 * EscapeVelocityMs * EscapeVelocityMs / SpaceIndustry.LaunchEfficiency * (1.0 + SpaceIndustry.TransferExtra);

        /// <summary>Material launched so far, kg.</summary>
        public double LaunchedKg(Material m) => launchedKg[(int)m];

        /// <summary>Tests: set what has been launched.</summary>
        internal void SetLaunchedForTests(Material m, double kg) { launchedKg[(int)m] = Math.Max(0.0, kg); }

        /// <summary>Material launched so far that goes on to the stellar stage: aluminium no rectenna's collectors use (collector film), and everything else (factory mass), kg.</summary>
        public (double AluminiumKg, double OtherKg) LaunchedMass()
        {
            double al = FreeLaunchedAluminiumKg, other = 0.0;
            for (int i = 0; i < launchedKg.Length; i++) if (i != (int)Material.Aluminium) other += launchedKg[i];
            return (al, other);
        }

        public bool PlaceMassDriver(int tileId, int slot)
        {
            if (!CanPlace(BuildingType.MassDriver, tileId, slot) || KnowledgeBlocker(BuildingType.MassDriver) != null)
                return false;
            StartSite(tileId, slot, BuildBill(BuildingType.MassDriver), BuildTimes.Hours(BuildingType.MassDriver));
            var d = new MassDriverLoad();
            d.Cargo.Add(Material.Aluminium);   // collector film is the default cargo
            massDrivers[(tileId, slot)] = d;
            Occupy(tileId, FootprintFor(BuildingType.MassDriver, tileId, slot));
            Settle((tileId, slot));
            return true;
        }

        /// <summary>Pick or drop a material for a Mass Driver to launch (only refined materials and rock make sense; any material is allowed).</summary>
        public bool SetMassDriverCargo(int tileId, int slot, Material m, bool launch)
        {
            if (!massDrivers.TryGetValue((tileId, slot), out MassDriverLoad d)) return false;
            if (launch && !d.Cargo.Contains(m)) { d.Cargo.Add(m); d.Cargo.Sort(); }
            if (!launch) d.Cargo.Remove(m);
            return true;
        }

        /// <summary>One Mass Driver's numbers at the last step: power used, launch rate and what it launches.</summary>
        public (double UsedW, double KgPerDay, IReadOnlyList<Material> Cargo) MassDriverInfo(int tileId, int slot) =>
            massDrivers.TryGetValue((tileId, slot), out MassDriverLoad d) ? (d.UsedW, d.KgPerS * 86400.0, d.Cargo) : (0.0, 0.0, Array.Empty<Material>());

        public IEnumerable<(int Tile, int Slot)> MassDrivers() => massDrivers.Keys;

        bool MassDriverWorks((int Tile, int Slot) key) =>
            !(Build.QueueCount > 0 && Build.IsQueued(key.Tile, key.Slot)) && WiredOrOff(key) && IsPowered(key.Tile);

        bool RemoveMassDriver(int tileId, int slot)
        {
            if (!massDrivers.ContainsKey((tileId, slot))) return false;
            Dismantle(tileId, slot, BuildingType.MassDriver);
            massDrivers.Remove((tileId, slot));
            Vacate(tileId, slot);
            return true;
        }

        /// <summary>What the working drivers ask of the lander grid this step, W: what each asks for less what it took in its radius.</summary>
        double MassDriverRequestW(double dt)
        {
            if (massDrivers.Count == 0) return 0.0;
            if (dt > 0.0) driverStepHours = dt;
            double sum = 0.0;
            foreach (var kv in massDrivers) sum += Math.Max(0.0, DriverRequestW(kv.Key, kv.Value) - kv.Value.LocalW);
            return sum;
        }

        /// <summary>The step's part, after the grid: the drivers share what the grid served them and launch what it lifts. Returns the power used, W.</summary>
        double StepMassDrivers(double dt, double spareW)
        {
            MassDriverUsedW = 0.0;
            if (massDrivers.Count == 0) return 0.0;
            var keys = new List<(int Tile, int Slot)>(massDrivers.Keys);
            keys.Sort();
            double perKgJ = MassDriverEnergyPerKgJ, left = Math.Max(0.0, spareW);
            foreach (var key in keys)
            {
                MassDriverLoad d = massDrivers[key];
                d.UsedW = d.KgPerS = 0.0;
                if (d.Cargo.Count == 0 || perKgJ <= 0.0 || !MassDriverWorks(key)) continue;
                double fromGrid = Math.Min(Math.Max(0.0, MassDriverRatingW - d.LocalW), left);
                double power = Math.Min(MassDriverRatingW, d.LocalW + fromGrid);
                if (power <= 0.0) continue;
                double wantKg = power * dt * 3600.0 / perKgJ;
                // equal shares of what is in stock; what one material lacks is not made up by another (a simple rule)
                MaterialStock stock = StockAt(key.Tile);
                double share = wantKg / d.Cargo.Count, gotKg = 0.0;
                foreach (Material m in d.Cargo)
                {
                    double got = stock.Take(m, share);
                    launchedKg[(int)m] += got;
                    gotKg += got;
                }
                double used = gotKg * perKgJ / (dt * 3600.0);
                d.UsedW = used;
                d.KgPerS = gotKg / (dt * 3600.0);
                left -= Math.Max(0.0, used - d.LocalW);   // what it took in its radius comes first
                MassDriverUsedW += used;
            }
            return MassDriverUsedW;
        }

        // ---- saves ----

        void SaveMassDrivers(SimulationState state)
        {
            foreach (var kv in massDrivers)
                state.Buildings.Add(new BuildingRecord { Tile = kv.Key.Tile, Slot = kv.Key.Slot, Type = BuildingType.MassDriver, MassDriverCargo = new List<Material>(kv.Value.Cargo) });
            state.LaunchedKg = new List<double>(launchedKg);
        }

        void RestoreMassDriver(BuildingRecord r, bool site)
        {
            if (r.Tile < 0 || r.Tile >= TileCount || r.Slot < 0 || r.Slot >= SlotCount(r.Tile) || GetBuilding(r.Tile, r.Slot) != BuildingType.None)
                return;
            if (site) Build.RestoreSite(r.Tile, r.Slot, WithStandIns(BuildBill(BuildingType.MassDriver), r.Tile, r.Slot), PaidShareOf(r, 0.0), WorkOf(r), BuildTimes.Hours(BuildingType.MassDriver));
            var d = new MassDriverLoad();
            if (r.MassDriverCargo != null) foreach (Material m in r.MassDriverCargo) if (!d.Cargo.Contains(m)) d.Cargo.Add(m);
            massDrivers[(r.Tile, r.Slot)] = d;
        }

        void RestoreLaunched(SimulationState state)
        {
            Array.Clear(launchedKg, 0, launchedKg.Length);
            if (state.LaunchedKg == null) return;
            for (int i = 0; i < launchedKg.Length && i < state.LaunchedKg.Count; i++) launchedKg[i] = Math.Max(0.0, state.LaunchedKg[i]);
        }
    }
}
