# Server Prompts And Menus

## Prompt Forms

Common prompt forms:

```text
Command [TL=00:00:00]:[1284] (?=Help)? :
Computer command [TL=00:00:00]:[1284] (?=Help)?
Planet command (?=help) [D]
Citadel command (?=help)
Corporate command [TL=...]
```

Evidence: `Skill`, `Observed`.

The active prompt determines the next valid input. Headings such as `<Computer>` or `<Take/Leave Products>` are useful context but should not be treated as the final prompt state.

## Global Conventions

- `(?=Help)` indicates that `?` displays help at that prompt.
- Bracketed text is usually the default response.
- `*` in a TWX macro sends Enter and often accepts the default.
- Many prompts are partial lines without a trailing carriage return; this is central to trigger behavior.

## Common Headings

Observed headings include:

```text
<Preparing ship to land on planet surface>
<Take/Leave Products>
<Load/Unload Colonists>
<Re-Display>
<Move>
<Computer>
<Computer activated>
<Computer deactivated>
<Enter Citadel>
<Change Military>
<Drop/Take Fighters>
<Port>
<Attack>
<Thievery>
<Tow Control>
<Planetary TransWarp Drive>
```

Evidence: `Skill`, `Observed`.

## Sector Display

Common field headings:

```text
Sector  :
Beacon  :
Ports   :
Planets :
Traders :
Ships   :
Fighters:
Mines   :
NavHaz  :
Warps to Sector(s) :
```

Example sector fields:

```text
Sector  : 4898 in uncharted space.
Ports   : Bonine Minor, Class 3 (SBB)
Planets : <<<< (E) Evanto >>>> (Shielded)
Fighters: 1 (belong to your Corp) [Defensive]
Mines   : 1 (Type 1 Armid) (belong to your Corp)
        : 3 (Type 2 Limpet) (belong to your Corp)
Warps to Sector(s) :  99 - 2823 - 5774
```

Port class labels use three letters for Fuel Ore, Organics, and Equipment buy/sell status.

## Alien Sector Output

Alien race headings can appear where normal sector display headings appear. Examples:

```text
Ferrengi:
SubterFu:
```

Alien lines can wrap. Continuation lines can contain the ship name and ship type. Scripts must handle comma-formatted fighter counts and parenthesized ship types.

## Fighters

Top-level input:

```text
F
```

Observed branch:

```text
<Drop/Take Fighters>
```

Observed prompts:

```text
Do you wish to (L)eave or (T)ake Fighters? [T] (Q to Exit)
How many fighters do you want defending this sector?
Should these be (C)orporate fighters or (P)ersonal fighters?
Should they be (D)efensive, (O)ffensive or Charge a (T)oll ?
How many Fighters do you want to take (0 Max) [0] ?
```

Known success text:

```text
The Fighters join your battle force.
```

## Mines

Mine control top-level input:

```text
H
```

Observed branch:

```text
<Mine Control>
```

Observed prompts:

```text
Handle which mine type, 1 Armid or 2 Limpet ? :
Should these be (C)orporate mines or (P)ersonal mines?
How many Armid mines do you want defending this sector?
How many Limpet mines do you want defending this sector?
```

Show deployed mines top-level input:

```text
K
```

Observed or script-hint output:

```text
<Mine Scanning>
Mines are in use throughout the Universe.
No Limpet mines deployed
Activated Limpet Scan
```

## Planet Landing

Top-level input:

```text
L
```

Observed flow:

```text
<Preparing ship to land on planet surface>
Land on which planet <Q to abort> ?
Landing sequence engaged...
```

Known failure branches:

```text
That planet is not in this sector.
Invalid registry number, landing aborted.
```

Landing normally reaches the `Planet` prompt. Script macros may immediately enter citadel after landing.

## Planet Prompt

Planet prompt:

```text
Planet command (?=help) [D]
```

Useful inputs:

- `D` or Enter: display planet.
- `Q`: leave planet.
- `C`: enter citadel.
- `A`: take all products.
- `T`: take or leave product.
- `S`: load or unload colonists.
- `M`: change military levels.
- `P`: change population levels.
- `O`: claim ownership.
- `Z`: destroy planet.

## Planet Products

Input:

```text
T
```

Observed branch:

```text
<Take/Leave Products>
Display planet? No
(L)eave or (T)ake Product? [T]
Which product are you leaving?
Which product are you taking?
(1)Ore, (2)Org or (3)Equipment ?
How many holds of Equipment do you want to leave ([255] on board) ?
How many holds of Equipment do you want to take ([255] empty holds) ?
```

Known product-room messages:

```text
There isn't room on the planet
They don't have room for that many
You don't have anything on that planet
```

## Colonists

Input:

```text
S
```

Observed branch:

```text
<Load/Unload Colonists>
Display planet? No
(L)eave or (T)ake Colonists? [L]
Which production group are you changing?
(1)Ore, (2)Org or (3)Equipment Production?
How many groups of Colonists do you want to leave ([255] on board) ?
How many groups of Colonists do you want to take ([255] empty holds) ?
```

Scripts that milk or colo should switch categories when one production group cannot accept more colonists, rather than treating that as all categories full.

## Message Silence

Observed silence toggles:

```text
Silencing all messages.
Displaying all messages.
```

The `|` input toggles the same silence/deaf state as `CN7`. Scripts may use `|h` before holo scanning to keep comms out of parsing, but must restore messages before waiting on comm-dependent triggers such as fighter reports, limpet hits, or saveme messages.

