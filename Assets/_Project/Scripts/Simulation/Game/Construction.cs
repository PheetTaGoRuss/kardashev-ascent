using KardashevAscent.Simulation.Energy;
using KardashevAscent.Simulation.Resources;
using System;
using System.Collections.Generic;

namespace KardashevAscent.Simulation.Game
{
    /// <summary>
    /// The colony's construction sites (director, 2026-11-14: buildings are built from real materials, not power).
    /// A new building waits as a site with its bill of materials (<see cref="BuildCosts"/>). While a robot works on it,
    /// it takes materials from the colony's stock (<see cref="Pay"/>): each time, the same share of every material on
    /// its bill, as much as the scarcest one allows, so a site is always some share paid. Robots on the site also put in
    /// work (<see cref="Work"/>, <see cref="BuildTimes.Hours(BuildingType, double)"/>), never more than the materials delivered allow. It is
    /// finished when all its materials are in and the work is done; a site does nothing until then. Cancelling a site gives back what was put into it; taking down a
    /// finished building gives back <see cref="BuildCosts.SalvageShare"/> of its bill.
    /// </summary>
    public sealed class Construction
    {
        sealed class Site
        {
            public (int Tile, int Slot) Key;
            public MaterialBill Bill;
            public double Share;
            public double WorkHours;
            public double WorkDone;

            /// <summary>Building progress 0–1: the work done (the work can't run ahead of the materials).</summary>
            public double Progress => WorkHours > 0.0 ? Math.Min(1.0, WorkDone / WorkHours) : Share;
        }

        readonly List<Site> queue = new List<Site>();
        /// <summary>The keys in <see cref="queue"/> (each slot is queued at most once), so <see cref="IsQueued"/> is a lookup, not a scan: the haul planner asks it for every battery many times a step.</summary>
        readonly HashSet<(int, int)> queued = new HashSet<(int, int)>();

        /// <summary>False: a site is finished as soon as its materials are in (no work time; for tests about other things).</summary>
        public bool TimeEnabled { get; set; } = true;

        /// <summary>Construction sites still waiting for materials or a robot.</summary>
        public int QueueCount => queue.Count;

        /// <summary>Materials still needed to finish every site.</summary>
        public MaterialBill Remaining
        {
            get
            {
                var sum = new MaterialBill();
                foreach (Site s in queue)
                    sum = sum.Plus(s.Bill.Times(1.0 - s.Share));
                return sum;
            }
        }

        public bool IsQueued(int tile, int slot) => queued.Contains((tile, slot));

        /// <summary>How far a site is built, 0–1; 1 when it is not a site (finished, or nothing there).</summary>
        public double Progress(int tile, int slot)
        {
            int i = Find((tile, slot));
            return i < 0 ? 1.0 : queue[i].Progress;
        }

        /// <summary>Share of a site's materials delivered, 0–1 (1 when it is no site).</summary>
        public double MaterialShare(int tile, int slot)
        {
            int i = Find((tile, slot));
            return i < 0 ? 1.0 : queue[i].Share;
        }

        /// <summary>Work done and work needed on a site, hours (0, 0 when it is no site).</summary>
        public (double Done, double Total) WorkAt(int tile, int slot)
        {
            int i = Find((tile, slot));
            return i < 0 ? (0.0, 0.0) : (queue[i].WorkDone, queue[i].WorkHours);
        }

        /// <summary>
        /// Robots put <paramref name="hours"/> of work into a site (a crew's hours at its rate), up to what the materials
        /// delivered so far allow. Returns the hours that went in.
        /// </summary>
        public double Work(int tile, int slot, double hours)
        {
            int i = Find((tile, slot));
            if (i < 0 || hours <= 0.0)
                return 0.0;
            Site s = queue[i];
            double cap = s.Share * s.WorkHours;
            double add = Math.Max(0.0, Math.Min(hours, cap - s.WorkDone));
            s.WorkDone += add;
            return add;
        }

        /// <summary>What a site still needs (empty when it is no site).</summary>
        public MaterialBill RemainingAt(int tile, int slot)
        {
            int i = Find((tile, slot));
            return i < 0 ? new MaterialBill() : queue[i].Bill.Times(1.0 - queue[i].Share);
        }

