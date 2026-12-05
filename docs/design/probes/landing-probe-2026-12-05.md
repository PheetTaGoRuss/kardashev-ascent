# Several-landing probe, record-built new games (2026-12-05)

One year each, starter rulebook, one run per landing, balance bot. Main at the corrosion merge (#351).
Probe code (not for push): local branch `probe/landing-windows` in the `ka-r9` worktree.
Env: `KA_YEARLY=1 KA_NG=1 KA_WIN=1 KA_DAYS=365 [KA_BASE=tile]`, filter `Name=ViridiaTwoYears` or `Name=MarsTwoYears`.
Bot-world comparison: the same without `KA_NG` and `KA_BASE`. Full 60-day window logs are next to this file.

## Correction (found after the runs): every Mars result below is invalid
The probe's hand-built Mars record left out `chemistry.ancientWater: true` (planets.json), so Mars had no salt at all. With the flag, tile 4595 meets the metal rule (salt on the base tile, copper within two chargers), and so do 1562, 2809, 1745, 5649 and 2711. No survey is needed for the rule to see it. The Mars runs, the "170 tiles, none passes" finding and the lithium stall reading must be redone. The Viridia record matches planets.json, so the Viridia results stand.

## Landings
- Viridia: 1805 (default), 5265, 1442. All meet the metal rule.
- Mars: 4595 (default) does NOT meet the metal rule (no lithium or salt within two chargers). 170 sampled tiles (latitude -40 to 40) gave none that meets both. 1562 and 2809 have at least one of the two metals groups (copper or a battery metal).

## Finished runs
| Run | M1 day | M2 | Panels (day 365) | Robots | Cut off, mean per 60-day window | Robot time |
|---|---|---|---|---|---|---|
| Viridia 1805 | 214 | never | 66 | 4 to 15 | 1.1 to 6.6 | haul 57 %, driving outdoors to charge 10 % |
| Viridia 1442 | 332 | never | 46 | 5 to 9 | 1.1 to 4.0 | haul 49 %, driving outdoors to charge 18 % |
| Mars 1562 | 25 | never | 40 | 6 | 0.8 to 1.2 | mine rock 44 %, idle 25 % |
| Mars 2809 | 7 | never | 22 | 6 | 0.6 to 0.9 | mine rock 43 %, idle 42 % |
| Bot world Viridia (comparison) | 39 | 212 | 407 | 15 to 16 | 0.3 to 1.3 | haul 52 %, mine rock 15 %, idle 11 % |

M1 days are from the bot's report (the window log prints one day later).

## Unfinished (stopped for a computer restart; rerun these two only)
- Viridia 5265, at day 240: M0, 0.36 MW, 14 panels, 4 robots. First stuck site: a sealed store at 2820, out of range of any charger, from day 10. Copper stock 0.
- Mars 4595, at day 180: M1 on day 16, 1.35 MW, 13 panels, 6 robots, idle 46 %, no open sites, copper stock 1 kg.

## Reading
- Viridia new game against the bot world: the new game has 4 to 6 robots and 11 panels at day 60; the bot world has 15 robots and 68 panels. Its copper and outpost chain is far; hauling and outdoor charging drives take most robot time; copper work is "too far" or its crew is cut off. Likely cause, not isolated.
- Mars: M1 comes early, then growth stops. Battery sites sit at 0 % for want of lithium (shortfall 107 to 161 kg), robots stay at 6 and idle, rock piles up (about 2,000 t).
- Relay data: cut-off robots are common on new-game Viridia (up to all of them at once). No relay was built in any run.
- Zero-gram hauls (lead, mechanism not proven): in the bot world the haul orders to a long-stuck tile (1183) carry 3 to 8 g of lithium, thousands of orders over the year, with robots assigned and loaded. The new-game runs show hauls printed as "0 kg" to their stuck outpost sites. Guess: material waiting in the open depot at the site corrodes (iron, lithium), so a few grams are always missing and are hauled again. Not yet checked: whether those grams are what keeps the site unfinished.
