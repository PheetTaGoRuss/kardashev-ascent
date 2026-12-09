namespace KardashevAscent.Simulation.Energy
{
    /// <summary>
    /// A second energy store behind the battery (W1 hydrogen, 2026-12-09). The grid dispatches stores by round-trip efficiency, highest first: the battery
    /// charges first and discharges first, and this store takes what is left over and covers what the battery cannot.
    /// </summary>
    public interface IGridStore
    {
        /// <summary>Take up to <paramref name="surplusW"/> for <paramref name="hours"/>; returns the power taken, W.</summary>
        double Charge(double surplusW, double hours);
        /// <summary>Give up to <paramref name="needW"/> for <paramref name="hours"/>; returns the power given, W.</summary>
        double Discharge(double needW, double hours);
    }
}
