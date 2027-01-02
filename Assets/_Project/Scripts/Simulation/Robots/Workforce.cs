using System;
using System.Collections.Generic;

namespace KardashevAscent.Simulation.Robots
{
    /// <summary>
    /// The colony's robots and groups, and the priority automation that hands out work (spec §3–§5, phase 1).
    /// <list type="bullet">
    /// <item>New robots join the automatic group of their kind; when it is full a new one is made (design D-AO).</item>
    /// <item>Each task takes one robot. Every <see cref="Assign"/> an idle robot in a running group takes the most
    /// urgent task it can do (its own priority override, else its group's); ties go by task kind, then task order.</item>
    /// <item>Only a Critical task makes a busy robot drop what it does (spec §5); otherwise robots finish their task.</item>
    /// <item>A group can be interrupted for one temporary task; when that task is gone the group goes back to its
    /// program and re-evaluates. Pausing stops a group's robots. Neither changes the group's settings.</item>
    /// </list>
    /// </summary>
    public sealed class Workforce
    {
        /// <summary>
        /// Robots per group (design D-CAP). PLACEHOLDER value pending the group-capacity decision: it carries no
        /// balance claim. Technology will raise it (D8).
        /// </summary>
        public const int DefaultGroupCapacity = 4; // TBD (D-CAP)

        readonly List<Robot> robots = new List<Robot>();
        readonly List<RobotGroup> groups = new List<RobotGroup>();
        int nextRobotId = 1, nextGroupId = 1;
        int groupCapacity = DefaultGroupCapacity;

        public IReadOnlyList<Robot> Robots => robots;
        public IReadOnlyList<RobotGroup> Groups => groups;

        /// <summary>Most robots a group can hold (at least 1). Lowering it doesn't remove robots already in a group.</summary>
        public int GroupCapacity
        {
            get => groupCapacity;
            set => groupCapacity = Math.Max(1, value);
        }

        /// <summary>Every program is implemented (phase 4).</summary>
        public static bool IsImplemented(OperatingProgram program) => Enum.IsDefined(typeof(OperatingProgram), program);

        // ---- Stage B: task records, reservations, reasons ----

        /// <summary>The task monitor: every open task's state and reason, and recently finished tasks.</summary>
        public TaskBook Tasks { get; } = new TaskBook();

        readonly List<AssignmentChange> changes = new List<AssignmentChange>();
        public const int ChangesKept = 50;

        /// <summary>Recent assignment changes with their reasons, oldest first (spec v2 §4: no silent reassignment).</summary>
        public IReadOnlyList<AssignmentChange> Changes => changes;

        /// <summary>Game time, hours, for the records (set by the colony before each assignment).</summary>
        public double NowHours { get; set; }

        /// <summary>A task has been blocked too long and asks for assistance (the player is told).</summary>
        public event Action<TaskRecord> AssistanceNeeded;

        void Log(Robot r, WorkTask? from, WorkTask? to, string reason)
        {
            changes.Add(new AssignmentChange(NowHours, r.Id, from, to, reason));
            if (changes.Count > ChangesKept) changes.RemoveAt(0);
        }

        /// <summary>A robot leaves its task to look after itself: it remembers the task to go back to.</summary>
        internal void LeftTask(Robot r, string why)
        {
            if (!r.Task.HasValue)
                return;
            if (!r.OnTemporaryTask)
                r.ResumeTask = r.Task;
            Log(r, r.Task, null, why);
        }

        /// <summary>
        /// Reserve a task for a robot (spec v2 §4): it takes it as soon as it is free, before any automatic choice, and
        /// no other robot takes it automatically. One robot per task: an older reservation of the same task is dropped.
        /// </summary>
        public bool Reserve(int robotId, WorkTask task)
        {
            Robot r = GetRobot(robotId);
            if (r == null || !Capable(r, task.Kind))
                return false;
            foreach (Robot other in robots)
                if (other != r && other.ReservedTask.HasValue && other.ReservedTask.Value.Equals(task))
                    other.ReservedTask = null;
            r.ReservedTask = task;
            return true;
        }

        public bool Unreserve(int robotId)
        {
            Robot r = GetRobot(robotId);
            if (r == null || !r.ReservedTask.HasValue)
                return false;
            r.ReservedTask = null;
            return true;
        }

        public Robot ReservedRobotFor(WorkTask task)
        {
            foreach (Robot r in robots)
                if (r.ReservedTask.HasValue && r.ReservedTask.Value.Equals(task)) return r;
            return null;
        }

        bool Paused(Robot r) => GetGroup(r.GroupId).State == GroupState.Paused;

        /// <summary>Milestones reached: they unlock secondary capabilities in <see cref="RobotCatalog"/>.</summary>
        public int Milestones { get; set; }

        bool Capable(Robot r, TaskKind kind) => RobotCatalog.CanDo(r.Kind, kind, Milestones);

        /// <summary>Critical operational damage (spec v2 §7): the robot shuts down until it is repaired at the lander.</summary>
        public bool DamageCritically(int robotId)
        {
            Robot r = GetRobot(robotId);
            if (r == null) return false;
            r.CriticallyDamaged = true;
            r.Task = null;
            r.OnTemporaryTask = false;
            return true;
        }

        /// <summary>The colony's needs at the last assignment (for the Demand program).</summary>
        public ColonyNeeds Needs { get; private set; }

        /// <summary>
        /// Routes and chargers for driving (spec §10). Null: robots don't move (they work any tile from where they
        /// are), as before movement existed.
        /// </summary>
        public Movement Movement { get; set; }

        /// <summary>Is a robot on the task at its tile and not driving (only then does the work count)?</summary>
        public bool IsWorkedOnSite(WorkTask task)
        {
            foreach (Robot r in robots)
                if (r.Task.HasValue && r.Task.Value.Equals(task) && OnSite(r, task)) return true;
            return false;
        }

        bool OnSite(Robot r, WorkTask task) => Movement == null || (!r.IsTravelling && r.Tile == task.Tile);

        /// <summary>The robots on a task (a facility can have several, spec v2 §5).</summary>
        public List<Robot> WorkersOf(WorkTask task)
        {
            var list = new List<Robot>();
            foreach (Robot r in robots)
                if (r.Task.HasValue && r.Task.Value.Equals(task)) list.Add(r);
            return list;
        }

        /// <summary>How many robots a task can take at once (spec v2 §5); null: one each.</summary>
        public Func<WorkTask, int> CapacityOf { get; set; }

        int Capacity(WorkTask t) => CapacityOf != null ? Math.Max(1, CapacityOf(t)) : 1;

        /// <summary>Robots on each task during an assignment; a task is "taken" when it is full.</summary>
        sealed class Staffing
        {
            readonly Dictionary<WorkTask, int> count = new Dictionary<WorkTask, int>();
            readonly Workforce owner;

            public Staffing(Workforce owner) => this.owner = owner;

            public int Of(WorkTask t) => count.TryGetValue(t, out int n) ? n : 0;
            public bool Contains(WorkTask t) => Of(t) >= owner.Capacity(t);
            public bool Has(WorkTask t) => Of(t) > 0;
            public void Add(WorkTask t) => count[t] = Of(t) + 1;
            public void Remove(WorkTask t)
            {
                if (Of(t) > 0) count[t] = Of(t) - 1;
            }
        }

        /// <summary>Free a place on a full task for <paramref name="incoming"/>: the least suited automatic worker lets go.</summary>
        void MakeRoom(WorkTask t, Robot incoming, Staffing taken, string reason)
        {
            Robot leave = null;
            double worst = double.PositiveInfinity;
            foreach (Robot w in WorkersOf(t))
            {
                if (w == incoming || w.OnTemporaryTask || (w.ReservedTask.HasValue && w.ReservedTask.Value.Equals(t)))
                    continue;
                double p = RobotCatalog.Productivity(w, t.Kind, Milestones);
                if (leave == null || p < worst - 1e-12 || (Math.Abs(p - worst) <= 1e-12 && w.Id > leave.Id))
                {
                    leave = w;
                    worst = p;
                }
            }
            if (leave == null)
                return;
            Log(leave, t, null, reason);
            leave.Task = null;
            taken.Remove(t);
        }

        /// <summary>Send a robot to a tile (hybrid movement): it drops its task and drives there, then works from there.</summary>
        /// <summary>Debugging: when set, every order that sets or clears a watched robot's target or route reports here (tests only).</summary>
        public static Action<string> DebugTrace; public static int DebugWatch = -1;
        internal static void Trace(Robot r, string what) { if (DebugTrace != null && r.Id == DebugWatch) DebugTrace($"R{r.Id} tile={r.Tile} route={r.Route.Count} manual={r.ManualTarget} act={r.Activity} {what} | " + string.Join(" < ", System.Linq.Enumerable.Select(System.Linq.Enumerable.Take(new System.Diagnostics.StackTrace(2, false).GetFrames(), 4), f => f.GetMethod().Name))); }

        public bool SendTo(int robotId, int tile)
        {
            Robot r = GetRobot(robotId);
            if (r == null || Movement == null || r.Tile == tile || r.IsShutDown || Movement.RoutesFor(r).Route(r.Tile, tile) == null)
                return false;
            // A robot on charge goes when you send it, if it has the charge to get there and back to a charger
            // keeping 20 % (director 2026-11-14: robots must answer orders); in maintenance it stays.
            if (r.Activity == RobotActivity.Charging)
            {
                if (!InRange(r, new WorkTask(TaskKind.Survey, tile, -1)))
                    return false;
                r.Activity = RobotActivity.None;
                r.Facility = null;
                r.TripCharge = 0.0;
            }
            else if (r.Activity != RobotActivity.None)
                return false;
            r.Task = null;
            r.OnTemporaryTask = false;
            r.ManualTarget = tile;
            Trace(r, $"SendTo {tile}");
            return true;
        }

        /// <summary>Start driving to <paramref name="tile"/> (or stop, if it is there).</summary>
        void Head(Robot r, int tile)
        {
            if (Movement == null)
                return;
            if (r.Tile == tile)
            {
                r.Route.Clear();
                r.HopProgress = 0.0;
                return;
            }
            if (r.Destination == tile)
                return;
            Trace(r, $"Head {tile}");
            List<int> route = RouteVia(r, tile) ?? Movement.RoutesFor(r).Route(r.Tile, tile);
            r.Route.Clear();
            r.HopProgress = 0.0;
            if (route != null)
                r.Route.AddRange(route);
        }

        /// <summary>The stops a robot still has to call at before it unloads at this tile (set by the simulation from its haul's plan); null or none: it drives the quickest way.</summary>
        public System.Func<Robot, int, IReadOnlyList<int>> HaulVia { get; set; }

        /// <summary>
        /// The way of a loaded haul through the chargers it was planned through. Before (found 2027-01-02, Mars): the plan's stops were only checked, never driven. The robot took the quickest way past
        /// them, ran low halfway, went back to charge and set out again, for ever, and nothing was built on the far tile.
        /// </summary>
        List<int> RouteVia(Robot r, int tile)
        {
            if (HaulVia == null || !r.Task.HasValue || r.Task.Value.Kind != TaskKind.Haul) return null;
            IReadOnlyList<int> via = HaulVia(r, tile);
            if (via == null || via.Count == 0) return null;
            var routes = Movement.RoutesFor(r);
            var all = new List<int>();
            int at = r.Tile;
            for (int i = 0; i <= via.Count; i++)
            {
                int next = i < via.Count ? via[i] : tile;
                if (next == at) continue;
                List<int> part = routes.Route(at, next);
                if (part == null) return null;
                all.AddRange(part);
                at = next;
            }
            return all;
        }

        /// <summary>The numbers behind <see cref="InRange"/> for a trip to a tile (tests and the Why? chain).</summary>
        public string RangeReport(Robot r, int tile)
        {
            if (Movement == null) return "no movement";
            double speed = r.Attribute(RobotAttribute.Speed);
            double go = Movement.RoutesFor(r).HoursBetween(r.Tile, tile) / speed, back = Movement.HoursToChargerFor(r)[tile] / speed;
            double heater = OutdoorTripHeater != null ? OutdoorTripHeater(r, tile, 1.0).Wh : 0.0;
            return $"go {go:0.0} h, back {back:0.0} h, drive {Movement.EnergyWh(go + back):0} Wh, heater {heater:0} W, climb {Movement.TripClimbWh(r, r.Tile, tile):0} Wh, have {r.Battery.UsableWh:0} Wh, cap {r.Battery.CapacityWh:0}, cold {r.Battery.ColdFactor:0.00}, speed {speed:0.00}";
        }

