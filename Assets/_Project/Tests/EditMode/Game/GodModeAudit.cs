using System;
using System.Collections.Generic;
using System.Linq;
using KardashevAscent.Simulation.Civilization;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;
using KardashevAscent.Simulation.Stellar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>
    /// The god-mode audit (director 2026-12-09): a real new game with unlimited supply, free building and god speed, pushed from landing to planet
    /// milestone 10 and on through the stellar stage to the Dyson milestone. It reports, per milestone, the day reached (or where it got stuck), what the game's
    /// unlock tables open there, and whether a save taken at that milestone loads back. It checks flow and unlocks only, never balance (no real supply chain).
    /// Run by name: <c>--filter "Name=GodModeAuditViridia|Name=GodModeAuditMars"</c>; the report is the failure message.
    /// </summary>
    public class GodModeAudit
    {
        [Test, Explicit("Audit: god-mode playthrough of Viridia to M10 and the Dyson milestone")]
        public void GodModeAuditViridia() => Assert.Fail(Environment.NewLine + Audit("Viridia new game"));

        [Test, Explicit("Audit: god-mode playthrough of Mars to M10 and the Dyson milestone")]
        public void GodModeAuditMars() => Assert.Fail(Environment.NewLine + Audit("Mars new game"));

        [Test, Explicit("Audit: what each milestone unlocks, from the game's own unlock tables")]
        public void UnlockTable() => Assert.Fail(Environment.NewLine + string.Join(Environment.NewLine, Enumerable.Range(0, 11).Select(n => $"M{n}: {UnlocksAt(n)}")));

        /// <summary>What the game's unlock tables open at exactly this milestone ("nothing" when none).</summary>
        internal static string UnlocksAt(int n)
        {
            var o = new List<string>();
            foreach (RobotKind k in Enum.GetValues(typeof(RobotKind))) if (RobotTech.UnlockMilestone(k) == n && n > 0) o.Add(k + " robot");
            foreach (RobotModule m in Enum.GetValues(typeof(RobotModule))) if (m != RobotModule.None && RobotTech.UnlockMilestone(m) == n && n > 0) o.Add(RobotTech.ModuleName(m) + " module");
            foreach (Material m in Materials.All) if (RobotTech.UnlockMilestone(m) == n && n > 0) o.Add(m + " (refined)");
            foreach (ComponentKind c in Enum.GetValues(typeof(ComponentKind))) if (RobotTech.ComponentUnlockMilestone(c) == n && n > 0) o.Add(c + " component");
            int tier = PanelTiers.UnlockedAt(n); if (tier >= 0) o.Add(PanelTiers.All[tier].Name + " panels");
            if (n == PlanetSimulation.HighVoltageMilestone) o.Add("high-voltage lines");
            if (n == Tides.BarrageMilestone) o.Add("tidal barrage");
            if (n == PlanetSimulation.AcMilestone) o.Add("AC lines and converters");
            if (n == PlanetSimulation.ReactorMilestone) o.Add("reactor licence");
            if (n == PlanetSimulation.RecyclerMilestone) o.Add("Recycler");
            if (n == RobotTech.ProcessorMilestone) o.Add("processors");
            if (n == RobotTech.AdvancedProcessorMilestone) o.Add("advanced processors");
            if (n > 0 && RobotTech.GroupCapacity(n) > RobotTech.GroupCapacity(n - 1)) o.Add($"robot groups of {RobotTech.GroupCapacity(n)}");
            foreach (var u in Unlocks.All) if (u.Milestone == n && (u.Key == nameof(BuildingType.MassDriver) || u.Key == nameof(BuildingType.Rectenna))) o.Add(u.Name);
            return o.Count == 0 ? "nothing" : string.Join(", ", o);
        }

        static string Audit(string world)
        {
            var report = new List<string>();
            // resume from a milestone snapshot (KA_RESUME=<file>; written at each milestone when KA_SNAPDIR is set): checks start where the last run got to
            AuditSnap snap = LoadSnap(Environment.GetEnvironmentVariable("KA_RESUME"), world);
            var (sim, sphere) = BalanceBot.NewGameWorld(world, snap?.Home ?? -1);
            if (snap != null && !sim.RestoreState(snap.State)) Assert.Fail($"could not restore the snapshot {Environment.GetEnvironmentVariable("KA_RESUME")}");
            sim.Debug.FreeBuilding = true; sim.Debug.InfiniteMaterials = true; sim.Debug.FastForward = true; sim.Debug.FullBattery = true;   // god mode keeps the store full, so nights never brown out (demand grows only after a day without one)
            int home = sim.BaseTileId;
            List<int> land = BalanceBot.LandByDistance(sim, sphere, home);
            // where the bot builds panels: land and shallow sea (floating panels; director 2026-12-09), out from the lander
            List<int> sites = SitesByDistance(sim, sphere, home);
            // a player runs the two experiments floating solar needs early (water stays liquid here); the bot knows them from the start
            sim.LearnExperimentForTests(ExperimentKind.BoilingPoint); sim.LearnExperimentForTests(ExperimentKind.SurfaceTemperature);
            // a player measures the light at the base (Knowledge: every solar parameter, and the base latitude from the noon shadow), so their design
            // share rises toward 0.95; the bot knows them from the start (director 2026-12-09)
            MeasureTheLight(sim);
            var seaBuilt = new HashSet<int>();
            string floatBlocked = null;
            int cursor = 0;
            var unpowerable = new HashSet<int>();   // tiles the wiring helper could not reach
            var islandTiles = new HashSet<int>();   // of those, the ones built as island grids of their own (EN-58: their Districts count in K)
            var builtTier = new Dictionary<int, int>();   // the panel tier each built tile was last filled at
            var at = new string[11];                       // Districts, panels and coverage when each milestone was reached
            var reached = Enumerable.Repeat(-1, 11).ToArray();
            var issues = new List<string>();
            var drivers = new DriverState();
            var wall = System.Diagnostics.Stopwatch.StartNew();
            var laps = new Dictionary<string, double>(); var lapWatch = System.Diagnostics.Stopwatch.StartNew(); string lapName = null;
            void Lap(string next) { if (lapName != null) laps[lapName] = (laps.TryGetValue(lapName, out double v) ? v : 0.0) + lapWatch.Elapsed.TotalSeconds; lapWatch.Restart(); lapName = next; }
            SimProfile.On = Environment.GetEnvironmentVariable("KA_PROFILE") == "1"; SimProfile.Reset();
            int maxDays = int.Parse(Environment.GetEnvironmentVariable("KA_AUDITDAYS") ?? "3000"), day = 0;
            string stuck = null;
            if (snap != null)
            {
                day = snap.Day + 1; cursor = snap.Cursor; reached = snap.Reached; at = snap.At; issues.AddRange(snap.Issues);
                foreach (int[] kv in snap.BuiltTier) builtTier[kv[0]] = kv[1];
                islandTiles.UnionWith(snap.Islands); unpowerable.UnionWith(snap.Unpowerable); seaBuilt.UnionWith(snap.SeaBuilt);
                drivers.Refused = snap.DriverRefused; drivers.AluminiumGivenKg = snap.DriverAluminiumKg; drivers.RectennasRefused = snap.RectennasRefused;
                report.Add($"{world}: resumed from {Environment.GetEnvironmentVariable("KA_RESUME")} (day {snap.Day}, milestones {sim.MilestonesReached})");
            }
            double districtAvailableAvgW = snap?.DistrictAvailableAvgW ?? 0.0;   // Districts' availability averaged over the last day (four 6 h samples): one snapshot at the same local hour each day is the solar peak on some worlds and stopped the building
            for (; day < maxDays && sim.MilestonesReached < 10; day++)
            {
                double dayStartS = wall.Elapsed.TotalSeconds;
                Lap("build");
                // build like a god: power the next tiles out from the base and fill them with the best panels the milestones allow. A tile built at an older
                // tier is rebuilt at the new one (built panels keep their size); 25 tiles a day at most, while supply is under four times what is asked
                double askedW = sim.DemandW + sim.Districts().Sum(d => sim.DistrictInfo(d.Tile, d.Slot).DemandW);
                double offeredW = sim.Colony.AverageGenerationW + districtAvailableAvgW;
                int touched = 0, looked = 0, tier = sim.PanelTier;
                // once solar regions open, tiles of older tiers are rebuilt first, whatever the supply (director 2026-12-09: keeps the panel count down)
                var stale = new Queue<int>(PanelTiers.All[tier].EfficiencyFactor > 1.0 ? sites.Where(x => builtTier.TryGetValue(x, out int b) && b < tier) : Enumerable.Empty<int>());
                while (touched < 25 && (stale.Count > 0 || (looked < sites.Count && offeredW < 4.0 * Math.Max(askedW, 1e5) + 1e5)))
                {
                    int t;
                    if (stale.Count > 0) t = stale.Dequeue();
                    else { if (cursor >= sites.Count) cursor = 0; t = sites[cursor++]; looked++; }
                    if (builtTier.TryGetValue(t, out int bt) && bt >= tier) continue;
                    bool sea = sim.GetTile(t).IsWater;
                    if (sea && (floatBlocked = sim.KnowledgeBlocker(BuildingType.FloatingSolar)) != null) continue;
                    Lap("build:power");
                    if (!unpowerable.Contains(t))
                        using (sim.BatchPlacement())
                            WireToGrid(sim, sphere, t);
                    if (!sim.IsPowered(t))
                    {
                        // no wirable path to the lander (deep ocean): build it as an island grid, wired to the nearest island tile a wire can reach (EN-58)
                        unpowerable.Add(t);
                        if (sea || !Wirable(sim, t) || !Terrains.IsBuildableLand(sim.GetTile(t).Terrain)) { Lap("build"); continue; }
                        using (sim.BatchPlacement()) WireTo(sim, sphere, t, islandTiles.Contains);
                        islandTiles.Add(t);
                    }
                    Lap("build:place");
                    using (sim.BatchPlacement())
                    {
                        if (bt < tier && builtTier.ContainsKey(t))
                            for (int s = 0; s < sim.SlotCount(t); s++) if (sim.GetBuilding(t, s) == BuildingType.SolarPanel || sim.GetBuilding(t, s) == BuildingType.FloatingSolar) sim.RemovePanel(t, s);
                        for (int s = 0; s < sim.SlotCount(t); s++)
                            if (sea) { if (sim.CanPlace(BuildingType.FloatingSolar, t, s) && sim.PlaceFloatingPanel(t, s, Facing(sim, t).Tilt, Facing(sim, t).Azimuth)) seaBuilt.Add(t); }
                            else if (sim.CanPlace(BuildingType.SolarPanel, t, s)) sim.PlacePanel(t, s, Facing(sim, t).Tilt, Facing(sim, t).Azimuth);
                    }
                    builtTier[t] = tier; touched++;
                    Lap("build");
                }
                if (Environment.GetEnvironmentVariable("KA_AUDITTRACE") == "1") TestContext.Progress.WriteLine($"TRACEBUILD d{day} touched {touched} looked {looked} offered {offeredW:0.###e0} asked {askedW:0.###e0} cursor {cursor}");
                Lap("districts");
                // Districts once they open: at the centre of each panel farm no District reaches yet (4 a day), freeing slots by taking panels down;
                // every District grows into a Metropolis once those open (M6)
                if (sim.KnowledgeBlocker(BuildingType.District) == null)
                {
                    if (islandTiles.Count > 0) sim.WireAllBuildings();   // an island District needs a wired source on its island
                    // asked once (each placement dirties the flow, and asking again solves the whole grid): panel tiles on the grid no District reaches
                    var open = new HashSet<int>(land.Where(t => (sim.IsPowered(t) || islandTiles.Contains(t)) && HasPanel(sim, t) && !sim.DistrictServing(t, out _, out _)));
                    var balls = new Dictionary<int, List<int>>();
                    List<int> Ball(int c)   // the tiles within a District's radius, by tile hops
                    {
                        if (balls.TryGetValue(c, out var b)) return b;
                        var seen = new HashSet<int> { c }; var frontier = new List<int> { c };
                        for (int h = 0; h < PlanetSimulation.DistrictRadius; h++) frontier = frontier.SelectMany(x => sphere.Neighbors[x]).Where(seen.Add).ToList();
                        return balls[c] = seen.ToList();
                    }
                    int placedDistricts = 0;
                    using (sim.BatchPlacement())
                    while (placedDistricts < 4 && open.Count > 0)
                    {
                        // the centre of a farm: the open tile whose radius takes in the most open panel tiles
                        int t = open.OrderByDescending(c => Ball(c).Count(open.Contains)).ThenBy(c => c).First();
                        bool ok = Enumerable.Range(0, sim.SlotCount(t)).Any(s => sim.PlaceDistrict(t, s));
                        if (!ok)
                        {
                            int freed = 0;
                            for (int s = 0; s < sim.SlotCount(t) && freed < 8; s++) if (sim.GetBuilding(t, s) == BuildingType.SolarPanel && sim.RemovePanel(t, s)) freed++;
                            ok = Enumerable.Range(0, sim.SlotCount(t)).Any(s => sim.PlaceDistrict(t, s));
                        }
                        if (!ok) { open.Remove(t); continue; }
                        placedDistricts++;
                        foreach (int x in Ball(t)) open.Remove(x);
                    }
                    if (placedDistricts > 0) sim.WireAllBuildings();
                }
                if (sim.KnowledgeBlocker(BuildingType.Metropolis) == null)
                    foreach (var d in sim.Districts().Where(d => !d.Metropolis).ToList()) sim.UpgradeToMetropolis(d.Tile, d.Slot);
                Lap("space");
                // the ground is nearly full when 90 % of the sites the bot can build are built (sites it found no wire to and didn't build as islands don't count)
                int buildable = sites.Count - unpowerable.Count(x => !islandTiles.Contains(x));
                drivers.GroundShare = buildable > 0 ? (double)builtTier.Count / buildable : 0.0;
                LaunchAndBeam(sim, land, drivers, issues, day, groundNearlyFull: builtTier.Count >= 0.9 * buildable);
                Lap("batteries");
                // batteries: the full-battery switch tops the store up at the start of each step (an hour at god speed), so the store must hold an
                // hour of what the colony is heading for, or every night browns out and demand never grows (the lander's 2 MWh caps it near 1.9 MW)
                int placedBatteries = 0;
                using (sim.BatchPlacement())
                foreach (int t in land.Take(200).Where(sim.IsPowered).ToList())
                {
                    if (sim.Grid.Battery.CapacityWh >= 1.5 * Math.Max(sim.Colony.TargetW, sim.DemandW) * 1.0 || placedBatteries >= 60) break;
                    for (int s = 0; s < sim.SlotCount(t) && placedBatteries < 60 && sim.Grid.Battery.CapacityWh < 1.5 * Math.Max(sim.Colony.TargetW, sim.DemandW); s++)
                    {
                        if (!sim.CanPlace(BuildingType.Battery, t, s) && sim.GetBuilding(t, s) == BuildingType.SolarPanel) sim.RemovePanel(t, s);
                        if (sim.PlaceBattery(t, s)) placedBatteries++;
                    }
                }
                Trace(sim, day, "wire");
                Lap("wire");
                sim.WireAllBuildings();   // in the wired grid a building works once it is wired to its tile (what Skip does at landing)
                Trace(sim, day, "hv");
                Lap("hv");
                // thin lines: once high voltage is open, upgrade every plain link between powered tiles (a god's grid: 400 a day at most), freeing a slot
                // by taking a panel down where the tile is full
                if (sim.KnowledgeBlocker(BuildingType.HighVoltageLine) == null && sim.LinesTooThinWarning() != null)
                {
                    int upgraded = 0, failed = 0;
                    var highLinks = new HashSet<(int, int)>(sim.WireLinks().Where(l => l.HighVoltage).Select(l => (Math.Min(l.From, l.To), Math.Max(l.From, l.To))));
                    var plain = sim.WireLinks().Where(l => !l.HighVoltage && sim.IsPowered(l.From) && sim.IsPowered(l.To)).ToList();   // asked once: each placement re-runs the wiring
                    using (sim.BatchPlacement())
                    foreach (var link in plain)
                    {
                        if (upgraded >= 400) break;
                        if (highLinks.Contains((Math.Min(link.From, link.To), Math.Max(link.From, link.To)))) continue;
                        bool ok = Enumerable.Range(0, sim.SlotCount(link.From)).Any(s => sim.PlaceHighVoltageLine(link.From, s, link.To))
                               || Enumerable.Range(0, sim.SlotCount(link.To)).Any(s => sim.PlaceHighVoltageLine(link.To, s, link.From));
                        foreach (var (end, to) in new[] { (link.From, link.To), (link.To, link.From) })
                        {
                            if (ok) break;
                            int ps = Enumerable.Range(0, sim.SlotCount(end)).Where(i => sim.GetBuilding(end, i) == BuildingType.SolarPanel).DefaultIfEmpty(-1).First();
                            if (ps >= 0) { sim.RemovePanel(end, ps); ok = sim.PlaceHighVoltageLine(end, ps, to); }
                        }
                        if (ok) { upgraded++; highLinks.Add((Math.Min(link.From, link.To), Math.Max(link.From, link.To))); } else failed++;
                    }
                    if (upgraded == 0 && failed > 0) issues.Add($"d{day}: {failed} plain links could not take a high-voltage line");
                }
                Trace(sim, day, "circuits");
                Lap("circuits");
                // still too thin: a second, third and fourth high-voltage circuit on every overloaded high-voltage link (rule B; 200 a day at most)
                if (sim.KnowledgeBlocker(BuildingType.HighVoltageLine) == null && sim.LinesTooThinWarning() != null)
                {
                    int added = 0, refused = 0;
                    // asked once, before placing: each placement dirties the flow, and asking again would solve the whole grid each time
                    var hot = sim.WireLinks().Where(l => l.HighVoltage && l.Built && (sim.IsLineOverloaded(l.From) || sim.IsLineOverloaded(l.To)) && sim.CircuitCount(l.From, l.To, 1) < 4).ToList();
                    using (sim.BatchPlacement())
                    foreach (var link in hot)
                    {
                        if (added >= 200) break;
                        bool ok = sim.PlaceParallelCircuit(link.From, link.To, 1) || sim.PlaceParallelCircuit(link.To, link.From, 1);
                        foreach (var (end, to) in new[] { (link.From, link.To), (link.To, link.From) })
                        {
                            if (ok) break;
                            int ps = Enumerable.Range(0, sim.SlotCount(end)).Where(i => sim.GetBuilding(end, i) == BuildingType.SolarPanel).DefaultIfEmpty(-1).First();
                            if (ps >= 0) { sim.RemovePanel(end, ps); ok = sim.PlaceParallelCircuit(end, to, 1); }
                        }
                        if (ok) added++; else refused++;
                    }
                    if (added == 0 && refused > 0) issues.Add($"d{day}: {refused} overloaded links could not take another circuit");
                }
                Trace(sim, day, "tick");
                Lap("tick");
                districtAvailableAvgW = 0.0;
                for (int q = 0; q < 4; q++) { sim.Tick(6.0); districtAvailableAvgW += 0.25 * sim.Districts().Sum(d => sim.DistrictInfo(d.Tile, d.Slot).AvailableW); if (Environment.GetEnvironmentVariable("KA_AUDITTRACE") == "1") { var di = sim.Districts().Select(d => sim.DistrictInfo(d.Tile, d.Slot)).ToList(); TestContext.Progress.WriteLine($"TRACEDIST d{day} q{q} n {di.Count} brownout {di.Count(x => x.Brownout)} demand {di.Sum(x => x.DemandW):0.###e0} served {di.Sum(x => x.ServedW):0.###e0} avail {di.Sum(x => x.AvailableW):0.###e0} storeH {(di.Count == 0 ? 0 : di.Average(x => x.StoreWh / Math.Max(1.0, x.DemandW))):0.#}"); } }
                Trace(sim, day, "check");
                Lap("check");
                Check(sim, day, issues);
                for (int m = 1; m <= sim.MilestonesReached && m <= 10; m++)
                    if (reached[m] < 0)
                    {
                        reached[m] = day; at[m] = $"{Snapshot(sim)}, {sim.WireLinks().Count()} links, {(wall.Elapsed.TotalSeconds - dayStartS):F1} s for that day"; issues.AddRange(SaveRoundTrip(sim, world, m));
                        SaveSnap(Environment.GetEnvironmentVariable("KA_SNAPDIR"), world, m, new AuditSnap
                        {
                            Home = home, Day = day, Cursor = cursor, Reached = reached, At = at, Issues = issues.ToList(), DistrictAvailableAvgW = districtAvailableAvgW,
                            BuiltTier = builtTier.Select(kv => new[] { kv.Key, kv.Value }).ToList(), Islands = islandTiles.ToArray(), Unpowerable = unpowerable.ToArray(),
                            SeaBuilt = seaBuilt.ToArray(), DriverRefused = drivers.Refused, DriverAluminiumKg = drivers.AluminiumGivenKg, RectennasRefused = drivers.RectennasRefused,
                            State = sim.CaptureState(),
                        });
                    }
                if (wall.Elapsed.TotalMinutes > double.Parse(Environment.GetEnvironmentVariable("KA_AUDITMIN") ?? "12"))
                {
                    stuck = $"wall-clock cap at day {day}";
                    // where it stopped, to go on from (or to profile that day) next time
                    SaveSnap(Environment.GetEnvironmentVariable("KA_SNAPDIR"), world, -1, new AuditSnap
                    {
                        Home = home, Day = day, Cursor = cursor, Reached = reached, At = at, Issues = issues.ToList(), DistrictAvailableAvgW = districtAvailableAvgW,
                        BuiltTier = builtTier.Select(kv => new[] { kv.Key, kv.Value }).ToList(), Islands = islandTiles.ToArray(), Unpowerable = unpowerable.ToArray(),
                        SeaBuilt = seaBuilt.ToArray(), DriverRefused = drivers.Refused, DriverAluminiumKg = drivers.AluminiumGivenKg, RectennasRefused = drivers.RectennasRefused,
                        State = sim.CaptureState(),
                    });
                    break;
                }
            }
            // one game tick as the runner steps it (0.25 h chunks inside a 25 ms frame budget), on the colony as it stands at the end
            var whole = SimProfile.Seconds().ToList();
            SimProfile.Reset();
            // a whole day of ticks: noon, with lines at their limit, costs far more than night (8 ticks at whatever hour the run stopped misled, 2026-12-09)
            const int dayTicks = 96;
            var tickWatch = new System.Diagnostics.Stopwatch();
            double worstMs = 0.0, worstHour = 0.0, totalMs = 0.0, firstMs = 0.0; string worstParts = null;
            for (int i = 0; i < dayTicks; i++)
            {
                var before = SimProfile.On ? SimProfile.Seconds().ToDictionary(kv => kv.Key, kv => kv.Value) : null;
                tickWatch.Restart();
                sim.Tick(0.25);
                double ms = tickWatch.Elapsed.TotalMilliseconds;
                totalMs += ms;
                if (ms > worstMs)
                {
                    worstMs = ms; worstHour = sim.TimeHours % 24.0;
                    if (before != null) worstParts = string.Join(", ", SimProfile.Seconds().Select(kv => (kv.Key, D: kv.Value - (before.TryGetValue(kv.Key, out double b) ? b : 0.0))).OrderByDescending(x => x.D).Take(10).Select(x => $"{x.Key} {x.D * 1000.0:0.0} ms"));
                }
                if (i == 0)
                {
                    // the first tick after the day's building pays for what the building changed (rewiring, factoring, route searches): shown on its own
                    firstMs = ms;
                    if (SimProfile.On) report.Add($"{world}: the first tick after the day's building costs {ms:F1} ms: " + string.Join(", ", SimProfile.Seconds().OrderByDescending(kv => kv.Value).Take(10).Select(kv => $"{kv.Key} {kv.Value * 1000.0:0.0} ms")));
                    SimProfile.Reset();
                }
            }
            report.Add($"{world}: a 0.25 h tick over day {day} costs {totalMs / dayTicks:F1} ms on average ({(totalMs - firstMs) / (dayTicks - 1):F1} ms without the first), worst {worstMs:F1} ms (at clock hour {worstHour:0.0}) (runner budget 25 ms per frame)"
                + (SimProfile.On ? "; per tick: " + string.Join(", ", SimProfile.Seconds().OrderByDescending(kv => kv.Value).Take(12).Select(kv => $"{kv.Key} {kv.Value * 1000.0 / (dayTicks - 1):0.0} ms")) : ""));
            if (worstParts != null) report.Add($"{world}: the worst tick ({worstMs:F1} ms): {worstParts}");
            SimProfile.Reset();
            foreach (var kv in whole) SimProfile.Stop(kv.Key, System.Diagnostics.Stopwatch.GetTimestamp() - (long)(kv.Value * System.Diagnostics.Stopwatch.Frequency));
            int next = sim.MilestonesReached + 1;
            if (sim.MilestonesReached < 10)
                stuck ??= $"day cap {maxDays}";
            report.Add($"  sea: {sites.Count - land.Count} shallow-sea tiles, {seaBuilt.Count} built with floating panels ({CountFloating(sim)} floating panels){(floatBlocked != null ? $"; floating solar refused: {floatBlocked}" : "")}");
            report.Add($"  islands: {islandTiles.Count} island tiles built, {sim.Districts().Count(d => islandTiles.Contains(d.Tile))} island Districts, island District use {sim.IslandDistrictTakenW:0.###e0} W");
            report.Add("  space: " + SpaceLine(sim, drivers));
            report.Add("  orbital arithmetic: " + OrbitalArithmetic(sim));
            report.Add($"{world}: landing {home}, Type I target {sim.TypeITargetW:0.###e0} W, ended day {day}, day-average power {sim.DayAveragePowerW:0.###e0} W, milestones {sim.MilestonesReached}, {Snapshot(sim)}, wall {wall.Elapsed.TotalSeconds:0} s");
            // every watt the colony counts flows into the lander tile, and a link between two tiles carries at most one high-voltage line's rating
            // (parallel lines don't add: the edge keeps the larger), so this is the most that can reach the colony from other tiles
            double intake = sphere.Neighbors[home].Length * PlanetSimulation.LineCapacityHighW;
            var WirableFromHome = new HashSet<int> { home }; { var q = new Queue<int>(); q.Enqueue(home); while (q.Count > 0) { int a = q.Dequeue(); foreach (int nb in sphere.Neighbors[a]) if (Wirable(sim, nb) && WirableFromHome.Add(nb)) q.Enqueue(nb); } }
            report.Add($"  land: {land.Count} land tiles by distance, {builtTier.Count} built, {unpowerable.Count} the wiring helper could not reach ({unpowerable.Count(t => !WirableFromHome.Contains(t))} of them beyond deep ocean: no wirable path from the lander), {land.Count(t => !builtTier.ContainsKey(t) && !unpowerable.Contains(t))} never tried");
            report.Add($"  lander-tile intake ceiling: {sphere.Neighbors[home].Length} links x {PlanetSimulation.LineCapacityHighW:0.###e0} W = {intake:0.###e0} W; first milestone above it: M{Enumerable.Range(1, 10).FirstOrDefault(m => Kardashev.PowerForMilestone(m, sim.TypeITargetW) > intake)}");
            for (int m = 1; m <= 10; m++)
                report.Add($"  M{m} ({Kardashev.PowerForMilestone(m, sim.TypeITargetW):0.###e0} W): {(reached[m] >= 0 ? "day " + reached[m] + " (" + at[m] + ")" : m == next ? "STUCK (" + stuck + "; " + Why(sim) + ")" : "-")} | unlocks: {UnlocksAt(m)}");
            report.Add("  issues: " + (issues.Count == 0 ? "none" : string.Join(" | ", issues.Distinct().Take(30))));
            report.Add("  " + Stellar(sim, world));
            Lap(null);
            if (SimProfile.On) report.Add("  driver: " + string.Join(", ", laps.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value:0.0}s")));
            if (SimProfile.On) report.Add("  profile: " + string.Join(", ", SimProfile.Seconds().OrderByDescending(kv => kv.Value).Take(14).Select(kv => $"{kv.Key} {kv.Value:0.0}s")));
            return string.Join(Environment.NewLine, report);
        }

        /// <summary>Districts (Metropolises), panels, and the share of built tiles (tiles with panels) inside some District's radius.</summary>
        static string Snapshot(PlanetSimulation sim)
        {
            int built = 0, covered = 0;
            for (int t = 0; t < sim.TileCount; t++)
            {
                if (!Enumerable.Range(0, sim.SlotCount(t)).Any(s => sim.GetBuilding(t, s) == BuildingType.SolarPanel)) continue;
                built++;
                if (sim.DistrictServing(t, out _, out _)) covered++;
            }
            var ds = sim.Districts().ToList();
            return $"{ds.Count} districts ({ds.Count(d => d.Metropolis)} metro), {CountPanels(sim)} panels, {(built == 0 ? 0.0 : 100.0 * covered / built):0}% of {built} built tiles in a radius, district use {sim.DistrictServedW:0.###e0} W";
        }

        /// <summary>Where the game lets a DC wire end: buildable land or shallow sea (never deep ocean or wetland; PlanetSimulation.CanLink).</summary>
        /// <summary>What the audit needs to go on from a milestone (or from where a capped run stopped, <c>-day&lt;n&gt;</c>): the game's own save and the bot's state.</summary>
        sealed class AuditSnap
        {
            public int Home, Day, Cursor, DriverRefused, RectennasRefused;
            public double DistrictAvailableAvgW, DriverAluminiumKg;
            public int[] Reached, Islands, Unpowerable, SeaBuilt;
            public string[] At;
            public List<string> Issues;
            public List<int[]> BuiltTier;
            public SimulationState State;
        }

        // Snapshots are files for the dotnet runner only (System.Text.Json); in the Unity editor the audit runs whole.
        static void SaveSnap(string dir, string world, int m, AuditSnap snap)
        {
#if !UNITY_2017_1_OR_NEWER
            if (string.IsNullOrEmpty(dir)) return;
            System.IO.Directory.CreateDirectory(dir);
            string path = System.IO.Path.Combine(dir, m < 0 ? $"{world.Replace(' ', '_')}-day{snap.Day}.json" : $"{world.Replace(' ', '_')}-M{m}.json");
            using (var f = System.IO.File.Create(path)) System.Text.Json.JsonSerializer.Serialize(f, snap, SnapJson);
            TestContext.Progress.WriteLine($"snapshot: {path}");
#endif
        }

        static AuditSnap LoadSnap(string path, string world)
        {
#if !UNITY_2017_1_OR_NEWER
            if (string.IsNullOrEmpty(path)) return null;
            if (!System.IO.Path.GetFileName(path).StartsWith(world.Replace(' ', '_') + "-")) return null;   // a snapshot of another planet: this one starts fresh
            using (var f = System.IO.File.OpenRead(path)) return System.Text.Json.JsonSerializer.Deserialize<AuditSnap>(f, SnapJson);
#else
            return null;
#endif
        }

#if !UNITY_2017_1_OR_NEWER
        static readonly System.Text.Json.JsonSerializerOptions SnapJson = new System.Text.Json.JsonSerializerOptions
        { IncludeFields = true, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };
#endif

        sealed class DriverState { public int Refused; public double AluminiumGivenKg; public int RectennasRefused; public double GroundShare; }

        /// <summary>
        /// M8 and M9 like a god (late-milestones.md §4): Mass Drivers once they open, up to 20 a day until they draw about 1 % of the colony's power, each on a powered tile with its ring cleared of panels
        /// and a day's aluminium in its depot (they run on spare power only); Rectennas once those open, one a day while the free launched aluminium would
        /// fill more than the ones standing, each given all the collector film it can take. New Rectennas go up only once the ground is nearly full
        /// (90 % of the panel sites built), on the lowest-yield powered land tiles first: a rectenna takes ~4 × a region's power per m², so the
        /// cloudiest panel ground is what it should replace (director 2026-12-09, the late route on Viridia).
        /// </summary>
        /// <summary>Every solar parameter measured, and the base latitude recorded, as a player who ran the measurements would have them.</summary>
        internal static void MeasureTheLight(PlanetSimulation sim)
        {
            foreach (KardashevAscent.Simulation.Solar.SolarParameter p in Enum.GetValues(typeof(KardashevAscent.Simulation.Solar.SolarParameter)))
                if (p != KardashevAscent.Simulation.Solar.SolarParameter.Latitude) sim.Parameters.MarkMeasured(p);
            if (!sim.IsParameterKnown(KardashevAscent.Simulation.Solar.SolarParameter.Latitude, sim.BaseTileId))
                sim.Notebook.RecordLatitude(sim.BaseTileId, sim.Sphere.Latitude(sim.BaseTileId) * 180.0 / Math.PI, "noon shadow (audit bot)");
        }

        /// <summary>
        /// How much light a tile's panels get over a year, for ranking only: the yearly mean of the cloud factor (12 points) × the cosine of the
        /// latitude, floored at 0.3 (equator-facing tilted panels lose less than the cosine toward the poles).
        /// </summary>
        static double YieldIndex(PlanetSimulation sim, int t)
        {
            double clouds = 0.0;
            for (int i = 0; i < 12; i++) clouds += sim.CloudFactor(t, 2.0 * Math.PI * i / 12.0) / 12.0;
            return clouds * Math.Max(0.3, Math.Cos(sim.Sphere.Latitude(t)));
        }

        static void LaunchAndBeam(PlanetSimulation sim, List<int> land, DriverState st, List<string> issues, int day, bool groundNearlyFull)
        {
            // drivers sized to about 1 % of the colony's power [rule, bot only; director 2026-12-09], up to 20 new a day
            int maxDrivers = Math.Max(40, (int)Math.Ceiling(0.01 * sim.DayAveragePowerW / PlanetSimulation.MassDriverRatingW));
            double perDayKg = PlanetSimulation.MassDriverRatingW * 86400.0 / sim.MassDriverEnergyPerKgJ;
            if (sim.KnowledgeBlocker(BuildingType.MassDriver) == null)
            {
                int placed = 0;
                using (sim.BatchPlacement())
                foreach (int t in land.Where(sim.IsPowered).Skip(7).ToList())
                {
                    if (placed >= 20 || sim.MassDrivers().Count() >= maxDrivers) break;
                    if (sim.MassDrivers().Any(d => d.Tile == t) || sim.Districts().Any(d => d.Tile == t) || sim.Rectennas().Any(r => r.Tile == t)) continue;
                    if (TryPlaceClearing(sim, t, BuildingType.MassDriver, sim.PlaceMassDriver)) placed++; else st.Refused++;
                }
                if (placed > 0) sim.WireAllBuildings();
                foreach (var d in sim.MassDrivers())
                {
                    double need = 1.2 * perDayKg - sim.KgAt(d.Tile, Material.Aluminium);
                    if (need > 0.0) { sim.PutMaterials(d.Tile, Material.Aluminium, need); st.AluminiumGivenKg += need; }
                }
            }
            if (sim.KnowledgeBlocker(BuildingType.Rectenna) == null)
            {
                double collectorW = sim.CollectorWPerM2;
                var standing = sim.Rectennas().ToList();
                foreach (var r in standing)
                {
                    var info = sim.RectennaInfo(r.Tile, r.Slot);
                    if (collectorW > 0.0 && info.CollectorM2 * collectorW < info.CapW) sim.AssignCollectors(r.Tile, r.Slot, info.CapW / collectorW - info.CollectorM2);
                }
                bool more = groundNearlyFull && sim.FreeLaunchedAluminiumKg * collectorW > 0.0 && standing.All(r => { var i = sim.RectennaInfo(r.Tile, r.Slot); return i.OutputW >= 0.999 * i.CapW; });
                if (more)
                {
                    bool ok = false;
                    using (sim.BatchPlacement())
                    foreach (int t in land.Where(sim.IsPowered).Skip(7).OrderBy(x => YieldIndex(sim, x)).ThenBy(x => x).ToList())
                    {
                        if (sim.MassDrivers().Any(d => d.Tile == t) || sim.Districts().Any(d => d.Tile == t) || sim.Rectennas().Any(r => r.Tile == t)) continue;
                        if (ok = TryPlaceClearing(sim, t, BuildingType.Rectenna, sim.PlaceRectenna)) break;
                    }
                    if (ok) sim.WireAllBuildings(); else st.RectennasRefused++;
                }
            }
        }

        /// <summary>
        /// Place a big building on a tile, taking its panels down if the slots are full. The slots it leaves free get panels again, and so does the
        /// whole tile when the building still doesn't fit (before, a failed placement left the tile bare: a 10-minute Viridia M9 run lost 4/5 of its
        /// panels to 2,077 refused Mass Drivers).
        /// </summary>
        static bool TryPlaceClearing(PlanetSimulation sim, int t, BuildingType type, Func<int, int, bool> place)
        {
            for (int s = 0; s < sim.SlotCount(t); s++) if (place(t, s)) return true;
            if (sim.GetTile(t).IsWater) return false;
            for (int s = 0; s < sim.SlotCount(t); s++) if (sim.GetBuilding(t, s) == BuildingType.SolarPanel) sim.RemovePanel(t, s);
            bool ok = false;
            for (int s = 0; s < sim.SlotCount(t) && !ok; s++) ok = place(t, s);
            var (tilt, azimuth) = Facing(sim, t);
            for (int s = 0; s < sim.SlotCount(t); s++) if (sim.CanPlace(BuildingType.SolarPanel, t, s)) sim.PlacePanel(t, s, tilt, azimuth);
            return ok;
        }

        static string SpaceLine(PlanetSimulation sim, DriverState st)
        {
            var rect = sim.Rectennas().Select(r => sim.RectennaInfo(r.Tile, r.Slot)).ToList();
            double al = sim.LaunchedKg(Material.Aluminium), all = Materials.All.Sum(m => sim.LaunchedKg(m));
            return $"{sim.MassDrivers().Count()} Mass Drivers using {sim.MassDriverUsedW:0.###e0} W now ({st.Refused} placements refused), launched {all:0.###e0} kg ({al:0.###e0} kg aluminium, "
                + $"{st.AluminiumGivenKg:0.###e0} kg put in their depots); {rect.Count} Rectennas ({st.RectennasRefused} placements refused; ground {st.GroundShare * 100.0:0} % built, they start at 90 %) with {rect.Sum(r => r.CollectorM2):0.###e0} m² of collectors giving {rect.Sum(r => r.OutputW):0.###e0} W "
                + $"(cap {rect.Sum(r => r.CapW):0.###e0} W), of it reaching the lander {sim.OrbitalPowerW():0.###e0} W (a District in range uses it first; that counts in K too), free launched aluminium {sim.FreeLaunchedAluminiumKg:0.###e0} kg";
        }

        /// <summary>What M10 would take by orbital power alone, from the game's own numbers (the placeholders in late-milestones.md §5 included).</summary>
        static string OrbitalArithmetic(PlanetSimulation sim)
        {
            double gapW = Math.Max(0.0, sim.TypeITargetW - sim.DayAveragePowerW);
            double perM2 = sim.CollectorWPerM2, perKgJ = sim.MassDriverEnergyPerKgJ;
            int t = sim.Rectennas().Select(r => r.Tile).DefaultIfEmpty(sim.BaseTileId).First();
            double capW = sim.RectennaCapW(t);
            double areaM2 = perM2 > 0.0 ? gapW / perM2 : double.PositiveInfinity, kg = areaM2 * SpaceIndustry.CollectorArealDensityKgPerM2;
            double driverKgPerDay = PlanetSimulation.MassDriverRatingW * 86400.0 / perKgJ;
            return $"the M10 gap is {gapW:0.###e0} W; v_esc {sim.EscapeVelocityMs:0} m/s, {perKgJ:0.###e0} J/kg to launch, one {PlanetSimulation.MassDriverRatingW / 1e9:0} GW driver throws {driverKgPerDay:0.###e0} kg/day; "
                + $"collectors give {perM2:0.#} W/m² (flux {sim.OrbitalFluxWm2:0} W/m²), so the gap needs {areaM2:0.###e0} m² = {kg:0.###e0} kg of aluminium launched, "
                + $"{kg * perKgJ:0.###e0} J ({kg / driverKgPerDay:0.###e0} driver-days, {kg / driverKgPerDay / 365.0 / 40.0:0.#} years with 40 drivers), and {gapW / Math.Max(capW, 1.0):0.###e0} Rectennas at {capW:0.###e0} W each "
                + $"({sim.TileCount} tiles on the planet)";
        }

        static bool Wirable(PlanetSimulation sim, int t) { TerrainType g = sim.GetTile(t).Terrain; return Terrains.IsBuildableLand(g) || g == TerrainType.ShallowOcean; }

        /// <summary>
        /// Wire a tile to the grid along the shortest path of wirable tiles, crossing shallow sea with DC wire as a player may (the old helper kept to land,
        /// one hop a call, and left every tile beyond a strait unbuilt). False when no such path reaches the grid: deep ocean all round is a game limit.
        /// </summary>
        static bool WireToGrid(PlanetSimulation sim, HexSphere sphere, int tile) => sim.IsPowered(tile) || (WireTo(sim, sphere, tile, sim.IsPowered) && sim.IsPowered(tile));

        /// <summary>Wire a tile along the shortest path of wirable tiles to the nearest tile <paramref name="goalTile"/> accepts. False when none is reachable.</summary>
        static bool WireTo(PlanetSimulation sim, HexSphere sphere, int tile, Func<int, bool> goalTile)
        {
            if (!Wirable(sim, tile)) return false;
            var prev = new Dictionary<int, int> { [tile] = -1 };
            var queue = new Queue<int>(); queue.Enqueue(tile);
            int goal = -1;
            while (queue.Count > 0 && goal < 0)
            {
                int a = queue.Dequeue();
                foreach (int nb in sphere.Neighbors[a])
                {
                    if (prev.ContainsKey(nb) || !Wirable(sim, nb)) continue;
                    prev[nb] = a;
                    if (goalTile(nb)) { goal = nb; break; }
                    queue.Enqueue(nb);
                }
            }
            if (goal < 0) return false;
            for (int b = goal, a = prev[goal]; a >= 0; b = a, a = prev[a])
                if (sim.CircuitCount(a, b, 0) == 0 && sim.CircuitCount(a, b, 1) == 0 && !sim.PlaceWire(b, a, false)) return false;
            return true;
        }

        static int CountFloating(PlanetSimulation sim) => sim.WireableBuildings().Count(b => b.Type == BuildingType.FloatingSolar);

        /// <summary>Land tiles out from the lander, then shallow-sea tiles the same way (floating panels; built after the land: the 2026-12-09
        /// run that mixed them reached only M8 by day 127 on Viridia, with 188 sea tiles cut off as islands).</summary>
        static List<int> SitesByDistance(PlanetSimulation sim, HexSphere sphere, int home)
        {
            var order = new List<int>(); var sea = new List<int>();
            var seen = new HashSet<int> { home };
            var queue = new Queue<int>();
            queue.Enqueue(home);
            while (queue.Count > 0)
            {
                int a = queue.Dequeue();
                TerrainType g = sim.GetTile(a).Terrain;
                if (!sim.GetTile(a).IsWater) order.Add(a); else if (g == TerrainType.ShallowOcean) sea.Add(a);
                foreach (int nb in sphere.Neighbors[a]) if (seen.Add(nb)) queue.Enqueue(nb);
            }
            order.AddRange(sea);
            return order;
        }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PlanetSimulation, Dictionary<int, (double Tilt, double Azimuth)>> facings = new System.Runtime.CompilerServices.ConditionalWeakTable<PlanetSimulation, Dictionary<int, (double, double)>>();

        /// <summary>
        /// The bot's panel angles on a tile (2026-12-09; before: 0.35 rad facing south everywhere): facing the equator, tilted flat or at the tile's latitude,
        /// whichever makes more in a year here (worked out once a tile).
        /// </summary>
        static (double Tilt, double Azimuth) Facing(PlanetSimulation sim, int t)
        {
            var memo = facings.GetOrCreateValue(sim);
            if (memo.TryGetValue(t, out var known)) return known;
            double lat = sim.GetTile(t).Latitude, az = KardashevAscent.Simulation.Solar.PanelModel.EquatorFacingAzimuth(lat);
            double Year(double tilt) { double[] m = sim.MonthlyEnergyWh(t, tilt, az); return m == null ? 0.0 : m.Sum(); }
            var best = (Tilt: 0.0, Azimuth: az);
            if (!sim.GetTile(t).IsWater && Year(Math.Abs(lat)) > Year(0.0)) best = (Math.Abs(lat), az);
            else if (sim.GetTile(t).IsWater) best = (Math.Min(Math.Abs(lat), 0.35), az);   // no yield table on water: a modest equator-facing tilt
            memo[t] = best;
            return best;
        }

        static bool HasPanel(PlanetSimulation sim, int t) => Enumerable.Range(0, sim.SlotCount(t)).Any(s => sim.GetBuilding(t, s) == BuildingType.SolarPanel);

        static int CountPanels(PlanetSimulation sim)
        {
            int n = 0;
            for (int t = 0; t < sim.TileCount; t++) for (int s = 0; s < sim.SlotCount(t); s++) if (sim.GetBuilding(t, s) == BuildingType.SolarPanel) n++;
            return n;
        }

        static string Why(PlanetSimulation sim) =>
            $"thin lines: {sim.LinesTooThinWarning() ?? "none"}; generation {sim.GenerationW:0.###e0} W, demand {sim.DemandW:0.###e0} W, panel tier {PanelTiers.All[sim.PanelTier].Name}; "
            + $"links {sim.WireLinks().Count(l => !l.HighVoltage)} plain / {sim.WireLinks().Count(l => l.HighVoltage)} HV, worst tile {sim.ThinLinesTile} carries {sim.LineFlowW(sim.ThinLinesTile):0.###e0} of {sim.LineCapacityW(sim.ThinLinesTile):0.###e0} W; "
            + Stranded(sim);

        static readonly bool tracing = Environment.GetEnvironmentVariable("KA_AUDITTRACE") == "1";
        static int lastIsland = -1;
        /// <summary>KA_AUDITTRACE=1: print the step after which panels first end up off the lander grid.</summary>
        static void Trace(PlanetSimulation sim, int day, string before)
        {
            if (!tracing) return;
            int n = 0;
            for (int t = 0; t < sim.TileCount; t++)
                if (sim.IsOnElectricalIsland(t)) n += Enumerable.Range(0, sim.SlotCount(t)).Count(s => sim.GetBuilding(t, s) == BuildingType.SolarPanel);
            if (n != lastIsland) TestContext.Progress.WriteLine($"trace d{day} before {before}: {n} island panels, {sim.ElectricalNetworkCount} networks, {sim.WireLinks().Count(l => l.HighVoltage)} HV");
            lastIsland = n;
        }

        /// <summary>Where generation that never counts goes: panel tiles off the lander grid, curtailed power, and what the colony's demand chases.</summary>
        static string Stranded(PlanetSimulation sim)
        {
            int islandTiles = 0, islandPanels = 0;
            for (int t = 0; t < sim.TileCount; t++)
            {
                int p = Enumerable.Range(0, sim.SlotCount(t)).Count(s => sim.GetBuilding(t, s) == BuildingType.SolarPanel);
                if (p > 0 && sim.IsOnElectricalIsland(t)) { islandTiles++; islandPanels += p; }
            }
            return $"stranded: {islandPanels} panels on {islandTiles} island tiles ({sim.StrandedGenerationW:0.###e0} W, warning: {sim.StrandedGenerationWarning() ?? "none"}), curtailed {sim.CurtailedW:0.###e0} W, colony day-average generation {sim.Colony.AverageGenerationW:0.###e0} W, demand target {sim.Colony.TargetW:0.###e0} W, {sim.ElectricalNetworkCount} networks";
        }

        static void Check(PlanetSimulation sim, int day, List<string> issues)
        {
            if (double.IsNaN(sim.DayAveragePowerW) || double.IsInfinity(sim.DayAveragePowerW)) issues.Add($"d{day}: day-average power is {sim.DayAveragePowerW}");
            if (double.IsNaN(sim.GenerationW)) issues.Add($"d{day}: generation is NaN");
            foreach (Material m in Materials.All)
            {
                double kg = sim.Materials[m];
                if (double.IsNaN(kg) || kg < -1e-6) issues.Add($"d{day}: {m} stock {kg}");
            }
        }

        /// <summary>Save at this milestone and load into a fresh world of the same planet: the milestone, panels and stock must come back, and a day must run.</summary>
        static IEnumerable<string> SaveRoundTrip(PlanetSimulation sim, string world, int m)
        {
            var found = new List<string>();
            try
            {
                SimulationState state = sim.CaptureState();
                var (again, _) = BalanceBot.NewGameWorld(world, sim.BaseTileId);
                again.RestoreState(state);
                if (again.MilestonesReached != sim.MilestonesReached) found.Add($"M{m} save: milestones {again.MilestonesReached} after load, {sim.MilestonesReached} before");
                if (CountPanels(again) != CountPanels(sim)) found.Add($"M{m} save: panels {CountPanels(again)} after load, {CountPanels(sim)} before");
                foreach (Material mat in Materials.All)
                    if (Math.Abs(again.Materials[mat] - sim.Materials[mat]) > 1e-3 * Math.Max(1.0, Math.Abs(sim.Materials[mat]))) { found.Add($"M{m} save: {mat} {again.Materials[mat]:0.###} after load, {sim.Materials[mat]:0.###} before"); break; }
                again.Tick(24.0);
                if (double.IsNaN(again.DayAveragePowerW)) found.Add($"M{m} save: NaN power a day after loading");
            }
            catch (Exception e) { found.Add($"M{m} save/load threw {e.GetType().Name}: {e.Message}"); }
            return found;
        }

        /// <summary>The stellar stage as GameFlow starts it after planet M10 (StarSystem.FromPlanet with the planet's Type I target), stepped to the Dyson milestone.</summary>
        static string Stellar(PlanetSimulation sim, string world)
        {
            try
            {
                var stage = new StellarStage(StarSystem.FromPlanet(BalanceBot.NewGameRecord(world.StartsWith("Mars", StringComparison.Ordinal) ? "mars" : "viridia").ToSolarParams(), sim.TypeITargetW));
                // as GameFlow does at the hand-off: what the Mass Drivers launched seeds S1
                var (al, other) = sim.LaunchedMass();
                double factories0 = stage.Factories, film0 = stage.CollectorMassKg;
                stage.SeedFromLaunch(al, other);
                string start = $"S1 starts with {stage.Factories:0.###} factories (without launches {factories0:0.###}) and {stage.CollectorMassKg:0.###e0} kg of collector film (without {film0:0.###e0}), from {al:0.###e0} kg aluminium and {other:0.###e0} kg other launched; ";
                var marks = new List<string>(); int seen = stage.StageMilestones;
                double years = 0.0;
                while (!stage.DysonReached && years < 1000.0)
                {
                    stage.Step(StellarStage.StepYears); years += StellarStage.StepYears;
                    if (double.IsNaN(stage.CapturedShare)) return $"stellar: NaN captured share at year {years:0.0}";
                    if (stage.StageMilestones > seen) { seen = stage.StageMilestones; marks.Add($"S{seen} y{years:0.0}"); }
                }
                return $"stellar: {start}{(stage.DysonReached ? $"Dyson milestone at year {years:0.0}" : "no Dyson milestone in 1000 years")}; stage milestones {(marks.Count == 0 ? "none" : string.Join(", ", marks))}";
            }
            catch (Exception e) { return $"stellar: threw {e.GetType().Name}: {e.Message}"; }
        }
    }
}
