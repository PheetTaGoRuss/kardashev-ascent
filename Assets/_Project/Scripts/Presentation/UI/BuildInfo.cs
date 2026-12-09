using KardashevAscent.Presentation.Planet;
using KardashevAscent.Simulation.Game;
using KardashevAscent.Simulation.Robots;

namespace KardashevAscent.Presentation.UI
{
    /// <summary>
    /// The build bar's categories and the (i) descriptions: what each building does, what it costs, how many slots it
    /// covers and what it draws. Numbers come from the simulation, so they follow the placeholder values.
    /// </summary>
    public static class BuildInfo
    {
        public enum Category { Solar, Sea, Storage, Stations, Industry, Grid }

        public static Category CategoryOf(BuildMode m) =>
            m == BuildMode.SolarPanel || m == BuildMode.FloatingSolar || m == BuildMode.WindTurbine || m == BuildMode.FissionReactor || m == BuildMode.Rectenna ? Category.Solar
            : m == BuildMode.TidalTurbine || m == BuildMode.WaveConverter || m == BuildMode.TidalBarrage ? Category.Sea
            : m == BuildMode.Battery || m == BuildMode.HydrogenStore ? Category.Storage
            : m == BuildMode.PowerLine || m == BuildMode.HighVoltageLine || PanelPlacer.IsConverterMode(m) ? Category.Grid
            : PanelPlacer.IsStorageMode(m) ? Category.Storage
            : m == BuildMode.Workshop || m == BuildMode.AluminaPlant || m == BuildMode.Electrolyser || m == BuildMode.Recycler || m == BuildMode.District || m == BuildMode.MassDriver ? Category.Industry
            : Category.Stations;

        /// <summary>The symbol and name on a category chip.</summary>
        public static string Label(Category c)
        {
            switch (c)
            {
                case Category.Solar: return "☀ Power";
                case Category.Sea: return "≋ Sea";
                case Category.Storage: return "▣ Storage";
                case Category.Stations: return "⌖ Stations";
                case Category.Industry: return "⚙ Industry";
                default: return "ϟ Grid";
            }
        }

        public static string Title(BuildMode m)
        {
            switch (m)
            {
                case BuildMode.SolarPanel: return "Solar panel";
                case BuildMode.FloatingSolar: return "Floating solar";
                case BuildMode.Battery: return "Battery yard";
                case BuildMode.Workshop: return "Robot Workshop";
                case BuildMode.ChargingStation: return "Charging station";
                case BuildMode.ResearchStation: return "Research Station";
                case BuildMode.AluminaPlant: return "Alumina plant";
                case BuildMode.Electrolyser: return "Electrolysis cell";
                case BuildMode.Recycler: return "Recycler";
                case BuildMode.TidalTurbine: return "Tidal turbine";
                case BuildMode.WaveConverter: return "Wave converter";
                case BuildMode.WindTurbine: return "Wind turbine";
                case BuildMode.FissionReactor: return "Fission reactor";
                case BuildMode.District: return "District";
                case BuildMode.MassDriver: return "Mass Driver";
                case BuildMode.Rectenna: return "Rectenna";
                case BuildMode.HydrogenStore: return "Hydrogen store";
                case BuildMode.TidalBarrage: return "Tidal barrage";
                case BuildMode.PowerLine: return "Power line";
                case BuildMode.HighVoltageLine: return "High-voltage line";
                case BuildMode.StorageYard: return "Storage yard";
                case BuildMode.Transformer: return "Transformer";
                case BuildMode.Inverter: return "Inverter";
                case BuildMode.Rectifier: return "Rectifier";
                case BuildMode.SealedStore: return "Sealed store";
                case BuildMode.GasTank: return "Gas tank";
                default: return "Network relay";
            }
        }