        /// <summary>
        /// Everything about a robot that <see cref="InRange"/> and <see cref="TripChargeFor"/> read apart from its identity: robots with the same signature get the same answer for the same task, so the answer is
        /// worked out once per pass of <see cref="Assign"/> (a colony has hundreds of idle robots on the same tile with the same battery: the pairs of robots and tasks were the whole cost of a step).
        /// </summary>
        static (int, int, int, long, long, long, long) RangeSignature(Robot r) =>
            ((int)r.Kind, (int)r.Modules, r.Tile, BitConverter.DoubleToInt64Bits(r.BodyTempC), BitConverter.DoubleToInt64Bits(r.Battery.CapacityWh),
             BitConverter.DoubleToInt64Bits(r.Battery.ColdFactor), BitConverter.DoubleToInt64Bits(r.Battery.UsableWh));

        /// <summary>Test only: every remembered range or trip-charge answer is worked out afresh as well and the two must be equal (throws if not).</summary>
        public static bool SelfCheckMemos;

        /// <summary>Everything <see cref="TripChargeFor"/> reads of a robot apart from its identity: the range signature without the energy held (the share needed does not depend on what is in the battery now).</summary>
        static (int, int, int, long, long, long) TripSignature(Robot r) =>
            ((int)r.Kind, (int)r.Modules, r.Tile, BitConverter.DoubleToInt64Bits(r.BodyTempC), BitConverter.DoubleToInt64Bits(r.Battery.CapacityWh), BitConverter.DoubleToInt64Bits(r.Battery.ColdFactor));

        /// <summary>A signature is remembered only when at least this many robots share it: with fewer, the table costs more than the answers it saves (measured: 500 robots with 2-3 alike made a step twice as slow).</summary>
        const int MinSharedSignature = 2;

        /// <summary>One key for the pass's range answers: the signature number and the task (one table for the whole pass, not one per signature).</summary>
        readonly struct MemoKey : IEquatable<MemoKey>
        {
            readonly int sig; readonly WorkTask task;
            public MemoKey(int sig, WorkTask task) { this.sig = sig; this.task = task; }
            public bool Equals(MemoKey o) => sig == o.sig && task.Equals(o.task);
            public override bool Equals(object o) => o is MemoKey k && Equals(k);
            public override int GetHashCode() => sig * 7919 ^ task.GetHashCode();
        }

        Dictionary<MemoKey, bool> roundTripMemo;
        Dictionary<MemoKey, double> tripChargeMemo;
        /// <summary>
        /// Self-check only: the robot, task and inputs already worked out afresh in this pass. The same robot asking the same question with the same inputs in the same pass gets the same fresh answer,
        /// so it is checked once (the check across robots that share a signature, the one that finds a missing input, is untouched). With the next two, the 48-hour self-check test went from 90 s to 31 s under dotnet (2026-12-05).
        /// </summary>
        HashSet<(int, WorkTask, (int, int, int, long, long, long, long))> selfChecked;
        /// <summary>
        /// Self-check only: the tasks and trip signatures whose "out of reach for sure" shortcut was already held against the full trip charge in this pass. The full answer reads the robot only through
        /// its trip signature (that is what the signature is, and the remembered trip charges are checked robot by robot against it), so one check per signature and task covers every robot that has it.
        /// </summary>
        HashSet<(WorkTask, (int, int, int, long, long, long))> selfCheckedSure;

        /// <summary>True when this self-check has not been made yet in this pass (always true outside a pass).</summary>
        bool FirstSelfCheck(int kind, Robot r, WorkTask t)
        {
            if (kind == 1) return selfCheckedSure == null || selfCheckedSure.Add((t, TripSignature(r)));
            if (selfChecked == null) return true;
            var sig = RangeSignature(r);
            return selfChecked.Add((r.Id * 4 + kind, t, sig));
        }

        /// <summary>Can it get to a task's tile and back to a charger, keeping 20 %? (Always true without movement.)</summary>
        bool InRange(Robot r, WorkTask t)
        {
            if (Movement == null)
                return true;
            if (roundTripMemo == null || r.RangeSigId < 0 || !Movement.HasCharger) return InRangeUncached(r, t);   // with no charger the check is a few operations: not worth a table
            var key = new MemoKey(r.RangeSigId, t);
            if (!roundTripMemo.TryGetValue(key, out bool roundTrip)) roundTripMemo[key] = roundTrip = InRangeUncached(r, t, true);
            else if (SelfCheckMemos && FirstSelfCheck(0, r, t) && roundTrip != InRangeUncached(r, t, true)) throw new InvalidOperationException($"Remembered range answer for {r.Name} and {t.Kind}@{t.Tile} is {roundTrip}, worked out afresh it is not.");
            if (roundTrip) return true;
            // the only exception to the round-trip rule: a one-way trip to an outpost whose own panels will charge the robot (see PlanetSimulation.Outposts)
            return t.Kind == TaskKind.Build && OneWayOutpostOk != null && OneWayOutpostOk(r, t.Tile);
        }

        /// <summary>The round-trip rule alone, or (not <paramref name="roundTripOnly"/>) with the one-way outpost exception.</summary>
        bool InRangeUncached(Robot r, WorkTask t, bool roundTripOnly = false)
        {
            // KI-46 at dispatch (decided 2026-11-26): a haul not yet picked up needs the battery for the whole first segment from where the robot is now: the empty leg to the pickup, the loaded leg
            // to the next charger or shelter (or the drop and the way back when there is none), at the robot's current charge and the body temperature on the way
            if (t.Kind == TaskKind.Haul && HaulSegmentNeed != null && Movement.HasCharger)   // with no charger anywhere there is nothing to keep charge for (as for other tasks)
            {
                var need = HaulSegmentNeed(r, t);
                if (need.HasValue)
                {
                    double coldLock = r.Battery.CapacityWh * Math.Max(0.0, r.Battery.ColdFactor - RobotBattery.ColdCapacityFactor(need.Value.MinC));
                    double reserve = RobotSpecs.ReturnToChargeFraction * r.Battery.CapacityWh * RobotBattery.ColdCapacityFactor(need.Value.MinC);
                    if (need.Value.Wh * HaulDispatchMargin > r.Battery.UsableWh - coldLock - reserve + 1e-9) return false;
                }
            }
            double speed = r.Attribute(RobotAttribute.Speed);
            double go = Movement.RoutesFor(r).HoursBetween(r.Tile, t.Tile) / speed;
            if (!Movement.HasCharger)
                // No charger anywhere: nothing to keep charge for; it goes while it has charge to get there.
                return !double.IsInfinity(go) && Movement.EnergyWh(go) <= r.Battery.UsableWh + 1e-9;
            double back = Movement.HoursToChargerFor(r)[t.Tile] / speed;
            if (double.IsInfinity(go) || double.IsInfinity(back))
                return false;
            // KI-46 for every outdoor task, not only hauls: the heater and the cold battery are part of the trip (see TripChargeFor)
            var (heaterWh, cold) = OutdoorTrip(r, t.Tile, go + back);
            double usableCapacity = Math.Min(r.Battery.ColdFactor, cold) * r.Battery.CapacityWh;
            // the energy it holds counts only up to what the cold battery will give
            double have = Math.Max(0.0, r.Battery.UsableWh - r.Battery.CapacityWh * Math.Max(0.0, r.Battery.ColdFactor - cold));   // energy in a warm battery is partly locked once it has cooled outdoors
            double spare = have - RobotSpecs.ReturnToChargeFraction * usableCapacity;
            if (Movement.EnergyWh(go + back) / r.Attribute(RobotAttribute.EnergyEfficiency) + Movement.TripClimbWh(r, r.Tile, t.Tile) + heaterWh <= spare + 1e-9)
                return true;
            // the only exception to the round-trip rule: a one-way trip to an outpost whose own panels will charge the robot (see PlanetSimulation.Outposts)
            return !roundTripOnly && t.Kind == TaskKind.Build && OneWayOutpostOk != null && OneWayOutpostOk(r, t.Tile);
        }

        // ---- Phase 4 settings ----

        /// <summary>Facility program: work only on this tile (null: anywhere).</summary>
        public bool SetGroupFacility(int groupId, int? tile)
        {
            RobotGroup g = GetGroup(groupId);
            if (g == null) return false;
            g.FacilityTile = tile;
            return true;
        }

        /// <summary>Move a kind of task one place earlier in the group's own order (spec §5 ranked ordering).</summary>
        public bool RaiseInRanking(int groupId, TaskKind kind)
        {
            RobotGroup g = GetGroup(groupId);
            if (g == null) return false;
            List<TaskKind> order = g.RankedKinds();
            int i = order.IndexOf(kind);
            if (i > 0)
            {
                order.RemoveAt(i);
                order.Insert(i - 1, kind);
            }
            g.Ranking = order;
            return true;
        }

        /// <summary>Back to the default order.</summary>
        public bool ResetRanking(int groupId)
        {
            RobotGroup g = GetGroup(groupId);
            if (g == null) return false;
            g.Ranking = null;
            return true;
        }

        /// <summary>Add a task to the end of a group's queue (Task queue program). False if it is already queued.</summary>
        public bool Enqueue(int groupId, WorkTask task)
        {
            RobotGroup g = GetGroup(groupId);
            if (g == null || g.QueueItems.Contains(task)) return false;
            g.QueueItems.Add(task);
            return true;
        }

        public bool RemoveFromQueue(int groupId, int index)
        {
            RobotGroup g = GetGroup(groupId);
            if (g == null || index < 0 || index >= g.QueueItems.Count) return false;
            g.QueueItems.RemoveAt(index);
            return true;
        }

        // ---- Colony network (stage E) ----

        /// <summary>The network, or null when not modelled (tests without one: every robot is connected).</summary>
        public ColonyNetwork Network { get; set; }

        /// <summary>Robots that lost or regained the network this check (robot, connected now).</summary>
        public event System.Action<Robot, bool> ConnectionChanged;

        /// <summary>
        /// Check every robot against the network: a connected robot syncs its rules (and anything it found);
        /// a robot that drops out keeps the rules it last synced. Call once per tick, after movement.
        /// </summary>
        public void UpdateConnections(double hours)
        {
            foreach (Robot r in robots)
            {
                r.ExchangeVia = null;
                bool now = Network == null || Network.IsConnected(r.Tile);
                if (now)
                {
                    Sync(r);
                    if (!r.Connected)
                    {
                        r.Connected = true;
                        r.HoursOffline = 0.0;
                        ConnectionChanged?.Invoke(r, true);
                    }
                }
                else
                {
                    if (r.Connected)
                    {
                        if (r.CachedPriorities.Count == 0)
                            Sync(r);   // never synced (a new robot): it starts with what it was made with
                        r.Connected = false;
                        ConnectionChanged?.Invoke(r, false);
                    }
                    r.HoursOffline += hours;
                }
            }
            // Nearby exchange (spec: robots talk directly during outages): a cut-off robot near a connected one syncs
            // its rules through it and hands over what it found. It stays off the network itself.
            var balls = new Dictionary<(int Tile, int Range), HashSet<int>>();   // the tiles within reach of a tile, worked out once per tile and range (many robots share one)
            foreach (Robot r in robots)
            {
                if (r.Connected || Network == null)
                    continue;
                int range = ExchangeRange(EffectiveAILevel(r));
                if (!balls.TryGetValue((r.Tile, range), out HashSet<int> ball)) balls[(r.Tile, range)] = ball = Network.TilesWithin(r.Tile, range);
                foreach (Robot o in robots)
                    if (o.Connected && o != r && ball.Contains(o.Tile))
                    {
                        Sync(r);
                        r.ExchangeVia = o.Id;
                        break;
                    }
            }
        }

        // ---- AI levels and colony computing (stage E) ----

        /// <summary>
        /// False while colony computing is cut (a power shortage): robots then fall back to AI level 1. Basic autonomy
        /// never needs it. Set by the orchestrator each tick.
        /// </summary>
        public bool ComputingAvailable { get; set; } = true;

        /// <summary>The AI level a robot works at now: its processors', or 1 while colony computing is cut.</summary>
        public int EffectiveAILevel(Robot r) => ComputingAvailable ? r.AILevel : 1;

        /// <summary>How far a cut-off robot reaches another robot directly, tiles: 1, or 2 at AI level 3. TBD.</summary>
        public static int ExchangeRange(int aiLevel) => aiLevel >= 3 ? 2 : 1;

        /// <summary>Can this robot hand in findings now: on the network, or via a robot nearby.</summary>
        public bool CanSync(Robot r) => r.Connected || r.ExchangeVia.HasValue;

        /// <summary>Colony computing the robots need, W: each AI level above 1 adds a share. TBD.</summary>
        public const double ComputingWPerLevel = 300.0;

