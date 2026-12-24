# Baltic Drive — handoff

Start here. Updated 2026-11-13 (first session, past midnight).

## Where things stand

Milestone 1 — *one Polish voivodeship drivable on Thornwake's world machinery* — is built end to end for Mazowieckie:
importer → packs → streamed ground, roads, buildings, water → a car on Jolt → map screen and GPS. See "Verified" for
what has been checked on Tom's PC (RTX 3080) and what has not.

Where it's going: **`docs/CAMPAIGN.md`** — the single-player story (Tom, 20 Nov 2026): escape post-apocalyptic
Warsaw and drive across Europe to find your friends. A concept; its open questions are Tom's.

## On trial since 23 Dec (D155–D160)

F11 at the wheel: BadMotors cars. F11 on foot: all of NoorArmory's guns, which are the game's own since D161 (lent for a try: your own are things in the pack, on 1 to 3, D162); Shift+F11: AvatarLab's people as your body. Bandits are AvatarLab's for good (D159). People are smooth, with skin and cloth shaders (`Shaders/People`, D165).
How to export again is in the README beside the models. Not run yet: dying while you are an AvatarLab body. Tom's to choose: the cars' size, whether you go chunky too (bandits and the camp's grown-ups are, D166; children can't be), NoorArmory's additions to the Interchange spec.

## All of Poland (30 Nov, D133–D134)

* `map/poland`: 82,224 tiles, 6.8 GB in 136 paks, every voivodeship; the game opens it by default. Views at Walne and
  Bryzgiel (Augustów lakes), Gdańsk, Zakopane with the Tatras, Wrocław: 60 fps, nothing missing.
