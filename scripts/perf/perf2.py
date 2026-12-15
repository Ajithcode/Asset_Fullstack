# usage: run.sh perf2.py <base> <tag> <widths csv> [cpu=4]
import json, sys, time, statistics, re
sys.path.insert(0, '/perf')
from common import *
from playwright.sync_api import sync_playwright
BASE, TAG, WIDTHS = sys.argv[1], sys.argv[2], [int(x) for x in sys.argv[3].split(',')]
CPU = float(sys.argv[4]) if len(sys.argv) > 4 else 4
EXTRA = open(sys.argv[5]).read() if len(sys.argv) > 5 and sys.argv[5] != '-' else ''   # experiment: CSS injected into every page
ONLY_TOGGLE = len(sys.argv) > 6 and sys.argv[6] == 'toggle'
HT = {1366: 768, 1920: 1080}
ROUTES = {'Dashboard': '/dashboard', 'Assets list': '/assets/list', 'Financial': '/financial', 'Movement & Custody': '/movement-custody'}
INIT = """
window.__lt=[];window.__lcp=0;window.__mut=0;
try{new PerformanceObserver(l=>l.getEntries().forEach(e=>window.__lt.push([e.startTime,e.duration]))).observe({type:'longtask',buffered:true})}catch(e){}
try{new PerformanceObserver(l=>l.getEntries().forEach(e=>window.__lcp=e.startTime)).observe({type:'largest-contentful-paint',buffered:true})}catch(e){}
document.addEventListener('DOMContentLoaded',()=>{new MutationObserver(()=>{window.__mut=performance.now()}).observe(document.documentElement,{subtree:true,childList:true})});
"""
TOGGLE = """() => { window.__tg = {t: null, frames: [], end: 0, lt0: window.__lt.length};
  document.addEventListener('click', e => { if (!e.target.closest('.side-brand__toggle')) return; const T = window.__tg; T.t = e.timeStamp;
    const loop = ts => { T.frames.push(ts); if (ts - T.t < 900) requestAnimationFrame(loop); }; requestAnimationFrame(loop); }, {capture: true, once: true});
  for (const sel of ['.sidebar', '.main-area', '.topbar-bar']) { const el = document.querySelector(sel); if (el) el.addEventListener('transitionend', e => { if (window.__tg) window.__tg.end = Math.max(window.__tg.end, e.timeStamp); }); } }"""
TOGGLE_RES = """() => { const T = window.__tg; const f = T.frames; const gaps = f.slice(1).map((x, i) => x - f[i]);
  return {first_frame: f.length ? f[0] - T.t : null, settle: T.end ? T.end - T.t : null, max_gap: Math.max(0, ...gaps), frames: f.length,
    slow50: gaps.filter(g => g > 50).length, slow100: gaps.filter(g => g > 100).length, longtasks: window.__lt.slice(T.lt0).map(x => Math.round(x[1])), collapsed: !!document.querySelector('.sidebar.collapsed')}; }"""
def med(xs):
    xs = [x for x in xs if x is not None]; return round(statistics.median(xs), 1) if xs else None
def metrics(cdp):
    m = {x['name']: x['value'] for x in cdp.send('Performance.getMetrics')['metrics']}
    return {k: m.get(k, 0) for k in ('LayoutDuration', 'RecalcStyleDuration', 'ScriptDuration', 'TaskDuration', 'LayoutCount', 'RecalcStyleCount')}
def mdiff(a, b): return {k: round((b[k] - a[k]) * (1000 if k.endswith('Duration') else 1), 1) for k in a}
def mk(b, INITJS, w):
    ctx = b.new_context(viewport={'width': w, 'height': HT[w]}); ctx.add_init_script(INITJS); pg = ctx.new_page()
    cdp = ctx.new_cdp_session(pg); cdp.send('Emulation.setCPUThrottlingRate', {'rate': CPU}); cdp.send('Performance.enable')
    return ctx, pg, cdp
def quiet(pg, t0, cap=15000, q=500, content=False):
    """ms from t0 until the DOM has been quiet for q ms; needs a mutation after t0 (and, for loads, real content in the page)"""
    while True:
        now, mut, n = pg.evaluate("[performance.now(), window.__mut, document.querySelectorAll('.layout-content *').length]")
        if now - t0 > cap: return cap
        if mut > t0 and (not content or n > 40) and now - mut >= q: return mut - t0
        pg.wait_for_timeout(50)
def res_summary(pg):
    r = pg.evaluate("""() => { const res = performance.getEntriesByType('resource').filter(e => e.name.split('?')[0].endsWith('.js'));
      const nav = performance.getEntriesByType('navigation')[0]; const fcp = (performance.getEntriesByName('first-contentful-paint')[0] || {}).startTime || 0;
      return {js_req: res.length, js_wire_kb: Math.round(res.reduce((a, e) => a + (e.transferSize || e.encodedBodySize), 0) / 1024), js_raw_kb: Math.round(res.reduce((a, e) => a + e.decodedBodySize, 0) / 1024),
        css_wire_kb: Math.round(performance.getEntriesByType('resource').filter(e => e.name.split('?')[0].endsWith('.css')).reduce((a, e) => a + (e.transferSize || e.encodedBodySize), 0) / 1024),
        fcp: Math.round(fcp), lcp: Math.round(window.__lcp), lt: window.__lt.map(x => Math.round(x[1])), requests: performance.getEntriesByType('resource').length}; }""")
    r['longtasks'] = len([x for x in r['lt'] if x >= 50]); r['longtask_ms'] = sum(r['lt']); r['longtask_max'] = max([0] + r['lt']); del r['lt']; return r
