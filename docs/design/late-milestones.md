# Late milestones: Mass Driver (M8), orbital power (M9), one unlock table

Director order 2026-12-09 (item 4). M10 is unchanged. Tags: `[src]` published source, `[code]` already in the repo, `[rule]` game rule or
placeholder (TBD), `[assumption]` neither.

## 1. One unlock table

Today the milestone gates are spread over eight places: `AcMilestone`, `DistrictMilestone`, `MetropolisMilestone`, `HighVoltageMilestone`,
`ReactorMilestone`, `RecyclerMilestone`, `Tides.BarrageMilestone`, `RobotTech.UnlockMilestone(kind / module / material)`,
`RobotTech.ProcessorMilestone`, and the `Milestone` field of each `PanelTiers.All` row [code].

- New `Simulation/Game/Unlocks.cs`: one static table of rows `(Key, Milestone, Group, Name, Summary)`.
  - `Key` is a string id built from what it gates: `building:District`, `robot:Mining`, `module:Processor`, `tier:2`, `experiment:ReactorLicence`.
  - `Group`: Building, Robot, Module, PanelTier, Experiment, Material.
- Every old constant stays as a read-only alias of the table (`public static int DistrictMilestone => Unlocks.Of(...)`), so callers keep
  compiling. A `const` used where C# needs a constant (a `case` label or a default parameter) is changed at that call site.
- `KnowledgeBlocker` reads milestone gates from the table (one generic line: "{Name} opens at milestone {m}."). Experiment gates and the
  floating-solar water check stay where they are; they are knowledge, not milestones.
- UI: the milestone toast lists every row the new milestone opens (`Unlocks.At(m)`). A GuideBook "What opens next" page can read the same
  call later. The table is the only list.
- Built: `Unlocks.cs`, with the old constants as aliases; `RobotTech`, `RobotCatalog` secondary jobs, `PanelTiers` and the group-size
  steps all read it. No milestone moved (`UnlockTableTests.TheSameMilestones_AsBeforeTheTable`).
- Tests (`UnlockTableTests`):
  - every gated building type, robot kind, module and tier has exactly one row;
  - each alias equals its row;
  - `KnowledgeBlocker` refuses below the row's milestone and allows at it;
  - the rows' milestones never decrease within a chain (for example, District ≤ Metropolis).

## 2. M8: Mass Driver

A linear electromagnetic launcher on the ground. It throws capsules of refined material to escape. The mass it launches is waiting in
space when the stellar stage starts.

| What | Value | Tag |
|---|---|---|
| Opens | milestone 8 | [rule] |
| Footprint | 7 slots (a full inner ring), land only, must be on the grid | [rule] |
| Build bill | Iron 2,000 t, Copper 400 t, Aluminium 400 t, Rock 5,000 t, × OnSiteShare like a District | [rule] |
| Speed it must give | the planet's escape velocity, v_esc = √(2GM/R) | [src: Newtonian escape velocity; any mechanics text] |
| Energy per kg | ½ v_esc² / η_launch × (1 + 0.20 transfer) | [code: StellarStage.EnergyPerKgJ uses the same form] |
| η_launch | 0.5, the same constant as `StellarStage.LaunchEfficiency` | [code], [rule] |
| Drag in the air | not modelled; the capsule is assumed to survive it, and the 0.5 covers it | [rule] |
| Power rating | 10 GW per driver (version 85; was 1 GW) | [rule, director 2026-12-09] |
| When it runs | whenever it has cargo in stock. First from the generators within 4 tile hops (the District radius) after the Districts have taken theirs, 2 % a hop (version 86); the rest from the lander grid as the last load in its order, on live generation the colony's loads leave, before the battery charges. It never draws the stores | [rule, director 2026-12-09; version 85, before: spare (curtailed) power only] |
| What it launches | refined materials from the stock on its tile, picked by the player (toggles) | [rule] |

