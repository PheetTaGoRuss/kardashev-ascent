using System;
using KardashevAscent.Simulation.Civilization;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Solar;

namespace KardashevAscent.Simulation.Stellar
{
    /// <summary>
    /// The stellar stage: factories on the source body make either more factories or collectors, and the collectors capture the star's light
    /// (docs/design/stellar-stage-dyson.md; physics in docs/physics/notes/kardashev_thermal.md Q2, Q4). Pure C#, stepped in years.
    /// </summary>
    public sealed class StellarStage
    {
        /// <summary>Collector areal density, kg/m² [rule] (physics notes Q4, Armstrong and Sandberg 2013).</summary>
        public const double ArealDensityKgPerM2 = SpaceIndustry.CollectorArealDensityKgPerM2;
        /// <summary>Collector electric efficiency at 300 K [rule]: thin-film PV class.</summary>
        public const double Efficiency = SpaceIndustry.CollectorEfficiency;
        /// <summary>Efficiency falls by this share of itself per kelvin above 300 K [rule]: PV temperature coefficient class.</summary>
        public const double EfficiencyLossPerK = 0.005, EfficiencyReferenceK = 300.0;
        /// <summary>Above this the swarm runs hot: a warning only [rule].</summary>
        public const double HotWarningK = 400.0;
        /// <summary>Fixed-point passes for the collector temperature (it depends on the efficiency, which depends on it).</summary>
        public const int TempIterations = 3;
        /// <summary>Absorptivity and emissivity of a collector [rule].</summary>
        public const double Absorptivity = 0.9, Emissivity = 0.9;
        /// <summary>Stefan-Boltzmann constant, W/m²K⁴ (CODATA 2018).</summary>
        public const double StefanBoltzmann = 5.670374419e-8;
        /// <summary>Each factory processes this much a year, kg [rule]; a factory weighs this much, kg [rule].</summary>
        public const double FactoryKgPerYear = 1e6, FactoryMassKg = 1e6;
        /// <summary>Mass driver efficiency [rule]; transfer to the swarm orbit adds this share to the launch energy [rule].</summary>
        public const double LaunchEfficiency = SpaceIndustry.LaunchEfficiency, TransferExtra = SpaceIndustry.TransferExtra;
        /// <summary>Seed panels on the source body: area, m², and efficiency [rule].</summary>
        public const double SeedAreaM2 = 1e5, SeedEfficiency = 0.20;
        /// <summary>The Dyson milestone: this share of the star's light (1e26 W of the Sun's 3.828e26 W is K 2.000).</summary>
        public const double DysonShare = 0.2612;
        /// <summary>Longest internal step, years.</summary>
        public const double StepYears = 0.05;
        public const double SecondsPerYear = 365.25 * 86400.0;

        public readonly StarSystem System;
        public double Factories = 1.0, CollectorMassKg, GrowthShare = 0.5, SourceMinedKg, Years;
        public double SwarmOrbitM;
        /// <summary>Energy spent and energy there was, J, since the start (for the conservation check).</summary>
        public double EnergyUsedJ, EnergyAvailableJ;

        public StellarStage(StarSystem system)
        {
            System = system ?? throw new ArgumentNullException(nameof(system));
            SwarmOrbitM = SolarConstants.AstronomicalUnit;
        }

        /// <summary>
        /// Start from what the planet's Mass Drivers launched (EN-66, director 2026-12-09) [rule: launched refined material is factory feedstock 1:1]: all of it,
        /// aluminium included, becomes factory mass (one factory per <see cref="FactoryMassKg"/>). The stage is bound by its factories, not its energy, so film
        /// seeded early only added power it couldn't use, and the Dyson year never moved; seeded factories bring it closer by ln(seed) / growth rate.
        /// Before EN-66 aluminium was collector film.
        /// </summary>
        public void SeedFromLaunch(double aluminiumKg, double otherKg) => Factories += FactoriesFromLaunch(aluminiumKg, otherKg);

