// Generates src/CoreAPI.Application/Resources/catalog.json from the React app's form definitions, so the API validates
// exactly what the app sends. Re-run after changing the forms:
//   node tools/generate-catalog.mjs ../FrontEnd/Home
import { writeFileSync, mkdirSync, readFileSync, existsSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

const frontend = resolve(process.argv[2] ?? '../FrontEnd/Home');
const { MENUS, NOTE_FORM } = await import(pathToFileURL(`${frontend}/src/data/index.js`).href);

const field = (f) => ({
  key: f.key, label: f.label, type: f.type, required: !f.optional,
  ...(f.options && { options: f.options }),
  ...(f.maxLength && { maxLength: f.maxLength }),
  ...(f.minLength && { minLength: f.minLength }),
  ...(f.allowed && { allowed: f.allowed }),
  ...(f.digits && { digits: f.digits }),
  ...(f.positive && { positive: true }),
});

const schema = (menu, section, form, perItem) => ({
  menu, section, perItem,
  fields: form.fields.map(field),
  uploads: form.uploads ? form.uploads.map((u) => ({ key: u.key, multiple: Boolean(u.multiple) }))
         : form.docLabel ? [{ key: 'document', multiple: false }] : [],
  // The only cross-field rule in the app: an insurance claim cannot exceed the damage amount.
  rules: form.validate && form.fields.some((f) => f.key === 'claim') ? [{ field: 'claim', notAbove: 'amount', message: 'Insurance claim cannot be more than the damage amount' }] : [],
});

// The wallet keeps its ledger as ordinary records under one key (wallet:ledger, see src/api/wallet.js in the app).
// The app defines no form for it, so the API describes it here: a debit/credit line against the bank or cash balance.
const LEDGER_FORM = {
  fields: [
    { key: 'kind', label: 'Type', type: 'select', options: ['debit', 'credit'] },
    { key: 'account', label: 'Account', type: 'select', options: ['bank', 'cash'] },
    { key: 'amount', label: 'Amount', type: 'number', positive: true },
    { key: 'mode', label: 'Mode', type: 'select', options: ['UPI', 'NetBanking', 'Cheque', 'Card', 'Other'], optional: true },
    { key: 'note', label: 'Note', type: 'text', optional: true, maxLength: 200 },
    { key: 'source', label: 'Source', type: 'text', optional: true, maxLength: 200 },
    { key: 'refId', label: 'Reference', type: 'text', optional: true, maxLength: 50 },
  ],
};

const out = resolve(dirname(new URL(import.meta.url).pathname), '../src/CoreAPI.Application/Resources/catalog.json');
// The app no longer ships default chooser items (it loads them from the API), so keep the ones already in the catalog.
const previous = existsSync(out) ? JSON.parse(readFileSync(out, 'utf8')) : { defaultItems: [] };
const fromApp = MENUS.filter((m) => m.chooser?.items).flatMap((m) =>
  m.chooser.items.map(({ id, name, icon, ...details }) => ({ menu: m.id, slug: id, name, icon, details })));

const catalog = {
  menus: MENUS.map((m) => ({ id: m.id, name: m.name, icon: m.icon, perItem: Boolean(m.chooser) })),
  forms: [
    ...MENUS.flatMap((m) => Object.entries(m.forms).map(([section, form]) => schema(m.id, section, form, Boolean(m.chooser)))),
    schema('wallet', 'ledger', LEDGER_FORM, false),
  ],
  custom: schema('custom', 'note', NOTE_FORM, false),
  defaultItems: fromApp.length ? fromApp : previous.defaultItems,
};

mkdirSync(dirname(out), { recursive: true });
writeFileSync(out, JSON.stringify(catalog, null, 1));
console.log(`menus ${catalog.menus.length}, forms ${catalog.forms.length}, default items ${catalog.defaultItems.length} -> ${out}`);
