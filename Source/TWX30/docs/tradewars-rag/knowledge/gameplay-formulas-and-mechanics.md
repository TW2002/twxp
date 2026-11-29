# Gameplay Formulas And Mechanics

## Formula Discipline

Always identify the game variant and settings before applying formulas:

- Classic vs GOLD vs MBBS behavior
- TWGS sysop settings
- ship offensive and defensive odds
- current fighters and max fighters
- shields
- Q-cannon sector and atmospheric settings
- port class and product percentages
- RobFactor and StealFactor

Observed server output and current settings outrank generic formula memory.

## Fighter Combat

Mombot stores offensive odds in tenths. Non-passive fighter capacity is:

```text
capacity = current_fighters * offensive_odds / 10
```

When evaluating whether a target can be attacked, distinguish:

- current ship fighters
- max fighter capacity
- shields
- ship offensive odds
- whether the target has shields
- whether a low-fighter special rule applies only when there are no shields

Offensive fighters in a sector are destroyed automatically when a ship enters that sector. A macro that tries to attack already-auto-destroyed offensive fighters can break pathing.

## Q-Cannon And Planet Defense

Q-cannon interpretation depends on server type and settings. Do not silently mix Classic and MBBS atmospheric math.

For repeated inbound ships, the useful question is often not just "how much ore for one hit" but "which setting maximizes the number of hits before remaining ore drops below a damage threshold." That requires simulating ore depletion over repeated shots.

When planning defensive planets:

- sector cannon and atmospheric cannon settings should be considered separately
- ore per hit limits matter if the planet should survive repeated ship entries
- shielded friendly planets are safer to infer from planet display and fighter ownership than from missing `SECTOR.PLANET.OWNER` script constants

## Planet Production And Colonists

Colonist pickup/milk scripts should track observed Terra regeneration over time, not rely only on a fixed delay. Delay should shrink toward observed regen until pickup roughly matches the regeneration rate.

If a production group is full, move to the next group until all groups are full. A full category means the planet cannot accept more colonists in that category, not that every category is full.

Fast colo is appropriate when the planet has at least a full hold of available colonists or more. When availability drops below a full hold, switch to milk behavior.

## Port Trading And Upgrades

For merch-style scripts:

- selling should occur when the port is buying the target product and the quantity/percentage criteria are met
- `skipcim` can intentionally avoid a fresh CIM but increases dependence on current database values
- port upgrades should happen only after successful sale logic and MCIC threshold checks
- native planet haggle and native port haggle are separate paths

Native port haggle uses stored port report product amount and percent as visible inputs, then narrows toward hidden server value. Port and planet selling are not symmetric.

Planet sells do not consistently emit `good`, `great`, or `excellent` reward lines. Optimize planet haggle for accepted price and credits, not reward tiers.

## Rob, Steal, And Busts

Fake busts occur when attempting to trade or steal at a sector where the player was already busted. The server may emit:

```text
(You suddenly remember that you were caught stealing here before)
```

Queued macro input can suppress or skip visible transcript lines, so confirm fake busts by prior busted state and abnormal hold loss when logs are ambiguous.

For SST/SDT safety, jet holds after buyfuel before stealing when the game state requires it. This avoids stealing with unwanted photons/equipment/other cargo state.

## Alignment And Experience

Preserve signs in alignment math. A positive enemy alignment can produce an alignment loss. Do not normalize values without checking the server's exact report and the script's expected sign handling.

## Disconnects And Relog

Server disconnects should be handled by relog/native bot retry loops when those scripts are active. A reconnect attempt should continue until the relog/native bot scripts are stopped.

Relog should not fire during unrelated startup states in a way that leaves the client at the Computer prompt or password prompt with duplicate triggers. Startup/reconnect routing must distinguish initial login, reconnect, and live script resume state.

