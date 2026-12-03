# Polish landscape vegetation

41 plant types of Polish landscapes (forests, floodplains, uplands, the Tatras, Baltic dunes, orchards, parks,
village hedges, reedbeds, forest floor), two specimens each (A, B) at three levels of detail: 246 GLBs,
glTF 2.0, metres, Y up, pivots on the ground, textures embedded. `catalog.csv` gives Polish, English and scientific
names, heights, triangle counts and where each grows.

Made for Bad Ideas Works by **Lumen** (the studio's Codex teammate) with Python, Pillow and NumPy scripts: geometry
and textures generated, no outside art. White willow B is a pollard (wierzba głowiasta); European larch B is in
autumn gold. Used by Baltic Drive since D136 (Game/Trees/TreeCatalog.cs). Same terms as the rest of the game's own
assets.

Since 2 December 2026 these are Lumen's **light** versions (`Polish_Landscapes_Light.zip`): trees 1,710 / 562 / 224
triangles (LOD0 / LOD1 / LOD2), shrubs and ground plants 768 / 282 / 108 (the first versions: 4,800–7,600 and
10,700 for LOD0). Same names, materials and sizes.

Since 3 December: `Varied/` holds Lumen's varied versions (`Polish_Landscapes_Varied.zip`: eight irregular branch
pictures per species in a 1024 × 1024 atlas instead of two; same triangle counts), LOD0 and LOD1 (164 GLBs);
`Light/` keeps the light pack's LOD2 (224 triangles a tree, 82 GLBs), which casts the near trees' shadows.
