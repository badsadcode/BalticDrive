// Lists BadCharacters Studio's garments per slot and its themes (the Studio's own copy of the generator, read-only).
//     F:/Sage/BadCharacterStudio/core/node_modules/.bin/tsx tools/people/list_garments.ts
const core = 'file:///F:/Sage/BadCharacterStudio/core/src/core/';
(async () => {
  const { GARMENTS, THEMES } = await import(core + 'recipe.ts');
  for (const slot of Object.keys(GARMENTS)) console.log(slot.padEnd(7), Object.keys(GARMENTS[slot]).join(' '));
  console.log('themes', Object.keys(THEMES).join(' '));
})();
