# Districts and Metropolises (rule A, director 2026-12-09)

## Why

The god-mode audit (PR #389) showed that every watt K counts had to reach the lander tile.
- The lander tile has about 6 links, and the strongest line, AC 500 kV, carries about 2.6 GW.
- That capped the colony near 15 GW. Parallel circuits (rule B) raise it only to about 62 GW.
- Viridia M5 needs 1e11 W and M10 needs 1e16 W. At M10 the planet averages 1.7e12 W per tile (5,762 tiles at sphere 24), so the power has to be used close to where it is made.

## The rule [rule, TBD]

| | District | Metropolis |
| --- | --- | --- |
| Opens at | milestone 3 | milestone 6, as an upgrade of a finished District built in place |
| Service radius | 4 grid hops (61 tiles) | 8 grid hops (217 tiles) |
| Cap | Type I target / 100 | Type I target / 20 |
| Footprint | 4 slots | the same 4 slots |
| Bill | Iron 200 t, Rock 1,000 t, Copper 20 t, Aluminium 20 t, times OnSiteShare | 4 × the District bill |

- **Placement.** A District stands on a wired, powered tile, like a station.
- **Feeding.** It uses the power made on powered tiles within its radius, counted in hops along the grid's finished links. So the player still has to wire the area.
- **Nearest District wins.** Each generator feeds its nearest District, with ties going to the lower tile id and then the lower slot. A generator inside two radii counts once.
- **The lander keeps radius 0.** Its own tile's generation is never a District's.
- **Losses.** 2% per hop (`LineLossPerHop`), and no line limit inside the radius.
- **Everything else goes to the lander.** Whatever no District takes flows there through the DC solver, which is unchanged.
- **Demand.** Each District has its own `ColonyDemand`. It starts at 1 MW and grows toward 85% of what its radius offers in a day, only after a full day without a brownout, and never past its cap.
- **Any grid it is on (director 2026-12-09):** a District on an island grid, one that never reaches the lander but has its own wired source, is fed by that island's generation within its radius, before the island's chargers get the rest. What it uses counts in K like any other use. The reason: islands beyond deep ocean can't be wired to the lander (no deep-sea cable; real HVDC submarine cables stop at about 1.6 km depth, SAPEI [src: Terna, SAPEI link]), but Type I counts all energy used, so an island colony adds to K on its own. Only DC island grids for now; with AC in the colony, island networks are not traced (EN-58).
- **Off every grid, or on an island with no source, or not wired:** it gets nothing. It can't be placed there either.
- **What counts toward K.** K counts what the Districts are served. The heat of that use, the hop losses and the store losses goes to the District's tile.

## Abstractions, stated plainly [rule]

- **The distribution network inside the radius is abstracted.** The tile model has no lines smaller than a tile, and at about 300 km per tile a region's local network can't be drawn. The radius stands for that network, which is why there is no line limit inside it.
- **A District keeps a local store**, abstracted the same way:
  - It holds up to 16 hours of its demand, and charges at up to 4 times its demand, so 4 hours of full sun fill it (C/4, a common grid-battery rate [assumption]). Until 2026-12-09 it charged at 1× its demand: about 8 hours of sun filled only about 7 of the 16 hours, Districts browned out every night, cut their demand and never grew (Viridia stuck before M4 in the audit).
  - Round-trip efficiency is 0.85, lost on the way in.
  - Without it, a solar District would brown out every night and never grow, because demand grows only after a day without a brownout.
  - The figure of about 0.85–0.9 for grid Li-ion is an [assumption]; cite it before it's fixed.

## Saves

Version 82. Districts are building records of type District or Metropolis, carrying their demand state and their store. Older saves load with no Districts.

## Code

- `PlanetSimulation.Districts.cs`: `TakeForDistricts` runs in the flow before the lander solve, and `StepDistricts` runs in the step.
- `IDistricts` is the role interface.
- In the UI, District is in the build menu (Industry), and the District panel has the "Grow into a Metropolis" button. **The UI is not yet checked in Unity.**
- Tests: `DistrictTests`.