        /// <summary>Factories the launched mass makes, 1 per <see cref="FactoryMassKg"/>.</summary>
        public static double FactoriesFromLaunch(double aluminiumKg, double otherKg) => (Math.Max(0.0, aluminiumKg) + Math.Max(0.0, otherKg)) / FactoryMassKg;

        /// <summary>How fast the factories multiply while they bind, a year: the share of output that becomes factories × a factory's output over its own mass.</summary>
        public static double FactoryGrowthPerYear(double growthShare) => growthShare * FactoryKgPerYear / FactoryMassKg;

        /// <summary>
        /// About how many years sooner the Dyson milestone comes with this many seeded factories on top of the first one: ln(1 + N) / the growth rate
        /// (exponential growth from 1 + N factories instead of 1; exact while the factories bind, which they do from the start).
        /// </summary>
        public static double YearsSoonerFromSeed(double seededFactories, double growthShare = 0.5) =>
            growthShare <= 0.0 ? 0.0 : Math.Log(1.0 + Math.Max(0.0, seededFactories)) / FactoryGrowthPerYear(growthShare);

        public static double FluxAt(double luminosityW, double orbitM) => SpaceIndustry.FluxAt(luminosityW, orbitM);

        /// <summary>Energy to make and place one kg of collector or factory, J: launch ½v²/η_launch with 20 % for the transfer, plus the game's aluminium chain.</summary>
        public double EnergyPerKgJ =>
            0.5 * System.SourceEscapeVelocityMs * System.SourceEscapeVelocityMs / LaunchEfficiency * (1.0 + TransferExtra)
            + (Refining.SmeltWhPerKg + Refining.AluminaPerAluminium * Refining.AluminaWhPerKg) * 3600.0;

        public double CollectorAreaM2 => CollectorMassKg / ArealDensityKgPerM2;

        /// <summary>The share of the star's light the swarm catches: collectors placed at random overlap, so f = 1 − exp(−A / 4πa²) [rule].</summary>
        public double CapturedShare => 1.0 - Math.Exp(-CollectorAreaM2 / (4.0 * Math.PI * SwarmOrbitM * SwarmOrbitM));

        public double CapturedW => CapturedShare * System.LuminosityW;

        /// <summary>Plate temperature, K, for a flux and an efficiency: a two-sided plate absorbing α of the flux, less what it turns into electricity, radiating from both faces.</summary>
        public static double TempAt(double fluxWm2, double efficiency) => Math.Pow(Absorptivity * (1.0 - efficiency) * fluxWm2 / (2.0 * Emissivity * StefanBoltzmann), 0.25);

        /// <summary>Efficiency at a temperature [rule]: 0.20 × max(0, 1 − 0.005 × (T − 300)) above 300 K.</summary>
        public static double EfficiencyAt(double tempK) => Efficiency * Math.Max(0.0, 1.0 - EfficiencyLossPerK * Math.Max(0.0, tempK - EfficiencyReferenceK));

        /// <summary>Temperature and efficiency together, by fixed-point passes from η = 0.20; LastChangeK is how far the last pass moved T.</summary>
        public static (double TempK, double Efficiency, double LastChangeK) Solve(double fluxWm2, int iterations = TempIterations)
        {
            double eta = Efficiency, t = TempAt(fluxWm2, eta), change = 0.0;
            for (int i = 0; i < iterations; i++)
            {
                eta = EfficiencyAt(t);
                double next = TempAt(fluxWm2, eta);
                change = Math.Abs(next - t); t = next;
            }
            return (t, EfficiencyAt(t), change);
        }

        public double CollectorTempK => Solve(FluxAt(System.LuminosityW, SwarmOrbitM)).TempK;
        public double CollectorEfficiency => Solve(FluxAt(System.LuminosityW, SwarmOrbitM)).Efficiency;

