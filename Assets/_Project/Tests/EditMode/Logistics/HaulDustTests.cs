using System.Linq;
using KardashevAscent.Simulation.Logistics;
using KardashevAscent.Simulation.Resources;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Logistics
{
    /// <summary>No haul order of under a gram ties up a hauler; a few kilograms is a real load (a General robot needs 2 kg of lithium).</summary>
    public class HaulDustTests
    {
        static readonly int[] Sources = { 1, 2 };
        static double Hours(int from, int to) => from == 1 ? 1.0 : 5.0;   // source 1 is the nearer

        [Test]
        public void ASourceWithUnderAGram_IsPassedOver_ButAFewKilosAreHauled()
        {
            var grams = HaulPlanner.Plan(new[] { new HaulDemand(9, Material.Lithium, 100.0) }, Sources, (t, m) => t == 1 ? 0.0005 : 1000.0, Hours, 500.0);
            Assert.AreEqual(1, grams.Count);
            Assert.AreEqual(2, grams[0].From);
            var kilos = HaulPlanner.Plan(new[] { new HaulDemand(9, Material.Lithium, 100.0) }, Sources, (t, m) => t == 1 ? 2.0 : 1000.0, Hours, 500.0);
            Assert.AreEqual(2, kilos.Count);
            Assert.AreEqual(2.0, kilos[0].Kg, 1e-9, "two kilos of lithium are a load");
        }

        [Test]
        public void TheLastRemainderMayBeSmall_ButNeverNothing()
        {
            var small = HaulPlanner.Plan(new[] { new HaulDemand(9, Material.Lithium, 2.0) }, Sources, (t, m) => 1000.0, Hours, 500.0);
            Assert.AreEqual(2.0, small.Single().Kg, 1e-9, "all that is left to bring");
            var dust = HaulPlanner.Plan(new[] { new HaulDemand(9, Material.Lithium, 1e-5) }, Sources, (t, m) => 1000.0, Hours, 500.0);
            Assert.AreEqual(0, dust.Count);
        }
    }
}
