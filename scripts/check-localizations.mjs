import fs from "node:fs";
import path from "node:path";
import vm from "node:vm";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..", "LotroPluginChecker", "wwwroot");
const context = { window: {} };
vm.createContext(context);
for (const file of ["i18n-fr.js", "i18n-en.js", "i18n-de.js", "i18n-es.js", "i18n-it.js"]) {
  vm.runInContext(fs.readFileSync(path.join(root, file), "utf8"), context, { filename: file });
}

const dictionaries = context.window.LPC_I18N;
const expectedLanguages = ["fr", "en", "de", "es", "it"];
const languages = Object.keys(dictionaries);
const base = new Set(Object.keys(dictionaries.en));
let ok = languages.length === expectedLanguages.length &&
  expectedLanguages.every((language) => Object.prototype.hasOwnProperty.call(dictionaries, language));
for (const language of languages) {
  const keys = new Set(Object.keys(dictionaries[language] || {}));
  const missing = [...base].filter((key) => !keys.has(key));
  const extra = [...keys].filter((key) => !base.has(key));
  console.log(`${language}: ${keys.size} clés, ${missing.length} manquantes, ${extra.length} en trop`);
  if (missing.length || extra.length) ok = false;
}

const html = fs.readFileSync(path.join(root, "index.html"), "utf8");
for (const match of html.matchAll(/data-i18n(?:-[a-z-]+)?="([^"]+)"/g)) {
  if (!base.has(match[1])) {
    console.error(`Clé HTML sans traduction : ${match[1]}`);
    ok = false;
  }
}

const app = fs.readFileSync(path.join(root, "app.js"), "utf8");
const dynamicPrefixes = ["page.", "status.", "filter."];
for (const match of app.matchAll(/\bt\("([^"]+)"/g)) {
  const key = match[1];
  if (dynamicPrefixes.includes(key)) continue;
  if (!languages.some((language) => Object.prototype.hasOwnProperty.call(dictionaries[language], key))) {
    console.error(`Clé JavaScript sans traduction : ${key}`);
    ok = false;
  }
}

if (!ok) process.exit(1);
console.log(`Localisations OK : ${languages.join(", ")}.`);
