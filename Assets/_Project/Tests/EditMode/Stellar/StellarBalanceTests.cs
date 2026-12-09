using System;
using System.Collections.Generic;
using System.Linq;
using KardashevAscent.Simulation.Solar;
using KardashevAscent.Simulation.Stellar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Stellar
{
    /// <summary>The stellar balance table: each growth policy at three swarm orbits, run 300 years. Prints the table; asserts only that the choice matters.</summary>
    public class StellarBalanceTests
    {
        const double AU = SolarConstants.AstronomicalUnit;
        const double RunYears = 300.0;

        sealed class Row
        {
            public string Policy; public double OrbitAu, DysonYear = double.PositiveInfinity, KAt100, MinedOutYear = double.PositiveInfinity, FactoryShare;
        }

        static Row Run(string name, Func<StellarStage, double> policy, double orbitAu)
        {
            var s = new StellarStage(StarSystem.Sun()) { SwarmOrbitM = orbitAu * AU };
            var r = new Row { Policy = name, OrbitAu = orbitAu, KAt100 = double.NaN };
            while (s.Years < RunYears - 1e-9)
            {
                s.GrowthShare = policy(s);
                s.Step(StellarStage.StepYears);
                if (s.DysonReached && double.IsPositiveInfinity(r.DysonYear)) r.DysonYear = s.Years;
                if (s.SourceLeftKg <= 0.0 && double.IsPositiveInfinity(r.MinedOutYear)) r.MinedOutYear = s.Years;
                if (double.IsNaN(r.KAt100) && s.Years >= 100.0 - 1e-9) r.KAt100 = s.K;
            }
            double factoryKg = (s.Factories - 1.0) * StellarStage.FactoryMassKg;
            r.FactoryShare = s.SourceMinedKg > 0.0 ? factoryKg / s.SourceMinedKg : 0.0;
            return r;
        }

        static readonly (string Name, Func<StellarStage, double> Policy)[] Policies =
        {
            ("all collectors", _ => 0.0),
            ("fixed 10 %", _ => 0.1),
            ("fixed 30 %", _ => 0.3),
            ("fixed 50 %", _ => 0.5),
            ("fixed 70 %", _ => 0.7),
            ("fixed 90 %", _ => 0.9),
            ("90 % then 10 % at yr 30", s => s.Years < 30.0 ? 0.9 : 0.1),
            ("grow until energy-bound", s => s.Factories * StellarStage.FactoryKgPerYear < Math.Min(8.5e22 * StellarStage.ArealDensityKgPerM2 / 40.0, s.AvailableW * StellarStage.SecondsPerYear / s.EnergyPerKgJ) ? 1.0 : 0.0),
        };

        static readonly double[] Orbits = { 0.7, 1.0, 1.3 };

        static string Yr(double y) => double.IsPositiveInfinity(y) ? "never" : y.ToString("0.0");

        [Test]
        public void BalanceTable_TheGrowthChoiceAndTheOrbitMatter()
        {
            var rows = new List<Row>();
            foreach (var (name, policy) in Policies)
                foreach (double au in Orbits) rows.Add(Run(name, policy, au));

            TestContext.Out.WriteLine("policy                    | AU  | Dyson yr | K@100  | Mercury out | factory share");
            foreach (Row r in rows)
                TestContext.Out.WriteLine($"{r.Policy,-25} | {r.OrbitAu:0.0} | {Yr(r.DysonYear),8} | {r.KAt100,6:0.000} | {Yr(r.MinedOutYear),11} | {r.FactoryShare * 100.0,6:0.0} %");

            double best = rows.Min(r => r.DysonYear);
            Assert.That(best, Is.InRange(35.0, 150.0), "the best policy reaches Dyson in 35-150 years (35: collectors 0.16 kg/m², director 2026-12-09)");
            Assert.That(rows.Where(r => r.Policy == "all collectors").All(r => double.IsPositiveInfinity(r.DysonYear)), "all collectors never gets there");

            var finiteAt1 = rows.Where(r => r.OrbitAu == 1.0 && !double.IsPositiveInfinity(r.DysonYear)).Select(r => r.DysonYear).ToList();
            Assert.That(finiteAt1.Count, Is.GreaterThanOrEqualTo(2));
            Assert.That(finiteAt1.Max() - finiteAt1.Min(), Is.GreaterThanOrEqualTo(20.0), "the growth choice changes the Dyson year by 20+ years");

            Row bestAt1 = rows.Where(r => r.OrbitAu == 1.0).OrderBy(r => r.DysonYear).First();
            Row near = rows.Single(r => r.Policy == bestAt1.Policy && r.OrbitAu == 0.7);
            Row far = rows.Single(r => r.Policy == bestAt1.Policy && r.OrbitAu == 1.3);
            Assert.AreNotEqual(bestAt1.DysonYear, near.DysonYear, "0.7 AU differs from 1 AU");
            Assert.AreNotEqual(bestAt1.DysonYear, far.DysonYear, "1.3 AU differs from 1 AU");
        }
    }
}
