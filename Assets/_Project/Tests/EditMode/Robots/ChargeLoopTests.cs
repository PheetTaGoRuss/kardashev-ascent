using System;
using System.Collections.Generic;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Robots;
using KardashevAscent.Simulation.Solar;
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
    

        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        [Test]
        public void ARobotInsideTheFullBand_QualifiesForTheLongestTripPlan()
        {
            // A robot inside the full band counts as full: it no longer charges. So no trip plan may ask for more than the bottom of the band, or the robot charges to the band, stops,
            // and still cannot reach the work (the 0.5 % band cost Viridia M1/M2 days when plans went up to 100 %).
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { ConstructionTimeEnabled = false };
            sim.WeatherEnabled = false;
            TestColony.AddCharger(sim);
            Workforce w = sim.Workforce;
            Robot r = w.Robots[0];
            int far = -1;
            double farC = 0.0;
            for (int t = 0; t < sim.TileCount; t++)
            {
                if (t == sim.BaseTileId || sim.GetTile(t).IsWater) continue;
                double c = w.TripChargeFor(r, new WorkTask(TaskKind.Survey, t, 0));
                if (c <= Workforce.MaxTripPlan && c > farC) { farC = c; far = t; }
            }
            Assume.That(far >= 0 && farC > 0.5, "a far survey on land");
            // wear the batteries until that survey needs 98.5 % (no tile happens to sit right at the cap): a plan with the 2 % margin would ask for 100 %, and the heater on the way moves it a little with the hour
            var task = new WorkTask(TaskKind.Survey, far, 0);
            double lo = 0.0, hi = 1.0;
            for (int i = 0; i < 60; i++)
            {
                double mid = 0.5 * (lo + hi);
                r.Battery.Restore(0.0, 0.0, mid, -1.0, -1.0, 0);
                if (w.TripChargeFor(r, task) < 0.985) lo = mid; else hi = mid;
            }
            void Charge(double soc) { foreach (Robot q in w.Robots) { q.Battery.Restore(0.0, 0.0, lo, -1.0, -1.0, 0); q.Battery.Restore(0.0, soc * q.Battery.CapacityWh, lo, -1.0, -1.0, 0); } }
            Charge(0.5);
            farC = w.TripChargeFor(r, task);
            Assert.AreEqual(0.985, farC, 1e-3, "the survey needs 98.5 %: its plan with the margin would be over 100 %");
            Assert.IsTrue(sim.OrderSurvey(far));
            Robot planner = w.Robots.FirstOrDefault(q => q.TripCharge > 0.0);
            Assert.IsNotNull(planner, "the far survey makes a robot plan a full charge");
            double plan = planner.TripCharge;
            Assert.LessOrEqual(plan, Workforce.MaxTripPlan + 1e-12, $"a plan of {plan:P2}: beyond the bottom of the full band the robot stops charging short of it");
            Assert.GreaterOrEqual(plan, farC, "the plan still covers the trip");
            // at the bottom of the band the robot is full: the charger lets it go, it does not need charge, and it has the charge the plan asked for
            planner.Battery.Restore(0.0, Workforce.MaxTripPlan * planner.Battery.CapacityWh, lo, -1.0, -1.0, 0);
            Assert.IsTrue(planner.ChargedFor(plan), "inside the band it qualifies for the longest plan");
            Assert.IsTrue(planner.ChargedEnoughToLeave);
            Assert.IsFalse(planner.NeedsCharge);
        }
    }
}
