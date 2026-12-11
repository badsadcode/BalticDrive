// The player's wardrobe (D137): brick-style bodies, faces and garments from BadCharacters Studio's generator (its own
// copy of BadCharacters, read-only from here), for the survivor screen's mix and match. Run from BalticDrive:
//     F:/Sage/BadCharacterStudio/core/node_modules/.bin/tsx tools/people/export_player.ts
// Writes Assets/People/Player/:
//   <body>.glb                 the body (skin, neck, hands bare) with the game's animations, no clothes
//   <body>/face_<n>.glb        heads with other faces (only the head mesh is used)
//   <body>/<slot>_<id>.glb     one garment fitted to that body, no animations (only that slot's mesh is used)
//   wardrobe.json              what exists: bodies, faces, slots with their garments, default colours
// Everything is exported white (skin, garments) so the game tints it: a material named Slot_id(_pattern) takes the
// garment's colour, Slot_id_accent its second colour, Skin and Face the skin tone, Hair/Beard the hair colour.
import { mkdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';

const core = 'file:///F:/Sage/BadCharacterStudio/core/src/';
const out = join(__dirname, '../../Assets/People/Player');

// what a survivor in post-apocalyptic Poland might wear (the Studio has knights and divers too)
const WARDROBE: Record<string, string[]> = {
  hair: ['short', 'messy', 'long', 'bun', 'ponytail', 'mohawk'],
  beard: ['stubble', 'full', 'goatee', 'mustache'],
  head: ['beanie', 'cap', 'headband', 'bandana', 'hardhat', 'ushanka', 'hood', 'flatcap', 'boonie', 'modern'],
  mask: ['gasmask', 'respirator', 'goggles', 'shemagh', 'bandanamask', 'glasses', 'sunglasses'],
  top: ['tee', 'longsleeve', 'tank', 'hoodie', 'jacket', 'fieldjacket', 'coat', 'trench', 'sweater', 'shirt', 'polo'],
  bottom: ['pants', 'jeans', 'cargo', 'shorts', 'skirt'],
  legs: ['kneepads', 'gaiters'],
  feet: ['boots', 'sneakers', 'hikers', 'tallboots'],
  hands: ['gloves'],
  armor: ['vest', 'hivis', 'chestrig', 'platecarrier', 'poncho'],
  belt: ['belt', 'utility'],
  gear: ['pouches', 'holster'],
  back: ['backpack', 'rucksack', 'satchel', 'bedroll', 'alice'],
  neck: ['scarf', 'dogtags'],
};
// a sensible default outfit and its colours (the survivor screen starts here)
const DEFAULTS: Record<string, [string, string, string]> = {
  hair: ['short', '#3a2a1c', '#3a2a1c'], top: ['hoodie', '#7a2a24', '#3a3a3a'], bottom: ['jeans', '#3a4a66', '#2a2a2a'],
  feet: ['boots', '#4a3a2a', '#2a2a22'], head: ['beanie', '#3a4a3a', '#2a2a22'],
};
const BODIES: Record<string, { height: number; gender: number; muscle: number; fat: number }> = {
  man: { height: 1.78, gender: 0.12, muscle: 0.25, fat: 0.1 },
  woman: { height: 1.67, gender: 0.88, muscle: 0.12, fat: 0.15 },
};
const FACES: [string, string, string][] = [
  ['square', 'line', 'thick'], ['round', 'smile', 'thin'], ['sleepy', 'frown', 'thick'], ['wide', 'small', 'none'],
  ['dot', 'grin', 'thin'], ['tall', 'open', 'angry'], ['square', 'teeth', 'angry'], ['round', 'line', 'none'],
];
const CATEGORIES = ['move', 'death', 'survival', 'carry', 'ride', 'tools', 'everyday', 'combat', 'water', 'traverse', 'moods'];
const WHITE = '#ffffff';

(async () => {
  const { generateCharacter } = await import(core + 'core/character.ts');
  const { randomRecipe, SLOTS } = await import(core + 'core/recipe.ts');
  const { exportGlb } = await import(core + 'export/gltf.ts');
  const { clipCategory } = await import(core + 'core/categories.ts');
  mkdirSync(out, { recursive: true });

  function base(body: string, face = 0) {
    const rc = randomRecipe(4242, 'brick', 'survivor');
    rc.name = body;
    // Tom's fix for the default build (11 Dec): arms attached further out, legs further apart; the game fine-tunes
    // around these (PlayerLook.ArmsAttach / LegsAttach)
    Object.assign(rc.body, BODIES[body], { skin: WHITE, shape: { shoulderJoints: 1.0, hipJoints: 0.78 }, headScale: 1, roundness: 0, legLength: 0 });
    const [eyes, mouth, brows] = FACES[face];
    Object.assign(rc.face, { eyes, mouth, brows, blush: false, nose: true, browColor: '#2a1d14', iris: '#3a3a3a' });
    for (const slot of SLOTS) rc.outfit[slot] = { id: 'none', color: WHITE, color2: WHITE };
    rc.mesh = { ...rc.mesh, detail: 'medium', splitGarments: true, morphs: false, upperLayers: false, lods: false };
    rc.rig = { ...rc.rig, restPose: 'T' };
    delete rc.weapon;
    return rc;
  }

  const wardrobe: any = { bodies: Object.keys(BODIES), faces: FACES.length, slots: {}, defaults: DEFAULTS };
  for (const [slot, ids] of Object.entries(WARDROBE)) wardrobe.slots[slot] = ids;

  for (const body of Object.keys(BODIES)) {
    const dir = join(out, body);
    mkdirSync(dir, { recursive: true });
    // the body with its animations
    const rc = base(body);
    const ch = generateCharacter(rc);
    rc.mesh.clips = ch.clips.map((c: any) => c.name).filter((n: string) => CATEGORIES.includes(clipCategory(n)));
    const glb = exportGlb(ch, { animations: true });
    writeFileSync(join(out, `${body}.glb`), glb);
    console.log(`${body}.glb  ${rc.mesh.clips.length} clips  ${ch.stats.triangles} tris  ${(glb.length / 1024).toFixed(0)} KB`);
    // faces
    for (let f = 1; f < FACES.length; f++) {
      const fc = base(body, f);
      writeFileSync(join(dir, `face_${f}.glb`), exportGlb(generateCharacter(fc), { animations: false }));
    }
    // garments, one at a time on this body
    let n = 0;
    for (const [slot, ids] of Object.entries(WARDROBE))
      for (const id of ids) {
        const gc = base(body);
        gc.outfit[slot] = { id, color: WHITE, color2: WHITE };
        const g = exportGlb(generateCharacter(gc), { animations: false });
        writeFileSync(join(dir, `${slot}_${id}.glb`), g);
        n++;
      }
    console.log(`${body}: ${FACES.length - 1} faces, ${n} garments`);
  }
  writeFileSync(join(out, 'wardrobe.json'), JSON.stringify(wardrobe, null, 1));
})();
