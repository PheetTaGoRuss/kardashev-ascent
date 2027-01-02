# Balance findings

The game director delegated the balance pass (open question OQ-12, 2026-11-20): "you can balance yourself till find the best point for playing". This file keeps what was measured, what was changed and what is still open, so the next pass starts from facts. Values stay marked TBD in the code until the director signs them off.

## Method

A scripted player ("bot") runs the real simulation in a throwaway test (not committed): it lands as the tutorial does, orders mining, places panels and batteries, orders robots, and prints the colony every ten days. Three runs on the standard test planet (Earth-like, frequency 12):

1. **Everything free** (infinite materials, free building): isolates the demand and milestone rules from mining and labour.
2. **Real materials, three robots**: shows what limits a colony that does not grow its workforce.
3. **Real materials, robots ordered, nearest copper and lithium mined.**

## What was measured

| Finding | Evidence | Verdict |
| --- | --- | --- |
| The demand rule is fine. With free building and enough batteries the colony reaches milestone 1 (10 MW) on day 10 and milestone 2 (100 MW) on day 50; demand follows 85 % of the day's mean generation. | Run 1 | Keep `UsableShare` 0.85 and `GrowthDays` 2 |
| Batteries gate growth. With only the lander's 22 MWh the demand stays near 3 MW whatever the panels make, because the night browns the colony out and it cuts back. | Run 1, first attempt | Working as designed; the tutorial text already says to build batteries |
| **Copper was the wall.** The setup's charger, Workshop and Research Station use 75 kg of the lander's 100 kg of copper, leaving less than one robot (40 kg). The colony then stalls with sites that cannot be paid. | Runs 2 and 3 | **Changed: lander copper 100 → 250 kg** (`BuildCosts.LanderCargo`) |
| A barrage, wave line or turbine makes tens of MW at most, while each milestone is ten times the last. A barrage gated at milestone 3 (1 GW) would be pointless. | Milestone ladder (`Kardashev.PowerForMilestone`) | **Changed: barrage opens at milestone 1** (`Tides.BarrageMilestone`) |
| **Copper is out of reach.** Even with the larger cargo, the nearest copper in the run was 17 tiles away; a robot carries about 2.4 kWh and drives at 50 W, so the round trip does not fit one charge. The copper order was never worked in 100 days. | Run 3 | **Open, a design call below** |

## Open: copper range (needs a decision, or more play)

Robots can only work as far from a charger as one battery lasts (80 % out and back). Copper and lithium sit on specific tiles, often beyond that. The player is meant to build forward chargers, but nothing in the first-run guidance says so, and the bot (like a new player) never did. Options:

1. **Teach it**: a hint when a mining order is out of range ("build a charging station nearer, or a Relay"). Cheap, no balance change. Recommended first.
2. **Make copper commoner near the base** (raise `CopperShare`, or guarantee one copper tile within a few tiles of the landing site). Changes world generation, so saved worlds look different.
3. **Reduce the copper in robots** (40 kg each) so the lander cargo goes further.

## Done after the first pass: the range hint

The tile panel now says why an order can never be worked (`PlanetSimulation.WorkReachProblem`, shown under the mining and survey buttons): "Out of range: N h of driving from the nearest charger, and a robot can go M h out and back on one charge. Build a charging station nearer." Measured on Viridia (2446 land tiles) after landing with the standard essentials: **32 land tiles in range (1.3 %), 2080 out of range, 334 cut off by water or a barrier**. So with one charger a colony can reach a radius of about three tiles. That is a deliberate frontier, but it makes the forward charger the player's first real decision. **Decided 2026-11-20 (director): keep the radius of about three tiles.** A first-steps hint (step 5 of 6) introduces the forward charger and is done once a second charger stands. Not tuned: robot battery, drive power and hop time as such. Earlier open question, now answered: whether the radius is right (it follows from robot battery 2.4 kWh, drive power 50 W and the hop time per tile; none is tuned), and a tutorial step that introduces forward chargers.

## Pass 2 (2026-11-20): a smarter scripted player, and mining ×3

`Tests/EditMode/Game/BalanceBot.cs` (explicit; run it by name: `dotnet test tools/simtests/SimTests.csproj --filter "Name=Timeline"`) is the repeatable version of the bot: it orders robots before anything else, builds forward chargers toward copper and lithium, mines what the stock lacks, and adds panels and batteries as demand grows. Standard test planet, three robots to start, panels at the tier the milestones allow.

| Mining rate | Milestone 1 (10 MW) | Milestone 2 (100 MW) | What limited it |
| --- | --- | --- | --- |
| 50 kg/h per robot (old) | about day 65 to 70 | not within 280 days (about 40 MW demand) | **Rock**: panels need about a tonne per hectare and the stock sat at zero from day 90 on; robots could not even be ordered (200 kg of rock each) |
| **150 kg/h per robot (now)** | **about day 35 to 40** | **about day 155 to 160** | Iron by the end of the run |

Changed: `RobotSpecs.MiningKgPerHour` 50 → 150 (game rule, TBD). Reasoning: with the old rate a crew of twelve made about 14 t of rock a day against a tonne per panel hectare, so every milestone beyond the first was a wall of mining time, not play. The bot is a conservative player; a person should be faster.

Still open: demand lags generation (at day 280 the bot makes 295 MW at peak but uses 41 MW, because the demand rule follows 85 % of the mean over a day, and night and angles cut the mean to about a fifth of peak); each milestone costs ten times the last, so milestone 3 and later need the larger panel tiers and a bigger crew than the bot builds. Those are next.

## Pass 3 (2026-11-20): bot that moves its mines and caps its crew

Two bot fixes that showed up as game findings: the bot kept mining an exhausted base tile (deposits are finite, so a real colony must move its mines outward, which is intended), and it ordered robots without counting the ones still being made (it reached 62). With 16 robots, deposits re-targeted inside charger range, mining at 150 kg/h:

| Milestone | Day (bot) | Note |
| --- | --- | --- |
| 1 (10 MW) | about 55 | forward charger built by day 30 |
| 2 (100 MW) | about 145 | iron held at the bot's stock cap, so rock and iron are balanced |
| 3 (1 GW) | not reached by day 700 | the bot stops at about 130 MW: it only builds on the 12 tiles nearest the base that are inside charger range, so it runs out of room, not materials (rock piles up from day 270) |

Reading: materials no longer limit the first two milestones. Beyond that growth needs more land, which means more forward chargers, relays and a wider crew; that is the intended expansion loop, and the bot does not play it. Next balance work needs a bot that expands outward (a charger chain with panel sites on each new tile); until then milestone 3 and later cannot be judged.

## Pass 4 (2026-11-20): an expanding bot, tried and set aside

A bot variant that scans every in-range tile and builds a forward charger whenever it is out of room (or its ore is out of range) did get past the 12-tile limit (milestone 2 around day 190, 170 MW demand by day 480), but its policy was poor: it placed a charger roughly every day (47 by day 50, 108 by day 450), which ate rock and left 65 sites queued and stuck. That is a bot policy problem, not a game one, so it was not merged. What it does show: with expansion the colony keeps growing past 100 MW, so milestone 3 (1 GW) is a matter of playing the expansion well, not a wall. A fair test needs a bot that plans a charger chain once per direction and builds panels on each new tile before extending again; worth doing only if the director asks for a tuned late game.

## Not yet balanced

A smarter bot that builds forward chargers and relays is needed before tuning mining rates, robot costs and build times. Until then those numbers stay as placeholders.

## Wired grid (2026-11-20): effect on the balance runs

New missions are wired (`SimulationRunner`): generators off the grid make nothing and stations and storage only go where power lines reach. The balance bot (`BalanceBot`) predates it, so its runs describe the unwired game; the simulation tests leave `WiredGrid` off. A line costs 15 Cu, 30 Fe and 20 rock (TBD) and is built by a robot, so the forward-charger chain now needs a line chain first. Expect the early expansion to be slower than the bot shows; re-tune once the bot lays lines.

## 2026-11-20: mission operations (P5 pass)

`tools/balance_sheet.py` was run again: 99 placeholder constants are listed (new ones: haul payload 490 kg, handling 0.25 h and 60 W, storage yard 100 t and sealed store 20 t, plant buffer sizes, starter-rule thresholds, the slag stand-in ratio). All stay TBD; none was tuned.

What the 60-day runs showed (values stay TBD):

- **Hauling is cheap on a light planet and dear on a heavy one.** The same 400 kg haul costs about 1.5 times more energy per kg-km on LHS 1140 b (1.87 g) than on Mars, and about 5 times more per hop. A smelter beside the mine saves real energy there, as intended.
- **Mars without copper.** With the lander's copper gone, three alumina and three aluminium batches (about 800 h of plant time) were enough to build a charging station at an outpost with aluminium wiring inside 60 days.
- **Industry was missing from "used power".** Fixed (KI-40); K reads a little higher while the Workshop and refineries run.
- **Step cost.** 300 robots and 26 plants: about 2.2 ms per 0.25 h step.

## 2026-11-23: the cable bill, option B (real mass times a share)

The decision of 2026-11-20 was the flat bill now and real mass times a tuned share later (option B). Run: a balance sheet test with one Mining robot on the nearest copper tile (grade 0.295, 18 h from the lander), a forward charging station and a battery yard on that tile, the whole planet surveyed, 8 game days.

| Day | Copper mined (cumulative) |
| --- | --- |
| 1 | 487 kg |
| 2 | 885 kg (the deposit was exhausted) |
| 3 to 8 | no more |

So one mine yields about **450 kg of copper a day** while it lasts (a day of mining at 150 kg ore an hour times the grade). The real conductor mass of one tile of 500 mm2 copper line is 1 333 500 kg, so a line at "one day of one mine" would be a share of 3.4e-4 (450 kg).

Finding: 450 kg is more than the **250 kg of copper the lander carries**, and stations only go where the grid reaches, so a full-day line would block the first copper mine (a deadlock). The share is therefore set to **8.4e-5 (112.5 kg a tile, about a quarter of a mine day)**: the lander's copper pays for two lines. The full-day rule needs the lander's starting copper raised to about 1 t (a balance change for the director). All values TBD. Effects: a power line or a high-voltage line costs 112.5 kg of copper (was 15 and 60), an AC line three times that (three conductors); iron and rock of the lines and the converters are unchanged.

## 2026-11-24: the haul economy (OQ-12), robot battery, payload, climb and charger spacing

Question: with the climb term on (KI-42) and the range check (L2), most distant mines are refused. Target set by the design session: a mine 2 to 3 hops from the lander can be hauled directly; anything farther can be reached through one or two charging depots.