        public bool HotWarning => CollectorTempK > HotWarningK;

        public double ElectricW => CollectorEfficiency * CapturedW;

        /// <summary>The seed panels on the source body, W.</summary>
        public double SeedW => SeedEfficiency * SeedAreaM2 * FluxAt(System.LuminosityW, System.SourceOrbitM);

        public double AvailableW => ElectricW + SeedW;

        public double K => Kardashev.K(CapturedW);
        public double StartK => Kardashev.K(System.HomeTypeITargetW);

        /// <summary>Stage milestones passed: one every 0.1 of K above the K the stage starts at.</summary>
        public int StageMilestones => Math.Max(0, (int)Math.Floor((K - StartK) / Kardashev.MilestoneStep + 1e-9));

        public bool DysonReached => CapturedShare >= DysonShare;

        /// <summary>The home planet's sunlight as a share of what it had: a swarm inside its orbit (or on it) takes f of it.</summary>
        public double HomeInsolationFactor => SwarmOrbitM <= System.HomeOrbitM ? 1.0 - CapturedShare : 1.0;

        public double SourceLeftKg => Math.Max(0.0, System.SourceMassKg - SourceMinedKg);

        /// <summary>Run the stage on, in steps of at most <see cref="StepYears"/>.</summary>
        public void Step(double years)
        {
            while (years > 1e-12)
            {
                double dt = Math.Min(StepYears, years);
                years -= dt;
                double energyJ = AvailableW * dt * SecondsPerYear;
                double kg = Math.Min(Math.Min(Factories * FactoryKgPerYear * dt, energyJ / EnergyPerKgJ), SourceLeftKg);
                double share = Math.Min(1.0, Math.Max(0.0, GrowthShare));
                Factories += kg * share / FactoryMassKg;
                CollectorMassKg += kg * (1.0 - share);
                SourceMinedKg += kg;
                EnergyUsedJ += kg * EnergyPerKgJ;
                EnergyAvailableJ += energyJ;
                Years += dt;
            }
        }

        public StellarState Capture() => new StellarState
        {
            Factories = Factories, CollectorMassKg = CollectorMassKg, SwarmOrbitM = SwarmOrbitM, GrowthShare = GrowthShare,
            SourceMinedKg = SourceMinedKg, Years = Years, EnergyUsedJ = EnergyUsedJ, EnergyAvailableJ = EnergyAvailableJ,
            LuminosityW = System.LuminosityW, HomeOrbitM = System.HomeOrbitM, HomeTypeITargetW = System.HomeTypeITargetW,
            SourceMassKg = System.SourceMassKg, SourceEscapeVelocityMs = System.SourceEscapeVelocityMs, SourceOrbitM = System.SourceOrbitM,
        };

        /// <summary>A stage rebuilt from a save, around the star system it was saved with; null when the save is from a newer version.</summary>
        public static StellarStage FromState(StellarState s)
        {
            if (s == null || s.Version > StellarState.CurrentVersion) return null;
            var stage = new StellarStage(s.ToSystem());
            return stage.Restore(s) ? stage : null;
        }

        public bool Restore(StellarState s)
        {
            if (s == null || s.Version > StellarState.CurrentVersion) return false;
            // before version 3 film was 1 kg/m²: keep the area the swarm had (its captured share), not its mass
            double filmScale = s.Version < 3 ? SpaceIndustry.CollectorArealDensityKgPerM2 / SpaceIndustry.LegacyCollectorArealDensityKgPerM2 : 1.0;
            Factories = s.Factories; CollectorMassKg = s.CollectorMassKg * filmScale; SwarmOrbitM = s.SwarmOrbitM; GrowthShare = s.GrowthShare;
            SourceMinedKg = s.SourceMinedKg; Years = s.Years; EnergyUsedJ = s.EnergyUsedJ; EnergyAvailableJ = s.EnergyAvailableJ;
            return true;
        }
    }
}
