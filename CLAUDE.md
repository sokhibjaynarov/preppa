# Preppa — uy oshpazlari platformasi

Telegram-based ordering platform for home cooks who deliver lunch to shared addresses (offices, buildings) and homes.
The full spec is `docs/SPEC.md` (in Uzbek). Before each task, read the SPEC sections the task names.
The "Qabul mezonlari" section of the SPEC is the definition of done.
The landing page design is in `docs/landing.png`.

# Layout

- `src/Api` – ASP.NET Core: REST API, bot webhooks, Hangfire
- `src/Domain` – entities and rules (delivery quote, deadline, balance)
- `src/Infrastructure` – EF Core, Telegram client, Cloudflare R2
- `tests` – unit and integration tests
- `web/miniapp` – React + Vite: customer and cook modes (Telegram Mini App)
- `web/admin` – React 19 + Vite + Astryx: super-admin panel
- `web/landing` – Astro: landing page
- `deploy` – docker-compose.yml, Caddyfile

# Rules by folder

Each folder's own `CLAUDE.md` holds its commands, conventions and gotchas. Before a change, read the file of every folder it reaches (an order change on a screen: `src/` and `web/miniapp/`), also when you did not open a file there yet.

- `src/CLAUDE.md`: requests and tenants, jobs, menus, sets, delivery, images
- `src/Infrastructure/Orders/CLAUDE.md`: orders, payments, receipts, the ledger, reports (also for the endpoints that write them)
- `src/Infrastructure/Persistence/CLAUDE.md`: database and migrations
- `src/Api/Auth/CLAUDE.md`: sign-in, limits, errors from browsers, acting as the cook, who sees addresses and phones
- `src/Api/Telegram/CLAUDE.md`: bots, webhook, outbox, posts, bot texts and languages, registration (also for `src/Infrastructure/Telegram`)
- `src/Api/Admin/CLAUDE.md`: admin API, audit, settings, broadcasts, handover, owner bot
- `src/Api/Billing/CLAUDE.md`: invoices, paying them through apps (WLCM)
- `src/Api/Courier/CLAUDE.md`: the courier's link and cash
- `tests/CLAUDE.md`: how the backend tests work together on one database
- `web/CLAUDE.md`: what the web apps share; `web/miniapp/CLAUDE.md`, `web/admin/CLAUDE.md`, `web/landing/CLAUDE.md`: each app
- `deploy/CLAUDE.md`: local stack, `.env`, production, test server, CI, backups

A new rule goes into the file of the folder it is about; this file keeps only what every folder needs. Update a command as soon as it changes.

# Commands

Toolchain: .NET SDK 10.0.401+ (`global.json`), Node 24 LTS (`.nvmrc`), Docker Desktop.

- Backend build: `dotnet build` (solution `Preppa.slnx`, warnings are errors)
- Backend tests: `dotnet test` (xUnit v3 on Microsoft.Testing.Platform, enabled in `global.json`). `tests/Infrastructure.Tests` and `tests/Api.Tests` each start their own PostgreSQL container (Testcontainers), so Docker must be running
- One test: `dotnet test --project tests/<Api|Domain|Infrastructure>.Tests --filter "FullyQualifiedName~<TestName>"` (exit code 8 means no test matched: check the name)
- After a NuGet package was added, updated or removed (`Directory.Packages.props`, a `.csproj`): `dotnet restore --force-evaluate`, and commit the `packages.lock.json` files with the change (details: `src/CLAUDE.md`)
- Web apps: `npm --prefix web/<miniapp|admin> run dev | build | test | lint`, `npm --prefix web/landing run dev | build | test`
- Only the database: `docker compose -f deploy/docker-compose.yml up -d postgres`
- API contract: `web/contract/openapi.json` and `web/{miniapp,admin}/src/api/contract.generated.ts` are written by commands, never by hand. After a C# request or response record changed: 1. `PREPPA_WRITE_CONTRACT=1 dotnet test --project tests/Api.Tests --filter "FullyQualifiedName~ApiContractTests"` (PowerShell: `$env:PREPPA_WRITE_CONTRACT=1; dotnet test …; Remove-Item Env:PREPPA_WRITE_CONTRACT`; on CI nothing is written); 2. `npm --prefix web/miniapp run contract` and `npm --prefix web/admin run contract`; 3. `npm run build` in both: it names each hand-written type that does not fit. A merge conflict in one of the three files: write them again
- API: `dotnet run --project src/Api` → http://localhost:8080 (first time: `src/CLAUDE.md`)
- Everything in Docker: `docker compose -f deploy/docker-compose.yml up -d --build --wait` (first time: `deploy/CLAUDE.md`)
- Stack health: `curl -k https://localhost/health` (liveness), `curl -k https://localhost/health/ready` (PostgreSQL)
- Stop the stack: `docker compose -f deploy/docker-compose.yml down` (add `--volumes` to wipe the database; ask first)

# Conventions

