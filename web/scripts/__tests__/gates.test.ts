import { describe, expect, it } from 'vitest';
import { diffI18nResources } from '../check-i18n-parity.mjs';
import { findPhysicalCssViolations } from '../check-physical-css.mjs';
import { evaluateBundleBudget } from '../check-bundle-budget.mjs';

function makeIncompressibleBuffer(sizeBytes: number): Buffer {
  const buf = Buffer.allocUnsafe(sizeBytes);
  let state = 0x12345678;
  for (let i = 0; i < sizeBytes; i += 1) {
    state ^= state << 13;
    state ^= state >>> 17;
    state ^= state << 5;
    buf[i] = state & 0xff;
  }
  return buf;
}

describe('check-i18n-parity (diffI18nResources)', () => {
  it('returns no defects when nested keys, values, and placeholders match', () => {
    const en = {
      common: { appName: 'MawidFlow' },
      demo: { countLabel: '{{count}} slots remaining' },
    };
    const ar = {
      common: { appName: 'موعد فلو' },
      demo: { countLabel: '{{count}} مواعيد متبقية' },
    };

    expect(diffI18nResources(en, ar)).toEqual({
      missingInAr: [],
      extraInAr: [],
      placeholderMismatches: [],
      emptyValues: [],
    });
  });

  it('reports missing AR keys, extra AR keys, empty values, and placeholder mismatches', () => {
    const en = {
      common: {
        title: 'Title',
        onlyInEn: 'English only',
        emptyEn: '   ',
        greeting: 'Hello {{name}}',
      },
    };
    const ar = {
      common: {
        title: '',
        onlyInAr: 'عربي فقط',
        emptyEn: 'نص',
        greeting: 'مرحبا {{user}}',
      },
    };

    const result = diffI18nResources(en, ar);

    expect(result.missingInAr).toEqual(['common.onlyInEn']);
    expect(result.extraInAr).toEqual(['common.onlyInAr']);
    expect(result.emptyValues).toEqual(['ar:common.title', 'en:common.emptyEn']);
    expect(result.placeholderMismatches).toEqual([
      {
        key: 'common.greeting',
        en: ['name'],
        ar: ['user'],
      },
    ]);
  });
});

describe('check-physical-css (findPhysicalCssViolations)', () => {
  it('catches forbidden physical directional classes including negative and variant prefixes', () => {
    const tsx = `
      export function BadLayout() {
        return (
          <div className="ml-4 -mr-2 md:pl-6 hover:pr-3 left-0 right-4 text-left sm:text-right">
            <span>Bad</span>
          </div>
        );
      }
    `;

    const violations = findPhysicalCssViolations(tsx, 'src/BadLayout.tsx');
    const matches = violations.map((v) => v.match);

    expect(matches).toEqual([
      'ml-4',
      '-mr-2',
      'md:pl-6',
      'hover:pr-3',
      'left-0',
      'right-4',
      'text-left',
      'sm:text-right',
    ]);
    expect(violations[0]?.line).toBe(4);
    expect(violations[0]?.file).toBe('src/BadLayout.tsx');
  });

  it('catches physical utility classes in CSS @apply directives', () => {
    const css = `
      /* ml-4 in a comment is allowed */
      .bad-box {
        @apply md:pl-6 text-right;
      }
    `;

    const violations = findPhysicalCssViolations(css, 'src/bad.css');
    expect(violations.map((v) => v.match)).toEqual(['md:pl-6', 'text-right']);
  });

  it('allows logical classes, TypeScript identifiers, and comments/non-class prose', () => {
    const tsx = `
      // ml-4 right-4 text-left inside a TS comment should be ignored
      /* left-0 sm:text-right inside block comment should be ignored */
      export function GoodLayout(el: HTMLElement) {
        const scrollLeft = el.scrollLeft;
        const leftColumn = 'See the left-hand column for details';
        return (
          <div
            data-scroll={scrollLeft}
            data-col={leftColumn}
            className="ms-4 me-2 ps-6 pe-3 start-0 end-4 text-start md:text-end"
          >
            {/* pr-3 inside JSX comment should be ignored */}
            {leftColumn}
          </div>
        );
      }
    `;

    expect(findPhysicalCssViolations(tsx, 'src/GoodLayout.tsx')).toEqual([]);
  });
});

