# Topology, Grid, And Defense

## Database Queries

For current database values, use:

```text
TWX30/Source/Tools/twxdb-query.py
```

For custom topology filters, import `load_xdb` from that helper instead of reimplementing `.xdb` parsing. Current values are snapshots; check `.xdb` mtime before relying on stored counts.

## FIGSEC

`FIGSEC=1` means a sector is recorded as figged by the bot/database. When accuracy matters, the most reliable proof is the direct server `>figs` download immediately after it runs, because it can include data not already reflected in older database state.

Friendly fighter owner labels:

- `yours`
- `belong to your Corp`

Enemy fighter owners include labels like:

```text
belong to Corp#N, Name
```

Alien and Ferrengi labels use their displayed race/owner text.

## Deadends And Bubbles

State the graph definition:

- strict deadend: sector with exactly one outgoing warp
- deadend chain/arm: a connected path of degree-two sectors ending in a strict deadend
- bubble: a connected region that becomes isolated when one or more entrance sectors are avoided or removed

Directed warps matter. Use both `SECTOR.WARPS` and `SECTOR.WARPSIN` where relevant.

## Major Space Lanes

Major Space Lanes are the paths:

- `1` to Stardock
- Stardock to `1`
- Stardock to Rylos
- Rylos to Stardock
- Stardock to Alpha Centauri
- Alpha Centauri to Stardock
- Rylos to Alpha Centauri
- Alpha Centauri to Rylos

MTC should mark known MSL sectors in the database and show them on the map with a blue circle. `View -> Show MSLs` should list each path and the sectors between endpoints.

MSL path membership is path-derived, not just adjacency-derived. A backdoor-to-Dock sector can be MSL if it is on a known route, as with the observed `17915` correction in `thecity_e`.

## Gridder Patterns

Enemy gridding can look like:

- hub or chain connected-component sweeps
- straight linear paths
- alternating linear paths
- deadend-directed probing
- random target selection
- planet-gridder saveme/caller pair patterns

Do not assume one pattern without recent log evidence. Use `SECTOR.WARPS`, `SECTOR.WARPSIN`, remaining `FIGSEC` candidates, fighter/limpet hit order, and timing.

Gridders often holo scan before entering the next sector. Interceptor scripts should avoid moving too early, because a visible trader or planet can make a gridder abort or choose another sector.

## Alien Space

Alien race sectors can be contiguous clusters. If one known alien sector is inside a bubble, pathing from a candidate bubble sector to that alien sector while avoiding the bubble entrance can determine whether that race is inside the bubble.

If no path exists to any sector of a given alien race after avoiding the entrance, that alien race is not in that bubble under the current known topology.

## Border Analysis

There are two useful border definitions:

- friendly border sector: a sector with friendly fighters and at least one adjacent enemy/unfigged sector
- enemy attackable border sector: a sector with enemy fighters and at least one adjacent friendly figged sector

The second definition answers "where can they potentially attack from." For attackability thresholds, group enemy sectors by fighter quantity, for example `<=250000`, `<=300000`, `<=1000000`, and `>1000000`.

Exclude sectors completely surrounded by enemy fighters if the requirement is "where I have a friendly adjacent warp-in."

## Protected-Behind Calculations

For perimeter planning, "protected behind" means friendly FIGSEC sectors that become unreachable from non-FIGSEC ingress after candidate wall sectors are removed.

Good planet/fighter wall candidates are not simply high-degree sectors. Rank by:

- number of friendly sectors protected behind the wall
- depth of the protected inside sector from non-FIGSEC ingress
- whether the candidate already has a large friendly fighter group
- whether it is on or near current border ingress
- whether directional one-way warps bypass it
- whether it is outside already protected bubbles

Border-first placement generally outperforms pure centrality for building a defensive perimeter.

## Mombot Grid Script Lessons

For `mgrid`/`mpgrid`/`mpgrid3` style scripts:

- entering alien sectors may be allowed; the script must recognize attack prompts and continue gracefully
- if an alien attack prompt appears, sending `*` can acknowledge/continue so the script can still drop fighters
- offensive enemy fighters are auto-destroyed on entry and should not be attacked manually
- one-way checking is required when selecting targets that cannot be returned from
- target selection and actual attack macro behavior are separate; a valid target list does not prove the attack macro fired
- if target list exhaustion leads to `GETRND 1 0`, add an exhaustion guard before `GETRND`
- if a chain planner cannot find a long chain, it should fall back to shorter chains or single-sector gridding rather than halt
- restock and safe-park macros should verify actual home sector before landing on a home planet

