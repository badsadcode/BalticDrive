/** The guns Baltic Drive tries: one file each, moving parts apart with clips made from their motions, clear glass, 1024 px, and the Noor Interchange papers (D160). Usage: tsx tools/export_armory.ts OUTDIR */
import fs from 'node:fs';
import { DEFAULT_EXPORT, exportFiles } from '../src/export/exporter';
import { makeRecipe } from '../src/core/recipe';
const out = process.argv[2], list: [string, string, string][] = [
  ['infantry_rifle', 'rifle_bolt', 'infantry'], ['scrap_rifle', 'rifle_scrap', 'rifle'], ['assault_rifle', 'rifle_stamped', 'classic'], ['para_carbine', 'rifle_stamped', 'folding'],
  ['drum_smg', 'smg', 'drum'], ['service_pistol', 'pistol', 'classic'], ['steel_pistol', 'pistol', 'steel'], ['revolver', 'revolver', 'service'], ['scrap_pistol', 'pistol_scrap', 'pipe']];
fs.mkdirSync(out, { recursive: true });
await Promise.all(list.map(async ([name, t, s]) => { const r = makeRecipe(t, s, 7); if (t.includes('scrap')) { r.wear = 0.6; r.dirt = 0.45; }
  for (const f of await exportFiles(r, { ...DEFAULT_EXPORT, name, texture: 1024, parts: true, glass: true, clips: true })) { fs.writeFileSync(`${out}/${f.path}`, f.bytes); if (!f.path.endsWith('.glb')) continue; const n = Buffer.from(f.bytes), j = JSON.parse(n.toString('utf8', 20, 20 + n.readUInt32LE(12))); const tris = j.meshes.reduce((a: number, m: any) => a + m.primitives.reduce((b: number, p: any) => b + j.accessors[p.indices].count / 3, 0), 0); console.log(name, `${t}/${s}`, (f.bytes.length / 1e6).toFixed(2) + ' MB', tris + ' tris', j.nodes.filter((x: any) => x.mesh !== undefined).map((x: any) => x.name).join(','), (j.animations ?? []).map((a: any) => a.name).join(','), JSON.stringify(j.nodes.map((x: any) => x.extras?.armory).find(Boolean) ?? {}).slice(0, 400)); } }));
