// Build-time step for the a360demo (api mode) site image: empty design/sample data that is hardcoded in design-only
// modules so no page shows fake records. Runs via `npm run build:site:api` (docker/fe-site.Dockerfile) before the site build; the repo
// is NOT changed (only the build layer), so piq-a360demo / the design repo are unaffected.
//
// Rule (data driven, so config arrays such as table columns / menu items are left alone): an array/object literal is
// emptied when its source text contains
//   - a sample ID like AST-0001, WO-1001, PO-2201 (2-4 capitals, dash, 3-6 digits), or
//   - a string from the sample vocabulary (site / company / people names used by the shared sample dataset).
// Only the OUTERMOST such literal is replaced. Logic is kept: objects inside function bodies, literals that contain a
// spread, and the @Component({...}) decorator object are never replaced. Replacements are parenthesised:
// `([] as any[])` / `({} as any)`. Every remaining vocabulary string / AST-nnnn id in .ts and .html becomes an em dash.
//
// Usage: node api-empty-data.mjs <repoRoot> [dir ...]   (dirs relative to repoRoot; default list below)
import fs from 'node:fs';
import path from 'node:path';
import { createRequire } from 'node:module';

const root = path.resolve(process.argv[2] ?? '.');
const require = createRequire(path.join(root, 'package.json'));
const ts = require('typescript');

const DEFAULT_DIRS = [
  'src/app/components/pages/movement-custody',
  'src/app/components/services',
  'src/app/components/shared',
  'src/app/components/pages/asset-360',
  'projects/maintenance/src',
  'projects/audit-compliance/src',
  'projects/inventory/src',
  'projects/platform-services/src',
  'projects/wip-operations/src',
  'projects/financial/src',
  'projects/events/src',
  'projects/process-automation/src',
  'projects/dashboard/src',
  'projects/administration/src',
  'projects/locating/src',
  'projects/shared-ui/src/lib',
];
const dirs = process.argv.length > 3 ? process.argv.slice(3) : DEFAULT_DIRS;

