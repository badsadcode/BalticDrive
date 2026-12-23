/** The people Baltic Drive tries, with grip poses for their hands; those you can be also get first-person arms and a headless body (D160). Usage (dev server on 5299): electron tools/export_avatarlab.cjs OUTDIR; ONLY=name,name for some of them */
const { app, BrowserWindow } = require('electron'), fs = require('fs'), path = require('path');
const OUT = process.argv[process.argv.length - 1];
const WHO = [['rookie', 'zonerookie', 3], ['wanderer', 'zonewanderer', 5], ['veteran', 'zoneveteran', 2], ['bandit', 'zonebandit', 4], ['scientist', 'zonescientist', 6], ['trader', 'zonetrader', 1], ['raider', 'raider', 2], ['survivor', 'survivor', 8],
  // more bandits (D159)
  ['bandit_2', 'zonebandit', 11], ['bandit_3', 'zonebandit', 12], ['bandit_4', 'zonebandit', 13], ['bandit_5', 'zonebandit', 14], ['raider_2', 'raider', 11], ['raider_3', 'raider', 12]];
app.commandLine.appendSwitch('ignore-gpu-blocklist');
app.whenReady().then(async () => {
  const w = new BrowserWindow({ width: 900, height: 700, show: false, webPreferences: { offscreen: false, backgroundThrottling: false } });
  w.webContents.on('console-message', e => { if (e.level === 'error') console.log('PAGE', e.message); });
  await w.loadURL('http://localhost:5299/lab.html?tex=512'); const js = c => w.webContents.executeJavaScript(c);
  for (let i = 0; i < 100 && !(await js('!!(window.lab && lab.exp && lab.LIST)')); i++) await new Promise(r => setTimeout(r, 200));
  // the game's clip names; walking clips are timed so the feet move at the game's speeds (1.8 times quicker at most)
  await js(`window.GAME = { Idle: ['idle'], Walk: ['walk_brisk', 1.7], Run: ['run', 4.2], Sprint: ['sprint', 6.6], Crouch: ['crouch_idle'], CrouchWalk: ['crouch_walk', 1.5], WalkBackward: ['walk_back', 1.7], StrafeLeft: ['strafe_l', 1.7], StrafeRight: ['strafe_r', 1.7], CrouchWalkBackward: ['crouch_walk_back', 1.5], HitTorsoFront: ['hit_front'], HitTorsoBack: ['hit_back'], HitHeadFront: ['hit_head_front'], HitHeadBack: ['hit_head_back'], GetUpFromBack: ['get_up'], GetUpFromFront: ['get_up_front'] };
    lab.vp.baker.skinScale = 1;
    window.go = async (name, type, seed, style, first) => { const r = lab.generate(type, seed, style ? { style } : {}); const all = r.equipment.map(e => e.type + '@' + e.socket); r.equipment = r.equipment.filter(e => !/^(hand|shield)/.test(e.socket)); r.name = name; r.mesh.smooth = true; const b = lab.build(r).body, note = [];
      for (const [k, [src, v]] of Object.entries(GAME)) { const c = lab.CLIP[src], q = v ? Math.min(1.8, Math.max(0.6, v / (c.speed * b.legLen))) : 1; if (v) note.push(k + ' x' + q.toFixed(2)); lab.CLIP[k] = { ...c, id: k, label: k, dur: c.dur / q }; }
      const x = await lab.exp(r, { name, bones: 'unity', textureSize: 1024, sockets: true, grips: true, mergeMeshes: true, clips: Object.keys(GAME) });
      if (first) { const f = await lab.exp(r, { name, bones: 'unity', textureSize: 512, sockets: true, grips: false, mergeMeshes: true, character: false, animations: 'none', clips: [], fpArms: true, fpBody: true }); const l = v => v.files ?? v.out ?? v; l(x).push(...l(f)); }
      return { x, info: name + ' ' + r.style + ' ' + type + ' seed ' + seed + ' height ' + b.height.toFixed(2) + ' leg ' + b.legLen.toFixed(2) + ' | ' + note.join(', ') + ' | ' + all.join(' ') + ' | wears ' + r.outfit.map(o => o.type).join(' ') }; }; 0`);
  fs.mkdirSync(OUT, { recursive: true });
  for (const [n, t, s, st] of WHO.filter(p => !process.env.ONLY || process.env.ONLY.split(',').includes(p[0]))) try { const { x, info } = await js(`go(${JSON.stringify(n)}, ${JSON.stringify(t)}, ${s}, ${JSON.stringify(st ?? null)}, ${!/_\d$/.test(n)})`); console.log(info); const files = x.files ?? x.out ?? x; for (const [p, d] of files) { const b = Buffer.from(d, 'base64'); if (!p.endsWith('.glb')) { fs.writeFileSync(path.join(OUT, path.basename(p)), b); continue; } const j = JSON.parse(b.toString('utf8', 20, 20 + b.readUInt32LE(12))); fs.writeFileSync(path.join(OUT, path.basename(p)), b); console.log('   ', p, (b.length / 1e6).toFixed(2) + ' MB', j.meshes.reduce((a, m) => a + m.primitives.reduce((c, q) => c + j.accessors[q.indices].count / 3, 0), 0) + ' tris', j.nodes.length + ' nodes', (j.animations ?? []).length + ' clips', j.materials.map(m => m.name + (m.alphaMode ? ':' + m.alphaMode : '')).join(',')); } } catch (e) { console.log(n, 'FAILED', String(e.stack || e).slice(0, 500)); }
  app.quit();
});
