# Mombot Script Standards

## Source And Live Paths

Authoritative Mombot source tree:

```text
<mombot-checkout>/source
```

Live runnable Mombot tree:

```text
<twx-program-directory>/scripts/mombot
```

Top-level `mombot.cts` belongs at the live Mombot root. Mode and command `.cts` files belong under their matching `modes/...` or `commands/...` paths, not at the root.

## Compile And Install

For Mombot source edits:

1. Compile from the Mombot source tree with strict includes.
2. Install the compiled `.cts` to the matching live path.
3. Verify source artifact and live artifact byte-for-byte.

Compile/install status is separate from proving live behavior. A successful compile proves syntax and include resolution, not that a live script run reached the expected prompt path.

## Includes

Includes are textual. A changed shared include such as `player.ts`, `planet.ts`, `ship.ts`, `move.ts`, or `grid.ts` requires rebuilding dependent scripts.

Include statements should be at the bottom of the file. An include inserted mid-file can append routines there and make later script code unreachable.

Include-local labels and variables are namespaced by include basename at compile time. Inside `planet.ts`, a bare call like `gosub :landingsub` resolves inside the planet namespace; from the root script, use `gosub :planet~landingsub` to call that include helper.

## Labels

Labels are only needed for code sections that are called or jumped to:

- `goto`
- `gosub`
- trigger callback
- menu callback
- other explicit runtime entry point

Do not create labels simply to title sequential code blocks.

## Formatting

General script formatting:

- lowercase TWX commands, labels, and variable tokens outside quoted strings
- preserve quoted game text exactly
- indent only `if`, `elseif`, `else`, and `while` bodies
- labels do not create indentation
- put one blank line immediately before a label
- no blank line immediately after a label unless a directly adjacent comment explains it

## Switchboard

Modern Mombot scripts should use switchboard for user-facing bot messages instead of direct ad hoc subspace output when appropriate.

Common compatibility variables to preserve:

- `$bot~user_command_line`
- `$bot~parm1` through `$bot~parm8`
- `$bot~command`
- `$bot~mode`

Native MTC Mombot should mirror script-bot behavior for command parsing and parameter rewriting.

## Diagnosis Workflow

For script issues:

1. Start at the end of the relevant game log and work backward.
2. Inspect the relevant debug log too.
3. Reconstruct current prompt, last server prompt, last script send, active triggers, and caller path.
4. Only then inspect source to explain why the observed path occurred.

Active trigger triage should answer:

- script was waiting for what?
- game was at which prompt?
- could that text appear from that prompt?
- how did the caller reach that wait?

## Common Failure Patterns

- Stale running system scripts can keep old behavior after replacing files on disk.
- Concurrent watcher or helper scripts can stomp shared `$player~...` state.
- Fast batched landing/product macros can desync if a planet ID is malformed or truncated.
- Raw `M <sector>` movement can strand the client at a TransWarp confirmation prompt if it bypasses `:move~twarp`.
- Reusing named triggers without expected replacement behavior can break old scripts under strict duplicate-trigger enforcement.
- `|h` scan suppression without restoring `|` can hide later comm-dependent trigger text.
- A script that silently skips a candidate once may never reconsider it in that run.

