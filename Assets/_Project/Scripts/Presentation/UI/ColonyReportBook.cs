using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using KardashevAscent.Presentation.Game;
using KardashevAscent.Presentation.Planet;
using KardashevAscent.Simulation.Civilization;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Robots;
using KardashevAscent.Simulation.Resources;
using Material = KardashevAscent.Simulation.Resources.Material;
using UnityEngine;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// The colony report book (roadmap I4, IN-05): one page per game day, written at dawn at the base tile (or every 24 h on a tidally locked
    /// planet, and after 1.5 days on a planet whose base has no dawn). A page is the difference between two snapshots of the public simulation
    /// readouts plus a few sampled energy figures. The last <see cref="MaxPages"/> pages are kept in memory only (not saved; a loaded or new game starts an
    /// empty book). Presentation only: no simulation change. The window is <see cref="ReportsWindow"/>.
    /// Each figure says where it comes from: "actual" is a readout or a difference of two readouts; "estimate" is integrated here from per-frame samples
    /// or derived from other figures.
    /// </summary>
    public sealed class ColonyReportBook : MonoBehaviour
    {
        public const int MaxPages = 30;
        const string ToastKey = "kardashev.settings.reporttoast";

        /// <summary>Game setting "Daily report toast" (off by default): show "New report: Day N" at dawn.</summary>
        public static bool ToastEnabled
        {
            get { try { return PlayerPrefs.GetInt(ToastKey, 0) == 1; } catch { return false; } }
            set { try { PlayerPrefs.SetInt(ToastKey, value ? 1 : 0); PlayerPrefs.Save(); } catch { } }
        }

        public static ColonyReportBook Instance { get; private set; }

        /// <summary>Raised when a page is added or the book is cleared.</summary>
        public event Action Changed;

        /// <summary>One open problem on a page, with the navigation action its button runs (the same ones the NEXT STEP card uses).</summary>
        public sealed class Problem
        {
            public string Text, ButtonLabel;
            public Action Go;
        }

        /// <summary>One day's page. Fields say whether they are actual or estimate in the comments; the window repeats that next to each number.</summary>
        public sealed class Page
        {
            public int Day;
            public double StartHours, EndHours;
            // Energy, Wh over the page's span
            /// <summary>Actual: difference of History.TotalGeneratedWh.</summary>
            public double MadeWh;
            /// <summary>Estimate: KardashevPowerW sampled each frame and integrated.</summary>
            public double UsedWh;
            /// <summary>Actual: the simulation's CurtailedWhYesterday (last complete simulation day) when the page was written.</summary>
            public double CurtailedWh;
            /// <summary>Actual: battery charge at the end minus at the start (signed, net of its losses).</summary>
            public double StoredWh;
            // Built (actual: finished buildings by type, end minus start)
            public int PanelsDelta, BuildingsDelta;
            public string BuiltBreakdown = "";
            // Materials
            public readonly List<MaterialLine> Materials = new List<MaterialLine>();
            // Robots
            public int RobotCount, RobotDelta, UpgradesFitted, RobotsLost;
            public string LostCauses = "";
            // Milestones
            public int Milestones, MilestonesGained;
            public double DayAverageW, NextTargetW;
            public readonly List<Problem> Problems = new List<Problem>();

            /// <summary>The DevDriver log line.</summary>
            public string LogLine()
            {
                var sb = new StringBuilder();
                sb.Append($"REPORT day={Day} energy made={MadeWh / 1000.0:0.##}kWh used={UsedWh / 1000.0:0.##}kWh curtailed={CurtailedWh / 1000.0:0.##}kWh stored={StoredWh / 1000.0:0.##}kWh");
                sb.Append($" built=panels{PanelsDelta:+0;-0;+0}/buildings{BuildingsDelta:+0;-0;+0}");
                sb.Append($" robots={RobotCount}({RobotDelta:+0;-0;+0}) upgrades={UpgradesFitted} lost={RobotsLost}");
                sb.Append($" milestones={Milestones}(+{MilestonesGained}) dayavg={DayAverageW:0}W next={NextTargetW:0}W");
                sb.Append(" materials=").Append(Materials.Count == 0 ? "none" : string.Join(",", Materials.Select(m => $"{m.Name}:mined{m.MinedKg:0}/used{m.UsedKg:0}/net{m.NetKg:+0;-0;+0}kg")));
                sb.Append(" problems=").Append(Problems.Count == 0 ? "none" : string.Join(" | ", Problems.Select(p => p.Text)));
                return sb.ToString();
            }
        }

        public struct MaterialLine
        {
            public string Name;
            /// <summary>Actual: DepositMap mined total, end minus start (endless deposits such as sea water are not counted).</summary>
            public double MinedKg;
            /// <summary>Estimate: mined minus net change, so it also holds anything refined, hauled out or made (the simulation does not split it out).</summary>
            public double UsedKg;
            /// <summary>Actual: stock on hand at the end minus at the start.</summary>
            public double NetKg;
        }

        /// <summary>What is compared between two dawns.</summary>
        sealed class Snapshot
        {
            public double Time, MadeWh, BatteryWh;
            public readonly Dictionary<BuildingType, int> Buildings = new Dictionary<BuildingType, int>();
            public readonly double[] Stock = new double[Materials.All.Length];
            public readonly double[] Mined = new double[Materials.All.Length];
            public readonly Dictionary<int, int> RobotModules = new Dictionary<int, int>();
            public int Robots, Wrecks, Milestones;

            public static Snapshot Take(IPlanetSimulation sim)
            {
                var s = new Snapshot { Time = sim.TimeHours, MadeWh = sim.History != null ? sim.History.TotalGeneratedWh : 0.0, BatteryWh = sim.BatteryStoredWh, Milestones = sim.MilestonesReached };
                SimulationState state = sim.CaptureState();
                if (state != null && state.Buildings != null)
                    foreach (BuildingRecord b in state.Buildings)
                    {
                        if (b.UnderConstruction || b.Type == BuildingType.None) continue;
                        s.Buildings.TryGetValue(b.Type, out int n);
                        s.Buildings[b.Type] = n + 1;
                    }
                MaterialStock stock = sim.Materials;
                if (stock != null)
                    foreach (Material m in Materials.All) s.Stock[(int)m] = stock[m];
                if (sim.Deposits != null)
                    foreach (var mined in sim.Deposits.Mined) s.Mined[(int)mined.Material] += mined.Kg;
                Workforce w = sim.Workforce;
                if (w != null)
                {
                    s.Robots = w.Robots.Count;
                    foreach (Robot r in w.Robots) s.RobotModules[r.Id] = (int)r.Modules;
                }
                s.Wrecks = sim.WreckLines().Count;
                return s;
            }
        }

        readonly List<Page> pages = new List<Page>();
        SimulationRunner runner;
        IPlanetSimulation bound;
        Snapshot baseline;
        double lastTime, lastUsedW, usedWh;
        bool lastDay;

        /// <summary>Pages oldest first.</summary>
        public IReadOnlyList<Page> Pages => pages;

        /// <summary>Page <paramref name="n"/> counted from the newest (1 = newest), or null.</summary>
        public Page FromNewest(int n) => n >= 1 && n <= pages.Count ? pages[pages.Count - n] : null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (FindFirstObjectByType<SimulationRunner>() == null || FindFirstObjectByType<ColonyReportBook>() != null)
                return;
            new GameObject("Colony Report Book").AddComponent<ColonyReportBook>();
        }

        void OnEnable() => Instance = this;

        void OnDisable()
        {
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            if (runner == null) runner = FindFirstObjectByType<SimulationRunner>();
            IPlanetSimulation sim = runner != null ? runner.Simulation : null;
            if (sim == null) return;
            if (!ReferenceEquals(sim, bound) || sim.TimeHours < lastTime - 1e-6)
                Bind(sim);
            Advance(sim);
        }

        /// <summary>A new or loaded game: forget the pages and start a baseline now.</summary>
        void Bind(IPlanetSimulation sim)
        {
            bound = sim;
            bool had = pages.Count > 0;
            pages.Clear();
            baseline = Snapshot.Take(sim);
            ResetSamples(sim);
            lastDay = sim.IsDayAtBase;
            if (had) Changed?.Invoke();
        }

        void ResetSamples(IPlanetSimulation sim)
        {
            lastTime = sim.TimeHours;
            lastUsedW = sim.KardashevPowerW;
            usedWh = 0.0;
        }

        void Advance(IPlanetSimulation sim)
        {
            double now = sim.TimeHours;
            double dt = now - lastTime;
            if (dt > 0.0)
            {
                // trapezoid between this frame and the last (the simulation steps in chunks of up to 0.25 h, a frame may hold several)
                usedWh += 0.5 * (lastUsedW + sim.KardashevPowerW) * dt;
            }
            lastTime = now;
            lastUsedW = sim.KardashevPowerW;

            double dayLength = sim.DayLengthHours > 0.0 ? sim.DayLengthHours : 24.0;
            double elapsed = now - baseline.Time;
            bool day = sim.IsDayAtBase;
            bool dawn = day && !lastDay;
            lastDay = day;
            bool due = sim.DayLengthHours > 0.0
                ? (dawn && elapsed >= 0.25 * dayLength) || elapsed >= 1.5 * dayLength
                : elapsed >= dayLength;   // a tidally locked planet has no dawn: every 24 h
            if (due)
                WritePage(sim);
        }

        /// <summary>Write the page for the span since the last baseline, now.</summary>
        void WritePage(IPlanetSimulation sim)
        {
            Snapshot end = Snapshot.Take(sim);
            Page p = Compare(sim, baseline, end, usedWh, pages.Count > 0 ? pages[pages.Count - 1].Day + 1 : 1);
            pages.Add(p);
            while (pages.Count > MaxPages) pages.RemoveAt(0);
            baseline = end;
            ResetSamples(sim);
            Changed?.Invoke();
            if (ToastEnabled)
                HudView.Notice($"New report: Day {p.Day}");
        }

        static Page Compare(IPlanetSimulation sim, Snapshot a, Snapshot b, double usedWh, int day)
        {
            var p = new Page
            {
                Day = day, StartHours = a.Time, EndHours = b.Time,
                MadeWh = Math.Max(0.0, b.MadeWh - a.MadeWh), UsedWh = usedWh, CurtailedWh = sim.CurtailedWhYesterday, StoredWh = b.BatteryWh - a.BatteryWh,
                RobotCount = b.Robots, RobotDelta = b.Robots - a.Robots,
                Milestones = b.Milestones, MilestonesGained = Math.Max(0, b.Milestones - a.Milestones),
                DayAverageW = sim.DayAveragePowerW,
                NextTargetW = b.Milestones >= 10 ? 0.0 : Kardashev.PowerForMilestone(b.Milestones + 1, sim.TypeITargetW),
            };

            // Built: finished buildings by type
            var deltas = new List<(BuildingType Type, int Delta)>();
            foreach (BuildingType t in a.Buildings.Keys.Union(b.Buildings.Keys))
            {
                a.Buildings.TryGetValue(t, out int before); b.Buildings.TryGetValue(t, out int after);
                if (after == before) continue;
                deltas.Add((t, after - before));
                if (t == BuildingType.SolarPanel || t == BuildingType.FloatingSolar) p.PanelsDelta += after - before;
                else p.BuildingsDelta += after - before;
            }
            p.BuiltBreakdown = string.Join(", ", deltas.OrderByDescending(d => Math.Abs(d.Delta)).Take(5).Select(d => $"{d.Delta:+0;-0} {BuildingCatalog.NameOf(d.Type).ToLowerInvariant()}"));

            // Materials: top 5 by the largest of mined, used and net change
            var lines = new List<MaterialLine>();
            foreach (Material m in Materials.All)
            {
                double mined = Math.Max(0.0, b.Mined[(int)m] - a.Mined[(int)m]);
                double net = b.Stock[(int)m] - a.Stock[(int)m];
                double used = Math.Max(0.0, mined - net);
                if (mined < 0.05 && Math.Abs(net) < 0.05) continue;
                lines.Add(new MaterialLine { Name = Materials.Name(m).ToLowerInvariant(), MinedKg = mined, UsedKg = used, NetKg = net });
            }
            p.Materials.AddRange(lines.OrderByDescending(l => Math.Max(l.MinedKg, Math.Max(l.UsedKg, Math.Abs(l.NetKg)))).Take(5));

            // Robots: upgrades fitted (new module bits on robots that were there at both ends), robots lost (new wrecks) and why
            foreach (var kv in b.RobotModules)
                if (a.RobotModules.TryGetValue(kv.Key, out int was))
                    p.UpgradesFitted += PopCount(kv.Value & ~was);
            p.RobotsLost = Math.Max(0, b.Wrecks - a.Wrecks);
            if (p.RobotsLost > 0)
            {
                var wreckLines = sim.WreckLines();
                var causes = new Dictionary<string, int>();
                for (int i = Math.Max(0, wreckLines.Count - p.RobotsLost); i < wreckLines.Count; i++)
                {
                    Match m = Regex.Match(wreckLines[i], @"\(([^,)]+),");
                    string cause = m.Success ? m.Groups[1].Value : "cause unknown";
                    causes.TryGetValue(cause, out int n); causes[cause] = n + 1;
                }
                p.LostCauses = string.Join(", ", causes.Select(kv => $"{kv.Value} {kv.Key}"));
            }

            p.Problems.AddRange(Problems(sim, 3));
            return p;
        }

        static int PopCount(int v)
        {
            int n = 0;
            for (; v != 0; v &= v - 1) n++;
            return n;
        }

        /// <summary>
        /// The top open problems, from the sources the NEXT STEP card uses and in its order: a brownout, buildings not wired, orders that can't
        /// start (with the reach advice for a stuck haul), and building sites no load can reach. Each button only navigates (select a tile, open a window).
        /// </summary>
        static List<Problem> Problems(IPlanetSimulation sim, int max)
        {
            var list = new List<Problem>();
            if (NextStepAdvisor.BrownoutNow(sim))
            {
                string text = NextStepAdvisor.BrownoutText(sim, out bool storage);
                bool capped = storage && NextStepAdvisor.YardsCapped(sim);   // r24: no new yard while 2+ wait for lithium or sodium (the NEXT STEP card names the supply)
                list.Add(new Problem
                {
                    Text = text, ButtonLabel = capped ? null : storage ? "Storage" : "Solar",
                    Go = capped ? (Action)null : () => { PanelPlacer placer = FindFirstObjectByType<PanelPlacer>(); if (placer != null) placer.Mode = storage ? BuildMode.Battery : BuildMode.SolarPanel; },
                });
            }
            var unwired = new List<(int Tile, int Slot, BuildingType Type)>(sim.UnwiredBuildings());
            if (unwired.Count > 0 && list.Count < max)
                list.Add(new Problem
                {
                    Text = unwired.Count == 1 ? "1 building isn't wired, so it makes or uses no power." : $"{unwired.Count} buildings aren't wired, so they make or use no power.",
                    ButtonLabel = "Grid", Go = GridSchematicWindow.OpenUnwiredOnly,
                });
            StallReport stall = StallReport.Of(sim);
            for (int i = 0; i < stall.Reasons.Count && list.Count < max && i < 2; i++)
            {
                var (reason, orders) = stall.Reasons[i];
                string text = $"{orders} order{(orders == 1 ? "" : "s")} can't start: {StallReport.Shorten(reason, 100)}";
                var problem = new Problem { Text = text, ButtonLabel = "Show", Go = WorkforceView.ShowTasks };
                int dest = i == 0 ? NextStepAdvisor.StuckHaulDestination(sim, stall) : -1;
                if (dest >= 0)
                {
                    ReachAdvice reach = ReachAdviceCache.For(sim, dest);
                    int go = ReachAdviceCache.GoTile(reach);
                    string line = ReachAdviceCache.Line(sim, reach);
                    if (line != null) problem.Text += reach.Kind == ReachKind.OneCharger ? " " + line : $" To reach tile {dest}: {line}";
                    if (ReachAdviceCache.IsNearCharger(reach)) { problem.ButtonLabel = ReachAdviceCache.ChargerLabel(reach); problem.Go = ReachAdviceCache.ChargerAction(sim, reach); }
                    else if (go >= 0) { problem.ButtonLabel = $"Go to tile {go}"; problem.Go = () => SelectTile(go); }
                    else if (ReachAdviceCache.NeedsUpgrade(reach)) { problem.ButtonLabel = "Upgrade a robot (G)"; problem.Go = ReachAdviceCache.OpenUpgrades; }
                    else if (ReachAdviceCache.NeedsWire(reach)) { var wire = ReachAdviceCache.PlanWire(sim, reach.Tile); if (wire.Label != null) { problem.ButtonLabel = wire.Label; problem.Go = wire.Action; } }
                }
                list.Add(problem);
            }
            if (list.Count < max)
            {
                var sites = sim.SupplyProblems();
                if (sites != null)
                    foreach (var site in sites)
                    {
                        if (site.Site == sim.BaseTileId || list.Count >= max) continue;
                        ReachAdvice reach = ReachAdviceCache.For(sim, site.Site);
                        int go = ReachAdviceCache.GoTile(reach);
                        string line = ReachAdviceCache.Line(sim, reach);
                        string text = reach.Kind == ReachKind.OneCharger
                            ? $"Site on tile {site.Site} can't be supplied. Build a charger on tile {reach.Tile} to reach it."
                            : $"Site on tile {site.Site} can't be supplied: {StallReport.Shorten(site.Problem, 100)}" + (line != null ? $" ({line})" : "");
                        int target = go >= 0 ? go : site.Site;
                        var problem = new Problem { Text = text, ButtonLabel = "Go", Go = () => SelectTile(target) };
                        if (ReachAdviceCache.IsNearCharger(reach)) { problem.ButtonLabel = ReachAdviceCache.ChargerLabel(reach); problem.Go = ReachAdviceCache.ChargerAction(sim, reach); }
                        if (ReachAdviceCache.NeedsUpgrade(reach)) { problem.ButtonLabel = "Upgrade a robot (G)"; problem.Go = ReachAdviceCache.OpenUpgrades; }
                        else if (ReachAdviceCache.NeedsWire(reach)) { var wire = ReachAdviceCache.PlanWire(sim, reach.Tile); if (wire.Label != null) { problem.ButtonLabel = wire.Label; problem.Go = wire.Action; } }
                        list.Add(problem);
                    }
            }
            return list;
        }

        static void SelectTile(int tile)
        {
            TilePicker picker = FindFirstObjectByType<TilePicker>();
            if (picker != null) picker.Select(tile);
        }
    }
}
