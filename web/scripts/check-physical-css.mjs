import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const VARIANT_PREFIX = '(?:[a-z0-9_-]+(?:\\[[^\\]]+\\])?:)*';
const DIRECTIONAL_SPACING = '-?(?:ml|mr|pl|pr)-(?:\\d+(?:\\.\\d+)?|px|auto|\\[[^\\]]+\\])';
const DIRECTIONAL_INSET =
  '-?(?:left|right)-(?:\\d+(?:\\.\\d+)?|px|auto|full|\\d+\\/\\d+|\\[[^\\]]+\\])';
const TEXT_ALIGN = 'text-(?:left|right)';

const PHYSICAL_CLASS_REGEX = new RegExp(
  `(^|[\\s"'\\\`])(!?${VARIANT_PREFIX}(?:${DIRECTIONAL_SPACING}|${DIRECTIONAL_INSET}|${TEXT_ALIGN}))(?=$|[\\s"'\\\`;,}])`,
  'g',
);

function stripCssCommentsPreserveLines(cssText) {
  return cssText.replace(/\/\*[\s\S]*?\*\//g, (block) => block.replace(/[^\n]/g, ' '));
}

/**
 * Extracts string and template-text chunks from TS/TSX while skipping comments and identifiers,
 * preserving 1-based line numbers for each chunk.
 */
function extractTsStringSegments(sourceText) {
  const segments = [];
  const len = sourceText.length;
  let i = 0;
  let line = 1;

  const templateBraceStack = [];

  while (i < len) {
    const ch = sourceText[i];
    const next = sourceText[i + 1];

    // Resume template literal text after closing `${...}` interpolation.
    if (
      ch === '}' &&
      templateBraceStack.length > 0 &&
      templateBraceStack[templateBraceStack.length - 1].depth === 0
    ) {
      templateBraceStack.pop();
      i += 1;
      const chunkStartLine = line;
      let buf = '';
      while (i < len) {
        const tc = sourceText[i];
        if (tc === '\\') {
          buf += tc + (sourceText[i + 1] ?? '');
          if (sourceText[i + 1] === '\n') line += 1;
          i += 2;
          continue;
        }
        if (tc === '$' && sourceText[i + 1] === '{') {
          if (buf) segments.push({ text: buf, startLine: chunkStartLine });
          templateBraceStack.push({ depth: 0 });
          i += 2;
          break;
        }
        if (tc === '`') {
          if (buf) segments.push({ text: buf, startLine: chunkStartLine });
          i += 1;
          break;
        }
        if (tc === '\n') line += 1;
        buf += tc;
        i += 1;
      }
      continue;
    }

    if (ch === '{' && templateBraceStack.length > 0) {
      templateBraceStack[templateBraceStack.length - 1].depth += 1;
      i += 1;
      continue;
    }
    if (ch === '}' && templateBraceStack.length > 0) {
      templateBraceStack[templateBraceStack.length - 1].depth -= 1;
      i += 1;
      continue;
    }

    // Line comment
    if (ch === '/' && next === '/') {
      i += 2;
      while (i < len && sourceText[i] !== '\n') i += 1;
      continue;
    }

    // Block comment (also covers JSX `{/* ... */}`)
    if (ch === '/' && next === '*') {
      i += 2;
      while (i < len && !(sourceText[i] === '*' && sourceText[i + 1] === '/')) {
        if (sourceText[i] === '\n') line += 1;
        i += 1;
      }
      i += 2;
      continue;
    }

    // Quoted string literal
    if (ch === '"' || ch === "'") {
      const quote = ch;
      const chunkStartLine = line;
      let buf = '';
      i += 1;
      while (i < len) {
        const sc = sourceText[i];
        if (sc === '\\') {
          buf += sc + (sourceText[i + 1] ?? '');
          if (sourceText[i + 1] === '\n') line += 1;
          i += 2;
          continue;
        }
        if (sc === quote) {
          i += 1;
          break;
        }
        if (sc === '\n') line += 1;
        buf += sc;
        i += 1;
      }
      if (buf) segments.push({ text: buf, startLine: chunkStartLine });
      continue;
    }

    // Template literal
    if (ch === '`') {
      const chunkStartLine = line;
      let buf = '';
      i += 1;
      while (i < len) {
        const tc = sourceText[i];
        if (tc === '\\') {
          buf += tc + (sourceText[i + 1] ?? '');
          if (sourceText[i + 1] === '\n') line += 1;
          i += 2;
          continue;
        }
        if (tc === '$' && sourceText[i + 1] === '{') {
          if (buf) segments.push({ text: buf, startLine: chunkStartLine });
          templateBraceStack.push({ depth: 0 });
          i += 2;
          break;
        }
        if (tc === '`') {
          if (buf) segments.push({ text: buf, startLine: chunkStartLine });
          i += 1;
          break;
        }
        if (tc === '\n') line += 1;
        buf += tc;
        i += 1;
      }
      continue;
    }

    if (ch === '\n') line += 1;
    i += 1;
  }

  return segments;
}

function extractCssApplySegments(cssText) {
  const cleaned = stripCssCommentsPreserveLines(cssText);
  const segments = [];

  for (const match of cleaned.matchAll(/@apply\b([^;{}]+);?/g)) {
    const startIndex = (match.index ?? 0) + '@apply'.length;
    const startLine = cleaned.slice(0, startIndex).split('\n').length;
    segments.push({ text: match[1], startLine });
  }

  return segments;
}

/**
 * Scans a source file for forbidden physical Tailwind directional classes.
 */
export function findPhysicalCssViolations(sourceText, filePath = 'inline.tsx') {
  const isCss = filePath.toLowerCase().endsWith('.css');
  const segments = isCss ? extractCssApplySegments(sourceText) : extractTsStringSegments(sourceText);

  const violations = [];
  for (const segment of segments) {
    const lines = segment.text.split('\n');
    for (let offset = 0; offset < lines.length; offset += 1) {
      const lineText = lines[offset];
      PHYSICAL_CLASS_REGEX.lastIndex = 0;
      let match;
      while ((match = PHYSICAL_CLASS_REGEX.exec(lineText)) !== null) {
        violations.push({
          file: filePath,
          line: segment.startLine + offset,
          match: match[2],
        });
      }
    }
  }

  return violations;
}

function collectSourceFiles(dirPath, webRoot, out = []) {
  for (const entry of fs.readdirSync(dirPath, { withFileTypes: true })) {
    const fullPath = path.join(dirPath, entry.name);
    if (entry.isDirectory()) {
      if (entry.name === '__tests__') continue;
      collectSourceFiles(fullPath, webRoot, out);
      continue;
    }
    if (!/\.(ts|tsx|css)$/i.test(entry.name)) continue;
    const relPath = path.relative(webRoot, fullPath).replace(/\\/g, '/');
    if (relPath === 'src/api/schema.d.ts') continue;
    out.push({ fullPath, relPath });
  }
  return out;
}

function runCli() {
  const scriptDir = path.dirname(fileURLToPath(import.meta.url));
  const webRoot = path.resolve(scriptDir, '..');
  const srcRoot = path.join(webRoot, 'src');

  const files = collectSourceFiles(srcRoot, webRoot);
  const violations = [];
  for (const file of files) {
    const content = fs.readFileSync(file.fullPath, 'utf8');
    violations.push(...findPhysicalCssViolations(content, file.relPath));
  }

  if (violations.length === 0) {
    console.log(`check-physical-css: OK (${files.length} files scanned, 0 physical CSS classes)`);
    process.exit(0);
  }

  console.error(`Found ${violations.length} forbidden physical CSS class(es):`);
  for (const v of violations) {
    console.error(`${v.file}:${v.line}: ${v.match}`);
  }
  process.exit(1);
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
  runCli();
}
