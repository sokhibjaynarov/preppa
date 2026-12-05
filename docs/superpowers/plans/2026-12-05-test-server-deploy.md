# Test serverga deploy — amalga oshirish rejasi

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** `docker compose` API, Mini App va admin panelni uchta domenda production build bilan xizmat qiladi; domen almashsa oshpaz botlari o'zi qayta ulanadi; `master` CI yashil bo'lsa test serveriga avtomatik deploy.

**Architecture:** Caddy image'i multi-stage build bilan Mini App va admin `dist`ini o'z ichiga oladi va uchta saytni beradi (`/api` → `api:8080`). API startup'da (provisioning worker boshida) joriy `WebhookBaseUrl`/`MiniAppUrl`ni `settings.bot_links` bilan solishtirib, farq bo'lsa har bir oshpaz botining `Webhook` va `MenuButton` qadamlarini qayta ochadi. CI'dagi `deploy` job serverga SSH bilan kirib `deploy/deploy.sh <sha>`ni ishga tushiradi.

**Tech Stack:** Docker Compose, Caddy 2.11.9, Node 24 (`.nvmrc`), .NET 10 / EF Core, xUnit v3 + Testcontainers, GitHub Actions.

**Spec:** `docs/superpowers/specs/2026-12-05-test-server-deploy-design.md`. Kontekst: `CLAUDE.md`, `docs/HANDOFF.md`.

**Branch:** `deploy-test-server` (`master` `b41fcbd` dan).

## Global Constraints

- Lokal va CI'da `docker compose -f deploy/docker-compose.yml up -d --build --wait` hozirgidek ishlaydi; `API_DOMAIN=localhost`, `APP_DOMAIN` standarti `app.localhost`, `ADMIN_DOMAIN` standarti `admin.localhost`.
- Caddy `caddy:2.11.9-alpine`, Node `node:24-alpine` (`.nvmrc` bilan bir xil major).
- Maxfiy qiymatlar (bot token, kalitlar, SSH kalit, `.env`) repoga, image'ga va CI log'iga tushmaydi. `.env*` fayllari Caddy build kontekstiga kirmaydi.
- `APP_DOMAIN` (Mini App) javoblarida `X-Frame-Options` yo'q (Telegram Web iframe'da ochadi); `ADMIN_DOMAIN`da `X-Frame-Options: DENY`.
- Bot API chaqiruvlari faqat `BotGateway` orqali (mavjud `BotProvisioner`); bot bo'yicha har ish `BotSetup.LockAsync` bilan tranzaksiya ichida; in-memory effekt (`ProvisioningSignal.Notify`) `AfterCommit` orqali.
- Bot workerlari faqat umumiy test host'ida ishlaydi; qayta ulash testi faqat o'z botlarini ochadi.
- Deploy faqat `push` + `refs/heads/master` + `vars.DEPLOY_ENABLED == 'true'` + `backend`, `web`, `compose` job'lari yashil bo'lganda.
- `dotnet build` (ogohlantirishlar xato) va tegishli `dotnet test` har C# commit oldidan.

## Review Focus

- Admin yoki Mini App ichki sahifasida (`/cooks/12`) brauzer yangilansa 404 emas, `index.html` qaytadi → Task 1 smoke qadami.
- Deploy'dan keyin eski `index.html` keshdan ochilib, yo'q chunk'larni so'ramasligi kerak: `index.html` `Cache-Control: no-cache`, `/assets/*` `immutable` → Task 1 smoke qadami.
- Mini App Telegram Web'da iframe ichida ochiladi: app domenida `X-Frame-Options` bo'lmasligi, admin domenida `DENY` bo'lishi → Task 1 smoke qadami.
- API ikkinchi marta bir xil manzil bilan ishga tushsa botlar qayta sozlanmasligi (har restartda 8 ta Bot API chaqiruvi emas) → Task 2 `Reconcile_SameLinks_DoesNotReopen`.
- `token_revoked`/`disabled` botning qadamlari ham ochiladi, lekin provisioner uni faqat `active` bo'lganda bajaradi → Task 2 `Reopen_InactiveBot_OpensStepsButSendsNothing`.

---

### Task 1: Caddy uchta domen va frontend'lar image ichida

