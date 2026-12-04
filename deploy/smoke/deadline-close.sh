#!/usr/bin/env bash
# End-to-end check of the running Hangfire server (SPEC "Qabul mezonlari": the deadline is closed within a minute):
# seeds a cook with an open menu whose deadline is 10 seconds away and waits until the API's CloseDeadlines job has
# closed it (status closed), at most 90 seconds after the deadline.
#
#   deploy/smoke/deadline-close.sh <psql command...>
#
# The psql command reads SQL on stdin and prints unaligned tuples (-At), e.g.
#   docker compose exec -T postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -At'
#
# The cron fires at the start of every minute (the scheduler polls every 5 s). Real deadlines are on the minute
# (HH:mm), so they close within seconds; this one is not, so it may wait up to a minute more for the next run.
set -euo pipefail

if [ $# -lt 1 ]; then
  echo "usage: $0 <psql command...>" >&2
  exit 2
fi

telegram_id=$(( 9100000000 + RANDOM * 32768 + RANDOM ))
menu_id=$("$@" <<SQL | grep -E '^[0-9]+$' | head -n 1
WITH owner AS (
  INSERT INTO users (telegram_user_id, first_name, language) VALUES ($telegram_id, 'Smoke deadline', 'uz') RETURNING id
), cook AS (
  INSERT INTO cooks (owner_user_id, display_name, status, work_days, credit_allowed, credit_block)
  SELECT id, 'Smoke deadline cook', 'trial', '{1,2,3,4,5,6,7}', false, false FROM owner
  RETURNING id
)
INSERT INTO daily_menus (cook_id, date, deadline_at, status, close_failures)
SELECT id, (now() AT TIME ZONE 'Asia/Tashkent')::date, now() + interval '10 seconds', 'open', 0 FROM cook
RETURNING id;
SQL
)
if [ -z "$menu_id" ]; then
  echo "could not seed the menu" >&2
  exit 1
fi
echo "seeded open menu $menu_id, deadline in 10 s"

# 10 s to the deadline + 90 s for the job.
for _ in $(seq 1 50); do
  sleep 2
  row=$("$@" <<SQL
SELECT status || ' ' || coalesce(round(extract(epoch FROM closed_at - deadline_at))::text, '-')
FROM daily_menus WHERE id = $menu_id;
SQL
)
  read -r status delay <<<"$(echo "$row" | grep -E '^[a-z]+ ' | head -n 1)"
  if [ "$status" = "closed" ]; then
    echo "menu $menu_id closed by Hangfire ${delay} s after its deadline"
    exit 0
  fi
done

echo "menu $menu_id is still '$status' 90 s after its deadline: CloseDeadlines did not run" >&2
"$@" <<SQL >&2
SELECT status, deadline_at, closed_at, close_failures, last_close_error FROM daily_menus WHERE id = $menu_id;
SQL
exit 1
