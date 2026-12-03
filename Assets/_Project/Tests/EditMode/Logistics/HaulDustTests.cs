using System.Linq;
using KardashevAscent.Simulation.Logistics;
using KardashevAscent.Simulation.Resources;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Logistics
{
    /// <summary>No haul order of a few grams ties up a hauler: only the last remainder of a need may be under the smallest load.</summary>
    public class HaulDustTests
    {
        static readonly int[] Sources = { 1, 2 };
        static double Hours(int from, int to) => from == 1 ? 1.0 : 5.0;   // source 1 is the nearer

        [Test]
        public void ASourceWithAFewGrams_IsPassedOver_ForOneThatCanCarryALoad()
        {
            var plan = HaulPlanner.Plan(new[] { new HaulDemand(9, Material.Lithium, 100.0) }, Sources, (t, m) => t == 1 ? 0.02 : 1000.0, Hours, 500.0);
            Assert.AreEqual(1, plan.Count);
            Assert.AreEqual(2, plan[0].From);
            Assert.AreEqual(100.0, plan[0].Kg, 1e-9);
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
