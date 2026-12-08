# Water (Phase 6, RS-11)

Status: W1 (the hydrogen store) approved 2026-12-09 by the director and built. Every other RS-11 topic either exists already or is deferred with a reason (§5).
Registry entries: RS-11, EN-57

## 1. Purpose

Water had almost no use: you could mine it, but nothing needed it. W1 gives it one that matters, long-duration energy storage. Batteries cover a night; hydrogen covers a Mars dust storm (weeks), a polar winter or a tidally locked night side. On Mars it also creates a siting and material choice, because the oxygen has to be kept.

## 2. What exists today

Checked against `main` at ccfdb6e.

| RS-11 topic | State | Where |
|---|---|---|
| Extraction, ice mining | **Exists.** Robots mine water ice from glaciers, frozen seas and tundra (5e6 kg per deposit). Shore tiles of liquid seas give endless sea water. | `DepositMap.cs` (`IsEndless`, `IsIceGround`), `Material.Water` |
| Storage | **Exists.** Ice melts and runs off an open pile above 0 °C and sublimates in thin air. A Sealed store keeps it. Gas tanks hold gases. | `Chemistry.cs:219`, `Storage.cs` |
| Hauling | **Exists.** Water is hauled as cargo like any material. | logistics |
| Industrial use | **Exists, small.** The Shielding module costs 100 kg of water. Rust gives water back when refined. | `Manufacturing.cs:278`, `Refining.cs:119` |
| Electrolysis | Only of molten salts (Hall–Héroult, Downs). The building called `Electrolyser` is that refinery cell, not a water electrolyser. | `Refining.cs` |
| Desalination, cooling, pipelines | Absent. | — |

The gap: water has almost no use. You mine it, and nothing needs it.

## 3. Design: W1, the hydrogen store

Water → H₂ + O₂ → electricity → water.

### 3.1 Numbers

| Quantity | Value | Source |
|---|---|---|
| Electrolysis, whole PEM system | 55 kWh per kg of H₂ | US DOE Hydrogen and Fuel Cell Technologies Office (HFTO), technical targets for PEM electrolysis, 2022 status |
| Hydrogen energy | 33.3 kWh per kg. This is the **lower heating value (LHV)**: the water leaves as vapour. The higher heating value, 39.4 kWh/kg, would count the heat of condensing it. | US DOE HFTO, hydrogen properties (LHV 120 MJ/kg) |
| Fuel cell (PEM) | 50 % of the LHV, so 16.65 kWh back per kg | US DOE HFTO, fuel cell technical targets |
| Round trip | about 30 % (16.65 / 55) | IEA, *The Future of Hydrogen* (2019), puts power to hydrogen to power at about 30–40 % |
| Water used | 8.94 kg per kg of H₂ (2 H₂O → 2 H₂ + O₂; 18.015 / 2.016) | molar masses |
| Oxygen made | 7.94 kg per kg of H₂ (15.999 / 2.016) | molar masses |
| Melting the water first | 334 kJ/kg × 8.94 = 0.83 kWh per kg of H₂ (+1.5 %). Charged only on water from stock, which is mined ice. | CRC Handbook of Chemistry and Physics, enthalpy of fusion of water |
| Desalinating sea water | about 3.5 kWh/m³, so 0.03 kWh per kg of H₂ (under 0.1 %). Ignored. | Elimelech & Phillip (2011), *Science* 333:712 |

### 3.2 Rules

- **One building, "Hydrogen store"** — CONFIRMED (director 2026-12-09, Q2). It holds a 10 MW electrolyser, a 5 MW fuel cell and a 20 t tank (about 333 MWh back). Fixed ratings; players build more stores to scale up. The ratings are placeholders.
- **Footprint:** 2 slots of open land, wired to the grid.
- **Unlock:** milestone 3 — CONFIRMED (Q3). It comes before Districts need steady night power.
- **Dispatch: batteries first, both ways** — CONFIRMED (Q4). Surplus charges the batteries, then the hydrogen stores; curtailment is what is left. A deficit drains the batteries, then the fuel cells. Order by round-trip efficiency: the battery loses less.
- **Charging** uses only surplus power, so it never takes power from the colony. It takes water from its tile's stock, or pumps the sea on a liquid sea's shore.
- **Discharging:** the fuel cell's water goes back into the tile's stock (condensed, assumed fully recovered). A store needs water once, for its fill: 20 t of H₂ needs 179 t of water.
- **Oxygen** — CONFIRMED (director 2026-12-09):
  - where the air has oxygen (Viridia), O₂ is vented when charging and drawn from the air when discharging;
  - where it has none (Mars), O₂ goes to the tile's existing Gas Tank (7.94 kg per kg of H₂) and the fuel cell takes it back from there. With no tank room the store cannot charge.
- **Build cost:** iron, copper, aluminium and rock — CONFIRMED. Real PEM stacks use iridium (anode) and platinum (cathode); the game leaves them out, because it has no platinum-group metals.
- **K accounting:** storage counts losses only. The 70 % that will not come back as electricity counts as use when charging (`HydrogenLossW`, like `BatteryLossW`).
- **Heat:** the electrolyser's loss (55 − 33.3 kWh/kg) when charging and the fuel cell's (33.3 − 16.65 kWh/kg) when discharging go to the store's own tile (`Heat.cs`).
- **Save:** `BuildingType.HydrogenStore` and `EnergySourceKind.Hydrogen` are appended. `BuildingRecord.HydrogenKg` holds the H₂ inside the building (not tile stock). Save version 84; older saves load with no stores.

## 4. Interactions

- **Energy:** a second store behind the battery (`IGridStore`, `PowerGrid.Backup`). It runs inside `Grid.Step`. Its output is a source ("hydrogen") and its charging is an entry ("hydrogen.charge") in the grid's balance.
- **Matter:** water from stock (or the sea), oxygen to and from gas tanks on airless worlds. Ledger reasons `PlantIn` / `PlantOut`.
- **Information:** the store panel (H₂ held, hours at full output, charging or giving now, warning) and the placement preview ("no water here", "no gas tank room").

## 5. Deferred, with reasons

Accepted by the director 2026-12-09.

- **Cooling.** Evaporative cooling only moves heat into the air as vapour; it does not take it off the planet. Today local waste heat changes only the panel temperature. At the audit's densities that is negligible: 1 GW on one Viridia tile (8.9e10 m²) is 0.011 W/m², hundredths of a kelvin. Cooling would add a building with no effect. Bring it back when an equipment-heat limit exists (the environment phase).
- **Pipelines.** The fill is a one-time 179 t per store, and robots can haul that. A pipe network is a second network type on the scale of cables. Bring it back if a water use appears that drinks all the time.
- **More industrial water use** (losses in alumina leaching, and so on). It would add hauling chores with no new decision.
- **Hydrogen as a material** (hauled, or used to reduce iron). Keep H₂ inside the building for W1. Append `Material.Hydrogen` only when something outside needs it.

## 6. Tests

`HydrogenStoreTests`: it opens at milestone 3; charging takes water and makes hydrogen at 55 kWh/kg; with no water it cannot charge; on an airless world the oxygen needs gas-tank room; save and load keep the hydrogen; the grid uses the battery first both ways.

## 7. Not checked

The store panel and the placement preview have not been seen in Play mode. No long runs (by rule); balance of the ratings is open.