Worked example [assumption: an Earth-sized planet]: v_esc ≈ 11.2 km/s, so ½v² = 6.3e7 J/kg. Divided by 0.5 and × 1.2 that is 1.5e8 J/kg.
10 GW then throws about 66 kg/s, about 5,700 t a day.

How it plays:
- The driver is a load. What it uses counts toward K [code: `KardashevPowerW` adds `driverW`]: launch energy is real energy use. A brownout
  stops it first, and Districts (served in the flow) always come before it. It doesn't draw the batteries: a 10 GW driver would empty a
  young colony's battery every night [rule].
- Launched mass is kept per material (`LaunchedKg[Material]`) and saved (save version +1).
- **Carry-over into stellar S1** [rule: launched refined material is factory feedstock 1:1; EN-66, director 2026-12-09]:
  - all launched mass, aluminium included, becomes starting factories: `Factories += kg / FactoryMassKg` (1e6 kg each [code]).
    Aluminium that rectennas' collectors use stays with the planet.
  - Why: the stage is bound by its factories from the start (they grow 0.5 a year: half of output, a factory makes its own mass a year
    [rule]), never by energy, so launched film only added power it couldn't use and the Dyson year stayed put whatever was launched.
    Seeded factories bring it ln(1 + N) / 0.5 years sooner: each tenfold seed is about 4.6 years. At 0.16 kg/m² collectors: no seed y75.25;
    1e8 kg y65.95; 1e10 kg y56.75; 1e12 kg y47.5 [code: test]. A colony's M9 launches (about 8e9 kg in 100 days) give y57.2. This is the
    reason to build drivers before M10.
  - The stellar banner says it: "Your launches seed N factories, about Y years sooner to the Dyson milestone", from the same formula.
- UI: a Mass Driver panel with material toggles, the rate in t/day, the energy per kg and the launched totals. The stellar intro screen says
  what was carried over.

Tests: energy per kg matches the formula for a given planet; the driver draws power and stops in a brownout; stock goes down by exactly what
was launched; save/load keeps the totals; the stellar stage starts with the carried mass; the driver is refused before M8.

## 3. M9: orbital solar collector and rectenna

A collector in synchronous orbit turns sunlight into microwaves and beams them to a rectenna on the ground. The rectenna is a grid source on
its tile.

| What | Value | Tag |
|---|---|---|
| Opens | milestone 9 (both buildings) | [rule] |
| Concept | solar power satellite in geosynchronous orbit, microwave link at 2.45 GHz | [src: DOE/NASA, Satellite Power System Concept Development and Evaluation Program, Reference System Report, DOE/ER-0023, 1978] |
| Collector efficiency (PV) | 0.20, the same as `StellarStage.Efficiency` | [code], [rule] |
| Link efficiency (DC→microwave→DC) | 0.50 | [rule]: placeholder; the reference report's chain figure has not been read |
| Sunlight | star flux at the planet's orbit, no atmosphere, no night; eclipse loss ignored | [rule] |
| Collector mass | 0.16 kg/m², the same as `StellarStage.ArealDensityKgPerM2` (director 2026-12-09) | 160 g/m² for a whole space-solar satellite, 7–14 % end to end [src: Abiri et al. 2022, Caltech SSPP, arXiv:2206.08373, abstract]; our chain is 10 %. Was 1 kg/m²: (a silicon satellite of roughly 50,000 t for some 50 km² of array, ≈ 1 kg/m²) [src: DOE/ER-0023, 1978; recalled, to be checked against its mass statement] |
| How collectors are made | launched by a Mass Driver: the player assigns launched aluminium to "orbital collectors" instead of keeping it for S1 | [rule] |
| Rectenna footprint | 7 slots, land only, on the grid | [rule] |
| Rectenna limit | at most 230 W/m² over half the rectenna's slots' ground (version 85: the coverage rule of §6) | 23 mW/cm² is the reference beam's peak density at the rectenna centre, its safety limit [src: DOE/ER-0023, 1978]; the half is [rule] |
| Rectenna build bill | Aluminium 1,000 t, Iron 1,000 t, Copper 100 t, Rock 2,000 t, × OnSiteShare | [rule] |