describe('check-bundle-budget (evaluateBundleBudget)', () => {
  const validIndexHtml = `
    <!doctype html>
    <html>
      <head>
        <link rel="stylesheet" crossorigin href="/assets/index-css1.css">
        <link rel="modulepreload" crossorigin href="/assets/vendor-react-111.js">
      </head>
      <body>
        <div id="root"></div>
        <script type="module" crossorigin src="/assets/index-main.js"></script>
      </body>
    </html>
  `;

  it('passes when initial JS <= 150 KB gzip, JS+CSS <= 200 KB gzip, and lazy AdminRouteShell chunk exists', () => {
    const result = evaluateBundleBudget({
      indexHtml: validIndexHtml,
      assets: {
        'assets/index-main.js': Buffer.from('console.log("main");'),
        'assets/vendor-react-111.js': Buffer.from('export const r = 1;'),
        'assets/index-css1.css': Buffer.from('body { color: #111111; }'),
        'assets/AdminRouteShell-abc.js': Buffer.from('export default function Admin() {}'),
      },
    });

    expect(result.ok).toBe(true);
    expect(result.errors).toEqual([]);
    expect(result.initialJsBytes).toBeLessThanOrEqual(153600);
    expect(result.totalBytes).toBeLessThanOrEqual(204800);
    expect(result.lazyAdminChunks).toEqual(['assets/AdminRouteShell-abc.js']);
  });

  it('fails when initial JS gzip exceeds 150 KB', () => {
    const result = evaluateBundleBudget({
      indexHtml: validIndexHtml,
      assets: {
        'assets/index-main.js': makeIncompressibleBuffer(155 * 1024),
        'assets/vendor-react-111.js': Buffer.from('export const r = 1;'),
        'assets/index-css1.css': Buffer.from('body { color: #111111; }'),
        'assets/AdminRouteShell-abc.js': Buffer.from('export default function Admin() {}'),
      },
    });

    expect(result.ok).toBe(false);
    expect(result.initialJsBytes).toBeGreaterThan(153600);
    expect(result.errors.some((e) => e.includes('150 KB'))).toBe(true);
  });

  it('fails when initial JS + CSS gzip exceeds 200 KB even if JS <= 150 KB', () => {
    const result = evaluateBundleBudget({
      indexHtml: validIndexHtml,
      assets: {
        'assets/index-main.js': makeIncompressibleBuffer(140 * 1024),
        'assets/vendor-react-111.js': Buffer.from('export const r = 1;'),
        'assets/index-css1.css': makeIncompressibleBuffer(65 * 1024),
        'assets/AdminRouteShell-abc.js': Buffer.from('export default function Admin() {}'),
      },
    });

    expect(result.ok).toBe(false);
    expect(result.initialJsBytes).toBeLessThanOrEqual(153600);
    expect(result.totalBytes).toBeGreaterThan(204800);
    expect(result.errors.some((e) => e.includes('200 KB'))).toBe(true);
  });

  it('fails when no lazy AdminRouteShell chunk is split from initial load', () => {
    const result = evaluateBundleBudget({
      indexHtml: validIndexHtml,
      assets: {
        'assets/index-main.js': Buffer.from('console.log("main");'),
        'assets/vendor-react-111.js': Buffer.from('export const r = 1;'),
        'assets/index-css1.css': Buffer.from('body { color: #111111; }'),
      },
    });

    expect(result.ok).toBe(false);
    expect(result.lazyAdminChunks).toEqual([]);
    expect(result.errors.some((e) => e.includes('AdminRouteShell'))).toBe(true);
  });
});
