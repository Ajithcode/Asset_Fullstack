#!/usr/bin/env node
// Perf guard (see docs/PERF-RULES.md). Fails on `transition: all`; ratchets (may not grow) *ngFor without trackBy and backdrop-filter.
// usage: node scripts/perf-lint.mjs [--update-baseline]
import { readdirSync, readFileSync, writeFileSync, existsSync } from 'node:fs';
import { join, extname } from 'node:path';

const ROOTS = ['src', 'projects'];
const SKIP = new Set(['node_modules', 'dist', '.angular', '.git']);
const BASELINE_FILE = new URL('./perf-lint.baseline.json', import.meta.url);

function* walk(dir) {
  for (const e of readdirSync(dir, { withFileTypes: true })) {
    if (SKIP.has(e.name)) continue;
    const p = join(dir, e.name);
    if (e.isDirectory()) yield* walk(p);
    else if (['.css', '.scss', '.html', '.ts'].includes(extname(e.name)) && !e.name.endsWith('.spec.ts')) yield p;
  }
}

const hits = { transitionAll: [], ngForNoTrackBy: [], backdropFilter: [] };
for (const root of ROOTS) {
  if (!existsSync(root)) continue;
  for (const file of walk(root)) {
    const text = readFileSync(file, 'utf8');
    if (/transition(-property)?\s*:\s*all\b/.test(text)) hits.transitionAll.push(file);
    if (file.endsWith('.html') || file.endsWith('.ts')) {
      for (const m of text.matchAll(/\*ngFor\s*=\s*"([^"]*)"/g)) if (!/trackBy/.test(m[1])) hits.ngForNoTrackBy.push(file);
    }
    const bf = text.match(/backdrop-filter\s*:\s*(?!none)/g);
    if (bf) for (let i = 0; i < bf.length; i++) hits.backdropFilter.push(file);
  }
}
const counts = { ngForNoTrackBy: hits.ngForNoTrackBy.length, backdropFilter: hits.backdropFilter.length };

if (process.argv.includes('--update-baseline')) {
  writeFileSync(BASELINE_FILE, JSON.stringify(counts, null, 2) + '\n');
  console.log('perf-lint: baseline written', counts);
  process.exit(0);
}
const base = existsSync(BASELINE_FILE) ? JSON.parse(readFileSync(BASELINE_FILE, 'utf8')) : counts;
const problems = [];
if (hits.transitionAll.length) problems.push(`"transition: all" is not allowed (list the properties: transform/opacity/colour). Files:\n    ${[...new Set(hits.transitionAll)].join('\n    ')}`);
for (const k of Object.keys(counts)) if (counts[k] > base[k]) problems.push(`${k}: ${counts[k]} (baseline ${base[k]}). New code must not add more. Use track/trackBy, no blur on lists.`);
console.log(`perf-lint: transition-all ${hits.transitionAll.length}, *ngFor without trackBy ${counts.ngForNoTrackBy} (baseline ${base.ngForNoTrackBy}), backdrop-filter ${counts.backdropFilter} (baseline ${base.backdropFilter})`);
if (problems.length) { console.error('perf-lint FAILED:\n  - ' + problems.join('\n  - ')); process.exit(1); }
console.log('perf-lint OK');
