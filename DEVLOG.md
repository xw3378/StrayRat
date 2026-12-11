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

## Interaction 006 — Single-player level structure (3 streets + 3 fridge levels)

- Date: 2026-11-16
- Who asked: student
- Request: Add six single-player levels based on GameTwo (three on the street, three in the fridge); multiplayer stays one shared world without progression. Linear run, GameTwo-style health, a glowing mouse hole into the fridge guarded by a two-lever gate, and a fridge door that costs 10 health if it sees you. Structure first, polish later.
- What changed:
  - New `SRLevels` (level table), `SRLevelDirector` (single-player flow: load level, health, clear / fail / escape panels, mouse hole, fridge door timer and hit check), `SRMouseHole`, `SRFridge`.
  - `SRCheese` has a `levelMask` (which level(s) or multiplayer it belongs to) and hides its glow when inactive. `SRGame` activates only the current set, and in single player hands cheese-complete and catches to the director instead of ending the round.
  - `SRCatBot` takes per-level speed / sight, freezes during panels and is blind during invulnerability.
  - `SRHud` shows the level, a health bar, the fridge-door warning and the level panels in single player.
  - `SRBuild`: 8 street cheese spots + 6 fridge food spots with masks, three cat bots (west alley, north sidewalk, east alley), the mouse hole with an alcove, gate and two levers at the east end of the alley, and a grey-box fridge (three shelf levels with ramps, cover blocks, swinging door with a spotlight, doorway blocker). `SRBlock` leaves the alley clear of crates past x 100.
- Result: Single player gets a new structure: a linear run Street 1-3, then the fridge, then Fridge 1-3, with health (50, -10 per hit) instead of round-based cat wins. Street threat = cat bots (more, faster, farther-seeing per level); fridge threat = timed door light (hide behind cover). Multiplayer rules are unchanged.

## Interaction 007 — Animated rat model on the player

- Date: 2026-11-16
- Who asked: student
- Request: Connect the imported rat-animated package to the player.
- What changed: Unpacked `RAT.fbx` from `rat-animated/source/RAT.zip` (the zip itself cannot be imported). `SRBuild` now sets the FBX to Legacy animation with its one clip looping, marks `Rat_NRM.png` as a normal map, builds a `RatModel` material from the package textures, and replaces the rat capsule in the player prefab with the skinned model (0.48 m nose to tail, centred, feet on the ground). New `SRRatAnim` plays the run cycle at a rate matched to how fast the rat is actually moving and returns to the first frame when it stops. `SRRole` uses lighter A/B tints when the body is textured.
- Result: Verb and win/loss unchanged. Rats are now visibly animated rats instead of capsules (seen by other players and the cat; your own rat stays hidden in first person).

## Interaction 008 — NEXT panel moved to the top of the screen

- Date: 2026-11-18
- Who asked: student
- Request: Move the text box that explains the next action to the top of the screen.
- What changed: `SRHud.DrawGuide` now draws the NEXT panel at the top centre (3.5% from the top) instead of 70% down. The ghost cheese-mark readout (`DrawGhostMark`) moved down slightly (15% / 18%) so it sits under the panel instead of behind it.
- Result: Verb and win/loss unchanged. The next-step guidance is read at the top of the screen, leaving the lower centre clear for the interaction prompts.

## Interaction 009 — Second sniff trail to the sewer

- Date: 2026-11-18
- Who asked: student
- Request: The sniff (R) should also show a dark brown-orange trail toward the sewers, at the same time as the cheese trail.
- What changed: `SRRat.TrySmell` now spawns two scent lines on one R press: the existing yellow line to the nearest cheese, and a new dark brown-orange line (`sewerScentColor`) to the nearest manhole (`SRManhole.NearestTo`, entrances only). The sewer line is skipped while the rat is already in the sewer and disappears if the rat drops in while it is showing. The two lines wiggle out of phase so they stay distinct. Same cooldown and duration as before.
- Result: Verb and win/loss unchanged. One sniff now answers both "where is cheese" and "where is safety", making the sewer escape easier to find under pressure.

## Interaction 010 — Scent trails start at the rat's feet

- Date: 2026-11-18
- Who asked: student
- Request: Start the smell trails right at the player's feet, on the ground, around the bottom 20% of the screen.
- What changed: `SRRat.TrailStart` casts a ray from the player camera through the screen point at 20% height (new tunable `trailScreenHeight`, default 0.2) and starts both scent lines where it meets the ground under the rat. If the ray misses the ground or lands too close / too far (looking up or straight ahead), it falls back to 0.4 m in front of the feet. Previously the lines started 2 m ahead.
- Result: Verb and win/loss unchanged. Both trails now visibly grow out of the rat's own position, so it reads as the rat following its nose.

## Interaction 011 — Rat vs cat movement, standing idle, permanent ghosts

- Date: 2026-11-18
- Who asked: student
- Request: Rats turn more sharply and accelerate harder than the cat; rat sprint 30% faster than cat sprint but rat stamina 30% less; cat's normal run still faster than the rat's. Rat idle should be a standing pose, not frozen mid-run. Caught rats should not respawn and should look very translucent and white.
- What changed:
  - `SRMover`: movement now has acceleration (rat 30 m/s², cat 12 m/s²) instead of instant velocity, so the rat starts, stops and changes direction much faster. Cat mouse-turn is 0.8× the rat's (`catTurnMultiplier`). Sprint: cat = 3.1 × 1.5 = 4.65 m/s, rat = cat sprint × 1.3 (`ratSprintVsCat`) ≈ 6.05 m/s. Normal speeds unchanged (rat 2.6, cat 3.1).
  - `SRRole`: rat stamina cap = cat's × 0.7 (`ratStaminaMultiplier`): 2.45 s vs 3.5 s of sprint; same regen rate. Ghost rats (seen by others) switch to a translucent white unlit material (`ghostAlpha` 0.22) with no shadow.
  - `SRGame`: new `respawnGhosts` (default off). A caught rat stays a ghost until the round ends; `GhostSeconds` only matters if respawn is turned back on.
  - `SRHud`: the ghost player sees a faint white haze over the whole screen with a whiter edge; the ghost banner says NO RESPAWN THIS ROUND.
  - `SRRatAnim`: when standing still the bones blend back to the model's bind pose (its standing shape) instead of freezing on frame 1 of the run cycle (`standWhenIdle`, `idleBlendSpeed`). Max playback rate raised to 2.6 for the faster sprint.
- Result: Verb unchanged. Win/loss rule text unchanged (cat still wins when both rats are ghosts), but losing a rat is now permanent for the round, so the cat's win gets easier and the surviving rat carries the round alone. Chases now favour the rat in bursts (sharp turns, short fast sprint) and the cat over distance (higher base speed, longer stamina).

## Interaction 012 — Green spill trap (and Join screen fix)

