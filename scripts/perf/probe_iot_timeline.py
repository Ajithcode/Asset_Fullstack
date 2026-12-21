# when does each part of the Dashboard appear (warm cache, 4x CPU)?  usage: run.sh probe_iot_timeline.py <base> [reps=3]
import sys, statistics
sys.path.insert(0, '/perf')
from common import *
from playwright.sync_api import sync_playwright
BASE = sys.argv[1]; REPS = int(sys.argv[2]) if len(sys.argv) > 2 else 3
SEL = {'kpi': '.io-kpi strong', 'map': '.io-map', 'th': '.io-th .io-donut', 'health': '.io-health h3', 'events': '.io-events svg', 'alerts': '.io-alerts tbody tr', 'quick': '.io-quick dl'}
INIT = """window.__t={};window.__lt=[];
try{new PerformanceObserver(l=>l.getEntries().forEach(e=>window.__lt.push([Math.round(e.startTime),Math.round(e.duration)]))).observe({type:'longtask',buffered:true})}catch(e){}
document.addEventListener('DOMContentLoaded',()=>{const S=%s;const chk=()=>{for(const k in S){if(window.__t[k]===undefined&&document.querySelector(S[k]))window.__t[k]=Math.round(performance.now())}};
new MutationObserver(chk).observe(document.documentElement,{subtree:true,childList:true,characterData:true});chk()})""" % __import__('json').dumps(SEL)
rows = {k: [] for k in SEL}; lts = []
with sync_playwright() as p:
    b = p.chromium.launch(); I = ui_login(b, BASE)
    for i in range(REPS + 1):
        ctx = b.new_context(viewport={'width': 1366, 'height': 768}); ctx.add_init_script(I + INIT); pg = ctx.new_page()
        pg.context.new_cdp_session(pg).send('Emulation.setCPUThrottlingRate', {'rate': 4})
        pg.goto(BASE + '/dashboard', wait_until='load'); pg.wait_for_timeout(9000)
        pg.goto('about:blank'); pg.goto(BASE + '/dashboard', wait_until='load'); pg.wait_for_timeout(9000)
        t = pg.evaluate('window.__t'); lt = pg.evaluate('window.__lt')
        if i:
            for k in SEL: rows[k].append(t.get(k))
            lts.append(sorted([d for s, d in lt], reverse=True)[:5])
        ctx.close()
    b.close()
for k, v in rows.items(): print('%-7s first appears at %s ms (median %s)' % (k, v, statistics.median([x for x in v if x is not None]) if any(x is not None for x in v) else None))
print('longest tasks per run:', lts)