* Rebuild (Tom's PC, 32 GB; always under the watchdog, and nothing else heavy beside it, test builds included):
  `python tools/osm_import/build_watch.py --log data/work/build_poland_mem.log --floor-gb 2.5 -- python tools/osm_import/build.py data/work/poland2 map --dem data/dem/gugik10 --name poland --workers 1 --height-workers 3`
  39 min from the caches in `data/work/poland2` (road stage, road ground and heights, D133–D134); from scratch many
  hours. A stopped run picks up its saved heights.
* The sea (D135, 1 Dec): needs `data/source/water_polygons/water-polygons-split-4326/` (OSM water polygons, 910 MB
  zip, ODbL); the pack gets `poland.sea` (open-sea tiles). Heights are cached per tile in
  `data/work/poland2/heights_<dem>_tiles_v1`; the rebuild with the sea took 47 min. Close Godot editors while
  building: other games' tests pushed free RAM under the watchdog's floor twice.
* Which water is which (D139): `python tools/osm_import/water_kinds.py` writes `map/poland.water`; run it again after a
  rebuild and hard-link it into `dist/BalticDrive/map`.
* Piers (D143): `python tools/osm_import/piers.py data/source/poland-261121.osm.pbf map` writes `map/poland.piers`; run it
  again for a newer extract and hard-link it into `dist/BalticDrive/map`.
* **Pending rebuild (D153, 17 Dec):** the Towarowa step fix (decks over cuttings stay at street level) is in the importer but not in
  `map/poland` yet: the road stage reruns (v2) and needs ~19 GB free RAM (close ChatGPT, browsers, Discord, Steam). Build with the command
  above but `map/next` as the output folder, then move the old `map/poland.*` (paks, idx, places.json, sea) to `map/poland_d151/` and the
  new ones into `map/` and `dist/BalticDrive/map` while no game runs; then `--autotest=drive --start=67760,640800 --dest=67810,642079`.
* **Next (16 Dec):** rivers flow (D146: `tools/osm_import/rivers.py` writes `map/poland.flow`, hard-link it into `dist`) over stony beds in the mountains (D147); small streams (D148: `tools/osm_import/streams.py` writes `map/poland.streams`, hard-link it too); the inventory with everything
  around you in squares (D149: `Game/MainInventory.cs`, `Game/UI/Inventory*.cs`, `ItemGrid.cs`). BadFactions had its engine round
  (17 Dec, `66eaf49`: the world grows, goals, vehicles, jobs; switches in its Rules). The Allotments
  camp stands (D150: `Game/Factions/`, `Game/MainClans.cs`); next: convoys and patrols as people on the roads, then the other three camps.
* **Godot 4.8 (out 10 Dec 2026), not now (Tom), but worth a branch after the rivers.** Needs .NET 10 (this PC has the SDK; BadBuilding.Core can
  stay net8.0, a .NET 10 game may use it). For us: raycasts into reused results (wheels, bandits), faster removal of many
  nodes (streaming), contact shadows, multi-bounce AO. Texture streaming: only for specially imported textures, and
  world-space shaders must say what they need; experimental. Check first: our depth reads (Water, SunShafts,
  CloudsNear; 4.8 changed when depth is resolved), WaveField's compute, the sky, exported builds. Nothing in its notes about the array trap
  (D145): keep MeshArrays. Wait for 4.8.1.
* Tecton (building studio, has taken BadBuilding in): we switch when its interiors have settled (Tom, 16 Dec), by its
  docs/TECTON_BALTIC_HANDOFF.md. Our `../BadBuilding` is 19 commits behind GitHub (at D47), so its "step one changes nothing"
  does not hold here. Build from `../Tecton`, never from the workshop folder.
* Water plan: docs/WATER.md (Tom's choices: real Baltic, each lake its own, weather waves; lakes and sea first).
  Trees: docs/TREES.md (Lumen's Polish Landscapes pack, 41 plants; lineup with `--autotest=treelineup`).
* Next (Tom, 29 Nov): BadCharacters for every character including the player, with look customization; then water
  (realistic, from scratch, River as reference) and the vicinity inventory, in Tom's order.

## Verified (12 Nov, Tom's PC, RTX 3080, by the self-tests and their screenshots)

* Full Mazowieckie pack: 11,482 tiles, 686 MB, built in 31 min (road heights 5.5 min, heights 15 min).
* Views at Warsaw, Płock, Wyszogród, Kampinos, Radom: 60 fps (vsync), 550 terrain tiles, ~20 km view.
* `--autotest=drive --dest=70500,642500`: the car followed a 4.7 km GPS route through central Warsaw, 4.32 km in 240 s,
  0.9 s off the road, upright throughout (the test's time ran out 370 m short).
* `--autotest=map --dest=<Radom>`: route Warsaw → Radom 104.7 km found in 0.5 s and drawn on the map screen.
* `--autotest=fly` (test map): 6 km at 40 m/s, median 16.7 ms, 3 frames over 33 ms (worst 70 ms), never without ground.
* Fixed on the way: every roof was black on a real GPU (0/0 in the building shader's window maths, D9).

## Verified (13 Nov, after the elevation fill, D13–D17)

* Elevation: 6,290 GUGiK EVRF2007 sheets merged (225 GB downloaded, 2.5 GB kept); 4,607 km² of the bounding box
  still has no survey data, mostly at its edges. Full pack: 11,482 tiles, 820 MB, built in 40 min.
* Dworzec Centralny: ground flat (~115 m), no pit. The viaduct south of it now slopes down along its own deck (D15):
  the street beside the ground-level lane at 68650,640204 went from 5.1 m to 0.6 m above ground; the car passes.
* Trasa Łazienkowska runs in cuttings under Al. Niepodległości, Marszałkowska and Plac na Rozdrożu with the streets
  on short decks above (D16); 157 underpasses, 476 decks, 71 raised junctions across Mazowsze.
* Streets widened (D18): residential/unclassified 6.5 m, tertiary 7 m, 3.5 m per tagged lane.
* `--autotest=drive --start=68600,639300 --dest=70500,642500 --seconds=600`: ARRIVED, 8.54 km, 9.8 s off road,
  upright. The test driver now looks 7 m ahead at low speed and backs off when pinned; it did so twice, at tight
  corners at 69963,642042 and 70461,642454 (worth a look: buildings may stand right at the kerb there).
* Exported EXE (dist/BalticDrive) runs the new pack.

## Not verified

* Driving by hand (keyboard feel, chase camera), long motorway runs at 140 km/h, bridges up close, night.

## How to run and test

See README.md. The map packs are not in git: build them with tools/osm_import (README there; about 30 minutes for
Mazowieckie with the elevation already downloaded). Elevation for Mazowieckie (570 GUGiK blocks, ~2 GB) lives in
`data/dem/gugik10`; the extract in `data/source`.

Handy places (world metres, x east, z south): Palace of Culture 68891,639498; Walne 201248,442252; Bryzgiel
201016,438709; Gdańsk -87302,403714; Zakopane -3635,968226; Wrocław -208629,760628.

The game needs the BadBuilding library cloned beside it (`../BadBuilding`, github.com/badsadcode/BadBuilding): it is a
project reference (D29). Since D150 also BadFactions (`../BadFactions`, github.com/badsadcode/BadFactions), the same way. `--buildings=bb` (or F7 in game) switches to its buildings.

## Architecture in one breath

`tools/osm_import` projects everything with one Baltic-wide Lambert conic (D2), solves road heights on the road graph
from the DEM (D4), writes 2048 m tiles (D5). In the game, `MapData` reads tiles; `MapWorld`/`MapContext` answer height
and road queries; `TerrainStreamer` (Thornwake's nested LOD rings, worker builds, frame budgets, collision in pieces)
draws the ground through `TerrainBuilder`; `MapContentStreamer` meshes roads and buildings in 128 m cells with Dead
Miles' `MapMesher`; `WorldOrigin` moves the float origin (D3). `Car` is Dead Miles' driving model, trimmed.

**Update 21 Nov (D90–D104):** the map is `polska` now: Mazowsze and Podlaskie built as one from merged extracts
(`tools/osm_import/merge.py`, README "Several regions in one map"), 16,861 tiles. Regions in data (`GameData/regions.json`:
presets, tree mixes, named forests); Podlasie's wooden houses, Orthodox churches, Tatar mosques, Catholic churches;
storks; per-car handling (`GameData/cars.json`), parked cars, trucks, wrecks you can drive; sandbox settings
(`GameData/sandbox.json`, F10 menu); Tom's UI set (`Assets/UI`). Next regions: whole voivodeships north first
(region order in memory); GUGiK's WCS may be down: `fetch_gugik.py --empty` then `fill_gugik_sheets.py`.

## Not done / next

* **Open from Tom (14 Nov, late):** F9 dumps in %APPDATA%\BalticDrive\dumps showing missing parts of classic
  buildings, to go through first; and gaps in BadBuilding's top cornices (gzyms) at roof corners.
* **Fixed on 15 Nov:** the fly-far-press-F crash (D30, self-test `--autotest=respawn`), things standing in water
  (D31), tall blocks of flats to BadBuilding and quieter road edges (D32), squares covering their streets, stepped
  riverbanks, names and OSM ids in the tiles (format 8) and the street-district-town HUD (D33). Dump #10 (the "wall of
  earth" by the Wisłostrada tunnel) was a paved area over the road, fixed by D33.
* **BadBuilding and classic buildings overlapping (Tom, 15 Nov, stream; he will show it):** suspects: an outline
  built by BadBuilding while its building:part pieces are still drawn by the classic mesher; balconies, cornices and
  steps reaching into a neighbour that is too far for a party wall; duplicate or overlapping OSM footprints.
* **Done 17 Nov (D57):** minor roads give way where they overlap greater ones, tight-bend folds capped, car parks
  paved, water stripes, pavements across driveways and ramped ends. The leftovers too (Bogatki island filled,
  service roads under junction surfaces, road ends give way); Wyczółki's "mound" is the mapped lane shape.
* **Wobbly, stitched service roads (Tom, 15 Nov; 17 Nov: "not that bad", the kerbs helped):** tight driveway loops look
  jagged at the edges and show seams where ribbon pieces meet or overlap. Suspects: roads meshed segment by segment
  (no shared vertices at joints, so tight bends fold or gap), coarse OSM polylines on curves, the noisy asphalt edge in
  map_road.gdshader, and overlapping service roads without a junction surface. Fixes to try: one continuous strip per
  road with mitred joints, resample curves smoothly, calmer edge noise; check with an F9 dump there.
* **From Tom's side-by-side comparisons (15 Nov):** zebra crossings (OSM highway=crossing nodes and footway=crossing
  ways, painted on the road with stop lines), and checking why some parking lots are missing. In BadBuilding: PRL
  commercial pavilions (an upper floor overhanging the shops on pillars, usually mapped with building:part or min_height).
  Street level: tram overhead wires on their poles (catenary), traffic signs and lights at junctions, more bollards
  and kerb furniture. Distinctive PRL/brutalist landmarks with upside-down stepped floors are override candidates.

* Barriers (D25): fences, walls, hedges, guard rails, bollards to ~600 m; generated looks (Synty pieces later), gates
  are openings only.
* Far roads (D24): ribbons out to ~9 km. Far buildings (D61): every building out to ~8–9 km, simplified, beyond 905 m.
* Tree colours are a fixed mix (some autumn maples and birches); Tom (13 Nov): leave it, seasons and weather will
  drive them in the final game.
* **Testing aids (Tom, 15 Nov):**
  - Map screen without pixels: keep the raster for zoomed-out views, switch to vector drawing per visible tile when
    zoomed in (roads as polylines by class, buildings as polygons, cached as 2D meshes per tile so panning stays fast).
  - Street names on the map screen (D34) and the minimap (D35): done.
  - Where am I, precisely: street name and nearest house number ("Karowa 14"), then the district or village, then the
    town. Needs road names and building addresses (addr:street, addr:housenumber) in the tiles (format change, map
    rebuild), and the place lookup to prefer the smallest nearby place (suburb, quarter, neighbourhood, village within
    a few km) over the nearest big city within 15 km.
* **On foot (Tom, 15 Nov), queued after roofs, the crash and Tom's dumps:**
  **The direction is docs/BalticDrive_OnFoot_Gameplay_Brief.md (Tom and Noor); it wins where the notes below differ:**
  first- and third-person with first-person aiming down sights, gunplay that feels great (bolt-action rifle, handgun,
  AK), approachable ballistics, sound layered and replaceable, health/hunger/thirst, outdoor caches chosen by OSM
  points of interest (no interiors needed), human bandits, everything sparse and generated around the player.
  1. DONE (D38): walking, sprint, crouch, jump, third/first person, in and out of the car, procedural walk cycle.
     Next: real animation clips (retarget a CC0 humanoid library), then weapons. Was: Walking character (Synty, from data/inbox, never committed): third/first person, walk, run, crouch, jump,
     get in and out of the car. Calibrates the interior game scale (D11 in BadBuilding: 1.8 m, camera clearance).
  2. Weapons on a shooting range: aim, shoot, reload, hits on walls and targets; simple ballistics first.
  3. Bots: patrol, notice, chase, cover, shoot back; navigation per streamed chunk (or along roads and pavements
     first), never one navmesh for all of Mazowsze.
     DONE (D129): bandits are BadCharacters people (brick, Tom's pick), in git (`Assets/People/Bandits`, made by
     `tools/people/export_bandits.ts` from BadCharacters cloned beside this folder). Still Synty: the player's body and
     every gun. DONE (D130, D161): the guns are NoorArmory's (Assets/Guns/Armory, tools/guns/export_armory.ts). Next: a brick player,
     with character customization (Tom: later).
  4. Loot caches: placed from what the world already knows (BadBuilding shop_entrance markers, kiosks, garages,
     gate passages and yards, car parks, fuel stations), a pickup prompt and a small inventory; picked-up caches
     remembered by a stable id (first step of the persistent changes).
  DONE (D54): a reason to roam — leads (notes in crates, bandit radios, stashes) to real places 1.2–4 km away,
  guarded stashes. Not yet: Tom's play feedback; the other hooks Tom didn't pick this time (dangerous districts,
  get out of town, scouting by place type).
  DONE (D55): Q/E lean (interact on F, free camera F8); dying where you fall with the view from the eyes, a click
  wakes you at your safehouse (hold K at a home's wall) or a random home 1.5–3 km away; your things stay where you
  fell, marked on the map. Ragdolls: DONE (D56). Later, interiors and a world editor for safehouse
  areas and spawn points (data-driven). After this round Tom wants to go back to world generation, then the other
  Baltic countries.
  Before the friends release (Tom, 18 Nov): player bug reports. F9 already saves a screenshot and a text dump; add a
  text box on F9 for the player's description (written into the dump's Notes), and an easy way to send them to Tom
  (a zip of the dumps folder from a menu, later perhaps an upload to a place Tom chooses). "I really don't want to
  visit all the Baltic countries myself."
  Ideas from Tom (18 Nov), queued:
  - DONE (D80): hitting bandits with the car: a knockdown, they get up if alive, little damage.
  - Car damage and repair, Project Zomboid depth: engine, battery, wheels, windshield, windows, doors, hood, trunk,
    suspension, brakes, seats; each part with its condition, effects on driving, parts found as loot, repairs.
    Needs a design pass with Tom first (how deep, which parts matter, what repair needs).
  Parked cars (Tom, Project Zomboid style): fill mapped car parks and parking lanes (amenity=parking, parking:lane /
  parking:both on streets) with Synty City cars, sparse and generated around the player; some lootable (glovebox,
  boot), some drivable with keys or fuel to find.
  Road pirates (Tom): bandit roadblocks outside the city on the "get out of town" route, placed where the map makes
  an ambush natural (bridges, forest roads, narrow sections, level crossings): wrecked cars across the road, a few
  bandits; drive through, turn back, or fight on foot. Sparse and generated ahead of the player.
  Sage's small extras: footstep sounds by surface (asphalt, slabs, grass, gravel), a torch at night, a car boot as
  storage, fuel and refuelling at fuel stations (their canopies are already mapped), rain using the existing
  wetness value, open and close the gates (state already in the data), a compass and waypoint on the map screen.
* Ideas from Tom (13 Nov), for later:
  - BadVegetation (Tom and Noor, 15 Nov; final name Noor's to give; not before roofs and bugs): plants placed by
    vegetation communities, not one by one (Mazowsze: dry sandy pine woods, moist mixed oak-hornbeam forest,
    floodplain willows and alders, abandoned farmland going grass, shrubs, birch, wood); approximate competition
    (shade under mature trees, light at edges); vegetation history (5 vs 50 years abandoned); urban rules (street
    trees in pits clear of lamps and driveways, courtyards, allotments, hedges). It describes what grows where and why
    (species, position, size, age, provenance); engines and games choose their own assets, instancing and LODs.
  - Override layer keyed by OSM id: replace a building's box with a hand-made model (landmarks first).
  - Fences, walls, gates, bollards, hedges from OSM `barrier=*`, with Synty pieces.
  - A world authoring mode in game that saves to that override layer; the release ships map + edits.
  - BadBuilding (D29, 14 Nov): its buildings are in the game behind the switch (F7 / `--buildings=bb`), for
    flat-roofed town buildings within 600 m. Next: roofs, then making it the default once Tom has driven it.
    Since then: industrial (D63) and offices and towers with parts in the air (D70). Next in BadBuilding: whole
    buildings in parts, socialist realism, brutalism, garages, shacks, cottages.
  - Buildings with interiors (Tom, 14 Nov): mix BadShip (github.com/badsadcode/BadShip, C#: seed + recipe → modular
    exterior with sockets, LODs, collision, metadata) and BadLevel (github.com/badsadcode/BadLevel, Python: room
    graph → floor plans, stairs, doors, validation, gameplay markup) on the OSM footprint, levels and type. Clones
    beside the project (read-only). Proposal in the chat of 14 Nov: exterior from the footprint for every building,
    interiors generated on demand from the OSM id when the player comes close.
    FIRST CUT DONE (D81, BadBuilding D33): staircase blocks you can walk into, stairs on foot, windows from the facade.
    Next: corridor blocks and point towers, kamienica, shops downstairs, balconies, furniture, loot and bandits inside.
  - Interiors under a height map (Tom, 14 Nov): metro stations, basements, bunkers, caves as underground models
    reached through small openings or doors (OSM has every Warsaw metro station, entrance and line); the
    cut-and-cover tunnels (D26) are the same trick at ground level.
  - Pavements: from `sidewalk=*` / `footway=sidewalk`, else estimated for town streets (~2 m, kerb). Ask Tom
    about kerb height and paving look first.
* Sky (D23): Thornwake's volumetric sky, sun and light are in; weather, rain, mist, moon phases, forest rays and
  biome moods are not. Look switches for testing: --grade=N (0 off), --volfog=0, --haze=F, --sat=F.
* Rivers have their own water colour (D139) but no current; flow direction from OSM waterways is not fed to the shader yet.
* `MapRouter` / `MapRoute` / `Navigation` keep world positions as floats: fine within a region (6 cm at 700 km), must
  become doubles before routes cross the Baltic.
* Junctions have their own surfaces (D11); roundabouts and slip roads have not been checked closely.
* Cuttings have sloped earth sides; retaining walls would look right in town. Floating buildings (D17) fixed in code, not yet confirmed by Tom.
* Multiplayer: Thornwake's `Net/` (ENet, host-authoritative) not brought over yet.
* Other regions: the importer takes any Geofabrik extract; elevation outside Poland needs another source
  (Copernicus GLO-30, or national bare-ground models: Lantmäteriet, Kartverket, SDFI, Maa-amet, MML, LGIA, LVM GEO).
