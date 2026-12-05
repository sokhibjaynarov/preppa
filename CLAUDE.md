# Oshpazim — uy oshpazlari platformasi

Telegram-based ordering platform for home cooks who deliver lunch to shared addresses (offices, buildings) and homes.
The full spec is `docs/SPEC.md` (in Uzbek). Before each task, read the SPEC sections the task names.
The "Qabul mezonlari" section of the SPEC is the definition of done.
The landing page design is in `docs/landing.png`.

# Layout

- `src/Api` – ASP.NET Core: REST API, bot webhooks, Hangfire
- `src/Domain` – entities and rules (bonus, deadline, balance)
- `src/Infrastructure` – EF Core, Telegram client, Cloudflare R2
- `tests` – unit and integration tests
- `web/miniapp` – React + Vite: customer and cook modes (Telegram Mini App)
- `web/admin` – React 19 + Vite + Astryx: super-admin panel
- `web/landing` – Astro: landing page
- `deploy` – docker-compose.yml, Caddyfile

# Commands

Keep this section accurate: update it as soon as real commands exist.

Toolchain: .NET SDK 10.0.401+ (`global.json`), Node 24 LTS (`.nvmrc`), Docker Desktop.

- Backend build: `dotnet build` (solution `Oshpazim.slnx`, warnings are errors)
- Backend tests: `dotnet test` (xUnit v3 on Microsoft.Testing.Platform, enabled in `global.json`). `tests/Infrastructure.Tests` and `tests/Api.Tests` each start their own PostgreSQL container (Testcontainers), so Docker must be running
- One test: `dotnet test --project tests/<Api|Domain|Infrastructure>.Tests --filter "FullyQualifiedName~<TestName>"` (exit code 8 means no test matched: check the name)
- EF Core tools, first time: `dotnet tool restore` (dotnet-ef pinned in `dotnet-tools.json`)
- New migration: `dotnet ef migrations add <Name> --project src/Infrastructure --output-dir Persistence/Migrations`
- Apply migrations to the local database: `dotnet ef database update --project src/Infrastructure` (the API also applies them on startup when `Database:ApplyMigrationsOnStartup` is true: Development and docker-compose)
- Reset the local database (deletes all local data; use it when old rows break a migration, e.g. phones that are not E.164 under `ck_users_phone_e164`): stop whatever uses it (`docker compose -f deploy/docker-compose.yml stop api`, or the running `dotnet run`), then `dotnet ef database drop --force --project src/Infrastructure` and `dotnet ef database update --project src/Infrastructure`. Both target `localhost:5433` with the dev credentials, or `ConnectionStrings__Postgres` if set. There is no seed data yet: the migrations recreate the full schema
- Run API locally: start only the database (`docker compose -f deploy/docker-compose.yml up -d postgres`; if the full stack is up, first `docker compose -f deploy/docker-compose.yml stop api`, which holds port 8080), then `dotnet run --project src/Api` → http://localhost:8080. First time, set the platform bot token (user secrets; required, the API validates it on start): `dotnet user-secrets set "Telegram:PlatformBotToken" "<test bot token>" --project src/Api`
- A `deploy/.env` created from an older `deploy/.env.example` must get the new keys. Required (compose refuses to start the api without them, `:?` checks): `JWT_SIGNING_KEY`, `TELEGRAM_TOKEN_ENCRYPTION_KEY`, `TELEGRAM_PLATFORM_BOT_TOKEN`. Optional (default empty): `OWNER_TELEGRAM_ID`, `TELEGRAM_WEBHOOK_BASE_URL`, `MINIAPP_URL`, `ADMIN_URL` (owner-bot `/cook` links)
- New secret key (`JWT_SIGNING_KEY`, `TELEGRAM_TOKEN_ENCRYPTION_KEY`; production never reuses the dev values): `openssl rand -base64 32`
- Background jobs: Hangfire runs inside the API (`Jobs:Enabled`, `Jobs:RunServer`, both true by default; tables in the `hangfire` schema, created on start). Recurring: `close-deadlines`, `deadline-reminders` and `nightly-owner-report` (sends once `settings.nightly_report_time`, default 21:00 Tashkent, has come) every minute; `refresh-stats-view` and `webhook-health-check` every 5 minutes; `cleanup-expired-links` 23:00 UTC (04:00 Tashkent). Dashboard: `/api/admin/hangfire`, owner only (the admin panel's "Hangfire" item first calls `POST /api/admin/hangfire-session` for its cookie)
- Mini App: `npm --prefix web/miniapp run dev | build | test | lint`. `build` runs `scripts/bundle-size.mjs` on the Vite manifest: every JS file except the `map` chunk ≤ 250 KB gzip, the `map` chunk (MapLibre, `codeSplitting` group in `vite.config.ts`) ≤ 300 KB, and it fails when the map chunk is missing, lost MapLibre's license banner, or is reachable from the entry's static imports. The map style comes from the API (`Maps:StyleUrl`, compose `MAPS_STYLE_URL`, default OpenFreeMap liberty) via anonymous `GET /api/maps/config`
- Admin: `npm --prefix web/admin run dev | build | test | lint`. Dev proxies `/api` to http://localhost:8080. Sign-in needs `VITE_PLATFORM_BOT_USERNAME` (platform bot username without `@`, in `web/admin/.env.local`). Pages: dashboard, cooks list, cook card ("Umumiy", "Faollik"); react-router, TanStack Query, Recharts (lazy chunk)
- Admin Astryx CLI: `cd web/admin && npx astryx <cmd>` (component docs: `npx astryx component <Name>`)
- Landing: `npm --prefix web/landing run dev | build | test` (test: `node --test` units, then Playwright on `astro preview`; first time `npx --prefix web/landing playwright install chromium`). Build and test need `PUBLIC_PLATFORM_BOT_USERNAME` (the build fails without it); optional `PUBLIC_PRICE_MONTHLY`, `PUBLIC_CONTACT_PHONE`, `PUBLIC_CONTACT_TELEGRAM`, `PUBLIC_CF_ANALYTICS_TOKEN`, `PUBLIC_SITE_URL` (see `web/landing/.env.example`). OG image: `npm --prefix web/landing run og`
- Local stack, first time: `cp deploy/.env.example deploy/.env`, then fill `TELEGRAM_TOKEN_ENCRYPTION_KEY` and `JWT_SIGNING_KEY` (each `openssl rand -base64 32`) and `TELEGRAM_PLATFORM_BOT_TOKEN` (real bot token from BotFather); the example ships them blank on purpose and compose refuses to start until they are set
- Local stack: `docker compose -f deploy/docker-compose.yml up -d --build --wait`
- Only the database: `docker compose -f deploy/docker-compose.yml up -d postgres`
- Stack health: `curl -k https://localhost/health` (liveness), `curl -k https://localhost/health/ready` (PostgreSQL)
- Stop the stack: `docker compose -f deploy/docker-compose.yml down` (add `--volumes` to wipe the database; ask first)
- Webhook tunnel for local dev: `cloudflared tunnel --url http://localhost:8080`, then set the tunnel URL as `Telegram:WebhookBaseUrl` (user secrets for `dotnet run`, `TELEGRAM_WEBHOOK_BASE_URL` for compose). On startup the API registers the platform bot's webhook and turns on its bot management; the provisioning worker sets up each cook bot (profile, commands, Mini App button, webhook). `Telegram:MiniAppUrl` (`MINIAPP_URL`) is the Mini App tunnel URL
- Manual Telegram checks with an ordinary (not managed) bot, local database only: `dotnet run tools/dev-seed/seed-cook-bot.cs -- --bot-token <second test bot> [--env-file deploy/.env] [--phone-customer <phone>] [--webhook-url https://<api tunnel>] [--owner-telegram-id <id>]` registers a second BotFather bot as a cook's bot (with `--env-file` the token is encrypted with the compose key; without it, for `dotnet run --project src/Api`) and leaves it for the API to set up; `--webhook-url` sets its webhook at once. The platform bot cannot be a cook bot. Each run adds another phone customer. Afterwards: `deleteWebhook` on the bot
- CI: `.github/workflows/ci.yml` runs backend build/test, web lint/build/test, and a compose smoke test (includes `deploy/smoke/image-upload.sh`: a real photo upload through the running API container, and `deploy/smoke/deadline-close.sh`: the running Hangfire closes a menu whose deadline passed, within 90 s)
- Photo upload check against any running API: `deploy/smoke/image-upload.sh <api url> <JWT_SIGNING_KEY> <psql command…>` (seeds a cook; a JPEG gets 200 with R2 or 503 `images_unavailable` without, a text file 400)
- R2 dev bucket: `R2_*` keys in `deploy/.env` (all five, or none). `R2ImageStoreTests` reads them (or `R2__*` env) and is skipped without them
- Image conversion inside the built API image: `docker run --rm --entrypoint dotnet <image> Oshpazim.Api.dll check-images` (the Dockerfile runs it at build time); `check-images <file>` also prints peak memory

# Conventions

- Money is whole so'm in `bigint` / `long`. No floats, no fractional amounts.
- Store time as `timestamptz` (UTC). Compute business days and deadlines in Asia/Tashkent.
- Every cook-owned table has `cook_id`. An EF Core global query filter scopes every query to the cook in the JWT. Cross-tenant access returns 404.
- Deadlines, portion limits and bonuses are enforced on the server only. Client timers are display only.
- Portion limit is one atomic `UPDATE ... WHERE sold_count + @qty <= portion_limit`, never read-then-write.
- Order + items + sold_count are one transaction. Deadline close + bonus + ledger are one transaction.
- Order submit is idempotent via `client_request_id`.
- Bot tokens are AES-GCM encrypted at rest and never logged or returned by any API.
- One webhook per bot at `/tg/{botId}`, each with its own `secret_token`.
- UI text is Uzbek (Latin) and Russian via i18n files. Bot texts live in `message_templates`.
- Admin uses Astryx pinned to an exact version (no `^` or `~`). Mini App and landing do not use Astryx.
- Mini App styles with Tailwind CSS v4 utilities (pinned exactly). Colors only from the `@theme` tokens in `web/miniapp/src/index.css` (Telegram `--tg-theme-*`, plus `success`/`warning`); no hex colors or fixed white/black in components (`noHardcodedColors.test.ts`). Icons from `src/ui/Icon.tsx` (no emoji). Building blocks: `src/ui/ui.tsx`, `display.tsx`, `list.tsx`, `Chips.tsx`, `TabBar.tsx`.
- Images go to Cloudflare R2 as 800 px WebP. The database stores only the object key.

# Gotchas

- Mini App in dev: tunnel the Mini App's Vite port (`cloudflared tunnel --url http://localhost:5173`, or the port Vite prints) and set the tunnel URL with `?b=<botId>` as the bot's Mini App URL in BotFather. `web/miniapp/vite.config.ts` allows `.trycloudflare.com` hosts.
- New cook or customer API endpoints must be mapped under `RequireCookTenant()` / `RequireCustomerTenant()` (`src/Api/Auth/TenantEndpointExtensions.cs`), the only places a request sets its tenant. Admin/platform endpoints have no tenant and read cook tables with `IgnoreQueryFilters([TenantFilter.Name])`.
- The admin Telegram Login Widget works only on a domain set with BotFather `/setdomain` for the platform bot, not on `localhost`. In dev expose Vite with `cloudflared tunnel --url http://localhost:5173`, run `/setdomain` with the tunnel domain, and open the admin panel through it.
- Telegram `web_app` inline buttons do not work in groups. Group posts use url buttons (see SPEC "Telegram bot").
- Telegram.Bot 22.10.5.1 covers Bot API 10.5: Managed Bots (`GetManagedBotToken`, `Update.ManagedBot`), `SetMyProfilePhoto`, `SetMySettings`; no raw-HTTP wrapper. `GetMe` returns `BotFullInfo` (`CanManageBots`, `HasMainWebApp`). `managed_bot` comes both for a new bot and for a new token, with no flag telling which: a bot already in `cook_bots` means a token change.
- Every Bot API call goes through `BotGateway` (`src/Infrastructure/Telegram/Bots`): per-bot and per-chat queues, 429 retry, failures in `bot_errors`. Its `HttpClient` is `TelegramHttp`, never `IHttpClientFactory`: factory and Sentry HTTP logging record request URLs, and a Bot API URL contains the token. Log only bot id, chat id, method and error code.
- The Main Mini App cannot be enabled through the Bot API, only in BotFather (the bot's owner does it). The provisioning worker records `getMe.has_main_web_app` in `cook_bots.has_main_web_app`; without it a group post must use the two-click `t.me/<bot>?start=m_<menuId>` path (SPEC "Mini App").
- A webhook update runs in one transaction: the `telegram_updates` claim (`(bot_id, update_id)`), the handler's changes and the Bot API calls it queues. Handlers never call `sendMessage`/`leaveChat` directly: they queue them with `BotOutbox` (`outbox_messages`), which `OutboxSender` sends after the commit and retries. A handler failure (or a crash) rolls everything back and returns 500, so Telegram redelivers. In-memory effects (waking a worker, `BotClients.Invalidate`) go through `AfterCommit`. Handlers must not open their own transactions.
- Every operation on one cook bot (set-up, token refresh, profile change) takes `BotSetup.LockAsync` (a transaction-scoped advisory lock on the bot id) first; `cook_bots.xmin` is its concurrency token. Set-up state is per step in `cook_bot_setup_steps`; reopen steps with `BotSetup.OpenAsync`, never by clearing `profile_synced_at` alone.
- A managed bot is linked only through `bot_creation_requests` (the creator must hold an open request); never match a bot to a cook by its username. Groups link only through the cook's `g_<token>` (`GroupLinks`).
- Cook registration is a conversation in the platform bot (`cook_registrations`): name, own phone contact (`OwnContact`), district, photo. Bot profile text is checked against `BotProfileLimits` when it is entered.
- API tests: Bot API calls go to `ApiFactory.Telegram` (`tests/Shared/FakeTelegramApi.cs`). Only the shared fixture host runs the bot workers (`botWorkers: true`): a second host on the shared database would set up another test's bot or send another test's outbox. Script answers per bot (`Enqueue(botId, …)`, `On(botId, …)`); for the shared platform bot pass a `match` on the call. Messages leave through the outbox, so wait with `Outbox.MessagesAsync`/`Outbox.DrainedAsync` before asserting on them. Seed owners only in tests that check owner alerts: every owner gets every new-cook alert.
- `initData` must be validated with the token of the bot whose Mini App sent it. The bot id comes from the Mini App URL (`?b=<botId>`).
- Phone verification never trusts the Mini App `requestContact` callback (its signature is undocumented). `POST /api/customer/phone` only records a pending request (`phone_verification_requests`, 10 minutes); the phone counts as verified only when the bot webhook `/tg/{botId}` receives a private-chat contact message with `contact.user_id == from.id`. Onboarding (step 6) must verify the phone before creating the customer's `cook_customers` profile, or the cook's phone profile is skipped by the merge.
- No CORS: every frontend domain proxies `/api` to the API through Caddy (same origin). Frontends call relative `/api`; in dev Vite proxies it.
- Hangfire's shortest recurring interval is 1 minute, so UpdateMenuPosts is a `BackgroundService`.
- Personal data (names, phones) stays in PostgreSQL on the server in Uzbekistan. Only dish images and encrypted backups go to R2.
- Admin needs React 19 (Astryx peer dependency).
- Chrome ships no Uzbek ICU data (`Intl` with `uz` gives "M12 2" and English digit grouping); Node has it, so unit tests pass either way. Admin formats Uzbek dates with its own month names (`web/admin/src/format/format.ts`). Astryx has no Uzbek catalog: its own strings (field marks, counters, table/toast labels) come from `web/admin/src/i18n/astryxUz.ts` (Russian: Astryx's `ru-RU`, loaded only for a Russian panel).
- The Hangfire dashboard is an endpoint with `.AllowAnonymous()` (`MapOwnerHangfireDashboard`): the bearer fallback policy would refuse a browser page that carries only the dashboard cookie; the cookie filter is its only gate.
- Tenant isolation lives in `src/Infrastructure/Persistence/OshpazimDbContext.Tenancy.cs`. A context with no cook sees no cook-owned rows. Platform code (webhooks, login, jobs, admin) that must read across cooks calls `IgnoreQueryFilters([TenantFilter.Name])` explicitly.
- A request scope sets its tenant once: `CookTenant.SetCook` (cook panel, or an admin acting as the cook) or `CookTenant.SetCustomer` (the customer's own Mini App session). In a tenant scope a `cook_customers` row is created only by the customer's own session or together with a new phone customer, and its `user_id` never changes; only the platform's profile-merge process (no tenant) may change it.
- Every endpoint requires a valid JWT (authorization fallback policy). Anonymous endpoints (health, login, webhooks) opt out with `.AllowAnonymous()`. Policies `Customer`/`Cook` (Mini App token) and `Admin`/`Owner` (admin token) live in `src/Api/Auth/Policies.cs`.
- Sentry is on only when `Sentry__Dsn` is set (compose: `SENTRY_DSN` in `deploy/.env`). `SendDefaultPii` stays false: names and phones must not leave the server.
- Raw SQL bypasses the query filter: every raw SQL statement on a cook-owned table adds `cook_id = @cookId` itself.
- `users.phone` is E.164 (`ck_users_phone_e164`); normalize before storing or matching: `PhoneNumber.TryNormalize` for numbers people type (nine digits without `+`/`00` are Uzbek local), `PhoneNumber.TryNormalizeInternational` for Telegram's `phone_number` (always international, never gets 998).
- `v_cook_daily_stats` is a materialized view (migration `CookDailyStatsView`) over `orders` and `daily_menus`. A migration that changes a column it reads must drop and recreate the view.

- Customer endpoints (`src/Api/Customers`) take the profile from the session (`CustomerSession.ProfileAsync`), never from the request. In a customer session the tenant filter alone would show every customer of the cook, so `CustomerFilter` (`OshpazimDbContext.Tenancy.cs`) also narrows `cook_customers`, `orders`, `order_items`, `ledger_entries`, `payments` to the session user. `addresses` too: a customer sees only their own personal addresses. Only public aggregates (a shared address's order count) use `IgnoreQueryFilters([CustomerFilter.Name])`. A new `/api/customer` endpoint must get a probe in `CustomerIsolationTests` (the test fails until it does).
- Shared addresses reach a customer only through the signed group ref (`GroupRefs`, `<groupId>_<16 hex>`, HMAC from the JWT key) that the group post's button carries (`m_<menuId>_g_<ref>`), or as their own default; never list all of a cook's shared addresses to a customer. An order's address is checked by `OrderService` (own active personal, own default shared, or an active shared one linked to the signed group); anything else is 404 `address_not_found`. The phone is verified at every cook (`phone_verification_requests` for the session bot) before `POST /api/customer/profile`.
- The cook's own Mini App token has only the `cook` role (not a customer session). "Mijoz ko'rinishi" uses a separate token from `POST /api/auth/miniapp/preview` (`customer` role + `preview` claim); `RequireCustomerTenant()` refuses every non-GET request of it with 403 `cook_preview` (`CustomerPreviewTests` walks all writing customer endpoints). A phone contact merges phone profiles only at the cook whose bot received it (`CustomerProfileMerger.MergeAsync(..., cookId)`).
- Closing a menu goes only through `MenuCloser` (`src/Infrastructure/Menus`), for the deadline job and "Qabulni hozir yopish" alike: menu FOR UPDATE (SKIP LOCKED in the job), bonuses (`AddressBonuses`, Domain; shared addresses only), an `order_charge` per order with a total above 0 for every payment method, orders to "preparing", open → closed, and the summary queued in the same transaction. Unique indexes (`ix_ledger_entries_order_charge`, `ix_ledger_entries_order_payment`, `bonus_applications (rule_id, order_id)`) back up "once". After the close only the cook may add a late order (`PlaceOrderRequest.AllowClosedMenu`) or cancel (`CancelAsync(allowClosedMenu: true)`, +total `adjustment`); bonuses are never recomputed.
- "To'landi" goes only through `OrderPayments`: closed or delivered menus only; payment + `payment` ledger entry + `audit_log` (cook) per order, a paid order is skipped.
- Everything for the cook (deadline summary, late order, each new order, 30-minute state, `/today`, `/summary`) comes from the platform bot (`CookNotifications`); the cook's own bot talks to customers only.
- API tests run no Hangfire (`Jobs:Enabled=false` in `ApiFactory`): they call `CloseDeadlinesJob.RunOnceAsync([cookId])` / `DeadlineRemindersJob.RunOnceAsync([cookId])` for their own cook only; a run over every cook would close or remind other tests' menus.
- A cook's phone order or cancel on a menu past its deadline that the job has not closed yet closes it first (`DueMenus`, same close as the job), then runs as an after-close action. Customers get `deadline_passed`.
- Owner alerts go to every owner in the database, so a test that scripts failures on an owner's chat must match its own alert text, not just the chat. An outbox message with `FailureAlert` (the deadline summary) alerts the owners when it fails for good, once per event (`alert_key`, e.g. `summary:<menuId>`, unique per chat), however many of its parts fail.
- Minimal API binds any handler parameter type that has a `TryParse` method as a route/query value: a DI service must not have one (`GroupRefs.TryRead`).
- Rate limits: `RateLimits` (per JWT subject, in memory): `orders` 30/min on place/change/cancel (customer and cook), `location-requests` 5/min (each one is a bot message).
- Images: SkiaSharp, not ImageSharp (3.2+ needs a license key at build time). `ImageProcessor` decodes JPEG/PNG/WebP only, caps pixels from the header (baseline JPEG/WebP 100 MP decoded at reduced scale; PNG and progressive JPEG 40 MP, decoded at full size), applies EXIF orientation and drops all metadata; every conversion goes through `ImageGate` (2 at a time). The database stores only the R2 key; `ImageUrls` builds the public URL. Without R2 settings the API runs and uploads answer 503. API tests use `ApiFactory.Images` (in memory), never R2.
- Orders change only through `OrderService` (cook panel now, customer API in step 6): deadline on the server, one atomic portion UPDATE per line, menu FOR SHARE → order FOR UPDATE → menu items in id order. Closing a menu must take the menu FOR UPDATE first.
- A cook's status and menu publishing: an owner's edit (`PUT /api/admin/cooks/{id}`, extend trial) locks the cook row FOR UPDATE first; a publish (`PublishAsync`, `MenuPostSender.OpenScheduledAsync`) takes the cook FOR SHARE before the menu FOR UPDATE. Keep that order (cook, then menu), or a suspend and a publish deadlock. Platform totals count only working cooks (`CookMetrics.IsWorking`, `PlatformTotals`).
- A cook has one menu per day (`ix_daily_menus_cook_id_date`, cancelled excluded). Tashkent time is a fixed +05:00 (`TashkentTime`); API times are UTC instants, Mini App shows them in Tashkent.
- Menu posts: `MenuPostPublisher` (5 s + `MenuPostSignal`) sends pending posts and opens scheduled menus; `MenuPostUpdater` (`MenuPosts:UpdateInterval`, 30 s; 1 s in the shared test host) edits only changed text. Both are bot workers: only the shared test host runs them. A group post shows bonus progress only for shared addresses linked to that group (`group_addresses`): never another company's name, never a personal address.
- `FakeTelegramApi.FileContent` is a real 1200×900 JPEG: the bot's photo step copies it to R2 and sets the bot photo from there.
- Admin and owner-bot numbers come only from `PlatformStats` (`src/Api/Admin`) over `v_cook_daily_stats` with the `CookMetrics` formulas (`src/Domain/Analytics`): panel, `/stats`, `/cook` and the nightly report never compute a metric of their own. The view lags up to 5 minutes; a reader that must be current calls `PlatformStats.RefreshAsync` first (outside a transaction). `bot_errors` has the tenant filter: platform reads use `IgnoreQueryFilters([TenantFilter.Name])`.
- Admin writes are owner only (`Policies.Owner`) with an `audit_log` row (before/after); support reads everything with phones through `PhoneMask` and never searches by phone. Admin validation errors are `ValidationProblem`s, not `CookProblems` codes (those need Mini App texts).
- Owner commands (`OwnerBot`) answer only `admin_users`; anyone else's `/stats` … falls through to registration like any text. An owner alert that may repeat goes through `AlertThrottles.TryTakeAsync` (`alert_throttles`, inside the alert's transaction); a once-ever alert uses `alert_key`.
- `cooks.last_active_at` is written by `RequireCookTenant()` (`CookActivityTracker`, at most once per 5 minutes per cook): do not write it elsewhere.
- API tests: the shared host relaxes `BotRateLimits` (500 per bot, 50 per private chat a second); the real pace is tested in `BotGatewayTests`. Owners with a Telegram id get every test's owner alerts: admin API tests use `StatsSeed.SilentAdminAsync` (no Telegram id); owner-bot tests that need a Telegram owner remove it when done, and jobs that broadcast take an owner list for tests (`NightlyOwnerReportJob`, `WebhookHealthCheckJob` `RunOnceAsync(..., onlyOwnerTelegramIds)`). A command reply is picked by its text, never "the last message".

- Addresses (step 9): one `addresses` table, `kind` shared (the cook's; groups, bonuses, contact, own fee) or personal (a customer's, `cook_customer_id`; fee `cooks.default_delivery_fee`, no bonus). A shared address always has a point (DB check); only a personal address the cook typed for a phone customer may lack one (then `address_text` is required). Addresses are never deleted (`active = false`).
- Orders read their address from `orders.address_snapshot` (summary, packing/delivery lists, history, bot texts); `orders.address_id` is only for grouping and bonuses. Never join the live address for display.
- Personal address text and points never reach support/owner: no admin API field, owner-bot shows only a count (`AdminPersonalAddressPrivacyTests`), never in logs or `events`. A personal address DTO is built only by `AddressView.ForCook`.
- MapLibre is imported only dynamically from `web/miniapp/src/map/loadMap.ts` (`lazyMap.test.tsx`, bundle check). Never use `tile.openstreetmap.org` (`noOsmTileServer.test.ts`); the attribution control stays `compact: false`. Without WebGL or a loaded map in 10 s, `LocationFallback` takes the point through the session bot (`location_requests`, `/api/{customer,cook}/location-request`).
- No "ofis"/"офис"/"office" in Mini App or admin i18n (`noOfficeWord.test.ts`) or in `message_templates` (`MessageTemplateWordingTests`).
- Every `/api/cook/*` route needs a probe in `CookIsolationTests` (meta test fails otherwise), like `CustomerIsolationTests` for `/api/customer`.

# Working style

- Work on one step of SPEC "Qurish tartibi" at a time. Show a plan first and wait for approval.
- Before planning a step, put every SPEC requirement and "Qabul mezonlari" item that belongs to the step into the plan as a checklist. Read every SPEC section the step touches, not only "Telegram bot"-style headline sections (e.g. "Oshpaz paneli" also describes registration). Every item moved to a later step is listed in the plan with its target step and written into SPEC too (the criterion or requirement gets a "(N-qadam)" mark).
- For every acceptance criterion a step touches, write a test. Report the command you ran and its output.
- Ask before running destructive database commands or touching secrets in `.env`.
- Ongoing context (decisions, open questions, next steps, open PRs) lives in `docs/HANDOFF.md`. Read it at the start of a session and keep it current.

# Git and PR flow

- The repo is the private GitHub repo `sokhibjaynarov/oshpazim` (remote `origin`, default branch `master`). Never commit or push to `master` directly.
- Each step: a `step-N-<name>` branch off `master`, pushed, a PR to `master`. Watch `gh pr checks <n>` and report the result.
- Merge only when the user says so ("merge qil"), after green CI (including the compose smoke test) and the user's own manual Telegram/iPhone test. Merge with a merge commit (`gh pr merge <n> --merge`), not squash or rebase.
- Before the first push of new history, scan it for secrets (bot tokens, R2 keys, `deploy/.env`).
- Dependabot (NuGet and npm; Astryx ignored) reads `.github/dependabot.yml` from `master`. Its PRs are merged only on the user's decision.
