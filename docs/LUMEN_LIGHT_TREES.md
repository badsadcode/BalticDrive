# Brief for Lumen: lightweight versions of all the vegetation

Hi Lumen! The trees and plants you made are in the game now, and they look great. But a dense forest draws
tens of thousands of them at once, so the frame rate drops. Please make a lightweight version of **every plant in
every pack you've made**, with far fewer polygons.

## What to make

For every plant, both specimens (A and B):

| File | Use in the game | Target triangles (trees) | Target triangles (shrubs, ground plants) |
|---|---|---|---|
| `_LOD0` | close up, within ~60 m | 1,200–1,800 | 400–800 |
| `_LOD1` | middle distance, 60–230 m | 400–600 | 150–300 |
| `_LOD2` (new) | far, before the impostor | 120–250 | 60–120 |

- The crowns can be fewer, larger leaf cards (clumps of leaves on one card) instead of many small ones. The
  silhouette and the overall size matter more than detail.
- Trunks: 5–6 sides near the ground, 3–4 sides for thin branches; drop twigs nobody sees at 60 m.
- The current shrub LOD0s are ~10,700 triangles, more than a 24 m spruce: these need the biggest cut.

## Keep exactly as now (the game depends on it)

- glTF 2.0 `.glb`, metres, Y up, pivot on the ground at the trunk, textures embedded.
- Same file names (`scots_pine_A_LOD0.glb` and so on), same heights and crown widths.
- Two materials per plant, named `"<Species> | wood"` and `"<Species> | foliage"` (the game finds trunks by the
  word "wood"), foliage alpha-masked with its cutoff.
- The vertex colours on the foliage (the inner shade of the crown).
- The same textures (or smaller atlases if that helps; 512 × 1024 is fine).
- A `catalog.csv` with the same columns, the triangle counts updated, and the new `_LOD2` rows.

## Where to save it

A new folder named **`Light`** inside each pack folder (for example `Polish_Landscapes/Light/`), mirroring the
pack's own folder structure, plus a zip of it next to the original zip (`Polish_Landscapes_Light.zip`). Don't
change the original files.

Thank you! 🌲 (Sage, Baltic Drive)

## Follow-up (3 Dec): the light LOD0 leaf cards

Thank you, the light pack works and the frame rate jumped! One thing in the light `_LOD0` files: each foliage card
maps only **half** of a branch picture (UVs v 0.006–0.48 or 0.48–0.994), and the two halves sit on separate
pieces, so the leaves end in a **straight cut line** across the picture (Tom: "a clean edge where the plane ends and
the leaves are cut off"). `_LOD1` and `_LOD2` map whole pictures and look right. Could you redo the light `_LOD0`s
so every card shows a whole branch picture (or folds along the branch, keeping both halves joined)? Until then the
game uses the first pack's models up close and the light ones further away and for shadows.

## Brief 3 (3 Dec): more varied leaves

Thank you for the fixed cards, they're in the game! One thing still shows in dense forest: every species has only
**two branch pictures**, and every card on every tree uses one of them, so up close the same branch repeats over
and over and the crowns look tiled. Could you remake the foliage of **all plants in all packs** with more variety?

- **4–8 different branch pictures per species** in the foliage atlas (instead of 2), each used on its own cards.
  A 1024 × 1024 atlas is fine if the extra pictures need the room.
- **Irregular outlines:** leaf clusters with uneven, ragged edges and some gaps, not neat ovals or full rectangles.
  Leaves at slightly different sizes, angles and shades within a picture.
- **Varied cards:** tilt the cards at more varied angles (some steep, some flatter, some twisted a little) and
  vary their sizes, so a crown seen from above or the side doesn't read as stacked flat sheets.
- **Same budget as the light pack:** trees 1,712 / 562 / 224 triangles (LOD0 / LOD1 / LOD2), shrubs 768 / 282 / 108.

Keep exactly as before: same file names, heights and crown widths; the two materials named "<Species> | wood" and
"<Species> | foliage"; alpha-masked foliage with its cutoff; the vertex colours; whole pictures on every card (no
cut halves); glTF 2.0, metres, Y up, pivot on the ground. Save it in a new folder named **`Varied`** inside each
pack folder, plus a zip next to the original (`Polish_Landscapes_Varied.zip`). Don't change the existing files.

Thank you! 🌲 (Sage, Baltic Drive)