        /// <summary>
        /// Start a building with this bill. Returns true when it needs nothing (finished now); otherwise it waits as a
        /// site until a robot brings the materials.
        /// </summary>
        public bool Start(int tile, int slot, MaterialBill bill, double workHours = 0.0)
        {
            if (bill == null) throw new ArgumentNullException(nameof(bill));
            if (IsQueued(tile, slot)) throw new InvalidOperationException($"Slot {tile}.{slot} is already a construction site.");
            if (bill.IsEmpty)
                return true;
            queued.Add((tile, slot));
            queue.Add(new Site { Key = (tile, slot), Bill = bill, Share = 0.0, WorkHours = TimeEnabled ? Math.Max(0.0, workHours) : 0.0 });
            return false;
        }

        /// <summary>
        /// Put back a site exactly as it was (when a game is loaded); it goes to the end of the queue.
        /// <paramref name="workDone"/> null: a save from before construction time (version 27): work as far as its materials.
        /// </summary>
        public void RestoreSite(int tile, int slot, MaterialBill bill, double share, double? workDone = null, double workHours = 0.0)
        {
            if (IsQueued(tile, slot)) throw new InvalidOperationException($"Slot {tile}.{slot} is already a construction site.");
            bill = bill ?? new MaterialBill();
            share = Math.Max(0.0, Math.Min(share, 1.0));
            double hours = TimeEnabled ? Math.Max(0.0, workHours) : 0.0;
            queued.Add((tile, slot));
            queue.Add(new Site { Key = (tile, slot), Bill = bill, Share = share, WorkHours = hours,
                                 WorkDone = Math.Max(0.0, Math.Min(workDone ?? share * hours, share * hours)) });
        }

        /// <summary>
        /// Give a site nothing has gone into yet a new bill (a stand-in metal). Returns false, changing nothing, if it is
        /// no site or materials or work are already in it.
        /// </summary>
        public bool Rebill(int tile, int slot, MaterialBill bill)
        {
            int i = Find((tile, slot));
            if (i < 0 || bill == null || queue[i].Share > 0.0 || queue[i].WorkDone > 0.0)
                return false;
            queue[i].Bill = bill;   // the same work: only the metal changes
            return true;
        }

        /// <summary>
        /// Start a part-paid site over with another bill (a stand-in dropped for its ore, decided 2026-12-02): everything paid is given back to <paramref name="stock"/> as a cancel would, the new bill
        /// is owed in full (Share 0), the work done stays and the queue position is kept. Returns what was given back, or null if it is no site.
        /// </summary>
        public MaterialBill Restart(int tile, int slot, MaterialBill bill, MaterialStock stock)
        {
            int i = Find((tile, slot));
            if (i < 0 || bill == null) return null;
            MaterialBill refund = queue[i].Bill.Times(queue[i].Share);
            queue[i].Bill = bill;
            queue[i].Share = 0.0;
            using (stock.Because(Resources.MassReason.SiteRefunded)) AddTo(stock, refund);
            return refund;
        }

        /// <summary>Remove a site and give back the materials already in it. Returns them (empty if it was no site).</summary>
        public MaterialBill Cancel(int tile, int slot, MaterialStock stock)
        {
            int i = Find((tile, slot));
            if (i < 0)
                return new MaterialBill();
            MaterialBill refund = queue[i].Bill.Times(queue[i].Share);
            queued.Remove(queue[i].Key);
            queue.RemoveAt(i);
            using (stock.Because(Resources.MassReason.SiteRefunded)) AddTo(stock, refund);
            return refund;
        }

        /// <summary>A finished building with this bill was taken down: salvage part of it. Returns what came back.</summary>
        public MaterialBill Salvage(MaterialBill bill, MaterialStock stock)
        {
            MaterialBill back = (bill ?? new MaterialBill()).Times(BuildCosts.SalvageShare);
            using (stock.Because(Resources.MassReason.Salvage)) AddTo(stock, back);
            return back;
        }

        /// <summary>
        /// Let sites take materials from <paramref name="stock"/> in queue order, skipping those <paramref name="canTake"/>
        /// refuses (null: every site; in the game, only sites a robot is working on). Returns the sites finished, in order.
        /// </summary>
        public List<(int Tile, int Slot)> Pay(MaterialStock stock, Func<(int Tile, int Slot), bool> canTake) =>
            Pay(_ => stock, canTake);

        /// <summary>Less than this of a material still owed is dust, kg (one gram, [rule]): no haul or pile can deliver it.</summary>
        public const double DustKg = 1e-3;

        /// <summary>Less than this share of a bill still owed is dust ([rule]: a ten-thousandth, 0.1 kg of a solar panel's 1035 kg of rock): no haul delivers it, since a load
        /// under the 5 kg haul minimum is never sent. Sites paid to 0.99995 owed a few grams of rock and iron that their tiles never had; none was open work, and on Mars
        /// the bot built nothing for the last two of five years with the first eight sites of the queue stuck that way (2026-12-03).</summary>
        public const double DustShare = 1e-4;

