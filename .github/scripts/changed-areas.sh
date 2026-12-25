#!/usr/bin/env bash
# What a pull request has to run of the two long parts of ci.yml, by the files it changes. Prints, for $GITHUB_OUTPUT:
#   backend=full|repository    repository: only tests/Domain.Tests, which has the guards that read the whole repository
#   miniapp_e2e=yes|no         the Playwright tests of the built Mini App (its API is mocked)
# Everything else always runs, and so does everything on a push to staging and master. A path that is not named below
# runs both. deploy/tests/changed-areas.sh tests this file.
# Usage, on the merge commit of a pull request (fetch-depth: 2 or more): .github/scripts/changed-areas.sh
#        or with the paths on standard input:                            .github/scripts/changed-areas.sh --paths
set -euo pipefail

if [ "${1:-}" = --paths ]; then
  paths="$(cat)"
else
  git rev-parse --quiet --verify 'HEAD^2' >/dev/null \
    || { echo "changed-areas.sh: HEAD is not the merge commit of a pull request" >&2; exit 1; }
  # --no-renames: a moved file counts at both its places.
  paths="$(git diff --name-only --no-renames 'HEAD^1' HEAD)"
fi

backend=repository
miniapp_e2e=no
[ -n "$paths" ] || { backend=full; miniapp_e2e=yes; }

while IFS= read -r path; do
  case "$path" in
    '' | CLAUDE.md | */CLAUDE.md | docs/*) ;;
    # The API's tests look up its codes in the apps' texts (ErrorCodeTranslationsTests, NamedAuditActions).
    web/miniapp/src/i18n/*) backend=full miniapp_e2e=yes ;;
    web/admin/src/i18n/*) backend=full ;;
    web/miniapp/* | web/scripts/*) miniapp_e2e=yes ;;
    web/admin/* | web/landing/*) ;;
    web/contract/*) backend=full ;; # ApiContractTests
    deploy/tests/restore-locked.sh) backend=full ;; # a step of the backend job
    deploy/*) ;; # the compose job
    src/* | tests/* | tools/* | Preppa.slnx | Directory.*.props | Directory.*.targets | global.json | dotnet-tools.json)
      backend=full ;;
    *) backend=full miniapp_e2e=yes ;;
  esac
done <<<"$paths"

echo "backend=$backend"
echo "miniapp_e2e=$miniapp_e2e"
