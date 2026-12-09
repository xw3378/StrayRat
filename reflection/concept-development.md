# Concept Development — *Stray Rat*

**The concept in one sentence.** Two rats have one night to carry three pieces of cheese off a city block and down a manhole, while a cat that is faster over distance tries to catch them first.

## 1. Where it started

The course asks for a game from everyday life. The everyday thing here is not a mechanic, it is a walk: a residential block after dark, shop windows still lit, a bag of rubbish by a door, pigeons on the pavement, a cat sitting under a parked car. Everyone has walked past this and almost nobody has looked at it from fifteen centimetres up.

So the first design decision was a camera height, not a genre. Drop the player to rat eye level and the same street turns into a different place: the kerb becomes a cliff, a doorstep becomes a wall you have to go around, a drain becomes a destination, and the cat stops being scenery and becomes the level's weather.

## 2. What turns the walk into a game

Three things had to be true before it was a game and not a tour.

**A verb you can say in one breath.** Not "collect" — *carry*. Picking cheese up is instant; getting it home is not. A rat holding cheese is a rat with something to lose, and the loss is spatial: if it is caught on the way, the cheese drops where it fell.

**A win and a loss that point in opposite directions.** The rats win by storing three cheeses in the sewer stash. The cat wins by turning both rats into ghosts. Both conditions are about the same object, approached from opposite ends of the block, which is why the two sides are playing one game instead of two.

**A chase that is decided by corners, not by open ground.** The rat accelerates harder (30 m/s² against the cat's 12), sprints about 30% faster, and turns more sharply — but it has 30% less stamina and a lower base speed. On a straight run the cat wins; at a corner, in a doorway, in a two-second burst, the rat wins. That asymmetry is the concept. Everything else is decoration on top of it.

## 3. The theme, stated as a rule

The block is about being seen. Nearly every system is a trade of information:

- **Sniff (R)** draws a scent line to the nearest cheese — you learn where to go, and you spend the time standing still.
- **Squeak (left click)** puts the squeaking rat on every player's map for two seconds — it regroups the team and hands the cat a position.
- **Pigeons** scatter when a rat runs through them and put that rat on everyone's map. Walking past them is slow; sprinting past them is loud.
- **Noisy cans** in a shop floor do the same thing, by ear.

None of these are "abilities". They are all the same question asked in four places: *what is it worth to be found?* That question is the concept. If a feature did not sharpen it, it did not belong.

## 4. What the concept refused

The clearest evidence of a concept is what it throws away.

- **The minimap was removed.** It answered, for free, the question the game wanted you to answer with your nose. Deleting it made the block larger without adding a single metre.
- **Giant human feet were built and then cut.** Stepping on a rat stunned it and knocked the cheese out of its mouth. It worked, and it was wrong: at rat eye height a 0.4-second shadow is not a warning, it punished the player for something they could not see coming, and it duplicated the job the pigeons already did better. A foot is funny once and an obstacle by the fifth time.
- **Scent leaking out of shop doors was cut.** It made every enterable shop readable from across the street, which removed the reason to walk up and check a door.
- **Depth was never added.** No shop, no inventory, no upgrades. A rat with a shopping list is a different, smaller game.

## 5. How playtesting changed it

Three changes were not polish; they changed what the concept promised.

**Fear became legible.** Warnings used to appear in the middle of the screen. Under a chase nobody looks there, so the alerts moved into the panel the player already reads for the next task, and they flash a colour first and explain second: red means run, before the sentence arrives.

**Hiding became a place.** Being safe used to be a state (out of sight). It is now three enterable shops per level with a puzzle behind the counter — a shelf maze, a timed spray, a blackout, a floor of cans, a two-lever cage. A safe space you can point at is a route; a safe state is only a pause.

**Losing became permanent.** A caught rat does not respawn; it stays a translucent ghost for the rest of the round, and the surviving rat carries the round alone. This is the concept's emotional centre: being caught does not reset the game, it changes the team.

## 6. What is still unresolved

- The concept is built for exactly three players: two rats, one cat. Two players or four players change the pressure rather than scale it, and single player only works because a bot stands in for the cat.
- Carrying cheese costs exposure but not speed. Whether it should also cost movement is an open design question — weight would make the trip home a second chase, and might make the return leg the best part of the game or kill it.
- The block is currently one loop. The concept has no answer yet for what a second night would add.

---

*Sources: the project's `DEVLOG.md` (Interactions 001–041), `docs/challenge-map.md`, and the git history of the build.*