Power at the rectenna = collector area × flux × 0.20 × 0.50, capped by the rectenna limit. At 1 AU from a Sun-like star that is
1,361 × 0.1 = 136 W/m² of collector, so 1 km² of collector (1,000 t of aluminium) gives about 136 MW.

How it plays:
- Each rectenna has an assigned collector area. Launched aluminium can be turned into collector area at any rectenna: 1 kg gives 1 m².
- The rectenna's output joins `own[tile]` in `ComputeFlow` like any generator [code: the tile power map]. A District in range uses it
  directly; otherwise it flows to the lander like the rest.
- It makes the same power day and night, so it eases the battery that Districts and the lander need for the night.
- Save: collector area per rectenna (save version +1).

Tests: output equals area × flux × 0.1 under the cap; the cap holds; it delivers at night; a District next to a rectenna uses it; collector
area comes only from launched aluminium; refused before M9.

## 3b. Built (2026-12-09)

- M8 and M9 are built as above. Assigned collectors stay with the planet; only unassigned launched aluminium goes on to the stellar stage.
- The orbital source is a grid source (`orbital`) like the others, so Districts in range use it.

## 4. Order of work

1. The unlock table and aliases, with tests (no behaviour change). Merge.
2. Mass Driver: sim, carry-over into stellar S1, tests, then the UI panel. Merge.
3. Rectenna and orbital collectors: sim, tests, UI. Merge.
4. Extend the god-mode audit: build drivers at M8 and rectennas at M9, and report what they add.

## 5. Open numbers (all [rule], none blocks building)

- The link efficiency of 0.50 is a placeholder until the DOE/NASA reference chain figure is read and cited.
- The 10 GW driver rating and all build bills are game rules.

## 6. The ground ceiling: M10 is reached on the ground; orbit speeds it up (director 2026-12-09)

**Decision.** M10 (Type I for the planet) must be reachable with ground power alone. Orbital power (§3) is an accelerator, not a
requirement. Reason: with the §2–§3 numbers, closing the M10 gap from orbit takes 378 years of launching on Mars and 8,555 on Viridia
(god-mode audit, 40 drivers at 1 GW). Space-built collectors are the stellar stage's job; putting them inside the planet game doesn't work.

**Why the ground could not reach M10 before.** The ceiling was not physics but how little of a tile the panels covered.
- Mars: about 89 GW per built tile [code: audit] against about 3e12 W of sunlight on a tile (2.5e10 m² × ≈118 W/m² surface mean
  [assumption: 590/4 × 0.8]): about 3 % captured.
- Viridia: about 105 GW per built tile against about 1.5e13 W: about 0.7 %. Solar arrays are 1,000 km² a slot whatever the tile's size, so
  on a big planet's 88,000 km² tiles they cover under a tenth of the ground.

**The rule** [rule, version 85]:
- **Coverage limit** (`PanelTiers.CoverageLimit` = 0.5): a solar installation covers at most half of its footprint's share of the tile
  (ground coverage ratio; rows are spaced so they don't shade each other, and 0.5 is the upper end for fixed-tilt farms [assumption]). With
  every slot built, panels cover at most half the tile, so a tile's panel power ≤ η × its insolation × its area × 0.5. Panels tilted
  toward the sun collect the plane-of-array light, a little above the flat insolation. Rectennas follow the same rule.
- **Solar region** (milestone 8): a new top tier. Each covers half its seven slots' ground (the coverage limit sets its size, so it scales
  with the tile) and uses tandem cells at 30 % instead of 20 %: perovskite/silicon tandem cells have a certified 33.9 % record [src: LONGi
  2023, NREL Best Research-Cell Efficiency Chart]; 30 % for a module is [assumption]. Built panels keep their cells and size (saved).
