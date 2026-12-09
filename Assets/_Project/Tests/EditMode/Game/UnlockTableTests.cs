using System;
using System.Linq;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Planet;
using KardashevAscent.Simulation.Resources;
using KardashevAscent.Simulation.Robots;
using KardashevAscent.Simulation.Solar;
using NUnit.Framework;

namespace KardashevAscent.Simulation.Tests.Game
{
    /// <summary>The one unlock table (director 2026-12-09, item 4): every gate reads it, and it reads the same as the gates.</summary>
    public class UnlockTableTests
    {
        static readonly HexSphere Sphere = HexSphere.Create(10);
        static readonly PlanetSurface Surface = PlanetSurface.Generate(Sphere, new SurfaceSettings(7));
        static readonly PlanetSolarParams Earthlike = new PlanetSolarParams(
            SolarConstants.SolarLuminosity, SolarConstants.AstronomicalUnit, 0.0167, 23.44 * Math.PI / 180.0,
            282.94 * Math.PI / 180.0, 24.0, 365.256 * 24.0, 0.32, 0.3, 25.0);

        [Test]
        public void EveryKeyIsUnique_AndEveryRowNamesSomethingReal()
        {
            Assert.AreEqual(Unlocks.All.Length, Unlocks.All.Select(u => u.Key).Distinct().Count());
            foreach (var u in Unlocks.All)
            {
                string id = u.Key.Substring(u.Key.IndexOf(':') + 1);
                bool real = u.Group switch
                {
                    UnlockGroup.Building => Enum.TryParse<BuildingType>(id, out _),
                    UnlockGroup.Robot => Enum.TryParse<RobotKind>(id, out _),
                    UnlockGroup.Module => Enum.TryParse<RobotModule>(id, out _),
                    UnlockGroup.Material => Enum.TryParse<Material>(id, out _),
                    UnlockGroup.Experiment => Enum.TryParse<ExperimentKind>(id, out _),
                    UnlockGroup.PanelTier => int.TryParse(id, out int t) && t > 0 && t < PanelTiers.All.Length,
                    UnlockGroup.Capability => id.Split('.') is var p && p.Length == 2 && Enum.TryParse<RobotKind>(p[0], out _) && Enum.TryParse<TaskKind>(p[1], out _),
                    UnlockGroup.GroupSize => int.TryParse(id, out _),
                    _ => false
                };
                Assert.IsTrue(real, $"{u.Key} names nothing in the game");
                Assert.That(u.Milestone, Is.InRange(0, 10), u.Key);
                Assert.IsFalse(string.IsNullOrWhiteSpace(u.Name) || string.IsNullOrWhiteSpace(u.Summary), u.Key);
            }
        }

        [Test]
        public void TheOldConstants_ReadTheTable()
        {
            Assert.AreEqual(Unlocks.Of(BuildingType.AcLine), PlanetSimulation.AcMilestone);
            Assert.AreEqual(Unlocks.Of(BuildingType.District), PlanetSimulation.DistrictMilestone);
            Assert.AreEqual(Unlocks.Of(BuildingType.Metropolis), PlanetSimulation.MetropolisMilestone);
            Assert.AreEqual(Unlocks.Of(BuildingType.HighVoltageLine), PlanetSimulation.HighVoltageMilestone);
            Assert.AreEqual(Unlocks.Of(BuildingType.Recycler), PlanetSimulation.RecyclerMilestone);
            Assert.AreEqual(Unlocks.Of(BuildingType.TidalBarrage), Tides.BarrageMilestone);
            Assert.AreEqual(Unlocks.Of(ExperimentKind.ReactorLicence), PlanetSimulation.ReactorMilestone);
            Assert.AreEqual(Unlocks.Of(RobotModule.Processor), RobotTech.ProcessorMilestone);
            for (int t = 1; t < PanelTiers.All.Length; t++) Assert.AreEqual(Unlocks.OfPanelTier(t), PanelTiers.All[t].Milestone);
            foreach (var c in RobotCatalog.Capabilities.Where(c => c.Secondary)) Assert.AreEqual(Unlocks.Of(c.Robot, c.Task), c.UnlockMilestone, $"{c.Robot}.{c.Task}");
        }