**Files:**
- Create: `deploy/caddy/Dockerfile`, `deploy/caddy/Dockerfile.dockerignore`
- Modify: `deploy/Caddyfile` (→ `deploy/caddy/Caddyfile`, `git mv`), `deploy/docker-compose.yml` (`caddy` servisi), `deploy/.env.example`, `.github/workflows/ci.yml` (`compose` job)

**Interfaces:**
- Produces: compose o'zgaruvchilari `APP_DOMAIN`, `ADMIN_DOMAIN`, `PLATFORM_BOT_USERNAME` (Task 4 qo'llanmasi ularni ishlatadi).

- [ ] **Step 1: CI smoke qadamlarini yozish (yiqiladigan test).** `ci.yml` `compose` job'ida "Readiness" qadamidan keyin, `RESOLVE="--resolve app.localhost:443:127.0.0.1 --resolve admin.localhost:443:127.0.0.1"` bilan:
  - `curl -fsSk $RESOLVE https://app.localhost/` javobida `<div id="root">` bor.
  - `curl -fsSk $RESOLVE https://admin.localhost/cooks/12` javobida `<div id="root">` bor (SPA fallback).
  - `curl -fsSk $RESOLVE https://app.localhost/api/maps/config` → 200, JSON'da `styleUrl`.
  - `curl -sk -o /dev/null -w '%{http_code}' $RESOLVE https://admin.localhost/api/admin/cooks` → `401`.
  - `curl -sIk $RESOLVE https://app.localhost/` sarlavhalarida `cache-control: no-cache` bor va `x-frame-options` yo'q; `https://admin.localhost/`da `x-frame-options: DENY` bor.
  - `index.html`dagi birinchi `/assets/….js` yo'li uchun `cache-control` ichida `immutable` bor.
  - Compose `.env` yaratish qadamiga `PLATFORM_BOT_USERNAME=oshpazim_ci_bot` qo'shiladi.

