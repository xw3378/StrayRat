# Stray Rat — How I Actually Worked With AI

**Xingchen Zhang** · INTM-SHU 247 CGDD · NetID: xw3378 *(confirm)*
Team project with Maile; this reflection covers my own decisions.

*Stray Rat* is a two-rats-one-cat game in a residential block after dark. The rats steal cheese and carry it down a manhole to the sewer stash; the cat tries to catch them before all three cheeses are stored. One sentence of rules, one clear win and one clear loss — everything below is a decision about that sentence.

---

## Tools, and what I used them for

| Tool | What kind of work |
|---|---|
| **WorkBuddy** — an AI coding agent with file and terminal access to the project | code (gameplay systems, HUD, networking), scene generation, asset import, build and publish |
| The same agent driving **Tuanjie 2022.3.62t17** in batch mode | used the engine as a renderer: I gave it a photo of a butcher's shop and had it render the in-game shop from the same angle, then iterated against the photo |
| The same agent reading **editor logs** | playtest analysis — most bug reports I gave it were a symptom and a screenshot, not a cause |
| My own assets (pigeon GLB, fonts, mp3s) | the agent did the integration and the import rules; the audio files themselves were mine |

I did not use one tool for one job. The same agent wrote `SRRatAnim`, then a week later diagnosed why a font silently refused to load. That is the shape of the collaboration: one builder I kept handing different jobs to, and me deciding what stayed.

---

## Case 1 — "Send them one link" (publishing)

**Asked.** One URL. Three people click it, they land in the same round. Nothing about Unity, nothing about servers.

**AI produced.** A WebGL build pipeline: a build script, a copy step, a small Node server that serves the build and relays the game's WebSocket traffic on `/ws`, and a browser transport so the networked players talk through that relay instead of a direct connection.

**What I did next.** It worked on my machine, so I asked for a link to send my teammate. The agent gave me `localhost:8081`. My teammate opened it and got a blank page.

**Rejected → why.** `localhost` does not mean "my game". It means "the computer you are sitting at", so her browser went looking for a server on her own laptop. The build was fine; the sentence I had been given was wrong. I replaced it with the machine's real local address, and later with a tunnel for people outside the building.

**Kept.** The relay architecture. The game needs one always-on process that both players connect to; that part is right and I would build it the same way again.

**Changed.** The delivery. The free tunnel expired after a few days and its hostname started returning Cloudflare 1016. A tunnel is a demo, not a ship. Getting a permanent URL needs an account and an API token, which is still open — see "still thin" at the end.

Why a publishing story belongs in a game reflection: multiplayer is a rule of this game, and a rule nobody can reach is not a rule.

---

## Case 2 — Capsules into rats (art + code)

**Asked.** Replace the capsule bodies with four-legged animated rats, and do the cat the same way. It had to work on the web build too.

**AI produced.** The rat model arrived as a zip, which Unity will not import, so the agent unpacked the FBX, set it to Legacy animation with its one clip looping, built a material from the package textures, swapped the capsule in the player prefab for the skinned mesh, and wrote `SRRatAnim` to drive the clip.

**What I did next.** I played it. The rat slid. The run cycle played at a fixed rate while the actual speed changed — normal run 2.6 m/s, sprint about 6.05 m/s, and the legs kept the same cadence in both.

**Kept.** The model, the material, the swap. The silhouette was right the first time; a rat-shaped rat reads better than a capsule at this camera height.

**Changed.** The animation logic: playback rate follows how fast the rat is really moving, capped at 2.6×, and when it stops the bones blend back to the model's standing pose instead of freezing on frame one of the run.

**Why.** In this game the animation is information, not decoration. The other players and the cat read your speed from your legs. A rat that slides tells them the wrong thing — the rat looks slow while it is crossing the alley at sprint speed, which is exactly the moment the cat needs to be wrong.

---

## Case 3 — The shops (design + code)

**Asked.** The street had shopfronts with glass doors that looked enterable and were not. Make three shops per level enterable, rats only.

**AI produced.** The cause first: every door sat on a 60 cm stone plinth and the whole house had a single solid box collider, so the door was painted on a wall. The fix rebuilt shop ground floors as hollow shells — walls, glass front with a real door hole, lintel, floor, and colliders for the shelves inside. Then a separate glass door leaf, a "cat bar" collider outside the door, and three per-shop modes: closed, cheese (door ajar, cheese inside), and spill (door shut but the bottom pane missing, so a rat crawls under).

Then I asked for puzzles behind the counter, one per level: shelf maze, pesticide spray with a warning light, lights-out store, noisy cans, two-lever cage.

**Rejected → why (three of them).**

1. **Crawl-under gaps.** The supermarket maze used 0.38 m crawl gaps as shortcuts. My rat's controller is 0.30 m tall and the clearance needed was 0.45 m, so every "shortcut" was a wall you could see through and not use. I had the maze rebuilt as an S route of solid shelves with no crawl gaps at all. A hint the player can see and cannot use is worse than no hint.
2. **Door scent.** Three yellow wisps drifted out of the cheese shops onto the sidewalk. It made every shop readable from across the street and killed the reason to walk up and check doors. Cut. Only the R sniff trail leads into a shop now.
3. **The clatter punishment.** Stepping on the noisy floor called the nearest patrolling cat, which then walked into crates or could not path to the door at all. I changed it: a cat spawns on the opposite sidewalk, walks straight across the road, and paces in front of that shop for ten seconds. The punishment now arrives where I made the mistake, and arrives visibly.

