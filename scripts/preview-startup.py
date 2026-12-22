# Startup check for a preview/site build: the page must render the login (or app) and log ZERO console errors / page errors.
# Usage: python3 -I preview_startup.py [BASE]   (default http://127.0.0.1:18090). Exit 1 on failure.
import sys
from playwright.sync_api import sync_playwright
base = sys.argv[1] if len(sys.argv) > 1 else 'http://127.0.0.1:18090'
errs = []
with sync_playwright() as p:
    b = p.chromium.launch(); pg = b.new_page()
    pg.on('console', lambda m: errs.append('console: ' + m.text[:300]) if m.type == 'error' else None)
    pg.on('pageerror', lambda e: errs.append('pageerror: ' + str(e)[:300]))
    pg.goto(base + '/', wait_until='networkidle', timeout=60000)
    pg.wait_for_timeout(2500)
    # Load every remote's routes chunk like the shell does; module-level code of each remote (and what it imports) must not throw.
    remotes = pg.evaluate('''async () => {
      const out = [];
      const names = ['dashboard','assets','locating','tracking-iot','wip-operations','inspection','maintenance','reports','administration','master-data-management','financial','inventory','platform-services','audit-compliance'];
      for (const n of names) {
        try {
          const e = await (await fetch('/mf/' + n + '/remoteEntry.json')).json();
          const r = (e.exposes || []).find((x) => x.key === './routes');
          await import('/mf/' + n + '/' + r.outFileName);
          out.push([n, 'ok']);
        } catch (err) { out.push([n, 'FAIL ' + String(err).slice(0, 160)]); }
      }
      return out;
    }''')
    for n, r in remotes:
        if r != 'ok': errs.append('remote ' + n + ': ' + r)
    shown = pg.locator('input[type=password], app-login, app-sidebar').count()
    body = len(pg.inner_text('body').strip())
    b.close()
print('login/app element:', shown > 0, '| body text chars:', body, '| errors:', len(errs))
for e in errs[:10]: print('  ', e)
sys.exit(0 if shown > 0 and not errs else 1)