- [ ] **Step 2: Lokal yiqilishini ko'rish.** `docker compose -f deploy/docker-compose.yml up -d --build --wait`, keyin Step 1'dagi birinchi `curl` → muvaffaqiyatsiz (`app.localhost` uchun sayt yo'q).

- [ ] **Step 3: `deploy/caddy/Dockerfile`.** Bosqichlar:
  - `FROM --platform=$BUILDPLATFORM node:24-alpine AS miniapp`: `web/miniapp/package*.json` → `npm ci`, keyin kod → `npm run build` (bundle o'lchami tekshiruvi ham ishlaydi).
  - `FROM --platform=$BUILDPLATFORM node:24-alpine AS admin`: xuddi shunday, `ARG PLATFORM_BOT_USERNAME`, `ENV VITE_PLATFORM_BOT_USERNAME=$PLATFORM_BOT_USERNAME`.
  - `FROM caddy:2.11.9-alpine`: `COPY --from=miniapp …/dist /srv/app`, `COPY --from=admin …/dist /srv/admin`, `COPY deploy/caddy/Caddyfile /etc/caddy/Caddyfile`.
  - `Dockerfile.dockerignore` (kontekst — repo ildizi; ildizdagi `.dockerignore` `web/` va `deploy/`ni chiqarib tashlagani uchun alohida): hammasini chiqarib, faqat `web/miniapp`, `web/admin`, `deploy/caddy/Caddyfile`ni kiritadi; `**/node_modules`, `**/dist`, `**/.env*` chiqarib tashlanadi.

- [ ] **Step 4: `deploy/caddy/Caddyfile`.** Hozirgi `{$API_DOMAIN}` bloki o'zgarmaydi. Umumiy qism snippet'ga chiqadi, ikki yangi blok:

```caddy
(common) {
	encode zstd gzip
	header {
		X-Content-Type-Options "nosniff"
		Referrer-Policy "strict-origin-when-cross-origin"
		-Server
	}
}

(spa) {
	handle /api/* {
		reverse_proxy api:8080
	}
	handle {
		@assets path /assets/*
		header @assets Cache-Control "public, max-age=31536000, immutable"
		@html not path /assets/*
		header @html Cache-Control "no-cache"
		try_files {path} /index.html
		file_server
	}
}

{$APP_DOMAIN} {
	import common
	root * /srv/app
	import spa
}

{$ADMIN_DOMAIN} {
	import common
	header X-Frame-Options "DENY"
	root * /srv/admin
	import spa
}
```

- [ ] **Step 5: `docker-compose.yml` `caddy` servisi.** `image:` o'rniga `build: { context: .., dockerfile: deploy/caddy/Dockerfile, args: { PLATFORM_BOT_USERNAME: ${PLATFORM_BOT_USERNAME:-} } }`, `image: oshpazim-caddy:local`; `environment`ga `APP_DOMAIN: ${APP_DOMAIN:-app.localhost}`, `ADMIN_DOMAIN: ${ADMIN_DOMAIN:-admin.localhost}`; `./Caddyfile` volume'i olib tashlanadi. `.env.example`ga uchta kalit izohi bilan (`API_DOMAIN` yonida; `PLATFORM_BOT_USERNAME` — `@`siz, admin login uchun).

- [ ] **Step 6: Lokal tekshirish.** `docker compose -f deploy/docker-compose.yml up -d --build --wait`, Step 1'dagi har bir `curl` (PowerShell'da `curl.exe`) kutilgan natijani beradi; `curl -k https://localhost/health/ready` → `Healthy`.

- [ ] **Step 7: Commit.** `git add deploy .github/workflows/ci.yml` → `feat(deploy): Caddy serves the Mini App and admin builds on their own domains`.

---

### Task 2: Domen almashganda botlarni qayta ulash

**Files:**
- Create: `src/Api/Telegram/Provisioning/BotLinksReconciler.cs`
- Modify: `src/Api/Telegram/Provisioning/BotProvisioningWorker.cs` (loop'dan oldin bir marta `ReconcileAsync`), `src/Api/Telegram/BotWebhookEndpoints.cs` (`services.AddScoped<BotLinksReconciler>()`)
- Test: `tests/Api.Tests/Telegram/BotLinksReconcilerTests.cs`

**Interfaces:**
- Consumes: `BotSetup.LockAsync(long botId, ct)`, `BotSetup.OpenAsync(CookBot, IEnumerable<BotSetupStepKind>, ct)`, `AfterCommit`, `ProvisioningSignal`, `IOptions<TelegramOptions>`, `Setting` (`settings` jadvali, `Value` — jsonb matn).
- Produces:
  - `public sealed record BotLinks(string WebhookBaseUrl, string MiniAppUrl)` (fayl ichida).
  - `public const string SettingKey = "bot_links"`.
  - `public static bool NeedsReopen(BotLinks? stored, BotLinks current)` — `stored is not null && stored != current`.
  - `public async Task ReconcileAsync(CancellationToken ct)` — joriy qiymatni o'qiydi, saqlanganini oladi; `NeedsReopen` bo'lsa barcha `cook_bots` (`IgnoreQueryFilters([TenantFilter.Name])`, holatidan qat'i nazar) bo'yicha `ReopenAsync`; oxirida `settings`ga yozadi (bor bo'lsa `Value`ni yangilaydi).
  - `public async Task ReopenAsync(IReadOnlyCollection<long> botIds, CancellationToken ct)` — har bot uchun alohida tranzaksiya: `LockAsync` → `OpenAsync(bot, [Webhook, MenuButton])` → commit → `afterCommit.Add(signal.Notify)` va `Run()`.
  - Worker: `ReconcileAsync` xatosi log qilinadi (faqat exception turi), worker ishlashda davom etadi.

- [ ] **Step 1: Yiqiladigan testlar** (`BotLinksReconcilerTests`, `ApiPostgresFixture`, bot `BotSetupTests`dagi kabi `CreateBotAsync` + `ManagedBotTests.WaitForBotAsync(..., row => row.ProfileSyncedAt != null)` bilan yaratiladi):
  - `NeedsReopen_FirstStart_IsFalse`: `NeedsReopen(null, new("https://a", "https://b/"))` → false.
  - `NeedsReopen_SameLinks_IsFalse` va `NeedsReopen_ChangedMiniAppUrl_IsTrue`.
  - `Reopen_ActiveBot_ResendsWebhookAndMenuButton`: synced botda `setWebhook` va `setChatMenuButton` soni 1; `ReopenAsync([botId])` → `ProfileSyncedAt` yana to'ladi va ikkala chaqiruv soni 2; `Webhook` va `MenuButton` qadamlarining `DoneAt`i yangilangan, boshqa qadamlarniki (masalan `Name`) o'zgarmagan, `setMyName` soni 1.
  - `Reopen_InactiveBot_OpensStepsButSendsNothing`: bot `Disabled` qilinadi, `ReopenAsync([botId])` → `Webhook` va `MenuButton` qadamlarida `DoneAt == null`; 3 soniya ichida yangi `setWebhook` yo'q.
  - `Reconcile_SameLinks_DoesNotReopen`: umumiy host startup'da `bot_links`ni yozgan (kalit mavjud, qiymati `ApiFactory.WebhookBaseUrl`/`MiniAppUrl`); synced bot bilan `ReconcileAsync()` → botning qadamlari `DoneAt != null` qoladi, `setWebhook` soni 1.

- [ ] **Step 2: Yiqilishini ko'rish.** `dotnet test --project tests/Api.Tests --filter "FullyQualifiedName~BotLinksReconcilerTests"` → kompilyatsiya xatosi (`BotLinksReconciler` yo'q).

- [ ] **Step 3: `BotLinksReconciler`ni yozish, worker'ga va DI'ga ulash** (Interfaces'dagi imzolar bilan). Worker'da: `ExecuteAsync` boshida scope ochib `ReconcileAsync`.

- [ ] **Step 4: Testlar o'tadi.** O'sha buyruq → PASS. Keyin `dotnet build` (0 ogohlantirish) va `dotnet test --project tests/Api.Tests --filter "FullyQualifiedName~Telegram"` → PASS.

- [ ] **Step 5: Commit.** `feat(bots): reopen webhook and menu button steps when the public URLs change`.

---

### Task 3: Avtomatik deploy

**Files:**
- Create: `deploy/deploy.sh` (bajariladigan, `git update-index --chmod=+x`)
- Modify: `.github/workflows/ci.yml`

**Interfaces:**
- Consumes: Task 1 compose (`API_DOMAIN` `.env`dan).
- Produces: GitHub sozlamalari nomlari (Task 4 qo'llanmasi): environment `test-server`; secret'lar `DEPLOY_SSH_KEY`, `DEPLOY_HOST`, `DEPLOY_USER`, `DEPLOY_KNOWN_HOSTS`; repo variable `DEPLOY_ENABLED`.

- [ ] **Step 1: `deploy/deploy.sh <sha>`.** `set -euo pipefail`; argument yo'q yoki 40 belgili hex bo'lmasa chiqish kodi 2; skript katalogidan repo ildiziga o'tadi; `git fetch --quiet origin` → `git checkout --quiet --detach "$sha"` → `docker compose -f deploy/docker-compose.yml up -d --build --wait --wait-timeout 300` → `.env`dan `API_DOMAIN`ni o'qib `curl -fsS "https://$API_DOMAIN/health/ready"`. `.env` va muhit o'zgaruvchilari chop etilmaydi.

- [ ] **Step 2: Skriptni tekshirish.** `bash -n deploy/deploy.sh` → xatosiz; `deploy/deploy.sh` → exit 2; `deploy/deploy.sh abc` → exit 2.

- [ ] **Step 3: `ci.yml`.** Workflow `concurrency.cancel-in-progress: ${{ github.event_name == 'pull_request' }}`. Yangi job:
  - `deploy`: `needs: [backend, web, compose]`, `if: github.event_name == 'push' && github.ref == 'refs/heads/master' && vars.DEPLOY_ENABLED == 'true'`, `environment: test-server`, `concurrency: { group: deploy-test-server, cancel-in-progress: false }`, `runs-on: ubuntu-latest`.
  - Qadamlar: `~/.ssh/id_deploy` (600) ga `DEPLOY_SSH_KEY`, `~/.ssh/known_hosts` ga `DEPLOY_KNOWN_HOSTS`; `ssh -i ~/.ssh/id_deploy -o StrictHostKeyChecking=yes "$DEPLOY_USER@$DEPLOY_HOST" "~/oshpazim/deploy/deploy.sh $GITHUB_SHA"`. Secret'lar `env:` orqali beriladi, buyruq matniga qo'yilmaydi.

- [ ] **Step 4: Tekshirish.** `actionlint` mavjud bo'lsa `actionlint .github/workflows/ci.yml` → xatosiz; aks holda `npx --yes yaml-lint .github/workflows/ci.yml`. PR'da `deploy` job "skipped" ko'rinadi (PR event).

- [ ] **Step 5: Commit.** `feat(ci): deploy master to the test server over SSH after green CI`.

---

### Task 4: Qo'llanma va hujjatlar

**Files:**
- Create: `docs/DEPLOY-TEST.md`
- Modify: `CLAUDE.md` ("Commands"), `docs/HANDOFF.md`, `docs/SPEC.md` ("Texnologiyalar", Deploy qatori)

- [ ] **Step 1: `docs/DEPLOY-TEST.md` (o'zbekcha).** Bo'limlar, tartib bilan:
  1. Ogohlantirish: faqat test ma'lumotlari (SPEC "Hosting"); alohida test platforma boti.
  2. Oracle: akkaunt, asosiy region, Pay-As-You-Go (idle reclaim), limitlar (A1.Flex 2 OCPU / 12 GB, disk 200 GB, server diski 50 GB).
  3. Server: `VM.Standard.A1.Flex` 2/12, Ubuntu 24.04 aarch64, SSH kalit; Security List va `iptables`da 80/443 TCP, 443 UDP (`netfilter-persistent save`).
  4. Docker Engine + compose plugin; `deploy` foydalanuvchisi (`docker` guruhi); GitHub deploy key (faqat o'qish) bilan `git clone` → `~/oshpazim`.
  5. DNS: uchta A yozuvi; Cloudflare'da bo'lsa "DNS only".
  6. `deploy/.env`: `.env.example`dan; yangi `JWT_SIGNING_KEY` va `TELEGRAM_TOKEN_ENCRYPTION_KEY` (`openssl rand -base64 32`); `API_DOMAIN`/`APP_DOMAIN`/`ADMIN_DOMAIN`; `TELEGRAM_WEBHOOK_BASE_URL=https://<API_DOMAIN>`, `MINIAPP_URL=https://<APP_DOMAIN>`, `ADMIN_URL=https://<ADMIN_DOMAIN>`; `PLATFORM_BOT_USERNAME`; `OWNER_TELEGRAM_ID`.
  7. Birinchi ishga tushirish: `docker compose -f deploy/docker-compose.yml up -d --build --wait`, `curl https://<API_DOMAIN>/health/ready`.
  8. BotFather: platforma botiga `/setdomain <ADMIN_DOMAIN>`; oshpaz botining Main Mini App URL'i `https://<APP_DOMAIN>?b=<botId>`.
  9. GitHub: environment `test-server`, to'rtta secret (`ssh-keyscan <host>` → `DEPLOY_KNOWN_HOSTS`), variable `DEPLOY_ENABLED=true`.
  10. Domen almashtirish: DNS → `.env`dagi domenlar va URL'lar → `up -d --build --wait` (botlar o'zi qayta ulanadi) → BotFather `/setdomain` va Main Mini App URL'lari; eski xabarlardagi tugmalar eski domenda qoladi.

- [ ] **Step 2: `CLAUDE.md` "Commands".** Lokal stack bandiga: Mini App `https://app.localhost`, admin `https://admin.localhost` (o'zgartirish: `APP_DOMAIN`, `ADMIN_DOMAIN`); `deploy/.env`ga yangi ixtiyoriy kalitlar (`APP_DOMAIN`, `ADMIN_DOMAIN`, `PLATFORM_BOT_USERNAME`); test serveri va avtomatik deploy — `docs/DEPLOY-TEST.md`. "Gotchas"ga: public URL'lar o'zgarsa `BotLinksReconciler` startup'da botlarni qayta ochadi (`settings.bot_links`).

- [ ] **Step 3: `HANDOFF.md` va SPEC.** HANDOFF "Qabul qilingan qarorlar"ga test serveri qarori (Oracle Always Free, 2026-12-05; yondashuv 1; faqat test ma'lumotlari); "Ochiq PR'lar"ga bu PR; "Keyingi qadamlar"ga Oracle akkauntiga kirish (MFA tiklash). SPEC "Texnologiyalar" Deploy qatoriga: "Test serveri: Oracle Always Free, `master`dan avtomatik deploy (`docs/DEPLOY-TEST.md`)".

- [ ] **Step 4: Commit.** `docs: test server deploy guide`.

---

### Yakun

- [ ] Branch'ni push qilishdan oldin tarixda maxfiy qiymat yo'qligini tekshirish (`git log -p master..HEAD` ichida bot token naqshi `\d{8,10}:[A-Za-z0-9_-]{35}`, `R2_`, `.env` yo'q).
- [ ] `git push -u origin deploy-test-server`, PR `master`ga, `gh pr checks <n>` → beshala job yashil, `deploy` skipped. Natijani egasiga yuborish; merge faqat "merge qil"dan keyin.
