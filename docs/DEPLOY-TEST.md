# Test serveri: sozlash va deploy

Test serveri: API, Mini App va admin panel bitta mashinada, `staging`ga merge bo'lganda o'zi yangilanadi (2026-12-13 gacha `master`dan edi; `master` endi production: `docs/deploy/DEPLOY.md`). Dizayn: `docs/superpowers/specs/2026-12-05-test-server-deploy-design.md`.

Ikki variant:
- **A variant (1–10-bandlar):** oq IP'li server (Oracle Cloud Always Free). Caddy sertifikatni o'zi oladi, CI SSH orqali deploy qiladi.
- **B variant (11-band):** oq IP'siz kompyuter (masalan uydagi desktop). Cloudflare Tunnel domenlarni Caddy'ga olib keladi, kompyuter `staging`ni o'zi tekshirib deploy qiladi. Hozirgi test serveri shu variantda: `neutron.uz` subdomenlari.

> **Faqat test ma'lumotlari.** Test serveri production emas (zaxira, uzluksiz ishlash yo'q; A variantda server xorijda). Haqiqiy mijozlarning ismi, telefoni va manzili O'zbekistondagi serverda turishi kerak (SPEC "Hosting"). Bu serverga faqat o'zingiz va sinovchilar kiradi.
>
> **Alohida test boti.** Telegram'da bitta botning bitta webhook'i bo'ladi. Serverga lokal ishlatayotgan platforma botingizni bermang: BotFather'da yangi test bot oching.

## 1. Oracle akkaunti

- https://cloud.oracle.com → Cloud Account Name (tenancy) → email va parol.
- **Asosiy region** o'zgarmaydi; bepul disk faqat shu regionda.
- **Pay As You Go'ga o'tkazing** (Billing & Cost Management → Upgrade and Manage Payment). Bepul limit ichida pul yechilmaydi, lekin Free Tier akkauntida 7 kun davomida CPU, tarmoq va xotira 20% dan past bo'lsa Oracle serverni qaytarib oladi.
- Limitlar: Arm (Ampere A1) jami **2 OCPU, 12 GB RAM**; disk jami **200 GB** (server diski standart 50 GB). Limitdan oshsa Arm serverlar o'chiriladi.

## 2. Server

Compute → Instances → Create instance:
- Image: **Canonical Ubuntu 24.04** (aarch64).
- Shape: **VM.Standard.A1.Flex**, **2 OCPU, 12 GB**.
- Networking: public IPv4 manzil bilan.
- SSH keys: o'zingizning public kalitingiz (yoki Oracle yaratganini yuklab oling).

Portlar ikki joyda ochiladi:
1. **Oracle tarmog'i:** instance → Subnet → Security List → Ingress Rules: `0.0.0.0/0` dan TCP 80, TCP 443, UDP 443 (22 allaqachon ochiq).
2. **Serverning o'zi** (Oracle'ning Ubuntu image'i `iptables`da faqat 22 ni ochadi):
   ```bash
   ssh ubuntu@<server-ip>
   sudo iptables -I INPUT 6 -m state --state NEW -p tcp --dport 80 -j ACCEPT
   sudo iptables -I INPUT 6 -m state --state NEW -p tcp --dport 443 -j ACCEPT
   sudo iptables -I INPUT 6 -m state --state NEW -p udp --dport 443 -j ACCEPT
   sudo netfilter-persistent save
   ```

## 3. Docker va `deploy` foydalanuvchisi

```bash
curl -fsSL https://get.docker.com | sudo sh
# Loglar aylansin: bo'lmasa bitta konteynerning logi diskni to'ldirguncha o'sadi. Keyin yaratilgan konteynerlarga ta'sir qiladi.
# Fayl bor bo'lsa, unga tegilmaydi: shu ikki kalitni o'zingiz qo'shing.
[ -e /etc/docker/daemon.json ] || echo '{ "log-driver": "json-file", "log-opts": { "max-size": "10m", "max-file": "3" } }' | sudo tee /etc/docker/daemon.json
sudo systemctl restart docker
sudo adduser --disabled-password --gecos "" deploy
sudo usermod -aG docker deploy
sudo -iu deploy
```

Qolgan buyruqlar `deploy` foydalanuvchisi nomidan.

## 4. Repo (deploy key)

Repo private, shuning uchun server unga faqat o'qish huquqli kalit bilan kiradi:

