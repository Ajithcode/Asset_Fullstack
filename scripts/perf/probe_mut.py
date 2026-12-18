import json, sys, collections
sys.path.insert(0, '/perf')
from common import *
from playwright.sync_api import sync_playwright
BASE, W, route = sys.argv[1], int(sys.argv[2]), sys.argv[3]
OBS = """() => { window.__m = {add: {}, rem: {}, attr: {}, total: 0};
  const host = n => { let e = n.nodeType === 1 ? n : n.parentElement; while (e && !(e.tagName || '').includes('-')) e = e.parentElement; return e ? e.tagName.toLowerCase() : '(root)'; };
  window.__mo = new MutationObserver(rs => { for (const r of rs) { const h = host(r.target); window.__m.total++;
    if (r.type === 'childList') { window.__m.add[h] = (window.__m.add[h] || 0) + r.addedNodes.length; window.__m.rem[h] = (window.__m.rem[h] || 0) + r.removedNodes.length; }
    else if (r.type === 'attributes') { const k = h + '@' + r.attributeName; window.__m.attr[k] = (window.__m.attr[k] || 0) + 1; } } });
  window.__mo.observe(document.documentElement, {subtree: true, childList: true, attributes: true}); }"""
with sync_playwright() as p:
    b = p.chromium.launch(); INIT = ui_login(b, BASE)
    ctx = b.new_context(viewport={'width': W, 'height': 768 if W == 1366 else 1080}); ctx.add_init_script(INIT); pg = ctx.new_page()
    c = ctx.new_cdp_session(pg); c.send('Emulation.setCPUThrottlingRate', {'rate': 4})
    pg.goto(BASE + route, wait_until='load'); pg.wait_for_timeout(9000)
    pg.evaluate(OBS)
    MODE = sys.argv[4] if len(sys.argv) > 4 else 'toggle'
    for i in range(2):
        if MODE == 'toggle': pg.click('.side-brand__toggle')
        else: pg.mouse.click(W - 30, 400)   # harmless click on empty space: any DOM rebuild = change-detection waste
        pg.wait_for_timeout(1500)
    m = pg.evaluate("(() => { window.__mo.disconnect(); return window.__m; })()")
    top = lambda d, n=10: sorted(d.items(), key=lambda kv: -kv[1])[:n]
    print(route, '2 toggles: mutation records', m['total'])
    print(' nodes added by host   ', top(m['add'])); print(' nodes removed by host ', top(m['rem'])); print(' attribute changes     ', top(m['attr'], 12))
    b.close()