**Kept.** The cat bar. It duplicates a rule I already had — the cat is physically bigger (radius 0.20 vs the rat's 0.08) and cannot fit through the crack — with a logical one that blocks it anyway. Two rules for one thing sounds wasteful, but the physical one fails when you swap a player for a bot, and the bot version has to be blocked the same way.

---

## Case 4 — Cutting the pedestrians (a deletion I chose)

**Asked.** Giant human feet walking the sidewalk: being stepped on stuns the rat and knocks the cheese out of its mouth, and people shoo cats away. Start with two, add one per round.

**AI produced.** Working code. Shoes and trouser legs drawn from rat height, footsteps computed from the server clock so every screen agrees without sending positions, a foot shadow that darkens for 0.4 s before each step, and a stun that drops carried cheese.

**What I did next.** I played two rounds and deleted the whole feature the next day. `SRPedestrians.cs` is gone; the hooks came out of the game, the movement code and the bot.

**Why it went, in my words.** (a) It punished a rat for something it could not see coming — at rat eye height, looking at the pavement, 0.4 s of shadow is not a warning. (b) It did the job the pigeons already did better: a visible, readable risk on the sidewalk that you can choose to walk around. (c) A human foot is funny once and an obstacle by the fifth time. None of these are "the code was broken". The feature was unnecessary, which is a harder thing to admit after you asked for it.

**Kept.** The pigeons. They got stronger instead: scattering them now puts your position on everyone's minimap, so the sidewalk has a real trade-off — sprint past the birds and be revealed, or walk and be slow.

---

## Case 5 — Two smaller judgments

**Picking a side.** I asked for players to choose rat or cat before the round instead of being assigned. The agent added a role request from the client to the server, a server-side picker that fills empty slots, and a reset of stamina on change. I kept it, but added the lock: after READY you cannot switch. Without the lock a player waits to see who takes the cat and then flips, which turns a choice into a negotiation.

**Two fonts.** I asked for the body text to change to Cheese Milky and the title to stay as it was. The first attempt did nothing at all — no error, no font. The `.meta` file the agent hand-wrote had a `/` in the asset GUID, and Unity silently ignored the asset. I deleted the meta and let the editor generate it. What I kept is the split itself: a display face for the title and large numbers, a readable face for anything a player has to read while running.

---

## One part I can explain: `SRRatAnim`

This is a twelve-line script and I can defend all of it.

The rat has **one** animation clip — a run cycle — that was authored at some fixed speed. Instead of asking for a walk clip, a sprint clip and an idle clip, the script measures the rat's horizontal speed each frame and divides it by the speed the cycle was drawn for. That ratio is the playback speed. Running at 2.6 m/s plays the clip at 1×; sprinting at 6 m/s plays it near 2.4×; the value is clamped to 2.6× so the legs never turn into a blur.

The second half is the stop. If you simply pause the clip, the rat stays frozen mid-stride with one leg in the air. So below a small speed threshold the script stops sampling the clip and blends the bones back to their bind pose — the model's standing shape — over about a third of a second. That is why a rat standing still looks like a rat standing still, and why a rat that starts moving does not pop.

One consequence worth knowing: because the playback rate is derived from real speed, the animation is also a **truthful readout**. If I ever change movement speed in the tunables, the legs follow automatically, and another player watching me can trust what they see. That is the reason I did not accept "just make the legs faster".

---

## What I did not hand over

The verb and the win/loss. Every request I made was phrased as something a player does or something a player loses, and when an answer changed those, it was my call, not the agent's. Three of the five cases above ended in a change or a cut, and two of those cuts were things I had asked for myself.

The other thing I kept is the reason. The agent is very good at producing a thing that works and very willing to explain why it is good. The useful question was never "does it work" — it was "does this make the rat's decision harder or easier to read", and that question only I could answer, because I was the one playing it.

---

## How AI was used on this reflection

I used **WorkBuddy** for this assignment. I gave it the project's `DEVLOG.md` (41 logged interactions), the git history, and this session's own record, and asked it to find the cases where a decision actually happened rather than the ones that sounded impressive. It proposed the case structure, pulled the numbers (0.38 vs 0.45 m, radius 0.20 vs 0.08, 2.6× playback cap) and drafted the prose. I rewrote the judgments — the "why" in Cases 3 and 4 is mine — and cut two candidate cases it offered that I could not defend in class. It also built the HTML collaboration map from my case list.

---

## Still thin — fill before submitting

- **NetID** — I wrote `xw3378` from the repository URL; confirm it is the one on record.
- **Game link** — the build currently runs behind a temporary tunnel that expires. Decide whether to submit that link or a fresh one, and say which build it is.
- **Teammate credit** — confirm the line "team project with Maile" is how she wants to be credited.
- **Tool name** — if the agent should be named differently in your records (e.g. a specific product or version), change it in the table and in the last section.
- **Numbers to verify** — 2.6 / 6.05 m/s and the 2.6× cap come from the DEVLOG, not from a fresh measurement.
