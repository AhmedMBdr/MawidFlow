import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import zlib from 'node:zlib';

export const MAX_INITIAL_JS_BYTES = 150 * 1024;
export const MAX_INITIAL_TOTAL_BYTES = 200 * 1024;

function normalizeAssetPath(ref) {
  return ref.replace(/^\.\//, '').replace(/^\//, '').replace(/\\/g, '/');
}

function getAttr(tag, attrName) {
  const re = new RegExp(`\\b${attrName}\\s*=\\s*(?:"([^"]*)"|'([^']*)')`, 'i');
  const match = tag.match(re);
  return match ? (match[1] ?? match[2] ?? '') : '';
}

function formatKb(bytes) {
  return `${(bytes / 1024).toFixed(2)} KB`;
}

/**
 * Evaluates initial JS/CSS gzip bundle budgets and verifies lazy AdminRouteShell splitting.
 */
export function evaluateBundleBudget({
  indexHtml,
  assets,
  maxJsBytes = MAX_INITIAL_JS_BYTES,
  maxTotalBytes = MAX_INITIAL_TOTAL_BYTES,
}) {
  const initialJsSet = new Set();
  const initialCssSet = new Set();

  for (const match of indexHtml.matchAll(/<script\b[^>]*>/gi)) {
    const src = getAttr(match[0], 'src');
    if (src) initialJsSet.add(normalizeAssetPath(src));
  }

  for (const match of indexHtml.matchAll(/<link\b[^>]*>/gi)) {
    const tag = match[0];
    const relTokens = getAttr(tag, 'rel')
      .toLowerCase()
      .split(/\s+/)
      .filter(Boolean);
    const href = getAttr(tag, 'href');
    if (!href) continue;

    if (relTokens.includes('modulepreload')) {
      initialJsSet.add(normalizeAssetPath(href));
    } else if (relTokens.includes('stylesheet')) {
      initialCssSet.add(normalizeAssetPath(href));
    }
  }

  const errors = [];
  const initialJsFiles = [];
  const initialCssFiles = [];

  for (const file of initialJsSet) {
    const content = assets[file];
    if (content === undefined) {
      errors.push(`Missing initial JS asset referenced in index.html: ${file}`);
      continue;
    }
    const raw = Buffer.isBuffer(content) ? content : Buffer.from(content);
    const gzipBytes = zlib.gzipSync(raw).byteLength;
    initialJsFiles.push({ file, rawBytes: raw.byteLength, gzipBytes });
  }

  for (const file of initialCssSet) {
    const content = assets[file];
    if (content === undefined) {
      errors.push(`Missing initial CSS asset referenced in index.html: ${file}`);
      continue;
    }
    const raw = Buffer.isBuffer(content) ? content : Buffer.from(content);
    const gzipBytes = zlib.gzipSync(raw).byteLength;
    initialCssFiles.push({ file, rawBytes: raw.byteLength, gzipBytes });
  }

  const initialJsBytes = initialJsFiles.reduce((sum, item) => sum + item.gzipBytes, 0);
  const initialCssBytes = initialCssFiles.reduce((sum, item) => sum + item.gzipBytes, 0);
  const totalBytes = initialJsBytes + initialCssBytes;

  if (initialJsBytes > maxJsBytes) {
    errors.push(
      `Initial JS gzip (${formatKb(initialJsBytes)}) exceeds 150 KB (${maxJsBytes} bytes) budget.`,
    );
  }

  if (totalBytes > maxTotalBytes) {
    errors.push(
      `Initial JS + CSS gzip (${formatKb(totalBytes)}) exceeds 200 KB (${maxTotalBytes} bytes) budget.`,
    );
  }

  const lazyAdminChunks = Object.keys(assets)
    .filter(
      (key) =>
        key.startsWith('assets/') &&
        key.endsWith('.js') &&
        key.includes('AdminRouteShell') &&
        !initialJsSet.has(key),
    )
    .sort();

  if (lazyAdminChunks.length === 0) {
    errors.push('No lazy AdminRouteShell chunk found in dist/assets/ outside initial load.');
  }

  return {
    ok: errors.length === 0,
    initialJsBytes,
    initialCssBytes,
    totalBytes,
    maxJsBytes,
    maxTotalBytes,
    initialJsFiles,
    initialCssFiles,
    lazyAdminChunks,
    errors,
  };
}

function readAssetsDirectory(distDir, currentDir = path.join(distDir, 'assets'), out = {}) {
  if (!fs.existsSync(currentDir)) return out;
  for (const entry of fs.readdirSync(currentDir, { withFileTypes: true })) {
    const fullPath = path.join(currentDir, entry.name);
    if (entry.isDirectory()) {
      readAssetsDirectory(distDir, fullPath, out);
    } else {
      const rel = path.relative(distDir, fullPath).replace(/\\/g, '/');
      out[rel] = fs.readFileSync(fullPath);
    }
  }
  return out;
}

function runCli() {
  const scriptDir = path.dirname(fileURLToPath(import.meta.url));
  const webRoot = path.resolve(scriptDir, '..');
  const distDir = path.join(webRoot, 'dist');
  const indexPath = path.join(distDir, 'index.html');

  if (!fs.existsSync(indexPath)) {
    console.error(`dist/index.html not found at ${indexPath}. Run "npm run build" first.`);
    process.exit(1);
  }

  const indexHtml = fs.readFileSync(indexPath, 'utf8');
  const assets = readAssetsDirectory(distDir);
  const result = evaluateBundleBudget({ indexHtml, assets });

  console.log('Initial load bundle breakdown (gzip):');
  for (const item of result.initialJsFiles) {
    console.log(`  [JS ] ${item.file.padEnd(42)} ${formatKb(item.gzipBytes).padStart(10)}`);
  }
  for (const item of result.initialCssFiles) {
    console.log(`  [CSS] ${item.file.padEnd(42)} ${formatKb(item.gzipBytes).padStart(10)}`);
  }
  console.log(
    `  Initial JS total : ${formatKb(result.initialJsBytes)} / ${formatKb(result.maxJsBytes)}`,
  );
  console.log(`  Initial CSS total: ${formatKb(result.initialCssBytes)}`);
  console.log(
    `  Combined total   : ${formatKb(result.totalBytes)} / ${formatKb(result.maxTotalBytes)}`,
  );
  console.log(`  Lazy admin chunk : ${result.lazyAdminChunks.join(', ') || 'NONE'}`);

  if (!result.ok) {
    for (const err of result.errors) {
      console.error(`ERROR: ${err}`);
    }
    process.exit(1);
  }

  console.log('check-bundle-budget: OK');
  process.exit(0);
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
  runCli();
}
