# AvatarLab's people (D158, D159, D160)

Fourteen characters from **AvatarLab** (commit f71e110), the studio's own procedural character generator (Bad Ideas Works); its base body data is
MakeHuman community material, CC0. All in its **chunky** style (Tom's pick), 4,000 to 7,000 triangles. T-pose, Unity bone names, one 1024 px
atlas, 16 clips each, named as the game expects and timed to its walking and running speeds.

* **The bandits' looks** (`Bandit.Looks`): `bandit`, `bandit_2` to `bandit_5` (zonebandit, seeds 4, 11, 12, 13, 14), `raider`, `raider_2`, `raider_3`
  (raider, seeds 2, 11, 12).
* **To try, Shift+F11 on foot** (`PlayerLook.Avatars`): `rookie` (zonerookie 3), `wanderer` (zonewanderer 5), `veteran` (zoneveteran 2), `scientist`
  (zonescientist 6), `trader` (zonetrader 1), `survivor` (survivor 8), and the first bandit and raider.

Beside each: `<person>_Grips.json`, how these hands hold a gun (the finger poses are clips in the GLB). For the eight you can be, also
`<person>_FP_Arms.glb` (arms in first person) and `<person>_FP_Body.glb` (your own body without its head, for looking down).

What they had in their hands was left out: the game gives them guns. Made by `tools/people/export_avatarlab.cjs`: copy it into a checkout's
`tools/`, run `vite --port 5299`, then `electron tools/export_avatarlab.cjs OUTDIR`. Then `python tools/people/avatarlab_finish.py OUTDIR` here (D165). Import twice after a fresh clone.

`masks/`: what each spot of the texture is, for `Shaders/People` (D164); made by `tools/people/avatarlab_masks.py`.