```bash
ssh-keygen -t ed25519 -N "" -f ~/.ssh/github_deploy
cat ~/.ssh/github_deploy.pub
```

GitHub → repo → Settings → Deploy keys → Add deploy key: shu public kalit, **Allow write access o'chiq**. Keyin:

```bash
cat >> ~/.ssh/config <<'EOF'
Host github.com
  IdentityFile ~/.ssh/github_deploy
EOF
git clone git@github.com:sokhibjaynarov/preppa.git ~/preppa
```

## 5. DNS

Domeningizda to'rtta A yozuvi, hammasi server IP'siga: masalan `preppa-api`, `preppa-app`, `preppa-admin`, `preppa` (landing).

DNS Cloudflare'da bo'lsa: **DNS only** (kulrang bulut). Caddy sertifikatni Let's Encrypt'dan o'zi oladi; Cloudflare proxy'si bilan buning uchun qo'shimcha sozlash kerak bo'lardi.

## 6. `deploy/.env`

```bash
cd ~/preppa
cp deploy/.env.example deploy/.env
openssl rand -base64 32   # JWT_SIGNING_KEY uchun
openssl rand -base64 32   # TELEGRAM_TOKEN_ENCRYPTION_KEY uchun
nano deploy/.env
```

To'ldiriladi (lokal qiymatlarni qayta ishlatmang):