        public double ComputingRequestW
        {
            get
            {
                double w = 0.0;
                foreach (Robot r in robots)
                    w += (r.AILevel - 1) * ComputingWPerLevel;
                return w;
            }
        }

        static readonly TaskKind[] AllTaskKinds = (TaskKind[])System.Enum.GetValues(typeof(TaskKind));

        /// <summary>The robots that can do one kind of task, and those of them that do not have it disabled, as worked out once for a pass of <see cref="UpdateBook"/> (robots, kinds and priorities do not change inside it).</summary>
        sealed class KindRobots
        {
            public readonly List<Robot> Capable = new List<Robot>(), Enabled = new List<Robot>();
            public TaskPriority Best = TaskPriority.Disabled;
        }
        Dictionary<TaskKind, KindRobots> kindMemo;

        KindRobots KindRobotsOf(TaskKind kind)
        {
            if (kindMemo.TryGetValue(kind, out KindRobots known)) return known;
            var made = new KindRobots();
            foreach (Robot r in robots)
            {
                if (!Capable(r, kind)) continue;
                made.Capable.Add(r);
                TaskPriority p = ProgramPriority(r, kind);
                if (p != TaskPriority.Disabled) made.Enabled.Add(r);
                if (p < made.Best) made.Best = p;
            }
            kindMemo[kind] = made;
            return made;
        }

        /// <summary>A connected robot takes the live program and priorities, and hands over what it found.</summary>
        void Sync(Robot r)
        {
            r.CachedProgram = EffectiveProgram(r);
            foreach (TaskKind k in AllTaskKinds)
                r.CachedPriorities[k] = EffectivePriority(r, k);
            r.CachedNeeds = Needs;
        }

        /// <summary>How many robots are cut off now.</summary>
        public int DisconnectedCount
        {
            get
            {
                int n = 0;
                foreach (Robot r in robots) if (!r.Connected) n++;
                return n;
            }
        }

        /// <summary>
        /// The priority a robot gives a kind of task under its program: its own or its group's priority, except
        /// under Demand, where the colony's needs decide (a Disabled kind stays disabled).
        /// A cut-off robot follows the rules it last synced, and can't react to the colony's needs (it doesn't
        /// hear about them): under a cached Demand program it works at Normal priority.
        /// </summary>
        public TaskPriority ProgramPriority(Robot r, TaskKind kind)
        {
            if (!r.Connected)
            {
                TaskPriority cached = r.CachedPriorities.TryGetValue(kind, out TaskPriority c) ? c : TaskPriority.Normal;
                if (r.CachedProgram != OperatingProgram.Demand || cached == TaskPriority.Disabled)
                    return cached;
                // AI level 2+: keeps working by the colony's needs as it last knew them. Level 1 has no notion of them.
                if (EffectiveAILevel(r) >= 2 && kind == TaskKind.Build && (r.CachedNeeds.BrownoutRisk || r.CachedNeeds.SitesWaiting))
                    return TaskPriority.High;
                return kind == TaskKind.Mine ? TaskPriority.Low : TaskPriority.Normal;
            }
            TaskPriority p = EffectivePriority(r, kind);
            if (EffectiveProgram(r) != OperatingProgram.Demand || p == TaskPriority.Disabled)
                return p;
            if (kind == TaskKind.Build && (Needs.BrownoutRisk || Needs.SitesWaiting))
                return TaskPriority.High;
            return kind == TaskKind.Mine ? TaskPriority.Low : TaskPriority.Normal;
        }

        public Robot GetRobot(int id)
        {
            foreach (Robot r in robots)
                if (r.Id == id) return r;
            return null;
        }

        public RobotGroup GetGroup(int id)
        {
            if (groupIndex == null)
            {
                groupIndex = new Dictionary<int, RobotGroup>(groups.Count);
                foreach (RobotGroup g in groups) if (!groupIndex.ContainsKey(g.Id)) groupIndex[g.Id] = g;   // the first of an id, as the search found it
            }
            return groupIndex.TryGetValue(id, out RobotGroup found) ? found : null;
        }

        /// <summary>Group by id, rebuilt after any change to the list of groups (it is asked for by every robot of every task each step).</summary>
        Dictionary<int, RobotGroup> groupIndex;

        /// <summary>The robot working on a task, or null.</summary>
        public Robot WorkerOf(WorkTask task)
        {
            foreach (Robot r in robots)
                if (r.Task.HasValue && r.Task.Value.Equals(task)) return r;
            return null;
        }

        public bool IsWorked(WorkTask task) => WorkerOf(task) != null;

        /// <summary>A repeating task (a mining batch) finished one round: its robot lets go and re-evaluates.</summary>
        public void Release(WorkTask task)
        {
            foreach (Robot r in robots)
                if (r.Task.HasValue && r.Task.Value.Equals(task))
                    r.Task = null;
        }

        // ---- Robots and groups ----

        /// <summary>A new robot on a tile; it joins the automatic group of its kind.</summary>
        /// <summary>A destroyed robot leaves the colony: its place in its group and the task it held go back to the list. False when there is no such robot.</summary>
        public bool RemoveRobot(int robotId)
        {
            Robot r = GetRobot(robotId);
            if (r == null) return false;
            if (r.Task.HasValue) Log(r, r.Task, null, "destroyed");
            GetGroup(r.GroupId)?.MemberIds.Remove(r.Id);
            robots.Remove(r);
            return true;
        }

        public Robot AddRobot(RobotKind kind, int tile)
        {
            var r = new Robot(nextRobotId, "R" + nextRobotId, kind, tile);
            nextRobotId++;
            robots.Add(r);
            Join(r, AutoGroupWithRoom(kind));
            return r;
        }

        /// <summary>A new manual group, empty, with the default settings.</summary>
        public RobotGroup CreateGroup(string name)
        {
            var g = new RobotGroup(nextGroupId++, string.IsNullOrWhiteSpace(name) ? "Group" : name.Trim(), false, RobotKind.General);
            groups.Add(g); groupIndex = null;
            return g;
        }

        public bool RenameGroup(int groupId, string name)
        {
            RobotGroup g = GetGroup(groupId);
            if (g == null || string.IsNullOrWhiteSpace(name))
                return false;
            g.Name = name.Trim();
            return true;
        }

        /// <summary>Delete a manual group; its robots go back to the automatic groups of their kind.</summary>
        public bool DeleteGroup(int groupId)
        {
            RobotGroup g = GetGroup(groupId);
            if (g == null || g.Automatic)
                return false;
            groups.Remove(g); groupIndex = null;
            foreach (int id in g.MemberIds)
            {
                Robot r = GetRobot(id);
                r.OnTemporaryTask = false;
                Join(r, AutoGroupWithRoom(r.Kind));
            }
            return true;
        }

        /// <summary>
        /// Move a robot to a manual group, or back to an automatic group of its own kind. Fails if the group is
        /// full. The robot keeps its overrides and its current task.
        /// </summary>
        public bool MoveRobot(int robotId, int groupId)
        {
            Robot r = GetRobot(robotId);
            RobotGroup to = GetGroup(groupId);
            if (r == null || to == null || r.GroupId == groupId)
                return false;
            if (to.Automatic && to.AutoKind != r.Kind)
                return false;
            if (to.Count >= groupCapacity)
                return false;
            GetGroup(r.GroupId)?.MemberIds.Remove(r.Id);
            r.OnTemporaryTask = false;
            Join(r, to);
            return true;
        }

        void Join(Robot r, RobotGroup g)
        {
            g.MemberIds.Add(r.Id);
            r.GroupId = g.Id;
            if (g.State == GroupState.Paused)
                r.Task = null;
        }

        RobotGroup AutoGroupWithRoom(RobotKind kind)
        {
            int count = 0;
            foreach (RobotGroup g in groups)
                if (g.Automatic && g.AutoKind == kind)
                {
                    count++;
                    if (g.Count < groupCapacity)
                        return g;
                }
            string name = kind + " robots" + (count > 0 ? " " + (count + 1) : "");
            var made = new RobotGroup(nextGroupId++, name, true, kind);
            groups.Add(made); groupIndex = null;
            return made;
        }

        // ---- Settings ----

        /// <summary>A group's maintenance rule (spec v2 §8): repair below this condition (0.05–0.9).</summary>
        public bool SetGroupMaintenance(int groupId, double belowCondition)
        {
            RobotGroup g = GetGroup(groupId);
            if (g == null || belowCondition < 0.05 || belowCondition > 0.9) return false;
            g.MaintenanceBelow = belowCondition;
            return true;
        }

        public bool SetGroupPriority(int groupId, TaskKind kind, TaskPriority priority)
        {
            RobotGroup g = GetGroup(groupId);
            if (g == null) return false;
            g.Priorities[kind] = priority;
            return true;
        }

        /// <summary>Change a group's program. Programs that aren't implemented yet are refused.</summary>
        public bool SetGroupProgram(int groupId, OperatingProgram program)
        {
            RobotGroup g = GetGroup(groupId);
            if (g == null || !IsImplemented(program)) return false;
            g.Program = program;
            return true;
        }

        /// <summary>Give one robot its own priority for a kind of task (null: follow the group again).</summary>
        public bool SetRobotPriorityOverride(int robotId, TaskKind kind, TaskPriority? priority)
        {
            Robot r = GetRobot(robotId);
            if (r == null) return false;
            if (priority.HasValue) r.PriorityOverrides[kind] = priority.Value;
            else r.PriorityOverrides.Remove(kind);
            return true;
        }

        /// <summary>Give one robot its own program (null: follow the group again). Unimplemented programs are refused.</summary>
        public bool SetRobotProgramOverride(int robotId, OperatingProgram? program)
        {
            Robot r = GetRobot(robotId);
            if (r == null || (program.HasValue && !IsImplemented(program.Value))) return false;
            r.ProgramOverride = program;
            return true;
        }

        public TaskPriority EffectivePriority(Robot r, TaskKind kind) =>
            r.PriorityOverride(kind) ?? GetGroup(r.GroupId)?.PriorityOf(kind) ?? TaskPriority.Normal;

        public OperatingProgram EffectiveProgram(Robot r) =>
            r.ProgramOverride ?? GetGroup(r.GroupId)?.Program ?? OperatingProgram.Priority;

        // ---- Manual control (spec §5) ----

        /// <summary>Stop a group: its robots drop their tasks and take no new ones. Settings are kept.</summary>
        public bool Pause(int groupId)
        {
            RobotGroup g = GetGroup(groupId);
            if (g == null) return false;
            g.State = GroupState.Paused;
            g.InterruptTask = null;
            foreach (int id in g.MemberIds)
            {
                Robot r = GetRobot(id);
                r.Task = null;
                r.OnTemporaryTask = false;
            }
            return true;
        }

        /// <summary>Put a paused or interrupted group back on its program; it re-evaluates at the next assignment.</summary>
        public bool Resume(int groupId)
        {
            RobotGroup g = GetGroup(groupId);
            if (g == null || g.State == GroupState.Automatic) return false;
            EndInterrupt(g);
            g.State = GroupState.Automatic;
            return true;
        }

        /// <summary>
        /// Interrupt a group for one temporary task: one of its robots that can do it takes it at the next
        /// assignment, dropping its current task. When the task is gone the group resumes its program.
        /// </summary>
        public bool Interrupt(int groupId, WorkTask task)
        {
            RobotGroup g = GetGroup(groupId);
            if (g == null || g.State == GroupState.Paused) return false;
            bool able = false;
            foreach (int id in g.MemberIds)
                able |= Capable(GetRobot(id), task.Kind);
            if (!able) return false;
            EndInterrupt(g);
            g.State = GroupState.Interrupted;
            g.InterruptTask = task;
            return true;
        }

        void EndInterrupt(RobotGroup g)
        {
            g.InterruptTask = null;
            foreach (int id in g.MemberIds)
            {
                Robot r = GetRobot(id);
                if (r.OnTemporaryTask)
                {
                    r.Task = null;
                    r.OnTemporaryTask = false;
                }
            }
        }

        // ---- Automation ----

        /// <summary>Hand out the open tasks (see the class summary). Tasks not in the list are finished or gone.</summary>
        public void Assign(IReadOnlyList<WorkTask> tasks) => Assign(tasks, default);

