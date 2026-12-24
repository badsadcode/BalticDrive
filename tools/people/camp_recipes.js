/** Runs in AvatarLab's test page (lab.html): turns camp_people.json into recipes. Used by export_camp.cjs. */
window.campRecipes = who => who.map(p => {
  const f = p.sex === 'f';
  lab.ARCHETYPE.camp = { id: 'camp', label: 'Camp', cat: 'Jobs', desc: '', female: f ? 1 : 0, age: [p.age, p.age], weight: [p.weight, p.weight], muscle: [0.45, 0.6], wear: p.wear, cloth: p.cloth, hairM: p.hair[0], hairF: p.hair[0], beard: p.beard ?? 'none', skinX: { dirt: 0.2 } };
  const r = lab.generate('camp', p.seed, { female: f, style: 'chunky' });
  r.name = p.id; r.mesh.smooth = true; r.archetype = 'civilian'; r.skin.tone = p.skin; r.skin.scars = 0;
  r.hair.color = p.hair[1]; r.hair.color2 = p.hair[1]; r.beard.color = p.hair[1]; r.brows.color = p.hair[1]; r.equipment = [];
  const got = r.outfit.map(g => g.type), want = p.wear.map(w => w.split(':')[0]).filter(w => !got.includes(w));
  if (want.length) console.error(p.id + ' cannot wear ' + want + ' with the rest');
  for (const w of p.wear) { const [g, m = ''] = w.split(':'), d = lab.GARMENTS.find(x => x.id === g), names = [...(d?.mats ?? []).map(x => x[0]), ...(d?.params ?? []).map(x => x.id)]; for (const q of m.split(',').filter(Boolean)) if (!names.includes(q.split('=')[0]) || (q.includes('#') && !lab.MATERIALS[q.split('=')[1].split('#')[0]])) console.error(p.id + ': ' + w + ' (has ' + names + ')'); }
  return r;
}); 0
