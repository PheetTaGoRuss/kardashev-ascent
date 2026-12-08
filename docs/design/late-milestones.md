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
| Power rating | 1 GW per driver; it draws from the grid like a load | [rule] |
| What it launches | refined materials from the stock on its tile, picked by the player (toggles) | [rule] |

Worked example [assumption: an Earth-sized planet]: v_esc ≈ 11.2 km/s, so ½v² = 6.3e7 J/kg. Divided by 0.5 and × 1.2 that is 1.5e8 J/kg.
1 GW then throws about 6.6 kg/s, about 570 t a day.

How it plays:
- The driver is a load. What it uses counts toward K like industrial load (`industrialServedW` path) [code]. A brownout stops it first.
- Launched mass is kept per material (`LaunchedKg[Material]`) and saved (save version +1).
- **Carry-over into stellar S1** [rule]:
  - launched aluminium becomes starting `CollectorMassKg` (the collectors are aluminium film, 1 kg/m² [code: StellarStage.ArealDensityKgPerM2]);
  - all other launched mass becomes starting factories: `Factories += kg / FactoryMassKg` (1e6 kg each [code]).
  - The S1 stage then starts from that instead of 1 factory and no collectors. This is the reason to build drivers before M10.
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
| Collector mass | 1 kg/m², the same as `StellarStage.ArealDensityKgPerM2` | [code], [rule] |
| How collectors are made | launched by a Mass Driver: the player assigns launched aluminium to "orbital collectors" instead of keeping it for S1 | [rule] |
| Rectenna footprint | 7 slots, land only, on the grid | [rule] |
| Rectenna limit | power density at most 230 W/m² over the rectenna's slots' ground | [rule]: placeholder; the reference report's peak beam density has not been read |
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

- The link efficiency of 0.50 and the 230 W/m² rectenna limit are placeholders until the DOE/NASA reference figures are read and cited.
- The 1 GW driver rating and all build bills are game rules.
