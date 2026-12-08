using System;
using System.Collections.Generic;
using KardashevAscent.Simulation.Logistics;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;

namespace KardashevAscent.Simulation.Game
{
    public sealed partial class PlanetSimulation
    {
        public DebugOptions Debug { get; } = new DebugOptions();

        /// <summary>The milestone level that unlock rules read: the real one, or the top level with the debug switch on.</summary>
        int UnlockLevel => Debug.UnlockAll ? DebugOptions.AllUnlockedLevel : MilestonesReached;

        /// <summary>Called at the start of every step: the switches that keep things topped up.</summary>
        void ApplyDebugOptions()
        {
            if (Debug.InfiniteMaterials)
                foreach (Material m in Resources.Materials.All)
                    if (Materials[m] < DebugOptions.MaterialFloorKg)
                        using (Materials.Because(Resources.MassReason.Debug)) { Materials.Set(m, DebugOptions.MaterialFloorKg); }
            if (Debug.FullBattery && Grid.Battery.CapacityWh > 0.0)
                Grid.Battery.SetStored(Grid.Battery.CapacityWh);
        }

        /// <summary>A robot's load is a small haul below this many kg (statistics, 2026-12-08).</summary>
        public const double SmallHaulKg = 1.0;
        /// <summary>
        /// Robot-hours spent on hauls whose whole load (the lead and its riders) is under <see cref="SmallHaulKg"/>: each robot counts once, while it heads to
        /// the pickup or carries the load. Statistics since this game was started or loaded (not saved).
        /// </summary>
        public double SmallHaulRobotHours { get; private set; }
        /// <summary><see cref="SmallHaulRobotHours"/> by what made the lead order: "Cause to-pickup|loaded made-small|shrunk" (shrunk: the order was planned at 1 kg or more).</summary>
        public IReadOnlyDictionary<string, double> SmallHaulHoursByKind => smallHaulByKind;
        /// <summary><see cref="SmallHaulRobotHours"/> by lead order route: "Cause Material from>to".</summary>
        public IReadOnlyDictionary<string, double> SmallHaulHoursByRoute => smallHaulByRoute;
        readonly Dictionary<string, double> smallHaulByKind = new Dictionary<string, double>();
        readonly Dictionary<string, double> smallHaulByRoute = new Dictionary<string, double>();
        readonly Dictionary<int, (double Kg, HaulOrder Lead)> loadByRobot = new Dictionary<int, (double, HaulOrder)>();

        /// <summary>Add <paramref name="hours"/> to the small-haul statistics for every robot whose haul load is now under <see cref="SmallHaulKg"/>.</summary>
        internal void CountSmallHauls(double hours)
        {
            loadByRobot.Clear();
            foreach (HaulOrder o in haulBook.Orders)
            {
                if (o.RobotId < 0) continue;
                if (loadByRobot.TryGetValue(o.RobotId, out var c)) loadByRobot[o.RobotId] = (c.Kg + o.Kg, o.LeadId < 0 ? o : c.Lead);
                else loadByRobot[o.RobotId] = (o.Kg, o);
            }
            foreach (var kv in loadByRobot)
            {
                if (kv.Value.Kg >= SmallHaulKg) continue;
                HaulOrder lead = kv.Value.Lead;
                SmallHaulRobotHours += hours;
                string kind = $"{lead.Cause} {(lead.Stage == 0 ? "to-pickup" : "loaded")} {(lead.PlannedKg >= SmallHaulKg ? "shrunk" : "made-small")}";
                smallHaulByKind[kind] = (smallHaulByKind.TryGetValue(kind, out double a) ? a : 0.0) + hours;
                string route = $"{lead.Cause} {lead.Material} {lead.FromTile}>{lead.ToTile}";
                smallHaulByRoute[route] = (smallHaulByRoute.TryGetValue(route, out double b) ? b : 0.0) + hours;
            }
        }

        /// <summary>
        /// Debug (not saved): how many times each robot made progress, meaning it delivered a haul or worked at its task's site for a step. The bot's travel check
        /// (2026-12-08) counts a robot as travelling on and on only while this does not change: a charge alone or a task switch alone is not progress.
        /// </summary>
        public int ProgressCount(int robotId) => robotProgress.TryGetValue(robotId, out int n) ? n : 0;
        readonly System.Collections.Generic.Dictionary<int, int> robotProgress = new System.Collections.Generic.Dictionary<int, int>();
        void CountProgress(int robotId) => robotProgress[robotId] = ProgressCount(robotId) + 1;

        /// <summary>Tests: set a tile's depot stock of a material (as if delivered, or rusted away).</summary>
        internal void SetDepotKgForTests(int tileId, Material material, double kg)
        {
            MaterialStock s = StockAt(tileId);
            using (s.Because(Resources.MassReason.Debug)) { s.Set(material, kg); }
        }

        /// <summary>Tests: put a haul order in the book as if planned. Returns its id.</summary>
        internal int AddHaulOrderForTests(int from, int to, Material material, double kg) => haulBook.Add(from, to, material, kg).Id;

        /// <summary>Tests: an order in the book, to set who carries it.</summary>
        internal HaulOrder HaulOrderForTests(int id) => haulBook.Find(id);

        /// <summary>Set the milestone count (tests about what milestones unlock).</summary>
        internal void SetMilestonesForTests(int milestones) => MilestonesReached = milestones;

        public void DebugAddMaterials(double kg)
        {
            if (kg <= 0.0) return;
            Debug.EverUsedTouch();
            foreach (Material m in Resources.Materials.All)
                using (Materials.Because(Resources.MassReason.Debug)) { Materials.Add(m, kg); }
        }

        public bool DebugAddRobot(RobotKind kind)
        {
            Debug.EverUsedTouch();
            return Workforce.AddRobot(kind, BaseTileId) != null;
        }

        public int DebugSurveyAll()
        {
            Debug.EverUsedTouch();
            int n = 0;
            for (int t = 0; t < TileCount; t++)
                if (!GetTile(t).IsWater && !Deposits.IsSurveyed(t))
                {
                    Deposits.MarkSurveyed(t);
                    n++;
                }
            return n;
        }
        /// <summary>Empty the colony battery (a dev command, to see a brownout).</summary>
        public void EmptyBatteryForTests() { Grid.Battery.SetStored(0.0); }

        /// <summary>Make the colony want far more power than it makes (a dev command, to see a brownout).</summary>
        public void ForceBrownoutForTests() { Grid.Battery.SetStored(0.0); Grid.DemandW = Math.Max(Grid.DemandW, 50.0 * Math.Max(1.0, GenerationW)); DemandW = Grid.DemandW; }
    }
}
