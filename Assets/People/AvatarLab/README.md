# AvatarLab's people, on trial (D158)

Nine characters from **AvatarLab** (commit 7c11016), the studio's own procedural character generator (Bad Ideas Works); its base body data is
MakeHuman community material, CC0. On foot, Shift+F11 goes through them. T-pose, Unity bone names, one 1024 px atlas, 16 clips each, named as the
game expects and timed to its walking and running speeds.

| File | Type, seed | File | Type, seed |
|---|---|---|---|
| `rookie` | zonerookie 3 | `trader` | zonetrader 1 |
| `wanderer` | zonewanderer 5 | `raider` | raider 2 |
| `veteran` | zoneveteran 2 | `survivor` | survivor 8 |
| `bandit` | zonebandit 4 | `wanderer_realistic` | zonewanderer 5, realistic style (47,874 triangles) |
| `scientist` | zonescientist 6 | | the others: chunky style, 4,000 to 7,000 |

What they had in their hands was left out: the game gives them guns. Made by `tools/people/export_avatarlab.cjs`: copy it into a checkout's
`tools/`, run `vite --port 5299`, then `electron tools/export_avatarlab.cjs OUTDIR`. Import twice after a fresh clone.