- The object count doesn't grow: a region has the same seven-slot footprint as an array.

**The tile-level rule** [rule, version 87, director 2026-12-09]: the cap is on the tile, not the slot. All the panels on a tile together
cover at most half of it. A new panel's ground = 0.5 × tile area × its footprint ÷ the tile's fillable slots for that footprint (how many
footprints fit on the empty tile, laid centre-out or edge-in, the better, × the footprint), and never more than the ground the tile has
left. A tile filled with one tier is covered exactly half. Before, the share was over all 61 slots, and only 5 to 7 seven-slot regions fit
(35 to 49 slots), so a tile of regions reached 29 to 40 %. A tile already half covered refuses new panels; turning built ones still works.

**Design share** [rule, version 87]: panels deliver `SolarDesignShare` of their physics: 1 − the combined spread of the unknown light
values, at least 0.5. Measuring the values (the Research window) raises it toward **0.95**, never to 1: a design margin always stays, like a
real plant's performance ratio [assumption: real PV plants report 0.75 to 0.9 including losses the game models separately]. The panel
estimate line shows it ("designed for N %"). Before version 87 it reached 1 when every value was measured.

**Sizing check** [assumption: estimates; the audit gives the real numbers]: a tile fully built with regions covers 50 % of its ground
(version 87; 36 to 40 % in the version 85 audit). On Mars at about 33 W/m² of panel (130 W/m² plane-of-array × 0.30 × 0.85 losses) that is
about 380 GW a tile; 80 % of 5,762 tiles then give about 1.75e15 W, 1.4 × M10. On Viridia the same estimate gives about 1.8e12 W a tile,
so even every land and shallow-sea tile falls short of 1.1 × M10 (1.1e16 W); the audit reports the real numbers.

**Viridia and the orbital route** [director 2026-12-09]: Viridia's ground ceiling is 1.007 × M10, and only a perfectly built, fully measured
planet reaches it (Mars: 2.27 ×). The other ground sources add under 0.1 % (wind is one turbine a tile, fission 40 kW units, tides and waves
small). So the target, the half cover and the shallow-sea limit stay. On a cloudy ocean world, orbital power closes the last part of M10,
while on Mars the ground alone is enough. A rectenna takes up to 230 W/m² of its ground, about 4 × a region's ~56 W/m² of panel, so
trading the lowest-yield panel tiles for rectennas is the natural late route there, and it gives M8/M9 a real job on Viridia.
Practicality on paper [code: MassDriverEnergyPerKgJ, CollectorWPerM2]: a gap of 0.25 × M10 (2.5 PW) needs 1.84e13 m² of collectors at
136 W/m² (1,361 W/m² × 0.20 × 0.50). At 0.16 kg/m² [src: Abiri et al. 2022, Caltech SSPP, arXiv:2206.08373] that is 2.95e12 kg. One 10 GW
driver launches 2.1e9 kg a year (v_esc 11.2 km/s, 1.5e8 J/kg). So about 280 drivers close the gap in about 5 years, drawing 2.8 TW, under
0.3 % of the colony; Mars (v_esc 5.0 km/s, 59 W/m² collectors) needs 100 drivers about 0.8 years. The driver rating stays 10 GW (director
2026-12-09): the count of drivers is the player's lever, not a limit.

**Why drivers take locally (version 86).** In the 2026-12-09 audit nearly all the power was used by Districts within their radius, and the
lander's own grid got only a few GW through its lines, so drivers fed from the lander grid alone launched almost nothing (Mars: 704 t in
about 120 days). They now use the District path.

**Later (on the list, not built):** an in-game "upgrade this tile's panels to the best tier" action, so a player isn't stuck replacing up
to 61 small panels by hand when regions open.
