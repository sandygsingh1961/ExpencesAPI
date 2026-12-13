// Generates src/CoreAPI.Application/Resources/catalog.json from the React app's form definitions, so the API validates
// exactly what the app sends. Re-run after changing the forms:
//   node tools/generate-catalog.mjs ../FrontEnd/Home
import { writeFileSync, mkdirSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

const frontend = resolve(process.argv[2] ?? '../FrontEnd/Home');
const { MENUS, NOTE_FORM } = await import(pathToFileURL(`${frontend}/src/data/index.js`).href);

const field = (f) => ({
  key: f.key, label: f.label, type: f.type, required: !f.optional,
  ...(f.options && { options: f.options }),
  ...(f.maxLength && { maxLength: f.maxLength }),
});

const schema = (menu, section, form, perItem) => ({
  menu, section, perItem,
  fields: form.fields.map(field),
  uploads: form.uploads ? form.uploads.map((u) => ({ key: u.key, multiple: Boolean(u.multiple) }))
         : form.docLabel ? [{ key: 'document', multiple: false }] : [],
  // The only cross-field rule in the app: an insurance claim cannot exceed the damage amount.
  rules: form.validate && form.fields.some((f) => f.key === 'claim') ? [{ field: 'claim', notAbove: 'amount', message: 'Insurance claim cannot be more than the damage amount' }] : [],
});

const catalog = {
  menus: MENUS.map((m) => ({ id: m.id, name: m.name, icon: m.icon, perItem: Boolean(m.chooser) })),
  forms: MENUS.flatMap((m) => Object.entries(m.forms).map(([section, form]) => schema(m.id, section, form, Boolean(m.chooser)))),
  custom: schema('custom', 'note', NOTE_FORM, false),
  defaultItems: MENUS.filter((m) => m.chooser).flatMap((m) =>
    m.chooser.items.map(({ id, name, icon, ...details }) => ({ menu: m.id, slug: id, name, icon, details }))),
};

const out = resolve(dirname(new URL(import.meta.url).pathname), '../src/CoreAPI.Application/Resources/catalog.json');
mkdirSync(dirname(out), { recursive: true });
writeFileSync(out, JSON.stringify(catalog, null, 1));
console.log(`menus ${catalog.menus.length}, forms ${catalog.forms.length}, default items ${catalog.defaultItems.length} -> ${out}`);
