# Production deploy — reja (2026-12-12)

Egasi rejani 2026-12-12 da tasdiqlagan. SPEC: "Qurish tartibi" 19b, "Qabul mezonlari" → "Production deploy", "Background job'lar" (NightlyBackup, ResourceCheck). Branch `prod-deploy`.

## Egasining qarorlari

- Server: Eskiz VPS (Toshkent), Ubuntu 24.04, KVM, 2 vCPU, 2 GB RAM, 2 GB swap, 40 GB NVMe; 30 Mbit/s internet, 200 Mbit/s TAS-IX. Root, SSH faqat kalit bilan, UFW (faqat OpenSSH), fail2ban, unattended-upgrades, Docker CE + compose v5.8.1, json-file log rotation 10m × 3.
- Image'lar faqat GitHub Actions'da yig'iladi (GHCR, `:<sha>`). Serverda build yo'q; serverda repo nusxasi ham yo'q: compose fayli va skriptlar API image'ida (`/deploy`).
- Compose'da tashqariga port yo'q; kirish faqat Cloudflare Tunnel orqali.
- `mem_limit`: api 700M, postgres 600M, caddy 128M, cloudflared 128M; API `DOTNET_gcServer=0`. Postgres: `shared_buffers=256MB`, `effective_cache_size=768MB`, `work_mem=4MB`, `maintenance_work_mem=64MB`, `max_connections=40`.
- Rasm qayta ishlash: `ImageGate` allaqachon 2 ta (o'zgarish yo'q, test bilan tasdiqlanadi).
- RAM yoki disk 80% dan oshsa owner'ga xabar, `alert_throttles` bilan (6 soatda bir marta).
- A1: `oshpazim` foydalanuvchisi (`docker` guruhi, sudo'siz).
- B1 (GitHub Free uchun): `workflow_dispatch` tugmasi tasdiqning o'zi; environment yo'q, SSH kaliti repository secret'da; job faqat `refs/heads/master` va `github.actor == sokhibjaynarov`; serverda qo'lda `update.sh <sha>` ham ishlaydi.
- C1: deploy job'ining `GITHUB_TOKEN`i (`packages: read`) SSH stdin orqali; pull'dan keyin `docker logout`. Qo'lda deploy: qisqa muddatli `read:packages` PAT bilan login → pull → logout. Rollback lokal image bilan.
- SSH majburiy buyrug'i: `SSH_ORIGINAL_COMMAND` faqat 40 belgili hex sha; boshqasi rad etiladi va log'ga yoziladi (test bilan).
- `migrate`, `backup`, `check-webhook` CLI buyruqlari Hangfire va hosted service'larsiz, kichik pool bilan.
- NightlyBackup: pg_dump + age; R2'ga emas (yuridik masala); serverda 7 kun; ikkinchi joy (uy serveri, Tailscale) sozlama bilan yoqiladi. age kalit jufti egasining kompyuterida yaratiladi, serverda faqat recipient.
- Ikkinchi joy ulanmaguncha: zaxirani egasining kompyuteriga `scp` bilan yuklab olish, oylik tiklash sinovining bir qismi.
- Prod bo'sh bazadan boshlanadi. Landing Caddy image'ida qoladi. Tile proxy — alohida PR.
- Actions daqiqalari: rollback testi faqat `deploy/` yoki workflow o'zgarganda va qo'lda; `images` job faqat `master` push'ida.

## Ulanishlar budjeti (`max_connections = 40`)

| Kim | Ulanish |
| --- | --- |
| API (`NpgsqlDataSource`, `Maximum Pool Size=16`) | ≤ 16 |
| Hangfire (`Jobs:MaxPoolSize`, alohida pool) | ≤ 8 |
| One-off `backup` / `migrate` / `check-webhook` (pool 2, ketma-ket) | ≤ 2 |
| `pg_dump` (backup ichida) | 1 |
| `superuser_reserved_connections` (Postgres standarti) | 3 |
| Qo'lda `psql` | 1 |
| **Jami, eng yomon holatda** (eski API ishlab turganda one-off) | **31** |

`up` eski API konteynerini to'xtatib yangisini ishga tushiradi, ikkita API bir vaqtda turmaydi.

## Actions daqiqalari (taxminan, 2026-12-10 dagi master run bo'yicha, har job yuqoriga yaxlitlanadi)

| Job | Daqiqa |
| --- | --- |
| Backend build va test | 6 |
| Web miniapp | 8 |
| Web admin | 2 |
| Web landing | 2 |
| Compose smoke (+ zaxira/tiklash qadami) | 6 |
| Images (api + caddy, buildx GHA kesh) | ~7 |
| **Bitta master push** | **~31** |
| PR push (images'siz) | ~24 |
| Rollback testi (faqat `deploy/**` yoki workflow o'zgarsa) | ~8 |
| Deploy production (tugma) | ~2 |

Oyiga 2000 daqiqa ≈ 60 ta master push yoki 80 ta PR push.

## Vazifalar (har biri alohida commit)

1. SPEC/HANDOFF: zaxira qarori, landing Caddy'da, qadam nomi, tile proxy alohida, qabul mezonlari; shu reja.
2. CLI buyruqlari (`migrate`, `backup`, `check-webhook`), Hangfire pool chegarasi.
3. NightlyBackup: `DatabaseBackups`, saqlash muddati, ikkinchi joy, `owner.backup_failed`/`owner.backup_mirror_failed`.
4. ResourceCheck: RAM, disk, eskirgan zaxira; `owner.memory_high`/`owner.disk_high`/`owner.backup_stale`.
5. API image: `postgresql-client-18`, `age`, `rsync`, `openssh-client`; `/deploy` to'plami.
6. `deploy/docker-compose.prod.yml` + CI'da `compose config` tekshiruvi.
7. `deploy/update.sh`, `deploy/ssh-deploy.sh` (majburiy buyruq), ularning testlari.
8. CI: `images` job, `deploy-production.yml`, `deploy-rollback-test.yml`, compose smoke'da zaxira → tiklash.
9. Hujjatlar: `docs/deploy/server-setup.md`, `docs/deploy/DEPLOY.md`, `CLAUDE.md`.
