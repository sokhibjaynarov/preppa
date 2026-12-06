# Test serverga deploy — dizayn

2026-12-05. Branch `deploy-test-server`.

## Maqsad va sabab

Egasi Mini App'ni Telegram'da `cloudflared` tezkor tunneli orqali sinayapti va u sekin ochiladi. Sabab asosan Vite dev server (yuzlab yig'ilmagan modul, har biri tunnel orqali alohida so'rov) va kafolatsiz tunnel. Doimiy, tez va o'z-o'zidan yangilanadigan test muhiti kerak: Mini App, admin panel va API bitta serverda, production build bilan, `master`ga merge bo'lganda avtomatik deploy.

Server: Oracle Cloud Always Free, `VM.Standard.A1.Flex` (ARM, 2 OCPU, 12 GB RAM, Ubuntu 24.04 aarch64). Domen: egasining hozirgi domenining subdomenlari; keyin yangi domen olinsa almashtiriladi.

## Maqsadlar

1. `docker compose` uchta domenni xizmat qiladi: API (`API_DOMAIN`), Mini App (`APP_DOMAIN`), admin (`ADMIN_DOMAIN`). Har bir frontend domeni `/api`ni API'ga proxy qiladi (SPEC: CORS yo'q, bir origin).
2. Mini App va admin production build sifatida Caddy image ichida yig'iladi; serverda Node kerak emas.
3. Domen (ya'ni `Telegram:WebhookBaseUrl` yoki `Telegram:MiniAppUrl`) almashganda mavjud oshpaz botlari yangi manzilga o'zi qayta ulanadi: faqat `deploy/.env` o'zgaradi.
4. `master`ga push bo'lib, CI'ning hamma job'i yashil bo'lsa, GitHub Actions serverga SSH orqali kirib, aynan shu commit'ni deploy qiladi.
5. Egasi serverni o'zi sozlashi uchun o'zbekcha qo'llanma (`docs/DEPLOY-TEST.md`).

## Maqsad emas

- Production deploy (O'zbekistondagi VPS), NightlyBackup, `deploy/update.sh`, deploy oldidan zaxira va avtomatik orqaga qaytish: SPEC bo'yicha pilotdan oldin, alohida.
- Image'larni GitHub'da yig'ib registry'ga (GHCR) qo'yish.
- Landing (Cloudflare Pages'da qoladi).
- Monitoring, log yig'ish.

## Anti-maqsadlar (texnik ishlasa ham muvaffaqiyatsizlik)

- Lokal ishlash buzilsa: `docker compose up` lokal mashinada va CI'da hozirgidek ishlashi kerak (`API_DOMAIN=localhost`).
- Maxfiy qiymat (bot token, kalitlar, SSH kalit) repoga, image'ga yoki CI log'iga tushsa.
- Haqiqiy mijoz ma'lumoti xorijiy serverga tushsa: test serverida faqat test ma'lumotlari (qo'llanmada ogohlantirish).
- CI qizil bo'lgan commit deploy bo'lsa.

## Cheklovlar

- Admin — Astryx, Mini App — Tailwind; frontend kodiga tegilmaydi (faqat build va serving).
- Caddy `caddy:2.11.9-alpine` (hozirgi qotirilgan versiya), Node — `.nvmrc` (24 LTS).
- Server ARM (aarch64): image'lar serverda yig'iladi; API Dockerfile'dagi `check-images` SkiaSharp'ni ARM'da build vaqtida tekshiradi.
- Bitta botning bitta webhook'i: server o'z test platforma botini ishlatadi (lokal bot emas).
- Mini App Telegram ichida iframe'da ochiladi (web.telegram.org): `APP_DOMAIN`da `X-Frame-Options`/`frame-ancestors` cheklovi qo'yilmaydi.

## Yondashuvlar

1. **Image serverda yig'iladi, deploy SSH orqali (tanlandi).** CI yashil → SSH → `git checkout <sha>` → `docker compose up -d --build --wait`. Oddiy, registry kerak emas, arm64 o'z-o'zidan. Kamchiligi: 2 yadroli serverda build bir necha daqiqa; versiyaga qaytish — eski commit'ni qayta deploy qilish.
2. **GitHub'da arm64 image yig'ib GHCR'ga qo'yish.** Deploy tez, eski image'ga qaytish oson. Lekin arm64 build (QEMU sekin yoki arm runner), registry login va image teglari — test serveri uchun ortiqcha. Keyinroq production uchun qaytish mumkin.
3. **Server o'zi so'raydi (cron/pull).** Kirish porti ochilmaydi, lekin CI natijasini kutish va xatoni ko'rish qiyin. Tanlanmadi.

Egasi 1-yondashuvni tanladi (2026-12-05).

## Dizayn

### 1. Caddy va frontend'lar

- Yangi `deploy/caddy/Dockerfile` (multi-stage), kontekst — repo ildizi:
  - `node:24` bosqichi (`--platform=$BUILDPLATFORM`: chiqishi platformaga bog'liq emas): `web/miniapp` va `web/admin`da `npm ci && npm run build`. Admin build argumenti `VITE_PLATFORM_BOT_USERNAME`.
  - `caddy:2.11.9-alpine` bosqichi: `/srv/app` (miniapp `dist`), `/srv/admin` (admin `dist`), `Caddyfile`.
- `deploy/docker-compose.yml`: `caddy` servisi `image:` o'rniga `build:` oladi; muhitga `APP_DOMAIN`, `ADMIN_DOMAIN`; build arg `PLATFORM_BOT_USERNAME` (`deploy/.env`dan). Hozirgi `Caddyfile` volume'i olib tashlanadi (image ichida).
- `Caddyfile` uch blok:
  - `{$API_DOMAIN}` — hozirgidek, `reverse_proxy api:8080` (webhook `/tg/*`, `/health`).
  - `{$APP_DOMAIN}` va `{$ADMIN_DOMAIN}` — `/api/*` → `api:8080`; qolgani `file_server` + SPA fallback (`try_files {path} /index.html`). `assets/*` (hash'li) uzoq kesh `immutable`, `index.html` `no-cache`. Umumiy xavfsizlik sarlavhalari hozirgidek; admin'ga `X-Frame-Options: DENY` qo'shiladi, Mini App'ga emas.
- Lokal va CI uchun standart qiymatlar: `APP_DOMAIN=app.localhost`, `ADMIN_DOMAIN=admin.localhost` (`*.localhost` loopback'ga ochiladi, Caddy lokal CA bilan sertifikat beradi). `deploy/.env.example` yangilanadi.
- CI smoke testi kengayadi: `https://app.localhost/` va `https://admin.localhost/` `index.html` beradi, ichki yo'l (masalan `/cooks/1`) ham `index.html` beradi, `https://app.localhost/api/maps/config` API'dan javob qaytaradi (`curl --resolve`).

### 2. Domen almashganda botlarni qayta ulash

- Yangi startup xizmati (yoki `BotProvisioner` ishga tushishidagi qadam): joriy `WebhookBaseUrl` va `MiniAppUrl`ni `settings` jadvalidagi `bot_links` kaliti (`{"webhookBaseUrl": "...", "miniAppUrl": "..."}`) bilan solishtiradi.
  - Farq bo'lsa: har bir oshpaz botiga (holatidan qat'i nazar: `Active`, `TokenRevoked`, `Disabled` — keyin qaytgan bot ham yangi manzilni olsin) `BotSetup.LockAsync` → `BotSetup.OpenAsync(bot, [Webhook, MenuButton])`, keyin provisioning worker uyg'otiladi (`AfterCommit`). Har bot alohida tranzaksiyada (provisioning worker kabi: bitta botning xatosi qolganlarini to'xtatmaydi). Oxirida yangi qiymat `settings`ga yoziladi; o'rtada uzilsa, keyingi startda hammasi yana ochiladi (qayta ochish zararsiz).
  - Kalit yo'q bo'lsa (birinchi ishga tushish): faqat yoziladi, botlar qayta ochilmaydi (ular hali shu manzil bilan sozlangan).
  - Qiymat bo'sh bo'lsa (masalan, lokal, tunnel yo'q): solishtirish bo'sh qiymat bilan ham ishlaydi; bo'shga o'tishda qadamlar ochiladi, `ApplyWebhookAsync` esa hech narsa qilmaydi (hozirgi xatti-harakat).
- Platforma boti allaqachon har startda qayta ro'yxatdan o'tadi (`PlatformBotBootstrapper`), unga tegilmaydi.
- Qo'lda qoladiganlar (qo'llanmada): BotFather'da admin domeni uchun `/setdomain`; har oshpaz botining Main Mini App manzili (faqat bot egasi BotFather'da o'zgartiradi).
- Eski xabarlardagi Mini App tugmalari eski domenda qoladi (test serveri uchun qabul qilinadi, qo'llanmada yoziladi).
- Testlar (Api.Tests). Umumiy test host'ining URL'lari butun yurish davomida o'zgarmaydi va qayta ulash bazadagi hamma botni ochadi, shuning uchun xizmatda jobs'dagidek tor kirish nuqtasi bo'ladi: `ReconcileAsync(webhookBaseUrl, miniAppUrl, onlyBotIds)`. Test o'z botlari bilan chaqiradi: URL o'zgarmasa qadamlar ochilmaydi; o'zgarsa har bir botning `Webhook` va `MenuButton` qadami ochiladi va provisioner ularni bajarib, `FakeTelegramApi`ga `setWebhook`/`setChatMenuButton` yuboradi; kalit yo'q bo'lsa faqat yoziladi. (Quruvchi qarori: alohida host va baza o'rniga.)

### 3. Avtomatik deploy

- `.github/workflows/ci.yml`ga `deploy` job: `needs: [backend, web, compose]`, faqat `push` va `refs/heads/master`da, `vars.DEPLOY_ENABLED == 'true'` bo'lsa (sozlanmagan repoda CI qizarmaydi). `environment: test-server` (secret'lar shu yerda). `concurrency: deploy` (bekor qilinmaydi, navbat bilan). Workflow darajasidagi `cancel-in-progress: true` hozir `master`dagi yangi push bilan yarim yo'ldagi deploy'ni ham to'xtatadi: u faqat PR'lar uchun qoladi (`cancel-in-progress: ${{ github.event_name == 'pull_request' }}`).
- Qadamlar: SSH kalitini yozish, `known_hosts`ni secret'dan olish (`StrictHostKeyChecking` yoqiq), serverda `deploy/deploy.sh <sha>` ni ishga tushirish.
- `deploy/deploy.sh` (serverda, repo ichida): `git fetch origin` → `git checkout --detach <sha>` → `docker compose -f deploy/docker-compose.yml up -d --build --wait --wait-timeout 300` → `curl -fsS https://$API_DOMAIN/health/ready`. Har qanday xato — nol bo'lmagan chiqish kodi, job qizil.
- Secret'lar: `DEPLOY_SSH_KEY` (faqat deploy uchun, serverda alohida foydalanuvchi `deploy`, `docker` guruhida), `DEPLOY_HOST`, `DEPLOY_USER`, `DEPLOY_KNOWN_HOSTS`. Repo serverga faqat o'qish huquqli deploy key bilan klonlanadi.
- Log'da faqat SHA va compose chiqishi; `.env` hech qachon chop etilmaydi.

### 4. Qo'llanma `docs/DEPLOY-TEST.md` (o'zbekcha)

Oracle hisobini ochish (asosiy region tanlovi, Pay-As-You-Go'ga o'tish va limitlardan oshmaslik), server yaratish (A1.Flex 2/12), portlar (Security List va `iptables`: 22, 80, 443 TCP, 443 UDP), Docker, `deploy` foydalanuvchisi, deploy key, DNS A yozuvlari (uchta subdomen; DNS Cloudflare'da bo'lsa "DNS only", kulrang bulut: Caddy Let's Encrypt sertifikatini HTTP orqali oladi, Cloudflare proxy'si DNS-challenge va qo'shimcha secret talab qilardi), `deploy/.env` (yangi kalitlar, alohida test platforma boti, `MINIAPP_URL`/`TELEGRAM_WEBHOOK_BASE_URL`/`ADMIN_URL`), birinchi ishga tushirish, BotFather (`/setdomain`, Mini App URL), GitHub Secrets va `DEPLOY_ENABLED`, domen almashtirish tartibi, "faqat test ma'lumotlari" ogohlantirishi.

### 5. Hujjatlar

`CLAUDE.md` "Commands" (yangi `.env` kalitlari, `app.localhost`/`admin.localhost`, deploy), `docs/HANDOFF.md` (qaror va holat), SPEC "Texnologiyalar"dagi deploy qatoriga test serveri izohi.

## Quruvchiga qoldirilganlar

- Startup xizmatining aniq joyi (alohida `IHostedService` yoki provisioning worker boshida) va nomi.
- Caddy kesh sarlavhalarining aniq qiymatlari, `npm ci` kesh qatlamlari.
- `deploy.sh`dagi kichik tafsilotlar (log formati, timeout).