        /// <summary>
        /// One or two short lines (director 2026-11-15: fewer words; the cost is shown as material icons under it).
        /// </summary>
        public static string Describe(BuildMode m, PanelPlacer placer)
        {
            string what;
            switch (m)
            {
                case BuildMode.SolarPanel:
                    what = "Power from starlight. Tilt and facing matter; bigger tiers at milestones.";
                    break;
                case BuildMode.FloatingSolar:
                    what = "A panel on shallow sea, kept cooler by the water. Built by a boat robot.";
                    break;
                case BuildMode.TidalTurbine:
                    what = Short(BuildingType.TidalTurbine);
                    break;
                case BuildMode.WaveConverter:
                    what = Short(BuildingType.WaveConverter);
                    break;
                case BuildMode.WindTurbine:
                    what = Short(BuildingType.WindTurbine);
                    break;
                case BuildMode.FissionReactor:
                    what = Short(BuildingType.FissionReactor);
                    break;
                case BuildMode.District:
                    what = Short(BuildingType.District);
                    break;
                case BuildMode.MassDriver:
                    what = Short(BuildingType.MassDriver);
                    break;
                case BuildMode.Rectenna:
                    what = Short(BuildingType.Rectenna);
                    break;
                case BuildMode.HydrogenStore:
                    what = Short(BuildingType.HydrogenStore);
                    break;
                case BuildMode.TidalBarrage:
                    what = Short(BuildingType.TidalBarrage);
                    break;
                case BuildMode.PowerLine:
                    what = Short(BuildingType.PowerLine);
                    break;
                case BuildMode.HighVoltageLine:
                    what = Short(BuildingType.HighVoltageLine);
                    break;
                case BuildMode.Transformer:
                    what = Short(BuildingType.Transformer);
                    break;
                case BuildMode.Inverter:
                    what = Short(BuildingType.Inverter);
                    break;
                case BuildMode.Rectifier:
                    what = Short(BuildingType.Rectifier);
                    break;
                case BuildMode.StorageYard:
                    what = Short(BuildingType.StorageYard);
                    break;
                case BuildMode.SealedStore:
                    what = Short(BuildingType.SealedStore);
                    break;
                case BuildMode.GasTank:
                    what = Short(BuildingType.GasTank);
                    break;
                case BuildMode.Battery:
                    what = $"Stores {Format.Energy(placer.BatteryUnitWh)} for the night. Robots can charge here.";
                    break;
                case BuildMode.Workshop:
                    what = "Builds robots and upgrades. Refinery modules attach to it. Manufacturing (U).";
                    break;
                case BuildMode.AluminaPlant:
                case BuildMode.Electrolyser:
                case BuildMode.Recycler:
                    what = Short(m == BuildMode.AluminaPlant ? BuildingType.AluminaPlant : m == BuildMode.Recycler ? BuildingType.Recycler : BuildingType.Electrolyser);
                    break;
                case BuildMode.ChargingStation:
                    ChargingCapability c = ChargingCapability.Station;
                    what = $"Charges {c.Slots} robots at {Format.Power(c.PowerW)}. Build it near their work.";
                    break;
                case BuildMode.ResearchStation:
                    what = "Measurements and experiments. Unlocks buildings, removes safety margins. Research (T).";
                    break;
                default:
                    what = $"Network +{ColonyNetwork.RangeTiles} tiles. Uses {Format.Power(ColonyNetwork.RelayPowerW)}; off in a brownout.";
                    break;
            }
            what += $"\nTakes about {placer.BuildHoursOf(m):0} robot-hours to build (a crew is faster).";
            int slots = placer.FootprintOf(m);
            return what + $"\n{slots} slot{(slots == 1 ? "" : "s")} · drag it onto the site · cost (red = short):";
        }