        /// <summary>Hand out the open tasks, with the colony's needs for the Demand program.</summary>
        public void Assign(IReadOnlyList<WorkTask> tasks, ColonyNeeds needs)
        {
            // only robots that share their signature with another are remembered (a lone robot would only pay for the dictionary); each shared signature gets a number
            var sigCounts = new Dictionary<(int, int, int, long, long, long, long), int>(robots.Count);
            foreach (Robot r in robots) { var sig = RangeSignature(r); sigCounts[sig] = sigCounts.TryGetValue(sig, out int n) ? n + 1 : 1; }
            var sigIds = new Dictionary<(int, int, int, long, long, long, long), int>();
            foreach (Robot r in robots)
            {
                var sig = RangeSignature(r);
                if (sigCounts[sig] < MinSharedSignature) { r.RangeSigId = -1; continue; }
                if (!sigIds.TryGetValue(sig, out int id)) sigIds[sig] = id = sigIds.Count;
                r.RangeSigId = id;
            }
            var tripCounts = new Dictionary<(int, int, int, long, long, long), int>(robots.Count);
            foreach (Robot r in robots) { var sig = TripSignature(r); tripCounts[sig] = tripCounts.TryGetValue(sig, out int n) ? n + 1 : 1; }
            var tripIds = new Dictionary<(int, int, int, long, long, long), int>();
            foreach (Robot r in robots)
            {
                var sig = TripSignature(r);
                if (tripCounts[sig] < MinSharedSignature) { r.TripSigId = -1; continue; }
                if (!tripIds.TryGetValue(sig, out int id)) tripIds[sig] = id = tripIds.Count;
                r.TripSigId = id;
            }
            roundTripMemo = new Dictionary<MemoKey, bool>();
            tripChargeMemo = new Dictionary<MemoKey, double>();
            if (SelfCheckMemos) { selfChecked = new HashSet<(int, WorkTask, (int, int, int, long, long, long, long))>(); selfCheckedSure = new HashSet<(WorkTask, (int, int, int, long, long, long))>(); }
            try { AssignCore(tasks, needs); }
            finally { roundTripMemo = null; tripChargeMemo = null; selfChecked = null; selfCheckedSure = null; }
        }

        void AssignCore(IReadOnlyList<WorkTask> tasks, ColonyNeeds needs)
        {
            Needs = needs;
            var open = new Dictionary<WorkTask, WorkTask>();
            foreach (WorkTask t in tasks)
                open[t] = t;
            var taken = new Staffing(this);

            // Queued tasks that are done (no longer open) leave the queues.
            foreach (RobotGroup g in groups)
                g.QueueItems.RemoveAll(q => !open.ContainsKey(q));

            // Robots the player sent somewhere drive there first.
            foreach (Robot r in robots)
            {
                if (!r.ManualTarget.HasValue)
                    continue;
                if (Movement == null || r.Tile == r.ManualTarget.Value || r.Activity != RobotActivity.None)
                {
                    r.ManualTarget = null;
                    continue;
                }
                r.Task = null;
                Head(r, r.ManualTarget.Value);
                if (!r.IsTravelling)
                    r.ManualTarget = null;   // no way there
            }

            // Interrupted groups whose temporary task is gone go back to their program.
            foreach (RobotGroup g in groups)
                if (g.State == GroupState.Interrupted && (!g.InterruptTask.HasValue || !open.ContainsKey(g.InterruptTask.Value)))
                {
                    EndInterrupt(g);
                    g.State = GroupState.Automatic;
                }

            // Drop finished tasks and the tasks of robots that can't go on, saying why; keep the rest.
            foreach (Robot r in robots)
            {
                if (!r.Task.HasValue)
                    continue;
                WorkTask was = r.Task.Value;
                bool isOpen = open.TryGetValue(was, out WorkTask now);
                string why = !isOpen ? null
                    : !r.Available ? (r.IsShutDown ? "shut down" : r.ManualTarget.HasValue ? "sent elsewhere by you"
                                      : r.Activity == RobotActivity.Maintenance ? "went for maintenance" : "went to charge")
                    : Paused(r) ? "group paused"
                    : taken.Contains(now) ? (Capacity(now) > 1 ? "the facility is full" : "another robot already has it")
                    : null;
                if (!isOpen || why != null)
                {
                    if (why != null)
                    {
                        if (!r.Available && !r.OnTemporaryTask && !r.ManualTarget.HasValue)
                            r.ResumeTask = was;
                        Log(r, was, null, why);
                    }
                    r.Task = null;
                    r.OnTemporaryTask = false;
                    continue;
                }
                taken.Add(now);
                r.Task = now;
            }

            // Temporary tasks of interrupted groups.
            foreach (RobotGroup g in groups)
            {
                if (g.State != GroupState.Interrupted)
                    continue;
                WorkTask t = open[g.InterruptTask.Value];
                if (taken.Contains(t))
                {
                    // Already worked on: by one of ours as the temporary task, or by another robot, which keeps it.
                    Robot w = WorkerOf(t);
                    if (w != null && w.GroupId == g.Id) w.OnTemporaryTask = true;
                    continue;
                }
                Robot pick = null;
                foreach (int id in g.MemberIds)
                {
                    Robot r = GetRobot(id);
                    if (!r.Available || !Capable(r, t.Kind))
                        continue;
                    if (pick == null || Busyness(r) < Busyness(pick))
                        pick = r;
                }
                if (pick == null)
                    continue;
                if (pick.Task.HasValue) taken.Remove(pick.Task.Value);
                pick.Task = t;
                pick.OnTemporaryTask = true;
                taken.Add(t);
            }

            // Manual reservations come first (spec v2 §4); a robot doing a reserved task for someone else lets go, with the reason.
            var reservedTasks = new HashSet<WorkTask>();
            foreach (Robot r in robots)
            {
                if (!r.ReservedTask.HasValue)
                    continue;
                if (!open.TryGetValue(r.ReservedTask.Value, out WorkTask rt))
                {
                    r.ReservedTask = null;   // done or gone
                    continue;
                }
                reservedTasks.Add(rt);
                if (!r.Available || r.OnTemporaryTask || Paused(r) || (r.Task.HasValue && r.Task.Value.Equals(rt)))
                    continue;
                if (taken.Contains(rt))
                    MakeRoom(rt, r, taken, $"reserved for {r.Name} by you");
                if (taken.Contains(rt))
                    continue;   // everyone on it is reserved or temporary: wait
                if (r.Task.HasValue) taken.Remove(r.Task.Value);
                Log(r, r.Task, rt, "your reservation");
                r.Task = rt;
                r.ResumeTask = null;
                taken.Add(rt);
            }

            // Robots back from charging or maintenance return to the task they left; a stand-in lets go (spec v2 §4).
            foreach (Robot r in robots)
            {
                if (!r.ResumeTask.HasValue || !r.Available || r.OnTemporaryTask || Paused(r) || r.ReservedTask.HasValue)
                    continue;
                WorkTask want = r.ResumeTask.Value;
                r.ResumeTask = null;
                if (r.Task.HasValue || !open.TryGetValue(want, out WorkTask back) || reservedTasks.Contains(back)
                    || !Capable(r, back.Kind) || !InRange(r, back))
                    continue;
                if (taken.Contains(back))
                    MakeRoom(back, r, taken, $"{r.Name} came back to it");
                if (taken.Contains(back))
                    continue;
                r.Task = back;
                taken.Add(back);
                Log(r, null, back, "back to its task after charging or maintenance");
            }

            // Task queue robots take the first open task on their list.
            foreach (Robot r in robots)
            {
                if (!IsFree(r) || EffectiveProgram(r) != OperatingProgram.TaskQueue)
                    continue;
                WorkTask? q = BestFor(r, open.Values, taken, reservedTasks);
                if (!q.HasValue)
                    continue;
                r.Task = q;
                taken.Add(q.Value);
            }

            // Everyone else: the best robot–task pairs first (priority, the group's order, the robot best suited, the
            // nearest, the fullest battery, then fixed tie-breaks), so specialists get their work and nobody waits idle.
            { long pt = KardashevAscent.Simulation.Game.SimProfile.Start(); HandOut(open, taken, reservedTasks); KardashevAscent.Simulation.Game.SimProfile.Stop("Assign:HandOut", pt); }

            // Critical tasks pull a busy robot off a task that may be interrupted (spec v2 §3); the freed task is handed on.
            long ptCritical = KardashevAscent.Simulation.Game.SimProfile.Start();
            bool changed = true;
            for (int pass = 0; changed && pass <= robots.Count; pass++)
            {
                changed = false;
                // the robots a critical task could pull off their work: only they are looked at for each task (a robot with no task, or one that was just given a critical one, is not one)
                var pullable = new List<Robot>();
                foreach (Robot r in robots)
                    if (r.Available && r.Task.HasValue && !r.OnTemporaryTask && !Paused(r) && !r.ReservedTask.HasValue && EffectiveProgram(r) != OperatingProgram.TaskQueue)
                        pullable.Add(r);
                foreach (WorkTask t in open.Values)
                {
                    if (taken.Has(t) || reservedTasks.Contains(t))
                        continue;
                    Robot pick = null;
                    Score pickScore = default;
                    foreach (Robot r in pullable)
                    {
                        if (!r.Task.HasValue || r.OnTemporaryTask)
                            continue;
                        if (ProgramPriority(r, t.Kind) != TaskPriority.Critical || ProgramPriority(r, r.Task.Value.Kind) == TaskPriority.Critical)
                            continue;
                        if (!TaskPolicy.For(r.Task.Value.Kind).MayBeInterrupted || !Eligible(r, t))
                            continue;
                        Score s = ScoreOf(r, t, 0);
                        if (pick == null || s.CompareTo(pickScore) < 0)
                        {
                            pick = r;
                            pickScore = s;
                        }
                    }
                    if (pick == null)
                        continue;
                    WorkTask old = pick.Task.Value;
                    taken.Remove(old);
                    Log(pick, old, t, "a critical task");
                    pick.Task = t;
                    taken.Add(t);
                    changed = true;
                }
                if (changed)
                    HandOut(open, taken, reservedTasks);
            }

            KardashevAscent.Simulation.Game.SimProfile.Stop("Assign:criticalPass", ptCritical);
            long ptTrip = KardashevAscent.Simulation.Game.SimProfile.Start();
            PlanTripCharges(open);
            KardashevAscent.Simulation.Game.SimProfile.Stop("Assign:PlanTripCharges", ptTrip);
            long ptBook = KardashevAscent.Simulation.Game.SimProfile.Start();
            kindMemo = new Dictionary<TaskKind, KindRobots>();
            try { UpdateBook(open); }
            finally { kindMemo = null; }
            KardashevAscent.Simulation.Game.SimProfile.Stop("Assign:UpdateBook", ptBook);
            long ptReloc = KardashevAscent.Simulation.Game.SimProfile.Start();
            PlanRelocations(open);
            KardashevAscent.Simulation.Game.SimProfile.Stop("Assign:PlanRelocations", ptReloc);

            // Drive to the task; robots with nothing to do stop where they are.
            if (Movement != null)
                foreach (Robot r in robots)
                {
                    if (r.Activity != RobotActivity.None || r.ManualTarget.HasValue || r.IsShutDown)
                        continue;
                    if (r.Task.HasValue)
                        Head(r, r.Task.Value.Tile);
                    else if (r.RelocateTo.HasValue)
                    {
                        // toward far work: set off for the next charger once the charge for the hop is in (it charges here first otherwise)
                        if (r.IsTravelling || r.Battery.StateOfCharge >= r.RelocateCharge - 1e-3)
                        {
                            r.RelocateCharge = 0.0;
                            Head(r, r.RelocateTo.Value);
                        }
                    }
                    else if (r.IsTravelling)
                    {
                        r.Route.Clear();
                        r.HopProgress = 0.0;
                    }
                }
        }

        /// <summary>Free for automatic work: available, idle, not on a temporary task, running, not waiting for a reservation.</summary>
        bool IsFree(Robot r) => r.Available && !r.Task.HasValue && !r.OnTemporaryTask && !Paused(r) && !r.ReservedTask.HasValue;

        /// <summary>Can this robot take this task by itself (compatibility, work area, range, not disabled)?</summary>
        bool Eligible(Robot r, WorkTask t)
        {
            if (!Capable(r, t.Kind) || !InRange(r, t) || ProgramPriority(r, t.Kind) == TaskPriority.Disabled)
                return false;
            RobotGroup g = GetGroup(r.GroupId);
            return !(EffectiveProgram(r) == OperatingProgram.Facility && g.FacilityTile.HasValue && t.Tile != g.FacilityTile.Value);
        }

