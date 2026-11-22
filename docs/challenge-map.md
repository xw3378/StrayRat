# How the challenge changes

Look first at whether win and loss change, then at whether the player's verb changes. If neither changes, it is the same game, just tighter or looser.

| Change | Win/loss changed | Verb changed | Data | Script.field |
| --- | --- | --- | --- | --- |
| Start: (describe baseline feel) | — (baseline) | — (player verb) | field=default | ScriptName.field |
| 3 rats-only stores per level (2 cheese, 1 green spill), different each time; cheese scent flows out of the cheese stores | No | No (stores add a rats-only hiding / search space) | stores open=3, ajar=24°, crack=0.42 m | SRStore.ajarDegrees / SRStore.crackHeight / SRGame.ServerRollStores |
