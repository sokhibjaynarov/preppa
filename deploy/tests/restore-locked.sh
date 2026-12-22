#!/usr/bin/env bash
# .github/scripts/restore-locked.sh on throwaway copies of this repository's project files: as committed they restore, and
# so does a change made the way Dependabot makes it; a package changed without its lock file, or a project without one,
# fails and the message says what to run; a package with another content than the locked one fails without the advice to
# write new lock files, which would accept it. Needs the .NET SDK, no Docker. Usage: deploy/tests/restore-locked.sh
set -euo pipefail

repo="$(cd "$(dirname "$0")/../.." && pwd)"
work="$(mktemp -d)"
trap 'cd / && rm -rf "$work"' EXIT
export MSBUILDDISABLENODEREUSE=1 # a build process left behind would hold $work
failures=0

fresh() { # what a restore reads, in a repository of its own
  cd "$repo"
  rm -rf "$work/code" && mkdir "$work/code"
  git ls-files -z -- .gitignore .gitattributes global.json '*.slnx' '*.props' '*.targets' '*.csproj' '*packages.lock.json' \
    | tar --create --null --files-from=- | tar --extract --directory "$work/code"
  cd "$work/code"
  git init --quiet .
  commit
}
commit() {
  git add --all
  git -c user.name=test -c user.email=test@example.test commit --quiet --message change
}

new_package() { # one that src/Api has already: nothing to download
  sed -i 's|<PackageReference Include="AWSSDK.S3" />|&<PackageReference Include="Sentry.AspNetCore" />|' \
    src/Infrastructure/Preppa.Infrastructure.csproj
}

check() { # <name> <exit code> <text in the output> <advice or no advice>
  local status=0 advice='no advice'
  "$repo/.github/scripts/restore-locked.sh" >"$work/output" 2>&1 || status=$?
  if grep -q '^::error::.* run: dotnet restore --force-evaluate' "$work/output"; then advice=advice; fi
  if [ "$status" -eq "$2" ] && grep -qF "$3" "$work/output" && [ "$advice" = "$4" ] && git diff --quiet; then
    echo "ok   $1"
  else
    echo "FAIL $1 (exit $status, $advice; expected $2, $4, \"$3\" and no changed file)"
    { cat "$work/output" && git status --short; } | sed 's/^/     | /'
    failures=$((failures + 1))
  fi
}

fresh
check 'the committed lock files match the projects' 0 'ok   restored exactly' 'no advice'

sed -i 's|\(<PackageVersion Include="Telegram.Bot" Version="\)[^"]*|\11.0.0|' Directory.Packages.props
commit
check 'another version without its lock file' 1 'error NU1004' advice

# Dependabot restores the one project it changes; Directory.Build.targets adds the projects that reference it.
fresh
new_package
DEPENDABOT=true dotnet msbuild src/Infrastructure/Preppa.Infrastructure.csproj -t:Restore >/dev/null || true
commit
check 'a package changed by Dependabot' 0 'ok   restored exactly' 'no advice'

fresh
new_package
commit
check 'a new package without its lock file' 1 'error NU1004' advice

fresh
git rm --quiet tests/Domain.Tests/packages.lock.json
commit
check 'a project without a lock file' 1 'not committed: tests/Domain.Tests/packages.lock.json' advice

fresh
sed -i 's|"contentHash": "....|"contentHash": "AAAA|' tests/Domain.Tests/packages.lock.json
commit
check 'a package with another content' 1 'error NU1403' 'no advice'

[ "$failures" -eq 0 ] || { echo "$failures check(s) failed" >&2; exit 1; }
