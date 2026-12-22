#!/usr/bin/env bash
# Looks for secrets in the pushed commits: bot tokens, the keys and passwords of deploy/.env, private keys. Rules and
# the repository's own example and test values: .github/gitleaks.toml. Prints where a secret is, never the secret.
# Usage, in the repository: .github/scripts/secret-scan.sh <before> <after>   (both ends of a push or a pull request)
# Exit 0: none. 1: found. 2: the commits could not be scanned.
set -euo pipefail

# A release can be changed after it is published, so the archive's checksum is pinned with the version. To update both:
# the linux_x64 line of gitleaks_<version>_checksums.txt in the new release.
version=8.30.1
sha256=551f6fc83ea457d62a0d98237cbad105af8d557003051f41f3e7ca7b3f2470eb

before="${1:?usage: secret-scan.sh <before> <after>}"
after="${2:?usage: secret-scan.sh <before> <after>}"
config="$(cd "$(dirname "$0")/.." && pwd)/gitleaks.toml"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

stop() {
  echo "::error::Secret scan: $*"
  exit 2
}

[ "$(git rev-parse --is-shallow-repository)" = false ] || stop "the history is missing (actions/checkout needs fetch-depth: 0)"
# A new branch has no earlier end (zeros), and after a force push it may be gone: then everything up to the new end.
commits="$after"
if git cat-file -e "$before^{commit}" 2>/dev/null; then commits="$before..$after"; fi

archive="gitleaks_${version}_linux_x64.tar.gz"
curl --fail --silent --show-error --location --retry 5 --retry-all-errors --max-time 60 --output "$work/$archive" \
  "https://github.com/gitleaks/gitleaks/releases/download/v$version/$archive" || stop "gitleaks was not downloaded"
echo "$sha256  $work/$archive" | sha256sum --check --quiet || stop "gitleaks has another checksum"
tar -xzf "$work/$archive" -C "$work" gitleaks

# --diff-merges: git shows no changes for a merge commit by default. --ignore-gitleaks-allow: a comment beside a value
# does not excuse it, only gitleaks.toml does.
status=0
"$work/gitleaks" git --config "$config" --ignore-gitleaks-allow --redact \
  --log-opts="--diff-merges=first-parent $commits" --report-format json --report-path "$work/report.json" \
  --exit-code 3 --no-banner --no-color . >"$work/log" 2>&1 || status=$?

if [ "$status" -eq 3 ]; then
  jq -r '.[] | "  \(.File | @json):\(.StartLine)  \(.RuleID)  in commit \(.Commit[0:12])"' "$work/report.json" | sort -u
  echo "::error::Secret scan: the pushed commits contain a secret (the places are above). Replace it with a new one" \
    "first: others may have it already. A test value: see .github/gitleaks.toml."
  exit 1
fi
# gitleaks says "no leaks found" and exits with 0 also when git could not read the commits, or only some of them.
if [ "$status" -ne 0 ] || grep -q ' ERR ' "$work/log"; then
  cat "$work/log"
  stop "gitleaks did not read every commit"
fi
echo "ok   no secrets in $(git rev-list --count "$commits") commit(s) ($commits)"
