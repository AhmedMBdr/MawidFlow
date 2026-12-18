import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

/**
 * Flattens nested plain translation objects into dotted key paths.
 */
function flattenTranslations(node, prefix = '', out = {}) {
  if (!node || typeof node !== 'object' || Array.isArray(node)) {
    return out;
  }

  for (const [key, value] of Object.entries(node)) {
    const fullKey = prefix ? `${prefix}.${key}` : key;
    if (value !== null && typeof value === 'object' && !Array.isArray(value)) {
      flattenTranslations(value, fullKey, out);
    } else {
      out[fullKey] = value;
    }
  }

  return out;
}

function extractPlaceholders(text) {
  const placeholders = new Set();
  for (const match of text.matchAll(/\{\{\s*([^{}]+?)\s*\}\}/g)) {
    placeholders.add(match[1]);
  }
  return [...placeholders].sort();
}

/**
 * Compares English and Arabic i18n resource trees for key parity, empty values, and placeholder parity.
 */
export function diffI18nResources(enResource, arResource) {
  const enFlat = flattenTranslations(enResource);
  const arFlat = flattenTranslations(arResource);

  const enKeys = Object.keys(enFlat);
  const arKeys = Object.keys(arFlat);

  const missingInAr = enKeys.filter((key) => !(key in arFlat)).sort();
  const extraInAr = arKeys.filter((key) => !(key in enFlat)).sort();

  const emptyValues = [];
  for (const key of enKeys) {
    const val = enFlat[key];
    if (typeof val !== 'string' || val.trim() === '') {
      emptyValues.push(`en:${key}`);
    }
  }
  for (const key of arKeys) {
    const val = arFlat[key];
    if (typeof val !== 'string' || val.trim() === '') {
      emptyValues.push(`ar:${key}`);
    }
  }
  emptyValues.sort();

  const placeholderMismatches = [];
  for (const key of enKeys.sort()) {
    if (!(key in arFlat)) {
      continue;
    }
    const enVal = enFlat[key];
    const arVal = arFlat[key];
    if (typeof enVal !== 'string' || typeof arVal !== 'string') {
      continue;
    }
    const enPlaceholders = extractPlaceholders(enVal);
    const arPlaceholders = extractPlaceholders(arVal);
    if (enPlaceholders.join('\0') !== arPlaceholders.join('\0')) {
      placeholderMismatches.push({
        key,
        en: enPlaceholders,
        ar: arPlaceholders,
      });
    }
  }

  return {
    missingInAr,
    extraInAr,
    placeholderMismatches,
    emptyValues,
  };
}

function runCli() {
  const scriptDir = path.dirname(fileURLToPath(import.meta.url));
  const webRoot = path.resolve(scriptDir, '..');
  const enPath = path.join(webRoot, 'src', 'i18n', 'en.json');
  const arPath = path.join(webRoot, 'src', 'i18n', 'ar.json');

  const enResource = JSON.parse(fs.readFileSync(enPath, 'utf8'));
  const arResource = JSON.parse(fs.readFileSync(arPath, 'utf8'));
  const diff = diffI18nResources(enResource, arResource);

  const hasDefects =
    diff.missingInAr.length > 0 ||
    diff.extraInAr.length > 0 ||
    diff.placeholderMismatches.length > 0 ||
    diff.emptyValues.length > 0;

  if (!hasDefects) {
    const count = Object.keys(flattenTranslations(enResource)).length;
    console.log(`check-i18n-parity: OK (${count} keys matched across en.json and ar.json)`);
    process.exit(0);
  }

  if (diff.missingInAr.length > 0) {
    console.error(`Missing in ar.json (${diff.missingInAr.length}):`);
    for (const key of diff.missingInAr) console.error(`  - ${key}`);
  }
  if (diff.extraInAr.length > 0) {
    console.error(`Extra in ar.json (${diff.extraInAr.length}):`);
    for (const key of diff.extraInAr) console.error(`  - ${key}`);
  }
  if (diff.emptyValues.length > 0) {
    console.error(`Empty or non-string values (${diff.emptyValues.length}):`);
    for (const entry of diff.emptyValues) console.error(`  - ${entry}`);
  }
  if (diff.placeholderMismatches.length > 0) {
    console.error(`Placeholder mismatches (${diff.placeholderMismatches.length}):`);
    for (const item of diff.placeholderMismatches) {
      console.error(`  - ${item.key}: en=[${item.en.join(', ')}] vs ar=[${item.ar.join(', ')}]`);
    }
  }

  process.exit(1);
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
  runCli();
}