        /// <summary>Ordering of robot–task pairs (lower is better); every tie is broken, so results are deterministic.</summary>
        readonly struct Score : IComparable<Score>
        {
            readonly int priority, rank, staffed, order, robot;
            readonly double suitability, hours, charge;

            public Score(int priority, int rank, int staffed, double suitability, double hours, double charge, int order, int robot)
            {
                this.priority = priority; this.rank = rank; this.staffed = staffed; this.suitability = suitability; this.hours = hours;
                this.charge = charge; this.order = order; this.robot = robot;
            }

            /// <summary>The same pair with the task's crew at <paramref name="n"/>.</summary>
            public Score WithStaffed(int n) => new Score(priority, rank, n, suitability, hours, charge, order, robot);

            public int CompareTo(Score o)
            {
                if (priority != o.priority) return priority.CompareTo(o.priority);
                // Every task of the same priority gets one robot before any gets a second (spec v2 §4 balanced allocation).
                if ((staffed > 0) != (o.staffed > 0)) return staffed > 0 ? 1 : -1;
                if (rank != o.rank) return rank.CompareTo(o.rank);
                if (staffed != o.staffed) return staffed.CompareTo(o.staffed);
                if (Math.Abs(suitability - o.suitability) > 1e-9) return o.suitability.CompareTo(suitability);   // better suited first
                if (Math.Abs(hours - o.hours) > 1e-9) return hours.CompareTo(o.hours);                           // nearer first
                if (Math.Abs(charge - o.charge) > 1e-9) return o.charge.CompareTo(charge);                       // fuller battery first
                if (order != o.order) return order.CompareTo(o.order);
                return robot.CompareTo(o.robot);
            }
        }

        Score ScoreOf(Robot r, WorkTask t, int staffed)
        {
            double hours = Movement != null ? Movement.RoutesFor(r).HoursBetween(r.Tile, t.Tile) / r.Attribute(RobotAttribute.Speed) : 0.0;
            return new Score((int)ProgramPriority(r, t.Kind), GetGroup(r.GroupId).RankOf(t.Kind), staffed,
                             RobotCatalog.Productivity(r, t.Kind, Milestones), hours, r.Battery.StateOfCharge, t.Order, r.Id);
        }

        /// <summary>Give free robots work, best pair first, until no free robot can take an open task.</summary>
        void HandOut(Dictionary<WorkTask, WorkTask> open, Staffing taken, HashSet<WorkTask> reservedTasks)
        {
            // Every free robot's eligible tasks, scored once: only the crews change while pairs are handed out, so a
            // pair's score is its base score with the task's crew now (the same order as scoring each round afresh).
            long ptPairs = KardashevAscent.Simulation.Game.SimProfile.Start();
            var pairs = new List<(Robot R, WorkTask T, Score S)>();
            foreach (Robot r in robots)
            {
                if (!IsFree(r) || EffectiveProgram(r) == OperatingProgram.TaskQueue)
                    continue;
                foreach (WorkTask t in open.Values)
                    if (!reservedTasks.Contains(t) && Eligible(r, t))
                        pairs.Add((r, t, ScoreOf(r, t, 0)));
            }
            KardashevAscent.Simulation.Game.SimProfile.Stop("HandOut:pairs", ptPairs);
            long ptPick = KardashevAscent.Simulation.Game.SimProfile.Start();
            try { HandOutPick(pairs, taken); }
            finally { KardashevAscent.Simulation.Game.SimProfile.Stop("HandOut:pick", ptPick); }
        }

        void HandOutPick(List<(Robot R, WorkTask T, Score S)> pairs, Staffing taken)
        {
            while (true)
            {
                int bestI = -1;
                Score best = default;
                for (int i = 0; i < pairs.Count; i++)
                {
                    var (r, t, baseScore) = pairs[i];
                    if (r.Task.HasValue || taken.Contains(t))
                        continue;
                    Score s = baseScore.WithStaffed(taken.Of(t));
                    if (bestI < 0 || s.CompareTo(best) < 0)
                    {
                        bestI = i;
                        best = s;
                    }
                }
                if (bestI < 0)
                    return;
                pairs[bestI].R.Task = pairs[bestI].T;
                taken.Add(pairs[bestI].T);
            }
        }

        /// <summary>Refresh the task monitor: each open task's state and reason; ended tasks are recorded.</summary>
        void UpdateBook(Dictionary<WorkTask, WorkTask> open)
        {
            Tasks.Close(new HashSet<WorkTask>(open.Keys), NowHours);
            tooFar.Clear(); farForFreeOnly.Clear();
            foreach (WorkTask t in open.Values)
            {
                TaskRecord rec = Tasks.Touch(t);
                List<Robot> crew = WorkersOf(t);
                Robot w = null;
                foreach (Robot c in crew)
                    if (w == null || (OnSite(c, t) && !OnSite(w, t))) w = c;
                Robot reserved = ReservedRobotFor(t);
                rec.Workers = crew.Count;
                rec.Capacity = Capacity(t);
                rec.RobotId = w?.Id;
                rec.ReservedFor = reserved?.Id;
                TaskPriority p = KindRobotsOf(t.Kind).Best;
                rec.Priority = p;
                TaskState state;
                string reason = "";
                if (w != null)
                {
                    bool there = OnSite(w, t);
                    state = there ? TaskState.Working : TaskState.Travelling;
                    if (!there) reason = $"{w.Name} is driving there";
                    else if (rec.Capacity > 1) reason = $"crew {crew.Count}/{rec.Capacity}";
                }
                else if (reserved != null)
                {
                    state = Paused(reserved) ? TaskState.Paused : TaskState.Reserved;
                    reason = Paused(reserved) ? $"reserved for {reserved.Name}, whose group is paused"
                           : $"reserved for {reserved.Name}" + (reserved.Available ? ", finishing its work" : $" ({reserved.State.ToString().ToLowerInvariant()})");
                }
                else
                    state = WhyWaiting(t, out reason);

                // A facility with nobody on it is short of workers (spec v2 §5); if that lasts, the player is told.
                bool shortage = state == TaskState.Available && rec.Capacity > 1;
                if (shortage) reason = $"short of workers (0/{rec.Capacity}): " + WhyNobodyTakesIt(t);
                if (state == TaskState.Blocked || shortage)
                {
                    if (rec.BlockedSinceHours < 0.0) rec.BlockedSinceHours = NowHours;
                    if (NowHours - rec.BlockedSinceHours >= TaskBook.AssistanceAfterHours - 1e-9)
                    {
                        bool first = rec.State != TaskState.AssistanceNeeded;
                        state = TaskState.AssistanceNeeded;
                        rec.State = state;
                        rec.Reason = reason;
                        if (first) AssistanceNeeded?.Invoke(rec);
                    }
                }
                else
                    rec.BlockedSinceHours = -1.0;
                rec.State = state;
                rec.Reason = reason;
            }
        }

        /// <summary>
        /// Why a rule keeps a robot off a kind of work ("cut off from the network (safe mode)", "held by rule X"), or null. Set by the colony, which owns the rulebook.
        /// </summary>
        internal Func<Robot, TaskKind, string> RuleHold;

        /// <summary>What keeps a robot that cannot take work now from taking it, in the words that follow "N robot(s) are".</summary>
        string UnavailableBecause(Robot r) =>
            r.IsShutDown ? "shut down"
            : r.StormHold ? "sheltering from a storm"
            : r.ManualTarget.HasValue ? "sent elsewhere"
            : r.Activity == RobotActivity.Maintenance ? "in maintenance"
            : r.Activity == RobotActivity.Charging || r.NeedsCharge ? "charging or waiting to charge"
            : Paused(r) ? "in a paused group"
            : null;

        static void Count(Dictionary<string, int> counts, string why)
        {
            counts.TryGetValue(why, out int n);
            counts[why] = n + 1;
        }

        static IEnumerable<string> Phrases(Dictionary<string, int> counts)
        {
            foreach (KeyValuePair<string, int> kv in counts) yield return $"{kv.Value} robot(s) are {kv.Key}";
        }

        /// <summary>The true reason a facility has no crew. "Every robot that could do it is busy" only when nothing else keeps a capable robot off it; otherwise it names what does.</summary>
        string WhyNobodyTakesIt(WorkTask t)
        {
            int busy = 0, outOfRange = 0, outOfReach = 0, otherFacility = 0, free = 0;
            var held = new Dictionary<string, int>();
            foreach (Robot r in KindRobotsOf(t.Kind).Capable)
            {
                string hold = RuleHold?.Invoke(r, t.Kind);
                if (hold != null) Count(held, hold);
                else if (ProgramPriority(r, t.Kind) == TaskPriority.Disabled) continue;   // the player's own setting
                else if (r.Task.HasValue || r.OnTemporaryTask || r.ReservedTask.HasValue) busy++;
                else if (!r.Available || Paused(r)) Count(held, UnavailableBecause(r) ?? "not available");
                else if (!Eligible(r, t))
                {
                    RobotGroup g = GetGroup(r.GroupId);
                    if (EffectiveProgram(r) == OperatingProgram.Facility && g.FacilityTile.HasValue && t.Tile != g.FacilityTile.Value) otherFacility++;
                    else if (InRangeWhenCharged(r, t)) outOfRange++;
                    else outOfReach++;
                }
                else free++;
            }
            if (free > 0) return $"{free} free robot(s) could take it and the next planning step will assign them";
            var parts = new List<string>();
            if (outOfRange > 0) parts.Add($"{outOfRange} idle robot(s) are out of range on their current charge");
            if (outOfReach > 0) parts.Add($"{outOfReach} idle robot(s) are too far even on a full charge");
            if (otherFacility > 0) parts.Add($"{otherFacility} idle robot(s) are tied to another facility");
            parts.AddRange(Phrases(held));
            if (parts.Count == 0) return "every robot that could do it is busy";
            if (busy > 0) parts.Add($"{busy} robot(s) are busy");
            return string.Join(", ", parts);
        }

        /// <summary>Why nobody is on a task: waiting for a free robot, paused, or blocked (and by what).</summary>
        TaskState WhyWaiting(WorkTask t, out string reason)
        {
            bool anyInRange = false, anyRunning = false;
            KindRobots who = KindRobotsOf(t.Kind);
            bool anyKind = who.Capable.Count > 0, anyEnabled = who.Enabled.Count > 0;
            foreach (Robot r in who.Enabled)
            {
                if (anyInRange && anyRunning) break;   // both answers are settled: the rest of the robots cannot change them
                if (!InRangeWhenCharged(r, t)) continue;
                anyInRange = true;
                if (!Paused(r)) anyRunning = true;
            }
            if (!anyKind)
            {
                var kinds = new List<string>();
                foreach (Capability c in RobotCatalog.Capabilities)
                    if (c.Task == t.Kind && Milestones >= c.UnlockMilestone && !kinds.Contains(c.Robot.ToString())) kinds.Add(c.Robot.ToString());
                reason = $"no robot here can do it (needs a {string.Join(" or ", kinds)} robot)";
                return TaskState.Blocked;
            }
            var ruled = new Dictionary<string, int>();
            if (RuleHold != null)
                foreach (Robot r in who.Capable)
                {
                    string hold = RuleHold(r, t.Kind);
                    if (hold != null) Count(ruled, hold);
                }
            if (!anyEnabled)
            {
                reason = ruled.Count > 0 ? "nobody can take it: " + string.Join(", ", Phrases(ruled)) : "disabled in the priorities of every robot that could do it";
                return TaskState.Blocked;
            }
            if (!anyInRange) { tooFar.Add(t); reason = "too far: no robot can drive there and back to a charger"; return TaskState.Blocked; }
            if (!anyRunning) { reason = "every robot that could do it is paused"; return TaskState.Paused; }
            // robots with nothing to do that the dispatch check rejects for their present charge (many of them are about to charge up for it) are not busy: say so
            bool anyFree = false, anyFreeInRange = false, anyFreeWhenCharged = false;
            foreach (Robot r in who.Enabled)
            {
                if (r.Task.HasValue || r.OnTemporaryTask || r.ReservedTask.HasValue || r.IsShutDown || r.ManualTarget.HasValue || Paused(r)) continue;
                anyFree = true;
                if (InRange(r, t)) { anyFreeInRange = true; break; }
                if (!anyFreeWhenCharged && InRangeWhenCharged(r, t)) anyFreeWhenCharged = true;
            }
            // Stranded robots (2026-12-04): only busy or broken robots could reach it, and every free one is too far even on a full battery (on the bot's Mars eight idle
            // robots sat at an outpost 50 hours out while home hauls and the copper mine waited for the two busy ones near home): it counts as far for the free ones, so one
            // of them moves toward it through chargers (PlanRelocations), but only a robot with no work it could reach from where it stands.
            if (anyFree && !anyFreeInRange && !anyFreeWhenCharged) { tooFar.Add(t); farForFreeOnly.Add(t); reason = "free robots can't reach it even on a full charge: one moves toward it through chargers"; }
            else if (anyFree && !anyFreeInRange) reason = "free robots can't reach it on one charge";
            else
            {
                reason = "waiting for a free robot";
                // the ones that stand idle but are held are not busy: name what holds them
                foreach (Robot r in who.Enabled)
                    if (r.StormHold && !r.Task.HasValue && !r.OnTemporaryTask && !r.ReservedTask.HasValue) Count(ruled, "sheltering from a storm");
                if (ruled.Count > 0) reason += $" ({string.Join(", ", Phrases(ruled))})";
            }
            return TaskState.Available;
        }