        [Test]
        public void TheSameMilestones_AsBeforeTheTable()
        {
            // the table moved the numbers, it did not change them
            Assert.AreEqual(new[] { 0, 1, 1, 1, 2, 2 }, new[] { RobotKind.General, RobotKind.Construction, RobotKind.Mining, RobotKind.Research, RobotKind.Maintenance, RobotKind.Transport }.Select(RobotTech.UnlockMilestone).ToArray());
            Assert.AreEqual(new[] { 2, 3, 3, 2, 4, 6, 0 }, new[] { RobotModule.BigBattery, RobotModule.FastDrive, RobotModule.Shielding, RobotModule.ThermalInsulation, RobotModule.Processor, RobotModule.AdvancedProcessor, RobotModule.Boat }.Select(RobotTech.UnlockMilestone).ToArray());
            Assert.AreEqual(int.MaxValue, RobotTech.UnlockMilestone(RobotModule.None));
            Assert.AreEqual(0, RobotTech.UnlockMilestone(Material.Aluminium));
            Assert.AreEqual(int.MaxValue, RobotTech.UnlockMilestone(Material.Iron));
            Assert.AreEqual(new[] { 0, 3, 5, 7, 8 }, PanelTiers.All.Select(t => t.Milestone).ToArray());
            int baseCap = RobotTech.GroupCapacity(0);
            Assert.AreEqual(new[] { 0, 0, 2, 2, 4, 4, 6, 6 }, Enumerable.Range(0, 8).Select(m => RobotTech.GroupCapacity(m) - baseCap).ToArray());
        }

        [Test]
        public void EveryGatedBuilding_IsRefusedBelowItsRow_AndAllowedAtIt()
        {
            var sim = new PlanetSimulation(Sphere, Surface, Earthlike);
            // the barrage asks for its basin survey before its milestone, so it is checked in the tidal tests
            foreach (var u in Unlocks.All.Where(u => u.Group == UnlockGroup.Building && u.Milestone > 0 && u.Key != Unlocks.KeyOf(UnlockGroup.Building, nameof(BuildingType.TidalBarrage))))
            {
                var type = (BuildingType)Enum.Parse(typeof(BuildingType), u.Key.Substring(u.Key.IndexOf(':') + 1));
                sim.SetMilestonesForTests(u.Milestone - 1);
                string why = type == BuildingType.Recycler ? sim.RefineryBlocker(type, -1, -1) : sim.KnowledgeBlocker(type);
                StringAssert.Contains($"milestone {u.Milestone}", why ?? "", $"{type} below its milestone");
                sim.SetMilestonesForTests(u.Milestone);
                why = type == BuildingType.Recycler ? sim.RefineryBlocker(type, -1, -1) : sim.KnowledgeBlocker(type);
                Assert.IsFalse(why != null && why.Contains("milestone"), $"{type} at its milestone: {why}");
            }
        }

        [Test]
        public void ChainsNeverGoBackwards()
        {
            Assert.LessOrEqual(Unlocks.Of(BuildingType.District), Unlocks.Of(BuildingType.Metropolis));
            Assert.LessOrEqual(Unlocks.Of(RobotModule.Processor), Unlocks.Of(RobotModule.AdvancedProcessor));
            for (int t = 2; t < PanelTiers.All.Length; t++) Assert.Less(Unlocks.OfPanelTier(t - 1), Unlocks.OfPanelTier(t));
            Assert.LessOrEqual(Unlocks.Of(BuildingType.AcLine), Unlocks.Of(BuildingType.Transformer));
        }

        [Test]
        public void AtLists_WhatAMilestoneOpens()
        {
            Assert.IsTrue(Unlocks.At(3).Any(u => u.Key == Unlocks.KeyOf(UnlockGroup.Building, nameof(BuildingType.District))));
            Assert.IsTrue(Unlocks.At(7).Any(u => u.Group == UnlockGroup.PanelTier));
            Assert.IsFalse(Unlocks.At(11).Any());
        }
    }
}
