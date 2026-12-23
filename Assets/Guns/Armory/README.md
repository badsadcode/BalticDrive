# NoorArmory's guns, on trial (D158, D160)

Nine guns from **NoorArmory** (commit 7a38c34), the studio's own procedural weapon generator (Bad Ideas Works): the studio's own work, part of
Baltic Drive. On foot, F11 goes through them. Seed 7, detail "mid", 1024 px textures, moving parts apart.

| File | Type / style | Handles as |
|---|---|---|
| `infantry_rifle` | rifle_bolt / infantry | `mosin` |
| `scrap_rifle` | rifle_scrap / rifle, with its scope (clear glass; you look through it) | `mosin` |
| `assault_rifle`, `para_carbine` | rifle_stamped / classic, folding | `ak` |
| `drum_smg` | smg / drum | `ak` |
| `service_pistol`, `steel_pistol` | pistol / classic, steel | `pistol` |
| `revolver` | revolver / service | `pistol` |
| `scrap_pistol` | pistol_scrap / pipe | `pistol` |

Made by `tools/guns/export_armory.ts`: copy it into a checkout's `tools/`, then `tsx tools/export_armory.ts OUTDIR`. The game reads the anchors
`muzzle_point`, `eject_point`, `hand_l_grip`, `sight_eye` and moves `slide`, `bolt`, `attachment_mag` (`WeaponDef.Armory`).

Each gun has a manifest `<gun>.noor.json` (the game reads the rounds and calibre from it) and the recipe it was made from, `<gun>.recipe.json`.
The clips `Fire`, `Cycle` and `Reload` in the GLB move the parts: hammer, slide or bolt, cylinder, magazine.
Import twice after a fresh clone: Godot unpacks the textures first.