- The platform is Preppa (owner 2026-12-15; logo and rules in `docs/brand/preppa/logo/`). Its former name must not come back in any tracked file or path: `FormerBrandNameTests` (Domain.Tests) runs `git grep` and allows it only there, in the landing e2e and in `docs/handoff/2026-12.md`.
- Migrations are backward compatible (BOSHLASH-2 §2, binding since the first cooks): production applies them with `migrate` while the previous release still serves, and a rollback runs the previous release on the new schema. Dropping or renaming a column (or table) takes two deploys: first stop using it, then remove it. A new NOT NULL column gets a default.
- Money is whole so'm in `bigint` / `long`. No floats, no fractional amounts.
- Store time as `timestamptz` (UTC). Compute business days and deadlines in Asia/Tashkent.
- Deadlines, portion limits and delivery fees are enforced on the server only. Client timers are display only.
- There is no credit ("nasiya", owner 2026-12-07) and no customer credit (owner, 2026-12-05): payment methods are cash and card only. User-facing texts say "to'lanmagan", never "qarz"/"nasiya"/"долг" (`noDebtWord.test.ts`, `MessageTemplateWordingTests`); internal names (`CustomerDebt`, `/debt`, `payment_exceeds_debt`) stay. The money rules are in `src/Infrastructure/Orders/CLAUDE.md`.
- UI text is Uzbek (Latin), Russian and English (step 18) via i18n files. Bot texts live in `message_templates` (every shared key has uz, ru and en; `DefaultTemplates` holds all three). A Russian or English value equal to the Uzbek one is allowed only through the allow-list (`web/miniapp/src/i18n/i18n.test.ts`, `web/admin/src/i18n/{ruTranslated,enTranslated}.test.ts`, `DefaultTemplatesTests`); English has no Cyrillic and never says debt/credit/loan/owe or office. Components never hardcode `so'm`/`сум`/`UZS` (`noHardcodedCurrency.test.ts` in both apps; the Mini App uses the `sum` key). English money is `72,000 UZS` (comma grouping); bot amounts go through `DeadlineSummary.Format(amount, language)`, so a text built before its recipient is known takes `Func<Language, values>` (`PlatformAlerts.NotifyOwnersOnceAsync`, `CookMessenger.NotifyAsync`).
- No "ofis"/"офис"/"office" in Mini App or admin i18n (`noOfficeWord.test.ts`) or in `message_templates` (`MessageTemplateWordingTests`).
- Bot tokens are AES-GCM encrypted at rest and never logged or returned by any API.
- Personal data (names, phones) stays in PostgreSQL on the server in Uzbekistan. Only dish images and encrypted data go to R2: the encrypted backups and, the one exception (owner, 2026-12-07), card payment receipts (step 16), AES-256-GCM encrypted on the server before upload into their own private bucket (`Receipts:Bucket`, never the public images bucket), served only decrypted through the API.
- Images go to Cloudflare R2 as 800 px WebP. The database stores only the object key.
- No CORS: every frontend domain proxies `/api` to the API through Caddy (same origin). Frontends call relative `/api`; in dev Vite proxies it.

# Working style

- Work on one step of SPEC "Qurish tartibi" at a time. Show a plan first and wait for approval.
- Before planning a step, put every SPEC requirement and "Qabul mezonlari" item that belongs to the step into the plan as a checklist. Read every SPEC section the step touches, not only "Telegram bot"-style headline sections (e.g. "Oshpaz paneli" also describes registration). Every item moved to a later step is listed in the plan with its target step and written into SPEC too (the criterion or requirement gets a "(N-qadam)" mark).
- For every acceptance criterion a step touches, write a test. Report the command you ran and its output.
- SPEC's acceptance criteria say what is proven: a criterion is ticked (`- [x]`) only when its tests are named in `docs/acceptance-criteria.json` (`SpecCriteriaTests`); one that also needs a person stays `- [ ]` with "qo'lda: …" until the owner has checked it.
- Ask before running destructive database commands or touching secrets in `.env`.
- Ongoing context (decisions, open questions, next steps, open PRs) lives in `docs/HANDOFF.md`. Read it at the start of a session and keep it current: finished work moves to `docs/handoff/<year>-<month>.md`.

# Git and PR flow

- The repo is the private GitHub repo `sokhibjaynarov/preppa` (remote `origin`, default branch `master`). Never commit or push to `master` or `staging` directly.
- Branches (owner 2026-12-13): `staging` = the test server (deploys itself after a green push), `master` = production (CI builds the images; the owner deploys with the "Deploy production" button). Each step: a `step-N-<name>` branch off `staging`, pushed, a PR to `staging`. Watch `gh pr checks <n>` and report the result. A release is a PR `staging` → `master`, opened only when the user asks.
- Actions minutes (GitHub Free, 2000 a month): a change costs about PR ~10–18 (by the files it changes, `.github/scripts/changed-areas.sh`) + `staging` push ~18 + its share of the release PR ~24 and `master` push ~31.
- Merge only when the user says so ("merge qil"), after green CI (including the compose smoke test) and the user's own manual Telegram/iPhone test. Merge with a merge commit, not squash or rebase, and delete the step's branch in the same command: `gh pr merge <n> --merge --delete-branch`. Never switch on GitHub's "Automatically delete head branches": a release PR's head is `staging`, and it would be deleted.
- Before the first push of new history, scan it for secrets (bot tokens, R2 keys, `deploy/.env`). CI scans every push first (`.github/scripts/secret-scan.sh <before> <after>`), but by then the push is out.
- Every Action is pinned to a commit with its version in a comment (`uses: owner/repo@<40 hex> # v1.2.3`), and a workflow starts with `contents: read`; a job that needs more asks for it itself (`deploy/tests/workflows.sh`).
- Dependabot (NuGet, npm, Actions, the images of the Dockerfiles and compose files; ignored: Astryx, majors of .NET, Node and PostgreSQL; packages weekly, the rest monthly) reads `.github/dependabot.yml` from `master` and opens its PRs against `staging`. Its NuGet pull requests carry every lock file because `Directory.Build.targets` restores the whole solution in its runs (`DEPENDABOT=true`). Its PRs are merged only on the user's decision.
