# Production serveri: qo'lda sozlash

Production serveri — Eskiz VPS (Toshkent). Bu fayl serverda qo'lda qilingan ishlarni yozib boradi: nima qilingan va qanday qilingan. Deploy va zaxira bilan ishlash: `docs/deploy/DEPLOY.md`.

## 1. Server

| | |
| --- | --- |
| Provayder | Eskiz (Toshkent), KVM |
| OS | Ubuntu 24.04 LTS |
| CPU / RAM | 2 vCPU, 2 GB RAM |
| Swap | 2 GB `/swapfile` (provayderniki 512 MB edi, almashtirildi: 3-bo'lim) |
| Disk | 40 GB NVMe |
| Tarmoq | internet 30 Mbit/s, TAS-IX 200 Mbit/s |

## 2. Holat (2026-12-12 ga qadar qilingan)

- Kirish: hozircha faqat `root`. SSH faqat kalit bilan: `/etc/ssh/sshd_config`da `PermitRootLogin prohibit-password`, `PasswordAuthentication no`.
- UFW yoqilgan, faqat OpenSSH ochiq (`ufw allow OpenSSH`, `ufw enable`; `ufw status` → `22/tcp ALLOW`).
- `fail2ban` (sshd jail) va `unattended-upgrades` (xavfsizlik yangilanishlari) o'rnatilgan.
- Docker CE va compose plugin v5.8.1 (Docker'ning rasmiy apt repozitoriyasidan).
- Docker loglari aylanadi: `/etc/docker/daemon.json`:

  ```json
  { "log-driver": "json-file", "log-opts": { "max-size": "10m", "max-file": "3" } }
  ```

  (`systemctl restart docker`; faqat yangi yaratilgan konteynerlarga ta'sir qiladi.)

## 3. Swap: 512 MB → 2 GB

Provayder oldindan 512 MB `/swapfile` qo'ygan edi. 2 GB RAM'da API (700M), PostgreSQL (600M), Caddy va cloudflared uchun bu kam, shuning uchun u 2 GB'li fayl bilan almashtirildi:

```bash
swapon --show                      # oldin: /swapfile 512M
swapoff /swapfile
rm /swapfile
fallocate -l 2G /swapfile
chmod 600 /swapfile
mkswap /swapfile
swapon /swapfile
grep -q '^/swapfile ' /etc/fstab || echo '/swapfile none swap sw 0 0' >> /etc/fstab
swapon --show                      # keyin: /swapfile 2G
free -h
```

Fayl nomi o'zgarmagani uchun `/etc/fstab`dagi provayder qatori yaroqli qoladi; `grep … || echo` qatori u yo'q bo'lsagina qo'shadi. Qayta yuklashdan keyin `swapon --show` 2G ko'rsatishini tekshiring.

## 4. Docker va UFW

Docker o'zi iptables qoidalarini yozadi: `ports:` bilan ochilgan port UFW'ni chetlab o'tadi (UFW "deny" desa ham tashqaridan ochiq bo'ladi). Shuning uchun production compose faylida (`deploy/prod/docker-compose.yml`) hech bir xizmatda `ports:` yo'q: tashqi kirish faqat Cloudflare Tunnel orqali (cloudflared → `caddy:80`). CI `deploy/tests/prod-compose.sh` bilan buni tekshiradi. Serverda tekshirish: `ss -tlnp` da tashqi interfeysda faqat `22` (sshd) tinglanishi, `docker ps` da `PORTS` ustuni bo'sh bo'lishi kerak.

## 5. Qilinadigan ishlar (birinchi deploy'dan oldin)

Holat (2026-12-15): 5.1, 5.2, 5.3 bajarilgan; 5.5 dan `.env` yaratilgan, uchta qiymat egasida (7-bo'lim). Qoldi: 5.4 (tunnel, `preppa.uz` Cloudflare'ga ko'chgach), `.env`dagi uchta qiymat, birinchi deploy. 5.6 2026-12-23 da yozilgan, hali qilinmagan.

### 5.1. `preppa` foydalanuvchisi (qaror A1)

Konteynerlarni root emas, alohida foydalanuvchi boshqaradi. `docker` guruhi amalda root'ga teng, lekin kalitlar, loglar va fayl egaligi ajraladi; sudo yo'q.

```bash
adduser --disabled-password --gecos "" preppa
usermod -aG docker preppa

install -d -o preppa -g preppa -m 750 /opt/preppa
# Zaxiralar: API konteyneri (UID 1654) yozadi; setgid guruh preppa fayllarni o'qiy oladi (scp uchun; fayllar 640, shifrlangan).
install -d -m 755 /var/lib/preppa
install -d -o 1654 -g preppa -m 2750 /var/lib/preppa/backups
# Ikkinchi joy uchun SSH kaliti (keyinroq, DEPLOY.md "Ikkinchi joy"): faqat API'ning foydalanuvchisi o'qiydi.
install -d -o 1654 -g 1654 -m 700 /etc/preppa/backup-mirror
```

### 5.2. SSH kalitlari

Ikkala kalit ham egasining kompyuterida yaratiladi; serverga faqat public qismi tushadi.

```bash
# Egasining kompyuterida:
ssh-keygen -t ed25519 -f ~/.ssh/preppa-prod -C "sokhib preppa"          # o'zingizniki (parol bilan)
ssh-keygen -t ed25519 -f ./prod-deploy -C "github-actions-deploy" -N ""      # GitHub Actions uchun
```

Serverda `/home/preppa/.ssh/authorized_keys` (egasi `preppa`, `700`/`600`):

```
ssh-ed25519 AAAA… sokhib preppa
command="/opt/preppa/ssh-deploy.sh",restrict ssh-ed25519 AAAA… github-actions-deploy
```

`restrict` port forwarding, agent, X11 va PTY'ni o'chiradi; `command=` kalit nima so'ramasin, faqat `ssh-deploy.sh`ni ishga tushiradi. U faqat 40 belgili hex sha'ni qabul qiladi, boshqa har qanday so'rov rad etiladi va `/opt/preppa/logs/ssh-deploy.log` hamda syslog'ga (`journalctl -t preppa-deploy`) yoziladi (`deploy/tests/ssh-deploy.sh`).

Host kaliti (GitHub'ga `PROD_SSH_KNOWN_HOSTS` uchun): serverda `ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub` barmoq izini ko'ring, o'z kompyuteringizda `ssh-keyscan -t ed25519 <server IP>` natijasining barmoq izi (`ssh-keyscan … | ssh-keygen -lf -`) bir xil ekanini tekshiring.

### 5.3. GitHub sozlamalari (repo → Settings)

GitHub Free'da private repo uchun environment secret va required reviewers yo'q, shuning uchun hammasi repository darajasida:

- Secrets → Actions: `PROD_SSH_KEY` (`prod-deploy` faylining ichi), `PROD_SSH_KNOWN_HOSTS` (`ssh-keyscan` qatori), `PROD_SSH_HOST` (IP), `PROD_SSH_USER` = `preppa`. Keyin `prod-deploy` faylini kompyuterdan o'chiring.
- Variables → Actions: `PROD_PLATFORM_BOT_USERNAME` (prod platforma boti, `@`siz), `PROD_LANDING_DOMAIN` (domen olingach), ixtiyoriy `PROD_LANDING_PRICE_MONTHLY`, `PROD_LANDING_CONTACT_PHONE`, `PROD_LANDING_CONTACT_TELEGRAM`, `PROD_LANDING_CF_ANALYTICS_TOKEN`, `PROD_LANDING_PAYMENT_APPS` (WLCM prod to'lovi ishlagan kuni, `DEPLOY.md` 9-bo'lim), `PROD_LANDING_LEGAL_OPERATOR`, `PROD_LANDING_LEGAL_TIN`, `PROD_LANDING_LEGAL_ADDRESS` (yurist matnni tasdiqlagach, `DEPLOY.md` 6.2: ularsiz saytda maxfiylik siyosati va shartlar sahifalari yo'q). Ular Caddy image'iga yig'ish paytida kiradi: o'zgartirgandan keyin `master`ga yangi commit (yoki ci.yml'ni qayta ishga tushirish) kerak.
- "Deploy production" workflow'i faqat `master`dan va faqat `sokhibjaynarov` bosganda ishlaydi (tugmaning o'zi tasdiq).

### 5.4. Cloudflare Tunnel

Cloudflare Zero Trust → Networks → Tunnels → Create (Cloudflared, remotely managed), nomi masalan `preppa-prod`. Token `.env`dagi `CLOUDFLARE_TUNNEL_TOKEN`ga. Konnektorni serverga o'rnatmang: u compose ichidagi `cloudflared` konteyneri. Public hostname'lar domen olingach qo'shiladi (`DEPLOY.md` → "Domen olingach"). cloudflared serverdan tashqariga ulanadi (7844 port, QUIC/HTTP2), UFW'da kiruvchi port kerak emas.

### 5.5. `.env` va skriptlar

```bash
# Egasining kompyuterida: deploy/prod/.env.example dan to'ldirilgan nusxa.
scp -i ~/.ssh/preppa-prod prod.env preppa@<server>:/opt/preppa/.env
# Serverda (preppa):
chmod 600 /opt/preppa/.env
```

`update.sh` va `ssh-deploy.sh` birinchi marta image'dan olinadi (keyin har muvaffaqiyatli deploy ularni o'zi yangilaydi). Birinchi image uchun qisqa muddatli PAT kerak (`DEPLOY.md` → "Qo'lda deploy"):

```bash
docker login ghcr.io -u sokhibjaynarov              # parol o'rniga PAT (read:packages, 1 kunlik)
sha=<master'dagi yashil commit, 40 belgi>
docker pull ghcr.io/sokhibjaynarov/preppa-api:$sha
id=$(docker create ghcr.io/sokhibjaynarov/preppa-api:$sha)
docker cp "$id:/deploy/update.sh" /opt/preppa/update.sh
docker cp "$id:/deploy/ssh-deploy.sh" /opt/preppa/ssh-deploy.sh
docker rm "$id"
chmod 755 /opt/preppa/update.sh /opt/preppa/ssh-deploy.sh
/opt/preppa/update.sh $sha                        # birinchi deploy
docker logout ghcr.io
```

Keyin PAT'ni GitHub'da o'chiring. `.env`ning to'liq nusxasini parol menejeriga saqlang: zaxirada u yo'q (`DEPLOY.md` 3-bo'lim).

### 5.6. GitHub: `master` va `staging` himoyasi (egasi, bir marta)

Nima qayerda bor (GitHub hujjatlari, 2026-12-23):

| | Ochiq repo | Yopiq repo, GitHub Free | Yopiq repo, GitHub Pro |
| --- | --- | --- | --- |
| Branch qoidalari ([rulesets](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-rulesets/about-rulesets)) | bor | yo'q | bor |
| [Secret scanning](https://docs.github.com/en/code-security/secret-scanning/introduction/about-secret-scanning) va push protection | bor, bepul | yo'q | yo'q: yopiq repo'da faqat tashkilot hisobiga beriladi (GitHub Team va pullik Secret Protection) |

Ya'ni repo yopilgach branch'lar faqat GitHub Pro bilan himoyalangan qoladi, kalitlarni esa CI o'zi qidiradi (`DEPLOY.md` 8.1). Buyruqlar Git Bash uchun (`gh auth login` qilingan, repo egasining hisobi).

**1. Branch qoidalari.** `master` va `staging`ga faqat PR orqali, CI yashil bo'lgach, merge commit bilan kiriladi; ularni o'chirib ham, force push qilib ham bo'lmaydi. Istisno yo'q, egasi uchun ham:

```bash
gh api --method POST repos/sokhibjaynarov/preppa/rulesets --input - --jq ._links.html.href <<'JSON'   # qoidalar sahifasini chiqaradi
{
  "name": "master va staging",
  "target": "branch",
  "enforcement": "active",
  "bypass_actors": [],
  "conditions": { "ref_name": { "include": ["refs/heads/master", "refs/heads/staging"], "exclude": [] } },
  "rules": [
    { "type": "deletion" },
    { "type": "non_fast_forward" },
    { "type": "pull_request", "parameters": {
      "allowed_merge_methods": ["merge"],
      "required_approving_review_count": 0,
      "dismiss_stale_reviews_on_push": false,
      "require_code_owner_review": false,
      "require_last_push_approval": false,
      "required_review_thread_resolution": false } },
    { "type": "required_status_checks", "parameters": {
      "strict_required_status_checks_policy": false,
      "required_status_checks": [
        { "context": "Backend build and test", "integration_id": 15368 },
        { "context": "Web miniapp", "integration_id": 15368 },
        { "context": "Web admin", "integration_id": 15368 },
        { "context": "Web landing", "integration_id": 15368 },
        { "context": "Docker Compose smoke test", "integration_id": 15368 } ] } }
  ]
}
JSON
gh api repos/sokhibjaynarov/preppa/rules/branches/staging --jq '.[].type'   # to'rt qator: deletion, non_fast_forward, pull_request, required_status_checks
```

- Tasdiq (review) soni 0: GitHub'da o'z PR'ingizni o'zingiz tasdiqlay olmaysiz.
- `strict…` (PR branch'i eng yangi bo'lsin) `false`: aks holda har relizdan keyin `master`dagi merge commit avval `staging`ga qaytarilishi kerak bo'lardi.
- "Deploy rollback test" bu ro'yxatga qo'shilmaydi: u faqat `deploy/**` yoki `ci.yml` o'zgarganda ishlaydi, qolgan PR'larni esa GitHub uni kutib to'sib qo'yardi. `15368` — GitHub Actions: tekshiruvni boshqa ilova "yashil" deb yoza olmaydi.
- CI ishlay olmay qolsa (daqiqalar tugagan) hech bir PR merge bo'lmaydi. Kutib bo'lmasa: Settings → **Rulesets** → "master va staging" → Enforcement status: **Disabled**, merge'dan keyin yana **Active**.
- Repo yopilgandan yoki tarif almashgandan keyin ikkinchi buyruqni takrorlang: to'rt qator chiqmasa, qoidalar ishlamayapti.

**2. Secret scanning va push protection.** Repo ochiq paytida yoqing: GitHub butun tarixni ham tekshiradi. Topilgani repo'ning **Security and quality** bo'limida chiqadi, keyin nima qilish: `DEPLOY.md` 8.1. Push test qiymati uchun to'silsa, xabardagi havolada "It's used in tests"ni tanlang.

```bash
gh api --method PATCH repos/sokhibjaynarov/preppa --input - --jq .security_and_analysis <<'JSON'
{ "security_and_analysis": { "secret_scanning": { "status": "enabled" }, "secret_scanning_push_protection": { "status": "enabled" } } }
JSON
```

**3. "Automatically delete head branches" o'chiq turadi** (Settings → General → Pull Requests): reliz PR'ining branch'i `staging`ning o'zi, merge'dan keyin GitHub uni ham o'chirardi, yopiq repo'da Free bilan esa 1-qadamdagi qoida ham to'xtatmaydi. Reliz PR'i `--delete-branch`siz merge qilinadi. Tekshirish: `gh api repos/sokhibjaynarov/preppa --jq .delete_branch_on_merge` → `false`.

## 6. Tashqi kuzatuv (boshqa mashinada)

Hamma ogohlantirish API'ning o'zidan chiqadi: server, tunnel yoki API to'xtasa, xabar ham bo'lmaydi. Shuning uchun boshqa mashina, uydagi test server (`docs/DEPLOY-TEST.md`, 11-bo'lim), har 5 daqiqada production'ni tashqaridan, oddiy tashrif buyuruvchidek so'raydi (`deploy/monitor/uptime-check.sh`): `https://<API_DOMAIN>/health/ready` (Caddy, API, PostgreSQL), `/health` va uchta sayt. Ketma-ket ikki marta javob bermagan manzil uchun bitta Telegram xabari keladi (birga yiqilganlari bitta xabarda), tiklanganda yana bitta. Telegram qabul qilmagan xabar keyingi tekshiruvda yuboriladi; uydagi internetning o'zi uzilib qolsa xabar kelmaydi.

O'rnatish (uy serverida, `~/preppa-server` egasi nomidan; `enable-linger` u yerda allaqachon yoqilgan):

1. **Bot.** BotFather'da faqat shu ish uchun yangi bot yarating va unda **Start** bosing. Platforma botining tokenini bu yerga ko'chirmang: u faqat production serverida turadi.
2. **Sozlama fayli.** `CHAT_ID` — sizning Telegram id'ingiz (production `.env`dagi `OWNER_TELEGRAM_ID`), domenlar production `.env`dagidek:

   ```bash
   install -d -m 700 ~/.config/preppa-uptime
   ( umask 077; cat > ~/.config/preppa-uptime/env ) <<'ENV'
   BOT_TOKEN=
   CHAT_ID=
   API_DOMAIN=api.preppa.uz
   APP_DOMAIN=app.preppa.uz
   ADMIN_DOMAIN=admin.preppa.uz
   LANDING_DOMAIN=preppa.uz
   ENV
   nano ~/.config/preppa-uptime/env
   ```

   Token faqat shu faylda: repoda, logda va jarayonlar ro'yxatida ko'rinmaydi. Faylni boshqa foydalanuvchi o'qiy olsa skript ishlamaydi (`chmod 600`).
3. **Sinov:** `~/preppa-server/deploy/monitor/uptime-check.sh --test` beshta `ok` chiqarsin va Telegram'ga sinov xabari kelsin. `Telegram answered 401`: token xato; `400` yoki `403`: `CHAT_ID` xato yoki Start bosilmagan. Manzilning o'zi `403` bersa, Cloudflare'ning Bot Fight Mode'i tekshiruvni robot deb to'sgan: pastdagi muqobilni ishlating.
4. **Timer:**

   ```bash
   mkdir -p ~/.config/systemd/user
   cp ~/preppa-server/deploy/systemd/preppa-uptime.{service,timer} ~/.config/systemd/user/
   systemctl --user daemon-reload
   systemctl --user enable --now preppa-uptime.timer
   systemctl --user list-timers preppa-uptime*       # keyingi tekshiruv
   journalctl --user -u preppa-uptime --since today  # nima javob bermagani
   ```

Xabardagi javob nimani bildiradi:

| Javob | Qayerdan qidirish |
| --- | --- |
| hamma manzil `530` | tunnel uzilgan: server o'chgan (Eskiz paneli) yoki `cloudflared` to'xtagan (`dc ps`) |
| hamma manzil `502` | tunnel bor, Caddy javob bermayapti (`dc logs --tail 200 caddy`) |
| `/health` va `/health/ready`, saytlar ochiq | API to'xtagan (`dc logs --tail 200 api`) |
| faqat `/health/ready` | API ishlayapti, PostgreSQL javob bermayapti (`dc logs --tail 200 postgres`) |
| `javob yo'q (curl …)` | 6: domen topilmadi, 7: ulanib bo'lmadi, 28: 20 soniyada javob kelmadi, 35 yoki 60: sertifikat |

**Skriptsiz muqobil: [UptimeRobot](https://uptimerobot.com).** Uy kompyuteriga bog'liq emas: uyda svet yoki internet bo'lmasa ham ishlaydi. Bepul tarifda 50 ta monitor, 5 daqiqalik oraliq, xabar e-mail'ga keladi, Telegram faqat pullik tarifda (2026-12-22 holati). To'rtta monitor yetadi: `https://<API_DOMAIN>/health/ready` uchun **Keyword** turi, kalit so'z `Healthy`; uchta sayt uchun **HTTP(s)**. Ikkalasini birga yoqsa ham bo'ladi.

## 7. O'zgarishlar jurnali

| Sana | Kim | Nima |
| --- | --- | --- |
| 2026-12 | Sokhib | Ubuntu 24.04, SSH faqat kalit, UFW (OpenSSH), fail2ban, unattended-upgrades, Docker CE + compose v5.8.1, log rotation 10m × 3 |
| 2026-12 | Sokhib | Swap: provayderning 512 MB `/swapfile`i 2 GB'ga almashtirildi |
| 2026-12-15 | Claude (egasining ruxsati bilan, root SSH orqali) | 5.1: `preppa` foydalanuvchisi (`docker` guruhida), `/opt/preppa`, `/var/lib/preppa/backups`, `/etc/preppa/backup-mirror`. Tekshirildi: `sshd -T` → `permitrootlogin without-password`, `passwordauthentication no`; UFW faqat 22/tcp |
| 2026-12-15 | Claude | 5.2: `preppa`ning `authorized_keys`: egasining kaliti (root'niki bilan bir xil, alohida `preppa-prod` yaratilmadi) va `github-actions-deploy` (`command="/opt/preppa/ssh-deploy.sh",restrict`; boshqa buyruq bajarilmasligi sinab ko'rildi). Host kaliti `ssh-keyscan`, serverning o'z `.pub`i va lokal `known_hosts` bilan solishtirildi (ED25519 `SHA256:r7mH6QmI…`) |
| 2026-12-15 | Claude | 5.3: secrets `PROD_SSH_KEY`, `PROD_SSH_KNOWN_HOSTS`, `PROD_SSH_HOST`, `PROD_SSH_USER`; variables `PROD_PLATFORM_BOT_USERNAME=preppauz_bot`, `PROD_LANDING_DOMAIN=preppa.uz`. Deploy kalitining lokal nusxasi o'chirildi |
| 2026-12-15 | Claude | 5.5: `/opt/preppa/.env` (600, `preppa`) serverda yaratildi: Postgres paroli, `TELEGRAM_TOKEN_ENCRYPTION_KEY`, `JWT_SIGNING_KEY` serverning o'zida `openssl rand` bilan; domenlar `preppa.uz`; `OWNER_TELEGRAM_ID`. Egasi to'ldiradi: `TELEGRAM_PLATFORM_BOT_TOKEN`, `CLOUDFLARE_TUNNEL_TOKEN`, `BACKUP_AGE_RECIPIENT` (uchalasi majburiy); R2 keyinroq |
| 2026-12-16 | Claude, egasi | R2: egasi bucket'lar (`preppa` + `img.preppa.uz`, yopiq `preppa-receipts` 100 kunlik lifecycle) va tokenni yaratdi, kalitlarni `/root/preppa-r2.sh` bilan kiritdi (bucket'larni sinab, keyin `.env`ga yozadi; `RECEIPTS_ENCRYPTION_KEY` serverda yaratildi, nusxasi egasida). Landing variable'lari, `images` qayta yig'ildi, `update.sh cfcd7b3… --force`; `receipt-store-check` Succeeded |
