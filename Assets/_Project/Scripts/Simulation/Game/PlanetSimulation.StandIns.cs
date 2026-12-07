using System;
using System.Collections.Generic;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>
    /// Stand-ins in building bills (director 2026-11-15: a colony must be able to start on every planet). A building is
    /// wired with copper when the colony has the copper for it, else with aluminium refined from rock when it has that;
    /// lithium and sodium cells the same way. A site nothing has gone into yet switches to whichever the stock can
    /// supply, so a site placed before the metal is there waits for copper or aluminium, whichever comes first. Once
    /// materials go in, the choice is kept (and saved), so taking the building down gives back what it was made of.
    /// </summary>
    public sealed partial class PlanetSimulation
    {
        readonly Dictionary<(int Tile, int Slot), StandIn> standIns = new Dictionary<(int, int), StandIn>();

        static readonly (Material Ore, Material Sub, StandIn Flag, double Ratio)[] Swaps =
        {
            (Material.Copper, Material.Aluminium, StandIn.AluminiumForCopper, StandIns.AluminiumPerCopperKg),
            (Material.Lithium, Material.Sodium, StandIn.SodiumForLithium, StandIns.SodiumPerLithiumKg),
            (Material.Rock, Material.Slag, StandIn.SlagForRock, StandIns.SlagPerRockKg),
        };

        /// <summary>A part-paid site waits this long with no payment before it may be started over with the ore, hours ([rule] TBD: a week).</summary>
        public static double StandInRestartAfterHours = 7.0 * 24.0;   // a field so a test can shorten it
        /// <summary>
        /// A part-paid site with less than this share of its bill paid does not wait to be started over ([rule] TBD: a tenth). A restart gives its crumb of ore back to stock, the next
        /// site takes it up, and that site used to wait another week for nothing (Mars 2026-12-05: 0.96 kg of an 18 kg lithium bill, 5.3 % of a battery).
        /// </summary>
        public const double StandInCrumbShare = 0.10;
        readonly Dictionary<(int Tile, int Slot), (double Share, double Since)> shareSeen = new Dictionary<(int, int), (double, double)>();

        /// <summary>Part-paid sites started over with the ore instead of a stand-in (balance runs; not saved).</summary>
        public int StandInRestarts { get; private set; }
        /// <summary>One line per restart: when, which site, how much of it was paid (balance runs; not saved).</summary>
        public readonly List<string> StandInRestartNotes = new List<string>();

        static bool Unlocked(Material sub, int milestones) => milestones >= RobotTech.UnlockMilestone(sub);

        /// <summary>
        /// The stand-ins for a (copper/lithium) bill, given what is free in stock and what was used so far: switch to the
        /// stand-in only when the stock has it and not the ore metal; switch back only when it has the ore metal and not
        /// the stand-in. Otherwise keep what it was.
        /// </summary>
        StandIn ChooseStandIns(MaterialBill bill, MaterialBill reserved, StandIn was = StandIn.None)
        {
            StandIn use = was;
            foreach (var (ore, sub, flag, ratio) in Swaps)
            {
                double kg = bill[ore];
                if (kg <= 0.0) { use &= ~flag; continue; }
                bool oreCovers = Materials[ore] - reserved[ore] >= kg - 1e-9;
                bool subCovers = Unlocked(sub, UnlockLevel) && Materials[sub] - reserved[sub] >= kg * ratio - 1e-9;
                if (!oreCovers && subCovers) use |= flag;
                else if (oreCovers && !subCovers) use &= ~flag;
            }
            return use;
        }

        /// <summary>
        /// Sites nothing has gone into yet take whichever metal the stock can supply (in queue order, each after the
        /// ones before it). Called before work is handed out.
        /// </summary>
        void ReconsiderStandIns()
        {
            if (Build.QueueCount == 0) return;
            var reserved = new MaterialBill();
            var changes = new List<(int Tile, int Slot, MaterialBill Bill, StandIn Use)>();
            var restarts = new List<(int Tile, int Slot, MaterialBill Bill, StandIn Use)>();
            var shareBefore = new Dictionary<int, double>();
            foreach (var site in Build.Sites())
            {
                MaterialBill bill = site.Bill;
                double share = site.Share;
                if (site.Share > 0.0 && site.Share < 1.0 - 1e-9)
                {
                    // only a site that has not been paid anything for a week: one that is still being paid is not stuck, and starting it over would cost it its progress (2-year Viridia: +12 days to M2)
                    if (!shareSeen.TryGetValue((site.Tile, site.Slot), out var seen) || System.Math.Abs(seen.Share - site.Share) > 1e-12) shareSeen[(site.Tile, site.Slot)] = seen = (site.Share, TimeHours);
                    if (site.Share < StandInCrumbShare || TimeHours - seen.Since >= StandInRestartAfterHours - 1e-9) {
                    // A part-paid site that was made with a stand-in the colony has no more of while the ore has come back is started over with the ore (2026-12-02): before, it kept
                    // the stand-in for ever (a panel on Viridia waited four years for 2.3 kg of aluminium with 1,900 kg of copper in stock).
                    StandIn was = StandInsAt(site.Tile, site.Slot);
                    MaterialBill plain = Undo(bill, was);
                    StandIn use = was;
                    foreach (var (ore, sub, flag, ratio) in Swaps)
                    {
                        if ((was & flag) == 0)
                        {
                            // The other way round (2026-12-04): the ore owed is not in stock and the stock has the whole stand-in amount, so the site is started over with the stand-in.
                            bool oreShort = bill[ore] > 0.0 && Materials[ore] - reserved[ore] < bill[ore] * (1.0 - site.Share) - 1e-9;
                            bool subWhole = Unlocked(sub, UnlockLevel) && Materials[sub] - reserved[sub] >= plain[ore] * ratio - 1e-9;
                            if (oreShort && subWhole && haulBook.InFlightTo(site.Tile, ore) <= 1e-9) use |= flag;
                            continue;
                        }
                        if (bill[sub] <= 0.0) continue;
                        bool oreCovers = Materials[ore] - reserved[ore] >= plain[ore] - 1e-9;
                        bool subShort = Materials[sub] - reserved[sub] < bill[sub] * (1.0 - site.Share) - 1e-9;
                        if (oreCovers && subShort && haulBook.InFlightTo(site.Tile, sub) <= 1e-9) use &= ~flag;
                    }
                    if (use != was)
                    {
                        bill = StandIns.Apply(plain, use);
                        share = 0.0;
                        restarts.Add((site.Tile, site.Slot, bill, use));
                        shareBefore[site.Tile * 1000 + site.Slot] = site.Share;
                    }
                    }
                }
                else if (site.Share <= 0.0 && site.WorkDone <= 0.0)
                {
                    StandIn was = StandInsAt(site.Tile, site.Slot);
                    MaterialBill plain = Undo(bill, was);
                    StandIn use = ChooseStandIns(plain, reserved, was);
                    if (use != was)
                    {
                        bill = StandIns.Apply(plain, use);
                        changes.Add((site.Tile, site.Slot, bill, use));
                    }
                }
                reserved = reserved.Plus(bill.Times(1.0 - share));
            }
            foreach (var r in restarts)
            {
                Build.Restart(r.Tile, r.Slot, r.Bill, StockAt(r.Tile));
                if (r.Use != StandIn.None) standIns[(r.Tile, r.Slot)] = r.Use;
                else standIns.Remove((r.Tile, r.Slot));
                StandInRestarts++;
                StandInRestartNotes.Add($"hour {TimeHours:0.0}: site {GetBuilding(r.Tile, r.Slot)}@{r.Tile}.{r.Slot} restarted, share before {shareBefore.GetValueOrDefault(r.Tile * 1000 + r.Slot):0.000}");
            }
            foreach (var c in changes)
            {
                Build.Rebill(c.Tile, c.Slot, c.Bill);
                if (c.Use != StandIn.None) standIns[(c.Tile, c.Slot)] = c.Use;
                else standIns.Remove((c.Tile, c.Slot));
            }
        }

        /// <summary>The buildings the lander's refinery kit has the copper for: one of each (2026-12-08, [rule]).</summary>
        public static readonly BuildingType[] RefineryKitTypes = { BuildingType.AluminaPlant, BuildingType.Electrolyser };

        /// <summary>Whether the kit's copper for this building type is still with the lander: no site or building of the type uses it (a cancelled site or a salvaged building gives it back).</summary>
        public bool RefineryKitHolds(BuildingType type)
        {
            if (Array.IndexOf(RefineryKitTypes, type) < 0) return false;
            foreach (var kv in standIns)
                if ((kv.Value & StandIn.CopperFromRefineryKit) != 0 && GetBuilding(kv.Key.Tile, kv.Key.Slot) == type) return false;
            return true;
        }

        /// <summary>Copper still in the refinery kit, kg (shown with the stock; no other site can take it).</summary>
        public double RefineryKitCopperKg
        {
            get
            {
                double kg = 0.0;
                foreach (BuildingType t in RefineryKitTypes)
                    if (RefineryKitHolds(t)) kg += BuildBill(t)[Material.Copper];
                return kg;
            }
        }

        /// <summary>
        /// The first site of a kit type in queue order that nothing has gone into yet takes the kit's copper: its bill owes no copper (nor the aluminium standing in for it).
        /// Called before the stand-ins are reconsidered, so the kit never goes to any other site and no stand-in eats into it.
        /// </summary>
        void ApplyRefineryKit()
        {
            if (Build.QueueCount == 0) return;
            foreach (BuildingType type in RefineryKitTypes)
            {
                if (!RefineryKitHolds(type)) continue;
                foreach (var site in Build.Sites())
                {
                    if (GetBuilding(site.Tile, site.Slot) != type || site.Share > 0.0 || site.WorkDone > 0.0) continue;
                    StandIn was = StandInsAt(site.Tile, site.Slot);
                    StandIn use = (was & ~StandIn.AluminiumForCopper) | StandIn.CopperFromRefineryKit;
                    Build.Rebill(site.Tile, site.Slot, StandIns.Apply(Undo(site.Bill, was), use));
                    standIns[(site.Tile, site.Slot)] = use;
                    break;
                }
            }
        }

        /// <summary>The kg of a stand-in (aluminium, sodium, slag) the whole of a site would take if it switched to it: 0 when the slot has no site, the site already uses it, or its bill has nothing it replaces.</summary>
        public double StandInNeedKg(int tileId, int slot, Material material)
        {
            foreach (var site in Build.Sites())
            {
                if (site.Tile != tileId || site.Slot != slot) continue;
                StandIn was = StandInsAt(tileId, slot);
                foreach (var (ore, sub, flag, ratio) in Swaps)
                    if (sub == material && (was & flag) == 0) return Undo(site.Bill, was)[ore] * ratio;
            }
            return 0.0;
        }

        /// <summary>The copper/lithium bill a stand-in bill was made from.</summary>
        static MaterialBill Undo(MaterialBill bill, StandIn use)
        {
            foreach (var (ore, sub, flag, ratio) in Swaps)
                if ((use & flag) != 0 && bill[sub] > 0.0)
                    bill = bill.Without(sub).Add(ore, bill[sub] / ratio);
            return bill;
        }

        /// <summary>What a building of this type would take if placed now, with its stand-ins (for the build bar).</summary>
        public MaterialBill BillToBuild(BuildingType type)
        {
            MaterialBill bill = BuildBill(type);
            if (RefineryKitHolds(type)) bill = bill.Without(Material.Copper);   // the kit brings its copper
            return StandIns.Apply(bill, ChooseStandIns(bill, Build.Remaining));
        }

        /// <summary>The stand-ins a building (or site) uses.</summary>
        public StandIn StandInsAt(int tileId, int slot) => standIns.TryGetValue((tileId, slot), out StandIn s) ? s : StandIn.None;

        /// <summary>A bill with the stand-ins of the building at this slot.</summary>
        MaterialBill WithStandIns(MaterialBill bill, int tileId, int slot) => StandIns.Apply(bill, StandInsAt(tileId, slot));

        /// <summary>Start a construction site, choosing its stand-ins. True when it needs nothing (finished now).</summary>
        bool StartSite(int tileId, int slot, MaterialBill bill, double workHours)
        {
            if (Debug.FreeBuilding)
            {
                standIns.Remove((tileId, slot));
                return Build.Start(tileId, slot, new MaterialBill(), 0.0);   // debug: nothing to pay, nothing to wait for
            }
            StandIn use = ChooseStandIns(bill, Build.Remaining);
            if (use != StandIn.None) standIns[(tileId, slot)] = use;
            else standIns.Remove((tileId, slot));
            return Build.Start(tileId, slot, StandIns.Apply(bill, use), workHours);
        }
    }
}
