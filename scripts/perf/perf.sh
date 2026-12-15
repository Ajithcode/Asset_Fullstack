#!/bin/sh
# Perf budget check against the running preview: sidebar toggle < 200 ms, route switch < 1 s, Dashboard ready < 2.5 s (warm), no long task > 200 ms
# (Playwright, 4x CPU throttle = normal laptop). Creates a throw-away user and always deletes it (and its rows) afterwards. Exit 1 = budget exceeded.
# Usage: ./perf.sh [width]   deploy.sh runs it after every deploy and only WARNS (no rollback).
cd /opt/ui-standalone/perf || exit 2
W=${1:-1366}; U=perf-guard@example.invalid; CRED=/perf/.cred-guard
PW="$(openssl rand -base64 18 | tr -d '/+=' | cut -c1-20)Aa1!"
docker exec -w /app -e A360_PW="$PW" ui-api python -I server.py adduser $U --name "Perf Guard" >/dev/null 2>&1 || { echo "perf.sh: could not create the throw-away user"; exit 2; }
python3 -I -c "import json,sys,os; fd=os.open('/opt/ui-standalone/perf/.cred-guard',os.O_WRONLY|os.O_CREAT|os.O_TRUNC,0o600); os.write(fd,json.dumps({'email':sys.argv[1],'password':sys.argv[2]}).encode())" $U "$PW"
PERF_CRED=$CRED nice -n 19 ./run.sh perf_budget.py http://ui-nginx $W; rc=$?
docker exec ui-api python -I -c "
import sqlite3
c=sqlite3.connect('/data/a360demo.db'); r=c.execute('select id from users where email=?',('$U',)).fetchone()
if r:
    for t in ('page_time','events','sessions'):
        if 'user_id' in [x[1] for x in c.execute('pragma table_info('+t+')')]: c.execute('delete from '+t+' where user_id=?',(r[0],))
    c.execute('delete from users where id=?',(r[0],)); c.commit()
print('perf.sh: throw-away user removed; users =', c.execute('select count(*) from users').fetchone()[0])"
shred -u .cred-guard 2>/dev/null
exit $rc