out = {'cpu': CPU, 'widths': {}}
with sync_playwright() as p:
    b = p.chromium.launch(); INITJS = ui_login(b, BASE) + INIT + ("document.addEventListener('DOMContentLoaded',()=>{const s=document.createElement('style');s.textContent=%s;document.head.appendChild(s)});" % json.dumps(EXTRA) if EXTRA else '')
    for w in WIDTHS:
        o = out['widths'][w] = {'toggle': {}, 'cold': {}, 'switch': {}, 'warm': {}}
        # --- sidebar toggle (warm app, 6 toggles, one trace) ---
        ctx, pg, cdp = mk(b, INITJS, w); pg.goto(BASE + '/dashboard', wait_until='load'); quiet(pg, 0, cap=30000, content=True); pg.wait_for_timeout(1500)
        runs = []; b.start_tracing(page=pg, categories=['devtools.timeline', 'disabled-by-default-devtools.timeline'], path='/perf/out/trace-%s-%d.json' % (TAG, w))
        m0 = metrics(cdp)
        for i in range(6):
            pg.evaluate(TOGGLE); pg.click('.side-brand__toggle'); pg.wait_for_timeout(1200); runs.append(pg.evaluate(TOGGLE_RES))
        m1 = metrics(cdp); b.stop_tracing()
        tr = json.load(open('/perf/out/trace-%s-%d.json' % (TAG, w))); ev = tr['traceEvents'] if isinstance(tr, dict) else tr
        tot = {}
        for e in ev:
            if e.get('ph') == 'X' and e.get('name') in ('Layout', 'UpdateLayoutTree', 'Paint', 'PrePaint', 'Layerize', 'Commit', 'CompositeLayers', 'FunctionCall', 'EvaluateScript', 'RunTask'):
                tot[e['name']] = tot.get(e['name'], 0) + e.get('dur', 0) / 1000
        o['toggle'] = {'first_frame_ms': med([r['first_frame'] for r in runs]), 'settle_ms': med([r['settle'] for r in runs]), 'max_frame_gap_ms': med([r['max_gap'] for r in runs]),
            'slow_frames_50': sum(r['slow50'] for r in runs), 'slow_frames_100': sum(r['slow100'] for r in runs), 'longtasks': sum(len(r['longtasks']) for r in runs), 'longtask_max': max([0] + [x for r in runs for x in r['longtasks']]),
            'per_toggle_layout_ms': round(tot.get('Layout', 0) / 6, 1), 'per_toggle_style_ms': round(tot.get('UpdateLayoutTree', 0) / 6, 1), 'per_toggle_paint_ms': round((tot.get('Paint', 0) + tot.get('PrePaint', 0)) / 6, 1),
            'per_toggle_layerize_commit_ms': round((tot.get('Layerize', 0) + tot.get('Commit', 0)) / 6, 1), 'per_toggle_script_ms': round(m1['ScriptDuration'] * 1000 / 6 - m0['ScriptDuration'] * 1000 / 6, 1), 'per_toggle_layouts': round((m1['LayoutCount'] - m0['LayoutCount']) / 6, 1), 'runs': runs}
        ctx.close(); print(w, 'toggle', {k: v for k, v in o['toggle'].items() if k != 'runs'}, flush=True)
        if ONLY_TOGGLE: continue
        # --- cold loads (empty cache) + warm reload ---
        for name, path in ROUTES.items():
            ctx, pg, cdp = mk(b, INITJS, w); m0 = metrics(cdp); t0 = time.time()
            pg.goto(BASE + path, wait_until='load', timeout=60000); rd = quiet(pg, 0, cap=30000, content=True); m1 = metrics(cdp)
            o['cold'][name] = res_summary(pg) | {'ready_ms': round(rd)} | {'m': mdiff(m0, m1)}
            if name == 'Dashboard':   # warm cache: same context, HTTP cache populated
                pg.goto('about:blank'); pg.goto(BASE + path, wait_until='load', timeout=60000); rd2 = quiet(pg, 0, cap=30000, content=True)
                o['warm']['Dashboard ready_ms'] = round(rd2)
            ctx.close(); print(w, 'cold', name, {k: v for k, v in o['cold'][name].items() if k != 'm'}, flush=True)
        # --- in-app route switches (warm) ---
        ctx, pg, cdp = mk(b, INITJS, w); pg.goto(BASE + '/dashboard', wait_until='load'); quiet(pg, 0, cap=30000, content=True)
        for rep in (1, 2):   # 1 = first visit of each module (chunks fetched), 2 = revisit
            for name, path in list(ROUTES.items())[1:] + [('Dashboard', '/dashboard')]:
                m0 = metrics(cdp); lt0 = pg.evaluate('window.__lt.length'); t0 = pg.evaluate('performance.now()')
                pg.evaluate("(p)=>{history.pushState({},'',p);dispatchEvent(new PopStateEvent('popstate'))}", path); rd = quiet(pg, t0, cap=15000); m1 = metrics(cdp)
                lts = pg.evaluate('(n)=>window.__lt.slice(n).map(x=>Math.round(x[1]))', lt0)
                o['switch']['%s #%d' % (name, rep)] = {'ready_ms': round(rd), 'longtask_max': max([0] + lts), 'longtasks50': len([x for x in lts if x >= 50]), 'm': mdiff(m0, m1)}
            print(w, 'switch rep', rep, {k: v['ready_ms'] for k, v in o['switch'].items() if k.endswith('#%d' % rep)}, flush=True)
        ctx.close()
    b.close()
json.dump(out, open('/perf/out/perf2-%s.json' % TAG, 'w'), indent=1)
print('done')
