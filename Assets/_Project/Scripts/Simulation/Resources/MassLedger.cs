using System;

namespace KardashevAscent.Simulation.Resources
{
    /// <summary>Why mass entered or left the colony's stocks. <see cref="Unattributed"/> is a hole: a change nobody gave a reason for.</summary>
    public enum MassReason
    {
        Unattributed, Transfer, Starting, Mined, Excavated, Refined, PlantIn, PlantOut, SitePaid, SiteRefunded, Salvage, RobotParts, JobRefund, Upkeep, Fittings, Chemistry, Wreck, Debug,
    }

    /// <summary>
    /// The colony's mass book (phase 2 exit, 2026-12-03): every change to a tracked <see cref="MaterialStock"/> is a credit or a debit under the reason in force when it was made, so that for every material
    /// what the ledger started with plus the credits less the debits is what the stocks hold. Bookkeeping only: it never changes a quantity. Not saved: it starts again from what is held when a game is loaded.
    /// </summary>
    public sealed class MassLedger
    {
        static readonly int Reasons = Enum.GetValues(typeof(MassReason)).Length;
        readonly double[] credit = new double[Materials.All.Length * Enum.GetValues(typeof(MassReason)).Length];
        readonly double[] debit = new double[Materials.All.Length * Enum.GetValues(typeof(MassReason)).Length];

        /// <summary>The reason changes are booked under now.</summary>
        public MassReason Reason { get; private set; } = MassReason.Unattributed;

        /// <summary>A reason in force until disposed (the one before it comes back).</summary>
        public struct Scope : IDisposable
        {
            readonly MassLedger ledger; readonly MassReason before;
            internal Scope(MassLedger ledger, MassReason reason)
            {
                this.ledger = ledger; before = ledger != null ? ledger.Reason : MassReason.Unattributed;
                if (ledger != null) ledger.Reason = reason;
            }
            public void Dispose() { if (ledger != null) ledger.Reason = before; }
        }

        public Scope Because(MassReason reason) => new Scope(this, reason);

        internal void Record(Material m, double deltaKg)
        {
            if (deltaKg > 0.0) credit[(int)m * Reasons + (int)Reason] += deltaKg;
            else if (deltaKg < 0.0) debit[(int)m * Reasons + (int)Reason] -= deltaKg;
        }

        public double CreditKg(Material m, MassReason reason) => credit[(int)m * Reasons + (int)reason];
        public double DebitKg(Material m, MassReason reason) => debit[(int)m * Reasons + (int)reason];

        /// <summary>All credits of a material less all its debits, kg.</summary>
        public double NetKg(Material m)
        {
            double t = 0.0;
            for (int r = 0; r < Reasons; r++) t += credit[(int)m * Reasons + r] - debit[(int)m * Reasons + r];
            return t;
        }

        /// <summary>All credits of a material, kg (the scale a reconciliation is judged against).</summary>
        public double ThroughputKg(Material m)
        {
            double t = 0.0;
            for (int r = 0; r < Reasons; r++) t += credit[(int)m * Reasons + r] + debit[(int)m * Reasons + r];
            return t;
        }

        /// <summary>Forget everything booked (a game was loaded).</summary>
        public void Clear() { Array.Clear(credit, 0, credit.Length); Array.Clear(debit, 0, debit.Length); }
    }
}