        /// <summary>One or two lines on a building, for the hover card.</summary>
        public static string Short(BuildingType t)
        {
            switch (t)
            {
                case BuildingType.SolarPanel: return "Makes power from starlight; tilt and facing set how much.";
                case BuildingType.FloatingSolar: return "A solar panel on pontoons, cooled by the water.";
                case BuildingType.Battery: return "Stores power for the night; robots can charge here.";
                case BuildingType.Workshop: return "Builds robots and upgrades. Refinery modules attach to its sides.";
                case BuildingType.ChargingStation: return "Charges robots from the grid near their work.";
                case BuildingType.Relay: return "Extends the robot network; needs grid power.";
                case BuildingType.Transformer: return "Joins the 33 kV and 500 kV AC classes on a tile: about 99.5 % efficient. Opens at milestone 2.";
                case BuildingType.Inverter: return "At the generating end of an AC line: DC to AC, about 98.5 % at 33 kV and 99 % at 500 kV. Opens at milestone 2.";
                case BuildingType.Rectifier: return "Where an AC line comes into the DC grid: AC to DC, about 98.5 % at 33 kV and 99 % at 500 kV. Opens at milestone 2.";
                case BuildingType.StorageYard: return "Holds bulk solids (ore, rock, metals) on a tile: 100 t. A tile away from the lander keeps its stock in its own depot; robots haul between depots.";
                case BuildingType.SealedStore: return "Holds liquids and hazardous solids such as sodium and lithium: 20 t. Without one a tile cannot keep them.";
                case BuildingType.GasTank: return "Holds pressurised gas such as the oxygen and chlorine a refinery gives off: about 2.8 t at 20 MPa. A full tank stops a plant that stores its gas.";
                case BuildingType.HighVoltageLine: return "Same wiring as a power line, 50 times the capacity (1 GW against 20 MW). Opens at milestone 1. Build one on a tile whose power line is red.";
                case BuildingType.PowerLine: return "Wires a tile into the grid. Chains of tiles with lines carry power from the lander tile; generators off the grid make nothing, and stations and storage go where the grid reaches.";
                case BuildingType.TidalBarrage: return "A dam across a bay with 4 m or more of tide: the tide fills the basin and runs out through turbines once a tide. Big power, a late big build; it weakens the tide behind it and stops boats crossing.";
                case BuildingType.WindTurbine: return "A 100 kW class turbine (the Northern Power NPS 100C-21: 20.7 m rotor on a 37 m tower, cut-in 3, rated 15, cut-out 25 m/s) on open land, one to a tile. Power follows the day's wind and the air density: none in a calm or above cut-out, almost none on a thin-air world. Needs the wind mast experiment.";
                case BuildingType.FissionReactor: return "A 40 kWe fission surface power unit with a built-in core that lasts about ten full-power years. It must shed three times its power as heat through a radiator, so warm air derates it. Needs the reactor licence experiment (after milestone 2). One slot, open land.";
                case BuildingType.District: return "A city and its industry: it uses the power made within 4 grid hops directly (2 % lost a hop), so that power need not reach the lander. It grows like the colony, after a day without a brownout, up to a cap, and keeps a local store for the night. Opens at milestone 3; upgrade to a Metropolis (8 hops, five times the cap) at milestone 6.";
                case BuildingType.HydrogenStore: return "Long backup after the batteries: a 10 MW electrolyser splits water on spare power (55 kWh a kg of hydrogen), a 20 t tank holds it, and a 5 MW fuel cell gives back half of its 33.3 kWh a kg when the batteries run dry. 9 kg of water a kg; on a shore it pumps the sea, inland it takes water from stock. The oxygen goes to a gas tank where the air has none.";
                case BuildingType.Rectenna: return "A field of antennas 7 slots wide that turns the beam from collectors in orbit back into power, day and night. The collectors are launched aluminium film (1 kg a m²); each m² gives about 0.2 × 0.5 of the sunlight above the air. A rectenna takes at most 230 W a m² of its ground.";
                case BuildingType.MassDriver: return "A launch track 7 slots long: on spare power it throws the materials you pick to escape (about ½ v² ÷ 0.5 each kg, plus 20 % for the transfer). What goes up starts the stellar stage: aluminium as collector film, the rest as factories.";
                case BuildingType.Metropolis: return "A District grown to a region: it uses the power made within 8 grid hops, up to a twentieth of the planet's Type I target.";
                case BuildingType.WaveConverter: return "A floating line of hinged floats on shallow sea. Power follows the waves: none in a calm, a cap in a good sea, shut down in a storm. Built by a boat robot.";
                case BuildingType.TidalTurbine: return "A free-flow rotor on shallow sea. Power follows the tide: none at slack water. Coasts with land around them give the strongest stream. Built by a boat robot.";
                case BuildingType.ResearchStation: return "Measurements and experiments (Research, T).";
                case BuildingType.AluminaPlant:
                    return "Refinery module: sinters anorthosite or rock and leaches out alumina (step 1 of aluminium). One batch at a time, 3–4 days each. Must touch a Workshop.";
                case BuildingType.Electrolyser:
                    return "Refinery module: electrolysis. Alumina to aluminium (about a week), salt to sodium, aluminium to 99.99 %. Must touch a Workshop.";
                case BuildingType.Recycler:
                    return "Refinery module: remelts iron, copper and aluminium scrap into metal (a few per cent is lost as slag). One batch at a time. Opens at milestone 2. Must touch a Workshop.";
                default: return "";
            }
        }
    }
}
