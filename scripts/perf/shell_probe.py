# Where do the ~2.2 s before the first page go? Warm-cache load of a light route at 4x CPU: resource waterfall + script compile/eval per file + long tasks.
import json, sys, collections, re
sys.path.insert(0, '/perf')
from common import *
from playwright.sync_api import sync_playwright
BASE, route = sys.argv[1], sys.argv[2]; CPU = float(sys.argv[3]) if len(sys.argv) > 3 else 4
with sync_playwright() as p:
    b = p.chromium.launch(); INIT = ui_login(b, BASE)
    ctx = b.new_context(viewport={'width': 1366, 'height': 768}); ctx.add_init_script(INIT); pg = ctx.new_page()
    c = ctx.new_cdp_session(pg); c.send('Emulation.setCPUThrottlingRate', {'rate': CPU})
    pg.goto(BASE + route, wait_until='load'); pg.wait_for_timeout(8000)          # warm the HTTP cache
    pg.goto('about:blank')
    b.start_tracing(page=pg, categories=['devtools.timeline', 'disabled-by-default-devtools.timeline', 'v8', 'blink.user_timing', 'loading'], path='/perf/out/trace-shell.json')
    pg.evaluate('0'); pg.goto(BASE + route, wait_until='load'); pg.wait_for_timeout(6000)
    nav = pg.evaluate("() => { const n = performance.getEntriesByType('navigation')[0]; return {dcl: Math.round(n.domContentLoadedEventEnd), load: Math.round(n.loadEventEnd)} }")
    res = pg.evaluate("() => performance.getEntriesByType('resource').map(r => [r.name.replace(location.origin,''), r.initiatorType, Math.round(r.startTime), Math.round(r.responseEnd), r.transferSize, r.decodedBodySize])")
    paint = pg.evaluate("() => performance.getEntriesByType('paint').map(p => [p.name, Math.round(p.startTime)])")
    b.stop_tracing()
    json.dump({'nav': nav, 'res': res, 'paint': paint}, open('/perf/out/shell-res.json', 'w'))
    print('nav', nav, 'paint', paint); b.close()
