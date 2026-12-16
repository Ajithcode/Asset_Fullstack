#!/bin/sh
# usage: run.sh <script.py> [args...]   (runs inside the Playwright container on the ui-proxy network)
S=$1; shift
docker run --rm --network ui-proxy -e PERF_CRED -e PERF_CPU -v /opt/ui-standalone/perf:/perf mcr.microsoft.com/playwright/python:v1.48.0-jammy bash -c "pip install -q playwright==1.48.0 >/dev/null 2>&1; python3 -I /perf/$S $*"
