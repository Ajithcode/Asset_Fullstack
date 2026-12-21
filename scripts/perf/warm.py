# warm-cache ready time + long tasks per route.  usage: run.sh warm.py <base> <route,route,...> [reps=3] [width=1366]
import json, os, statistics, sys
sys.path.insert(0, '/perf')
import common
from common import ui_login
from playwright.sync_api import sync_playwright
BASE = sys.argv[1]; ROUTES = sys.argv[2].split(','); REPS = int(sys.argv[3]) if len(sys.argv) > 3 else 3; W = int(sys.argv[4]) if len(sys.argv) > 4 else 1366
CPU = float(os.environ.get('PERF_CPU', '4'))
INIT = """
window.__lt=[];window.__mut=0;
try{new PerformanceObserver(l=>l.getEntries().forEach(e=>window.__lt.push([e.startTime,e.duration]))).observe({type:'longtask',buffered:true})}catch(e){}
document.addEventListener('DOMContentLoaded',()=>{new MutationObserver(()=>{window.__mut=performance.now()}).observe(document.documentElement,{subtree:true,childList:true})});
"""
def quiet(pg, t0, cap=20000, q=500, content=False):
    while True:
        now, mut, n = pg.evaluate("[performance.now(), window.__mut, document.querySelectorAll('.layout-content *').length]")
        if now - t0 > cap: return cap
        if mut > t0 and (not content or n > 40) and now - mut >= q: return mut - t0
        pg.wait_for_timeout(50)
def mk(b, init):
    ctx = b.new_context(viewport={'width': W, 'height': 768 if W <= 1400 else 1080}); ctx.add_init_script(init); pg = ctx.new_page()
    ctx.new_cdp_session(pg).send('Emulation.setCPUThrottlingRate', {'rate': CPU}); return ctx, pg
with sync_playwright() as p:
    b = p.chromium.launch(); INITJS = ui_login(b, BASE) + INIT
    for r in ROUTES:
        ready = []; lts = []
        for i in range(REPS + 1):
            ctx, pg = mk(b, INITJS); pg.goto(BASE + r, wait_until='load'); quiet(pg, 0, 30000, content=True)
            pg.goto('about:blank'); pg.goto(BASE + r, wait_until='load'); rd = quiet(pg, 0, 30000, content=True)
            lt = pg.evaluate('window.__lt.map(x=>Math.round(x[1]))'); ctx.close()
            if i: ready.append(rd); lts.append(sorted(lt, reverse=True)[:4])
        print('%-34s warm ready median %5.0f ms  all %s  longest tasks %s' % (r, statistics.median(ready), [round(x) for x in ready], lts))
    b.close()