| Kalit | Qiymat |
|---|---|
| `POSTGRES_PASSWORD` | yangi kuchli parol |
| `JWT_SIGNING_KEY`, `TELEGRAM_TOKEN_ENCRYPTION_KEY` | yuqoridagi ikki yangi kalit |
| `TELEGRAM_PLATFORM_BOT_TOKEN` | test botining tokeni |
| `PLATFORM_BOT_USERNAME` | test botining username'i, `@`siz |
| `OWNER_TELEGRAM_ID` | sizning Telegram ID'ingiz |
| `API_DOMAIN`, `APP_DOMAIN`, `ADMIN_DOMAIN`, `LANDING_DOMAIN` | to'rtta subdomen |
| `TELEGRAM_WEBHOOK_BASE_URL` | `https://<API_DOMAIN>` |
| `MINIAPP_URL` | `https://<APP_DOMAIN>` |
| `ADMIN_URL` | `https://<ADMIN_DOMAIN>` |
| `R2_*` | ixtiyoriy (bo'lmasa rasm yuklash 503) |
| `LANDING_PRICE_MONTHLY`, `LANDING_CONTACT_PHONE`, `LANDING_CONTACT_TELEGRAM` | ixtiyoriy (landing'da narx va kontaktlar; bo'sh bo'lsa ko'rsatilmaydi) |

## 7. Birinchi ishga tushirish

```bash
cd ~/preppa
docker compose -f deploy/docker-compose.yml up -d --build --wait
curl https://<API_DOMAIN>/health/ready   # Healthy
```

Birinchi build bir necha daqiqa oladi (2 yadro, ARM).

## 8. BotFather

- Test platforma botiga: `/setdomain` → `<ADMIN_DOMAIN>` (admin paneliga Telegram orqali kirish).
- Har oshpaz botining Main Mini App manzili (bot egasi BotFather'da qiladi): `https://<APP_DOMAIN>?b=<botId>`.

## 9. Avtomatik deploy (GitHub)

GitHub Actions serverga kirishi uchun alohida kalit. U faqat `deploy/deploy.sh`ni ishga tushira oladi (`command=…,restrict`): `docker` guruhidagi foydalanuvchining to'liq shell'i root'ga teng bo'lardi.

```bash
# serverda, deploy foydalanuvchisi nomidan
ssh-keygen -t ed25519 -N "" -f ~/.ssh/github_actions
echo "command=\"$HOME/preppa/deploy/deploy.sh\",restrict $(cat ~/.ssh/github_actions.pub)" >> ~/.ssh/authorized_keys
cat ~/.ssh/github_actions        # DEPLOY_SSH_KEY ga nusxalang
rm ~/.ssh/github_actions ~/.ssh/github_actions.pub   # private kalit serverda qolmasin
```

```bash
# o'z kompyuteringizda
ssh-keyscan <server-ip>          # DEPLOY_KNOWN_HOSTS ga
```

GitHub → repo → Settings:
- **Environments → New environment** `test-server`:
  - **Deployment branches and tags → Selected branches and tags** → faqat `staging`. Aks holda har qanday branch'dagi workflow kalitni o'qiy olardi.
  - Environment secrets:
    - `DEPLOY_SSH_KEY` — yuqoridagi private kalit;
    - `DEPLOY_KNOWN_HOSTS` — `ssh-keyscan` chiqishi;
    - `DEPLOY_HOST` — server IP;
    - `DEPLOY_USER` — `deploy`.
- **Secrets and variables → Actions → Variables** → `DEPLOY_ENABLED` = `true`.

Shundan keyin `staging`ga har merge: CI (build, test, smoke) yashil bo'lsa, `Deploy to the test server` job'i serverda `deploy/deploy.sh <commit>`ni ishga tushiradi (image'larni yig'adi, migratsiyalar API startida qo'llanadi, health tekshiriladi). Job qizil bo'lsa, server oldingi konteynerlarda qolishi mumkin: `docker compose -f deploy/docker-compose.yml logs api`.

Deploy'ni vaqtincha o'chirish: `DEPLOY_ENABLED` ni `false` qiling.

## 10. Domenni almashtirish

1. Yangi domenda to'rtta A yozuvi (5-band).
2. `deploy/.env`da `API_DOMAIN`, `APP_DOMAIN`, `ADMIN_DOMAIN`, `LANDING_DOMAIN`, `TELEGRAM_WEBHOOK_BASE_URL`, `MINIAPP_URL`, `ADMIN_URL`.
3. `docker compose -f deploy/docker-compose.yml up -d --build --wait`. Caddy yangi sertifikat oladi; API platforma botini yangi webhook'ga ulaydi va oshpaz botlarining webhook va Mini App tugmasini o'zi yangilaydi (`BotLinksReconciler`).
4. BotFather: `/setdomain` yangi admin domeniga, oshpaz botlarining Main Mini App manzillari (8-band).

Eski xabarlardagi Mini App tugmalari eski domenda qoladi.

## 11. B variant: oq IP'siz kompyuter (Cloudflare Tunnel)

Kompyuterga tashqaridan hech qanday port ochilmaydi: `cloudflared` Cloudflare'ga o'zi ulanadi, GitHub'ga ham kompyuter o'zi so'rov yuboradi. Stack `deploy/docker-compose.tunnel.yml` bilan ishlaydi: host portlari yo'q, alohida loyiha nomi `preppa-server` (konteyner, tarmoq va volume'lar alohida), image'lar `:server` tegida. Shuning uchun shu kompyuterdagi dev stack (`docker compose -f deploy/docker-compose.yml`, portlar 80/443/8080/5433) yonma-yon ishlaydi va dev'dagi `down --volumes` test bazasiga tegmaydi. Faqat `docker system prune --volumes` kabi umumiy buyruqlar ikkalasini ham o'chiradi: ishlatmang.

Hamma buyruqlar `docker` guruhidagi oddiy foydalanuvchi nomidan (sudo faqat ko'rsatilgan joyda).

### 11.1. Kompyuter

```bash
# Docker Engine (Docker Desktop emas: u VM ichida va faqat tizimga kirganda ishlaydi)
curl -fsSL https://get.docker.com | sudo sh
sudo systemctl enable --now docker containerd
# Loglar aylansin: bo'lmasa bitta konteynerning logi diskni to'ldirguncha o'sadi. Keyin yaratilgan konteynerlarga ta'sir qiladi.
# Fayl bor bo'lsa, unga tegilmaydi: shu ikki kalitni o'zingiz qo'shing.
[ -e /etc/docker/daemon.json ] || echo '{ "log-driver": "json-file", "log-opts": { "max-size": "10m", "max-file": "3" } }' | sudo tee /etc/docker/daemon.json
sudo systemctl restart docker
sudo usermod -aG docker "$USER"      # keyin tizimdan chiqib qayta kiring
docker run --rm hello-world

# Uyqu va gibernatsiya o'chadi (server uxlamasin)
sudo systemctl mask sleep.target suspend.target hibernate.target hybrid-sleep.target

# Timer tizimga kirmasdan ham, qayta yuklangandan keyin ham ishlasin
sudo loginctl enable-linger "$USER"
```

BIOS'da "Restore on AC Power Loss" → **Power On**: svet o'chib yonganda kompyuter o'zi yonadi, Docker va stack o'zi ko'tariladi (`restart: unless-stopped`).

### 11.2. Domen Cloudflare'da

`neutron.uz` Cloudflare'ga qo'shiladi (Add a domain → Free) va domen registratorida nameserver'lar Cloudflare bergan ikkitasiga almashtiriladi. Subdomenlar bir darajali bo'lsin (`preppa-api.neutron.uz`, `api.preppa.neutron.uz` emas): bepul sertifikat faqat `*.neutron.uz`ni qoplaydi.

| Domen | Vazifa |
|---|---|
| `preppa-api.neutron.uz` | API va webhook'lar (`API_DOMAIN`) |
| `preppa-app.neutron.uz` | Mini App (`APP_DOMAIN`) |
| `preppa-admin.neutron.uz` | admin panel (`ADMIN_DOMAIN`) |
| `preppa.neutron.uz` | landing (`LANDING_DOMAIN`; build'i `PLATFORM_BOT_USERNAME` va `https://<LANDING_DOMAIN>` bilan) |

### 11.3. Tunnel

Cloudflare dashboard (akkaunt darajasida) → **Networking → Tunnels** → **Create a Tunnel** → nom `preppa-test` (eski menyuda: Zero Trust → Networks → Tunnels).
- Keyingi sahifada istalgan OS'ni (masalan Docker) tanlang va buyruqni nusxalash tugmasi bilan oling. Undan faqat **token**ni oling (`--token` dan keyingi, `eyJ` bilan boshlanadigan qator): u `CLOUDFLARE_TUNNEL_TOKEN` bo'ladi. Buyruqni o'zini ishga tushirmang: `cloudflared` compose ichida ishlaydi. "Continue" connector ulanmaguncha o'chiq turadi: sahifani yopsa bo'ladi, tunnel ro'yxatda qoladi.
- **Public hostnames** (domen Cloudflare'da Active bo'lgach): to'rtta domen, har biri Service **HTTP** → `caddy:80`.
- DNS yozuvlarini Cloudflare o'zi yaratadi (to'q sariq bulut, proxied).

### 11.4. GitHub token va repo

GitHub → Settings → Developer settings → **Fine-grained tokens** → Generate:
- Repository access: **Only select repositories** → `preppa`;
- Permissions: **Contents: Read-only**, **Actions: Read-only** (Metadata o'zi qo'shiladi); boshqa hech narsa.

```bash
install -d -m 700 ~/.config/preppa-deploy
( umask 077; read -rsp "token: " t; echo; printf '%s\n' "$t" > ~/.config/preppa-deploy/github-token )

git -c credential.helper='!f() { test "$1" = get && echo username=x-access-token && echo "password=$(cat ~/.config/preppa-deploy/github-token)"; }; f' \
  clone https://github.com/sokhibjaynarov/preppa.git ~/preppa-server
cd ~/preppa-server
git config credential.helper '!f() { test "$1" = get && echo username=x-access-token && echo "password=$(cat ~/.config/preppa-deploy/github-token)"; }; f'
```

Server nusxasi (`~/preppa-server`) dev nusxadan alohida: unda kod yozilmaydi, `deploy.sh` uni kerakli commit'ga o'zi o'tkazadi.

### 11.5. `deploy/.env`

A variantdagi 6-band jadvali, qo'shimcha va farqlari bilan:

| Kalit | Qiymat |
|---|---|
| `DEPLOY_TARGET` | `tunnel` |
| `CLOUDFLARE_TUNNEL_TOKEN` | 11.3-banddagi token |
| `API_DOMAIN`, `APP_DOMAIN`, `ADMIN_DOMAIN`, `LANDING_DOMAIN` | 11.2-banddagi to'rtta domen |
| `TELEGRAM_WEBHOOK_BASE_URL`, `MINIAPP_URL`, `ADMIN_URL` | `https://` + shu domenlar |
| `TELEGRAM_PLATFORM_BOT_TOKEN`, `PLATFORM_BOT_USERNAME` | **alohida test bot** (dev botingiz emas) |
| `POSTGRES_PORT`, `API_PORT` | ishlatilmaydi (tunnel rejimida host portlari yo'q) |
| `WLCM_API_KEY`, `WLCM_API_SECRET` | WLCM **sandbox** kalitlari (ixtiyoriy, 19c-qadam; bo'sh bo'lsa ilova orqali to'lash o'chiq) |
| `WLCM_WEBHOOK_SECRET` | `openssl rand -hex 32` (o'zimizniki; uchala kalit birga yoki hech biri) |
| `WLCM_ENVIRONMENT`, `WLCM_PROVIDERS`, `WLCM_ORDER_PREFIX` | `Sandbox`, `click,payme` (sandbox faqat shularni qamraydi), `stg` (dev `dev`, prod `preppa`: bir kalitdagi muhitlarni ajratadi) |
| `WLCM_SANDBOX_COOK_IDS` | bo'sh yoki `all`: sinov kalitlari bilan ilovalar hamma oshpazga ochiq (production'da bo'sh bo'lsa hech kimga) |
| `LANDING_PAYMENT_APPS` | ixtiyoriy, `click,payme` (landing narx kartasidagi logolar) |
| `STORE_HOSTS`, `STORE_HOST_SUFFIX` | oshpaz sayti sinovi uchun (21-qadam): `aziza-preppa.neutron.uz`, `-preppa.neutron.uz`. Bitta host: tunnel'ga shu hostname qo'shiladi, sinov oshpazining sayti nomi `aziza` bo'ladi. Bo'sh bo'lsa sayt tashqaridan ochilmaydi |

### 11.6. Birinchi ishga tushirish

```bash
cd ~/preppa-server
deploy/compose.sh up -d --build --wait
deploy/health.sh                      # Healthy (Cloudflare → tunnel → Caddy → API)
curl -sI https://preppa.neutron.uz/ | head -1   # landing: 200
deploy/compose.sh logs -f api         # kerak bo'lsa
```

Domen Cloudflare'ga yangi o'tgan bo'lsa, uydagi router (va kompyuter) eski "bunday domen yo'q" javobini bir necha soat keshda saqlaydi: brauzer domenni topmaydi, mobil internetda esa ochiladi. Stack'ga bu ta'sir qilmaydi: `deploy/health.sh` tunnel rejimida domenni 1.1.1.1 DoH orqali so'raydi. Kompyuterda: `resolvectl flush-caches`; telefonda: Wi-Fi DNS'ini vaqtincha `1.1.1.1`.

`deploy/compose.sh` — `docker compose`ning o'zi, faqat `deploy/.env`dagi `DEPLOY_TARGET`ga qarab tunnel faylini qo'shadi. Server stack'ini doim u orqali boshqaring (`ps`, `logs`, `restart api`, `down`).

HTTP → HTTPS yo'naltirish va HSTS'ni Caddy qiladi (`docs/deploy/DEPLOY.md`, 10-bo'lim): zonadagi boshqa saytlarga tegadigan Cloudflare sozlamasi kerak emas.

BotFather: 8-banddagidek (`/setdomain` → `preppa-admin.neutron.uz`, oshpaz botlarining Main Mini App manzili `https://preppa-app.neutron.uz?b=<botId>`).

### 11.7. Avtomatik deploy

```bash
mkdir -p ~/.config/systemd/user
cp ~/preppa-server/deploy/systemd/preppa-deploy.{service,timer} ~/.config/systemd/user/
systemctl --user daemon-reload
systemctl --user enable --now preppa-deploy.timer
```

Har 2 daqiqada `deploy/poll-deploy.sh` `staging`ning oxirgi commit'ini so'raydi (boshqa branch: `PREPPA_DEPLOY_BRANCH`, systemd'da `systemctl --user edit preppa-deploy.service` → `[Service]` `Environment=PREPPA_DEPLOY_BRANCH=<branch>`). Shu commit uchun CI (`ci.yml`, push) yashil tugagan bo'lsa, `deploy/deploy.sh <sha>` ishga tushadi: checkout, build, `up --wait`, health. CI qizil bo'lsa commit o'tkazib yuboriladi. Deploy yiqilsa, o'sha commit qayta urinilmaydi: keyingi commit yoki `deploy/poll-deploy.sh --retry`. CI'dagi SSH `deploy` job'i bu variantda kerak emas (`DEPLOY_ENABLED` yoqilmaydi).

```bash
journalctl --user -u preppa-deploy -f        # deploy log'i
systemctl --user list-timers preppa-deploy*  # keyingi tekshiruv
systemctl --user stop preppa-deploy.timer    # vaqtincha to'xtatish
```

Shu kompyuter production'ni ham tashqaridan kuzatadi (`preppa-uptime.timer`, alohida bot): `docs/deploy/server-setup.md`, 6-bo'lim.
