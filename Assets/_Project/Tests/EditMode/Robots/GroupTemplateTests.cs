using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Robots;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;
using System;

namespace KardashevAscent.Simulation.Tests.Robots
{
    /// <summary>Group templates kept with the save, and the read-only robot resistance (workforce v2 stage G data).</summary>
    public class GroupTemplateTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(12);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        static GroupTemplateRecord Make(string name) => new GroupTemplateRecord { Name = name, Priorities = new[] { 1, 2, 3 }, Program = 2, MaintenanceBelow = 0.4, Ranking = new[] { 3, 1 } };

        [Test]
        public void Templates_AreSavedReplacedAndDeleted()
        {
            var w = new Workforce();
            Assert.IsFalse(w.SaveTemplate(Make("  ")));
            Assert.IsTrue(w.SaveTemplate(Make("Miners")));
            Assert.IsTrue(w.SaveTemplate(Make("miners")), "same name, case-insensitive: replaced");
            Assert.AreEqual(1, w.GroupTemplates.Count);
            Assert.IsTrue(w.SaveTemplate(Make("Builders")));
            Assert.IsTrue(w.DeleteTemplate("Builders"));
            Assert.IsFalse(w.DeleteTemplate("Builders"));
            Assert.AreEqual(1, w.GroupTemplates.Count);
        }

        [Test]
        public void Templates_SurviveASaveAndLoad_AndAnOldSaveHasNone()
        {
            var a = new PlanetSimulation(Sphere, Surface, Earthlike) { ConstructionTimeEnabled = false };
            Assert.IsTrue(a.Workforce.SaveTemplate(Make("Miners")));
            SimulationState state = a.CaptureState();
            Assert.AreEqual(SimulationState.CurrentVersion, state.Version);
            var b = new PlanetSimulation(Sphere, Surface, Earthlike) { ConstructionTimeEnabled = false };
            Assert.IsTrue(b.RestoreState(state));
            Assert.AreEqual(1, b.Workforce.GroupTemplates.Count);
            Assert.AreEqual("Miners", b.Workforce.GroupTemplates[0].Name);
            CollectionAssert.AreEqual(new[] { 3, 1 }, b.Workforce.GroupTemplates[0].Ranking);
            state.Workforce.Templates = null;   // a save from before version 72
            Assert.IsTrue(b.RestoreState(state));
            Assert.AreEqual(0, b.Workforce.GroupTemplates.Count);
        }

        [Test]
        public void Resistance_FollowsShieldingAndInsulation()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike) { ConstructionTimeEnabled = false };
            Robot r = sim.Workforce.Robots[0];
            Assert.AreEqual(RobotSpecs.FlareWearPerHour, r.Resistance.FlareWearPerHour, 1e-12);
            Assert.IsNull(r.Resistance.InsulatedFloorC);
            r.Modules = RobotModule.Shielding | RobotModule.ThermalInsulation;
            Assert.AreEqual(RobotSpecs.FlareWearPerHour * RobotTech.ShieldingFactor, r.Resistance.FlareWearPerHour, 1e-12);
            Assert.AreEqual(RobotTech.InsulatedBatteryC, r.Resistance.InsulatedFloorC.Value, 1e-12);
            Assert.AreEqual(RobotThermal.OperatingMinC, r.Resistance.ColdLimitC, 1e-12);
            Assert.AreEqual(RobotThermal.OperatingMaxC, r.Resistance.HeatLimitC, 1e-12);
        }
    }
}
