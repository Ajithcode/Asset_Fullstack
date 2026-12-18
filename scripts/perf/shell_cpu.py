# CPU (self time) per script at 4x for a warm load: which scripts cost the main thread?  usage: run.sh shell_cpu.py <base> <route> [cpu=4]
import sys, collections, re
sys.path.insert(0, '/perf')
from common import *
from playwright.sync_api import sync_playwright
BASE, route = sys.argv[1], sys.argv[2]; CPU = float(sys.argv[3]) if len(sys.argv) > 3 else 4
with sync_playwright() as p:
    b = p.chromium.launch(); INIT = ui_login(b, BASE)
    ctx = b.new_context(viewport={'width': 1366, 'height': 768}); ctx.add_init_script(INIT); pg = ctx.new_page()
    c = ctx.new_cdp_session(pg); c.send('Emulation.setCPUThrottlingRate', {'rate': CPU})
    pg.goto(BASE + route, wait_until='load'); pg.wait_for_timeout(8000); pg.goto('about:blank')
    scripts = {}
    c.send('Debugger.enable'); c.on('Debugger.scriptParsed', lambda e: scripts.__setitem__(e['scriptId'], (e['url'], e['length'])))
    c.send('Profiler.enable'); c.send('Profiler.setSamplingInterval', {'interval': 300}); c.send('Profiler.start')
    pg.goto(BASE + route, wait_until='load'); pg.wait_for_timeout(6000)
    prof = c.send('Profiler.stop')['profile']
    nodes = {n['id']: n for n in prof['nodes']}; selft = collections.Counter(); fn = collections.Counter()
    for sid, d in zip(prof['samples'], prof['timeDeltas']):
        cf = nodes[sid]['callFrame']; selft[cf['scriptId']] += d / 1000; fn[(cf['scriptId'], cf['functionName'] or '(anon)', cf['lineNumber'])] += d / 1000
    tot = sum(selft.values()); idle = sum(v for k, v in selft.items() if k in ('0', ''))
    print('profile total %.0f ms; native/idle bucket %.0f ms' % (tot, selft.get('0', 0) + selft.get('', 0)))
    print('--- self time per script (ms at %dx):' % CPU)
    for sid, v in selft.most_common(16):
        u, ln = scripts.get(sid, ('(native/unknown)', 0)); print('  %6.0f ms  %5d KB  %s %s' % (v, ln // 1024, sid, re.sub(r'[0-9A-Za-z_-]{20,}', '<id>', u.replace(BASE, ''))[:60]))
    print('--- top self functions:')
    for (sid, name, line), v in fn.most_common(14):
        u, ln = scripts.get(sid, ('(native)', 0)); print('  %6.0f ms  %-22s line %-6d %5d KB %s' % (v, name[:22], line, ln // 1024, re.sub(r'[0-9A-Za-z_-]{20,}', '<id>', u.replace(BASE, ''))[:40]))
    b.close()
