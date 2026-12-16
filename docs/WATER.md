# The water (plan, 1 Dec 2026)

Tom: "Has to be a masterpiece." Low-poly world, realistic water: the contrast is the point.

## Tom's choices
* **The Baltic is the real Baltic:** brackish, green-grey to steel-blue, a few metres of visibility, teal over sand
  in sunshine. Honest and moody.
* **Each lake its own:** big lakes (Masuria, Wigry, Śniardwy) deep blue-green and clear; small forest lakes dark,
  tea-brown from peat; shallow reedy ones greener and murkier.
* **Wind and weather drive the waves:** glassy calm mornings, chop on windy days, Baltic storms with whitecaps and
  surf on the beaches; lakes ruffle in gusts.
* **Lakes and sea first,** then River's flowing water for Polish rivers (River, cloned read-only beside this repo:
  `docs/WATER.md` there, `Game/Shaders/River.gdshader`).

## The bar (Tom, 1 Dec)
Water is to be something Bad Ideas Works is good at, in every project. Tom's references: **Sea of Thieves**,
**Windrose**, and the surface in **Under the Waves**' cinematics: choppy, peaked crests with smaller crests riding
between the big ones. We copy what makes them work, never their art:
* **Many scales at once:** a wave spectrum, not a handful of sine waves. Long swell, wind waves on top, ripples on
  those, each scale moving at its own physically right speed (FFT ocean in a few cascades, Tessendorf).
* **Choppy crests:** the surface also moves sideways (horizontal displacement), which sharpens crests into peaks
  and flattens troughs; where it folds, foam is born and lingers.
* **Light through the crests:** thin water at a crest glows (subsurface scattering), the classic Sea of Thieves teal;
  ours will be the Baltic's green.
* **Foam with memory:** whitecaps fade slowly and drift instead of blinking on and off.
* **Shading that reads the real sky,** sun glitter spreading with roughness, and a horizon that stays sea, not white.
Kept engine-neutral in its maths and data (Baltic Drive 2 moves to NoorEngine), so the same water can serve River
and later projects.

## What we had (and why it started from scratch)
The old `water.gdshader` came from Thornwake: refraction, absorption, caustics, SSR, foam, Gerstner waves. In
Baltic Drive it never gets its wave uniforms (no waves at all), every water vertex says "lake", and the sky it
reflects is two constant colours, which is why far water turns white. The water mesh is the terrain's own (2 m near,
coarser far), too coarse and too tile-bound for real waves.

**15 Dec: steps 1–3 done (D139); 4 done: FFT waves, gusts and lingering foam (D140), a fine
seamless mesh near the camera (D141); 5 done for the open sea: surf, run-up, wet sand
(D142).** 6 done too: rivers run (D146).
Mountain rivers have shallow stony beds and boulders (D147), small streams their own channels and water (D148).
Left: weirs, eddies behind bridge piers, a current that pushes.

## Steps (each ends with screenshots for Tom)
1. **Look-dev views:** a self-test with fixed shots (a Baltic beach at Hel/Jastarnia, open sea, Walne, a forest
   lake, a reedy lake; dawn, noon, overcast, sunset, night; calm and windy) so every change is compared like for like.
2. **Which water is which:** the build gives every water area a kind (sea, big lake, forest lake, reedy lake, river)
   from OSM tags, area and surroundings, stored with the water grid (a tile format bump), plus the distance to the
   shore for surf and colour.
3. **The surface, shaded properly:** real sky and sun reflections (the engine's sky, not two colours), screen-space
   reflections for shores and trees, absorption and scattering per kind (the Baltic's green, the forest lakes' tea),
   refraction, sun glitter that spreads with the waves, foam that looks like lace not paint, caustics on shallow
   beds, a correct horizon.
4. **Waves from the wind:** a weather wind (speed, direction, gusts) shared by sky, trees and water; ocean waves
   from a real wave spectrum computed on the GPU (several scales), fetch-limited chop on lakes, whitecaps where crests
   fold; a fine water mesh that follows the camera so waves are real geometry near you.
5. **Shores:** surf breaking on the Baltic beaches, swash running up the sand, wet sand behind it, foam lines,
   calm reedy edges on lakes.
6. **Rivers:** River's flowing water, driven by currents worked out from OSM waterways and the DEM.

Looks (colours, murkiness, wave sizes) are Tom's call at each step.
