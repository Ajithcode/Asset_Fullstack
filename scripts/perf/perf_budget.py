# Perf budget check (guard against UI sluggishness). usage: run.sh perf_budget.py <base> [width=1366]
# Simulates a normal laptop (4x CPU throttle). Budgets: sidebar toggle response < 200 ms, route switch < 1 s, Dashboard ready < 2.5 s (warm cache),
# no long task > 200 ms during toggle / route switches. Prints PASS/FAIL per metric, exit 1 on any FAIL (deploy.sh only warns).
import json, os, statistics, sys
sys.path.insert(0, '/perf')
import common
from common import ui_login
from playwright.sync_api import sync_playwright
BASE = sys.argv[1]; W = int(sys.argv[2]) if len(sys.argv) > 2 else 1366
CPU = float(os.environ.get('PERF_CPU', '4'))
B_TOGGLE, B_SWITCH, B_DASH, B_LONGTASK = 200, 1000, 2500, 200
B_DASH_FIRST = 2500   # Dashboard first content: the KPI numbers on screen (warm cache); B_DASH is until the cards of the first screen have rendered and the DOM is quiet (cards below it render when scrolled into view)
ROUTES = {'Assets list': '/assets/list', 'Financial': '/financial', 'Movement & Custody': '/movement-custody', 'Dashboard': '/dashboard'}
INIT = """
window.__lt=[];window.__mut=0;window.__kpi=null;
try{new PerformanceObserver(l=>l.getEntries().forEach(e=>window.__lt.push([e.startTime,e.duration]))).observe({type:'longtask',buffered:true})}catch(e){}
document.addEventListener('DOMContentLoaded',()=>{new MutationObserver(()=>{window.__mut=performance.now();if(window.__kpi===null&&[...document.querySelectorAll('.io-kpi strong')].some(e=>/[1-9]/.test(e.textContent)))window.__kpi=performance.now()}).observe(document.documentElement,{subtree:true,childList:true})});
"""
TOGGLE = """() => { window.__tg = {t: null, f: null, lt0: window.__lt.length};
  document.addEventListener('click', e => { if (!e.target.closest('.side-brand__toggle')) return; window.__tg.t = e.timeStamp; requestAnimationFrame(ts => { window.__tg.f = ts; }); }, {capture: true, once: true}); }"""
RES = """() => ({first: window.__tg.f === null ? null : window.__tg.f - window.__tg.t, lt: window.__lt.slice(window.__tg.lt0).map(x => Math.round(x[1]))})"""
def quiet(pg, t0, cap=20000, q=500, content=False):
    while True:
        now, mut, n = pg.evaluate("[performance.now(), window.__mut, document.querySelectorAll('.layout-content *').length]")
        if now - t0 > cap: return cap
        if mut > t0 and (not content or n > 40) and now - mut >= q: return mut - t0
        pg.wait_for_timeout(50)
def mk(b, init):
    ctx = b.new_context(viewport={'width': W, 'height': 768 if W <= 1400 else 1080}); ctx.add_init_script(init); pg = ctx.new_page()
    ctx.new_cdp_session(pg).send('Emulation.setCPUThrottlingRate', {'rate': CPU}); return ctx, pg
results = []; longtasks = []
def check(name, value, budget): results.append((name, value, budget, value is not None and value <= budget)); print('%s  %-46s %8.0f ms  (budget %d)' % ('PASS' if results[-1][3] else 'FAIL', name, value, budget), flush=True)
with sync_playwright() as p:
    b = p.chromium.launch(); INITJS = ui_login(b, BASE) + INIT
    # sidebar toggle (median of 5)
    ctx, pg = mk(b, INITJS); pg.goto(BASE + '/dashboard', wait_until='load'); quiet(pg, 0, 30000, content=True); pg.wait_for_timeout(1500)
    firsts = []
    for i in range(5):
        pg.evaluate(TOGGLE); pg.click('.side-brand__toggle'); pg.wait_for_timeout(1200); r = pg.evaluate(RES); firsts.append(r['first']); longtasks += [('sidebar toggle', x) for x in r['lt']]
    check('sidebar toggle: click -> first painted frame (median)', statistics.median(firsts), B_TOGGLE); ctx.close()
    # warm cache: Dashboard ready on the second visit
    ctx, pg = mk(b, INITJS); pg.goto(BASE + '/dashboard', wait_until='load'); quiet(pg, 0, 30000, content=True)
    pg.goto('about:blank'); pg.goto(BASE + '/dashboard', wait_until='load'); check('Dashboard ready (first screen), warm cache', quiet(pg, 0, 30000, content=True), B_DASH); check('Dashboard first content (KPIs), warm cache', pg.evaluate('window.__kpi'), B_DASH_FIRST); ctx.close()
    # in-app route switches: revisit (modules already fetched), median of 2 passes
    ctx, pg = mk(b, INITJS); pg.goto(BASE + '/dashboard', wait_until='load'); quiet(pg, 0, 30000, content=True)
    go = lambda path: pg.evaluate("(p)=>{history.pushState({},'',p);dispatchEvent(new PopStateEvent('popstate'))}", path)
    seen = {}
    for rep in range(3):   # pass 0 fetches the module chunks (first visit, not budgeted), passes 1-2 are the budgeted revisits
        for name, path in ROUTES.items():
            lt0 = pg.evaluate('window.__lt.length'); t0 = pg.evaluate('performance.now()'); go(path); rd = quiet(pg, t0, 20000)
            lts = pg.evaluate('(n)=>window.__lt.slice(n).map(x=>Math.round(x[1]))', lt0)
            if rep: seen.setdefault(name, []).append(rd); longtasks += [('route switch -> ' + name, x) for x in lts]
    for name, v in seen.items(): check('route switch -> %s (revisit, median)' % name, statistics.median(v), B_SWITCH)
    ctx.close(); b.close()
bad = [(w, d) for w, d in longtasks if d > B_LONGTASK]
print('%s  long tasks > %d ms during toggle + route switches: %d%s' % ('PASS' if not bad else 'FAIL', B_LONGTASK, len(bad), '' if not bad else '  worst: ' + ', '.join('%s %dms' % x for x in sorted(bad, key=lambda x: -x[1])[:4])))
ok = all(r[3] for r in results) and not bad
json.dump({'width': W, 'cpu': CPU, 'results': [{'name': n, 'ms': v, 'budget': bg, 'pass': ps} for n, v, bg, ps in results], 'long_tasks_over_budget': bad}, open('/perf/out/perf-budget-last.json', 'w'), indent=1)
print('PERF BUDGET', 'OK' if ok else 'EXCEEDED'); sys.exit(0 if ok else 1)