**Correction of a premise.** The robot battery is not 350 Wh. `RobotSpecs.BatteryCapacityWh` is 2.0 x 43 Ah x 28 V = 2 408 Wh (Perseverance's two packs; Curiosity's pair is about the same, 2 x 42 Ah at 28 V). The 350 Wh figure came from an old comment in `HaulPhysics.cs`, now corrected. The usable charge for one leg is 80 % of it, 1 926 Wh. Payload is 490 kg (the Apollo lunar rover's rating) against the 1 025 kg robot; Curiosity weighs about 900 kg and Perseverance 1 025 kg, so the payload is rover-class already.

**Run** (a test on the Earth-like test planet, seed 7, contour routes, lander at tile 471; each row is the share of tiles at that many hops whose loaded leg out and empty leg back each fit one charge; the climb is the cost term set by `ClimbEffortShare`):

| Hops | Battery x1, climb x1 (0.15) | x1, climb x0.5 (0.075) | x1, climb x0.25 | x2, climb x1 | x3, climb x1 |
| --- | --- | --- | --- | --- | --- |
| 1 | 100 % | 100 % | 100 % | 100 % | 100 % |
| 2 | 100 % | 100 % | 100 % | 100 % | 100 % |
| 3 | 14 % | 71 % | 100 % | 100 % | 100 % |
| 4 | 0 % | 7 % | 13 % | 20 % | 53 % |
| 6 | 0 % | 0 % | 0 % | 4 % | 54 % |
| 8 | 0 % | 0 % | 0 % | 0 % | 33 % |

Mean round trip at 3 hops: driving 1 579 Wh, climbing 1 743 Wh (at the old 0.15). Climbing is the larger half, and a hop is 4 h at 50 W, 200 Wh flat.

**Choice.** Not a bigger battery: it is already rover-class, and doubling it would have no real counterpart. The climb share is the free game rule (the real m g dh is for a robot the game does not model), so **ClimbEffortShare 0.15 -> 0.075**. A mine at 2 hops is then hauled directly in all cases and at 3 hops in about 70 %. Farther mines need chargers: a leg of 2 to 3 hops fits one charge, so depots with charging bays every 2 to 3 hops (about 600 to 900 km) reach 8 hops with two or three bays. Payload and battery stay. A test (`HaulCostTests`) keeps 60 % direct at hops 2 and 3. All TBD; the climb share and the 80 % usable share are the knobs.

**Also built with this pass:** a day-night temperature swing so a night haul costs more heater than a day haul (decided 2026-11-24): amplitude = 10 K plus a tenth of the annual range (the amplitude the temperature puzzle measures; TBD), none on a tidally locked planet; the haul text suggests starting later when that saves heater energy. Save version 54.

## 2026-11-24: weather (PL-07), two game years on each planet type

A test colony (3 robots, one panel at the base, default simulation) run for 2 game years per planet type, weather on against weather off.

| Planet type | Solar from weather | Wind-storm days a year | Dust-storm days a year | Robots lost |
| --- | --- | --- | --- | --- |
| Earth-like 1 atm, NASA clouds | +0.7 % (the mean cloud factor is the climatology; panels are slightly nonlinear in light) | 6.5 | 0 | 0 of 3 |
| Cold Earth-like (-25 C mean) | +0.7 % | 6.5 | 0 | 0 of 3 |
| Mars-like 0.006 atm | -5.0 % (one global storm in this seed's two years; 45 dust-storm days a year on average) | 11.5 | 45.5 | 0 of 3 |
| Hot thick air 2 atm | 0.0 % (no cloud climatology for non-Earth worlds) | 6.5 | 0 | 0 of 3 |
| Airless | 0 (no weather) | 0 | 0 | 0 |

Nothing absurd: solar on Earth-like planets does not fall (the climate was already in it); a storm day is 2 % of days by construction (6.5 in a year against the expected 7.3); Mars loses a few per cent in two years but nearly all the sun for weeks in a global storm (tau up to 11); no robot is lost because the colony robots shelter at the lander. A robot left out in the open with an empty battery is still destroyed by the KI-43 rule, and the wind only makes its heater cost more (up to 3.4 times at 20 m/s). Not measured: a long field campaign with exposed robots, since the starting colony keeps its robots at the base. Wind turbines are listed as next, not built.

Caveat: the Mars 60-day aluminium logistics scenario runs with weather off; with the dust on, that chain would take longer, which the next logistics balance should look at.

## 2026-11-25: weather W8, Mars with weather on and the exposed field campaign

**Mars aluminium outpost, 60 days, weather on** (`Mars_WithWeatherOn_TheSameSiteIsBuilt_AndNoRobotIsLost`; the weather-off test stays as the control). First run: all 3 robots destroyed in the open at -46 to -59 C within 17 h of the start (the weather-off control also lost 2 of 3 but finished the site first, which hid it). Causes found: the trip-home reserve counted the drive but not the heater; a cold battery that cannot charge still asked the grid for power (an energy-ledger leak, 440 W). Fixes use existing planning: the reserve includes the heater, the cold battery's smaller capacity and the cargo, and a cold battery asks for no charge power. The site is built within 60 days with no robot lost. No cited figure or physics was changed.

**Exposed field campaign** (one hauling robot, 30 days, three weather seeds): see KI-46 in `known-issues.md`.

| Run | Robots lost of 3 runs | Cause |
| --- | --- | --- |
| Mars southern winter | 0 (the planner refuses every haul beyond the lander's short cold-battery range, so no robot leaves) | the cold capacity share (65 % at the -20 C operating limit) cut the leg budget |
| Earth-like 60 deg N winter | 3 of 3 (each run loses both robots in 16 to 65 h, near the base) | OPEN: a loaded robot may do the leg out and have too little for the way home when the drop is not a charger; fixing the plan check removes the 2 to 3 hop direct-haul balance of 2026-11-24, which needs re-tuning |

Dust warnings (W8.3): one WATCH entry when the dusty season starts and one when a global storm begins, with the estimated optical depth and the sunlight share left.

## 2026-11-25: KI-46 closed, honest haul numbers

| Check | Before the strict round-trip rule | After |
| --- | --- | --- |
| Mines 2 hops from the lander hauled directly | 100 % (legs checked one by one) | 20 % on the test surface |
| Mines 3 hops away hauled directly | 71 % at climb 0.075 (the 2026-11-24 table) | 0 %: from 3 hops the player builds a depot with a charger |
| Field campaign, Earth-like 60 N winter, 3 seeds | robots lost 3 of 3 | 0 lost, 1500 kg hauled in each |
| Field campaign, Mars southern winter, 3 seeds | 0 lost, no haul possible (cold capacity) | 0 lost, no direct haul is possible; with a depot and charging bay at the refused tile (the advice) the haul runs: 1500 kg in each of 3 runs, 0 lost |
| Heavy planet haulage per kg-km | about g over the radius | at least that: loads are smaller (quarter loads), so the robot's own mass is spread over fewer kg |

The climb share (0.075) is unchanged by decision; the numbers above are the honest cost of the safety rule.

## 2026-11-25: weather-aware planning (P1 to P3) and wind turbines (T1 to T3)

**P1, waves on the real wind.** The wave model's wind is now the weather's daily 10 m wind raised to 19.5 m by the 1/7 power law (x1.10; Hsu, Meindl and Gilhousen 1994). Long-run wave energy flux on an Earth-like world, sea tiles, one game year: old rule 2373 W/m, real wind 2985 W/m, ratio 1.26 (inside the +-30 % limit; reported, not tuned: the real wind has more weight in the gales because the flux goes as the fourth power of the wind).

**P-test, field campaign with forecast planning** (3 seeds, 30 days, one hauling robot):

| Scenario | Planning | Hauled kg per seed | Robot-hours sheltering | Haul-hours waiting for a forecast storm | Robots lost |
| --- | --- | --- | --- | --- | --- |
| Earth-like 60 N winter | old rule | 1500 / 1500 / 1500 | 958 | 0 | 0 |
| Earth-like 60 N winter | forecast | 1500 / 1500 / 1500 | 958 | 0 | 0 |
| Mars southern winter | old / forecast | 0 / 0 / 0 (no direct haul is possible) | 594 | 0 | 0 |
| Mars winter, advice followed | old / forecast | 1500 / 1500 / 1500 | 1496 | 0 | 0 |

No difference in these 30 days: a storm is 2 % of days, and a forecast at the 84th percentile only fires when today's wind is already about 1.85 sigma high; in two game years at 60 N the days a storm is forecast on a route equal the days a storm is on (23 in 730). The unit tests cover the wait, the reason and Go anyway. The robot-hours sheltering are the robots at their target, not the planner's doing.

**T-balance, one NPS 100C-21 turbine against the same real mass (18 500 kg) of solar panels at a 45 N land tile, two game years:**

| Planet type | Turbine kWh a year | Capacity factor | Solar kWh a year, same mass | Turbine / solar |
| --- | --- | --- | --- | --- |
| Earth-like 1 atm | 242 134 | 27.6 % | 474 246 | 0.51 |
| Cold Earth-like | 242 134 | 27.6 % | 474 246 | 0.51 (the same: the test's mean temperature argument does not change the modelled air temperature) |
| Mars-like 0.006 atm | 2 002 | 0.2 % | 353 194 | 0.01 |
| Hot thick air 2 atm | 343 051 | 39.1 % | 565 338 | 0.61 |
| Airless | 0 | 0 | 823 991 | 0 |

Not absurd by the stated test: a turbine never beats solar by 3x, and the Earth-like capacity factor (27.6 %) is far above 5 %. A real 100 kW turbine at 7 m/s mean wind has a capacity factor of 34 % on the datasheet's own table, and the game reproduces that table within 5 %. Wind is worth building where air is thick and wind is steady and for the night, not for the energy per kg.

### Closing round (2026-11-25)

- **Forecast planning has no effect, by construction.** Our forecast is persistence of an AR process (today's anomaly times rho^k), so a storm is only seen on the day it comes; the 84th percentile bound rarely reaches the storm threshold ahead of time. Accepted as honest; no better forecaster is planned.
- **KI-47 (cold Earth-like temperature).** NASA T2M is now moved by a uniform offset to the planet's own mean (an assumption). Cold Earth-like (-25 C): the turbine row is now 277 547 kWh a year, capacity factor 31.7 % (was 27.6 %, the same as Earth: the temperature was ignored), turbine / solar 0.50. The cold Earth-like 60 N winter campaign loses 0 robots; the planner refuses the direct haul (hauled 0). Clouds are untouched (tested).
- **Dust sizing advisor.** Estimated (marked as such), shown in the Power window and in the dust WATCH entries. A brownout test through a seeded global storm is not possible in this model: the colony's demand grows toward its Kardashev target and the colony browns out long before any storm, so the test checks the advice's bookkeeping instead.

## 2026-11-25: robot wrecks and storage chemistry

**Chemistry, two game years, 1000 kg of each in an open pile on an inland 45 N tile** (sodium and lithium 100 kg in an open wreck pile, the one place they can lie unsealed; percent lost, and percent left for the metals):

| Planet type | Iron lost | Copper, aluminium, rock lost | Water ice lost | Salt lost | Sodium left | Lithium left |
| --- | --- | --- | --- | --- | --- | --- |
| Earth-like 1 atm | 3.1 % | 0 | 100 % (melts, runs off) | 35 % (brine) | 0 % | 0 % |
| Cold Earth-like | 0 | 0 | 0.1 % | 35 % | 0.2 % | 29 % |
| Mars-like 0.006 atm | 0 | 0 | 18 % (sublimates) | 0 | 99.8 % | 100 % |
| Hot thick air 2 atm | 0 | 0 | 100 % (melts) | 0 | 0 % | 0 % |
| Airless | 0 | 0 | 100 % (sublimates, heat-limited) | 0 | 100 % | 100 % |

The environment ledger closes to under 1e-6 kg in every run. Against the absurd list: iron lost on Earth-like is 3.1 % in 2 years inland (1.5 % a year; a coast or very damp tile loses about a tenth), under 10 %; sodium does not survive open humid air; ice on Mars does sublimate when warm (18 % in two years); a wreck never holds more than the robot's bill (a General robot's bill is 642 kg; a cold wreck holds 642 kg, a wreck at 700 or 1600 C holds the same 642 kg as slag and parts, above 2862 C nothing). Caveats: the lander and any store with a seal are inert in these runs by rule, so the losses are the open-pile worst case; the rates for sodium, lithium, salt brine and the 0.05 m2/kg iron surface are game rules or assumptions (TBD); there is no iron smelter in the game yet, so rust cannot go back as ore.

### Sublimation, cited model (2026-11-25)

The earlier damping was replaced. Under air, sublimation follows Ingersoll (1970, Science 168): free convection of the lighter vapour layer plus diffusion, E = 0.17 d(rho_v) D (g d(rho)/rho / nu^2)^(1/3), checked against Mars chamber rates by Chittenden et al. 2008 (Icarus); in a vacuum it is Hertz-Knudsen; both are capped by the heat the surface can take in (200 W/m2). At Phoenix conditions (800 Pa CO2, g 3.71) the model gives 0.06 mm of ice a sol at -45 C, 0.25 mm at -35 C, 1 mm at -25 C, 3.4 mm at -15 C and 6.8 mm (heat-limited) at 0 C: millimetres per sol at the daytime temperatures of sunlit ice, consistent with the Phoenix trench chunks vanishing in about 4 sols (Smith et al. 2009, Science 325), and negligible at the night temperatures.

| Planet type | Ice lost in 2 years (open pile, 45 N tile) |
| --- | --- |
| Earth-like 1 atm | 100 % (it melts and runs off) |
| Cold Earth-like (-25 C mean) | 4.2 % |
| Mars-like 0.006 atm | 52 % (was 18 % with the damping) |
| Hot thick air 2 atm | 100 % (melts) |
| Airless, warm (-50 C = 223 K) | 100 % (sublimates, heat-limited) |
| Airless, cold (-153 C = 120 K) | 0 % (it keeps its ice) |

## 2026-11-25: robot rescue (R1), field campaign

One robot forced low (25 % of what its cold battery can hold: it cannot get home) 1 or 2 tiles from the lander in the worst season, 3 weather seeds, 72 hours; the balance report is `RescueBalanceTests` (run by hand). A tile is 4 hours of driving here, so a helper at the lander is 4 h from the nearest tile.

| Scenario | Distance | Rescues requested / succeeded (planner's pick) | Method | Energy | Rescuers lost | Robots lost, no rescue (baseline) | Robots lost, with rescue |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Earth-like 60 N winter | 1 tile | 2 of 3 runs / 1 | jump | 447 Wh | 0 | 5 | 5 |
| Earth-like 60 N winter | 2 tiles | 1 / 0 (refused: the helper cannot come back) | tow tried | 204 Wh | 0 | 2 | 2 |
| Mars southern winter | 1 and 2 tiles | 0 / 0: the stranded robot has under an hour in the cold and the helper is 4 h away | none | 0 | 0 | 3 | 3 |

What it says: the rescue never kills the rescuer (the helper keeps 1.6 times its way home and the transfer stops when it would go below it; an earlier version with a thinner margin lost the helper too, found by this run), never makes the losses worse than no rescue, and costs 200 to 450 Wh against a robot bill of 642 kg. It is not a miracle: on Mars in winter a robot that runs dry has under an hour, and in 60 N winter a robot two tiles out is out of reach of a robot with a 2 kWh battery; the log says so ("no robot can reach tile X before it freezes in N h") and the player is told to build a charger or depot nearer. A tow is dearer than a jump (the stranded robot is 1025 kg of cargo) and the stranded robot must live to the shelter, so the planner picks the jump when the deadline is short. The baseline losses (5 of 9 robots in 60 N winter) are not from the rescue: the same robots die without it.

Also in this round: telemetry records (robots' charge and condition, the grid battery, the power made, each turbine) cost 2720 records and 0.024 ms per tick over two years; task priorities (high, normal, low) already existed per robot and group, so R3 only records that computing priorities wait on the ColonyNetwork.

### Hibernation and cold soak replace the one-hour timer (S1, 2026-11-25)

A robot with an empty battery outside shelter hibernates; its body follows the air with tau = m cp / G = 375 kJ/K / 2 W/K = **52 hours** (642 kg at a mass-weighted 0.58 kJ/kg K) and it is destroyed only when its body leaves the storage range, -40 to +60 C (electronics -55 to +125 C, LFP cell -40 to +60 C; the narrower). On a -59 C Mars night an empty robot takes about 57 hours from a warm start to reach -40 C; in the rescue runs the planner's deadline was 19 to 21 hours. The destruction cause is cold soak or heat soak. The earlier rescue table is replaced (3 seeds, 72 h, robot forced low or empty):

| Scenario | Distance | Rescues requested / succeeded (planner's pick) | Method | Energy | Robots lost with rescue | Robots lost, no rescue |
| --- | --- | --- | --- | --- | --- | --- |
| Earth-like 60 N winter | 1 tile | 5 / 3 | tow | 612 Wh | 0 | 0 |
| Earth-like 60 N winter | 2 tiles | 2 / 1 | tow | 204 Wh | 0 | 0 |
| Mars southern winter | 1 and 2 tiles | 0 / 0: the helper cannot afford it (cold batteries lock a third of their capacity: the jump needs 2 to 3 kWh, the helper has 1) | none | 0 | 0 | 0 |
| Earth-like 45 N summer, truly empty | 1 and 2 tiles | 0 / 0: same reason (4 h away, 411 Wh to spare of 1129 needed) | none | 0 | 0 | 0 |

Robots lost fell from 5 and 3 to 0 in every row: in 72 hours nothing reaches its storage limit, and the soaking robots are still alive when the run ends (the Play run with no helper at all lost them after about 57 hours on Mars). The planner no longer refuses for lack of time on Mars; it refuses for lack of energy and says so with the numbers, and gives the S3 advice (a charging station on the tile halfway). A rescue costs 200 to 600 Wh. The field campaigns (haulers with the KI-46 rule) never strand a robot, so they are identical with and without rescue: 0 robots lost in all of them.

## Deposit depletion by planet type (B4, 2026-11-25)

Two-year BalanceBot run (`DepletionByPlanetType`, explicit), a scripted colony that mines rock, iron, copper and lithium. Reported, not tuned.

| Planet | Deposits used up | Rock moved | Tailings | Mining energy | Generated | Share |
| --- | --- | --- | --- | --- | --- | --- |
| Earth-like | 0 | 3 735 t | 1 657 t | 4.1 MWh | 33 945 MWh | 0.0 % |
| Mars-like (cold, far) | 0 | 35 t | 3 t | 0.1 MWh | 22 705 MWh | 0.0 % |
| Hot (close) | 0 | 3 597 t | 1 657 t | 3.9 MWh | 48 066 MWh | 0.0 % |

Nothing runs out in two years, and mining takes under 0.1 % of generation: neither "absurd" threshold is near. Mining power (the robot mine power) is tiny next to the panel fields, so the energy cost of poor ore is not a constraint yet; the deposits are what limits a long game. The scripted bot never reaches a milestone (it does not research), so the "ran out before milestone 2" test is checked by its stock never reaching zero. On Mars the cold range keeps robots near the base, so almost nothing is mined: a travel and charging limit, not a deposit limit.

## Comminution energy and the progression bot (2026-11-25)

Crushing and grinding now costs energy by Bond's law (copper at 0.5 % ore: about 2.6 MWh per tonne of copper). Re-run of the two-year table: Earth-like 25 MWh of mining energy (21 MWh crushing) against 33 945 MWh generated = 0.1 %; Mars-like 0.1 MWh; Hot 25 MWh of 48 066 MWh = 0.1 %. Not absurd, because the scripted colony mines little copper (it stops at 1 500 kg).

The progression bot (`ProgressionReachesMilestoneTwo`, Explicit) does **not** reach milestone 1 on either world in two years. First blockers found, in the order they bite (none fixed by loosening physics):
1. Chargers on the landing tile are fed by the lander RTGs only (about 440 W in all, about 90 W per robot), so robots that dock there spend almost all their time charging. Chargers on other tiles are grid-fed, but robots prefer the nearer RTG dock.
2. The starting 144 kg of copper is the only copper until a copper mine runs, and a charger costs 12 kg of it: panels, batteries and robots ordered first leave none for the forward chargers that make the copper mine reachable (task state: "too far: no robot can drive there and back to a charger").
3. A forward charger (Build task) can itself be "too far" when placed more than a robot's round trip from an existing charger.
4. Mars-like (-60 C): two of the three starting robots cold-soaked on a neighbouring tile by day 20 with an empty battery; no robots left, so nothing is ever mined.
These may be bot-order flaws or design gaps; the bot has not found a build order that gets past 1.

## Progression bot after the load order, islands and the cold trip budget (2026-11-25)

Changes: load order (baseline, robots below 20 %, other charging, construction, growth; shed from the bottom), island grids (a wired source plus chargers off the lander grid), KI-46 for every outdoor task counting the heater and the cold-locked battery (found by tracing the Mars losses: a warm battery that cools outdoors loses about 750 Wh of usable energy, and the 4-hour leg to tile 483 was approved on the warm numbers), the 20 % return reserve counting that lock.

Result: Mars-like keeps its robots (5 at the end, 1 286 t of rock mined) where all were lost by day 5 before. Neither world reaches milestone 1 in two years. Next blocker, both worlds: "Build@496 / Mine@496: too far: no robot can drive there and back to a charger": the forward charger toward the copper is itself beyond a round trip. The leapfrog outpost (a one-way trip for a full kit) is not built yet. Iron cell in Play: not a leak: a batch waits in the cell while the grid browns out (a unit test now proves the rust stays in the cell and is all accounted for).

## Progression bot with the real defaults and leapfrog outposts (2026-11-25)

The bot now plays the new-game defaults (wired grid, logistics, nothing wired for it). Findings in order:
1. A power line costs 112.5 kg of copper a tile (the starting stock is 144 kg), so any cabled charger or panel field away from the lander is out of reach until copper is mined. Island outposts (a panel costs 11.5 kg of copper, a station 20) avoid it.
2. With outposts built toward the ore, Viridia mines copper (1 500 kg in stock by day 110) with no blockers listed. Crushing (Bond) then takes 5 to 12 % of generation.
3. Viridia still reaches no milestone in two years: batteries need lithium (about 9 kg each), the lithium deposit (tile 484, two tiles out) shows "Travelling" for 700 days and nothing is mined, so the battery stays 22 MWh and the colony cannot grow past about 1 MW of demand.
4. Mars-like: the first outpost is refused ("its battery would run out 5 520 Wh short of finishing the build"): two panels and a station take about 8 kWh of build work at 200 W, 3.3 times a cold robot battery. Design gap: the build power, the kit size, or a robot that can charge from a panel before the station stands.
Not done: islands are lossless in the bot's runs only because the outposts are single tiles; line faults and ratings are not modelled on islands.

## Lithium, staged outposts (2026-11-25, later)

The Viridia "Travelling for 700 days" was a misreading: the robots worked at the lithium tile, but with logistics on, lithium is a sealed-store material and a tile with no sealed store takes no ore ("No room for lithium on tile N: build a sealed store there"; the work hours are still spent: KI-48). With a sealed store built at the mine, the bot reached milestone 1 on day 79 (M2 never; demand 8 MW). No robot travels continuously for more than about 60 hours over 60 days (a regression test pins it under 97 h).

The staged panel-first one-way check (panel built from the battery, trickle-charge from it, then the station and the rest, hour by hour) is stricter than the first version and finds no feasible outpost on either world: with the kit riding as cargo the outbound leg of one tile costs roughly twice the drive energy, so a full 2.4 kWh robot arrives with too little to build the first panel (Viridia, tiles 485/495/473/474 short by 276 to 973 Wh or stage 1 unfinished; Mars-like short by 0.8 to 2.6 kWh). With the earlier, looser check (build energy only) the bot built outposts and reached M1. Design gap for the director: robot battery vs kit mass (a Construction robot with a bigger battery, a second robot carrying the kit, or a smaller first stage).

## Small loads open the outposts (2026-11-26)

The quarter-load floor on hauls is lifted: a load the battery cannot carry is split to the largest load that fits, down to 5 kg (more trips are the cost). Kit hauls to a nearer tile now work (tile 473: 155 kg trips, staged via 473 for 485). Result with the strict staged one-way check:
- Viridia: milestone 1 on day 90. At two years: demand 12.6 MW, day-average power 20.9 MW (M2 needs 100 MW), battery 242 MWh, 16 robots, Fe 20 t, Cu 1 500 kg, Li 1 500 kg, no queue and no shortfall. The bot stops growing: it only builds panels on powered tiles, and a cable costs 112 kg of copper a tile.
- Mars-like: no milestone. Every outpost candidate is out of reach even for an empty robot (a 5 kg load): round trips of 2.3 to 4.0 kWh against about 1.9 kWh of battery reach, of which 1.0 to 1.8 kWh is the heater. One robot was lost to cold at day 272.

## One lumped body (2026-11-26)

The three thermal models (heater by air temperature, the battery's own 1 h time constant, the 52 h hibernation body) are replaced by one lump: C dT/dt = -G (T - T_air) + P_internal + P_heater, the battery shares the body temperature, the heater runs only when the body would pass its hold limit and then draws exactly what holds it (G (limit - air) - internal heat), shelter is a heated bay, hibernation is the empty-battery case. Internal heat is 30 W of electronics plus 15 % of drive and work power (assumptions, TBD; motor and drive efficiency about 85 %). Trip planning (the leg budget per leg with the body temperature on it, KI-46 range checks, hauls, the staged outpost check) uses the same model; rescue and warnings use the steady-state heater.

| | before | after |
|---|---|---|
| Viridia milestone 1 | day 90 | day 54 (60 after the bot fix below) |
| Mars-like robots lost in two years | one (day 272) | none |
| Mars-like rock moved / generation | 1 027 t / 5 667 MWh | 25 439 t / 22 177 MWh |
| Mars-like milestone 1 | never | never (see below) |

Fixed on the way (with tests): a haul planned in a warm hour that no longer fitted stayed blocked forever (it is now cut to what fits), and the bot's own home stock targets reserved all the copper, so cable sites at other tiles never got any.

Viridia, five game years: milestone 1 on day 60, then 37 MW day-average power from about day 250 to day 1 826 (504 panels, 12 powered tiles, battery 402 MWh); milestone 2 needs 100 MW. The limit is copper: stock 0 kg, the copper mine (tile 496) is out of reach again, so 19 sites wait. The 112 kg per tile of cable is not the limit; copper income is.

Mars-like, two years: no milestone 1 (0.59 MW day-average against 4.3 MW). Copper 135 kg at landing is gone by day 30 (home charger, first panels, outposts); the second outpost (tile 485) is 16 kg of copper short, the copper tile (496) stays out of reach, and 20 t of lithium was mined into the sealed store at tile 484 with no haul home (crushing took 32 % of generation for nothing).

## Stuck robots, lander aluminium, the ore ledger (2026-11-26)

Two stuck-robot bugs found by the five-year bot, both fixed with tests: (1) a rescue helper was sent to the shelter every step by the rescue code and called off to charge by the upkeep every 4 h (the charger gave it nothing), so the order never ended: orders now end after 72 h with a back-off; (2) a robot with a fraction of a watt-hour (or none) set out for the workshop or sat on the road to a charger and was not counted as stranded (the test was an exactly empty battery): the stranded test is now 0.2 % of capacity, and a robot goes for maintenance only if its battery can drive there.

The lander now brings 100 kg of aluminium ([rule] TBD; old saves are not granted any), so the aluminium stand-in works from day 0 on every planet.

| two game years | before | after |
|---|---|---|
| Viridia milestone 1 | day 92 | day 82 |
| Mars-like milestone 1 | never | day 63 (day-average 16.0 MW at the end; milestone 2 needs 43.1 MW) |
| Mars-like crushing energy | 7 164 MWh (26 % of generation) | 45 MWh (0.0 %) |

Where the Mars crushing went (ledger, before the bot rule): lithium at tile 484, 2.72 GWh for 21.7 t mined, of which 20 t sat in the sealed store at the mine and only 1.5 t reached the base (hauls from 484 carry little); copper at tile 496, 17.8 MWh for 2.9 t. So the waste was lithium mined into a full store faster than hauls could bring it home; the bot now stops mining an ore whose pile at the mine tile passes 2 t.

## Haul payload and the Viridia plateau (2026-11-26, later)

The haul report now shows the longest leg against the battery budget. Finding: the best payload per trip from the copper mine (tile 496) to the base is the full 490 kg, so the longest leg is not what keeps loads small (the bot's rule to split the longest leg when the payload is under 100 kg never fires). The 11-12 kg hauls are sized by demand: each waiting site asks for its own few kilograms and the planner makes one small haul per demand (at most 4 at a time). Viridia over five years: milestone 1 on day 82, then a plateau at 34.7 MW day-average power (milestone 2: 100 MW) with 19 sites waiting, copper stock 0 and 2 t of copper piled at the mine. Two bot findings: a copper target at the base reserves the stock the kits need (a target of 200 kg starved the first outpost, the colony never started), and with no target nothing brings the mined copper home except site hauls. A mine whose store is full now pauses (no robot hours; log "Store full at tile N: waiting for hauls."). Mars-like, two years: milestone 1 on day 63 as before; day-average power 16.0 MW against 43.1 MW for milestone 2, copper mining 0.5 kg a day (tile 496 is out of reach of the haul chain).

## KI-46 at dispatch, and the reservation order (2026-11-26, later)

Cause of the Mars R2 and R3 deaths (traced hour by hour): a haul was dispatched to a robot on whatever charge it had. The plan checked a round trip against the battery's per-leg budget, but the dispatch checked only the way to the pickup, not the whole first segment (empty leg to the pickup, loaded leg to the next charger, or to the drop and the way back when there is none). Robots left the base at about 40 % charge, reached the outpost at tile 473 with 460 Wh, and died on the empty leg to the charger 8 h away (cold-soaked at -69 C). The rule now: at dispatch a haul needs 1.1 times the energy of that segment above the 20 % reserve, at the robot's present charge and the body temperature on the way, and a robot that is short of it charges for the haul (even below the usual 80 % of capacity). With no charger anywhere the old rule stands. Together with the two-phase reservation (sites and plant inputs first, stock targets are buffers):

| two game years | before | after |
|---|---|---|
| Viridia milestone 1 | day 82 | day 52 |
| Mars-like milestone 1 | day 63 | day 98 (no robot lost; day-average power 12.9 MW against 43.1 MW for milestone 2) |

## Mines push their output; the copper bootstrap is the limit (2026-11-26, later)

A mine's store at least one full load (or any waiting demand at the base) now gets a haul home even with no stock target (one at a time per mine and ore); many sites at one destination were already served by one demand per destination (a test pins at most 4 hauls, with loads up to the payload). Two years: Viridia milestone 1 day 54, Mars-like day 96 (no loss), day-average power 12.6 MW against 43.1 MW for milestone 2. Viridia five years: milestone 1 day 54, then 14.1 MW day-average power (milestone 2: 100 MW) with copper stock 0 and the copper mine (tile 496) out of the haul chain's reach: the chain stops at tile 485 because each outpost needs 43 kg of copper and the starting copper is spent on home panels first. Copper arriving: 0.1 kg a day. Lithium is no longer the issue (3.3 t at the base).

## Bisect of the five-year Viridia regression (2026-11-26)

Five-year Viridia, same bot per commit: cc613ed 34.65 MW and 127 panels; 15d47bc (#230) 14.26 MW and 30 panels; db7973f (#231) 14.05 MW and 37 panels; db7973f with mine pushes off 14.26 MW and 30 panels (so the pushes are not the cause). Variants of #230: dispatch check off 35.79 MW and 409 panels; old charge trigger no change; old bot stock targets 12.51 MW and 27 panels (not the cause); dispatch margin 1.0 instead of 1.1: 38.61 MW and 236 panels. Cause: the dispatch rule asked 1.1 times the segment energy above the 20 % reserve, while the plan's leg budget already keeps the reserve (0.6 of capacity); robots had to charge to about 88 % before every far haul, which is above the normal 80 % stop, so hauls and kits were served far less often. Margin 1.0 keeps the Mars protection (a robot at 40 % cannot take a segment of 861 Wh above its reserve) and restores the economy.

Mars-like with a two-panel outpost kit is slow because the kit is 2.1 t of rock, 357 kg of iron and 43 kg of copper at 85 to 105 kg a trip in the cold (25 to 30 trips of 16 h); a one-panel kit on cold worlds halves it.

The 12 kg copper loads: not a planner bug. Demand at the base for copper (about 69 kg for six waiting panels) is one demand, but each haul takes what the source holds, and the copper pile at the outpost arrives at 0.1 to 0.7 kg a day from the one mine that is partly out of the chain's reach; the loads are the trickle.

## 2026-11-27: generation does not scale with panels (lines) and planner stale orders (open)

- **Line ratings.** Plain line = 33 kV x 600 A = about 20 MW (PlanetSimulation.PhysicalFlow.cs:19-28). Viridia year 5, peak: 62-panel run expects 114 MW, delivers 68 MW (12.7 MW too thin); 410-panel run expects 667 MW, delivers 78.8 MW (527 MW too thin). High-voltage lines (500 kV, 3000 A) open at milestone 1; the bot now upgrades thin lines (BalanceBot.UpgradeThinLines).
- **Stale haul orders (OPEN, planner bug).** On Viridia the sites on tile 472 (panels, battery, the high-voltage line) never got copper although the base held 816 kg: the planner had ordered copper/rock for them from the mine at tile 496 (when the base had none); nobody takes those 26 h hauls, and they count as "in flight" for ever (HaulBook.InFlightTo), so no order is made from the base. Evidence: ViridiaHvShort log (ALL HAULS list of 496>472 orders, payload base->site 490 kg).
- **Fix tried, not merged.** Planning again an order nobody took for a day: Viridia 140 d gets the high-voltage line built, M1 day 44 (was 51), peak solar 95 MW (was 70), generation 32.7 MW (was 26.9). But Mars M1 day 79-102 (was 38). A narrower version (only when a nearer depot holds the stock) gave day 79; not counting stale orders as in-flight gave no milestone in 200 days. Source choice by cost per kg was harmless. Needs a design decision: what should an unassigned haul do on a cold world.

## 2026-11-27: stale haul orders fixed by "no hauler could start it for 24 h" ([rule] TBD)

- **Rule.** A haul order counts as supply on its way (HaulBook.InFlightTo) when a robot has it, or when some hauler could start it within the last 24 h (not blocked, and the KI-46 first segment fits a full battery). After 24 h in a row of "no hauler could start it" the order is kept but stops counting; when a delivery to the same tile and material arrives, such stale orders give up the delivered kg. The 24 h is [rule] TBD. Orders are never dropped and re-made.
- **Why not stricter.** Counting a blocked or unreachable order as not on the way at once, or dropping it, made Mars plan duplicate 85 kg hauls during cold-night blocks: order ids +35 %, rock moved 211 t instead of 2561 t in 60 d, 3 panels, no milestone 1. Waiting a day lets night-blocked orders keep counting.
- **Effect.** Mars 60 d milestone 1 stays day 38. Viridia 140 d: panels 62 to 132, peak solar 68 to 176 MW, 2 high-voltage lines built, milestone 1 day 53 instead of 51 (Cube accepted: threshold noise, same run until day 48, used power 9.4-9.7 MW against a ~10 MW threshold). A 96 h window keeps day 51 but Viridia does not scale (55 panels).

## 2026-11-27: Mars cap = copper reach; bot dawn-battery rule ([rule] TBD)

- **Mars on main, 5 years** (bot yearly table, KA_YEARLY / MarsFiveYears): 34 panels built every year, 8 ordered never built, 0 high-voltage lines; generation 9.6-11 MW, used 8.1-9.1 MW, battery at dawn 5-11 % of 162 MWh; copper and aluminium stock 0 in all five years, rock 4,200 t, iron 20 t. Robot time: charging 62-69 %, rock mining 16-18 %, hauling 12-16 %, idle 3-5 %, copper mining 0 %. The copper mine (tile 496) task reads "too far: no robot can drive there and back to a charger" in every sample of years 2-5; 574 kg of copper mined in five years. The outpost chain toward it is refused by the energy check (26 h, 2164 Wh round trip). Cap: cold-battery reach to copper (physics), so panels (which need copper) stop. The only existing-system workaround, aluminium for copper, needs the alumina and electrolysis plants (industry): needs the user's decision.
- **Demand ramp is not a bug.** ColonyDemand cuts back on every brownout and grows only after 24 h without one; an empty battery at dawn browns the colony out each night, which holds demand under its target.
- **Bot rule (not game balance).** Dawn battery below 20 % for 3 days while power is curtailed: order batteries for one night of shortfall (demand x half a day less what the battery held at dusk), at most 10 per order. Mars 5 y: panels 34 to 68, generation 10 to 18-19 MW, used power 9 to 16-17 MW, battery at dawn 5 % to 45-55 % (882 MWh). Viridia 5 y: used power 105 to 139 MW, generation 134 to 173 MW, battery 1822 to 2402 MWh, curtailed 12.6 to 19.4 MW, dawn still 1 %; milestone 1 day 53, milestone 2 day 261.

## 2026-11-28: bot builds the aluminium chain when copper is out of reach (bot behaviour, no balance change)

- **Rule (bot, [rule] TBD 10 days).** When every copper mining task has said "too far" for 10 days, the bot builds an alumina plant and an electrolyser next to the base workshop (up to four pairs, one more every 20 days while aluminium stock is under 200 kg) and sets auto-refining (alumina from rock, aluminium 400 kg). The existing stand-in chooser then spends aluminium for copper (0.494 kg per kg, StandIns.cs). Every bill with copper takes the stand-in, panels included (it is applied in StartSite for any bill). On a cold world (the bot's own test, air below 0 C) it keeps 8 slots touching the workshop free for the modules; on a warm one it does not (reserving them on Viridia moved milestone 1 from day 53 to day 71, so the rule is cold-world only; Viridia is unchanged: milestone 1 day 53, milestone 2 day 261, used power 138.6 MW, rule never fired).
- **Mars 5 y before (dawn rule only)** panels 68, used power 16-17 MW; **after** panels 252, generation 30 MW, used power 28.8 MW (year 5), battery at dawn 20-28 %, 3 HV lines, milestone 1 day 38, milestone 2 never (needs 43.1 MW). Rule fired day 46: 4 alumina plants, 3 electrolysers, 2000 kg aluminium made, plant power 5 kW mean while running (59 % of the time in year 1, 2 % after: the 400 kg stock target was met).
- **Next caps on Mars.** (1) Lines too thin: peak 283 MW expected, 88 MW delivered, 161 MW lost, 3 HV lines built, a fourth refused ("Neither tile has a free slot for the wire's post": the tiles are full of panels). (2) Robots charge 65-76 % of their hours (10 robots) and copper mining stays "too far". (3) Aluminium stock is capped by the 400 kg target, not by the plants.

## 2026-11-28: milestone 2 on both worlds (bot, five game years)

- **High-voltage post room.** The refusal now reads "No room for the high-voltage wire's post: free one slot on tile H (or tile O)." and the lines-too-thin warning adds "(free one slot there first)" when the named tile has no free slot. The bot, when refused for room, takes down exactly one panel on the more loaded tile (all its panels share one orientation, so the last placed is as good as any) and places the post the next day. A second bot rule, "keep one free slot on each trunk tile after milestone 1", was tried and left off: on Viridia it cut year-5 used power from 138.6 to 112.9 MW (layout chaos; milestone 2 day 255).
- **Mars, 5 years (bot):** milestone 1 day 38, **milestone 2 day 507**; panels 288, 7 high-voltage lines, generation 85-98 MW, used power 81-87 MW (year 3-5), battery at dawn 11-15 % of 1682 MWh. 2 panels taken down for posts.
- **Viridia, 5 years (bot):** unchanged: milestone 1 day 53, **milestone 2 day 261**, used power 138.6 MW.
- **Charging split (Mars, year 1, 5 robots):** taking power 35 %, waiting without power 10 % (8 % outdoors), warming the battery about 0 %, hauling 34 %. So the 62-76 % "charging" seen before was mostly real charging, queueing is about a tenth of robot time, and the heater-while-parked share is not measurable (warming 0 %). From year 2 on (8 robots) hauling is 74-78 % and charging 5-10 %: the charging cap is gone once the colony has more robots and chargers (4 stations, 4 tiles with bays).
- **Next cap on both worlds** is hauling time (Mars 74-78 % of robot hours) and used power against the 43.1 MW target is no longer the limit.

### [rule] TBD added in PRs 224-now (for the user to review)

| Value | Where | Why |
| --- | --- | --- |
| Thermal constants: body loss conductance, insulation share, avionics heat, drive heat share, heater limits | `Simulation/Robots/RobotThermal.cs` lines 160-175 | One lumped thermal body (PR 224); every figure marked [rule] TBD |
| Stranded below 0.2 % of capacity (about 5 Wh) | `Simulation/Robots/RobotUpkeep.cs:42` | A robot with nearly no charge cannot drive |
| Rescue ends after 72 h | `Game/PlanetSimulation.Rescue.cs:165` | A helper called off to charge was re-sent for ever (a tow stuck 750 days in the five-year bot) |
| Lander brings 100 kg aluminium | `Resources/BuildCosts.cs:179` | The aluminium stand-in works from day 0 on every planet; the plants cost more copper than they save at first |
| Haul dispatch margin 1.0 | `Robots/Workforce.cs:1136` | The leg budget already keeps the 20 % reserve; 1.1 cut Viridia year-5 power from 38.6 to 14.3 MW |
| Smallest haul load 5 kg | `Game/PlanetSimulation.HaulCosts.cs:128` | Largest load that fits, down to 5 kg (PR 224 floor lifted) |
| Lines too thin warning above 5 % of generation, day window | `Game/PlanetSimulation.cs:253` | Names a thin trunk only when it really loses power |
| Stale haul order after 24 h with no hauler able to start it | `Game/PlanetSimulation.Hauls.cs:218` | A far order nobody could take starved a site; Mars needs night-blocked orders to keep counting |
| Bot: dawn battery under 20 % for 3 days with curtailment orders batteries (at most 10, one night of shortfall) | `Tests/EditMode/Game/BalanceBot.cs:132, :244` | The colony browned out each night on an empty battery and demand never grew |
| Bot: payload under 100 kg splits the haul route with an outpost | `Tests/EditMode/Game/BalanceBot.cs:357` | Mines must send useful loads home |
| Bot: aluminium chain after 10 days of "too far" copper tasks, 8 cold-world slots kept, up to 4 pairs, 400 kg target | `Tests/EditMode/Game/BalanceBot.cs:218, :301-308` | Copper ore unreachable on cold worlds; aluminium stand-in covers copper |

### 2026-11-28: dust loads (haul fix, [rule] TBD 5 kg)

A loaded haul with under 5 kg left (the target pile had no room) tied its robot up for years (eight robots, found by the ten-year Mars bot). It now goes back to its source and the order ends (`PlanetSimulation.Hauls.cs`, `HaulDustKg`). Five-year bot with only this change: Mars milestone 1 day 38, milestone 2 day 393 (was 507), Viridia milestone 1 day 53, milestone 2 day 251 (was 261); year-5 used power 49.7 and 98.9 MW (was 81.5 and 138.6): both runs end on a different stall plateau (see the milestone-3 section on the draft PR); merged on Cube's decision.

## 2026-11-29: debug speed tools (profile, fast-forward, stall detector)

- **Profile (Viridia, after milestone 2, `KA_PROFILE=1`, test `ViridiaTwoYears`):** 64-67 s of wall time per game year. Top parts of the step: PlanHauls 37 s (the mine-push loop alone 35 s: it worked out a payload for every depot every step), ServeIslands 9 s, StepKnowledge 5 s, Upkeep plan 0.8 s, CurrentMovement 0.7 s. Optimized the mine-push loop to work out the payload only for a mine that has ore to push: 44 s per game year (about 1.5 times faster), end state identical (730-day Viridia run: same milestone days and the same final-state line to the digit).
- **Debug fast-forward** (`DebugOptions.FastForward`, off by default, never saved; dev key F8 in the editor and development builds only; the bot reads `KA_FF=1`): steps up to 1 h instead of 0.25 h and the haul planner every 6 game hours. About 15 times faster (Viridia 963 game days in 1 min 45 s). It drifts: Viridia milestone 1 day 76 (normal 53), milestone 2 day 217 (251); Mars milestone 1 day 43 (38), milestone 2 never (393). Use it for stall hunting and diagnosis only, never for merge checks.
- **Stall detector** (`KA_STALLSTOP=1`): stops a run after two game years with no new panel and no rise in used power, and prints panels, queue, open hauls and robot states.

## 2026-11-29: lithium laydown, hair-short sites, robots moving toward far work

Found with the stall probe (`KA_PROBE=<day>`: site, building, reach and robot lines around that day). Fix 1 alone lost Viridia milestone 2 (it changed timing, not the cause); the cause was fix 3.

- **Hazardous laydown:** on a tile with no sealed store, lithium that met moist air (LiOH) used up the laydown room a battery site needed for lithium, so the site starved for good. Mass of a class no site on the tile still needs now adds to that room (`PlanetSimulation.Storage.cs`, `UnneededClassMassKg`).
- **Hair-short sites:** a site paid to 0.99999999999 of its bill sat in the queue for ever (0 % PowerLine sites; they count against the bot's queue gate of 3 + robots). A share within a billionth of 1 now counts as paid in full, and the work check looks at what is left of the bill (`Construction.cs`, `RobotsAtWork.cs CanAdvance`).
- **Moving toward far work through chargers:** robots only drove straight to a task. On Viridia the copper mine at tile 496 was beyond one charge from every charger, and only robots that happened to be near it worked it. After about day 120 all 16 robots stood at the base, every copper haul said "too far", and panels stopped at 107. Now an idle robot at a charger drives charger to charger toward such a task, charges at each stop, and takes the task once it is in range; one robot per far tile, planned hourly (`Workforce.cs PlanRelocations`).

| Value | Where | Why |
| --- | --- | --- |
| Paid-in-full tolerance 1e-9 of the bill | `Game/Construction.cs`, `Game/PlanetSimulation.RobotsAtWork.cs` | Rounding left sites a hair short for ever |
| A chain hop uses at most 85 % of a full charge (with the 20 % reserve) | `Robots/Workforce.cs` `MaxChainHopShare` | A longer hop trips the keep-enough-to-get-back rule halfway and turns the robot round |
| Charge before a hop: hop share + 15 %, at least the resume level, at most 99 % | `Robots/Workforce.cs` `PlanRelocations` | Stops plug-in/plug-out flicker near full |

Five-year bot with all three (merge check): Viridia milestone 1 day 53, milestone 2 day 258 (main 251; limit 288), 397 panels (107 with fix 1 alone); Mars milestone 1 day 38, milestone 2 day 375 (main 393), 217 panels; no deaths. The "ran out of iron or rock on day 42" line on Viridia is old (main and the ten-year run show it too).

## 2026-11-30: the bot spreads out (past the 12 nearest tiles)

Viridia stopped growing in year 2 at about 380 panels with 78 % of the robots idle: the bot put panels and batteries only on the 12 nearest tiles in reach, and its next power line went to the nearest open tile anywhere (tiles 10, 23, 163 and so on), often out of reach, so those lines sat at 0 %. Now (`KA_EXPAND`, on unless 0) panels and batteries go on every powered tile in reach, and the next line goes to the nearest open tile robots can work on, one line at a time.

Five-year bot: Viridia milestone 1 day 53, milestone 2 day 258 (unchanged), 1,023 panels (397 before), 323 MW used at year 5 (143), battery 6.8 GWh at 22 % at dawn (1 %); Mars unchanged (217 panels, milestone 2 day 375): Mars is held by copper and robot charging, not by tiles. No deaths.

Milestone 3 (1 GW day-average on Viridia) now needs about three times this: night storage on that scale is the next wall (LFP takes about 0.09 kg of lithium per kWh; Viridia mined about 5 t of lithium in five years).

## 2026-11-30: a robot "charging" at 0 Wh for four years; landing-tile charger cap removed

After the D6 dock split (PR 243) Viridia fell to 571 panels. The cause was not the dock: a robot set to charge at a station two tiles away lost its route, sat "charging" where it stood at 0 Wh for four years, and held the copper haul for the next power line, so no line was built after year 1. Now a robot charging for a charger on another tile with no route on the way leaves; an empty one is then stranded and rescued, or plugs in where it is (`RobotUpkeep.Plan`, test `RescueTests.ARobotChargingForAFarCharger_WithNoRouteAndNoCharge_PlugsInWhereItIs`).

The 500 W cap on landing-tile chargers also capped 5 kW stations built on the landing tile. It is removed: a charger charges at its own rate. A/B on Viridia with the fix (five years): cap removed milestone 1 day 42, milestone 2 day 219, 1,133 panels, 325.6 MW used at year 5; cap kept day 41 / day 246, 1,193 panels, 327.8 MW. No deaths in either, so the cap is neutral once the deadlock is gone. Mars with the fix and the cap removed (five years): milestone 1 day 29, milestone 2 day 240, 882 panels, 222.9 MW used, no deaths (before: 217 panels, milestone 2 day 375).

Correction to the note above: the robots mine only the on-site share of the cells (`BuildCosts.Battery` = cells x `OnSiteShare` 0.01), so one 20 MWh battery unit takes about 18 kg of lithium on site, and milestone 3 night storage on Viridia (about 16 GWh) about 14 t, not 1,400 t. Viridia's next wall is the grid: in the 2026-11-30 spread run 1,038 panels gave 926 MW of an expected 1,695 MW, with 473 MW lost to lines too thin and 197 MW to line loss.

## 2026-12-01: the simulation is about 11 times faster (same results)

A profile of a running ten-year Viridia bot (`dotnet-trace`) had three quarters of the step in `StagingStops`, rebuilt for every robot and haul order, each time scanning the build queue for every battery. Now the build queue answers `IsQueued` from a set, the stops and haul leg costs are worked out once per robot assignment, haul orders are found by id, and the grid flow keeps the factored conductance matrix of the network it is solving. The two-year Viridia bot is identical line for line and runs in 4.8 minutes instead of 53.9 (182 s instead of 2,262 s per game year after milestone 2).

## 2026-12-01: bot grid pacing (up to 6 HV lines in flight, links at 70 % of a plain line upgraded)

Bot-only change (BalanceBot, [rule] TBD: 6 HV lines in flight, 70 % of `LineCapacityPlainW`; `KA_GRID=0` turns it off). Five-year runs on main with PR 246 (no deaths in any):

| World | Baseline | Pacing only | Pacing + post room (1 free slot on wired tiles) |
| --- | --- | --- | --- |
| Viridia | M1 42, M2 219, 1,133 panels, 325.6 MW | M1 42, M2 221, 1,270 panels, 326.9 MW | M1 42, M2 239, 898 panels, 299.7 MW |
| Mars | M1 29, M2 240, 882 panels, 222.9 MW | M1 29, M2 237, 1,397 panels, 289.9 MW | M1 29, M2 253, 1,480 panels, 295.0 MW |

Pacing alone passes on both worlds. The post-room rule costs Viridia 20 % of its panels and delays M2, and gains Mars only 6 % panels, so it stays off (`KA_POST=1` turns it on). Side findings: Transport robots on Viridia gave 1,026 panels / 313 MW (below baseline), on Mars 1,473 panels / 297.8 MW, M2 240 (above); the 500 W dock cap back on Mars gave 576 panels / 150 MW, M2 216 (below the 882 baseline, so the cap stays removed).

### Bot Transport robots (2026-12-01) — not merged
- Main, same seed, 5 years: Viridia Transport on 861 panels / 297.6 MW used (years 3-5) vs off 1270 / 303.9 MW (68% panels, 98% MW); Mars on 1113 / 256.2 MW vs pacing-only 1397 / 289.9 MW. M1/M2 and deaths unchanged.
- Cause: 8 Transport robots take 28-32% of haul robot-hours and 8 robots' worth of copper, so panels lag and used MW does not rise. The earlier Mars gain (1473 vs 882 panels) was against an old base.
- Not merged 2026-12-01, cold-world-only dropped too; branch `feat/bot-transport` kept.

## 2026-12-24: advice-only Mars replay without Unity; thin lines and the forward sodium backlog

`tools/advice-replay` plays Mars by pressing only the NEXT STEP card, outside Unity (about 10 s a run). On main (`87034d7`) it reaches milestone 2 at 4,600 h with 25 h steps; the Unity replay r26 gave 4,692 h.

**One run is noise.** Changing only the hours between card presses (22 to 28 h, 18 values) moves milestone 2 on main from 2,888 h to never within 8,000 h. Compare medians and failures over several step lengths (`sweep.py`), not single replays. Earlier single-replay comparisons (r21 to r26) carry this uncertainty.

| Version | Median M2, 9 step lengths | Not reached by 8,000 h | Median M2, 9 fresh step lengths | Not reached |
| --- | --- | --- | --- | --- |
| main | 4,692 h | 3 of 9 | 4,604 h | 0 of 9 |
| Forward sodium backlog only | 4,182 h | 4 of 9 | - | - |
| Forward sodium backlog + thin-line step | 3,330 h | 0 of 9 | 3,322 h | 0 of 9 |

- **Dead end A (thin line):** the card kept asking for panels behind a full plain line (200+ panels, about 40 MW not getting through, used power stuck near 10.7 MW). `ThinLineStep` now asks for the high-voltage upgrade first, as the bot does.
- **Dead end B (one cell):** one electrolysis cell, no metal, a wire waiting for copper. The forward backlog asks for more cells before the metal is gone.
- **Copper survey while waiting:** runs that found the copper at tile 4242 finished sooner than runs that waited on aluminium at about 3 kg a day. The card now offers the survey while an aluminium batch runs. Over all 18 step lengths: median 2,995 h, range 2,507 to 3,493 h, none missed; waits with no button fell from about 32 % to 26 % of the cards.
- **Line for more cells waiting for copper:** the card said only "wait"; it now offers the copper step. Median 2,822 h over the 18 step lengths (2,507 to 3,248 h, none missed), 21 % of cards without a button.
- Tried and dropped: the copper step under "a sodium batch is running: wait". Median 2,844 h, mean 2,843 h against 2,854 h: no difference beyond noise.
- **Other landing sites** (six random legal ones, steps 23, 25 and 27 h, 8,000 h cap). All the tuning above was done at tile 4325, so this is the independent check:

| Landing tile | Latitude | main | All changes |
| --- | --- | --- | --- |
| 4613 | 24° | none, 7,650, none | 4,439, 4,550, 4,914 |
| 5643 | 5° | 5,888, 5,925, none | 4,393, 4,500, 4,050 |
| 2336 | -5° | 4,945, none, 5,697 | 4,600, 4,250, 3,969 |
| 324 | 0° | none, none, none | 4,209, 4,300, 4,239 |
| 1779 | 25° | 5,520, 7,700, none | 4,531, 5,175, 4,887 |
| 381 | 84° | none, none, none | none, none, none |

- Still open: the polar site never reaches milestone 2, and these sites take about 4,440 h (median of the first five) against 2,822 h at tile 4325.
- Not seen yet: the same changes played in Unity.

## 2026-12-31: why the polar Mars site is slow

Tile 381 (84 degrees) is landed on in polar night. In the replay with 25 h steps, milestone 1 came at 5,975 h (700 h at tile 1779). For about the first 3,875 h the sun never rose, and the card
asked for solar panels all that time. The card now says that the sun doesn't rise at this time of the year (UI-28). That corrects the advice, not the speed: milestone 1 is still at 5,975 h
and milestone 2 is still not reached by 8,000 h.

For about 1,575 h after the first sunrise the brownout goes on. Nothing ordered then is built, because the robot network is down in a brownout; the colony waits until its one panel makes
enough. The card's "Solar" button only opened the panel tool, so in the replay every press did nothing. It now picks a free spot, as the milestone card does. With only that change the card
ordered 44 panels, which filled the base and blocked everything after (milestone 1 not reached by 8,000 h), so it now stops once the panels on order cover the shortfall with a 30 % margin [rule].
Milestone 1 at the polar site: 5,950 h (5,975 h before), so this too corrects the advice rather than the speed.

Check at six other sites (tiles 1779, 2336, 2600, 324, 4613, 5643; steps 23, 25 and 27 h): all 18 runs reach milestone 2, as before; 13 at the same hour, 4 earlier (46 to 207 h), 1 later (161 h).

Decided on 2027-01-02: the landing panel warns and does not refuse (UI-31, last section).

## 2026-12-31: sites without copper, and a dead end without salt

Advice-only replays outside Unity (`tools/advice-replay`), hours to milestone 2, median of steps 23, 25 and 27 h. Where copper is out of reach the colony lives on aluminium, which comes from the same
cells as sodium. The sodium target only ever rose (to 1.4 t at some sites), so the cells kept making sodium the batteries no longer needed.

| Change | Six sites (1779, 2336, 2600, 324, 4613, 5643) | Tile 4325 (nine steps) |
| --- | --- | --- |
| Before | 4,424 | 2,900 |
| Sodium kept to what the batteries need | 4,313 | 2,900 |
| The same, plus standing aluminium orders from the start | 4,063 | 3,519 (worse) |
| The same, plus standing aluminium orders once the batteries have their sodium (kept) | 3,966 | 2,900 (same in all nine runs) |

Two sites not used while choosing the rule: 2442 went from 3,725 to 3,525 h, and 1374 from 4,500 to 3,969 h.

Dead end: at tile 2511 the likely salt is five chargers away, and the card said "Go to tile 2492" from hour 125 to 8,000 (milestone 1 never reached at any of the three steps). The card now offers sodium
from rock. Milestone 1 at 322 to 378 h and milestone 2 at 3,864, 4,400 and 4,185 h. Tiles 1779, 2336, 4613 and 4325 (step 25) are unchanged by this rule.

Sixteen more random landing tiles, one run each at step 25: all reach milestone 2, fifteen between 2,750 and 4,175 h. Tile 1714 takes 7,000 h: it has one cell until milestone 1 (1,775 h) and its nearest likely
copper is 15 tiles away. Tiles 789 and 426 start in a long polar night like tile 381 and do not reach milestone 2 by 8,000 h.

Played in Unity by cards only, on Mars's own map: tile 4613 reaches milestone 2 at 4,147 h, tile 2511 at 4,895 h.

## 2026-12-31: random maps, latitude, and brownouts between two looks at the card

Every new game rolls a random map, while the replays above all use Mars's own map (seed 1964534311). `tools/advice-replay` now takes `KA_SEED` and prints the site's latitude. In Play mode the dev driver
needs the planet's own map restored first, or a tile number is a different place.

36 random maps, one random legal tile each, one run at step 25, 8,000 h cap:

| Latitude | Sites | Reach milestone 2 | Hours |
| --- | --- | --- | --- |
| 0 to 39 degrees | 30 | 30 | 2,675 to 4,700 |
| 55 to 84 degrees | 6 | 1 (6,575 h) | - |

No site in this sample lies between 39 and 55 degrees (see the next section). At 58 and 62 degrees the colony passes 9 MW in summer and then falls to 5.3 and 2.4 MW in winter while its panels double, so more panels are not the answer there.

Tile 1714 on Mars's own map: a short brownout every night kept the demand at about 1.1 MW for 800 h, because the colony only grows after a full day without one, and the card asked for one more panel
again and again. It now asks for a battery yard (UI-30). Milestone 2 at steps 23, 25 and 27 h: 7,015, 7,000 and 5,049 h before, 5,244, 5,200 and 4,779 h after. The card came up on three of the 36 random
maps: one reached milestone 2 375 h sooner, and the other two did not change.

## 2026-12-31: how far from the equator a colony can live on the sun

Twelve more random maps with a site between 39 and 60 degrees, one run each at step 25, 8,000 h cap:

| Latitude | Milestone 1 | Milestone 2 |
| --- | --- | --- |
| 39 to 44 degrees (5 sites) | 350 to 1,525 h | 4,150 to 5,450 h |
| 48 to 53 degrees (5 sites) | 375 to 3,575 h | 4,875 to 7,100 h |
| 58 degrees (1 site) | 3,925 h | 7,750 h |
| 60 degrees (1 site) | 4,000 h | not reached |

The slowest sites are the ones that reach milestone 1 late (after 2,500 h). That fits a landing at the start of winter, but the season was not checked site by site.

No advice card can close the gap in a dark winter with what the game has. A 100 kW wind turbine in Mars's air (about 1.3 % of the density of its power curve) tops out near 1.3 kW, and a fission reactor makes
40 kW and opens only after milestone 2, which needs 12.2 MW (about 305 reactors).

Decided by the game director on 2027-01-02: the landing panel warns, without blocking, that a site has long dark winters (UI-31). The line hints at the latitude in words only; otherwise the latitude stays hidden
until it is measured (UI-11a). The limit, a noon sun below 10 degrees, starts at about 55 degrees on Mars. Of the 48 random sites above, the 40 nearer the equator than that all reach milestone 2, and two of the
eight beyond it do.

## 2027-01-02: the line to the second tile, and cells for aluminium

In the advice-only replays the first power line out of the base waited 1,500 to 2,500 h for metal at most sites. Two causes:

- A site switches from copper to aluminium only when the stock covers its whole bill. The line needs about 56 kg, a batch makes 20 kg, and the cards had already ordered several Workshops that each take about 20 kg,
  so the Workshops took every batch.
- The same electrolysis cells make sodium and aluminium, but the card that asks for more cells counted only the sodium.

UI-32 asks for the line first and counts the aluminium too. Hours to milestone 2, one replay per row of the sample, old cards against new:

| Sample | Old median | New median | Faster / slower |
| --- | --- | --- | --- |
| 8 maps the change was tuned on, step 25 | 3,925 | 3,575 | 8 / 0 |
| the same 8 maps, steps 24 and 26 | 3,794 | 3,396 | 13 / 2 |
| 13 other maps, step 25 | 4,475 | 3,925 | 9 / 3 |
| 18 other maps, step 25 (two polar sites never arrive) | 3,950 | 3,663 | 13 / 3 |

Neither half is enough alone on the 8 maps: the line alone gives 3 faster and 1 slower, the aluminium count alone 1 faster and 3 slower. A limit of 30 days instead of 60 did no better.

On Mars's own map the gain is small: 4613, 2511, 1714 and 4325 at steps 24, 25 and 26 give 6 runs faster, 1 slower and 5 unchanged.

Tried and dropped: setting the standing aluminium order (UI-29) before the batteries have all their sodium. On the 8 maps, as soon as one yard's sodium is in stock: 2 faster, 6 slower; from three cells on: 3 faster,
4 slower. The sodium stays first.

In Unity by cards alone on Mars's own map: 4613 reaches milestone 2 at 4,221 h (4,147 h before), 1714 at 4,647 h (4,678 h) and 2511 at 4,492 h (4,895 h). The new cards never appeared at 2511, so that difference
is noise, and these single runs do not show a gain by themselves; the replay medians above do.

## 2027-01-02: alumina in stock while the cells make sodium

The alumina plant stood idle between single ordered batches until the batteries had their sodium, though it shares nothing with the cells. UI-33 sets its standing order at once. On the 16 maps used to choose it:
9 faster, 3 slower, median 3,750 to 3,613 h. On 16 maps not used for that, at steps 25 and 24 (32 pairs): 16 faster, 7 slower, 60 h faster on average (standard error 25 h), and 23 presses of the aluminium
and alumina buttons instead of 30. Twice the amount (160 kg per plant) did no better.

## 2027-01-02: four ideas that did not hold up, and one dead-end button

Measured with the advice-only replays as pairs (same map, same step) against the cards with UI-33. Negative is faster.

| Idea | Result |
| --- | --- |
| Ask for more cells at a 40-day backlog instead of 60 | 2 faster, 10 slower of 16 |
| Allow up to 9 extra cells instead of 6, or keep counting the aluminium once the base is full | no run changed |
| No Workshop at all while the first line waits for its metal | 4 faster, 8 slower of 16: those Workshops earn their metal back |
| Before milestone 1, stop adding panels once they suffice and start the cells for milestone 2 | -103 h (standard error 45) on the 16 maps used to choose the limits, but -12 h (37) on 16 others, and milestone 1 came later in two runs there |

The last one shows why a change picked from several variants needs maps that had no part in the choice. What prompted it is real: before milestone 1 the card asks for one more panel at every look, so a colony that
needs about 5 panels builds 9 to 16. They are used later, so it costs little.

UI-34 removes a button that led nowhere: while aluminium was on its way, the copper step offered "Go to tile N", the first of up to 17 chargers toward a likely copper tile.

## 2027-01-02: following the cards from milestone 2 toward milestone 3

Six Mars maps, advice-only replay at 25 h steps to 14,000 h (`KA_STOP=3`). Milestone 3 needs 122 MW. None arrives yet. Milestones 1 and 2 come at the same hour in every version.

| Map, base | Before: panels, robots, MW | Robot card and planned stops fixed |
| --- | --- | --- |
| 1098068489, 1497 | 251, 6, 35 | 308, 12, 44 |
| 1274064369, 1011 | 126, 5, 33 | 214, 10, 58 |
| 244489075, 2697 | 131, 4, 15 | 200, 13, 26 |
| 370947045, 4310 | 275, 5, 59 | 333, 11, 70 |
| 670758076, 4494 | 299, 5, 75 | 316, 11, 83 |
| 697656075, 317 | 257, 4, 50 | 368, 9, 66 |

Two bugs held the colonies back: the robot card priced a robot in copper only (UI-35), and loaded robots skipped their planned chargers (KI-50). The power at one moment also follows the season, so compare the panels too. What limits growth next: each card press places one panel and about 300 more are needed.

### Panel batches, far sodium and panels first (same maps, to 20,000 h)

Hour of milestone 3 ("-": not by 20,000 h). Each column adds to the one before it.

| Base | 1 panel per press | 3 per press (UI-36) | + no sodium in far cells (KI-51) | + panels first (UI-37) |
| --- | --- | --- | --- | --- |
| 1497 | - | 16,300 | 18,200 | 16,150 |
| 1011 | - | - | - | 19,725 |
| 2697 | - | - | - | - (101 MW) |
| 4310 | - | 16,700 | 16,825 | - (98 MW) |
| 4494 | - | 18,750 | 17,800 | 18,175 |
| 317 | - | - | - | - (105 MW) |

- Six per press reached milestone 3 on the same three maps as three, with more blackouts (73 against 44 over the six maps). Twelve was stopped early: not ahead by 15,000 h.
- The sodium fix alone gave more batteries but fewer panels: the card said "a sodium batch is running: wait" three times as often with 300 to 400 kg of aluminium in stock. UI-37 answers that.
- Milestone 2 with all of it, against main: 135 h earlier (se 32, 32 pairs) on the PP lists and 157 h earlier (se 38, 32 pairs) on the pick lists; no colony lost it. Milestone 1 is unchanged.
- Blackouts go up with panels first: 81 over the six maps to 20,000 h or milestone 3, against 38 with the sodium fix alone.
- Tried and dropped: a charger suggestion for orders that are "too far" (changed nothing on any map); the charger-near-work card ahead of the battery step after milestone 2 (one map 425 h later, two 300 and 775 h earlier, the three others still short).
- On map 1011 robots were out of contact more than half the time between 10,000 and 12,000 h, and a robot cut off from the network takes no new order. The relay card (UI-38) brings milestone 3 to 16,075 h (1497), 19,575 h (1011) and 17,975 h (4494): 75, 150 and 200 h earlier. The other three maps still miss it. Blackouts are the same (81). Six single replays: a small gain, not proof.
- With relays robots are out of contact 1 to 5% of the time on maps 4310, 2697 and 317 (6,000 to 18,000 h). Next limit on 4310: 22 to 29% of robot time goes to driving to the one charger, against 4% on charging itself.

### Robots that turned back too early (KI-52, same maps, to 20,000 h)

Hauls given up by the loop guard, and the hour of milestone 3. Six single replays: read the loop counts as the result, the hours as rough.

| Base | Hauls given up, before | after | Milestone 3, before | after |
| --- | --- | --- | --- | --- |
| 1497 | not counted | 0 | 16,075 | 16,300 |
| 1011 | not counted | 6 | 19,575 | 19,000 |
| 2697 | 206 by 18,000 h (fixes 2 to 5 in) | 0 | - | - (106 MW) |
| 4310 | 845 by 14,000 h (storm fix in) | 5 | - (98 MW) | 16,600 |
| 4494 | not counted | 1 | 17,975 | 19,200 |
| 317 | not counted | 1 | - | - (101 MW) |

- Milestone 2 against the rules before: +55 h (se 45) and -3 h (se 19), 32 pairs each, no colony lost it. The worst single run (+1,025 h, base 4881) is 288 h earlier with the other step length, so it is noise.
- Blackouts up to milestone 2 are the same (533 before, 534 after, 64 runs). On the way to milestone 3 they are higher on all six maps (107 against 81). Cause not found yet.
- No robot ran empty in the six runs.
- Tried and dropped: the charger-near-work card in the lead when it saves at least 10% or 6% of robot time. Maps moved both ways by up to 450 h.

### More electrolysis cells after milestone 2 (UI-39, twelve maps, to 20,000 h)

After about 10,000 h the colonies stood at seven or eight cells, because the card asks for at most six extra. On maps 317 and 2697 it then mostly said "a sodium batch is running: wait" or "batteries wait for lithium", while 1 to 2 GWh a day of sun was thrown away. Now up to 12 extra after milestone 2, past the sixth only while every cell standing runs a batch. Hour of milestone 3 ("-": not by 20,000 h, with the mean power then), blackouts in brackets:

| Base | 6 extra | 12 extra, all busy |
| --- | --- | --- |
| 1497 | 16,300 (12) | 12,450 (0) |
| 1011 | 19,000 (20) | 13,150 (2) |
| 2697 | - 106 MW (24) | - 115 MW (13) |
| 4310 | 16,600 (5) | 14,850 (1) |
| 4494 | 19,200 (19) | 14,850 (3) |
| 317 | - 101 MW (27) | 19,450 (16) |
| 1087 | 17,850 (11) | 17,600 (2) |
| 4250 | 16,525 (7) | 15,525 (1) |
| 2401 | 16,150 (13) | 15,825 (14) |
| 5311 | 12,400 (2) | 12,300 (2) |
| 4881 | 17,975 (15) | 15,075 (2) |
| 727 | - 47 MW (42) | - 36 MW (42) |

- The rule was found on the first six maps; the last six were new. The gain there is smaller (100 to 2,900 h). Single replays, so the hours are rough; the direction is the same on all ten that reach it.
- Milestone 2 is the same on every map, since the rule starts after it.
- Base 727 (latitude 55) grows more slowly with the rule, though it builds only one cell more. Not explained; may be chance.
- Blackouts halve with more storage. Why the robot fixes (KI-52) raised them on the way to milestone 3 is still not shown.
- Tried and dropped: 24 extra (later than 12 on all five maps that reached it); 12 without the busy test (base 727 ended at 32 MW, base 1087 later than before); asking only after a week without a blackout (base 1087 missed milestone 3).
- Looked at and left alone: the "wire N buildings" card takes about a third of the looks. Nothing is wired automatically by decision (EN-22), and the replay presses only twice per 25 h, so it overstates the cost.

### Idle cells are sent what they can use (KI-53, twelve maps, to 20,000 h)

Away from the lander, electrolysis cells stood idle for 12 to 46 % of all cell time, waiting for alumina beside hundreds of tonnes of salt. Hour of milestone 3 ("-": not by 20,000 h, with the mean power then), blackouts in brackets. "Before" is with UI-39:

| Base | Before | KI-53 fixed | And a "build a sealed store" card |
| --- | --- | --- | --- |
| 727 | - 36 MW (42) | - 54 MW (40) | - 54 MW (40) |
| 2697 | - 115 MW (13) | - 113 MW (17) | - 113 MW (10) |
| 317 | 19,450 (16) | 18,750 (12) | 14,750 (3) |
| 4494 | 14,850 (3) | 14,425 (1) | 14,075 (1) |
| 1497 | 12,450 (0) | 12,450 (0) | 12,675 (1) |
| 1087 | 17,600 (2) | 15,000 (1) | 17,850 (2) |
| 4310 | 14,850 (1) | 14,850 (1) | 14,675 (1) |
| 4250 | 15,525 (1) | 14,550 (2) | 14,575 (1) |
| 4881 | 15,075 (2) | 14,925 (2) | - 107 MW (4) |
| 1011 | 13,150 (2) | 12,950 (1) | 12,800 (2) |
| 2401 | 15,825 (14) | 16,100 (11) | - 104 MW (9) |
| 5311 | 12,300 (2) | 12,225 (2) | 16,425 (3) |

- The fix: sooner on seven of the ten that reach it, the same on two, 275 h later on one. Single replays, so the small differences mean nothing.
- Dropped: a card asking for a sealed store on the tile with the most idle cells, so they can make sodium too. Two bases lose milestone 3 with it. Why is not shown; cells making sodium make less aluminium, which panels need.
- The cells still wait for alumina where the tile has no sealed store. Two alumina plants run without a pause on bases 2697, 727 and 1497 (until about 12,000 h on 1497), beside about 500 t of rock.
- Tried and dropped: a card for a third to sixth alumina plant after milestone 2, asked while every plant runs and a cell stands idle (six maps, limits of 3, 4 and 6). Worse on five of the six at limits of 4 and 6 (1497: 12,450 to 16,550 h or more; 727 and 2697 end with less power), about equal on 317; a limit of 3 helped only 1087 (350 h), and blackouts go from 71 to 94, 109 and 115. Likely because a cell takes aluminium before sodium when it has alumina, so fewer batteries are built; not shown.

### Workshops that get their cell (KI-54, twelve maps, to 20,000 h)

Only three maps change; the other nine replays are identical.

| Base | Workshops / cells before | After | Milestone 3 before | After |
| --- | --- | --- | --- | --- |
| 2697 | 30 / 10 | 16 / 12 | - 113 MW | - 117 MW |
| 5311 | 25 / 10 | 12 / 11 | 12,225 | 12,400 |
| 4494 | 16 / 13 | 14 / 13 | 14,425 | 14,600 |

Single replays: differences of 175 h mean nothing. The gain is that the player is no longer told to build Workshops for nothing.

Tried on top and dropped: cells at the lander make sodium before aluminium, since cells elsewhere cannot make sodium without a sealed store. Of the ten bases that reach milestone 3, six move by 50 h or less; 4881 and 317 are 250 and 475 h sooner; 4310 is 300 h later and 1087 3,350 h later. Base 727 rises from 54 to 61 MW, base 2697 falls from 117 to 111 MW.

Base 1087 has now reached milestone 3 anywhere from 14,650 to 18,375 h under small rule changes. Its single replays say little: repeat with other step lengths before deciding on it.

### Six electrolysis cells on the lander's tile (UI-40, twelve maps, to 20,000 h)

Cells on other tiles make no sodium without a sealed store (KI-51), and the cards never ask for one. So the batteries hang on the cells at the lander, where panels had taken the places: base 727 had 40 panels and 2 cells there, base 2697 25 and 5, the fast bases 1497 and 4250 13 to 14 and 6. Now, after milestone 2 and while the sodium backlog is long, the card takes down the fewest panels for a cell beside a standing Workshop, up to six cells there. Hour of milestone 3 ("-": not by 20,000 h, with the last mean power), blackouts in brackets:

| Base | Before | Six cells at the lander |
| --- | --- | --- |
| 727 | - 54 MW (40) | - 90 MW (20) |
| 2697 | - 117 MW (18) | 19,875 (9) |
| 317 | 18,750 (12) | 15,575 (3) |
| 2401 | 16,100 (11) | 14,450 (4) |
| 1497 | 12,450 (0) | 12,450 (0) |
| 4250 | 14,550 (2) | 15,325 (1) |
| 5311 | 12,400 (2) | 11,725 (1) |
| 4881 | 14,925 (2) | 14,150 (0) |
| 1087 | 15,000 (1) | 15,000 (1) |
| 1011 | 12,950 (1) | 12,950 (1) |
| 4310 | 14,850 (1) | 14,925 (2) |
| 4494 | 14,600 (2) | 14,425 (1) |

The first six maps chose the number, the last six were new. Repeats with the card looked at every 20 h and every 30 h instead of 25:

| Base | Every 20 h: before | After | Every 30 h: before | After |
| --- | --- | --- | --- | --- |
| 4250 | - 101 MW (7) | - 111 MW (6) | 14,820 (1) | 14,820 (1) |
| 1087 | 18,180 (15) | 18,080 (5) | 19,290 (12) | 17,970 (3) |
| 2401 | 17,460 (8) | 14,680 (4) | 15,390 (3) | 14,940 (2) |
| 2697 | 19,160 (2) | 19,160 (2) | - 119 MW (2) | - 114 MW (3) |
| 4881 | 14,520 (3) | 14,660 (3) | - 108 MW (1) | - 95 MW (2) |

- Better in five of the ten repeats, the same in two, worse in three.
- Targets of 8 and 10 cells were mixed: each loses or delays milestone 3 on some of the first six maps (2401 and 2697 with 8; 1497 and 2697 with 10).
- The repeats also show how much one replay says: with the same rules, bases 4250, 4881 and 2697 reach milestone 3 at one step length and miss it at another.

Run on past 20,000 h, base 727 (latitude 55) reaches milestone 3 at 21,825 h with the rule; without it, it makes 95 MW at 26,000 h. What holds it back now is the winter: 79 MW at 13,000 h, 39 MW at 17,000 h with half as many panels again, 106 MW at 21,000 h.
