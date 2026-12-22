#!/usr/bin/env bash
# deploy/monitor/uptime-check.sh with a stand-in curl: two failures in a row are one Telegram message (everything that
# fell together in one), a recovery one more; a message Telegram did not take is sent by the next run; the bot token and
# the chat id are in no output, no command line, no child's environment and no state file. No Docker, no network.
# Usage: deploy/tests/uptime-check.sh
set -euo pipefail

repo="$(cd "$(dirname "$0")/../.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
token="123456789:AAE-stand-in_token_0123456789abcdefgh"
chat=987654321
failures=0

# The stand-in: logs its arguments and environment. A site answers 200 unless $STUB_DOWN (503) or $STUB_SILENT (no
# answer) matches its address, or $STUB_LOOKUP (the name is not found) without DNS over HTTPS. A call that reads its
# settings from a pipe is Telegram's: the text goes to $work/messages when $STUB_TELEGRAM (200) is the answer.
mkdir "$work/bin"
cat >"$work/bin/curl" <<'STUB'
#!/usr/bin/env bash
printf '%s\n' "$*" >>"$STUB_WORK/args"
env >>"$STUB_WORK/environment"
output=/dev/null
arguments=("$@")
for i in "${!arguments[@]}"; do [ "${arguments[$i]}" != --output ] || output="${arguments[$((i + 1))]}"; done
if [[ "$*" == *"--config -"* ]]; then
  settings="$(cat)"
  printf '%s\n' "$settings" >>"$STUB_WORK/telegram"
  answer="${STUB_TELEGRAM:-200}"
  if [ "$answer" = 200 ]; then
    { cat "$(sed -n 's/^data-urlencode = "text@\(.*\)"$/\1/p' <<<"$settings")"; echo; echo "=="; } >>"$STUB_WORK/messages"
  fi
  printf '%s' "$answer"
  [ "$answer" != 000 ] || exit 7
  exit 0
fi
address="${arguments[-1]}"
if [ -n "${STUB_LOOKUP:-}" ] && [[ "$address" =~ $STUB_LOOKUP && "$*" != *--doh-url* ]]; then printf 000; exit 6; fi
if [ -n "${STUB_SILENT:-}" ] && [[ "$address" =~ $STUB_SILENT ]]; then printf 000; exit 28; fi
if [ -n "${STUB_DOWN:-}" ] && [[ "$address" =~ $STUB_DOWN ]]; then echo "error" >"$output"; printf 503; exit 0; fi
[[ "$address" == */health* ]] && echo "${STUB_HEALTH:-Healthy}" >"$output" || echo "<!doctype html>" >"$output"
printf 200
STUB
chmod 755 "$work/bin/curl"

fresh() { # a machine that has not checked yet
  rm -rf "$work/state" "$work/args" "$work/environment" "$work/telegram" "$work/messages"
  printf 'BOT_TOKEN=%s\nCHAT_ID=%s\nAPI_DOMAIN=api.example.test\nAPP_DOMAIN=app.example.test\nADMIN_DOMAIN=admin.example.test\nLANDING_DOMAIN=example.test\n' \
    "$token" "$chat" >"$work/env"
  chmod 600 "$work/env"
}
run() { # <arguments…>: one check; its exit code in $status, its output in $work/output (and in $work/every-output)
  status=0
  STUB_WORK="$work" PATH="$work/bin:$PATH" PREPPA_UPTIME_ENV="$work/env" XDG_STATE_HOME="$work/state" \
    "$repo/deploy/monitor/uptime-check.sh" "$@" >"$work/output" 2>&1 || status=$?
  cat "$work/output" >>"$work/every-output"
}
messages() { grep -c '^==$' "$work/messages" 2>/dev/null || true; }
told() { grep -qF -- "$1" "$work/messages"; }
check() {
  if eval "$2"; then
    echo "ok   $1"
  else
    echo "FAIL $1 (exit $status)"
    sed 's/^/     | /' "$work/output" "$work/messages" 2>/dev/null || true
    failures=$((failures + 1))
  fi
}
all='example\.test'

fresh
run
check "everything answers: no message" '[ "$status" -eq 0 ] && [ -z "$(messages)" ] && [ ! -s "$work/output" ]'
check "it asks /health/ready and the four sites" \
  '[ "$(grep -o "https://[^ ]*example[^ ]*" "$work/args" | sort | tr "\n" " ")" = "https://admin.example.test/ https://api.example.test/health https://api.example.test/health/ready https://app.example.test/ https://example.test/ " ]'

STUB_DOWN=health/ready run
check "one failure: no message yet" '[ "$status" -eq 0 ] && [ -z "$(messages)" ]'
STUB_DOWN=health/ready run
check "the second in a row: one message with the address and the answer" \
  '[ "$status" -eq 0 ] && [ "$(messages)" = 1 ] && told "api.example.test/health/ready: 503" && ! told "app.example.test"'
