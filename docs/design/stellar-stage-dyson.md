# Stellar stage: building a Dyson swarm

Status: **Decided 2026-12-08 (director delegated)**. Numbers marked `[rule]` are game rules (TBD, set by the balance bot). Physics checks are in [`../physics/notes/kardashev_thermal.md`](../physics/notes/kardashev_thermal.md) (Q2, Q4).

## Why this stage

The campaign runs past one planet (roadmap phase 10, "orbits, megastructures, star-scale energy"). Planet levels end at the planet's own Type I target, milestone 10. The stellar stage is the next level: the colony takes its power from the star directly with a swarm of collectors, and the stage's last milestone is the **Dyson milestone**.

## What the player does

1. **Source body.** Mine a small, airless body near the star (for the Sun, Mercury) and launch the material with a mass driver. This follows the standard reference plan (Armstrong & Sandberg 2013, in the physics notes).
2. **Split the output.** Each year, the factories' output goes either to **more factories** (growth) or to **collectors** (power). This is the stage's main choice, a classic exponential allocation.
3. **Pick the swarm orbit.**
   - A closer orbit gets more light per kg but runs the collectors hotter.
   - An orbit inside the home planet's dims that planet.
4. **Watch K climb.** Milestones come every 0.1 of K up to the Dyson milestone.

## Model (simulation only, no Unity: `Simulation/Stellar`)

| Quantity | Formula / value | Source |
|---|---|---|
| Star luminosity L | per system; the Sun 3.828e26 W | [code: `SolarConstants.SolarLuminosity`] (IAU 2015 B3) |
| Flux at orbit a | F = L / (4π a²) | inverse-square law |
| Collector area A | grows with the collector mass built: A = m / σ | — |
| Areal density σ | 0.16 kg/m² (stellar save version 3; was 1 kg/m²) | [src: Abiri et al. 2022, Caltech SSPP, arXiv:2206.08373: 160 g/m² for a whole space-solar satellite]; shared with the orbital collectors |
| Captured share f | f = 1 − exp(−A / (4π a²)) for every A: collectors overlap at random, and f is smooth | geometry; random-overlap model `[rule]` (2026-12-08 fix: the earlier switch at 0.5 made f drop backwards) |
| Captured power (counts for K) | P = f · L | physics notes Q2: 1e26 W = 26.12 % of L☉ → K 2.000 |
| Electric power for industry | P_e = η · P, with η = 0.20 | `[rule]` thin-film PV class |
| Collector temperature | T = (α(1−η)F / (2εσ_SB))^¼, with α = 0.9, ε = 0.9 (two-sided plate) | radiative balance; ≈ 313 K at 1 AU |
| Hot collectors | η = 0.20 × max(0, 1 − 0.005 (T − 300 K)) above 300 K: 0.10 at 400 K, 0 at 500 K. T depends on η, so it is solved with 3 fixed-point iterations per step. 400 K is a UI warning, not a cap. Heat cuts P_e only; P (for K) stays f·L | `[rule]`; PV temperature coefficient class |
| Launch energy per kg | ½ v_esc² / η_launch, with v_esc(Mercury) = 4.25 km/s and η_launch = 0.5 → 18 MJ/kg | [src: NASA Mercury fact sheet] for v_esc; `[rule]` for η_launch |
| Processing energy per kg | the game's own aluminium chain: `SmeltWhPerKg + AluminaPerAluminium × AluminaWhPerKg` = 13.5 + 1.93 × 6.0 ≈ 25.1 kWh/kg ≈ 90 MJ/kg | [code: `Simulation/Resources/Refining.cs`] |
| Transfer to the swarm orbit | counted as 20 % extra on the launch energy (solar sails / solar-electric) | `[rule]` |
| Factory output | each factory processes c = 1e6 kg/yr; a factory weighs m_f = 1e6 kg | `[rule]` |
| Factory growth | mass sent to "factories" becomes new factories at m_f each | — |
| Throughput limit | mass per year = min(N_f · c, P_e,build · 1 yr / E_kg) | energy and throughput both cap growth |
| Source body mass | the Mercury mass is 3.301e23 kg, and it runs out | [src: NASA Mercury fact sheet] |
| Home planet dimming | a swarm at or inside the planet's orbit (a ≤ a_home) cuts the planet's insolation by f; outside it, no effect | light the swarm takes does not reach further out |
| Waste heat / IR | all captured power is re-radiated in the infrared at T: the star dims optically by f and gains an IR excess (Dyson 1960) | physics notes Q4 |

**Dyson milestone.** The captured share reaches **26.12 % of the star's luminosity**. For the Sun that is P = 1e26 W, which is K = 2.000 on Sagan's scale. This follows the planet levels, which are normalized to each planet: a dim star gets the same share and is not asked for an absolute 1e26 W. The HUD shows absolute K beside it, as the physics notes require.

**Stage milestones.** One every 0.1 of absolute K, from the K the stage starts at up to the Dyson milestone (Sun: from K 1.0 to K 2.0, 10 milestones).

**Start state** (New Game → Stellar stage, and later the campaign after planet milestone 10):
- The home planet runs at its Type I target. That power is not used for the swarm, so the stage stands on its own.
- One seed factory and a mass driver on the source body, powered by panels on that body's surface (for Mercury, 9.1 kW/m² at 0.387 AU).
- No collectors.

**Time.** The stage clock runs in years, stepped at 0.05 yr.
- Pacing target `[rule]`: a good allocation reaches the Dyson milestone in **50–150 game years**. A poor one (all collectors, no factories) stalls far below it.
- Play time is about 1–2 hours at the stage's fastest speed.

## Physics notes for the explainer cards

- Captured light is re-radiated as heat: a Dyson swarm makes its star look dimmer and redder (an infrared excess). Searches for this (Project Hephaistos 2024) found candidates that are probably background galaxies.
- A solid shell is mechanically impossible; a swarm of independent collectors is not.
- About 1.4e22 kg of collectors at 0.16 kg/m² (4 % of Mercury; 8.5e22 kg at the earlier 1 kg/m²) captures 26 % of the Sun's light, once the random overlap is counted (A/(4πa²) = 0.303).

## Build order (each step merges once its tests pass)

1. **S1 (this doc).**
2. **S2 Simulation core** (`Assets/_Project/Scripts/Simulation/Stellar/`, namespace `KardashevAscent.Simulation.Stellar`, no UnityEngine):
   - `StarSystem`: luminosity, source body (mass, v_esc, orbit), home planet (orbit, Type I target).
   - `StellarStage`: factories, collector mass, swarm orbit, split, `Step(years)`, captured share, P, P_e, K, stage milestones, Dyson milestone, home planet dimming, collector temperature, source mass left.
   - `StellarState` (Capture/Restore, version 1).
   - EditMode tests:
     - every number in the table, including 1e26 W ↔ 26.12 % ↔ K 2.000 and T ≈ 313 K at 1 AU;
     - mass and energy conserved each step: mass mined = factories + collectors; energy used ≤ energy available;
     - all-collectors stalls, while a growth split reaches the Dyson milestone;
     - the source body runs out;
     - an inner swarm dims the home planet.
3. **S3 Unity**:
   - New Game → Stellar stage;
   - a star-system view (star, orbits, source body, swarm ring shaded by f, IR glow);
   - split and orbit controls; HUD K and milestones;
   - save/load.
   Uses the Unity MCP session, on the secondary (ViewSonic) monitor only.
4. **S4 Balance bot** for the stellar stage: a yearly table; the Dyson milestone within the pacing target; a stall finder.
5. **S5 Campaign link:** planet milestone 10 opens the stellar stage with that planet as home.
