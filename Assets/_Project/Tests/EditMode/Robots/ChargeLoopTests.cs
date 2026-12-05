using System.Collections.Generic;
using KardashevAscent.Simulation.Robots;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Robots
{
    /// <summary>
    /// One measure for "needs charge" and "charged enough to leave", and a full battery never needs charge (2026-12-05). The Viridia five-year bot stalled in year 4: a trip plan of
    /// exactly 100 % sent a third of the crew to charge, they left at 100 %, an hour's drain put them at 99.7 % and they needed charge again, never taking work.
    /// </summary>
    public class ChargeLoopTests
    {
        static List<RobotFacility> Station => new List<RobotFacility> { new RobotFacility(0, 7, ChargingCapability.Station) };

        [Test]
        public void ATripPlanOfAFullBattery_ANearlyFullRobotTakesWork_InsteadOfCycling()
        {
            var w = new Workforce();
            Robot r = w.AddRobot(RobotKind.General, 0);
            double cap = r.Battery.CapacityWh;
            r.TripCharge = 1.0;
            r.Battery.Restore(0.0, 0.997 * cap);   // what an hour's drain left after charging to 100 %
            Assert.IsFalse(r.NeedsCharge, "within 0.5 % of full it cannot take a charge worth the trip");
            new RobotUpkeep().Plan(w, Station, 0.25);
            Assert.AreEqual(RobotActivity.None, r.Activity, "it does not go back to the charger");
            Assert.IsTrue(r.Available);
            w.Assign(new[] { new WorkTask(TaskKind.Survey, 0, 0) });
            Assert.IsTrue(r.Task.HasValue, "it takes the work");

            Robot low = w.AddRobot(RobotKind.General, 0);
            low.TripCharge = 1.0;
            low.Battery.Restore(0.0, 0.95 * cap);
            Assert.IsTrue(low.NeedsCharge, "with room in the battery a trip plan still sends it to charge");
        }

        [Test]
        public void AColdRobotAtFullCharge_WhoseColdAdjustedChargeIsBelowThePlan_TakesWork()
        {
            var w = new Workforce();
            Robot r = w.AddRobot(RobotKind.General, 0);
            double cap = r.Battery.CapacityWh;
            r.Battery.Restore(0.0, cap);              // 100 % plain state of charge
            r.ColdLockWh = 0.3 * cap;                 // the cold still to come locks 30 %: the cold-adjusted charge is 70 %
            r.TripCharge = 0.9;                       // the old rules: charged to 90 % (plain) it left, then needed charge (70 % < 90 %) and went back, forever
            Assert.IsTrue(r.ChargedEnoughToLeave, "full: the charger lets it go");
            Assert.IsFalse(r.NeedsCharge, "and it does not need charge: it cannot take more");
            new RobotUpkeep().Plan(w, Station, 0.25);
            Assert.AreEqual(RobotActivity.None, r.Activity);
            w.Assign(new[] { new WorkTask(TaskKind.Survey, 0, 0) });
            Assert.IsTrue(r.Task.HasValue, "it takes work instead of cycling");
        }

        [Test]
        public void WhateverLetsARobotLeaveTheCharger_MeansItDoesNotNeedCharge()
        {
            var w = new Workforce();
            Robot r = w.AddRobot(RobotKind.General, 0);
            double cap = r.Battery.CapacityWh;
            int leaves = 0;
            foreach (double soc in new[] { 0.5, 0.79, 0.8, 0.85, 0.9, 0.95, 0.99, 0.996, 1.0 })
                foreach (double lockShare in new[] { 0.0, 0.1, 0.3, 0.7 })
                    foreach (double trip in new[] { 0.0, 0.85, 0.95, 0.99, 1.0 })
                        foreach (double reloc in new[] { 0.0, 0.9, 0.99 })
                            foreach (double reserve in new[] { 0.0, 0.1 })
                            {
                                r.Battery.Restore(0.0, soc * cap);
                                r.ColdLockWh = lockShare * cap; r.TripCharge = trip; r.RelocateCharge = reloc; r.ReserveFraction = reserve; r.LegChargeShare = 0.0;
                                if (!r.ChargedEnoughToLeave) continue;
                                leaves++;
                                Assert.IsFalse(r.NeedsCharge, $"left at {soc:P1} (cold lock {lockShare:P0}, trip {trip:P0}, relocation {reloc:P0}, reserve {reserve:P0}) and needs charge at once: a loop");
                            }
            Assert.Greater(leaves, 100);
        }
    }
}
