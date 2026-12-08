using System;
using System.Collections.Generic;
using KardashevAscent.Simulation.Operations;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>
    /// Outpost builders and the cut-off call-in (decided 2026-12-08, balance owner). On record-built Viridia 1442 the builder of a one-way outpost was out of the network's reach
    /// for more than the starter rule's 6 h when it arrived, so "Return to the hub when cut off" called it in on arrival; it dropped the site, drove back, charged and took
    /// the site again, every day for a year, and the outpost never started with its whole kit on the tile. A robot that is building such an outpost already has its orders,
    /// so a rule whose only condition is a cut-off time is waived for it, under guards that keep it from stranding:
    /// <list type="number">
    /// <item>its task is Build at a one-way outpost site that the one-way verdict allows for it, and the site's whole kit is on the tile;</item>
    /// <item>the site's progress has risen within the last <see cref="OutpostBuilderStallHours"/> hours while it is cut off;</item>
    /// <item>its charge is at least <see cref="OutpostBuilderMinSoc"/>; the waiver ends with the task;</item>
    /// <item>every other rule (night safing, low battery, damage) applies as before.</item>
    /// </list>
    /// </summary>
    public sealed partial class PlanetSimulation
    {
        /// <summary>Hours without site progress, cut off, after which the waiver ends ([rule] TBD, 2026-12-08).</summary>
        public const double OutpostBuilderStallHours = 12.0;

        /// <summary>The waiver ends below this state of charge ([rule] TBD: the starter night-safing floor, 2026-12-08).</summary>
        public const double OutpostBuilderMinSoc = 0.25;

        /// <summary>Per robot: the outpost tile, its progress last seen and when it last rose.</summary>
        internal readonly Dictionary<int, (int Tile, double Progress, double RoseAt)> outpostBuilderWatch = new Dictionary<int, (int, double, double)>();

        /// <summary>Robots told in the field log that the call-in is waived for them, per outpost tile (said once).</summary>
        readonly HashSet<(int Robot, int Tile)> outpostWaiverLogged = new HashSet<(int, int)>();

        /// <summary>Is this rule's only condition a cut-off time (the kind waived for outpost builders)?</summary>
        static bool CutOffOnly(Rule rule)
        {
            if (rule.Response.Kind != ResponseKind.SafeMode || rule.Conditions.Count == 0) return false;
            foreach (RuleCondition c in rule.Conditions) if (c.Kind != ConditionKind.CutOffForHours) return false;
            return true;
        }

        double OutpostProgress(int tile)
        {
            double p = 0.0;
            for (int sl = 0; sl < SlotCount(tile); sl++)
                if (GetBuilding(tile, sl) != BuildingType.None && Build.QueueCount > 0 && Build.IsQueued(tile, sl)) p += ConstructionProgress(tile, sl);
            return p;
        }

        /// <summary>Everything the robot's own site still needs is on the tile (outposts are built in stages, panel first, so the rest of the outpost's kit may still be on its way).</summary>
        bool SiteKitOnTile(int tile, int slot)
        {
            MaterialBill left = Build.RemainingAt(tile, slot);
            foreach (Resources.Material m in Resources.Materials.All)
                if (left[m] > KgAt(tile, m) + 1e-6) return false;
            return true;
        }

        /// <summary>The outpost tile whose builder this robot is, with the cut-off call-in waived, or -1. Updates the stall watch; call once per rule evaluation.</summary>
        internal int OutpostBuilderWaiver(Robot r)
        {
            int tile = r.Task.HasValue && r.Task.Value.Kind == TaskKind.Build ? r.Task.Value.Tile : -1;
            if (tile < 0 || !WiredGrid || IsPowered(tile) || !OutpostSites(tile, out _, out _)
                || r.Battery.StateOfCharge < OutpostBuilderMinSoc || !SiteKitOnTile(tile, r.Task.Value.Slot) || !(Workforce.OneWayOutpostOk?.Invoke(r, tile) ?? OneWayVerdict(r, tile).Allowed))
            {
                outpostBuilderWatch.Remove(r.Id);
                return -1;
            }
            double progress = OutpostProgress(tile);
            if (r.Connected || !outpostBuilderWatch.TryGetValue(r.Id, out var w) || w.Tile != tile || progress > w.Progress + 1e-9)
            {
                outpostBuilderWatch[r.Id] = (tile, progress, TimeHours);
                return tile;
            }
            return TimeHours - w.RoseAt < OutpostBuilderStallHours ? tile : -1;
        }

        /// <summary>The robot's status while the call-in is waived for it, or null.</summary>
        public string OutpostBuilderStatus(Robot r)
        {
            if (r.Connected || !outpostBuilderWatch.TryGetValue(r.Id, out var w)) return null;
            var (_, rule) = CutOffLimitRule();
            return rule == null ? null : $"Cut off, finishing outpost at tile {w.Tile} (rule \"{rule}\" waived for outpost builders)";
        }

        /// <summary>The enabled cut-off-only rule with the shortest limit for this robot's synced rulebook, by name, or null.</summary>
        (double Hours, string Rule) CutOffLimitRule()
        {
            if (rulebook.CurrentNumber == 0) return (double.PositiveInfinity, null);
            double best = double.PositiveInfinity; string name = null;
            foreach (Rule rule in rulebook.Current.Rules)
            {
                if (!rule.Enabled || !CutOffOnly(rule)) continue;
                double h = double.NegativeInfinity;
                foreach (RuleCondition c in rule.Conditions) h = Math.Max(h, c.Value);
                if (h < best) { best = h; name = rule.Name; }
            }
            return (best, name);
        }

        /// <summary>Does this rule apply to this robot now, with the outpost builders' waiver? (<paramref name="waived"/>: the outpost tile, or -1.)</summary>
        internal bool AppliesWithWaiver(Rule rule, Robot r, int waived) => Applies(rule, r) && !(waived >= 0 && CutOffOnly(rule));

        /// <summary>The rules of the current rulebook, for tests.</summary>
        internal System.Collections.Generic.IReadOnlyList<Rule> CurrentRulesForTest() => rulebook.Current.Rules;

        void NoteOutpostWaiver(Robot r, int tile, int version)
        {
            if (tile < 0 || r.Connected || !outpostWaiverLogged.Add((r.Id, tile))) return;
            string status = OutpostBuilderStatus(r);
            if (status != null) Log($"Robot {r.Id}", "Rule waived", tile, "tile", r.Name, $"{r.Name}: {status}.", r.Id, 0, version);
        }
    }
}
