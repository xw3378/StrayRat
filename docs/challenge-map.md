# How the challenge changes

Look first at whether win and loss change, then at whether the player's verb changes. If neither changes, it is the same game, just tighter or looser.

| Change | Win/loss changed | Verb changed | Data | Script.field |
| --- | --- | --- | --- | --- |
| Start: (describe baseline feel) | — (baseline) | — (player verb) | field=default | ScriptName.field |
| 3 rats-only stores per level (2 cheese, 1 green spill), different each time; cheese scent flows out of the cheese stores | No | No (stores add a rats-only hiding / search space) | stores open=3, ajar=24°, crack=0.42 m | SRStore.ajarDegrees / SRStore.crackHeight / SRGame.ServerRollStores |
| Left-click squeak = minimap for all players showing the squeaking rat (live) plus each viewer's own position; third MP cheese randomly behind a two-lever gate or in the open; sprayed rats drop their cheese | No | Yes (new rat verb: squeak — reveals the team to the cat as well) | squeakCooldown=5 s, map 2 s + 0.9 s flash, gateCheeseChance=0.5 | SRRat.squeakCooldown / SRHud.squeakMapSeconds / SRGame.gateCheeseChance |
| 2 extra cheese every multiplayer round, one beside each rat spawn; one-time "PRESS R TO SNIFF" box for rats | No (more cheese to store) | No | BonusCheese_1..2 | SRGame.BonusCheeseBit / SRHud.SniffTaught |
