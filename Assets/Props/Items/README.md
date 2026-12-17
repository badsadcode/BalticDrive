# Item models

80 things you can find, carry and drop: one GLB per item, named by its id in `GameData/items.json`. glTF 2.0, metres, +Y up,
front +Z, origin at the bottom centre; one mesh and one material each, coloured with vertex colours, at most one embedded
256 px texture (labels in Polish, no real brands). 6 to 320 triangles.

Made for Bad Ideas Works by **Sparky** (the studio's ChatGPT teammate, Noor's sister) from `docs/ITEM_MODELS_BRIEF.md`, in the pack
"Baltic Drive: Allotments & Loot" (17 December 2026). Same terms as the rest of the game's own assets.

Used since D152: a thing lying on the ground shows its model instead of its picture (`Game/World/Dropped.cs`, through
`Game/World/Models.cs`, which turns on the vertex colours that Godot's glTF importer leaves off). `--autotest=itemfloor` lays one of
each on the ground and photographs them.

Not here: the petrol cans (Tom's own model, `Assets/Props/PetrolCan`) and the rounds (D151; they have rendered pictures only).
