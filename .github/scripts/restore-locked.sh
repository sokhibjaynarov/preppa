#!/usr/bin/env bash
# Restores the solution from the committed packages.lock.json files: exactly those packages, versions and contents. A
# package changed without them stops the build and says what to do.
# Usage, in the repository: .github/scripts/restore-locked.sh
set -euo pipefail

log="$(mktemp)"
trap 'rm -f "$log"' EXIT

stale() {
  echo "::error::The NuGet packages and their lock files do not match ($1). In the repository root run:" \
    "dotnet restore --force-evaluate, then commit the packages.lock.json files."
  exit 1
}

status=0
dotnet restore --locked-mode 2>&1 | tee "$log" || status=$?
# The first advice in NuGet's own NU1004 is to switch the locked mode off. Any other error speaks for itself.
if grep -q 'error NU1004' "$log"; then stale "NU1004 above"; fi
[ "$status" -eq 0 ] || exit "$status"

# A project without a lock file is no error for NuGet: it takes what it finds and writes a new file.
missing="$(git ls-files --others -- '*packages.lock.json' | paste -s -d ' ')"
[ -z "$missing" ] || stale "not committed: $missing"
echo "ok   restored exactly the packages of the committed lock files"
