#!/usr/bin/env bash
# Is production there for a visitor? (docs/deploy/server-setup.md, "Tashqi kuzatuv".) Every alert of ours leaves from the
# API itself, so nobody would hear that the server, the tunnel or the API is down. This runs on another machine, the
# owner's home test server, every 5 minutes (deploy/systemd/preppa-uptime.timer): the API's /health/ready (Caddy, API,
# PostgreSQL) and the four sites, each over its public address.
#
# Usage: deploy/monitor/uptime-check.sh          one check. An address that failed twice in a row goes into a Telegram
#                                                message, one for everything that fell in the same run; its recovery too
#        deploy/monitor/uptime-check.sh --test   prints what every address answers and sends a test message
#
# Settings: ~/.config/preppa-uptime/env, mode 600 (PREPPA_UPTIME_ENV names another file):
#   BOT_TOKEN     a bot made for this only: the platform bot's token stays on the production server
#   CHAT_ID       the owner's Telegram id (Start pressed in that bot)
#   API_DOMAIN, APP_DOMAIN, ADMIN_DOMAIN, LANDING_DOMAIN   production's, as in the server's .env
# The token and the chat id are never printed, and no command line or environment has them: curl reads them from a pipe.
#
# State: ~/.local/state/preppa-uptime/targets. An outage counts as reported once Telegram took the message, else the next
# run sends it. An outage of this machine's own internet is therefore no news: nothing fails any more when it is back.
# Exit code: 0 checked (also when something is down), 1 the message was not sent, 2 wrong settings.
set -euo pipefail

env_file="${PREPPA_UPTIME_ENV:-$HOME/.config/preppa-uptime/env}"
state_dir="${XDG_STATE_HOME:-$HOME/.local/state}/preppa-uptime"
state="$state_dir/targets"
# Failures in a row that make an outage: one lost request is none.
limit=2

test=no
case "$#:${1:-}" in
  0:) ;;
  1:--test) test=yes ;;
  *) echo "usage: uptime-check.sh [--test]" >&2; exit 2 ;;
esac

refuse() { echo "uptime check: $*" >&2; exit 2; }

[ -r "$env_file" ] || refuse "$env_file is missing (docs/deploy/server-setup.md)"
[[ "$(stat -c %a "$env_file")" == ?00 ]] || refuse "$env_file has a bot token: chmod 600 it"

# A setting's value, without quotes and Windows line endings. Only builtins: a program would show it on its command line.
setting() {
  local line value=""
  while IFS= read -r line || [ -n "$line" ]; do
    if [[ "$line" == "$1="* ]]; then value="${line#*=}"; fi
  done <"$env_file"
  value="${value//[$' \t\r"\'']/}"
  printf '%s' "$value"
}
token="$(setting BOT_TOKEN)"
chat="$(setting CHAT_ID)"
[[ "$token" =~ ^[0-9]+:[A-Za-z0-9_-]{30,}$ ]] || refuse "BOT_TOKEN in $env_file is not a bot token"
[[ "$chat" =~ ^-?[0-9]+$ ]] || refuse "CHAT_ID in $env_file is not a number"

targets=()
for key in API_DOMAIN APP_DOMAIN ADMIN_DOMAIN LANDING_DOMAIN; do
  domain="$(setting "$key")"
  [[ "$domain" =~ ^[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+$ ]] || refuse "$key in $env_file is not a domain"
  case "$key" in
    API_DOMAIN) targets+=("$domain/health/ready" "$domain/health") ;;
    *) targets+=("$domain/") ;;
  esac
done

mkdir -p "$state_dir"
exec 9>"$state_dir/lock"
flock --nonblock 9 || { echo "another check is running"; exit 0; }
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

# --disable: a ~/.curlrc with "verbose" would print the token.
ask() { curl --disable --silent --proto '=https' --max-time 20 --output "$work/body" --write-out '%{http_code}' "$@"; }

