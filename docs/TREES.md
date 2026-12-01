# Trees for Poland (candidates, 1 Dec 2026)

**Update, same evening:** Lumen (Codex) generated `Polish_Landscapes.zip` for Tom (same folder): 41 plant types in 12 habitats
(alpine, Baltic dunes, conifer forests, floodplains, forest floor and heath, lowland broadleaf, orchards, parks and
avenues, reedbeds and sedges, regrowth and edges, upland forests, village hedges), A and B specimens, LOD0 and LOD1,
164 GLBs with a `catalog.csv` (Polish, English, scientific names, placement). It covers every species below,
including all the "missing" ones. White willow B is a pollard (wierzba głowiasta), larch B is in autumn gold.
Unpacked in `data/trees/polish_landscapes/`; the lineup uses `data/trees/candidates_pl/` (43: every A, plus the
pollard willow and autumn larch).


Tom's vegetation packs (`E:\AntiGrav\JustBadTEXTURES`, made by Lumen, the studio's Codex teammate, with Python scripts: geometry and textures,
no outside art). Each species comes in two growth forms (A, B) and two levels of detail (LOD0 about 4,800–6,500
triangles, LOD1 about 2,000). Far away the game already uses impostors. Nothing is in `Assets/` yet: the lineup
(`--autotest=treelineup --trees=data/trees/candidates`) is for Tom to judge first.

## Usable (22 species)

| # | Tree | Polish | Where it would grow in the game |
|---|---|---|---|
| 1 | Scots pine | sosna zwyczajna | Everywhere, the main forest tree (~60 % of Polish forest); dominant in the north, east and on sand, Baltic dunes |
| 2 | Norway spruce | świerk pospolity | Mountains (Tatras, Sudetes, Beskids), north-east (Augustów, Białowieża), mixed with pine |
| 3 | Silver birch | brzoza brodawkowata | Forest edges, young woods, field balks, villages, abandoned land (perfect for a world going wild) |
| 4 | English (pedunculate) oak | dąb szypułkowy | Lowland broadleaf and mixed forests, old park and avenue trees, lone field oaks |
| 5 | Sessile oak | dąb bezszypułkowy | Drier hills and uplands, mixed with pine and hornbeam |
| 6 | European beech | buk zwyczajny | Uplands and mountains, Pomeranian beech woods (Kashubia, Wolin) |
| 7 | European hornbeam | grab pospolity | Oak-hornbeam forests across the lowlands (Białowieża's classic mix) |
| 8 | Silver fir | jodła pospolita | Carpathian and Świętokrzyskie forests with beech and spruce |
| 9 | European larch | modrzew europejski | Mixed in plantings, uplands, Sudetes; turns gold in autumn |
| 10 | Black alder | olsza czarna | River banks, lake shores, wet alder carr (ols), Podlasie and Biebrza |
| 11 | White willow | wierzba biała | River banks, ditches, village ponds, pollarded rows along roads |
| 12 | European ash | jesion wyniosły | Floodplain forests with alder and elm, river valleys |
| 13 | Eurasian aspen | osika | Forest edges, clearings, young regrowth |
| 14 | European rowan | jarząb pospolity | Forest edges, mountain slopes, town greens (red berries) |
| 15 | Wild cherry | czereśnia | Forest edges, roadside, villages |
| 16 | Small-leaved lime | lipa drobnolistna | Town streets and parks, church yards, oak-lime-hornbeam forests |
| 17 | Norway maple | klon zwyczajny | Town streets, parks, mixed woods |
| 18 | European white elm | wiąz szypułkowy | Floodplain forests, river valleys (Vistula, Bug) |
| 19 | Common hazel | leszczyna | Undergrowth in broadleaf woods, hedges, forest edges |
| 20 | Blueberry (stand-in for bilberry) | borówka | Forest floor under pine and spruce (ours is the American lowbush; the generator could make the Polish bilberry, *Vaccinium myrtillus*) |
| 21 | Mountain pine | kosodrzewina | Tatras and Karkonosze above the tree line |
| 22 | Dwarf willow | wierzba zielna | Highest Tatra slopes (tiny, a ground cover) |

## Missing (worth generating, Lumen's generator can make them)
* **Horse chestnut** (kasztanowiec): the town and school-yard tree of Poland.
* **Poplars** (topola, black and Lombardy): rows along country roads, river valleys, old farm windbreaks.
* **Black locust** (robinia, grochodrzew): railway embankments, wasteland, very post-apocalyptic.
* **Juniper** (jałowiec): heaths and sandy pine woods.
* **Sycamore maple** (jawor): uplands and parks.
* **Apple, pear, plum, sour cherry**: orchards (the map already has orchard land cover) and village gardens.
* **Elder** (czarny bez), **hawthorn** (głóg), **blackthorn** (tarnina), **lilac** (bez lilak): hedges, village edges.
* **Sea buckthorn** (rokitnik) and dune grass (piaskownica): the Baltic dunes, now that there's a sea (D135).
* **Reeds** (trzcina) and **sedges**: lake and river shores, part of the water work (docs/WATER.md).
* **Bilberry** and **heather** (wrzos): the real Polish forest floor.

## How they could be placed (later, once Tom picks)
OSM forests carry `leaf_type` (needleleaved / broadleaved / mixed) on many areas; with the region (north, uplands,
mountains), the height (the Tatras' bands: beech-fir, spruce, mountain pine, alpine), the distance to water (alder,
willow, ash, elm) and the land cover (park, cemetery, orchard, forest edge), each forest gets a believable mix.
