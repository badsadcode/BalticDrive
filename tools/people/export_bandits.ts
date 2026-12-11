// The bandits' bodies (D129, D137): brick-style BadCharacters people, survivors and raiders, without weapons (the game
// puts its own gun in their hands with the arm IK). Since D137 from BadCharacters Studio's generator (its own copy of
// BadCharacters, read-only from here), with Tom's fix for the default build: arms attached +1.00 out, legs +0.78 apart.
// Run from BalticDrive:
//     F:/Sage/BadCharacterStudio/core/node_modules/.bin/tsx tools/people/export_bandits.ts
// Writes Assets/People/Bandits/bandit_N.glb plus its .badchar.json recipe. Same seeds, same people (as the Studio
// rolls them).
import { mkdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';

const core = 'file:///F:/Sage/BadCharacterStudio/core/src/';
const out = join(__dirname, '../../Assets/People/Bandits');
const jobs: [string, number][] = [
  ['survivor', 101], ['survivor', 102], ['survivor', 103], ['survivor', 104], ['survivor', 105],
  ['raider', 201], ['raider', 202], ['raider', 203],
];
// what the game plays on them (the player's set: moving, hits and get-ups, survival, carrying, everyday...)
const CATEGORIES = ['move', 'death', 'survival', 'carry', 'ride', 'tools', 'everyday', 'combat', 'water', 'traverse', 'moods'];

(async () => {
  const { generateCharacter } = await import(core + 'core/character.ts');
  const { randomRecipe } = await import(core + 'core/recipe.ts');
  const { exportGlb } = await import(core + 'export/gltf.ts');
  const { clipCategory } = await import(core + 'core/categories.ts');
  mkdirSync(out, { recursive: true });
  jobs.forEach(([theme, seed], i) => {
    const rc = randomRecipe(seed, 'brick', theme);
    rc.body.shape = { ...(rc.body.shape ?? {}), shoulderJoints: 1.0, hipJoints: 0.78 };
    delete rc.weapon;
    const ch = generateCharacter(rc);
    rc.mesh.clips = ch.clips.map((c: any) => c.name).filter((n: string) => CATEGORIES.includes(clipCategory(n)));
    const glb = exportGlb(ch, { animations: true });
    const name = `bandit_${i + 1}`;
    writeFileSync(join(out, `${name}.glb`), glb);
    writeFileSync(join(out, `${name}.badchar.json`), JSON.stringify(rc, null, 2));
    console.log(name, theme, seed, rc.name, `${rc.mesh.clips.length} clips`, `${(glb.length / 1024).toFixed(0)} KB`, `${ch.stats.triangles} tris`);
  });
})();
