# DEVLOG

Only append. Do not edit old sections. Two samples stay so students can see the format.

Only changes to the game itself are logged: the verb, win and loss, pressure, and what the player can feel.
Site language, diagram styling, and click-to-read-script do not go into an Interaction or a Stage Reflection.

Each gameplay change should add a section `## Interaction NNN — title` (the Agent can append this when it changes the game).
Add `## Stage Reflection NNN — title` only when you ask for one: Keep / Change / Cut, and which AI suggestions you accepted or rejected. That reflection stays on the game.

## Interaction 000 — EXAMPLE (sample, do not delete)

- Date: —
- Who asked: teacher (sample)
- Request: Tighten one tunable and see if it is still the same game.
- What changed: Sample only. The current code was not changed. A real change would touch only one `@tune` field.
- Result: The player's verb did not change. Win and loss did not change. Pressure changed, not the skeleton.

## Stage Reflection 000 — EXAMPLE (sample, do not delete)

### Keep
- A core verb you can say in one sentence, and a clear win/loss.

### Change
- To make it harder, turn an existing `@tune` first. Do not add a new system yet.

### Cut
- No shop, no deep inventory, no optimization that is off-lesson.

### AI
- Accept: tune feel with existing fields; avoid opening new scripts.
- Reject: GraphView, object pools, long hand-written scene YAML. This class is about script relationships and tunable numbers.

## Interaction 001 — Vault levers beside the door, orange levers, street placement fixes

- Date: 2026-11-15
- Who asked: student
- Request: Make the vault door workable, recolour the levers, fix lamp poles hovering off the sidewalk and cheese bobbing into the sidewalk.
- What changed:
  - Lever_A / Lever_B now stand in front of the vault door, one on each side of the doorway (`SRBuild.BuildVault`). Both levers must still be pulled within 2.5 s (`requiredLevers` 2, unchanged).
  - Levers are dark orange when off and bright orange when on (`InteractToggle` off/on colours, set in `SRBuild.BuildLever`).
  - Cheese, levers and spawn points are dropped onto the real ground surface at build time; cheese sits 10 cm higher than before (`CheeseLift` 0.14 m).
  - Street lamps stand on the sidewalk instead of floating over the road edge; their ground light pools sit on the asphalt; trash bins skip spots already taken by a lamp or tree and the cross-street lane (`SRBlock`).
  - Courtyard and back-alley walk colliders match the visible flagstone height (0.05 m).
- Result: The verb (rats collect cheese, cat catches rats) and win/loss did not change. The vault is now reachable and readable at a glance; with both levers next to each other a single quick rat can open the door alone, so the co-op pressure on the vault is lower.

## Interaction 002 — Lever colours flipped, off-state glow

- Date: 2026-11-15
- Who asked: student
- Request: Levers bright orange with a slight glow when off, dark orange when on.
- What changed: `SRBuild` swaps the `InteractToggle` off/on colours (off = bright orange, on = dark orange). New `SRLeverGlow` turns on a faint orange emission while the lever is off and turns it off once pulled.
- Result: Verb and win/loss unchanged. Unpulled levers read as "pull me" from across the alley; pulled ones go dim.

## Interaction 003 — Brighter lever glow, minimap removed

- Date: 2026-11-15
- Who asked: student
- Request: Make the off-lever glow brighter and remove the minimap from the HUD.
- What changed: Off-state lever glow raised to full orange (`LeverOffGlow` in `SRBuild`, default `glowColor` in `SRLeverGlow`). `SRHud` no longer draws the block minimap (cheese dots, rat dots, building outlines).
- Result: Verb and win/loss unchanged. Players lose the at-a-glance cheese and teammate positions, so finding cheese now leans on sniff (R) and ghost marks (Q) — more pressure on exploring.

## Interaction 004 — Single-player cat bot, lever layout by mode

- Date: 2026-11-16
- Who asked: student
- Request: In single player, add a cat bot that paces back and forth and chases the rat once it sees it (adapted from GameTwo's NbCat). Keep the levers beside the door in single player; in multiplayer with two rats, move them to the shed's front corners, a bit farther apart.
- What changed:
  - New `SRCatBot` (host only, single player only): paces the back alley in front of the vault (x 27 to 60) at 1.4 m/s, sees 10 m in a ~140° cone (2.5 m all around) with walls blocking sight, chases the last-seen spot at 3.0 m/s, gives up after 3.2 s unseen, catches within 1.1 m through the normal `SRGame.ServerCatchRat` path. Meows and shows "THE CAT SAW YOU" when it spots the rat.
  - `SRHud`: SINGLE PLAYER sets `SRGame.SinglePlayerRequested`; HOST / JOIN clear it.
  - `SRGame`: turns the bot on only in single player and resets it each round; syncs a lever layout flag so every machine places the levers the same way (beside the door vs. the shed's front corners ~6.2 m apart when two rats are in a multiplayer game).
  - `SRBuild`: builds the hidden `CatBot` and wires both lever layouts into `SRGame`.
- Result: Single player now has a loss condition: the bot catching the only rat ends the round as a cat win. Sprinting (3.9 m/s) always outruns the bot, so stamina is the escape. In multiplayer the vault levers are farther apart, so opening the door alone is harder (still possible for a fast rat).

## Interaction 005 — Solid alley crates and dumpsters

- Date: 2026-11-16
- Who asked: student
- Request: The cat bot could see the rat through the boxes, and the boxes had no collision.
- What changed: `SRBlock.BuildProps` now adds a box collider for every back-alley crate and dumpster (dumpster collider reaches the ground). Layout is unchanged.
- Result: Verb and win/loss unchanged. Crates and dumpsters block movement and the cat bot's line of sight, so they work as hiding spots in the alley.
