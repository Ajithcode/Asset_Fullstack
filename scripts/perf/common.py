import json, os, time
cred = json.load(open(os.environ.get('PERF_CRED', '/perf/.cred')))
def ui_login(b, base):
    """Real UI login once; returns init-script replaying sessionStorage+localStorage into fresh contexts."""
    ctx = b.new_context(viewport={'width':1366,'height':768}); pg = ctx.new_page()
    pg.goto(base + '/login', wait_until='load')
    pg.fill('input[name=userName]', cred['email']); pg.fill('input[name=password]', cred['password']); pg.keyboard.press('Enter')
    pg.wait_for_url(lambda u: '/login' not in u, timeout=30000); pg.wait_for_timeout(1500)
    st = pg.evaluate("() => ({s: Object.fromEntries(Object.entries(sessionStorage)), l: Object.fromEntries(Object.entries(localStorage))})")
    ctx.close()
    return "const S=%s,L=%s;for(const k in S)sessionStorage.setItem(k,S[k]);for(const k in L)localStorage.setItem(k,L[k]);" % (json.dumps(st['s']), json.dumps(st['l']))
def settle(pg, quiet=1500, cap=20000):
    """wait until the resource count has not changed for `quiet` ms (networkidle never fires: heartbeats)"""
    t0 = time.time(); last = -1; stable = time.time()
    while (time.time()-t0)*1000 < cap:
        n = pg.evaluate("performance.getEntriesByType('resource').length")
        if n != last: last = n; stable = time.time()
        elif (time.time()-stable)*1000 >= quiet: break
        pg.wait_for_timeout(100)
    return (stable - t0) * 1000   # ms until the last new request started