// Vocabulary: names (sites, company, people, vendors) from the shared sample dataset.
const VOCAB = new Set(['Demo Manufacturing', 'Riverside Plant', 'Central Warehouse', 'Tech Park Office', 'Tech Park']);
const sampleDir = path.join(root, 'projects/shared-ui/src/lib/sample-data');
if (fs.existsSync(sampleDir)) {
  for (const f of fs.readdirSync(sampleDir)) {
    if (!f.endsWith('.ts') || f.endsWith('.api.ts')) continue;
    const sf = ts.createSourceFile(f, fs.readFileSync(path.join(sampleDir, f), 'utf8'), ts.ScriptTarget.Latest, true);
    const collect = (n) => {
      if (ts.isStringLiteralLike(n)) {
        const t = n.text;
        // names: capital first letter, a space, 8-40 chars, no digits-only, no path/URL/mail
        if (/^[A-Z][A-Za-z.&' -]{7,39}$/.test(t) && t.includes(' ') && !/[/@:]/.test(t)) VOCAB.add(t);
      }
      ts.forEachChild(n, collect);
    };
    collect(sf);
  }
}
// Strings used as literal TYPES anywhere (status / category unions) are enumerations, not sample data: never touch them.
const ENUMS = new Set();
const scanTypes = (dir) => {
  if (!fs.existsSync(dir)) return;
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, e.name);
    if (e.isDirectory()) { if (e.name !== 'node_modules' && e.name !== 'dist') scanTypes(p); continue; }
    if (!e.name.endsWith('.ts') || e.name.endsWith('.spec.ts')) continue;
    const txt = fs.readFileSync(p, 'utf8');
    const sf = ts.createSourceFile(p, txt, ts.ScriptTarget.Latest, true);
    const go = (n) => {
      if (ts.isLiteralTypeNode(n) && ts.isStringLiteral(n.literal)) ENUMS.add(n.literal.text);
      ts.forEachChild(n, go);
    };
    go(sf);
  }
};
scanTypes(path.join(root, 'src')); scanTypes(path.join(root, 'projects'));
for (const e of ENUMS) VOCAB.delete(e);
const ID_RE = /\b[A-Z]{2,4}-\d{3,6}\b/;
const alt = [...VOCAB].filter((v) => v.length >= 8).sort((a, b) => b.length - a.length).map((v) => v.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')).join('|');
const vocabRe = new RegExp(alt);
const vocabReG = new RegExp(alt, 'g');
const noComments = (t) => t.replace(/\/\*[\s\S]*?\*\//g, ' ').replace(/(^|[^:\\'"`])\/\/.*$/gm, '$1');
const isSample = (text) => { const t = noComments(text); return ID_RE.test(t) || vocabRe.test(t); };
let keyN = 0;
const keyRe = new RegExp(`(['"])(?:${alt}|AST-\\d{3,6})\\1(\\s*):`, 'g');
const strip = (s) => s.replace(keyRe, (_m, q, sp) => `${q}—${++keyN}${q}${sp}:`).replace(vocabReG, '—').replace(/\bAST-\d{3,6}\b/g, '—');


// Same keys, empty values: arrays -> [], nested objects recursively, strings '', numbers 0, booleans false (all `as any`
// so annotated types still compile). Anything else (identifiers, calls, functions, methods) is kept as written.
const emptyShape = (node, sf, text) => {
  const val = (v) => {
    if (ts.isArrayLiteralExpression(v)) return '[] as any[]';
    if (ts.isObjectLiteralExpression(v)) return obj(v);
    if (ts.isStringLiteralLike(v) || ts.isTemplateExpression(v)) return "'' as any";
    if (ts.isNumericLiteral(v) || (ts.isPrefixUnaryExpression(v) && ts.isNumericLiteral(v.operand))) return '0 as any';
    if (v.kind === ts.SyntaxKind.TrueKeyword || v.kind === ts.SyntaxKind.FalseKeyword) return 'false as any';
    return text.slice(v.getStart(sf), v.end);
  };
  const sampleKey = (pr) => pr.name && ts.isStringLiteralLike(pr.name) && isSample(pr.name.text);
  const obj = (o) => '{ ' + o.properties.filter((pr) => !sampleKey(pr)).map((pr) => (ts.isPropertyAssignment(pr)
    ? `${text.slice(pr.name.getStart(sf), pr.name.end)}: ${val(pr.initializer)}`
    : text.slice(pr.getStart(sf), pr.end))).join(', ') + ' }';
  return obj(node);
};

// First-element / lookup reads (X[0].p, X[0]!.p, X.find(..)!.p, X.at(0).p, X.pop().p ...) throw once X is an empty array.
// Rewrite the receiver as (recv ?? ({} as any)): reads give undefined, nothing throws, the type becomes any.
const LOOKUPS = new Set(['find', 'at', 'pop', 'shift', 'findLast']);
const guardFirst = (text) => {
  const sf = ts.createSourceFile('x.ts', text, ts.ScriptTarget.Latest, true);
  const edits2 = [];
  const isFirstRead = (e) => {
    let r = e; while (ts.isNonNullExpression(r)) r = r.expression;
    const inner = ts.isParenthesizedExpression(r) ? r.expression : r;
    const ok = (ts.isElementAccessExpression(inner) && ts.isNumericLiteral(inner.argumentExpression))
      || (ts.isCallExpression(inner) && ts.isPropertyAccessExpression(inner.expression) && LOOKUPS.has(inner.expression.name.text));
    return ok ? { whole: e, r } : null;
  };
  const visit2 = (n) => {
    const init = ((ts.isVariableDeclaration(n) || ts.isPropertyDeclaration(n)) && n.type) ? n.initializer
      : (ts.isBinaryExpression(n) && n.operatorToken.kind === ts.SyntaxKind.EqualsToken ? n.right : null);
    if (init) {
      const f = isFirstRead(init);
      if (f) { edits2.push({ start: init.getStart(sf), end: init.end, repl: `(${text.slice(f.r.getStart(sf), f.r.end)} ?? ({} as any))` }); return; }
    }
    if (ts.isCallExpression(n) || ts.isNewExpression(n)) {
      let hit = false;
      for (const a of n.arguments ?? []) {
        const f = isFirstRead(a);
        if (f) { edits2.push({ start: a.getStart(sf), end: a.end, repl: `(${text.slice(f.r.getStart(sf), f.r.end)} ?? ({} as any))` }); hit = true; }
        else ts.forEachChild(a, visit2);
      }
      if (n.expression) ts.forEachChild(n.expression, visit2);
      return;
    }
    if ((ts.isPropertyAccessExpression(n) || ts.isElementAccessExpression(n)) && !n.questionDotToken) {
      let r = n.expression, whole = r;
      while (ts.isNonNullExpression(r)) r = r.expression;
      const inner = ts.isParenthesizedExpression(r) ? r.expression : r;
      const isIdx = ts.isElementAccessExpression(inner) && ts.isNumericLiteral(inner.argumentExpression);
      const isLook = ts.isCallExpression(inner) && ts.isPropertyAccessExpression(inner.expression) && LOOKUPS.has(inner.expression.name.text);
      if (isIdx || isLook) {
        edits2.push({ start: whole.getStart(sf), end: whole.end, repl: `(${text.slice(r.getStart(sf), r.end)} ?? ({} as any))` });
        return; // outermost only
      }
    }
    ts.forEachChild(n, visit2);
  };
  visit2(sf);
  let out = text;
  for (const e of edits2.sort((a, b) => b.start - a.start)) out = out.slice(0, e.start) + e.repl + out.slice(e.end);
  return out;
};

let tsFiles = 0, changed = 0, emptied = 0, htmlChanged = 0;

const edits = (sf, text) => {
  const out = [];
  const visit = (n, inFn) => {
    if (ts.isArrayLiteralExpression(n) || ts.isObjectLiteralExpression(n)) {
      const isDecoratorArg = ts.isCallExpression(n.parent) && n.parent.parent && ts.isDecorator(n.parent.parent);
      const hasSpread = n.forEachChild((c) => (ts.isSpreadElement(c) || ts.isSpreadAssignment(c) ? true : undefined)) === true;
      const isArr = ts.isArrayLiteralExpression(n);
      if (!isDecoratorArg && !hasSpread && (isArr || !inFn)) {
        const body = text.slice(n.getStart(sf), n.end);
        if (body.length >= 12 && isSample(body)) {
          const par = n.parent;
          const constAs = par && ts.isAsExpression(par) && ts.isTypeReferenceNode(par.type) && par.type.typeName.getText(sf) === 'const';
          const target = constAs ? par : n;
          out.push({ start: target.getStart(sf), end: target.end, repl: isArr ? '([] as any[])' : `(${emptyShape(n, sf, text)})` });
          return;
        }
      }
    }
    // mockOnly(read, empty): in api mode `read` never runs. Replace a sample-carrying reader by `() => (<empty arg>)`,
    // so both arguments keep exactly the same type.
    if (ts.isCallExpression(n) && ts.isIdentifier(n.expression) && n.expression.text === 'mockOnly' && n.arguments.length === 2
        && (ts.isArrowFunction(n.arguments[0]) || ts.isFunctionExpression(n.arguments[0]))) {
      const rd = n.arguments[0], em = n.arguments[1];
      const body = text.slice(rd.getStart(sf), rd.end);
      if (body.length >= 20 && isSample(body)) {
        const emText = text.slice(em.getStart(sf), em.end);
        const bareEmptyArr = ts.isArrayLiteralExpression(em) && em.elements.length === 0;
        if (bareEmptyArr) {
          // `[]` alone would infer never[]: type both arguments as any[]
          out.push({ start: rd.getStart(sf), end: rd.end, repl: '() => ([] as any[])' });
          out.push({ start: em.getStart(sf), end: em.end, repl: '([] as any[])' });
        } else {
          out.push({ start: rd.getStart(sf), end: rd.end, repl: `() => (${emText})` });
          ts.forEachChild(em, (c) => visit(c, false));
        }
        return;
      }
    }
    // mockOnly(() => ...): the reader never runs in api mode, so objects in it are data, not logic
    const isMockReader = ts.isArrowFunction(n) && ts.isCallExpression(n.parent) && ts.isIdentifier(n.parent.expression)
      && n.parent.expression.text === 'mockOnly' && n.parent.arguments[0] === n;
    if (isMockReader) { ts.forEachChild(n, (c) => visit(c, false)); return; }
    const fn = inFn || ts.isArrowFunction(n) || ts.isFunctionExpression(n) || ts.isMethodDeclaration(n)
      || ts.isGetAccessor(n) || ts.isSetAccessor(n) || ts.isFunctionDeclaration(n) || ts.isConstructorDeclaration(n);
    ts.forEachChild(n, (c) => visit(c, fn));
  };
  visit(sf, false);
  return out;
};

const walk = (dir) => {
  if (!fs.existsSync(dir)) return;
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, e.name);
    if (e.isDirectory()) { if (e.name !== 'node_modules' && e.name !== 'sample-data') walk(p); continue; }
    if (/\.spec\.ts$/.test(e.name)) continue;
    if (/(^|[.-])routes\.ts$/.test(e.name)) continue; // route tables are code: an id in one of their comments must not empty them
    if (e.name.endsWith('.ts')) {
      tsFiles++;
      let text = fs.readFileSync(p, 'utf8');
      const sf = ts.createSourceFile(p, text, ts.ScriptTarget.Latest, true);
      const ed = edits(sf, text).sort((a, b) => b.start - a.start);
      for (const x of ed) { text = text.slice(0, x.start) + x.repl + text.slice(x.end); emptied++; }
      const stripped = guardFirst(strip(text));
      if (ed.length || stripped !== text) { fs.writeFileSync(p, stripped); changed++; }
    } else if (e.name.endsWith('.html')) {
      const t = fs.readFileSync(p, 'utf8'), n = strip(t);
      if (n !== t) { fs.writeFileSync(p, n); htmlChanged++; }
    }
  }
};
for (const d of dirs) walk(path.join(root, d));
console.log(`api-empty-data: vocabulary ${VOCAB.size} strings; ts files scanned ${tsFiles}, changed ${changed}, literals emptied ${emptied}, html changed ${htmlChanged}`);
