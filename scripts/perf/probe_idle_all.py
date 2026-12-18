# Which pages rebuild DOM on a harmless click (= change-detection waste)? usage: run.sh probe_idle_all.py <base> <width>
import sys
sys.path.insert(0, '/perf')
from common import *
from playwright.sync_api import sync_playwright
BASE, W = sys.argv[1], int(sys.argv[2])
DASH = ['executive-dashboard', 'role-based-dashboard', 'asset-overview', 'maintenance-overview', 'inspection-overview', 'wip-operations-overview', 'compliance-overview',
        'financial-overview', 'iot-tracking-overview', 'alerts-notifications', 'kpis-insights', 'reports', 'my-tasks-approvals']
ROUTES = ['/dashboard/' + d for d in DASH] + ['/assets/list', '/assets/disposal', '/tracking-iot', '/tracking-iot/locating-classic', '/wip-operations', '/inspection', '/maintenance', '/maintenance/cost-tracking',
          '/reports-analytics', '/administration', '/master-data-management', '/movement-custody', '/inventory', '/audit-compliance', '/contracts-warranty', '/financial', '/platform-services']
OBS = """() => { window.__m = {total: 0, add: {}, attr: {}};
  const host = n => { let e = n.nodeType === 1 ? n : n.parentElement; while (e && !(e.tagName || '').includes('-')) e = e.parentElement; return e ? e.tagName.toLowerCase() : '(root)'; };
  window.__mo = new MutationObserver(rs => { for (const r of rs) { const h = host(r.target); window.__m.total++;
    if (r.type === 'childList') window.__m.add[h] = (window.__m.add[h] || 0) + r.addedNodes.length; else window.__m.attr[h] = (window.__m.attr[h] || 0) + 1; } });
  window.__mo.observe(document.documentElement, {subtree: true, childList: true, attributes: true}); }"""
with sync_playwright() as p:
    b = p.chromium.launch(); INIT = ui_login(b, BASE)
    for r in ROUTES:
        ctx = b.new_context(viewport={'width': W, 'height': 768 if W == 1366 else 1080}); ctx.add_init_script(INIT); pg = ctx.new_page()
        c = ctx.new_cdp_session(pg); c.send('Emulation.setCPUThrottlingRate', {'rate': 4})
        try:
            pg.goto(BASE + r, wait_until='load', timeout=60000); pg.wait_for_timeout(7000); pg.evaluate(OBS)
            for i in range(3): pg.mouse.click(W - 30, 400); pg.wait_for_timeout(1200)
            m = pg.evaluate("(() => { window.__mo.disconnect(); return window.__m; })()")
            top = sorted({k: m['add'].get(k, 0) + m['attr'].get(k, 0) for k in set(m['add']) | set(m['attr'])}.items(), key=lambda kv: -kv[1])[:3]
            print('%-38s mutations per click %6.0f   %s' % (r, m['total'] / 3, top), flush=True)
        except Exception as e:
            print(r, 'ERR', str(e)[:80], flush=True)
        ctx.close()
    b.close()