        /// <summary>Tasks that no robot could reach even with a full battery, as the task book found them in this step (the ones robots may move toward through chargers).</summary>
        readonly HashSet<WorkTask> tooFar = new HashSet<WorkTask>();
        /// <summary>The far tasks some busy or broken robot could reach but no free one could, even on a full battery: only a robot with nothing it could reach moves toward them.</summary>
        readonly HashSet<WorkTask> farForFreeOnly = new HashSet<WorkTask>();
        /// <summary>The tile a stranded robot heads back to when no task it could do is open (the lander); -1 when unknown.</summary>
        public int HomeTile { get; set; } = -1;
        /// <summary>Stranded robots head back toward work through chargers (2026-12-05); off only to measure it.</summary>
        public bool HeadBackEnabled { get; set; } = true;
        double relocationPlannedAt = double.NegativeInfinity;
        /// <summary>The longest hop on a chain of chargers, as a share of a full battery with the 20 % reserve: a hop near 1 would trip the keep-enough-to-get-back
        /// rule halfway (from the middle the nearest charger is half a hop away) and turn the robot round ([rule] TBD).</summary>
        public const double MaxChainHopShare = 0.85;

        /// <summary>
        /// Moving toward far work through chargers ([rule] TBD, 2026-11-29). A robot drives straight to a task, so work farther than one charge from every robot (a mine
        /// beyond the outposts) was done only by robots that happened to be near it; on Viridia every robot ended up at the base and the copper mine was left for good.
        /// Now, for each such task, one idle robot standing at a charger drives to the next charger on a chain of chargers (each hop within a full charge, 20 % kept) that
        /// ends at a charger from which the task is in range. It charges there as usual and goes on; once the task is in range it takes it like any other.
        /// Planned at most once a game hour; one robot toward each far tile.
        /// </summary>
        void PlanRelocations(Dictionary<WorkTask, WorkTask> open)
        {
            var heading = new HashSet<int>();
            foreach (Robot r in robots)
            {
                if (Movement == null || r.Task.HasValue || r.IsShutDown || r.ManualTarget.HasValue) StopHeadingBack(r);
                if (!r.RelocateTo.HasValue) continue;
                bool back = r.ReturnGoal.HasValue;
                if (Movement == null || r.Task.HasValue || r.IsShutDown || r.ManualTarget.HasValue || (r.Tile == r.RelocateTo.Value && !r.IsTravelling)
                    || (!back && (!r.RelocateFor.HasValue || !open.ContainsKey(r.RelocateFor.Value))))   // kept on the way even when the task looks in range from a tile it passes
                {
                    r.RelocateTo = null; r.RelocateFor = null; r.RelocateCharge = 0.0;
                    continue;
                }
                if (!back) heading.Add(r.RelocateFor.Value.Tile);   // a robot heading back does not count against one-per-far-tile
            }
            if (Movement == null || !Movement.HasCharger || NowHours - relocationPlannedAt < 1.0 - 1e-9)
                return;
            relocationPlannedAt = NowHours;
            var far = new List<WorkTask>(tooFar);
            far.Sort((a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : a.Tile != b.Tile ? a.Tile.CompareTo(b.Tile) : a.Slot.CompareTo(b.Slot));
            HashSet<WorkTask> staffed = null;
            var stranded = new Dictionary<Robot, bool>();
            bool Stranded(Robot r)   // no unstaffed open task it could do from where it stands, even after charging
            {
                if (stranded.TryGetValue(r, out bool st)) return st;
                if (staffed == null) { staffed = new HashSet<WorkTask>(); foreach (Robot q in robots) if (q.Task.HasValue) staffed.Add(q.Task.Value); }
                st = true;
                foreach (WorkTask o in open.Keys)
                    if (!staffed.Contains(o) && Capable(r, o.Kind) && ProgramPriority(r, o.Kind) != TaskPriority.Disabled && InRangeWhenCharged(r, o)) { st = false; break; }
                return stranded[r] = st;
            }
            foreach (WorkTask t in far)
            {
                // one robot toward each far tile at a time, but every stranded robot may head home: they have nothing to do where they are
                if (!open.ContainsKey(t) || (!heading.Add(t.Tile) && !farForFreeOnly.Contains(t))) continue;
                Robot best = null; int bestNext = -1, bestHops = int.MaxValue;
                foreach (Robot r in robots)
                {
                    if (r.Task.HasValue || r.RelocateTo.HasValue || r.ReturnGoal.HasValue || r.IsShutDown || Paused(r) || r.ManualTarget.HasValue || !r.Available || r.ReservedTask.HasValue
                        || r.OnTemporaryTask || r.Activity != RobotActivity.None || r.IsTravelling || !Capable(r, t.Kind) || ProgramPriority(r, t.Kind) == TaskPriority.Disabled)
                        continue;
                    OperatingProgram program = EffectiveProgram(r);
                    if (program == OperatingProgram.TaskQueue || (program == OperatingProgram.Facility && GetGroup(r.GroupId).FacilityTile.HasValue)) continue;
                    if (Movement.HoursToChargerFor(r)[r.Tile] > 1e-9) continue;   // it sets off from a charger
                    if (farForFreeOnly.Contains(t) && !Stranded(r)) continue;   // a robot with work in reach stays for it
                    var (next, hops) = ChargerChainToward(r, t);
                    if (next >= 0 && hops < bestHops) { best = r; bestNext = next; bestHops = hops; }
                }
                if (best == null) { heading.Remove(t.Tile); continue; }
                best.RelocateFor = t;
                best.RelocateTo = bestNext;
                best.RelocateCharge = Math.Min(0.99, Math.Max(RobotSpecs.ResumeWorkFraction, HopShare(best, best.Tile, bestNext) + 0.15));   // it sets off well charged: the keep-enough-to-get-back rule checks the way back on the way
            }
            if (HeadBackEnabled) PlanHeadingBack(open, Stranded);
        }

        /// <summary>
        /// Stranded robots head back toward work (2026-12-05). The 5-year Mars bot left a third of its robots idle at far outpost chargers, 12 to 88 h from the base where the
        /// work was, because the move above only fires for a far task that names a tile at that hour and drops the robot wherever that task is taken. A free robot at a charger
        /// with no task it could do even on a full charge, for an hour, picks the nearest open task it could do (home when there is none) and drives charger by charger toward
        /// it. The goal stays fixed until a task comes into reach or it arrives, so it never re-plans into another outpost on the way.
        /// </summary>
        void PlanHeadingBack(Dictionary<WorkTask, WorkTask> open, Func<Robot, bool> stranded)
        {
            foreach (Robot r in robots)
            {
                OperatingProgram program = EffectiveProgram(r);
                if (r.Task.HasValue || r.IsShutDown || r.ManualTarget.HasValue || program == OperatingProgram.TaskQueue
                    || (program == OperatingProgram.Facility && GetGroup(r.GroupId).FacilityTile.HasValue)
                    || (r.RelocateTo.HasValue && !r.ReturnGoal.HasValue))   // on a move toward a far task already
                { StopHeadingBack(r); continue; }
                if (r.IsTravelling || r.RelocateTo.HasValue || Paused(r) || !r.Available || r.ReservedTask.HasValue || r.OnTemporaryTask || r.Activity != RobotActivity.None
                    || Movement.HoursToChargerFor(r)[r.Tile] > 1e-9)
                    continue;   // on a hop, charging for one, or not at a charger: decided again when it stands free at a charger
                if (!stranded(r) || (r.ReturnGoal.HasValue && r.Tile == r.ReturnGoal.Value)) { StopHeadingBack(r); continue; }   // work in reach, or it arrived
                int next;
                if (!r.ReturnGoal.HasValue)
                {
                    if (double.IsNaN(r.StrandedSince)) { r.StrandedSince = NowHours; continue; }
                    if (NowHours - r.StrandedSince < 1.0 - 1e-9) continue;   // it waits an hour first: work may turn up where it is
                    WorkTask? goal = null; double bestH = double.PositiveInfinity;
                    var routes = Movement.RoutesFor(r);
                    foreach (WorkTask o in open.Keys)
                    {
                        if (!Capable(r, o.Kind) || ProgramPriority(r, o.Kind) == TaskPriority.Disabled || robots.Exists(q => q.Task.HasValue && q.Task.Value.Equals(o))) continue;
                        double h = routes.HoursBetween(r.Tile, o.Tile);
                        if (h < bestH - 1e-9 || (Math.Abs(h - bestH) <= 1e-9 && goal.HasValue && Before(o, goal.Value))) { bestH = h; goal = o; }
                    }
                    next = -1;
                    if (goal.HasValue && !double.IsInfinity(bestH)) { next = ChargerChainToward(r, goal.Value).Next; if (next >= 0) { r.ReturnFor = goal; r.ReturnGoal = goal.Value.Tile; } }
                    if (next < 0 && HomeTile >= 0 && HomeTile != r.Tile) { next = ChargerChainTo(r, HomeTile).Next; if (next >= 0) { r.ReturnFor = null; r.ReturnGoal = HomeTile; } }
                    if (next < 0) continue;
                }
                else
                {
                    if (r.ReturnFor.HasValue && !open.ContainsKey(r.ReturnFor.Value))   // its task is gone: home from here on, never another outpost
                    {
                        r.ReturnFor = null;
                        if (HomeTile < 0 || HomeTile == r.Tile) { StopHeadingBack(r); continue; }
                        r.ReturnGoal = HomeTile;
                    }
                    next = r.ReturnFor.HasValue ? ChargerChainToward(r, r.ReturnFor.Value).Next : ChargerChainTo(r, r.ReturnGoal.Value).Next;
                    if (next < 0) { StopHeadingBack(r); continue; }
                }
                r.RelocateTo = next; r.RelocateFor = null;
                r.RelocateCharge = Math.Min(0.99, Math.Max(RobotSpecs.ResumeWorkFraction, HopShare(r, r.Tile, next) + 0.15));
            }
        }

        static bool Before(WorkTask a, WorkTask b) => a.Order != b.Order ? a.Order < b.Order : a.Tile != b.Tile ? a.Tile < b.Tile : a.Slot < b.Slot;

        static void StopHeadingBack(Robot r)
        {
            if (r.ReturnGoal.HasValue && r.RelocateTo.HasValue && !r.RelocateFor.HasValue) { r.RelocateTo = null; r.RelocateCharge = 0.0; }
            r.ReturnGoal = null; r.ReturnFor = null; r.StrandedSince = double.NaN;
        }

        /// <summary>The share of a full battery a drive from one tile to another takes, with the 20 % reserve (infinity when there is no way).</summary>
        double HopShare(Robot r, int from, int to)
        {
            double speed = r.Attribute(RobotAttribute.Speed);
            double h = Movement.RoutesFor(r).HoursBetween(from, to) / speed;
            if (double.IsInfinity(h)) return double.PositiveInfinity;
            var (heaterWh, cold) = OutdoorTrip(r, to, h);
            double usable = Math.Min(r.Battery.ColdFactor, cold) * r.Battery.CapacityWh;
            if (usable <= 0.0) return double.PositiveInfinity;
            return RobotSpecs.ReturnToChargeFraction + (Movement.EnergyWh(h) / r.Attribute(RobotAttribute.EnergyEfficiency) + Movement.TripClimbWh(r, from, to) + heaterWh) / usable;
        }

        /// <summary>
        /// The first charger on the shortest chain of chargers (in hops, each within a full charge) from the robot's tile to a charger from which it could do the task on
        /// a full battery, and the chain's length; (-1, 0) when there is none.
        /// </summary>
        (int Next, int Hops) ChargerChainToward(Robot r, WorkTask t) => ChargerChain(r, () => InRangeWhenCharged(r, t));

        /// <summary>The first charger on the shortest chain of chargers toward a charger tile (the lander), and the chain's length; (-1, 0) when there is none.</summary>
        (int Next, int Hops) ChargerChainTo(Robot r, int tile) => ChargerChain(r, () => r.Tile == tile);

        /// <summary>The shortest chain search; <paramref name="reach"/> is asked with the robot standing on each charger in turn.</summary>
        (int Next, int Hops) ChargerChain(Robot r, Func<bool> reach)
        {
            double[] toCharger = Movement.HoursToChargerFor(r);
            var chargers = new List<int>();
            for (int i = 0; i < toCharger.Length; i++) if (toCharger[i] <= 1e-9 && i != r.Tile) chargers.Add(i);
            if (chargers.Count == 0) return (-1, 0);
            int home = r.Tile;
            var first = new Dictionary<int, int>();
            var depth = new Dictionary<int, int> { [home] = 0 };
            var queue = new Queue<int>(); queue.Enqueue(home);
            int signature = r.RangeSigId, tripSignature = r.TripSigId; r.RangeSigId = -1; r.TripSigId = -1;   // the robot is moved about to ask the question from other tiles: its remembered answers are for the tile it stands on
            try
            {
                while (queue.Count > 0)
                {
                    int a = queue.Dequeue();
                    foreach (int b in chargers)
                    {
                        if (depth.ContainsKey(b) || HopShare(r, a, b) > MaxChainHopShare + 1e-9) continue;
                        depth[b] = depth[a] + 1;
                        first[b] = a == home ? b : first[a];
                        r.Tile = b;
                        bool there = reach();
                        r.Tile = home;
                        if (there) return (first[b], depth[b]);
                        queue.Enqueue(b);
                    }
                }
            }
            finally { r.Tile = home; r.RangeSigId = signature; r.TripSigId = tripSignature; }
            return (-1, 0);
        }

        /// <summary>Range with a full battery (a robot charging now could go later; long trips charge to full).</summary>
        bool InRangeWhenCharged(Robot r, WorkTask t) => !OutOfReachForSure(r, t) && TripChargeFor(r, t) <= 1.0 + 1e-9;

        /// <summary>
        /// True when a full battery cannot do the trip even with no heating at all: the driving and the climb alone are more than the reserve leaves of the capacity the battery holds now. Heating only adds to
        /// the energy and the cold only takes from the capacity, so <see cref="TripChargeFor"/> is then above 1 as well; asked first, it spares the hour-by-hour heater loop for far tiles. Haul pickups, whose
        /// need is the first segment, are never judged here.
        /// </summary>
        bool OutOfReachForSure(Robot r, WorkTask t)
        {
            if (Movement == null || !Movement.HasCharger || (t.Kind == TaskKind.Haul && HaulSegmentNeed != null)) return false;
            double speed = r.Attribute(RobotAttribute.Speed);
            double go = Movement.RoutesFor(r).HoursBetween(r.Tile, t.Tile) / speed;
            double back = Movement.HoursToChargerFor(r)[t.Tile] / speed;
            if (double.IsInfinity(go) || double.IsInfinity(back)) return false;   // the full check answers that
            double capacity = r.Battery.ColdFactor * r.Battery.CapacityWh;
            if (capacity <= 0.0) return false;
            double least = RobotSpecs.ReturnToChargeFraction + (Movement.EnergyWh(go + back) / r.Attribute(RobotAttribute.EnergyEfficiency) + Movement.TripClimbWh(r, r.Tile, t.Tile)) / capacity;
            bool sure = least > 1.0 + 1e-6;
            if (sure && SelfCheckMemos && FirstSelfCheck(1, r, t) && TripChargeUncached(r, t) <= 1.0 + 1e-9) throw new InvalidOperationException($"{r.Name} was ruled out of reach of {t.Kind}@{t.Tile}, but the full check finds it in reach.");
            return sure;
        }

        /// <summary>
        /// Share of capacity a robot needs at the start to get to a task and back to a charger keeping 20 %
        /// (∞ when it can't get there at all).
        /// </summary>
        /// <summary>Heater or cooler power a robot would run outdoors at a tile, W (set by the simulation from the weather; null: none counted).</summary>
        public System.Func<Robot, int, double> OutdoorHeaterWAt { get; set; }
        /// <summary>The energy of the first segment of a haul for this robot now, Wh, and the lowest body temperature on it (null: not a pickup).</summary>
        public System.Func<Robot, WorkTask, (double Wh, double MinC)?> HaulSegmentNeed { get; set; }
        /// <summary>Margin on the planned energy at dispatch ([rule] TBD): 1.0, because the plan's leg budget already keeps the 20 % reserve; 1.1 made robots charge to 88 % before every far haul and cut the five-year Viridia run from 38.6 MW to 14.3 MW (bisected).</summary>
        public const double HaulDispatchMargin = 1.0;
        /// <summary>One-way build trips to a leapfrog outpost: true when the robot may go to the tile and not come straight back (the simulation checks the survival window).</summary>
        public System.Func<Robot, int, bool> OneWayOutpostOk { get; set; }
        /// <summary>True when the air at a tile is below the operating minimum (the heater is then holding the battery cold).</summary>
        public System.Func<int, bool> OutdoorAirIsCold { get; set; }
        /// <summary>The heater energy of a trip and the lowest body temperature on it (one lumped body, 2026-11-26): the robot's body temperature now, the air at the destination, the hours outdoors.</summary>
        public System.Func<Robot, int, double, (double Wh, double MinC)> OutdoorTripHeater { get; set; }

        /// <summary>Heater Wh of a trip of this many hours and the battery capacity share it will keep at the lowest body temperature on it.</summary>
        (double Wh, double ColdFactor) OutdoorTrip(Robot r, int tile, double hours)
        {
            if (OutdoorTripHeater == null) return (0.0, 1.0);
            if (double.IsInfinity(hours) || double.IsNaN(hours)) return (double.PositiveInfinity, 1.0);   // no way there or back: the trip is never made (the hourly heater loop would never end)
            var (wh, minC) = OutdoorTripHeater(r, tile, hours);
            return (wh, RobotBattery.ColdCapacityFactor(minC));
        }

        internal double TripChargeFor(Robot r, WorkTask t)
        {
            if (Movement == null || !Movement.HasCharger)
                return 0.0;
            if (tripChargeMemo == null || r.TripSigId < 0) return TripChargeUncached(r, t);
            var key = new MemoKey(r.TripSigId, t);
            if (!tripChargeMemo.TryGetValue(key, out double c)) tripChargeMemo[key] = c = TripChargeUncached(r, t);
            else if (SelfCheckMemos && FirstSelfCheck(2, r, t) && !c.Equals(TripChargeUncached(r, t))) throw new InvalidOperationException($"Remembered trip charge for {r.Name} and {t.Kind}@{t.Tile} is {c}, worked out afresh it is {TripChargeUncached(r, t)}.");
            return c;
        }

        double TripChargeUncached(Robot r, WorkTask t)
        {
            if (t.Kind == TaskKind.Haul && HaulSegmentNeed != null)
            {
                var need = HaulSegmentNeed(r, t);
                if (need.HasValue)
                {
                    double cap = r.Battery.CapacityWh * RobotBattery.ColdCapacityFactor(need.Value.MinC);
                    if (cap <= 0.0) return double.PositiveInfinity;
                    return RobotSpecs.ReturnToChargeFraction + need.Value.Wh * HaulDispatchMargin / cap;   // charge for the whole first segment, not only the way to the pickup
                }
            }
            double speed = r.Attribute(RobotAttribute.Speed);
            double go = Movement.RoutesFor(r).HoursBetween(r.Tile, t.Tile) / speed;
            double back = Movement.HoursToChargerFor(r)[t.Tile] / speed;
            // outdoors on a cold world the battery is held at the operating limit, not at its sheltered temperature, so the capacity it will really have is the cold one (KI-46)
            var (heaterWh, outdoorCold) = OutdoorTrip(r, t.Tile, go + back);
            double usableCapacity = Math.Min(r.Battery.ColdFactor, outdoorCold) * r.Battery.CapacityWh;
            if (double.IsInfinity(go) || double.IsInfinity(back) || usableCapacity <= 0.0)
                return double.PositiveInfinity;
            // KI-46 for every outdoor task: the trip also pays the heater or cooler, hours outdoors times its power at the destination (and on the way back),
            // so on a cold world a robot does not set out with a battery that only covers the driving.
            return RobotSpecs.ReturnToChargeFraction + (Movement.EnergyWh(go + back) / r.Attribute(RobotAttribute.EnergyEfficiency) + Movement.TripClimbWh(r, r.Tile, t.Tile) + heaterWh) / usableCapacity;
        }

        /// <summary>The most charge a trip plan asks for: the bottom of the full band, where a robot counts as full and leaves the charger.</summary>
        internal const double MaxTripPlan = 1.0 - Robot.FullChargeTolerance;

        /// <summary>
        /// An idle robot whose only reachable work is beyond its usual 80 % charge (a far sea, say) charges fully for it
        /// first (game rule, 2026-11-14). Robots with a task, or with nothing that far, drop the plan.
        /// </summary>
        void PlanTripCharges(Dictionary<WorkTask, WorkTask> open)
        {
            var staffed = new HashSet<WorkTask>();
            foreach (Robot r in robots)
                if (r.Task.HasValue) staffed.Add(r.Task.Value);
            foreach (Robot r in robots)
            {
                if (r.Activity == RobotActivity.Charging && r.TripCharge > 0.0)
                    continue;   // already charging for it
                double need = 0.0;
                if (Movement != null && !r.Task.HasValue && !r.IsShutDown && !Paused(r) && !r.ManualTarget.HasValue
                    && r.Activity == RobotActivity.None)
                    foreach (WorkTask t in open.Keys)
                    {
                        if (staffed.Contains(t) || !Capable(r, t.Kind) || ProgramPriority(r, t.Kind) == TaskPriority.Disabled || InRange(r, t))
                            continue;
                        double c = TripChargeFor(r, t);
                        // a task the robot cannot reach at its present charge makes it charge for it, even below the usual 80 %. A plan never asks for more than the bottom of the full band
                        // (Robot.FullChargeTolerance): a robot inside the band counts as full and stops charging, so every planned trip must be in reach of it (2026-12-05).
                        if (c > Math.Min(RobotSpecs.ResumeWorkFraction, r.Battery.StateOfCharge + 1e-6) && c <= MaxTripPlan + 1e-9 && (need == 0.0 || c < need))
                            need = Math.Min(MaxTripPlan, c + 0.02);   // a little margin, inside the full band
                    }
                r.TripCharge = need;
            }
        }

        /// <summary>How reluctant a robot is to drop what it does: idle 0, else 1 + how urgent its task is.</summary>
        int Busyness(Robot r) => r.Task.HasValue ? 1 + (int)TaskPriority.Disabled - (int)ProgramPriority(r, r.Task.Value.Kind) : 0;

        WorkTask? BestFor(Robot r, IEnumerable<WorkTask> open, Staffing taken, HashSet<WorkTask> reservedTasks = null)
        {
            RobotGroup g = GetGroup(r.GroupId);
            OperatingProgram program = EffectiveProgram(r);
            if (program == OperatingProgram.TaskQueue)
            {
                var openSet = new HashSet<WorkTask>(open);
                foreach (WorkTask q in g.QueueItems)
                    if (openSet.Contains(q) && !taken.Contains(q) && (reservedTasks == null || !reservedTasks.Contains(q))
                        && Capable(r, q.Kind) && InRange(r, q))
                        foreach (WorkTask t in open)
                            if (t.Equals(q)) return t;
                return null;
            }
            WorkTask? best = null;
            TaskPriority bestP = TaskPriority.Disabled;
            foreach (WorkTask t in open)
            {
                if (taken.Contains(t) || !Capable(r, t.Kind))
                    continue;
                if (program == OperatingProgram.Facility && g.FacilityTile.HasValue && t.Tile != g.FacilityTile.Value)
                    continue;
                if (!InRange(r, t))
                    continue;
                TaskPriority p = ProgramPriority(r, t.Kind);
                if (p == TaskPriority.Disabled)
                    continue;
                if (!best.HasValue || p < bestP
                    || (p == bestP && (g.RankOf(t.Kind) < g.RankOf(best.Value.Kind)
                                       || (t.Kind == best.Value.Kind && t.Order < best.Value.Order))))
                {
                    best = t;
                    bestP = p;
                }
            }
            return best;
        }

        // ---- Group templates (kept with the save) ----

        readonly List<GroupTemplateRecord> groupTemplates = new List<GroupTemplateRecord>();

        /// <summary>The player's group templates in this game (built-in presets are not here).</summary>
        public IReadOnlyList<GroupTemplateRecord> GroupTemplates => groupTemplates;

        /// <summary>Keep a template, replacing one of the same name (case-insensitive). False for an empty name or no priorities.</summary>
        public bool SaveTemplate(GroupTemplateRecord t)
        {
            if (t == null || string.IsNullOrWhiteSpace(t.Name) || t.Priorities == null) return false;
            t.Name = t.Name.Trim();
            groupTemplates.RemoveAll(x => string.Equals(x.Name, t.Name, StringComparison.OrdinalIgnoreCase));
            groupTemplates.Add(t);
            return true;
        }

        public bool DeleteTemplate(string name) => groupTemplates.RemoveAll(x => x.Name == name) > 0;

        // ---- Saving ----

        public WorkforceState Capture()
        {
            var s = new WorkforceState { NextRobotId = nextRobotId, NextGroupId = nextGroupId, GroupCapacity = groupCapacity };
            foreach (GroupTemplateRecord t in groupTemplates)
                s.Templates.Add(new GroupTemplateRecord { Name = t.Name, Priorities = (int[])t.Priorities.Clone(), Program = t.Program, MaintenanceBelow = t.MaintenanceBelow, Ranking = t.Ranking != null ? (int[])t.Ranking.Clone() : new int[0] });
            foreach (RobotGroup g in groups)
            {
                var gs = new GroupRecord
                {
                    Id = g.Id, Name = g.Name, Automatic = g.Automatic, AutoKind = g.AutoKind, Program = g.Program, State = g.State,
                    HasInterruptTask = g.InterruptTask.HasValue,
                };
                if (g.InterruptTask.HasValue)
                {
                    gs.InterruptKind = g.InterruptTask.Value.Kind;
                    gs.InterruptTile = g.InterruptTask.Value.Tile;
                    gs.InterruptSlot = g.InterruptTask.Value.Slot;
                }
                foreach (var kv in g.Priorities)
                    gs.Priorities.Add(new PriorityRecord { Kind = kv.Key, Priority = kv.Value });
                gs.MaintenanceBelow = g.MaintenanceBelow;
                gs.HasFacility = g.FacilityTile.HasValue;
                gs.FacilityTile = g.FacilityTile ?? 0;
                if (g.Ranking != null) gs.Ranking.AddRange(g.Ranking);
                foreach (WorkTask q in g.QueueItems)
                    gs.Queue.Add(new QueueItemRecord { Kind = q.Kind, Tile = q.Tile, Slot = q.Slot });
                s.Groups.Add(gs);
            }
            foreach (Robot r in robots)
            {
                var rs = new RobotRecord
                {
                    Id = r.Id, Name = r.Name, Kind = r.Kind, GroupId = r.GroupId, Tile = r.Tile,
                    HasTask = r.Task.HasValue, OnTemporaryTask = r.OnTemporaryTask,
                    HasProgramOverride = r.ProgramOverride.HasValue,
                    ProgramOverride = r.ProgramOverride ?? OperatingProgram.Priority,
                    CriticallyDamaged = r.CriticallyDamaged,
                    HasReserved = r.ReservedTask.HasValue,
                    ReservedKind = r.ReservedTask?.Kind ?? TaskKind.Build,
                    ReservedTile = r.ReservedTask?.Tile ?? 0,
                    ReservedSlot = r.ReservedTask?.Slot ?? 0,
                    HasResume = r.ResumeTask.HasValue,
                    ResumeKind = r.ResumeTask?.Kind ?? TaskKind.Build,
                    ResumeTile = r.ResumeTask?.Tile ?? 0,
                    ResumeSlot = r.ResumeTask?.Slot ?? 0,
                    HasUpkeep = true,
                    BatteryStoredWh = r.Battery.StoredWh,
                    BatteryDeliveredWh = r.Battery.DeliveredWh,
                    HasBatteryAgeing = true,
                    BatteryDamage = r.Battery.Damage,
                    BatteryCycleTop = r.Battery.CycleTop,
                    BatteryCycleLow = r.Battery.CycleLow,
                    BatteryZeroDischarges = r.Battery.ZeroDischarges,
                    Condition = r.Condition,
                    Activity = r.Activity,
                    Modules = r.Modules,
                    SodiumBattery = r.SodiumBattery,
                    HopProgress = r.HopProgress,
                    HasManualTarget = r.ManualTarget.HasValue,
                    ManualTarget = r.ManualTarget ?? 0,
                    HasFacility = r.Facility.HasValue,
                    FacilityTile = r.Facility?.Tile ?? 0,
                    FacilitySlot = r.Facility?.Slot ?? 0,
                };
                if (r.Task.HasValue)
                {
                    rs.TaskKind = r.Task.Value.Kind;
                    rs.TaskTile = r.Task.Value.Tile;
                    rs.TaskSlot = r.Task.Value.Slot;
                }
                foreach (var kv in r.PriorityOverrides)
                    rs.PriorityOverrides.Add(new PriorityRecord { Kind = kv.Key, Priority = kv.Value });
                rs.Connected = r.Connected;
                rs.HoursOffline = r.HoursOffline;
                rs.SyncedRulebookVersion = r.SyncedRulebookVersion;
                rs.CachedProgram = r.CachedProgram;
                rs.UnsyncedFindings = r.UnsyncedFindings;
                rs.ExposedEmptyHours = r.ExposedEmptyHours;
                rs.BatteryTempC = r.BatteryTempC;
                rs.BodyTempC = r.BodyTempC;
                rs.CachedBrownoutRisk = r.CachedNeeds.BrownoutRisk;
                rs.CachedSitesWaiting = r.CachedNeeds.SitesWaiting;
                foreach (var kv in r.CachedPriorities)
                    rs.CachedPriorities.Add(new PriorityRecord { Kind = kv.Key, Priority = kv.Value });
                rs.Route.AddRange(r.Route);
                s.Robots.Add(rs);
            }
            return s;
        }

        /// <summary>Replace everything with a saved workforce. Returns false (and changes nothing) if it is unusable.</summary>
        public bool Restore(WorkforceState s)
        {
            if (s == null || s.Robots == null || s.Groups == null || s.Robots.Count == 0)
                return false;
            groupTemplates.Clear();   // version 72; an older save has none
            if (s.Templates != null)
                foreach (GroupTemplateRecord t in s.Templates)
                    if (t != null && t.Priorities != null && !string.IsNullOrWhiteSpace(t.Name)) groupTemplates.Add(t);
            var newGroups = new List<RobotGroup>();
            foreach (GroupRecord gs in s.Groups)
            {
                var g = new RobotGroup(gs.Id, gs.Name, gs.Automatic, gs.AutoKind)
                {
                    Program = IsImplemented(gs.Program) ? gs.Program : OperatingProgram.Priority,
                    State = gs.State,
                    InterruptTask = gs.HasInterruptTask ? new WorkTask(gs.InterruptKind, gs.InterruptTile, gs.InterruptSlot) : (WorkTask?)null,
                };
                if (g.State == GroupState.Interrupted && !g.InterruptTask.HasValue)
                    g.State = GroupState.Automatic;
                if (gs.Priorities != null)
                    foreach (PriorityRecord p in gs.Priorities)
                        g.Priorities[p.Kind] = p.Priority;
                // Saves before version 11 have no facility, ranking or queue.
                g.FacilityTile = gs.HasFacility ? gs.FacilityTile : (int?)null;
                // Saves before version 15 have no maintenance rule: the default.
                g.MaintenanceBelow = gs.MaintenanceBelow > 0.0 ? gs.MaintenanceBelow : RobotSpecs.MaintenanceBelowCondition;
                if (gs.Ranking != null && gs.Ranking.Count > 0) g.Ranking = new List<TaskKind>(gs.Ranking);
                if (gs.Queue != null)
                    foreach (QueueItemRecord q in gs.Queue)
                        g.QueueItems.Add(new WorkTask(q.Kind, q.Tile, q.Slot));
                newGroups.Add(g);
            }
            groups.Clear();
            groups.AddRange(newGroups); groupIndex = null;
            Tasks.Clear();
            changes.Clear();
            robots.Clear();
            foreach (RobotRecord rs in s.Robots)
            {
                var r = new Robot(rs.Id, rs.Name, rs.Kind, rs.Tile)
                {
                    Task = rs.HasTask ? new WorkTask(rs.TaskKind, rs.TaskTile, rs.TaskSlot) : (WorkTask?)null,
                    OnTemporaryTask = rs.HasTask && rs.OnTemporaryTask,
                    ProgramOverride = rs.HasProgramOverride && IsImplemented(rs.ProgramOverride) ? rs.ProgramOverride : (OperatingProgram?)null,
                };
                if (rs.PriorityOverrides != null)
                    foreach (PriorityRecord p in rs.PriorityOverrides)
                        r.PriorityOverrides[p.Kind] = p.Priority;
                // Saves before version 22 have no network: the robot comes back connected (UpdateConnections syncs it).
                r.Connected = rs.Connected;
                r.HoursOffline = rs.HoursOffline;
                r.SyncedRulebookVersion = rs.SyncedRulebookVersion;
                r.CachedProgram = rs.CachedProgram;
                r.UnsyncedFindings = rs.UnsyncedFindings;
                r.ExposedEmptyHours = Math.Max(0.0, rs.ExposedEmptyHours);
                r.BatteryTempC = rs.BatteryTempC;
                r.BodyTempC = rs.BodyTempC;
                r.CachedNeeds = new ColonyNeeds(rs.CachedBrownoutRisk, rs.CachedSitesWaiting);
                if (rs.CachedPriorities != null)
                    foreach (PriorityRecord p in rs.CachedPriorities)
                        r.CachedPriorities[p.Kind] = p.Priority;
                // Saves before version 8 have no battery or condition: the robot comes back charged and like new.
                r.Modules = rs.Modules;
                r.SodiumBattery = rs.SodiumBattery;
                r.CriticallyDamaged = rs.CriticallyDamaged;
                // Saves before version 14 have no reservations or tasks to go back to.
                r.ReservedTask = rs.HasReserved ? new WorkTask(rs.ReservedKind, rs.ReservedTile, rs.ReservedSlot) : (WorkTask?)null;
                r.ResumeTask = rs.HasResume ? new WorkTask(rs.ResumeKind, rs.ResumeTile, rs.ResumeSlot) : (WorkTask?)null;
                // Saves before version 12 have no routes: robots stand where they were.
                if (rs.Route != null) r.Route.AddRange(rs.Route);
                r.HopProgress = Math.Max(0.0, Math.Min(1.0, rs.HopProgress));
                r.ManualTarget = rs.HasManualTarget ? rs.ManualTarget : (int?)null;
                if (Math.Abs(r.DesignBatteryWh - r.Battery.NominalWh) > 1e-9)
                    r.Battery = new RobotBattery(r.DesignBatteryWh);
                if (rs.HasUpkeep)
                {
                    // Saves before version 15 count health from full cycles only.
                    if (rs.HasBatteryAgeing)
                        r.Battery.Restore(rs.BatteryDeliveredWh, rs.BatteryStoredWh, rs.BatteryDamage, rs.BatteryCycleTop,
                                          rs.BatteryCycleLow, rs.BatteryZeroDischarges);
                    else
                        r.Battery.Restore(rs.BatteryDeliveredWh, rs.BatteryStoredWh);
                    r.Condition = Math.Max(0.0, Math.Min(1.0, rs.Condition));
                    if (rs.Activity != RobotActivity.None && rs.HasFacility)
                    {
                        r.Activity = rs.Activity;
                        r.Facility = (rs.FacilityTile, rs.FacilitySlot);
                    }
                    if (r.Activity != RobotActivity.None)
                    {
                        r.Task = null;
                        r.OnTemporaryTask = false;
                    }
                }
                robots.Add(r);
                RobotGroup g = GetGroup(rs.GroupId);
                if (g != null) { g.MemberIds.Add(r.Id); r.GroupId = g.Id; }
                else Join(r, AutoGroupWithRoom(r.Kind));
            }
            nextRobotId = Math.Max(s.NextRobotId, MaxId(robots) + 1);
            nextGroupId = Math.Max(s.NextGroupId, MaxGroupId() + 1);
            groupCapacity = Math.Max(1, s.GroupCapacity > 0 ? s.GroupCapacity : DefaultGroupCapacity);
            return true;
        }

        /// <summary>Back to the start of a colony: one General robot at <paramref name="tile"/> (spec: starting_units 1).</summary>
        /// <param name="starters">General robots to start with (tests that follow one robot use 1).</param>
        public void Reset(int tile, int starters = StarterRobots)
        {
            robots.Clear();
            groups.Clear(); groupIndex = null;
            nextRobotId = nextGroupId = 1;
            groupCapacity = DefaultGroupCapacity;
            for (int i = 0; i < Math.Max(1, starters); i++)
                AddRobot(RobotKind.General, tile);
        }

        /// <summary>General robots the lander brings (director, 2026-11-14; was 1).</summary>
        public const int StarterRobots = 3;

        static int MaxId(List<Robot> list)
        {
            int m = 0;
            foreach (Robot r in list) m = Math.Max(m, r.Id);
            return m;
        }

        int MaxGroupId()
        {
            int m = 0;
            foreach (RobotGroup g in groups) m = Math.Max(m, g.Id);
            return m;
        }
    }
}