- Date: 2026-11-21
- Who asked: student
- Request: One well-hidden collectible per level that the rat can pick up and use at any time to slow the cat: once dropped, the cat is stuck for 2 s inside a 2 m radius while rats can still move, shown as a bright green liquid spill. Also lower the Join Game text so it doesn't overlap the title block.
- Decisions (asked the student): lingering trap (spill stays ~6 s, first cat to step in is stuck 2 s, then it's used up); one pickup per multiplayer round, first rat to find it gets it; a rat keeps the spill when caught, so a ghost can still pour it; F to pour.
- What changed:
  - New `SRSpill` (attached to the SRGame object at runtime, no scene rebuild needed). Hiding spots: Street 1 behind the west-alley dumpster at x 4; Street 2 under the west-end bench on the north sidewalk; Street 3 behind the dumpster next to the courtyard exit; multiplayer behind the far-west alley dumpster. Fridge levels get none (no cat there). Living rats pick it up by touching the small green bottle (faint green glow); F pours a 2 m irregular bright-green puddle with a brighter rim marking the trap edge and a green glow.
  - `SRGame` holds the bottle state (available + position) and the spill RPCs; the bottle resets with each level / round (`ServerApplyCheeseSet`). `SRRole` adds `HasSpill` and `Stuck`. `SRMover` zeroes a stuck cat's movement (it can still look around); `SRCat` and `SRCatBot` can't catch while stuck. `SRHud` shows "GREEN SPILL · PRESS F", the F hint, pickup / pour / trap toasts, and "STUCK IN THE GREEN SPILL" for the cat player.
  - Lobby: Join form moved from 65% / 71% to 70% / 76% of screen height so it clears the credits line.
- Result: New rat verb: pour a spill (one use per level / round). Win/loss unchanged. Gives a rat being chased one guaranteed escape if it can lead the cat into the puddle, and rewards exploring the alley / sidewalk corners.

## Interaction 013 — Alerts flash in the top task box

- Date: 2026-11-22
- Who asked: student
- Request: Instead of pop-up text in the middle of the screen, show it in the top task box, flashing a colour; e.g. when the cat sees the rat the box flashes red and says "The cat saw you. Run!" for 6 seconds, then goes back to the task.
- What changed: `SRHud.Toast` now takes an alert kind (Info = yellow, Danger = red, Good = green, Spill = bright green). In game the NEXT panel becomes an ALERT panel: it blinks the colour three times, keeps a light tint, shows the message (text after "·" goes on the small second line), and fades back to the normal task after `alertSeconds` (6 s). The newest alert replaces the previous one. The middle-of-screen strip is only used before a role is assigned. Cat bot spotting now says THE CAT SAW YOU. RUN! in red; health loss, death and ghost messages are red; cheese messages green; spill messages bright green. A stuck cat player sees a green STUCK IN THE GREEN SPILL panel for exactly as long as it is stuck (replaces the old middle prompt); rats' "THE CAT IS STUCK" alert lasts only as long as the cat is stuck.
- Result: Verb and win/loss unchanged. Warnings appear where the player already looks for what to do next, and the cat-spotted warning reads instantly from colour alone.

## Interaction 014 — Ghost prompt in the top box (red, then white) with ghost tasks

- Date: 2026-11-22
- Who asked: student
- Request: The ghost prompt should flash red before turning white, and explain what ghosts should do.
- What changed: `SRHud` no longer draws the mid-screen "YOU ARE A GHOST" banner. When your rat is caught the top task box flashes red for 2 s (CAUGHT · YOU WERE CAUGHT · YOU ARE A GHOST NOW · NO RESPAWN THIS ROUND), then fades to white over 0.6 s and stays white (label GHOST) for the rest of the round. Its text is now a context task (`GhostTask`): holding the green spill → pour it in the cat's path; within 3 m of a lever → pull it for your partner; otherwise → scout for your partner (Q mark cheese, T warn, R sniff); no living rat left → round almost over. The right-hand line shows the partner's distance / direction, or turns red with "CAT IS N M FROM RAT X" when the cat is within 10 m of the partner. Other alerts still flash over it and then return to white.
- Result: Verb and win/loss unchanged. A caught player immediately understands the change and gets a concrete job instead of a list of keys.

## Interaction 015 — Cross-street sidewalks south of the back alley

- Date: 2026-11-22
- Who asked: student
- Request: Some areas, mostly around the back alley, are missing a sidewalk.
- What changed: `SRBlock.BuildBuildings` built the far alley row (row B) right up to the cross-street road edge (x 46 / 56), so its houses sat on top of both cross-street sidewalks south of the alley. Row B now stops at the sidewalks (x 42.5 / 59.5), the same as the near row. Needs `Stray Rat/Build Scene (3P)` to rebuild the scene; because the block generator shares one random seed, row-B house sizes and the random back-alley crate positions will come out slightly different.
- Result: Verb and win/loss unchanged. The cross street keeps its sidewalks on both sides all the way past the alley.

## Interaction 016 — Back-alley sidewalks and flickering walls

- Date: 2026-11-22
- Who asked: student
- Request: Add sidewalks to the back alley that cover every building size; walls look glitchy when walking past them — find the cause.
- What changed:
  - `SRBlock.BuildAlleyWalks` (new): 1.2 m raised sidewalks (same height as the street curbs) on both alley sides. North side: one segment per south-row house, laid along that house's actual back wall, so deep and shallow houses each get a walk and the curb steps where depths change. South side: along the row-B fronts, with gaps at the storage room and the mouse hole. Colliders added.
  - Dumpsters now sit just outside the north curb of the house behind them (`AlleyBackAt`), so they never end up inside a deep house; crates only spawn on the alley lane between the two curbs.
  - `SRSpill`: "behind the dumpster" hiding spots now find the actual dumpster at that x at runtime and put the bottle on the sidewalk between it and the wall.
  - Flicker fix (z-fighting): house plinths and cornices ended exactly on the back-wall plane, and neighbouring houses' plinths / cornices overlapped on the same front plane. Plinths and cornices now stick a few cm past the back wall, and every other house pushes them out 1.2 cm more so neighbours are never coplanar.
  - Needs `Stray Rat/Build Scene (3P)`.
- Result: Verb and win/loss unchanged. The alley reads as a street with walkways; the bottom 60 cm of the alley walls (rat eye height) and the roof cornices no longer flicker.

## Interaction 017 — Enterable stores: 3 per level, rats only, scent through the door

- Date: 2026-11-22
- Who asked: student
- Request: Store entrances were bugged (rats couldn't get in). Rats can enter, cats can't (too big). Only 3 enterable stores per level, a different 3 each time: one holds the cat-stopping green spill, two hold cheese (in the middle of the store for now). Cheese stores should show a visual hint by having the cheese smell flow out through the entrance; the spill store gets no smell and no obvious hint.
- Cause of the bug: every street-front shop had a glass door drawn on its facade, but the door bottom sat on top of a 60 cm stone plinth (`Storefront` used the 0.60 m window sill as the door bottom) and the whole house had one solid `BoxCollider`, so the doors looked enterable but were walls. Only the supermarket and butcher were really hollow, and cats could walk in there too.
- What changed:
  - `SRBlock`: street-front shop doors now come down to the shop floor (0.175 m), with the plinth / sill / bottom trim split at the door, a threshold stone and floor patch through the wall. Those houses now get hollow ground-floor colliders (walls, glass front with a door hole, lintel, floor, plus colliders for the shelves / counter / window displays inside). Window displays leave a lane behind the door, and a counter that would block the door in a narrow shop moves to the far side (same random sequence, so the rest of the street layout doesn't change). Every shop, supermarket and butcher included, is registered in `SRBlock.Stores`.
  - `SRBuild.BuildStores` (new): per store, a separate glass door leaf with a collider (hinge, kick plate, lower / upper glass, push bar), a "cat bar" collider just outside the door, and an `SRStore`. For the supermarket and butcher it takes over the sliding door and adds a full-door blocker plus two "jam" plates.
  - `SRStore` (new): three modes per store. Closed: door shut. Cheese: the door swings ajar 24° (about a 0.5 m gap), and 3 yellow scent wisps drift from the cheese out through the door onto the sidewalk (rats and spectators only, never the cat). Spill: the door looks shut, but its kick plate and lower pane are missing (a 0.42 m slot a rat can crawl under) and a few glass shards lie inside. There's no scent. The sliding doors only open a 0.44 m crack, only for rats, and the spill one only when a rat is right at the door. Rats ignore the cat bar (`Physics.IgnoreCollision`, refreshed every 0.3 s); cats, player or bot, are blocked.
  - `SRGame`: new `_storeLayout` NetworkVariable. Every street level / multiplayer round, `ServerApplyCheeseSet` picks 3 new stores (none repeated from the last pick, kept 14 m apart when possible), puts every cheese back at its scene position, then moves two of that level's cheeses into the two cheese stores (sidewalk cheeses first, the storage-room and mouse-hole cheeses last). Cheese totals per level are unchanged. Fridge levels close all stores.
  - `SRSpill`: the bottle goes to the centre of the spill store (falls back to the old hiding spots if no store is open).
  - `SRCheese`: position is now a NetworkVariable (late joiners see moved / dropped cheese in the right place), and cheese returns home on level change / restart. A cheese dropped by a caught rat used to stay where it fell into the next round.
  - `SRRat`: the R cheese trail goes to the door first, then through it, when the nearest cheese is inside a store and the rat is outside.
  - `SRCatBot`: won't step into a store, and turns around on patrol. It loses sight of a rat hiding inside and gives up.
  - `SRAutoDoor`: `locked`, `ratsOnly`, `maxTravel`, `senseScale` fields for `SRStore`.
  - Needs `Stray Rat/Build Scene (3P)`, then `CGDD/Export Trace Docs`.
- Result: Win/loss unchanged (same cheese counts). Verb unchanged (move / sniff / collect), but stores are now a rats-only safe space and a place to search. Cheese stores read from the street (open door + scent); the spill store is a reward for checking doors up close.

## Interaction 018 — Rat / cat body sizes, no door scent, store puzzles per level

- Date: 2026-11-22
- Who asked: student
- Request: The rat couldn't fit through the ajar door crack. Make the rat slightly smaller and the cat slightly larger so only the rat fits. Remove the scent wisps coming out of the door; only the R trail should lead to stores. Add store puzzles: Street 1 = shelf maze, crate staircase, pesticide spray (reusing the fridge-door logic); Street 2 = lights-out store, harder spray, harder maze; Street 3 = hardest spray, two-lever cage, harder noisy floor.
- Cause of the tight crack: the ajar door's free edge came within about 0.21 m of the inside corner of the front wall's collider, while the rat (radius 0.11) needed about 0.24 m.
- What changed:
  - `SRMover.SetRoleBody`: the CharacterController is now sized by role. Rat is radius 0.08 / height 0.30, cat is radius 0.20 / height 0.50 (both used to be 0.11 / 0.34). `SRRole` scales the visible bodies to match (rat 0.9×, cat 1.12×).
  - `SRStore`: the cheese-store door opens 32° (about 0.26–0.38 m clear: rat diameter 0.16 fits, cat 0.40 doesn't). The supermarket / butcher crack is 0.30 m. Scent wisps removed. These fields were renamed (`ajarAngle`, `jamWidth`) so values saved in the scene don't override the new defaults. The layout code now also carries the puzzle set. Only street shops wide and deep enough for a puzzle are picked, so the supermarket and butcher stay closed (their food can't be reached for now).
  - `SRStorePuzzle` (new): builds the puzzle in the zone behind the counter. The same seed is used on every machine, and the server alone decides hits, levers and noise.
    - Street 1: shelf maze (1.2 m cells, some passages crawl under shelves) [cheese]; pesticide spray (one nozzle, every 7 s, 2.5 s red-light warning, wide crate cover) [cheese]; crate staircase (only one path of 0.18 m steps reaches the 1 m platform) [green spill].
    - Street 2: lights-out store (papered windows, black liners, cheese glow off, random dark crate field; navigate by R) [cheese]; spray with two nozzles, every 5.5 s, 2 s warning, narrower cover [cheese]; dense maze (0.85 m cells) where every passage is a crawl-under [green spill].
    - Street 3: spray with three nozzles, every 4.5 s, 1.5 s warning [cheese]; noisy floor of cans and foil with one winding quiet path, where any step on a noisy tile clatters and the nearest cat bot with a clear line runs to the shop door and guards it for 6 s [cheese]; two-lever cage, where levers at opposite ends of a zig-zag of shelves must both be pulled within 6 s to raise the gate [green spill].
    - Multiplayer uses the Street 3 set. A spray hit knocks the rat out of the shop instead of costing health.
  - Spray hits use the fridge rule: one check per burst, a line from the nozzle to the rat's eye, and in single player −10 health through `SRLevelDirector.ServerHazard`.
  - Picking up cheese or the spill inside a store now needs a clear line (no grabbing through shelves, cage bars or the platform edge).
  - `SRCatBot.Investigate`: runs to a point, guards it, then gives up. `SRGame` gets `PuzzleBits` plus a puzzle event ClientRpc and a lever ServerRpc path through `SRRat` (E near a store lever).
  - No scene rebuild needed for this one (puzzles are built at runtime). Run `CGDD/Export Trace Docs`.
- Result: Win/loss unchanged. New rat verbs inside stores: timing runs between spray bursts, crawling under shelves, climbing crate steps, sneaking on quiet tiles, pulling levers. The cat is now physically too big for shop doors, as well as being blocked by the cat bar.

## Interaction 019 — Maze in the supermarket, lights-out in the butcher, guard cat for the noisy floor

- Date: 2026-11-22
- Who asked: student
- Request: Don't close the supermarket and butcher. Use them for the shelf maze and the lights-out puzzle, building on their existing layout (more shelves allowed). Fix the cat-pathfinding problem: instead of the nearest cat walking over, spawn a cat bot across the street that paces in front of the store, for 10 s instead of 6 s. The bigger cat may be blocked between alley crates, but not on its main path; move crates if it is.
- What changed:
  - `SRStore.PickLayout`: when a level's first cheese puzzle is the shelf maze (Street 1), that slot is always the supermarket; when it's lights-out (Street 2), it's always the butcher. The other two stores are still drawn from the street shops. `SRStore.IsAuto` / `IsMarket` (the wider of the two sliding-door shops is the supermarket).
  - `SRStorePuzzle.BuildMarketMaze`: keeps the supermarket's three 1.46 m aisle shelves and side corridors and adds four 0.9 m shelves. A crawl-under across the left side corridor gives a short cut; a solid wall across the right side corridor at row 2; crawl-unders in the middle of aisle 1 and the right part of aisle 2. Cheese at the right end of aisle 2, more than 1.4 m past the last crawl-under so it can't be grabbed through the gap.
  - `SRStorePuzzle.BuildButcherDark`: the blackout (now a shared `Blackout(ceilingHeight)`, lowered to 2.3 m here to hide the butcher's hanging lamps) plus four dark 0.9 m shelves around the existing counter, tray table, chopping block and crate. Two dead-end pockets; the back row only opens at the far left; cheese at the back right. Realtime lights inside a blacked-out store are switched off while the puzzle is up.
  - Noisy floor: the clatter no longer calls a patrolling bot. In single player, `SRStorePuzzle.AlertCats` clones a cat bot on the opposite sidewalk (z ∓4.8). It walks straight across the road (no buildings in the way), paces ±1.8 m in front of the shop door for `guardPaceSeconds` (10 s, timed from when it arrives), then walks back and despawns. Another clatter while it's there restarts the 10 s. It sees and chases rats like any other bot. `SRCatBot.BeginGuard` / `ExtendGuard`. Multiplayer: the cat player still just "hears" it.
  - Alley crates: flood-filled the rebuilt scene for a 0.21 m vs 0.11 m cat. Every main route stays connected (both alley ends and the middle, mouse hole, courtyard, cross street north and south). The bigger cat only loses small pockets behind the dumpsters and right beside some crates, which become rat hiding spots. No crates moved.
- Result: Win/loss unchanged. The supermarket and butcher are back in play (their food can be reached on the levels where they're open). A clatter now reliably brings a cat to the door.

## Interaction 020 — Supermarket maze without crawl gaps; carrying cheese down the manhole

- Date: 2026-11-22
- Who asked: student
- Request: The supermarket's crawl-under gaps were too low for the rat, so remove them. In multiplayer, after picking up cheese and getting sprayed out of the store, the cheese seemed to vanish (not carried, not back in the store), and there seemed to be no way into the sewer.
- Findings: the editor log for that session shows `Rat A 叼起奶酪 Cheese_1` and then no drop, catch or round restart, so the server still had the cheese in the rat's mouth. The real bug was `SRRat.TryContext`: while carrying, E only checked the sewer stash and returned before the manhole check, so a rat carrying cheese could never go down a manhole and could never score in multiplayer. This was there before the store work. Single player never hit it because cheese is collected instantly there.
- What changed:
  - `SRStorePuzzle.BuildMarketMaze`: the two crawl-unders in the aisles are gone; the left-corridor one is now a solid shelf. The route is an S: front area → right corridor → aisle 1 to the far left → left corridor → aisle 2 to the right end.
  - Street-shop mazes: crawl gap raised from 0.38 m to 0.45 m.
  - `SRRat.TryContext`: while carrying, E near a manhole / ladder now travels (the stash still takes priority when you're at it). `SRHud` shows "E ENTER THE SEWER · CARRYING CHEESE" there.
  - Spray knock-out in multiplayer: the toast now says "YOU STILL HAVE THE CHEESE" when carrying, and the hit is logged.
- Result: Win/loss unchanged. Multiplayer's carry-to-stash loop works again.

## Interaction 021 — Can clank sound on the noisy floor

- Date: 2026-11-22
- Who asked: student
- Request: The noisy-floor puzzle made no sound; play the supplied tea-cup clank when the rat steps on noisy tiles.
- What changed: added `Assets/Resources/StrayRat/CanClank.mp3` (freesound "tea cup clank", 1.07 s). `SRStorePuzzle.ServerTickNoisy` now sends a clatter event every time a moving rat steps into a new can tile (and every 0.45 s while it keeps moving inside one). Every machine plays the clank as a 3D sound at that tile (audible up to ~22 m, slight random pitch) and the cans jump. Calling the guard cat and the "CLATTER! · THE CAT HEARD THAT" alert are still limited to once per `clatterCooldown` (2 s).
- Result: Verb and win/loss unchanged. Each wrong step is now audible, so the rat learns the quiet path by ear.

## Interaction 022 — Squeak radar, stash scent, top-of-screen alerts, gate snacks, cheese audit, alley floor, edge barriers

- Date: 2026-11-23
- Who asked: student
- Request: Remove the brown sniff trail to the sewer; underground, the sniff should be a yellow trail to the stash. Put 3 cheese in the stash from the start. Move the bottom-of-screen alerts and chat to the top, flashing when temporary. A rat knocked out on the way out of a store drops its cheese where it was hit. Put stamina food behind the two-lever gates (shed / mouse-hole gate), with cheese sometimes there at random. Guarantee the right cheese count per round (last playtest said 2/3 with no third cheese visible). Close the gaps between the back-alley sidewalks and the alley floor. Add invisible barriers at the map edges. Add a left-click squeak that shows a 2 s minimap of all rats to every player (the cat also sees itself), then flashes away. Add sounds for the squeak and the pesticide spray (spray sound 0.65 s before to 0.4 s after the burst).
- Findings:
  - Alley gaps: `SRBlock.NorthFront` is 6.6 (the comment still said 9.0), so south-row houses end at z -16.6..-19.8 while the alley flagstone stopped at z -19. Where a house back was north of about -17.8, the 1.2 m back-walk ended short of the flagstone and the fallback ground showed through.
  - Off-world: the cross street runs to z +30 / -40 but the houses beside it are only 10–13 m deep, so a player could walk behind the north row or behind south row B.
  - Missing cheese: in multiplayer the third cheese always sat inside the shed behind the two-lever door, so it can look like there is no third cheese. Separately, the HUD count and each cheese's own state were two separate records with nothing checking them against each other.
- What changed:
  - `SRRat`: one yellow scent trail. Above ground it goes to the nearest cheese (still routed through store doors); in the sewer it goes to the stash. Left click = squeak (`squeakCooldown` 5 s, ignored while the ghost chat box is open).
  - `SRCheeseStash.startingPile` = 3 decorative wedges always lit; stored cheese lights the next wedges. `ServerSetCount` for the audit.
  - `SRHud`: interaction prompts, ghost chat, the chat input and the ghost cheese mark now stack under the NEXT panel at the top. Temporary ones (chat lines, ghost mark, pre-role toasts) flash three times like the ALERT panel and fade out. Left column shows the squeak cooldown. Squeak minimap bottom-right: street outline, rats A/B (ghost tint, hollow = in the sewer, ring = who squeaked, outline = you), and the cat only on the cat's own screen. 2 s steady (`squeakMapSeconds`), then 0.9 s flashing.
  - `SRGame`: squeak ServerRpc (server checks it's a rat, 1.5 s server-side cooldown) → ClientRpc plays `Resources/StrayRat/RatSqueak.mp3` (half-3D, audible map-wide) and opens the minimap on every screen. Multiplayer third cheese: `gateCheeseChance` 0.5 puts it behind one of the two gates (shed or mouse-hole gate, picked at random); otherwise it goes to the open back-alley spot. A once-a-second server audit treats the cheese states as the truth: a cheese marked carried that no rat holds drops back to the ground, a cheese out of the world goes home, cheese left = active − stored, the stash pile is synced, and the rats win if everything is stored. A warning is logged if a multiplayer round doesn't have exactly 3 active cheese.
  - `SRStorePuzzle`: a multiplayer spray hit on a carrying rat drops the cheese at the rat's position inside the store before knocking it out ("YOU DROPPED THE CHEESE"). The spray sound (`Resources/StrayRat/PesticideSpray.mp3`, 3D at the nozzles) starts `sprayLeadIn` 0.65 s before the burst (timed from the warning event) and stops `sprayTail` 0.4 s after it, with a short fade.
  - `SRFood.KindSnack`; `SRBuild.BuildGateFood`: one produce snack inside the shed and one in the mouse-hole gate alcove (kept 0.9 m from the hole). Also records the two gate cheese spots into `SRGame.gateCheeseSpots`.
  - `SRBlock`: alley flagstone (mesh and collider) widened north to z -16.2 (`AlleyFloorNorth`) under the three south-row building runs (not the courtyard or the cross street, which have their own ground).
  - `SRBuild.BuildBounds`: invisible walls along the outer edge of both cross-street sidewalks (north: z 6.6..30; south: z -27..-40, leaving the alley crossing open), plus backstops behind the north row (z 20.2) and row B (z -39.6).
  - Needs `Stray Rat/Build Scene (3P)` (gate food, gate cheese spots, alley floor, barriers), then `CGDD/Export Trace Docs`.
- Result: Win/loss unchanged. New rat verb: squeak, which helps the team regroup but shows everyone's position to the cat too. Sniff is now "where's cheese" above ground and "where's the stash" below. The two-lever gates always pay out (stamina), and sometimes hold the third cheese.

## Interaction 023 — Squeak map shows only the squeaker + you; prompts merged into the top box

- Date: 2026-11-23
- Who asked: student
- Request: The squeak should reveal only the squeaking rat to everyone, with each player also seeing their own position. Bottom-of-screen action prompts should go into the top alert box rather than a separate box under it. The student picked these options when asked: the squeaker's dot tracks them live while the map is up, ghosts can still squeak, the action prompts and the ghost cheese mark merge into the top box, and an alert takes priority over a prompt. Chat, the chat input and the controls line go back to where they were originally.
- What changed:
  - `SRHud` squeak minimap: rebuilt every frame from two entries: the squeaking rat (live position, with the pulsing ring) and the viewer (rat or cat), outlined as YOU. The other rat and the cat no longer appear on anyone else's map.
  - `SRHud.DrawGuide`: the order is cat stuck / just caught → ALERT toast → ghost MARK (flashes, live distance and bearing for 9 s) → ACTION prompt (`E ENTER THE SEWER`, `E STORE THE CHEESE`, `E EAT`, `TOO NARROW FOR A CAT`…, with the task moved to the small line) → normal NEXT task. `Prompt()` now only records the text.
  - Ghost chat (bottom-left, still flashes when it arrives), the chat input (bottom centre) and the pre-role toasts (screen centre) are back in their original places.
- Result: Win/loss and verbs unchanged. Squeaking now only gives away the rat that squeaks.

## Interaction 024 — Action prompt split back out, spray alarm, original-style squeak map, north back-alley floor

- Date: 2026-11-23
- Who asked: student
- Request: Undo merging the action prompts into the top box (back to a separate prompt under the task/alert box). Play the supplied warning alarm while the pesticide spray's red lights flash. Make the squeak minimap flash only once before it disappears, and reuse the original minimap (removed in Interaction 003) instead of the new one. Extend the back-alley flooring behind the north buildings too.
- What changed:
  - `SRHud`: the NEXT/ALERT box is back to tasks and alerts only. Action prompts (`E ENTER THE SEWER`, `E STORE THE CHEESE`, `E EAT`…) are their own dark plate just under it (`DrawPromptPlate`), with the ghost cheese mark below that (still flashes on arrival).
  - `SRHud.DrawSqueakMap`: rebuilt in the style of the old `DrawRadar`: bottom-right, 220k wide, black 52% panel, thin amber border, small title above, faint amber blocks for the streets / alley / courtyard, square dots (white = you, green = rat, pale blue = ghost, red = cat), plus a thin ring on the rat that squeaked. The projection is updated to the regenerated block (x -26..120, z -40..30). Content is unchanged (squeaking rat live + your own position). It shows for 2 s, goes dark for 0.15 s, comes back for 0.3 s, then disappears (one flash).
  - `SRStorePuzzle`: `Resources/StrayRat/SprayAlarm.mp3` (3.3 s, looped if the warning is longer) plays at the nozzles from the moment the red lights start flashing and fades out over 0.1 s when the burst fires. `alarmVolume` 0.55 (the clip is about 20 dB louder than the spray hiss).
  - `SRBlock`: flagstone floor (mesh and collider, y 0.05) behind both halves of the north row, z +15.2..+27 (`NorthAlleyNear` / `NorthAlleyFar`), leaving the cross street out. `SRBuild.BuildBounds`: the north backstop moved to the outer edge of that floor (z +27.3). The cross-street barriers still keep players out of this area.
  - Needs `Stray Rat/Build Scene (3P)` for the floor, then `CGDD/Export Trace Docs`.
- Result: Win/loss and verbs unchanged.

## Interaction 025 — Action prompt aligned with the task box, sniff/squeak hint, bigger squeak map

- Date: 2026-11-23
- Who asked: student
- Request: Left-align the action prompt with the task box, add small text in it explaining R to sniff and left click to squeak, and make the minimap 50% bigger.
- What changed: `SRHud.DrawPromptPlate` now starts at the task box's left edge (same `cw` width calculation as `DrawGuide`). For rats it adds a small dim second line, "R SNIFF · LEFT CLICK SQUEAK", and returns its height so the ghost mark stacks below it. `DrawSqueakMap` is 330k wide (was 220k), with 1.5× dots, ring and title text.
- Result: Win/loss and verbs unchanged. No scene rebuild needed.

## Interaction 026 — CONTINUE button after a round, cans show the rat on the cat's minimap

- Date: 2026-11-23
- Who asked: student
- Request: Replace the automatic restart after a round with a clickable continue button. When a rat steps on the noisy-floor cans, show that rat on the cat's minimap.
- What changed:
  - `SRGame`: `ServerEnd` no longer starts a restart timer. `RequestContinue` → ServerRpc → `ServerRestart`; any player's click restarts the round for everyone. Clicks in the first `continueDelay` seconds (1.5 s, replacing `restartSeconds`) are ignored, so a cat mid-catch or a rat mid-squeak doesn't skip the results.
  - `SRHud.DrawRoundEnd`: an orange CONTINUE button replaces the countdown. It's greyed out during `continueDelay`.
  - `SRStorePuzzle`: the clatter event now carries the stepping rat's client id. On the cat's machine, every clank calls `SRHud.OnCanClatter`, which shows the squeak minimap titled "CANS · RAT A/B" with that rat (live) and the cat. It stays up while the rat keeps walking on cans.
- Result: Win/loss unchanged. The cat gets a location read from the noisy floor in addition to the guard bot / "heard" cue.

## Interaction 027 — Grey puzzle shelves no longer flicker

- Date: 2026-11-23
- Who asked: student
- Request: Make the store's collision walls invisible to stop the flickering. When asked, the student said they meant the grey shelf puzzle walls.
- Cause: puzzle shelves are laid out on the store's clear floor area, so the edge rows (and some posts) sit half inside the store's own side / back walls or wall shelves. Overlapping surfaces that close together z-fight.
- What changed: `SRStorePuzzle.HideShelvesInsideShop` runs after every puzzle build. It checks each grey shelf piece (Shelf / Kick / Lip / Post / Crawl / DarkShelf) for overlap with the store's existing static colliders (walls, fixtures, counters; not the floor, not network objects, not the puzzle itself). If at least 35% of the piece's volume is inside one, its renderer is turned off and its collider is kept. Free-standing shelves, and shelves that only butt into a wall at one end, are still drawn, so the maze stays readable. The count of hidden pieces is logged per store.
- Result: Win/loss and verbs unchanged. No scene rebuild needed.

## Interaction 028 — Face the store after a spray, thinner shop walls, snacks grow max stamina, sniff/squeak backing, carry-aware sniff

- Date: 2026-11-23
- Who asked: student
- Request: A rat sprayed out of a store should face the store. Halve the building walls to fix the exterior skin / interior wall overlap. Each stamina food raises max stamina by 20. Remove the sniff/squeak hint from the action prompt and put a lighter translucent box behind the top-left sniff/squeak lines. Sniff should lead to the stash when carrying cheese, otherwise to the nearest collectible cheese. When asked, the student chose: no cap and reset each round, keep the 80% refill on top, route the trail through the manhole/ladder when the target is on the other level, and halve the shop interior walls only.
- What changed:
  - `SRStorePuzzle`: the spray knock-out teleport uses `-Store.forward` for the yaw, so the rat lands outside the door facing it.
  - `SRBlock.ShopInnerWall` = 0.15 (was 0.30) for the street shops' white interior side/back walls (`ShopShell`) and their side-wall colliders (`StoreColliders`, so `RoomMin` / `RoomMax` grow by 0.15 per side). The supermarket / butcher shells are unchanged.
  - `SRRole`: networked `_staminaBonus` (points). `SprintMaxSeconds` = base × (1 + bonus / 100). `ServerRefillStamina` adds `staminaPerSnack` (20) to the max, then refills 80% of the new max as before. `ServerClearStaminaBonus` is called on role assignment, on round restart (`SRGame`) and on single-player level load (`SRLevelDirector`), but not on a single-player catch. HUD stamina reads "current / max" in points (e.g. 87/120), and the max turns green when above 100.
  - `SRHud`: the action prompt no longer has the hint line. The rat's "SNIFF READY · R / SNIFF IN x" and "SQUEAK …" lines sit on a 38%-black box (the task box is 58%). The green-spill line moved below the box.
  - `SRRat.ScentTarget`: carrying → stash; not carrying → nearest cheese on the ground. If the target is on the other level (surface ↔ sewer, including cheese dropped in the sewer), the trail goes to the manhole (on the surface) or ladder (in the sewer) with the shortest total route (`SRManhole.BestRoute`: walk to it + from its landing point to the target). After changing level, the next R points at the target itself.
  - Needs `Stray Rat/Build Scene (3P)` for the walls, then `CGDD/Export Trace Docs`.
- Result: Win/loss unchanged. Eating now builds a longer sprint over the round, which rewards detours to shops and gates.

## Interaction 029 — Multiplayer fixes: Rat B squeak, HUD game lookup, sniff/squeak moved next to the action prompt

- Date: 2026-11-24
- Who asked: student
- Request: In a multiplayer test, the top-left cheese counter disappeared, Rat B couldn't squeak, and the end-of-round screen never appeared. Move the sniff/squeak text from the left column to a right-aligned line in the same row as the left-aligned action prompt. When asked, the student chose: right edge of the task box, always shown (even with no action prompt), one line. All players were on the same build, and everyone saw the bugs (host too).
- What changed:
  - `SRRat`: squeaking sends `RequestSqueakServerRpc` on the rat's own player object, which then calls `SRGame.ServerSqueak(OwnerClientId)` on the server. Before, the request went through the `SRGame` scene object and was silently dropped whenever the client's `SRGame.Instance` was missing or not spawned. The cooldown now starts whenever the request is sent. Squeaks are still refused after the round ends.
  - `SRGame`: removed `RequestSqueak` and its ServerRpc; `ServerSqueak` is public and checks `IsSpawned`. `Instance` is set again in `OnNetworkSpawn`. If it is ever empty, it looks the object up again (prefers a spawned one, at most every 0.5 s), so the cheese counter and the round-end panel no longer fail just because the static reference was cleared.
  - `SRHud`: the rat's "SNIFF READY · R / SNIFF IN x" and "SQUEAK READY · LEFT CLICK / SQUEAK IN x" are one line on a dark plate (same style as the action prompt, accent bar on the right), right-aligned to the task box's right edge on the action prompt's row. The plate matches the prompt's height, keeps a fixed width so the countdown doesn't jitter, and is always shown for rats. Ready abilities are amber; ones still cooling down are dim. The green-spill line moved up into the freed left-column slot. A one-time `[SR] HUD: SRGame …` warning is logged if the HUD can't find a spawned `SRGame` 3 s into a game, for diagnosis.
- Result: Win/loss and verbs unchanged. Needs `CGDD/Export Trace Docs`; no scene rebuild.

## Interaction 030 — Can-store cheese never spawns inside the walls

- Date: 2026-11-24
- Who asked: student
- Request: In the can (noisy floor) store puzzle, the cheese could spawn inside the visible wall border; stop that. (Also asked where the green spill is in multiplayer — answered, no change.)
- Cause: `SRStorePuzzle.BuildNoisy` spreads its 0.6 m grid across the full shop width and put the goal (the cheese) in whichever back-row cell was farthest along the maze. That was often an outer column, whose centre is only about 0.3 m from the wall face, so the cheese sank into the white wall / wall shelving.
- What changed: the goal now skips the two outer columns and any cell where a 0.6 × 0.35 × 0.6 m box above the floor overlaps the shop's own static geometry (walls, wall shelves, counters; same filter as `IsShopGeometry`). It searches the last three rows, back first, picking the farthest-along clear cell. The quiet path is traced from that cell. If none qualifies, it falls back to the middle column of the back row and logs a warning. Geometry is identical on every machine, so every machine builds the same path.
- Result: Win/loss and verbs unchanged. No scene rebuild needed.

## Interaction 031 — Ghost chat works (Enter / Esc, reaches everyone), lighter ghost haze

- Date: 2026-11-24
- Who asked: student
- Request: In multiplayer, the ghost rat's white haze is too strong; make it 30% weaker. Ghost chat didn't work: Enter didn't send, Esc didn't close, and messages never appeared on other players' screens.
- Cause: `SRHud.DrawChatInput` checked for Enter / Esc after drawing the `GUI.TextField`. Once the field has keyboard focus it swallows those keys, so the check never saw them and nothing was ever sent. The send (and the ghost's Q mark) also went through ServerRpcs on the `SRGame` scene object, the same route that dropped Rat B's squeak.
- What changed:
  - `SRHud`: Enter / Esc are handled before the text field. A new `Update` handles opening with T and also catches Enter / Esc with `Input.GetKeyDown` as a fallback (e.g. in the web build). The T that opens the box is no longer typed into it, and closing clears keyboard focus. The haze over a ghost's screen is 30% lighter: full-screen layer 0.16 → 0.112, edge band 0.10 → 0.07.
  - `SRRat`: `SendGhostMessage` → `RequestGhostMessageServerRpc` and Q → `RequestMarkServerRpc` on the ghost's own player object, which call `SRGame.ServerGhostMessage` / `ServerMarkNearestCheese` on the server (still checked: sender must be a ghost; text trimmed to 90 characters). While the chat box is open, E / R / F / Q / left click do nothing.
  - `SRMover`: while the chat box is open, WASD and Shift don't move or sprint the ghost.
  - `SRGame`: removed `SubmitGhostMessage`, `MarkNearestCheese` and their SRGame-side ServerRpcs.
- Result: Win/loss and verbs unchanged. No scene rebuild needed; rebuild the web build to test in the browser.

## Interaction 032 — READY screen with controls, ghost help panel, ghost foot particles, rats-only ghost chat, vignette-only haze

- Date: 2026-11-27
- Who asked: student
- Request: Remove the white haze over a ghost's screen and keep only a white border vignette. Ghost chat should only reach the living rat, not the cat. Make ghost rats easier to spot with a light particle effect at their feet. Before each multiplayer round, show a controls screen; the round starts only when every online player clicks READY. Show a second controls screen when a rat becomes a ghost (T to text, Q to mark cheese, squeak to confuse the cat). When asked, the student chose: the READY screen appears every round (first round and after each CONTINUE); it starts when everyone currently online is ready, not only with 3 players; each player sees only their own role's controls; the ghost screen stays up until GOT IT is clicked.
- What changed:
  - `SRGame`: new networked `_waitingReady` and `_readyRoles` (bit per role, for display). Multiplayer `BeginAfterSpawn` and `ServerRestart` set up the round, then wait (`ServerBeginReadyCheck`). `ServerSetReady` / `ServerRefreshReady` start the round (`ServerStartRound`: resets `_startedAt`, sends the "NEW ROUND" toast) once every connected player has a role and is ready, with at least 1 player. The check also runs every 0.6 s in the role loop. A player who connects without a role yet holds the start. A disconnect while waiting doesn't abandon the round. While waiting, `ServerCatchRat` and `ServerCheesePickedUp` do nothing. Ghost chat `GhostMessageClientRpc` is sent only to the rats' clients (sender included), never the cat.
  - `SRRole`: `SetReady` → `SetReadyServerRpc` (owner RPC, used by rats and the cat). Ghost rats get a `GhostFeetFx` particle system on other players' screens: 24 soft pale-blue dots/s from a 0.15 m ring at the feet, drifting up 0.7–1.3 s, fading and shrinking, simulated in world space so a moving ghost leaves a short trail. It uses `Sprites/Default` with a generated round texture and stops when the rat is no longer a ghost.
  - `SRHud`: `DrawReadyScreen` shows a dark overlay with "YOU ARE RAT A / RAT B / THE CAT", the goal, a two-column key table for that role, each player's READY / NOT READY, and a READY button (click again to cancel). `DrawGhostHelp` appears after the 2 s red "YOU WERE CAUGHT" flash: T text (living rat only), Q mark, left click squeak (the cat sees it too, use it to lure the cat), R sniff, E levers, WASD drift, F spill. GOT IT dismisses it for that round, and T chat can't open while it's up. New `BlocksGameInput` (chat open / ghost help open / waiting for ready). The ghost haze's full-screen layer is removed; only the edge vignette remains, back at 0.10. `PushChat` ignores messages on the cat's screen.
  - `SRMover`, `SRRat`, `SRCat`: no movement, sprint, E / R / F / Q, squeak or pounce while `BlocksGameInput`; looking around with right mouse still works.
- Result: Win/loss unchanged. Verbs unchanged; the cat no longer gets the ghost's chat, so ghost scouting is private to the rats. Rounds no longer start until players are ready. No scene rebuild needed; run `CGDD/Export Trace Docs`, and rebuild the web build for browser play.

## Interaction 033 — Multiplayer: +2 cheese per round, store puzzles rotate by round

- Date: 2026-11-30
- Who asked: student
- Request: In multiplayer, each new round should have more cheese (about two more each time), and the open stores should use the different puzzle sets from single player instead of always the same one.
- What changed:
  - `SRGame`: networked `_round` (1 on the first multiplayer round, +1 on every CONTINUE restart). Multiplayer cheese count = 3 + `cheesePerRound` (2) × (round − 1). `PickMultiplayerCheeses` fills that count in order: the multiplayer cheeses (Cheese_1..3), then the single-player street spots (Cheese_4..8), then the new multiplayer-only spots (Cheese_9..14, `MultiplayerExtraBit` = 1<<7). The count stops growing once those run out (8 without a rebuild, 14 with). Store puzzle set by round: round 1 = Street 1 set (supermarket maze / spray / crate staircase), round 2 = Street 2 set (butcher lights-out / spray 2 / hard maze), round 3 = Street 3 set (spray 3 / noisy floor / lever cage), then it repeats. Two cheeses still go into the cheese stores and the spill into the spill store. The storage-room cheese logic only moves the cheese whose home is behind a gate, and only to a home emptied by a cheese that went into a store, so two cheeses never share a spot. The round-start toast reads "ROUND n · n CHEESE TO FIND".
  - `SRHud`: the READY screen goal uses the real count and shows the round ("ROUND 2 · FIND THE 5 CHEESES…"). The title-page line no longer says "three cheese".
  - `SRBuild.BuildCheeses`: six multiplayer-only spots: north sidewalk east end (105, 4.8), south sidewalk west end (−20, −4.8), cross street south-east sidewalk (57.8, −33), east side of the courtyard (33, −11), west back alley (−8, −23.5), cross street north-east sidewalk (57.8, 24).
  - Needs `Stray Rat/Build Scene (3P)` for Cheese_9..14 (rounds 1–3 work without it), then `CGDD/Export Trace Docs`.
- Result: Win/loss rule unchanged (store every cheese on the field / catch both rats), but each multiplayer round is longer and harder for the rats than the last, and the stores cycle through all nine puzzle types.

## Interaction 034 — Spill store door left ajar like the cheese stores

- Date: 2026-11-30
- Who asked: student
- Request: The spill store's entrance (shut door with only the bottom glass panel missing) wasn't obvious; open it by a crack like the other store puzzles.
- What changed: `SRStore.ApplyMode`: in Spill mode the door now swings ajar to `ajarAngle` (32°) exactly like a cheese store. The kick plate and lower pane stay, there are no shards, and the door leaf blocks its full height. The supermarket / butcher sliding door in Spill mode senses a rat at the normal range (was 0.3×). The `crackHeight` field is no longer used.
- Result: Verb and win/loss unchanged. All three open stores now read the same from the street; the R trail still only points at cheese stores, so which one holds the spill is found by going in.

## Interaction 035 — Pigeon flocks

- Date: 2026-11-30
- Who asked: student
- Request: Populate the street. Try pigeons first (from a brainstorm: pigeons that scatter when a rat runs through them and give its position away to the cat).
- What changed:
  - New `SRPigeons`, added to the SRGame object at runtime (no scene rebuild). Nine flocks of 4–6 procedural pigeons (grey body, dark wing tips, green neck, orange beak). They are slightly taller than the rat, walk with a head-bob and peck at the ground. Spots: main-street sidewalks (three of them next to Cheese_4 / Cheese_1 / Cheese_7), the cross street north, the courtyard, and the west and east back alley, each at least 4 m from a spawn point.
  - Server-side scatter: a moving rat within `walkRadius` 0.6 m of the flock's edge, or a sprinting rat within `sprintRadius` 1.9 m. Standing still never scatters them. Cats (player or bot) walking through also scatter them, with no alert. The flock comes back after `returnSeconds` (18 s), gliding down from above. Every round / level puts all flocks back.
  - A rat-caused scatter alerts the cat. Single player: the nearest idle cat bot within `botHearRange` (18 m) with a clear line walks over to look (`SRCatBot.Investigate`, 4 s linger). Multiplayer: the cat player gets the "heard" cue, the toast "PIGEONS SCATTERED · A RAT IS NEARBY", and the minimap flash titled "PIGEONS · RAT A/B" (`SRHud.OnCanClatter(id, label)`). The rat sees "PIGEONS SCATTERED · THE CAT HEARD THAT" (or "WALK, DON'T RUN" when no cat heard).
  - Flap sound: `Resources/StrayRat/PigeonFlap` if present, otherwise a generated wing-beat noise clip. 3D, about 28 m.
  - `SRGame`: `PigeonScatterClientRpc` / `PigeonResetClientRpc`, reset from `ServerApplyCheeseSet`.
- Result: Win/loss unchanged. New rat decision: sprint past the birds (fast, but alerts the cat) or walk carefully around them. Three cheese spots now have this trade-off built in.

## Interaction 036 — Human feet on the main street; pigeons spread out

- Date: 2026-11-30
- Who asked: student
- Request: Add pedestrians (giant feet). Being stepped on stuns the rat and makes it drop its cheese; humans shoo cats away. Start with 2 and add one each round. Also spread the pigeon flocks out.
- Decisions (asked the student): stomp = stun + drop cheese; humans shoo cats; 2 pedestrians, +1 per round.
- What changed:
  - New `SRPedestrians` (on the SRGame object, no scene rebuild). Pedestrians walk back and forth along the middle of both main-street sidewalks (z ±4.75, x −24..118), drawn from the rat's height as shoes, trouser legs and a coat hem. Their position is a function of the server clock, so every screen agrees without networking positions; only the count is synced (`SRGame.PedestrianCount`). Walk 1.2 m/s, 0.75 m stride, a thud on every step (generated clip, or `Resources/StrayRat/FootThud`).
  - Each footstep casts a darkening shoe shadow `shadowLead` (0.4 s) before it lands. The server checks a stomp once per landing: a rat under the sole (shoe footprint + `stompRadius` 0.2 m) is stuck for `stunSeconds` 1.5 s (`SRRole.ServerStick`). If carrying, its cheese pops out 0.6–0.9 m to the outside of the lane. Toast: "STEPPED ON! · STUNNED / YOU DROPPED THE CHEESE".
  - Shoo: a cat player within `shooRadius` 1.5 m of a pedestrian gets pushed away (`SRMover.Shove`, 4.5 m/s, input ignored for 0.35 s) and "SHOO! · HUMANS CHASE CATS OFF". Cat bots inside that radius give up the chase and back off, and won't step into it (on patrol they turn around).
  - Count: single player Street 1/2/3 = 2/3/4, fridge levels 0. Multiplayer round n = `pedestriansFirstRound` (2) + (n − 1).
  - Pigeons: `FlockRadius` 0.9 → 1.7 m. A pedestrian walking through a flock scatters it (no alert).
- Result: Win/loss unchanged. The sidewalks become a risk/reward lane for rats: dangerous underfoot but a safe escort from the cat. The cat has to cut ahead of pedestrians or hunt the alley and cross street.

## Interaction 037 — Pedestrians removed; pigeons use a real animated model

- Date: 2026-12-01
- Who asked: student
- Request: Undo the pedestrian (human feet) feature but keep the pigeons. Use a downloaded 3D pigeon model (`pigeon.zip`: "Realistic Animated Rock Pigeon", glb + textures) if possible.
- What changed:
  - Pedestrians: deleted `SRPedestrians.cs`; removed its hooks from `SRGame` (count variable, stomp / shoo RPCs), `SRMover` (`Shove`), `SRCatBot` (shoo avoidance) and `SRPigeons` (pedestrians scattering flocks). The pigeon spacing from Interaction 036 (`FlockRadius` 1.7) stays.
  - Model conversion (offline, in Blender): eye-cornea and poop meshes removed, body reduced from 22,336 to 6,030 triangles (skin weights kept), textures shrunk from 4K to 1024 (`PigeonDiffuse`, `PigeonNormal`, `PigeonAORough`), exported as `Assets/Resources/StrayRat/Pigeon/Pigeon.fbx` with the rig (116 bones) and the full 90 s animation.
  - `SRPigeonImport` (editor, AssetPostprocessor): imports the FBX as Legacy animation and cuts the timeline into Walk 19–45, TakeOff 72–100, Fly 109–125, Glide 200–280, Land 440–482, Peck 508–696 and Idle 837–985 (24 fps; loop points picked by comparing bone poses frame by frame). Marks `PigeonNormal` as a normal map. Menu `Stray Rat/Reimport Pigeon Model` re-runs it.
  - `SRPigeons`: if `Resources/StrayRat/Pigeon/Pigeon` exists, each bird is the model (falls back to the box pigeons otherwise). On first use it measures the model once (head/hip/foot bones on the Idle pose) to face it forward, scale it to `modelHeight` 0.26 m and put its feet on the ground. Walking plays Walk; stopped birds Peck or Idle (random start times, ±10% speed); scattering plays Fly; returning plays Glide, then Idle on touchdown. Shadows off; animation culled off-screen.
- Result: Win/loss and verbs unchanged.

## Interaction 038 — Pigeon texture fix

- Date: 2026-12-01
- Who asked: student
- Request: The pigeon model's texture was missing in game.
- Findings: the FBX references `PigeonDiffuse.png` / `PigeonNormal.png` (relative paths, same folder), the textures imported before the model with the normal map flagged correctly, the mesh has a single UV set, and the import logged no errors. So the material Unity generated from the FBX's material description lost its texture slot.
- What changed: `SRPigeonImport` now builds its own `Assets/Resources/StrayRat/Pigeon/PigeonMat.mat` (Standard, diffuse + normal map, smoothness 0.18) after any pigeon asset imports (also menu `Stray Rat/Rebuild Pigeon Material`). `SRPigeons` puts that material on every renderer of each pigeon. If the asset isn't there it builds the same material at runtime from the textures (with a warning, because a runtime-only material may lose the normal map in a build).
- Result: no gameplay change.

## Interaction 039 — Scattering pigeons shows the rat on everyone's minimap

- Date: 2026-12-01
- Who asked: student
- Request: When a rat scatters pigeons, show its position on the minimap for all players, including the rat itself, the same way and for the same time as a squeak.
- What changed:
  - `SRPigeons.ClientScatter`: on every screen, a rat-caused scatter calls `SRHud.OnCanClatter(ratId, "PIGEONS")`. That is the same squeak minimap (`squeakMapSeconds`, then one blink and gone), drawing that rat (tracked live) plus the viewer. Before, only the cat got it. The rat's toast is now "PIGEONS SCATTERED · EVERYONE SAW WHERE YOU ARE"; the cat's is unchanged.
  - `SRHud`: the minimap title has its own kind (`_squeakKind`), so it reads "SQUEAK · RAT A", "CANS · RAT A" or "PIGEONS · RAT A" instead of "SQUEAK · PIGEONS · RAT A".
- Result: Win/loss unchanged. Scattering pigeons now visibly gives the rat's position away to everyone, so walking past flocks matters more.

## Interaction 040 — Can clatter shows on the stepping rat's own minimap

- Date: 2026-12-01
- Who asked: student
- Request: Stepping on the noisy-floor cans should show the rat's position on its own minimap too, like the pigeons.
- What changed: `SRStorePuzzle.ClientEvent(EvClatter)` calls `SRHud.OnCanClatter` on the stepping rat's screen as well as the cat's. It's the same squeak minimap titled "CANS · RAT A", refreshed on every clank. When the cat is alerted, the stepping rat's toast is "CLATTER! · THE CAT SAW WHERE YOU ARE". The other rat's screen is unchanged (no map).
- Result: Win/loss unchanged. The rat now sees on its own minimap that a misstep gave it away.

## Interaction 041 — Pigeon coo on scatter; Matcha Style for titles and headings

- Date: 2026-12-01
- Who asked: student
- Request: Play the supplied pigeon coo when a flock is startled. Use the supplied Matcha Style font for titles and headings (e.g. "Stray Rat", "You are Rat A").
- Decisions (asked the student): besides the main title, READY-screen title, "YOU'RE A GHOST", single-player level panels and round result, the title-page subtitle and the credits line also use it. The fridge door warning and the task-box labels stay in the body font.
- What changed:
  - `Assets/Resources/StrayRat/PigeonCoo.mp3` (8 s, five coos). `SRPigeons.PlayCoo` plays it 3D at the flock together with the flap on every scatter, but only the first `cooSeconds` (2.6 s = the first two coos) with a 0.3 s fade-out, at `cooVolume` 0.75 and a slightly random pitch. `SRPigeonImport.OnPreprocessAudio` forces PigeonCoo / PigeonFlap to mono so the 3D direction is audible (PigeonFlap needs a reimport to pick this up).
  - `Assets/Resources/StrayRat/MatchaStyle.ttf`. `SRHud` title font = Matcha Style (falls back to KindlyCrunch, then a system font). `TextTitle` is now used for "S T R A Y R A T", the subtitle, "By Maile & Xinyuan", the READY-screen title ("CHOOSE YOUR SIDE" / "YOU ARE RAT A/B" / "YOU ARE THE CAT"), "YOU'RE A GHOST", the level panel title and the round-result title. The font has no "·" glyph; none of these lines use it.
- Result: no gameplay change.

## Interaction 042 — Spawn cheese, random street cheese, the cat can move cheese with R, one-time R tutorials

- Date: 2026-12-06
- Who asked: student
- Request: Add a cheese near each spawn point and two more that spawn at random in the open street. Let the cat pick up and move cheese with R, to bait or trap rats; it should look like the cat is carrying it, like a rat does. At the start, show a box in the middle of the screen telling rats to press R to sniff, until they do; it never appears again. A similar box for the cat. The cat's spawn cheese sits just in front of it, and its box appears when the cat is in range ("press R to move").
- Decisions (asked the student): one cheese per spawn (3 total); the five new cheeses are added on top of the per-round count every round (round 1 = 3 + 3 + 2 = 8, then +2 each round as before); R picks up and R puts down, with no pouncing while carrying and the same carry slowdown as a rat; the tutorial boxes return only after the game is closed and reopened (not saved to disk).
- What changed:
  - `SRBuild.BuildCheeses`: `BonusCheese_1..5` (levelMask `MPB` = 1<<8 = `SRGame.BonusCheeseBit`). 1 = right-front of Rat A's spawn (−6.8, 0.8), 2 = right-front of Rat B's (53.2, 0.8), 3 = 1.7 m straight ahead of the cat's spawn (31, −11.3). 4 and 5 have placeholder homes on the main road.
  - `SRGame`: in multiplayer every `BonusCheese_` is always active, outside `PickMultiplayerCheeses`. After stores and the gate cheese are placed, `ServerScatterStreetCheese` moves 4 and 5 (`streetCheeseNumbers`) to random open street spots: 70% main street (road + sidewalks), 30% cross street. A spot needs at least 6 m from other cheese and spawns, 2.5 m from manholes and 2 m from store doors; a downward ray must hit ground at road/sidewalk height (not a prop top); and 0.2–0.8 m above the ground must be empty. Up to 80 tries, otherwise the cheese stays at its home (warning logged).
  - `SRCat`: R → `RequestCarryServerRpc`. Not carrying: picks up the nearest ground cheese within `carryRange` 1.3 m that isn't inside a store (`SRCheese.SetServerCarried` + `SRRole.ServerSetCarried`, the same path rats use, so the audit, restart reset and disconnect drop all apply). Carrying: drops it 0.45 m in front of the cat, pulled back if a wall is closer, snapped to the ground ±0.4 m. Ignored during READY, after the round ends and in single player. Left click while carrying shows "PUT THE CHEESE DOWN FIRST · R", and the server also refuses a catch while carrying.
  - `SRRole.ApplyCarry`: the carried-cheese model moves to `catCarryPos` (0, 0.30, 0.36) for the cat (the rat keeps the prefab position), so other players see the cheese in the cat's mouth.
  - `SRHud`: the centre tutorial box (dark plate, pulsing amber top line, big "PRESS R TO SNIFF" / "PRESS R TO MOVE THE CHEESE" plus a one-line explanation). The rat's box shows from the start of play until the first R press (`SniffTaught`, written by `SRRat`); the cat's shows only while a carryable cheese is in range, until the first R press (`CatCarryTaught`, written by `SRCat`). Both are static flags, hidden during READY, ghost help, chat and the result screen. The cat's action prompt shows "R PICK UP THE CHEESE" in range and "R PUT THE CHEESE DOWN · BAIT A TRAP" while carrying. The task box reads "CARRYING CHEESE · USE IT AS BAIT". The READY-screen cat controls and the bottom key line list R.
  - Needs `Stray Rat/Build Scene (3P)` (BonusCheese_1..5), then `CGDD/Export Trace Docs`.
- Result: Win/loss rule unchanged (store all cheese on the field / catch both rats), with more cheese each round. New cat verb: move cheese, to bait rats into the open or pull a cheese away from the stash route. The rats' cheese count still depends on cheese the cat can now move.

## Interaction 043 — Cat cheese-moving removed; only the two rat-spawn cheeses stay

- Date: 2026-12-06
- Who asked: student
- Request: Remove the cat's move-cheese feature entirely, and cut the extra cheese down to two fixed ones next to the two rats' spawns.
- What changed (reverses most of Interaction 042):
  - `SRCat.cs` and `SRRole.cs` are back to the last commit: no R pick-up / put-down, no carry range, no cat carry pose, no no-pounce-while-carrying rule.
  - `SRHud`: removed the cat's R prompts, the "CARRYING CHEESE · USE IT AS BAIT" task line, the cat's R row on the READY screen and in the key line, and the cat's centre tutorial box (`CatCarryTaught`). The rats' one-time "PRESS R TO SNIFF" box stays as it was.
  - `SRGame`: removed the random street scatter (`ServerScatterStreetCheese`, `streetCheeseNumbers` and its helpers). `BonusCheese_` cheeses are still always active in multiplayer, on top of the per-round count.
  - `SRBuild.BuildCheeses`: only `BonusCheese_1` (beside Rat A's spawn, −6.8, 0.8) and `BonusCheese_2` (beside Rat B's spawn, 53.2, 0.8) remain; 3–5 are gone.
  - Multiplayer round 1 is now 3 + 2 = 5 cheese, still +2 each round.
  - Needs `Stray Rat/Build Scene (3P)`, then `CGDD/Export Trace Docs`.
- Result: Win/loss and verbs unchanged from before Interaction 042, apart from two more cheese per round and the rats' sniff hint.

## Interaction 044 — One-time centre hint for every control

- Date: 2026-12-06
- Who asked: student
- Request: Every control should get the same centre text box the first time it's relevant (e.g. near cheese → pick up; near a rat → catch). It disappears for good once the player has done it.
- What changed:
  - `SRHud`: the single "PRESS R TO SNIFF" box is now a general one-time hint system. A `Taught` set holds keys in memory only, so the hints return after the game is relaunched; `MarkTaught(key)` adds one. One box at a time, same look as before (dark plate, pulsing amber line, big key line + one explanation line). Hidden for ghosts (they have their own help panel), during READY, ghost help, chat and the result screen.
    - Rat, in priority order (the first that applies and hasn't been done): E store the cheese (carrying, at the nest) → E go down the manhole (carrying, on a surface manhole) → E pick up the cheese (a ground cheese within 2.2 m) → E eat (food within reach) → E pull the lever (gate or store lever within reach) → E climb out (in the sewer, at a ladder, not carrying) → F pour the green spill (holding it) → hold Shift to sprint (cat within 12 m, on the surface) → hold right mouse to look around (from the start) → R sniff (from the start) → left click squeak (partner alive and more than 20 m away).
    - Cat: left click pounce (a rat on the surface within 2.5 m) → hold Shift to sprint (a rat within 12 m) → hold right mouse to look around.
    - How "done" is detected: pressed in `SRRat` / `SRCat` (sniff, squeak, spill, lever, pounce), or a state change watched every frame in `SRHud.PollTaught` (carrying → pickup; entering / leaving the sewer → manhole / climb; carrying → not carrying while in the sewer → store; eating; sprinting; right mouse held → look). A press counts even if it misses (e.g. a pounce that catches nothing).
- Result: Win/loss and verbs unchanged. No scene rebuild needed.

## Interaction 045 — Lighter, lower hint box

- Date: 2026-12-06
- Who asked: student
- Request: The tutorial box blocked the view a little and looked off-centre. Remove the yellow top line, make the background a bit more transparent, and move it a little lower.
- What changed: `SRHud.DrawTutorial`: no amber top line (and no pulse), background alpha 0.72 → 0.5, box centre moved from 42% to 58% of the screen height (below the crosshair rather than over it). Padding above and below the text is now equal, so the two lines sit vertically centred in the box.
- Result: no gameplay change.

## Interaction 046 — Hint box: main line only, box fitted to the text

- Date: 2026-12-06
- Who asked: student
- Request: Remove the hint box's subtitle (keep only the main hint) and make the box fit the text.
- What changed: `SRHud.DrawTutorial` draws only the key line ("PRESS E TO PICK UP THE CHEESE" etc.). The explanation lines are still written in `PickTutorial` but no longer drawn. The box is the text size plus 20k left/right and 8k top/bottom (was +64k wide, 14k top/bottom). Still 50% dark, no border, centred at 58% of the screen height.
- Result: no gameplay change.

## Interaction 047 — Tutorial cheese starts just off screen, so the first move is to look around

- Date: 2026-12-09
- Who asked: student
- Request: Move each rat's tutorial cheese just out of view at spawn, so the player has to learn right-click look to find it. Turning towards the middle of the road should reveal it, which also points the camera down the street at the shops.
- What changed: `SRBuild.BuildCheeses`: `BonusCheese_1` moves from (−6.8, 0.8) to (−5.0, −0.6); `BonusCheese_2` moves from (53.2, 0.8) to (55.0, −0.6). Each is now 3 m to the right of its rat's spawn and 0.9 m towards the road's centre line, about 73° off the spawn facing (+Z). The player camera's half horizontal view is about 52° at 16:9 and 60° at 21:9, so the cheese is out of sight at spawn. A short turn right with right mouse brings it into view, with the camera looking east along the main street and its row of shops. The cheese's own light may still glow at the screen edge, which serves as a hint. The existing "HOLD RIGHT MOUSE TO LOOK AROUND" hint is unchanged.
- Needs `Stray Rat/Build Scene (3P)`, then `CGDD/Export Trace Docs`.
- Result: Win/loss and verbs unchanged.

## Interaction 048 — Sound pass: music, sewer ambience, footsteps, nom, scurry, yowl; walking is quieter to the cat

- Date: 2026-12-09
- Who asked: student
- Request: Use the supplied sounds: rat_scurry when a rat goes down into the sewer; sewer.mp3 as the sewer ambience, replacing the old sewer audio; walking-fast-in-water when players move in the sewer; nom when a rat picks up cheese; rat_running when a rat sprints; cat_walking when the cat walks, which rats can hear when it's near; cat_yowl_hiss when the cat attacks; background music before the round, fading when it begins. Sprinting should make rats more noticeable to the cat than walking. Volumes should be sensible: music quietest, walking below running, short actions loudest. When asked, the student chose: walking is heard within half the range of sprinting; the yowl plays on every pounce; music plays on the title and READY screens.
- Audio preparation (`Assets/Resources/StrayRat/Audio/`, all .ogg, levelled to about −18 dBFS active loudness so the code's volumes set the order): `CatYowl` = the 0.75–2.0 s burst of the yowl/hiss (1.25 s, to fit the 1.2 s pounce cooldown); `RatScurry` 2.3 s; `Nom` 0.66 s; `RatRunningLoop` 8.1 s stitched from the four gap-free bursts of rat_running; `CatWalkLoop` 7.35 s, denoised (high-pass, FFT denoise, gate) and boosted about 30 dB, since the original steps were barely above the hiss; `SewerWadeLoop` 10 s; `SewerAmbience` 90 s; `MenuMusic` 75 s. All loops have a crossfaded seam (checked: no jump at the wrap). New editor `SRAudioImport`: music and sewer ambience stream; the rest decompress on load.
- What changed:
  - New `SRAudio` (persistent, created at startup): clip loading, `PlayAt` one-shots (2D for the player who did it, 3D for others, cut to 12% through the ground between street and sewer). Menu music at 0.28 on the title screen and READY screen, fading out over 3 s when the round starts and back in (resuming) at the next READY screen. Sewer ambience at 0.42, only while the local player is in the sewer, with 0.8 s fades. Disables the scene's old `Sewer_WaterLoop_*` sources and `SRSewerDrip`.
  - New `SRMoveAudio` (added to every player by `SRRole.OnNetworkSpawn`): cat walk loop at 0.5 while the cat moves (pitch 1.25 when sprinting), heard within 14 m; rat run loop at 0.7 while sprinting on the street; wading loop at 0.55 (×1.25 and pitch 1.2 when sprinting) while moving in the sewer, both heard within 18 m. Ghosts make no footsteps. Your own footsteps are 2D at 55%; others' are 3D with linear fall-off.
  - `SRGame.CheesePickedClientRpc`: Nom (0.8) at the rat. `RatCaughtClientRpc`: yowl when the single-player cat bot catches.
  - `SRRat`: Scurry (0.95) on every trip down a manhole (`ScurryClientRpc`; not when climbing out). Awareness: `walkHearFraction` 0.5, so walking footsteps reach the cat only within 9 m; sprinting or carrying cheese keeps the full 18 m (the louder ping was already there).
  - `SRCat`: `PounceClientRpc` plays the yowl (1.0) on every pounce, hit or miss, rate-limited on the server to once per 0.9 s, and not during READY or after the round ends.
  - `SRBuild`: no longer builds the sewer water loops or the drip emitter.
- Needs `Stray Rat/Build Scene (3P)` to remove the old sewer sources from the scene (they are already muted at runtime), then `CGDD/Export Trace Docs`.
- Result: Win/loss unchanged. Verb change: walking is now a real way to sneak, and rats can hear the cat's steps coming.

## Interaction 049 — Rat walk and new cat walk sounds, store squeak, death cry, pounce lunge, slower carrying, volume check

- Date: 2026-12-09
- Who asked: student
- Request: The rat squeaks when it stores cheese (sound only, no map). The scurry down a manhole is too loud; make it the same as running. Use rat_walking for walking rats and replace the cat walking sound with the new cat_walking. The cat gets a 50% speed boost for 0.2 s when it attacks. Carrying cheese reduces a rat's speed by 25%. Play rat_killed when a rat is caught, louder than the normal squeak. No sound should be too loud. When asked, the student chose: everyone hears the store squeak, like a left-click squeak; the pounce is a short forward lunge even from standing; carrying rats move at 75% of walking speed and cannot sprint.
- Audio: `RatWalkLoop` (2.4 s), new `CatWalkLoop` (2.2 s, replaces the earlier one) and `RatKilled` (1.4 s, raised from a very quiet original), all levelled to the same −18 dBFS as Interaction 048, with crossfaded loop seams.
- What changed:
  - `SRAudio`: `RatWalkVolume` 0.45 (between cat walk and running), `ScurryVolume` 0.95 → 0.7 (= `RatRunVolume`), `RatKilledVolume` 0.95.
  - `SRMoveAudio`: rats walking on the street play `RatWalkLoop`, heard within 9 m (`RatWalkHearRange`, the same distance at which the cat now notices walking footsteps). Sprinting still plays the running loop; the sewer still plays the wading loop.
  - `SRGame`: `CheeseStoredClientRpc` now carries the nest position and plays the squeak there for everyone (`PlaySqueakSound`, shared with the left-click squeak), without the minimap. `RatCaughtClientRpc` plays `RatKilled` at the caught rat for everyone within 40 m (quieter through the ground).
  - `SRMover`: `Lunge()`. For `pounceSeconds` 0.2 s, the cat moves straight ahead at its current speed × `pounceBoost` 1.5, ignoring WASD (about 1 m, even from standing). `SRCat` calls it on every pounce. `carrySpeedMultiplier` 0.82 → 0.75 (script and `CMPlayer.prefab`).
  - `SRRole`: the server refuses sprinting while carrying cheese.
  - Volume check: every sound measured at its in-game level. The new set spans −29 dB (music) to −18 dB (yowl). `SRPigeons.cooVolume` 0.75 → 0.35: the coo was the loudest thing in the game and peaked above full scale. The existing `RatSqueak.mp3` is very quiet (about −38 dB), so the death cry is well above it.
- Result: Win/loss unchanged. Carrying cheese is slower and can't be sprinted, so the cat has a better chance to intercept; the pounce reaches about 1 m further. No scene rebuild needed; run `CGDD/Export Trace Docs`.

## Interaction 050 — Volumes set by perceived loudness; alert sounds carry, ambience sits underneath

- Date: 2026-12-09
- Who asked: student
- Request: The squeak is too quiet, the ambience (sewer water, walking) is too loud, and the pigeon flap and coo are too quiet. Any sound that alerts other players should be loud enough to notice.
- Cause: earlier levels were set by RMS × AudioSource volume. That ignores how the ear weights frequencies (a short, high squeak seems quieter than its RMS), that continuous sounds seem louder than brief ones at the same level, and 3D fall-off: every source used linear roll-off from 1.5–2 m, so a pigeon 12 m away played at half volume. Measured with K-weighting, the squeak was about −35 LUFS while the sewer water and footsteps were about −18, as loud as the yowl.
- What changed:
  - Every sound is levelled in the file itself by perceived loudness (LUFS: momentary max for one-shots, integrated for loops; peaks limited to −1 dBFS, with loop seams preserved). Alerts: RatKilled and CatYowl −12; RatSqueak −14; CanClank, SprayAlarm −15; PigeonFlap, PigeonCoo −16; PesticideSpray −17. Feedback: Nom −18, RatScurry −19. Footsteps: RatRunningLoop −24, CatWalkLoop −25, SewerWadeLoop −27, RatWalkLoop −28. MenuMusic −27, SewerAmbience −33. All are in `Resources/StrayRat/Audio/` (new levelled copies of the squeak, can, spray and pigeon sounds; the original mp3s are untouched but no longer loaded).
  - `SRAudio`: volume constants are now 1.0 trims (the files carry the levels); `WadeVolume` 0.8 for walking (×1.25 = 1 when sprinting). New `AlertRolloff`: a custom curve, full volume for the first 20% of the range, about 60% at half range and 0 at the edge. `PlayAt(..., alert)` uses it for the death cry (40 m) and the yowl (32 m).
  - The curve is also used by the squeak and store squeak (`SRGame`, 60 m, still half 2D), cans (26 m), spray and alarm (`SRStorePuzzle`, 20 / 24 m), pigeon coo and flap (`SRPigeons`, 32 / 36 m) and the cat's footsteps as heard by rats (`SRMoveAudio`). Other footsteps stay linear.
  - `SRMoveAudio.SelfScale` 0.55 → 0.45: your own footsteps are always in your ears, so they sit lower.
  - `SRStorePuzzle.alarmVolume` 0.55 → 1, `SRPigeons.cooVolume` → 1, flap 0.9 → 1 (the files now set the level).
- Result: no gameplay change. Run `CGDD/Export Trace Docs`.

## Interaction 051 — Faster, shorter pounce

- Date: 2026-12-09
- Who asked: student
- Request: The pounce isn't noticeable enough; make it faster and shorter.
- What changed: `SRMover.pounceBoost` 1.5 → 3.5, `pounceSeconds` 0.2 → 0.12 (the prefab doesn't override them). From a walk (3.1 m/s) the cat now shoots about 1.3 m forward in 0.12 s, about 0.9 m further than walking would carry it (before: about 0.9 m over 0.2 s, only about 0.3 m extra). From a sprint (4.65 m/s), about 2 m.
- Result: Win/loss and verbs unchanged; the pounce reaches further and reads as a lunge.

## Interaction 052 — New walking cat model (faces forward, bigger), louder and farther-carrying cat sprint

- Date: 2026-12-09
- Who asked: student
- Request: Replace the cat model with the new `cat-walking` asset. Make sure the cat walks the right way (it used to face backwards from the direction it moved). Make the cat visibly bigger; players said it was too small and hard to notice from a rat's eye level. When the cat sprints, rats should hear it, from farther away than walking, and sprinting should sound louder than walking.
- Asset: `Assets/Art/cat-walking/` (`source/anda.fbx` from 3ds Max: CAT rig with 33 bones, one skinned mesh, and an in-place 0.83 s walk loop called `Take 001`; textures albedo / normal / metallic / roughness). New audio `Resources/StrayRat/Audio/CatRunLoop.ogg`: made from `CatWalkLoop` with steps 30% faster and levelled to −18.5 LUFS (walk is −25), peak −1.3 dBFS.
- Cause of the backwards cat: the old `Cat.obj` was turned 180° on the assumption that characters move along −Z, but `SRMover` and `SRCatBot` both move along `transform.forward` (+Z), so the turn put the tail first.
- What changed:
  - `SRBuild`: the cat now uses `anda.fbx`, imported as Generic with an avatar and the walk looping (the rat's import setup is shared as `EnsureAnimatedModelImport`). New `BuildCatModel`, used by the player's `CatBody` and the three cat bots: it adds an Animator with a one-state `CatWalk.controller` ("Walk"); points the head along +Z by measuring the front-paw bones against the tail bones, with no hard-coded angle; scales to `CatModelHeight` 0.60 m; and centres the model with its feet on the ground. The old procedural leg rig (`RigCat`) and the 180° turn (`FaceForward180`) are gone. The cat material uses the new albedo + normal map.
  - Size: the model is 0.60 m tall (was 0.42), × 1.12 from `SRRole` ≈ 0.67 m in game, about 1.4× the old cat. Only the visual is bigger; the cat's collider and eye height are unchanged.
  - `SRRole`: a textured cat is no longer multiplied by a near-black tint (0.16, 0.14, 0.13); it shows the texture (dark grey fur, amber eyes) so it stands out at dusk. An untextured cat stays dark.
  - `SRCatAnim`: rewritten to drive the Animator like `SRRatAnim`. Playback speed follows how fast the cat actually moves (`referenceSpeed` 1.9 m/s = ×1; walk ≈ ×1.6, sprint ≈ ×2.4, capped at `maxPlaybackRate` 2.6). When the cat stops, the bones blend back to the model's standing pose. The 4-bone procedural gait remains only as a fallback when there is no Animator.
  - `SRMoveAudio`: a sprinting cat plays `CatRunLoop` (louder, faster steps) out to `CatRunHearRange` 26 m. Walking stays `CatWalkLoop` at 14 m (the old sprint was only the walk loop pitched up, at the same volume and range). Both use the alert roll-off, so rats hear them clearly across most of the range. `SRAudio.CatRunVolume` 1.0 is a trim; the file carries the level.
  - `SRShowcaseRecorder`: drives the cat's Animator and uses the same tint as `SRRole`.
- Checked: `Build Scene (3P)` logged a facing correction of 0.4° for all four cats (player prefab + three bots), with no warnings. Showcase stills show the cat moving head first with its legs animating, more than twice a rat's height.
- Result: Win/loss unchanged and verbs unchanged. The cat is easier to spot. Sprinting now has a cost for the cat: rats hear it coming from almost twice as far, so walking is the way to sneak up. Run `CGDD/Export Trace Docs`.

## Interaction 053 — Rat "spidey sense" when the cat is within 10 m

- Date: 2026-12-09
- Who asked: student
- Request: Players said the cat's proximity isn't clear. Experiment with a visual cue: when the cat is within 10 m of a rat, show a tingling "spidey sense", for example a brighter light that flashes briefly as the cat gets near.
- What changed:
  - New `SRCatSense` (added to every player by `SRRole.OnNetworkSpawn`, next to `SRMoveAudio`). It only runs on the local, living rat's own screen; the cat and ghost rats never see it. It measures the distance to the nearest cat locally, counting the player cat and any active cat bots. Positions are already synced, so there are no new network messages. Rat and cat on opposite sides of the ground (sewer vs street) don't trigger it (`SenseThroughGround` false).
  - Entering range (`SenseRange` 10 m): a brief warm white flash over the screen with bright edges, fading over `FlashSeconds` 0.45 s (`FlashAlpha` 0.55). It re-arms only after the cat has left `RearmRange` 12 m and `FlashCooldown` 4 s has passed, so it doesn't flicker at the boundary.
  - While the cat stays in range: a warm glow around the screen edges pulses like a heartbeat, brighter and faster the closer the cat is (`GlowAlpha` 0.5; 1.2 Hz at 10 m → 4.5 Hz up close). Short "tingle" streaks poke in from the edges and reshuffle every 0.06–0.16 s. `DirectionBias` 0.6 puts most of them on the cat's side of the screen (top = in front), so the sense hints at the direction without giving an exact position.
  - `SRHud` draws it right after the ghost vignette and before the HUD panels, so text stays readable. The colour is a warm yellow-white, distinct from the cold ghost border and the red "caught" flash.
- Checked in single-player Play mode with `CatBot_0`: rat placed 5 m behind the bot → flash on entry (wash + edge glow + streaks toward the bot), then a steady pulsing edge glow; nothing at the spawn, about 37 m away. After a first look, the glow's minimum at 10 m was raised (it was too faint) and the streaks were made thicker.
- Result: Win/loss unchanged. Rats now get a clear warning when the cat is within 10 m, including when it's behind them or out of sight around a corner. It's experimental; the tunables are at the top of `SRCatSense`. Run `CGDD/Export Trace Docs`.

## Interaction 054 — Spidey sense: gradual brightness from 14 m, no abrupt flash

- Date: 2026-12-09
- Who asked: student
- Request: Keep the streaks, but the brightness is too bright and abrupt when the cat gets near. Between 14 m and 10 m it should brighten gradually, following proximity.
- What changed (`SRCatSense`):
  - The glow now follows distance on a continuous curve. Nothing beyond `GlowStartRange` 14 m; from 14 m to 10 m it eases in (smoothstep) to `GlowAtSenseRange` 0.35 of full; inside 10 m it rises linearly to full at the rat. `GlowFadeSpeed` 0.9 per second caps how fast the brightness can change, so even a sprinting cat fades in instead of popping.
  - `GlowAlpha` 0.5 → 0.34 (maximum at point-blank). At 10 m the edge glow is now about 0.12 opacity (it was 0.3, appearing instantly).
  - The 10 m "flash" no longer covers the screen. It is a soft swell of the edge glow only, rising and falling on a sine over `FlashSeconds` 0.9 s, peak `FlashAlpha` 0.28 (was a 0.45 s full-screen wash at up to 0.55).
  - Streaks unchanged in look, but they fade in and out over about 0.4 s when the cat crosses 10 m, and their number, length and flicker rate follow a separate 10 m → 0 m closeness, so the softer glow ramp doesn't shrink them.
- Checked in single-player Play mode with `CatBot_0` frozen (its script disabled) and the rat placed behind it: 15 m nothing; 13 m and 11 m faint warm edges; at 9 m a soft edge swell on entry, then a light glow plus streaks; at 5 m warmer edges and more streaks. No full-screen brightening at any distance.
- Result: Win/loss and verbs unchanged; the warning now starts earlier and builds smoothly instead of switching on at 10 m. Run `CGDD/Export Trace Docs`.

## Interaction 055 — Spidey sense removed

- Date: 2026-12-09
- Who asked: student
- Request: Remove the visual cat-sensing mechanic completely.
- What changed: deleted `SRCatSense.cs` (and its `.meta`), which held the edge glow, the 10 m swell and the tingle streaks from Interactions 053–054. `SRRole.OnNetworkSpawn` no longer adds it, and `SRHud` no longer draws it after the ghost vignette (`@calls` headers updated). Nothing else depended on it: it added no network messages and nothing in the prefab or scene.
- Result: back to the state before Interaction 053. Rats sense the cat only through its footsteps (walk 14 m, sprint 26 m) and by seeing it. Win/loss and verbs unchanged. Run `CGDD/Export Trace Docs`.

## Interaction 052 — Ghost rats fly through walls at sprint speed

- Date: 2026-12-09
- Who asked: student
- Request: Ghost rats can't sprint, but their normal speed is the sprint speed. They can fly, and fly through walls, but not through the ground or far off the map.
- What changed:
  - `SRMover`: a ghost's speed = rat sprint speed (cat speed × `sprintMultiplier` × `ratSprintVsCat` × `ghostSpeedMultiplier`, now 1; the prefab's 1.1 was changed to 1). Ghosts already couldn't sprint (the server refuses for caught rats). New `GhostFly`: the character controller is switched off, so walls, buildings, shelves and props don't block; no gravity; WASD flies horizontally; Space rises and Shift descends at `ghostVerticalSpeed` 0.6 × ghost speed. Limits on the street: map bounds x −26…120, z −40…30; never below the ground under the ghost (a downward ray that only counts surfaces under 0.3 m, so roads, pavements and shop floors count but car roofs, benches and rooftops don't); at most `ghostCeiling` 20 m (buildings are 16 m). In the sewer: inside the tunnel only (x 5…77, z ±2.6, floor to just under the ceiling). The street ground can't be passed through in either direction; manholes (E) still change level. When the rat stops being a ghost, collision and gravity come back.
  - `SRHud`: ghost help panel and key line now say WASD fly / Space up / Shift down, and E levers / manhole. "Q mark cheese" is removed from the key line (Q marking had already been removed from `SRRat`).
- Result: Win/loss unchanged. Ghosts are faster, free-roaming scouts.

## Interaction 053 — Ghosts look up and down; ghost chat goes to the rat, the cat or both

- Date: 2026-12-11
- Who asked: student
- Request: A ghost rat can look in all directions, not only turn left and right. The ghost chooses whether a message goes to the rat, the cat or both.
- What changed:
  - `SRMover`: while a ghost holds right mouse, Mouse Y also tilts the view (`_pitch`, limited to ±80°), applied to the `eye` (camera) transform only; the body still turns only horizontally. Living rats and the cat are unchanged. When the rat stops being a ghost, the view levels again. Flying stays WASD (level) plus Space / Shift.
  - `SRGame`: `ChatToRat` / `ChatToCat` / `ChatToBoth`. `ServerGhostMessage(sender, text, target)` sends the message to the sender plus the living rat, the cat, or both, and the `GhostMessageClientRpc` carries the target. `SRRat.SendGhostMessage` / its ServerRpc pass the target through.
  - `SRHud`: the chat box gains a "SEND TO [RAT] [CAT] [BOTH]" row above the field (click, or Tab / Shift+Tab to cycle; the choice is remembered). The underline and selected button take the recipient's colour (rat = pale blue, cat = red, both = amber), with a grey placeholder ("MESSAGE THE CAT...") while empty and a key hint on the right. The Tab key is swallowed in OnGUI so the field keeps focus. Chat lines read "RAT B TO CAT: …" ("YOU TO …" for your own) in the recipient's colour. (The body font has no "→", so it says "TO".) The cat no longer filters out ghost chat; the server decides who gets it. The ghost help panel lists the T choice and the free camera.
- Result: Win/loss unchanged. New ghost verb: talking to the cat, to bluff or misdirect it.

## Interaction 054 — Ghost chat reads "GHOST:" for receivers; lines spaced by time between messages

- Date: 2026-12-11
- Who asked: student
- Request: Other players should see a ghost's message as just "GHOST: …" in pale blue; the ghost itself keeps "YOU TO RAT / CAT / EVERYONE". Chat lines should be spaced by how long passed between messages: none under 3 s, a little at 3–6 s, twice that at 7–10 s. (Previewed and approved before implementation.)
- What changed (`SRHud`):
  - `PushChat`: on the sender's screen, "YOU TO <target>:  text" in the target's colour (rat pale blue, cat red, everyone amber). On every other screen, "GHOST:  text" in pale ghost blue, whoever it was sent to, so receivers can't tell who else got it and a bluff to the cat looks the same as an honest message.
  - `DrawChatLog`: the step up to the next (older) line is 34 px + `ChatGapPadding(gap)`. The gap is the time between the two messages' arrivals: under 3 s → 0, 3–7 s → 12 px, 7 s or more → 24 px (at 1080p, scaled with the UI). The 6–7 s range, which the request left open, counts as the small gap. Lifetime (10 s), arrival flash and the 6-line limit are unchanged.
- Result: no gameplay change.
