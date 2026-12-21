#!/bin/sh
# One-time setup of a clone for syncing the design repo (MadheshSiva/assets360-frontend-new) into Asset_Fullstack.
# See docs/TWO-REPO-SYNC.md. Safe to run again: also regenerates .gitattributes from .sync/fullstack-owned.txt.
set -eu
cd "$(git rev-parse --show-toplevel)"
git config merge.fullstack-owned.name "keep the Asset_Fullstack side (data services, auth, environment, backend)"
git config merge.fullstack-owned.driver true
git remote get-url design >/dev/null 2>&1 || git remote add design https://github.com/MadheshSiva/assets360-frontend-new.git
{
  echo "# Generated from .sync/fullstack-owned.txt by scripts/sync-setup.sh: do not edit by hand."
  echo "# Files owned by Asset_Fullstack keep their own side when the design repo is merged."
  grep -v '^[[:space:]]*\(#\|$\)' .sync/fullstack-owned.txt | sed 's/[[:space:]]*$//; s/$/ merge=fullstack-owned/'
} > .gitattributes
echo "ok: merge driver 'fullstack-owned' set, remote 'design' present, .gitattributes regenerated ($(grep -c merge= .gitattributes) rules)"
