# Test serveri: sozlash va deploy

Oracle Cloud Always Free'dagi test serveri: API, Mini App va admin panel bitta serverda, `master`ga merge bo'lganda o'zi yangilanadi. Dizayn: `docs/superpowers/specs/2026-12-05-test-server-deploy-design.md`.

> **Faqat test ma'lumotlari.** Server xorijda. Haqiqiy mijozlarning ismi, telefoni va manzili O'zbekistondagi serverda turishi kerak (SPEC "Hosting"). Bu serverga faqat o'zingiz va sinovchilar kiradi.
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
git clone git@github.com:sokhibjaynarov/oshpazim.git ~/oshpazim
```

## 5. DNS

Domeningizda uchta A yozuvi, hammasi server IP'siga: masalan `oshpazim-api`, `oshpazim-app`, `oshpazim-admin`.

DNS Cloudflare'da bo'lsa: **DNS only** (kulrang bulut). Caddy sertifikatni Let's Encrypt'dan o'zi oladi; Cloudflare proxy'si bilan buning uchun qo'shimcha sozlash kerak bo'lardi.

## 6. `deploy/.env`

```bash
cd ~/oshpazim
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
| `API_DOMAIN`, `APP_DOMAIN`, `ADMIN_DOMAIN` | uchta subdomen |
| `TELEGRAM_WEBHOOK_BASE_URL` | `https://<API_DOMAIN>` |
| `MINIAPP_URL` | `https://<APP_DOMAIN>` |
| `ADMIN_URL` | `https://<ADMIN_DOMAIN>` |
| `R2_*` | ixtiyoriy (bo'lmasa rasm yuklash 503) |

## 7. Birinchi ishga tushirish

```bash
cd ~/oshpazim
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
echo "command=\"$HOME/oshpazim/deploy/deploy.sh\",restrict $(cat ~/.ssh/github_actions.pub)" >> ~/.ssh/authorized_keys
cat ~/.ssh/github_actions        # DEPLOY_SSH_KEY ga nusxalang
rm ~/.ssh/github_actions ~/.ssh/github_actions.pub   # private kalit serverda qolmasin
```

```bash
# o'z kompyuteringizda
ssh-keyscan <server-ip>          # DEPLOY_KNOWN_HOSTS ga
```

GitHub → repo → Settings:
- **Environments → New environment** `test-server`:
  - **Deployment branches and tags → Selected branches and tags** → faqat `master`. Aks holda har qanday branch'dagi workflow kalitni o'qiy olardi.
  - Environment secrets:
    - `DEPLOY_SSH_KEY` — yuqoridagi private kalit;
    - `DEPLOY_KNOWN_HOSTS` — `ssh-keyscan` chiqishi;
    - `DEPLOY_HOST` — server IP;
    - `DEPLOY_USER` — `deploy`.
- **Secrets and variables → Actions → Variables** → `DEPLOY_ENABLED` = `true`.

Shundan keyin `master`ga har merge: CI (build, test, smoke) yashil bo'lsa, `Deploy to the test server` job'i serverda `deploy/deploy.sh <commit>`ni ishga tushiradi (image'larni yig'adi, migratsiyalar API startida qo'llanadi, health tekshiriladi). Job qizil bo'lsa, server oldingi konteynerlarda qolishi mumkin: `docker compose -f deploy/docker-compose.yml logs api`.

Deploy'ni vaqtincha o'chirish: `DEPLOY_ENABLED` ni `false` qiling.

## 10. Domenni almashtirish

1. Yangi domenda uchta A yozuvi (5-band).
2. `deploy/.env`da `API_DOMAIN`, `APP_DOMAIN`, `ADMIN_DOMAIN`, `TELEGRAM_WEBHOOK_BASE_URL`, `MINIAPP_URL`, `ADMIN_URL`.
3. `docker compose -f deploy/docker-compose.yml up -d --build --wait`. Caddy yangi sertifikat oladi; API platforma botini yangi webhook'ga ulaydi va oshpaz botlarining webhook va Mini App tugmasini o'zi yangilaydi (`BotLinksReconciler`).
4. BotFather: `/setdomain` yangi admin domeniga, oshpaz botlarining Main Mini App manzillari (8-band).

Eski xabarlardagi Mini App tugmalari eski domenda qoladi.