# What is wrong with an address; nothing when it is fine. A redirect is wrong too: every one of these is a page.
problem() {
  local address="$1" code status=0
  code="$(ask "https://$address")" || status=$?
  if [ "$status" -eq 6 ]; then
    # The home router can keep a "no such domain" for hours (deploy/health.sh): ask the outside before believing it.
    status=0
    code="$(ask --doh-url https://1.1.1.1/dns-query "https://$address")" || status=$?
  fi
  if [ "$status" -ne 0 ]; then
    echo "javob yo'q (curl $status)"
  elif [ "$code" != 200 ]; then
    echo "$code"
  elif [[ "$address" == */health* ]] && [ "$(cat "$work/body")" != Healthy ]; then
    echo "kutilmagan javob"
  fi
}

# One message; fails unless Telegram took it.
send() {
  local code
  printf '%s' "$1" >"$work/text"
  code="$(printf '%s\n' \
    "url = \"https://api.telegram.org/bot$token/sendMessage\"" \
    "data-urlencode = \"chat_id=$chat\"" \
    "data-urlencode = \"text@$work/text\"" \
    'data-urlencode = "link_preview_options={\"is_disabled\":true}"' \
    | curl --disable --silent --proto '=https' --max-time 20 --output /dev/null --write-out '%{http_code}' --config -)" || true
  [ "$code" = 200 ] || { echo "the message was not sent: Telegram answered ${code:-nothing}" >&2; return 1; }
}

if [ "$test" = yes ]; then
  fine=0
  for address in "${targets[@]}"; do
    wrong="$(problem "$address")"
    if [ -z "$wrong" ]; then
      echo "ok   https://$address"
      fine=$((fine + 1))
    else
      echo "FAIL https://$address: $wrong"
    fi
  done
  send "Preppa kuzatuvi ulandi: ${#targets[@]} manzildan $fine tasi javob berdi. Production ishlamay qolsa shu yerga xabar keladi." || exit 1
  echo "test message sent"
  exit 0
fi

declare -A count told since
for address in "${targets[@]}"; do count[$address]=0 told[$address]=0 since[$address]=0; done
if [ -r "$state" ]; then
  while read -r address failed reported start; do
    # Only what this script wrote, about an address it still checks.
    if [ -n "${count[$address]:-}" ] && [[ "$failed:$reported:$start" =~ ^[0-9]{1,9}:[01]:[0-9]{1,12}$ ]]; then
      count[$address]=$failed told[$address]=$reported since[$address]=$start
    fi
  done <"$state"
fi

now="$(date +%s)"
fell=() rose=() down="" up=""
for address in "${targets[@]}"; do
  wrong="$(problem "$address")"
  if [ -n "$wrong" ]; then
    echo "https://$address: $wrong"
    [ "${count[$address]}" -gt 0 ] || since[$address]=$now
    count[$address]=$((count[$address] + 1))
    if [ "${told[$address]}" = 0 ] && [ "${count[$address]}" -ge "$limit" ]; then
      fell+=("$address")
      # Tashkent (a fixed +05:00).
      down+=$'\n'"• $address: $wrong, $(TZ=UZT-5 date -d "@${since[$address]}" +%H:%M) dan beri"
    fi
  elif [ "${told[$address]}" = 1 ]; then
    rose+=("$address")
    up+=$'\n'"• $address ($(((now - since[$address]) / 60)) daqiqa ishlamadi)"
  else
    count[$address]=0
  fi
done

unsent=0
if [ -n "$down$up" ]; then
  text="${down:+Preppa ishlamayapti:$down}${up:+${down:+$'\n\n'}Preppa yana ishlayapti:$up}"
  if send "$text"; then
    for address in "${fell[@]}"; do told[$address]=1; done
    for address in "${rose[@]}"; do count[$address]=0 told[$address]=0; done
  else
    unsent=1
  fi
fi

for address in "${targets[@]}"; do
  echo "$address ${count[$address]} ${told[$address]} ${since[$address]}"
done >"$state.new"
mv "$state.new" "$state"
exit "$unsent"
