# Models for items and for the camp (D149, D150)

Asked by Tom, 17 Dec 2026: "what 3D models do we need for props, like items?"

Today a thing on the ground is its painted picture, turned to face you; only the petrol can and the generator are real
models. Drop a GLB at the path below and the game uses it at once, with no code change.

**All of them**

- **Path:** `Assets/Props/Items/<id>.glb`. The id is the file name, exactly as written here.
- **Units and axes:** metres, +Y up, origin at the **bottom centre**, lying or standing the way it would on the ground. Front faces **+Z**.
- **Size:** real size (given below). The game doesn't scale it.
- **Detail:** low poly, flat colours or one small texture (256 px is plenty). Small things about 50 to 300 triangles, big ones up to 1,000.
  There can be fifty of them on one floor.
- **Look:** match the painted pictures in `Assets/UI/icons/items/<id>.png`: same colours, a bit worn. Labels in Polish, but **no real brands**.
- One mesh, one material if you can. No lights, no collision shapes, no animation.

## Start here: 12 that give the most

You see these most often, or they look worst as a flat picture.

| id | What | Size, about |
|---|---|---|
| `water` | 1.5 l plastic bottle, blue cap | 9 cm wide, 32 cm tall |
| `empty_bottle` | the same, crushed, lying down | 30 cm long |
| `beans` | tin with a paper label | 8 × 11 cm |
| `medkit` | red bag with a white cross and a zip | 24 × 18 × 9 cm |
| `firewood` | armful of split logs, tied | 36 × 24 × 24 cm |
| `plank` | one plank | 14 cm × 2.5 cm × 1.4 m, lying |
| `axe` | hand axe, wooden handle | 60 cm long, lying |
| `saucepan` | enamel pot, chipped | 22 cm wide, 14 cm tall |
| `potatoes` | net bag of potatoes | 28 × 24 × 18 cm |
| `kielbasa` | a ring of sausage | 25 cm across |
| `camping_stove` | burner on a gas canister | 14 cm wide, 22 cm tall |
| `radio` | transistor radio with an aerial | 30 × 18 × 7 cm |

## The rest, by shape

Many share a body, so one model with another label or colour does for a whole row.

| One body | ids | Size, about |
|---|---|---|
| **Tins** | `sprats` (flat, oval), `luncheon_meat` (square), `pate` (small, flat) | 6 to 11 cm |
| **Jars** | `pickles`, `jam` (small), `compote`, `sauerkraut` | 9 cm wide, 9 to 17 cm tall |
| **Bottles** | `dirty_water` (as `water`, murky), `mineral_water`, `vodka`, `disinfectant` (small), `molotov` (a rag in its neck) | 12 to 30 cm tall |
| **Cans, cartons** | `cola`, `juice`, `gas_canister` | 12 to 22 cm tall |
| **Small boxes** | `painkillers`, `plasters`, `matches`, `tea`, `nails`, `batteries` (two, no box) | 4 to 14 cm |
| **Packets** | `crackers`, `wafer`, `kabanos`, `instant_soup`, `dried_mushrooms`, `prunes` | 10 to 20 cm |
| **Paper bags** | `rice`, `rusks` | 12 × 22 cm |
| **Plates and mugs** | `coffee_mug`, `hot_tea`, `hot_soup`, `kartacze`, `placki`, `kabanos_rusks` | 9 to 22 cm |
| **Pots with food** | `bigos`, `cooked_rice` (both the `saucepan` body, filled) | as `saucepan` |
| **Cloth** | `rag`, `towel`, `sheet`, `bandage`, `makeshift_bandage` | 8 to 35 cm |
| **Long tools** | `hammer`, `screwdriver`, `kitchen_knife`, `scissors`, `torch` | 15 to 33 cm, lying |
| **Little things** | `can_opener`, `lighter`, `candle`, `thread`, `soap`, `toothbrush`, `coins`, `duct_tape`, `toilet_paper` | 3 to 18 cm |
| **Books** | `book`, `book_kuchnia_podlaska`, `book_pierwsza_pomoc` (thin), `book_poradnik_przetrwania`, `photo_album` (big), `newspaper` | 15 to 30 cm |
| **Vegetables** | `onion`, `cabbage` | 8 cm, 22 cm |
| **Coils** | `rope`, `siphon_hose` | 25 to 30 cm across |
| **Big** | `plastic_barrel` (blue, 60 × 72 cm), `barricade_boards` (a bundle, 24 × 8 × 72 cm) | |

Already there: `petrol_can` and `empty_petrol_can` (Tom's can), the generator.

## For the Allotments, the first camp

These are simple coloured shapes made in code now. Folder for later: `Assets/Props/Camp/`; tell Sage when some exist, they
need a line of code each.

| What | Size, about | Note |
|---|---|---|
| Long table and a bench | 0.85 × 0.77 × 3.0 m; 0.3 × 0.47 × 2.9 m | home-made, planks |
| Big soup pot on a tripod | tripod 1.65 m, pot 60 cm across | the fire itself is the game's |
| Vegetable bed frame | 1.5 × 0.2 × 4.4 m | boards and dark soil, empty |
| Carrots, cabbage, tomatoes on a cane, potatoes, onions | 10 cm to 1.25 m | one plant each; there are hundreds, so under 100 triangles |
| Shovel, watering can, rake, wheelbarrow | real size | the first two go in people's hands |
| Water barrel with a tap | 60 cm wide, 95 cm tall | |
| Saw horse, chopping block, woodpile | 1 to 1.7 m | |
| Garden gate with a board for the sign | 4 m wide, 2.6 m tall | leave the board empty, the game writes on it |
| **Gnomes** | 35 cm tall | as many as you like. This is the most important row. |
