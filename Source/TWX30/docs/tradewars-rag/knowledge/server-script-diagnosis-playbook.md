# Server And Script Diagnosis Playbook

Use this page when a TWX/Mombot script did something surprising, stopped, missed a trigger, sent input at the wrong prompt, or failed to react to game activity.

## Evidence Order

Start with the latest actual runtime evidence:

1. Game log for the named game, from the end backward.
2. Debug log for the same game/session, from the end backward.
3. Active triggers shown by `$st` or the debug log.
4. The exact script file that is running, then its includes.
5. TWX27/TWX30 runtime source only after the observed script path is known.

Do not diagnose a script issue from source path alone. The logs tell which prompt existed, what line arrived from the server, what input the script sent, and what trigger was armed.

## Prompt Desync Checklist

When output looks impossible, reconstruct the prompt timeline:

- Last complete server line before the script send.
- Current prompt displayed to the player.
- Actual prompt expected by the next macro token.
- Whether the macro contained embedded `*` Enter tokens, double spaces, or values parsed from a stale variable.
- Whether a partial prompt was treated as a full line.
- Whether local client input, native bot input, or a helper script wrote to the same stream.

Large queued macros are normal in TradeWars automation and should not be treated as the defect. The defect is usually wrong prompt ownership, wrong token construction, stale state, or a runtime dispatch change.

## Trigger Checklist

For each active trigger, answer:

- Is it a text, text-line, text-out, or delay trigger?
- Does it need a full carriage-return-terminated line, or can it fire on a partial prompt?
- Did another trigger with the same name replace it under TWX27 semantics?
- Did an empty text-line trigger consume a complete line before a more specific trigger?
- Does the trigger pattern match the exact stripped or ANSI-preserved server text?
- Does `CURRENTLINE` contain only the current server line?

TWX27 parity matters. Full lines dispatch line-oriented triggers; partial prompts do not become text-line events. Empty text-line triggers are valid. Duplicate trigger behavior must match TWX27-era script expectations unless the incompatibility is intentional and all affected scripts are rebuilt.

## Menu Deafness

When a script opens a menu that silences the client, prompts, fig hits, limpet messages, and other activity should not overwrite the user-facing menu. This is a proxy/client display-routing issue, not a reason to slow the script down.

Useful evidence:

- Game log showing the server text that arrived.
- Debug log showing whether the script or proxy treated the client as deaf.
- Screenshot only as visual confirmation after logs establish the stream.

## Combat And Grid Scripts

For gridding, sweeping, drops, and photons, distinguish these cases:

- Offensive fighters may be removed automatically on entry; a script should not break its path by attacking them like defensive fighters.
- Enemy defensive fighters require the intended attack/drop macro path.
- Aliens can be allowed as targets, but scripts still need guards for alien prompts and continuation output.
- A deployed fighter report is not always an action trigger by itself; scripts may intentionally ignore it.
- Limpet and fighter reports should arrive as their own server lines. If `CURRENTLINE` includes an unrelated prompt, inspect runtime line handling.

For topology answers, regenerate from current `.xdb` and logs. FIGSEC immediately after `>figs` is the highest-confidence source for friendly fighters.

## Resource And Planet Scripts

For colonist, milk, farm, strip, upgrade, merch, and colo scripts:

- Verify the script is at the prompt it thinks it is at before interpreting product or colonist counts.
- A planet being full in one category should not imply all categories are full.
- Same-sector product movement and ore movement are normal script behavior.
- Port selling and upgrading decisions depend on observed port buy/sell state, quantity, MCIC threshold, and actual prompt branch.
- Fast movement should be guarded against server disconnects without eliminating useful burst speed.

## Reconnect And Relog

Relog/reconnect behavior should retry failed initial connections and server disconnects until the relevant relog/native bot scripts are stopped. If relog fires while already inside the wrong server menu or prompt, check startup invocation, reconnect event handling, and landing/citadel helper state before changing the game script.

## Current-State Warning

Sector lists, fighter counts, bubble/deadend membership, MSL membership, current planets, and enemy ownership are snapshots. Every live answer must reload the current game database and logs before using an older corpus record.
