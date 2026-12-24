/** The camps' grown-ups (D166): camp_people.json on AvatarLab's two shared skeletons, one file of clips for each. Works in a patched copy of
 *  AvatarLab (see avatarlab_masks.py and Assets/People/AvatarLab/README.md), dev server on 5299:
 *  electron tools/export_camp.cjs CAMP_PEOPLE_FOLDER OUTDIR */
const { app, BrowserWindow } = require('electron'), fs = require('fs'), path = require('path');
const [SRC, OUT] = process.argv.slice(-2);
// the game's clip names, and for walking ones the speed (m/s) they are timed for
const GAME = { Idle: ['idle'], IdleNatural: ['idle_relaxed'], IdleOld: ['idle_old'], WalkNatural: ['walk', 1.25], WalkOld: ['walk_casual', 0.8], Run: ['run_scared', 4.2], CarryBoxWalk: ['carry', 0.95], CarryBoxIdle: ['carry_idle'],
  SitIdle: ['sit_chair'], SitDrink: ['sit_drink'], SitEat: ['sit_eat'], Eat: ['eat'], Drink: ['drink'], Talk: ['talk_animated'], Listen: ['listen_talk'], Shrug: ['shrug'], Wave: ['wave'], Point: ['point'], ScratchHead: ['scratch_head'], Yawn: ['yawn'], Stretch: ['idle_stretch'],
  CrossArms: ['idle_armscrossed'], HandsInPockets: ['pockets_idle'], WarmHands: ['warm_hands'], StirPot: ['stir_pot'], SearchLow: ['search_low'], Saw: ['saw'], AxeChop: ['chop_wood'], ShovelDig: ['dig'], PourCan: ['pour_can'], FillBottle: ['fill_bottle'], Hammer: ['hammer'] };
app.commandLine.appendSwitch('ignore-gpu-blocklist');
app.whenReady().then(async () => {
  const w = new BrowserWindow({ width: 900, height: 700, show: false, webPreferences: { offscreen: false, backgroundThrottling: false } });
  w.webContents.on('console-message', e => { if (e.level === 'error') console.log('PAGE', e.message); });
  await w.loadURL('http://localhost:5299/lab.html?tex=512'); const js = c => w.webContents.executeJavaScript(c);
  for (let i = 0; i < 150 && !(await js('!!(window.lab && lab.exportCrowd)')); i++) await new Promise(r => setTimeout(r, 200));
  await js(fs.readFileSync(path.join(SRC, 'camp_recipes.js'), 'utf8'));
  const who = JSON.parse(fs.readFileSync(path.join(SRC, 'camp_people.json'), 'utf8')).people;
  await js(`window.GAME = ${JSON.stringify(GAME)}; window.go = async who => { const list = campRecipes(who), note = []; lab.vp.baker.skinScale = 1;
    for (const [k, [src]] of Object.entries(GAME)) if (!lab.CLIP[src]) throw new Error('no clip ' + src);
    const setup = { name: 'camp', seed: 1, style: 'chunky', rows: [], women: 'usual', gear: false, sizes: true, swaps: {}, list };
    // both skeletons have nearly the same legs, so one timing does; the game sets the rest by the walker's own pace
    const leg = lab.frameRig(lab.blk, lab.frameOf('civilian', false, 'chunky'), 'T').built.body.legLen;
    const clips = Object.entries(GAME).map(([k, [src, v]]) => { const c = lab.CLIP[src], q = v ? Math.min(1.8, Math.max(0.6, v / (c.speed * leg))) : 1; if (v) note.push(k + ' x' + q.toFixed(2) + ' = ' + (c.speed * leg * q).toFixed(2) + ' m/s'); return { ...c, id: k, label: k, dur: c.dur / q }; });
    const files = await lab.exportCrowd(lab.vp, lab.blk, setup, { ...lab.DEFAULT_EXPORT, format: 'glb', bones: 'unity', sockets: true, bindPose: 'T', grips: false, expressions: false, looseTextures: false, textureSize: 512, lods: [], textures: 'atlas', rootMotion: false }, clips);
    const b64 = u => { let s = ''; for (let i = 0; i < u.length; i += 0x8000) s += String.fromCharCode(...u.subarray(i, i + 0x8000)); return btoa(s); };
    for (const [n, png] of Object.entries(window.kinds)) files.push({ path: n + '_Kind.png', bytes: png });
    return [note.join(', '), files.map(f => [f.path, b64(f.bytes)])]; }; 0`);
  fs.mkdirSync(OUT, { recursive: true });
  const [note, files] = await js(`go(${JSON.stringify(who)})`); console.log(note);
  for (const [p, d] of files) { fs.writeFileSync(path.join(OUT, path.basename(p)), Buffer.from(d, 'base64')); console.log(path.basename(p), Math.round(d.length * 0.75 / 1024), 'KB'); }
  app.quit();
}).catch(e => { console.log('FAILED', e); app.quit(); });