        /// <summary>
        /// How short of a material a site may be and still count it as all there, kg: a gram, or a ten-thousandth of the bill's <paramref name="billKg"/> of it, whichever is more
        /// (the same tolerance as <see cref="DustShare"/>, per material). Depot iron that rusts a few grams while a site waits for its rock is not hauled again for those grams (Viridia
        /// new game, 2026-12-08: a 5 g top-up every six hours to one tile, about 28,000 robot-hours in a year); the site pays in full with what is there.
        /// </summary>
        public static double DustTolerance(double billKg) => Math.Max(DustKg, DustShare * billKg);

        /// <summary>Whether what a site still owes is only dust: every material under <see cref="DustKg"/>, or the share within <see cref="DustShare"/> of 1.</summary>
        public static bool OnlyDustLeft(MaterialBill bill, double share)
        {
            if (share >= 1.0 - DustShare) return true;
            if (bill == null) return true;
            double left = 1.0 - share;
            foreach (var (m, kg) in bill.Items())
                if (kg * left >= DustKg) return false;
            return true;
        }

        /// <summary>The same, each site drawing from its own stock (its tile's depot when the colony keeps stock per place).</summary>
        public List<(int Tile, int Slot)> Pay(Func<(int Tile, int Slot), MaterialStock> stockFor, Func<(int Tile, int Slot), bool> canTake)
        {
            var finished = new List<(int Tile, int Slot)>();
            if (stockFor == null)
                return finished;
            for (int i = 0; i < queue.Count;)
            {
                Site s = queue[i];
                // Only dust left (under a gram of each material): paid in full, worked or not. Before, a battery paid to 1 - 1e-7 owed a
                // fraction of a gram that was never at the site, so it was never open work and held a queue place for years (bot, 2026-12-02).
                if (s.Share < 1.0 && OnlyDustLeft(s.Bill, s.Share)) s.Share = 1.0;
                MaterialStock stock = stockFor(s.Key);
                if (stock == null || (canTake != null && !canTake(s.Key)))
                {
                    i++;
                    continue;
                }
                // The same share of everything still needed, as much as the scarcest material allows.
                double left = 1.0 - s.Share;
                // A material short by no more than its dust tolerance counts as all there (it is taken as far as it goes).
                double f = 1.0;
                foreach (var (m, kg) in s.Bill.Items())
                {
                    double need = kg * left;
                    if (need > 1e-12 && stock[m] < need - DustTolerance(kg))
                        f = Math.Min(f, stock[m] / need);
                }
                if (f > 1e-12)
                {
                    f = Math.Min(1.0, f);
                    foreach (var (m, kg) in s.Bill.Items())
                        using (stock.Because(Resources.MassReason.SitePaid)) stock.Take(m, Math.Min(stock[m], kg * left * f));
                    s.Share = f >= 1.0 - 1e-12 ? 1.0 : s.Share + left * f;
                    // A share within a billionth of 1 is paid in full: the same tolerance the finish check below uses. Before, a site paid to
                    // 1 - 1e-11 (the scarcest pile a hair short, as when a little lithium had reacted) counted as paid here but not for the
                    // work check, which then waited for stock of every material forever and kept the site in the queue (2026-11-29).
                    if (s.Share > 1.0 - 1e-9) s.Share = 1.0;
                }
                if (s.Share < 1.0 - 1e-9 || s.WorkDone < s.WorkHours - 1e-9)
                {
                    i++;
                    continue;
                }
                queued.Remove(s.Key);
                queue.RemoveAt(i);
                finished.Add(s.Key);
            }
            return finished;
        }

        /// <summary>The sites in queue order, with each bill, the share paid and the work done, hours (for saving).</summary>
        public IEnumerable<(int Tile, int Slot, MaterialBill Bill, double Share, double WorkDone)> Sites()
        {
            foreach (Site s in queue)
                yield return (s.Key.Tile, s.Key.Slot, s.Bill, s.Share, s.WorkDone);
        }

        /// <summary>Drop every site without refunds (when a game is loaded).</summary>
        public void Reset() { queue.Clear(); queued.Clear(); }

        static void AddTo(MaterialStock stock, MaterialBill bill)
        {
            if (stock == null) return;
            foreach (var (m, kg) in bill.Items())
                stock.Add(m, kg);
        }

        int Find((int, int) key)
        {
            for (int i = 0; i < queue.Count; i++)
                if (queue[i].Key == key)
                    return i;
            return -1;
        }
    }
}
