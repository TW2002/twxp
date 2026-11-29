# TWX Runtime And Triggers

## TWX27 Trigger Dispatch Parity

TWX30 should preserve TWX27 trigger behavior unless a change is deliberate and compatibility-audited.

Full carriage-return-terminated server lines use this order:

```text
TextLineEvent
TextEvent
ActivateTriggers
```

Partial prompts that have not hit carriage return use:

```text
AutoTextEvent
TextEvent
```

Partial prompts do not use `TextLineEvent` and do not call `ActivateTriggers`.

Evidence: `Skill`, `Source`, `Thread`.

## Empty Line Triggers

Empty `setTextLineTrigger` patterns are valid and common. They intentionally fire on every complete line and are often used to walk tables until a more specific text trigger breaks out.

If partial prompts are incorrectly dispatched as full lines, an empty line trigger can consume a prompt before the intended break trigger fires.

## Duplicate Trigger Names

Old TWX/Mombot script behavior expects permissive replacement for trigger registration in many paths. Strict duplicate-trigger errors can break scripts that repeatedly set the same named trigger without explicit cleanup.

When changing this area, compare against TWX27 and validate with scripts such as `farm`, `strip`, and `relog`, because those have exposed regressions.

## Script-Visible Text

`CURRENTLINE` should represent server text for the current line. A new server line such as a limpet or fighter report should not include a previous prompt prefix unless the server actually emitted it as part of the same line.

Interrogation output like:

```text
FM > ...
TO > ...
```

is valid script-visible data and should not be filtered out.

Probe lines such as:

```text
Probe entering sector :
```

are meaningful to scripts such as GPM.

## ANSI Handling

Stateful ANSI stripping matters across packet boundaries. ANSI fragments must not leak into `CURRENTLINE`, `CURRENTANSILINE`, trigger text, or script parsing as visible garbage.

Display-only fixes must not alter the raw script-visible inbound stream. Prompt redraw cleanup belongs in terminal/render handling unless the actual server stream is wrong.

Scripts should prefer TWX30 `ANSI_0` through `ANSI_15` constants when replacing raw escape strings.

## Prompt Leakage And Deaf Menus

When scripts open menus that deafen/silence the client, server prompts and combat or comm traffic should not leak into the user's interactive view. The classic TWX27 behavior allowed scripts such as ProEZcolonizer to run menu configuration without command prompts overwriting the script UI.

Fixes for leakage must avoid adding latency to gameplay or script execution. The intended solution belongs in proxy/client display routing, not by slowing script sends.

## Queued And Burst Macros

Large queued macros are normal in TradeWars automation and are often required for speed. Do not treat a large queued macro as the bug by itself.

Diagnose:

- whether the macro was constructed for the wrong prompt
- whether prompt state desynced
- whether native/client code injected input into the same stream
- whether outbound send ordering changed
- whether a prompt response was truncated or consumed at the wrong prompt

## Native Commands And Compatibility

Native command table changes can break older compiled scripts if command IDs shift. New native commands should be appended, not inserted in the middle.

If compiled bytecode compatibility is intentionally broken, bump the compiled script version and rebuild all live scripts with the new compiler/runtime pair.

## GETCOURSE

TWX27 `GETCOURSE` returns an array containing both start and destination sectors.

The scalar return is hop count:

```text
hop_count = array_length - 1
```

TWX27 route selection is breadth-first using warp discovery order, not generic Dijkstra tie-breaking. Enhanced pathing should be added as separate commands such as `GETCOURSEDIJKSTRA`, not by changing `GETCOURSE` semantics.

## Uninitialized Variables

A newly referenced ordinary script variable defaults to string value `0`, not an empty string.

Consequences:

```text
if ($variable = 0)     ; true for an uninitialized variable
if ($variable = "")    ; false unless explicitly set to empty string
```

## Standard Sector Constants

Important script-visible fields include:

- `SECTOR.FIGS.OWNER`
- `SECTOR.FIGS.QUANTITY`
- `SECTOR.FIGS.TYPE`
- `SECTOR.LIMPETS.OWNER`
- `SECTOR.LIMPETS.QUANTITY`
- `SECTOR.MINES.OWNER`
- `SECTOR.MINES.QUANTITY`
- `SECTOR.PLANETCOUNT`
- `SECTOR.PLANETS`
- `SECTOR.WARPS`
- `SECTOR.WARPSIN`
- `SECTOR.WARPCOUNT`
- `SECTOR.WARPINCOUNT`
- `SECTOR.EXPLORED`

Known `SECTOR.EXPLORED` values:

- `NO`
- `CALC`
- `DENSITY`
- `YES`

Known fighter type labels:

- `Offensive`
- `Defensive`
- `Toll`
- `None`
- empty string when no fighters are recorded

Friendly fighter owner labels:

- `yours`
- `belong to your Corp`

