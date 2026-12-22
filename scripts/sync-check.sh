#!/bin/sh
# Compare design-owned files with the design repo (remote "design", branch main or $1) by blob id.
# Prints every design-owned file that differs from design (drift) and every design file that is missing here. Exit 1 on drift.
# Allowed, documented differences are listed in .sync/design-exceptions.txt (one path per line; upstream them to the design repo).
# Owned by Asset_Fullstack (never compared): .sync/fullstack-owned.txt. Setup once: scripts/sync-setup.sh.
set -eu
cd "$(git rev-parse --show-toplevel)"
REF="${1:-design/main}"
git fetch -q design main 2>/dev/null || true
python3 - "$REF" <<'PY'
import fnmatch, subprocess, sys
ref = sys.argv[1]
def lines(path):
    try: return [l.strip() for l in open(path) if l.strip() and not l.startswith('#')]
    except FileNotFoundError: return []
own, exc = lines('.sync/fullstack-owned.txt'), set(lines('.sync/design-exceptions.txt'))
def tree(r):
    out = subprocess.run(['git', 'ls-tree', '-r', r], capture_output=True, text=True, check=True).stdout
    return {l.split('\t', 1)[1]: l.split()[2] for l in out.splitlines()}
d, f = tree(ref), tree('HEAD')
isown = lambda p: any(fnmatch.fnmatch(p, g) for g in own)
drift = sorted(p for p in d if not isown(p) and p in f and f[p] != d[p] and p not in exc)
missing = sorted(p for p in d if not isown(p) and p not in f and p not in exc)
excused = sorted(p for p in exc if p in f and p in d and f[p] != d[p])
print(f"design-owned files compared: {sum(1 for p in d if not isown(p))}")
print(f"documented exceptions still differing: {len(excused)}")
for title, rows in (('DRIFT (differs from design)', drift), ('MISSING (in design, not here)', missing)):
    print(f"{title}: {len(rows)}")
    for p in rows: print('  ' + p)
sys.exit(1 if drift or missing else 0)
PY
