// Native import map for the assembled site (run by build-site.mjs, or by hand: node scripts/native-importmap.mjs dist/site).
//
// Native Federation builds its import map in the browser, after main.js has started, and wraps everything in es-module-shims
// "shim mode" (every chunk is fetched, rewritten and re-evaluated as a blob: about 0.5 s of main-thread time at 4x CPU).
// Browsers refuse an import map that is added once a module has started loading, so shim mode cannot simply be switched off.
// Instead this script computes the same merged import map at build time (it runs the federation runtime itself against the
// built remoteEntry.json files), writes it into index.html before any module script, loads main.js as a normal module and
// adds <link rel="modulepreload"> for the shell chunk and the shared libraries so they download in parallel with main.js.
// es-module-shims stays in the bundle as a polyfill: it only acts in browsers without import map support.
import { readFileSync, writeFileSync, readdirSync } from 'node:fs';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { createRequire } from 'node:module';

const site = process.argv[2] || 'dist/site';
const ORIGIN = 'http://site.invalid';

// Shared packages the shell itself needs before the first page renders (the rest, e.g. leaflet or the CDK, load with the page that needs them).
const PRELOAD = [
  '@angular/core', '@angular/core/primitives/signals', '@angular/core/primitives/di', '@angular/core/rxjs-interop',
  '@angular/common', '@angular/common/http', '@angular/platform-browser', '@angular/router', '@angular/forms',
  'rxjs', 'rxjs/operators', 'tslib', 'shared-ui',
];

// Run the federation runtime in Node: fetch() reads the built files, appendChild() captures the import map it would inject.
let captured = null;
globalThis.window = globalThis;
globalThis.document = { baseURI: `${ORIGIN}/`, head: { appendChild: (el) => { captured = el.textContent; } }, createElement: () => ({}) };
globalThis.location = { href: `${ORIGIN}/`, origin: ORIGIN };
globalThis.fetch = async (u) => {
  const text = readFileSync(join(site, new URL(u, `${ORIGIN}/`).pathname), 'utf8');
  return { ok: true, status: 200, json: async () => JSON.parse(text), text: async () => text };
};
const runtimeEntry = createRequire(import.meta.url).resolve('@softarc/native-federation-runtime');
const { initFederation } = await import(pathToFileURL(runtimeEntry).href);
await initFederation('federation.manifest.json');
if (!captured) throw new Error('native-importmap: the federation runtime produced no import map');

// "./x.js" is relative to the page; make everything root-absolute (the shell is served from "/", see <base href="/">).
const abs = (u) => (u.startsWith('./') ? '/' + u.slice(2) : u);
const raw = JSON.parse(captured);
const map = { imports: {}, scopes: {} };
for (const [k, v] of Object.entries(raw.imports ?? {})) map.imports[k] = abs(v);
for (const [scope, entries] of Object.entries(raw.scopes ?? {})) {
  map.scopes[scope] = Object.fromEntries(Object.entries(entries).map(([k, v]) => [k, abs(v)]));
}
if (!Object.keys(map.imports).some((k) => k === '@angular/core')) throw new Error('native-importmap: @angular/core is missing from the import map');

// The shell chunk that main.js loads with import('./bootstrap') after initFederation.
const main = readdirSync(site).find((f) => /^main.*\.js$/.test(f));
const mainSrc = readFileSync(join(site, main), 'utf8');
const bootstrap = [...mainSrc.matchAll(/import\(\s*["']\.\/(chunk-[A-Za-z0-9_-]+\.js)["']\s*\)/g)].map((m) => `/${m[1]}`);
if (!bootstrap.length) throw new Error('native-importmap: could not find the bootstrap chunk in ' + main);

const preload = [...new Set([...bootstrap, ...PRELOAD.map((p) => map.imports[p]).filter(Boolean)])];

const indexPath = join(site, 'index.html');
let html = readFileSync(indexPath, 'utf8');
if (html.includes('type="importmap"')) throw new Error('native-importmap: index.html already has an import map');
const before = html;
html = html.replace(/<script type="esms-options">[\s\S]*?<\/script>\s*/, '');
html = html.replace(/type="module-shim"/g, 'type="module"');
const block = `<script type="importmap">${JSON.stringify(map)}</script>\n` + preload.map((u) => `<link rel="modulepreload" href="${u}">`).join('\n') + '\n';
if (!html.includes('</head>')) throw new Error('native-importmap: no </head> in index.html');
html = html.replace('</head>', block + '</head>');
if (html === before || html.includes('module-shim') || html.includes('esms-options')) throw new Error('native-importmap: index.html was not rewritten as expected');
writeFileSync(indexPath, html);
console.log(`native import map: ${Object.keys(map.imports).length} imports, ${Object.keys(map.scopes).length} scopes, ${preload.length} modulepreload links (${bootstrap.join(', ')} + shared libs)`);
