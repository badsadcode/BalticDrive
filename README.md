# Baltic Drive

Drive the real Baltic — Poland, Lithuania, Latvia, Estonia, Finland, Sweden, Norway and Denmark — built from
OpenStreetMap and real elevation. Godot 4.7.2 .NET (C#), Forward+, Jolt physics.

Baltic Drive combines two earlier projects:

* **Dead Miles** — the OpenStreetMap importer, tile format, road and building meshes, routing and map screen.
* **Thornwake** — the world machinery: nested-LOD terrain streaming with worker-thread builds and frame budgets, the
  moving (rebasing) origin, and the water shaders.

**Milestone 1** (in progress): województwo mazowieckie, drivable on that machinery with real ground heights.

## Running

1. Build a map (see [tools/osm_import/README.md](tools/osm_import/README.md)) into `map/` (git-ignored).
2. Open the project in Godot 4.7.2 .NET and run, or from a terminal:

```bash
godot --path . -- --map=mazowsze --place=Warszawa
```

Keys: W/S drive and brake, A/D steer, Space handbrake, C camera, H lights, R back onto the road, F get in or out,
F8 free camera (right mouse to look, WASD/QE, Shift/Ctrl faster). On foot: WASD, Shift run, Ctrl crouch, Q/E lean,
V first/third person, 1/2/3 your guns (the ones you've found), F crates and the car, H medkit, M map.

Command-line options (after `--`): `--map=NAME`, `--mapdir=PATH`, `--place=NAME` or `--start=x,z` (world metres),
`--fly`, and the tests below.

## Tests

The game tests itself (`Game/Tests.cs`); results go to the log as `[Test]` lines, screenshots to `--shots=DIR`.

```bash
godot --path . -- --map=mazowsze --views="68891:639700:60:0:-12;68891:639498:400:30:-35" --shots=C:/temp/shots
```

* `--views=x:z:above:yaw:pitch;...` — go to each view, wait for everything to stream in, save a screenshot.
* `--autotest=fly --speed=40` — fly 6 km at 40 m/s, report frame times and frames without ground collision.
* `--autotest=drive` — the car keeps to the road for 20 s; reports speed and time off the road.
* `--autotest=craft` — the crafting list (Tab) photographed; a bandage made in real time (photographed half-way), kartacze interrupted by a hit; rags, rice, herbata, kartacze made by tags; a molotov refused, then made with vodka (D106, D107).
* `--autotest=generator` (with `--place=Trześcianka`) — generators found nearby; a can taken, an empty one refused, petrol poured, started (a bandit 80 m off comes to look), fuel burnt, carried and put down; day, night and carry shots (D109).
* `--fly --autotest=water` — the fixed water views (sea, lakes, river; calm to storm), with GPU times; `--wind=` (m/s) sets the wind over the water
* `--autotest=pier --start=-92440,392750` — the car along Sopot's pier, then you out on the deck (D143)
* `--look=0..3` — clear days: 0 the old grade, 1 Clear, 2 Rich (default), 3 Deep; `--buildings=classic` for plain buildings (D144)
* `--fly --hop=2 --quitafter=1200` — the stress test: another city every 2 s for 20 minutes (D145); run it on the exported game
* `--autotest=heat` (with `--place=Białowieża`) — cooking needs heat: a tree chopped for firewood, a campfire built, rice and tea cooked on it, a bottle filled at a pond, river water drunk raw and boiled on a camping stove, the fire burns out and is relit; day, night and chopping shots (D111).
* `--autotest=books` — recipe books: kartacze refused until the cookbook is read (15 s, photographed), then kartacze and placki made; knowledge kept in a file (D112).
* `--autotest=skills` — Cooking levels up after five pots of rice (faster, the note photographed); First aid, Woodcraft, Mechanics and Shooting effects checked; XP read back. Every autotest keeps its XP in user://skills_selftest.json (D113).
* `--autotest=bigos` — the bigos test (yes): a pot started, four ingredients added, reheated three times, photographed, carried into a box and back, eaten serving by serving until the saucepan comes back (D114).
* `--autotest=fresh` — food going off on the play clock: kiełbasa fresh, stale (eaten at 60 %), rotten (recipes skip it, hunger skips it, eating it hurts); fridge loot of mixed ages; a stale bigos reheated fresh (D115).
* `--autotest=ui` — the rucksack and the notebook photographed: Tab with a varied pack, an item card, a cupboard beside the rucksack (D117).
* `--autotest=wells` (a map built with wells, e.g. `--map=podlaskie_wells --start=214000,536000`) — wells, hand pumps and springs counted and photographed, a bottle filled at a well (D121).
* `--autotest=fuel` (add `--lang=pl` for Polish) — the car burns petrol (litres per 100 km logged), runs dry and stops pulling; in the workshop a siphon hose and an empty can take 5 litres out and the can goes back in; a can from the pack poured into the car beside you; petrol in the found cars around (D123).
* `--autotest=pumps` (add `--lang=pl` for Polish) — to the nearest petrol station: its pumps dead without power, a generator started beside them, the car filled (F, F to stop), an empty can filled; nothing saved (D124).
* `--autotest=allotments` (with `--start=67800,642200`) — the Allotments camp (D150): its people through a day, talking, being fed, digging a bed, and what a shot does. `--autotest=clanclock`: the day goes by, what news reaches them, saving and reading back.
* `--autotest=bodywindow` — two bandits fall, F at a body opens the window with their rounds in squares (D151). `--hitches[=ms]` on any run: every slow frame and where its time went.
* `--autotest=around` — the inventory window on everything around you: things dragged with a real mouse between the pack, the ground and the boot, one turned with R, the generator into your arms and the boot, what must be refused; then carried out and loaded with F (D149).
* `--autotest=itempics` — renders pictures for items that have none into `Assets/UI/icons/items` (D149).
* `--autotest=boot` (add `--lang=pl` for Polish) — F behind the car opens its boot; things moved in, too much refused, the load's weight on the car; Tab from the seat; the boots of found cars logged; the containers file put back, even after a crash (D125).
* `--autotest=fridge` — a generator left running by a fridge while you're 800 m away for an hour of play: it burns its tank meanwhile and stops; the kabanos in the fridge comes out younger than the one left out (D127). The interior test's `--interior-fridge` opens a real fridge with a generator running (the prompt and the note).
* `--autotest=gunlife --startgun=revolver` — a gun as a thing: keys, loaded rounds through ground, cupboard save and pack, unloading, a shell's pellets, dying and taking everything back from the body (D163), the odds of finding one (D162). `--startgun=NAME|none` on any run: the gun you start with.
* `--autotest=gunlineup [--guns=res://folder]` — the game's guns (NoorArmory's) hung in rows on the street with their names and lengths, pistols at 2.5x (D130). The shooting tests (`shoot`, `range`, `tpgun`, `banditlook`) cover how they're held and fired.
* `--autotest=treelineup --trees=FOLDER` (with `--off=trees` and an open `--start=`) — every .glb in a folder loaded at run time, stood in a row with name, height and triangles, photographed four at a time (tree candidates, docs/TREES.md).
* `--autotest=looks` — the survivor screen (D137): opened, three random survivors, Done, the dressed player photographed; your own look file put back.
* `--autotest=shading` — AvatarLab's people and a brick one in a row, then each from close by, then what the shaders cost with a crowd of forty (D165); evening with `--hour=18`.
* `--autotest=campfolk` — everything the camps' grown-ups do, with what they hold, eight at a time; then all 24 of them standing (D166).
* `--autotest=people` — five of the bandits' BadCharacters bodies in a row on the street, each playing one of its own clips (walk, run, sprint, crouch; crawl, carry; talk, eat, sit), a shot of each set and a close-up (D129).
* `--autotest=build` (add `--lang=pl` for Polish) — the four things you build: each placed with its ghost (red at the car first, then turned until it fits) and built with F; barricade boards cut only at the workbench; the crate opened and filled, half an hour of rain bottled, the barricade shot down; the containers file put back (D128).
* `--autotest=takecar` — out of the car, take the nearest wreck if it runs (else why not), drive it, back to the old car (D99). With `--sb.wrecks.runners=1` every wreck runs.
* Sandbox settings for any run: `--sandbox=apocalypse` (a preset from `GameData/sandbox.json`) or `--sb.loot.abundance=2` (one setting).
* `--autotest=trialcars` — F11 through every BadMotors car where you start: each settles, is photographed, pulls away and stops (D156).
* `--autotest=trialgear` — on foot: AvatarLab's people in a row, NoorArmory's guns (hip, sights, shot, reload), the bodies with guns, the bandits' looks in a row, bandits with the guns, close-ups of hands, what you see looking down, aiming and reloading as each body (D158–D160).
* The car bench, no map needed (D155): `godot --headless --fixed-fps 60 --path . res://Game/Vehicle/CarBench.tscn -- --cars=a.glb,b.glb` checks car models from `Assets/Vehicles`
  (names, hubs, hinges, tyres on the road, driving, braking, turning, standing as a wreck) and ends with the number of failures; with a screen and `--shots=DIR` it photographs them.
* `--autotest=tip` — double lane changes at 50/70/90 km/h, full-lock turns, a handbrake turn: the worst roll and any flips (D97). `--grip=K` and `--antiroll=0` for tuning.
* `--autotest=leads` — a lead to a guarded stash (D54): map, arrival, guards, stash, the next lead.
* `--autotest=lean` — leaning left and right, first and third person (D55).
* `--autotest=death` — dying, waking elsewhere, going back for your things, a safehouse (D55).
* `--autotest=farbench [--at=x,z]` — far buildings shown and hidden 90 m up: GPU time per frame (D61).
* `--autotest=banditpath [--nav=0]` — a bandit behind a building finds a way round to you (D62).
* `--autotest=grassbench` — grass on and off at the grassiest spot near the start: GPU time per frame (D59).
* `--autotest=roadscan [--radius=3000]` — lists bends tighter than their road is wide, with a `--views=` line (D57).
* `--autotest=ragdoll` — a bandit and the walker falling as ragdolls, an origin shift under a body (D56).
* `--autotest=knockdown --start=68600,639300` — the car knocks a bandit down; it lies, gets up, engages; a hurt one dies (D80).
* `--autotest=interior --start=68600,639300 --buildings=bb` — into a block of flats: the door, the landing, up the stairs on foot, flats, a top-floor window, and out (D81). Options: `--interior-loot` (search furniture, take things, the pack; D89; with `--interior-fridge` a generator runs for the fridge, D127; the block at `--start=71500,641500` has kitchens, the one above only studios), `--interior-angle=M` (come at the door from the side), `--interior-want=loggia`, `--look=sofa,bed_double` (photograph pieces), `--cams="x,y,z,yaw,pitch;..."` (stand where an F9 dump was taken), `--interior-safehouse` (claim a flat, die, wake in it; D88).

## Layout

| Path | What |
| --- | --- |
| `Game/Core/` | Projection (world ↔ lat/lon), hashing, logging — plain C# |
| `Game/Map/` | Tile reader (`MapData`), map queries (`MapWorld`, `MapContext`), road/building mesher, skyline, router (from Dead Miles) |
| `Game/World/` | Moving origin, terrain streamer and tile builder (Thornwake's scheme), map content streamer |
| `Game/Vehicle/` | The car |
| `Shaders/` | Terrain, road, building (Dead Miles), water (`Water/`, our own: D139) |
| `Assets/` | Models in use (Quaternius, CC0) |
| `tools/osm_import/` | Python importer: OSM extract + elevation → tile packs |
| `tools/dem/` | Elevation download (GUGiK NMT for Poland) |
| `docs/` | Decisions log, tile format, handoff |
| `data/`, `map/` | Local only (git-ignored): sources, elevation, asset drops, built map packs |

## Licences

Map data © OpenStreetMap contributors, ODbL 1.0 — the generated packs are a derived database under the same licence
and the credit must stay visible in the game. Elevation for Poland: GUGiK (free for any use). Models: Quaternius, CC0.