STUB_DOWN=health/ready run
STUB_DOWN=health/ready run
check "still down: nothing more" '[ "$(messages)" = 1 ]'
STUB_DOWN='health/ready|admin' run
STUB_DOWN='health/ready|admin' run
check "another one falls: a message about that one" '[ "$(messages)" = 2 ] && told "admin.example.test/: 503"'
run
check "both answer again: one message" '[ "$status" -eq 0 ] && [ "$(messages)" = 3 ] && [ "$(sed -n "/yana ishlayapti/,\$p" "$work/messages" | grep -c "example.test")" = 2 ]'
run
check "then silence" '[ "$(messages)" = 3 ]'

fresh
STUB_DOWN="$all" run
run
STUB_DOWN="$all" run
check "two failures with an answer between them: no message" '[ -z "$(messages)" ]'
STUB_SILENT="$all" run
check "everything down: one message, five lines" '[ "$(messages)" = 1 ] && [ "$(grep -c "example.test" "$work/messages")" = 5 ]'
sed -i -E "s/ [0-9]+$/ $(($(date +%s) - 3000))/" "$work/state/preppa-uptime/targets"
run
check "the recovery says how long it was" '[ "$(messages)" = 2 ] && told "50 daqiqa"'

fresh
STUB_HEALTH="<html>a page of somebody else</html>" run
STUB_HEALTH="<html>a page of somebody else</html>" run
check "200 that is not our health answer is a failure" '[ "$(messages)" = 1 ] && told "api.example.test/health/ready"'

fresh
STUB_LOOKUP="$all" run
STUB_LOOKUP="$all" run
check "a resolver that does not know the names: they are looked up over HTTPS first" '[ "$status" -eq 0 ] && [ -z "$(messages)" ]'

fresh
STUB_DOWN="$all" run
STUB_DOWN="$all" STUB_TELEGRAM=000 run
check "Telegram out of reach: the run fails" '[ "$status" -eq 1 ] && [ -z "$(messages)" ]'
STUB_DOWN="$all" run
check "and the next one sends the message" '[ "$status" -eq 0 ] && [ "$(messages)" = 1 ]'
STUB_TELEGRAM=000 run
STUB_TELEGRAM=000 run
check "the recovery too waits for Telegram" '[ "$status" -eq 1 ] && [ "$(messages)" = 1 ]'
run
check "and is sent once" '[ "$status" -eq 0 ] && [ "$(messages)" = 2 ]'

fresh
STUB_DOWN="$all" run
STUB_DOWN="$all" STUB_TELEGRAM=000 run
run
check "an outage of this machine's own internet is no news afterwards" '[ "$status" -eq 0 ] && [ -z "$(messages)" ]'

fresh
STUB_DOWN=admin run --test
check "--test shows every address and sends a message" \
  '[ "$status" -eq 0 ] && [ "$(messages)" = 1 ] && grep -q "^ok .*https://example.test/$" "$work/output" && grep -q "^FAIL .*https://admin.example.test/: 503" "$work/output"'
check "and remembers nothing" '[ ! -e "$work/state/preppa-uptime/targets" ]'
STUB_TELEGRAM=401 run --test
check "--test says when Telegram refuses" '[ "$status" -eq 1 ] && grep -q "401" "$work/output"'

# A file saved on Windows, with quotes.
fresh
sed -i -E 's/=(.*)$/="\1"\r/' "$work/env"
STUB_DOWN="$all" run
STUB_DOWN="$all" run
check "quotes and Windows line endings in the settings" \
  '[ "$(messages)" = 1 ] && grep -qF "/bot$token/sendMessage\"" "$work/telegram" && grep -qxF "data-urlencode = \"chat_id=$chat\"" "$work/telegram"'

for broken in BOT_TOKEN= "BOT_TOKEN=not-a-token" CHAT_ID= "CHAT_ID=@me" API_DOMAIN= "APP_DOMAIN=https://app.example.test" LANDING_DOMAIN=; do
  fresh
  sed -i "s|^${broken%%=*}=.*|$broken|" "$work/env"
  run
  check "refused: $broken" '[ "$status" -eq 2 ] && [ ! -e "$work/args" ] && grep -q "${broken%%=*}" "$work/output"'
done
fresh
chmod 644 "$work/env"
run
check "refused: settings other users of the machine can read" '[ "$status" -eq 2 ] && [ ! -e "$work/args" ]'
rm "$work/env"
run
check "refused: no settings" '[ "$status" -eq 2 ]'

fresh
STUB_DOWN="$all" run
STUB_DOWN="$all" run
STUB_TELEGRAM=401 run
check "the token and the chat id: in no output, argument, environment or state" \
  '[ -s "$work/telegram" ] && ! grep -rqF -e "${token#*:}" -e "$chat" "$work/every-output" "$work/args" "$work/environment" "$work/state"'

[ "$failures" -eq 0 ] || { echo "$failures failed" >&2; exit 1; }
echo "uptime check ok"
