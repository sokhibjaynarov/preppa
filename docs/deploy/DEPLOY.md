# Production deploy, zaxira va tiklash

SPEC: "Qurish tartibi" 19b "Production deploy", "Qabul mezonlari" → "Production deploy", "Background job'lar" (NightlyBackup, ResourceCheck). Serverni qo'lda sozlash: `docs/deploy/server-setup.md`. Reja va egasining qarorlari: `docs/superpowers/plans/2026-12-12-production-deploy.md`.

## 1. Qanday ishlaydi

Branch'lar (egasi 2026-12-13): ish `staging`ga PR bilan kiradi → uydagi test server o'zi yangilanadi (`docs/DEPLOY-TEST.md`); reliz — PR `staging` → `master` → image'lar → tugma.

```
master push (CI yashil) → images job → ghcr.io/sokhibjaynarov/preppa-api:<sha>, preppa-caddy:<sha>
"Deploy production" tugmasi → SSH (kalit faqat ssh-deploy.sh'ni ishga tushiradi) → /opt/preppa/update.sh <sha>
  pull → releases/<sha>/ (compose fayli image ichidan) → backup → migrate → up → /health/ready + webhook
  xato → oldingi reliz; muvaffaqiyat → faqat joriy va oldingi image qoladi (PostgreSQL va cloudflared'niki ham)
Tashqaridan: Cloudflare → tunnel (cloudflared) → caddy:80 → api:8080; serverda ochiq port yo'q
```

Serverdagi fayllar (`/opt/preppa`, egasi `preppa`):

| Yo'l | Nima |
| --- | --- |
| `.env` | sozlamalar va maxfiy kalitlar (600), namuna `deploy/prod/.env.example` |
| `update.sh`, `ssh-deploy.sh` | har muvaffaqiyatli deploy image'dan yangilaydi |
| `releases/<sha>/docker-compose.yml` | joriy va oldingi reliz |
| `state/current`, `state/previous` | joriy va oldingi sha |
| `logs/deploy.log`, `logs/ssh-deploy.log` | deploy natijalari; rad etilgan SSH so'rovlari |
| `/var/lib/preppa/backups` | shifrlangan zaxiralar (7 kun) |

Konteynerlarni qo'lda boshqarish (serverda, `preppa`):

```bash
cd /opt/preppa
export IMAGE_TAG=$(cat state/current)
alias dc='docker compose -p preppa --env-file .env -f releases/$IMAGE_TAG/docker-compose.yml'
dc ps
dc logs --tail 200 api
dc exec postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB"'
db() { dc exec -T postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -c "$1"' db "$1"; }   # bitta so'rov: db 'select count(*) from orders'
```

## 2. Deploy

**Qachon:** faqat kechqurun, yetkazish tugagandan keyin. `update.sh` 08:00–14:00 (Toshkent) oralig'ida `--force`siz rad etadi (BOSHLASH-2 §2). Deploy'dan keyin 5 daqiqalik tekshiruv: `/stats`, test oshpaz bilan test menyu va bitta buyurtma.

### 2.1. Tugma bilan (asosiy yo'l)

GitHub → Actions → "Deploy production" → Run workflow (branch `master`). Yashil `master` CI run'ining Summary sahifasida "✅ Prod'ga tayyor" bo'limi va shu tugmaga havola chiqadi. `sha` bo'sh bo'lsa, `master`ning oxirgi commiti olinadi; boshqa commit uchun 40 belgili sha kiriting. Image'lari GHCR'da bo'lishi kerak: ular faqat CI'si yashil `master` commitlari uchun yig'iladi.

Job faqat `master`dan va faqat `sokhibjaynarov` bosganda ishlaydi. U serverga faqat sha'ni yuboradi; GHCR uchun shu job'ning `GITHUB_TOKEN`i (`packages: read`, job tugagach yaroqsiz) stdin orqali boradi, `ssh-deploy.sh` u bilan vaqtinchalik Docker config'da login qiladi va pull'dan keyin o'chiradi.

Boshlangan deploy serverda oxirigacha boradi: workflow bekor qilinsa, vaqti tugasa yoki SSH uzilsa ham yangi reliz ishga tushadi yoki oldingisi qaytadi. Unda natija GitHub'da emas, serverda: `tail -n 40 /opt/preppa/logs/deploy.log` (oxirgi qator `deployed …` yoki `rolled back to …`). Tugaguncha qayta bosilgan tugma `another update.sh is running` deydi. Qo'lda ishga tushirilgan `update.sh` ham terminal yopilganda to'xtamaydi.

### 2.2. Qo'lda (zaxira yo'l)

Serverda doimiy GHCR tokeni yo'q (qaror C1). Qo'lda deploy uchun qisqa muddatli token:

1. GitHub → Settings → Developer settings → Personal access tokens → Tokens (classic) → Generate: faqat `read:packages`, muddati 1 kun. (Fine-grained token GHCR'da ishlamaydi.)
2. Serverda:

   ```bash
   docker login ghcr.io -u sokhibjaynarov        # Password: tokenni qo'ying
   /opt/preppa/update.sh <40 belgili sha>      # 08:00–14:00 da faqat --force bilan
   docker logout ghcr.io
   ```

3. GitHub'da tokenni o'chiring.

### 2.3. Qaytish (rollback)

- **Avtomatik:** yangi reliz sog'lom ko'tarilmasa yoki platforma botining webhook'i tekshiruvdan o'tmasa, `update.sh` oldingi relizni o'z compose fayli va lokal image'lari bilan qayta ishga tushiradi va 1 bilan chiqadi (tugma qizil bo'ladi).
- **Qo'lda:** `/opt/preppa/update.sh --rollback` oldingi relizni lokal image'lardan ishga tushiradi: pull yo'q, token kerak emas, migratsiya yo'q. `no older release here` desa, `state/previous` joriy relizning o'zini ko'rsatyapti (eski `update.sh` joriy relizni qayta deploy qilganda shunday yozgan): kerakli eski commit'ni sha'si bilan deploy qiling, keyingi yangi reliz bu holatni o'zi tuzatadi.
- **Baza avtomatik qaytarilmaydi.** Migratsiyalar orqaga mos (CLAUDE.md): eski reliz yangi sxema bilan ishlay oladi. Migratsiyaning o'zi yiqilsa, eski API ishlashda davom etadi; har migratsiya o'z tranzaksiyasida, yiqilgani qaytariladi, oldingilari qoladi. Bazani zaxiradan qaytarish kerak bo'lsa: 4-bo'lim.
- **Migratsiyaga kerak jadval band bo'lsa** `migrate` uni 3 soniya kutadi, chekinadi va 10 soniyadan keyin qayta urinadi (20 marta, ~4 daqiqa): sayt kutib qolmaydi, faqat deploy cho'ziladi. Logda `a table the migration needs is in use` qatori shu haqda. Oxirigacha bo'shamasa deploy xato bilan to'xtaydi va eski reliz ishlayveradi: jadvalni ushlab turgan so'rovni toping (7.1), keyin qayta deploy qiling.

### 2.4. `.env` o'zgarganda

Konteynerlar `.env`ni faqat qayta yaratilganda o'qiydi, shuning uchun joriy reliz qayta deploy qilinadi (serverda, `preppa`):

```bash
/opt/preppa/update.sh "$(cat /opt/preppa/state/current)" --force
```

- GHCR login kerak emas: image'lar serverda bor. `was not pulled: using the local image` qatori shu haqda, xato emas.
- Oldingi reliz va uning image'lari joyida qoladi: `--rollback` avvalgidek undan oldingi relizga qaytaradi.
- "Deploy production" tugmasi buni qilmaydi: joriy sha uchun `is already deployed` deydi va hech narsani o'zgartirmaydi.
- Yiqilsa, skript `undo the last change in /opt/preppa/.env` deydi: reliz o'sha-o'sha, xato `.env`da. O'zgarishni qaytaring va buyruqni takrorlang. Oldin `cp -p .env .env.old` qilib oling, sayt ishlagach `.env.old`ni o'chiring (unda ham kalitlar bor) va `.env`ning parol menejeridagi nusxasini yangilang (3-bo'lim).

## 3. Zaxira

- **NightlyBackup** har kuni 03:30 (Toshkent): `pg_dump --format=custom | age -r <recipient>` → `/var/lib/preppa/backups/preppa-nightly-YYYY-MM-DD.dump.age`. Xato bo'lsa owner'larga `owner.backup_failed` (sana bo'yicha bir marta), job Monitoring'da "Failed".
- **Deploy oldidan:** `update.sh` yangi image bilan xuddi shunday zaxira oladi: `preppa-predeploy-<vaqt>-<sha12>.dump.age`. Zaxira yiqilsa deploy to'xtaydi.
- **R2 nusxasi (egasi 2026-12-16):** `R2_BACKUP_BUCKET` berilgan bo'lsa har zaxira (kechki va deploy oldidagi) xuddi shu shifrlangan fayl bo'lib yopiq `preppa-backups` bucket'iga yuklanadi (3.4). Yuklanmasa serverdagi nusxa qoladi, owner'ga `owner.backup_offsite_failed` (6 soatda bir marta), kechki job "Failed"; deploy esa to'xtamaydi: yuklashni ko'pi bilan 3 daqiqa kutadi (`update.sh` logida `warning: … not uploaded to R2`). Keyingi kechki job oxirgi 7 kunning bucket'da yo'q fayllarini ham yuklaydi, qo'lda yuklash kerak emas; bucket'da bor fayl ustidan yozilmaydi.
- **Saqlash:** serverda 7 kun (eng oxirgisi hech qachon o'chmaydi), R2'da 30 kun (bucket'ning lifecycle qoidasi).
- **Kuzatuv:** oxirgi zaxira 26 soatdan eski bo'lsa `owner.backup_stale`; disk 80% dan oshsa `owner.disk_high` (6 soatda bir marta).
- **Fayllar** `640`, egasi API foydalanuvchisi (UID 1654), guruhi `preppa`: server buzilsa ham faqat recipient bor, ochib bo'lmaydi.
- **`.env` zaxirada yo'q:** har o'zgarishdan keyin `/opt/preppa/.env`ning to'liq nusxasini parol menejeriga saqlang. Undagi `TELEGRAM_TOKEN_ENCRYPTION_KEY`siz tiklangan bazadagi oshpaz botlarining tokenlari, `RECEIPTS_ENCRYPTION_KEY`siz R2'dagi cheklar ochilmaydi.

### 3.1. age kaliti (egasining kompyuterida, bir marta)

Kalit jufti serverda yaratilmaydi.

```bash
# Kompyuteringizda (age: https://github.com/FiloSottile/age; Ubuntu: apt install age, macOS: brew install age)
age --version
age-keygen -pq=false -o preppa-backup.key     # 1.3 dan eski age'da: age-keygen -o preppa-backup.key
#   Public key: age1…        ← shu qatorni .env'dagi BACKUP_AGE_RECIPIENT ga qo'ying
```

`-pq=false` age 1.4 va undan yangisida majburiy: usiz `age-keygen` post-quantum kalit (`age1pq1…`, ~2000 belgi) yaratadi. 1.3 dan eski age (Ubuntu 24.04 paketi: 1.1.1) bu bayroqni tanimaydi (`flag provided but not defined: -pq`), usiz ham kerakli kalitni yaratadi. API image'idagi `age` ham shu paket va post-quantum kalitni bilmaydi, API esa faqat X25519 recipient'ni (`age1` + 58 belgi) qabul qiladi va boshqasi bilan ishga tushmaydi (`BackupOptions.IsAgeRecipient`). To'g'ri kalit: maxfiy qator `AGE-SECRET-KEY-1…` (`-PQ-` emas).

- `preppa-backup.key` (`AGE-SECRET-KEY-1…`) — maxfiy kalit. Uni parol menejeriga (fayl yoki maxfiy eslatma sifatida) saqlang, keyin diskdan o'chiring. Kalit yo'qolsa, birorta zaxira ochilmaydi.
- Serverga faqat `age1…` (recipient) qo'yiladi: `BACKUP_AGE_RECIPIENT=age1…` `/opt/preppa/.env`da, keyin joriy reliz qayta deploy qilinadi (2.4; yoki keyingi reliz): API yangi sozlama bilan qayta yaratiladi.
- Recipient'ni tekshirish: `age-keygen -y preppa-backup.key` xuddi shu `age1…`ni chiqaradi.

### 3.2. Zaxirani o'z kompyuteringizga yuklab olish

Eng oson yo'l: Cloudflare → R2 → `preppa-backups` → kerakli fayl → **Download**. Server ishlamay qolganda ham shu yo'l qoladi. Serverdan to'g'ridan-to'g'ri:

```bash
scp -i ~/.ssh/preppa-prod "preppa@<server>:/var/lib/preppa/backups/preppa-nightly-$(date +%F).dump.age" ~/preppa-backups/
```

(Bugungi zaxira 03:30 da olinadi; boshqa kun uchun sanani almashtiring. Ro'yxat: `ssh -i ~/.ssh/preppa-prod preppa@<server> ls -l /var/lib/preppa/backups`.)

### 3.3. Ikkinchi joy (uy serveri, Tailscale) — ixtiyoriy

Sozlama bilan yoqiladi, kod tayyor. Production server uydagi nusxalarni o'chira ham, o'qiy ham olmaydi.

1. Ikkala serverda Tailscale; uy serverining Tailscale IP'si (`100.x.y.z`).
2. Uy serverida `preppa-backup` foydalanuvchisi, papka (masalan `/srv/preppa-backups`), `rrsync` (rsync paketida). `authorized_keys`:

   ```
   command="rrsync -wo /srv/preppa-backups",restrict ssh-ed25519 AAAA… preppa-prod-backup
   ```

   `-wo` — faqat yozish. Eski nusxalarni uy serveri o'zi tozalaydi (masalan cron: `find /srv/preppa-backups -name '*.dump.age' -mtime +60 -delete`).
3. Production serverida (root): `ssh-keygen -t ed25519 -N "" -C preppa-prod-backup -f /etc/preppa/backup-mirror/id_ed25519`; `ssh-keyscan -t ed25519 100.x.y.z > /etc/preppa/backup-mirror/known_hosts` (barmoq izini uy serverida tekshiring); `chown -R 1654:1654 /etc/preppa/backup-mirror; chmod 600 /etc/preppa/backup-mirror/*`.
4. `.env`: `BACKUP_MIRROR_TARGET=preppa-backup@100.x.y.z:` → joriy relizni qayta deploy qiling (2.4).
5. Keyingi kechada nusxa uy serverida paydo bo'ladi. Xato bo'lsa `owner.backup_mirror_failed` (6 soatda bir marta); serverdagi nusxa baribir qoladi.

### 3.4. R2 nusxasi (bir marta)

1. Cloudflare → R2 → **Create bucket** `preppa-backups`: public access yo'q, custom domen yo'q.
2. Bucket → Settings → **Object lifecycle rules** → Add rule: butun bucket, **Delete uploaded objects after 30 days**.
3. Bucket → Settings → **Bucket lock rules** (bo'lsa) → butun bucket, 30 kun: token o'g'irlansa ham zaxirani o'chirib yoki ustidan yozib bo'lmaydi. Qulf muddati lifecycle'dan oshmasin.
4. R2 → Manage API tokens: production token'iga `preppa-backups`ni qo'shing (Object Read & Write). Token tahrirlanmasa, uchala bucket (`preppa`, `preppa-receipts`, `preppa-backups`) uchun yangi token yarating va serverda `bash /root/preppa-r2.sh` bilan kalitlarni almashtiring.
5. Serverda `/opt/preppa/.env`: `R2_BACKUP_BUCKET=preppa-backups` → joriy relizni qayta deploy qiling (2.4). Deploy oldidagi zaxira darhol R2'ga yuklanadi: `update.sh` logida `uploaded to R2` qatori, bucket'da `preppa-predeploy-…` fayli.

## 4. Bazani zaxiradan tiklash (qo'lda)

Faqat haqiqiy kerak bo'lganda va egasining qarori bilan. Barcha joriy ma'lumot zaxira holatiga qaytadi.

**Serverning o'zi yo'qolgan bo'lsa**, avval yangisini `docs/deploy/server-setup.md` bo'yicha tayyorlang (2–5-bo'limlar): `.env` parol menejeridagi nusxadan, keyin birinchi deploy (5.5). So'ng shu bo'lim, zaxira R2'dan (3.2). Yangi serverning IP'si boshqa: GitHub'dagi `PROD_SSH_HOST` va `PROD_SSH_KNOWN_HOSTS` (`server-setup.md` 5.3), WLCM whitelist'i (9-bo'lim) ham almashadi.

1. **Kerakli zaxirani tanlang** va o'z kompyuteringizga oling (3.2: R2'dan yoki serverdan).
2. **Kompyuteringizda oching:**

   ```bash
   age --decrypt --identity preppa-backup.key --output preppa.dump preppa-nightly-YYYY-MM-DD.dump.age
   ```

   (`preppa-backup.key` parol menejeridan vaqtincha; ishdan keyin o'chiring. age 1.4 va undan yangisining `warning: … quantum computer` qatori xato emas.)
3. **Serverga yuboring:** `scp -i ~/.ssh/preppa-prod preppa.dump preppa@<server>:/tmp/preppa.dump`.
4. **Serverda** (`preppa`, 1-bo'limdagi `dc` va `db` bilan; `no such service: commands` desa reliz eski, `commands` o'rniga `api` yozing):

   ```bash
   dc stop cloudflared caddy api                              # mijozlar va webhook'lar to'xtaydi
   dc run --rm -T --no-deps commands backup --label before-restore # hozirgi holatning zaxirasi
   # Zaxiradan keyin to'langan hisob-fakturalar, 6-qadam uchun (vaqt o'rniga zaxira olingan vaqtni yozing; kechkisi 03:30):
   db "select i.id, c.display_name as oshpaz, i.period_start as davr, i.amount as summa, i.method as usul, i.paid_at as tolangan from invoices i join cooks c on c.id = i.cook_id where i.paid_at > '2026-12-22 03:30+05' order by i.paid_at" | tee ~/paid-after-backup.txt
   dc exec -T postgres sh -c 'dropdb -U "$POSTGRES_USER" --force "$POSTGRES_DB" && createdb -U "$POSTGRES_USER" "$POSTGRES_DB"'
   dc exec -T postgres sh -c 'pg_restore -U "$POSTGRES_USER" -d "$POSTGRES_DB" --no-owner --no-privileges --exit-on-error' < /tmp/preppa.dump
   dc run --rm -T --no-deps commands migrate                  # doim: yangi migratsiyalar va API rolining huquqlari (7.2)
   dc up -d --wait
   dc exec -T caddy sh -c 'wget -q -O - --header "Host: $API_DOMAIN" http://127.0.0.1/health/ready'
   rm /tmp/preppa.dump
   ```

5. Kompyuteringizdagi ochilgan `preppa.dump`ni o'chiring. Admin panelda Monitoring va `/stats` ni tekshiring.
6. **Zaxiradan keyingi to'lovlarni solishtiring (WLCM va qo'lda belgilanganlar).** Tiklangan bazada bu hisob-fakturalar yana to'lanmagan, oshpaz esa pulni bergan: unga eslatma boradi va u ikkinchi marta to'lashi mumkin. Shu kuni, ertalabki eslatmalardan (09:00) oldin:
   1. 10 daqiqa kuting. Zaxira olinganda WLCM'da ochiq turgan buyurtmalarni `wlcm-reconcile` o'zi so'raydi va to'langanini yozadi (Monitoring'da u yashil bo'lsin).
   2. `~/paid-after-backup.txt`dagi har qatorni admin panelda oching: Billing → **Hisob-fakturalar** → shu oshpaz va davr. To'lanmagan bo'lsa **To'landi**, usul ro'yxatdagidek (Click va Payme'dan boshqa ilovaga Karta); oshpazga to'lov xabari yana bir marta boradi. Hisob-faktura ko'rinmasa, u zaxiradan keyin yaratilgan: `generate-invoices` 03:00 da qayta yaratadi (kutmaslik uchun Hangfire → Recurring jobs → `generate-invoices` → Trigger now), keyin belgilang.
   3. WLCM kabinetidagi to'langan buyurtmalarni zaxira vaqtidan hozirgacha ko'rib chiqing. Bizniki `preppa-inv-` bilan boshlanadi, keyin hisob-faktura raqami (`preppa-inv-123`, takroriy urinishda `preppa-inv-123-r1`). Yuqoridagi ro'yxatda yo'g'i — server to'xtab turganda kelgan to'lov; ro'yxatni olib bo'lmagan bo'lsa (baza o'qilmagan), shu yerdagi hammasi. Kimniki ekani: `db "select i.id, c.display_name, i.period_start, i.amount, i.status from invoices i join cooks c on c.id = i.cook_id where i.id in (123, 124)"`. Summa va davr ham mos kelsin: zaxiradan keyin yaratilgan hisob-fakturaning raqami endi boshqa oshpazniki bo'lishi mumkin, mos kelmasa belgilamang, oshpazdan so'rang.
   4. Keyinroq `owner.wlcm_orphan` xabari kelsa ("lekin u bazada topilmadi"), bu ham shunday to'lov: 3-qadamdagidek toping va belgilang.

Telegram'ga yuborilmay qolgan xabarlar (outbox) zaxira vaqtidagi holatda qaytadi; zaxiradan keyingi buyurtmalar yo'qoladi — oshpazlarni ogohlantiring.

**Zaxira 2026-12-18 17:21 dan oldin olingan bo'lsa** (R2'da 2027-yil 17-yanvargacha bor), `migrate` uni rad etadi va hech narsani o'zgartirmaydi: `The migration history of this database stops at …`. Unga yetishmaydigan migratsiya oxirgi marta `4b06e76` relizida bor. 4-qadamdagi `migrate` qatorini avval boshiga `IMAGE_TAG=4b06e76bd7190272f8308cc61c1d0e781874c2b1` qo'yib, keyin o'zini bajaring (bu image serverda bo'lmasa, oldin 2.2 dagidek `docker login`).

## 5. Oylik tiklash sinovi

Har oy (SPEC "Texnik talablar" → "Zaxira"), egasining kompyuterida, Docker bilan. Buyruqlar Linux, macOS, WSL va Windows'dagi Git Bash uchun, PowerShell'da ishlamaydi. Kalit faqat sizda, shuning uchun buni boshqa hech kim qila olmaydi; birinchi sinovgacha haqiqiy zaxiraning ochilishi isbotlanmagan hisoblanadi.

1. Oxirgi kechagi zaxirani R2'dan yuklab oling (3.2): shu bilan R2 nusxasi ham tekshiriladi.
2. Oching (4-bo'lim, 2-qadam).
3. Toza PostgreSQL 18 ga tiklang va sanang:

   ```bash
   docker run -d --name restore-check -e POSTGRES_PASSWORD=check -e POSTGRES_DB=restored \
     -e POSTGRES_INITDB_ARGS="--encoding=UTF8 --locale-provider=icu --icu-locale=und" postgres:18.7-trixie
   until docker exec restore-check pg_isready -q -h 127.0.0.1; do sleep 1; done
   docker exec -i restore-check pg_restore -U postgres -d restored --no-owner --no-privileges --exit-on-error < preppa.dump
   docker exec restore-check psql -U postgres -d restored -c \
     'select (select max(migration_id) from "__EFMigrationsHistory") as migration, (select count(*) from cooks) as cooks, (select count(*) from orders) as orders, (select max(created_at) from orders) as last_order'
   docker rm -fv restore-check   # -v: bazasi bilan birga, usiz mijozlar ma'lumoti kompyuterda ochiq qoladi
   rm preppa.dump
   ```

4. Belgilang:

   - [ ] Fayl R2'dan yuklandi (serverdan emas) va hajmi oldingi kunlarnikiga yaqin.
   - [ ] `age --decrypt` parol menejeridagi kalit bilan ochdi.
   - [ ] `pg_restore` xatosiz tugadi.
   - [ ] `migration` oxirgi relizniki, oshpazlar va buyurtmalar soni admin paneldagidek.
   - [ ] `last_order` zaxira kunidan yoki undan bir kun oldin (dam olish kunlarini hisobga oling).
   - [ ] `restore-check` konteyneri, `preppa.dump` va kalit fayli kompyuterdan o'chirildi.

5. Natijani shu jadvalga yozing (PR bilan). Bitta band ham o'tmasa natija "o'tmadi": sababini yozing, tuzating va shu haftaning o'zida qaytadan sinang.

   | Sana | Zaxira fayli | Oshpaz / buyurtma soni | Natija |
   | --- | --- | --- | --- |
   | (birinchi sinov kutilmoqda) | | | |

CI har PR'da xuddi shu yo'lni test kaliti bilan tekshiradi (`deploy/tests/backup-restore.sh`), lekin haqiqiy kalit va haqiqiy zaxira bilan sinovni faqat siz qila olasiz.

## 6. Domen olingach

Rejada domen o'rniga sozlama qiymatlari turibdi. Domen tanlangach:

1. **Cloudflare:** domen zonasi Cloudflare'da; tunnel `preppa-prod` → Public Hostnames: `<API_DOMAIN>`, `<APP_DOMAIN>`, `<ADMIN_DOMAIN>`, `<LANDING_DOMAIN>`, `www.<LANDING_DOMAIN>` → `http://caddy:80` (hostname qo'shilganda Cloudflare uning CNAME yozuvini o'zi yaratadi). Qolgan DNS yozuvlari: 6.1.
2. **Server `.env`:** `API_DOMAIN`, `APP_DOMAIN`, `ADMIN_DOMAIN`, `LANDING_DOMAIN`; `TELEGRAM_WEBHOOK_BASE_URL=https://<API_DOMAIN>`, `MINIAPP_URL=https://<APP_DOMAIN>/`, `ADMIN_URL=https://<ADMIN_DOMAIN>`.
3. **GitHub variables:** `PROD_LANDING_DOMAIN`, `PROD_PLATFORM_BOT_USERNAME` (+ narx, kontaktlar, `PROD_LANDING_CF_ANALYTICS_TOKEN`; maxfiylik siyosati va shartlar sahifalari uchun `PROD_LANDING_LEGAL_OPERATOR`, `PROD_LANDING_LEGAL_TIN`, `PROD_LANDING_LEGAL_ADDRESS`: 6.2) → yangi `master` build (Caddy image'iga yig'ish paytida kiradi).
4. **R2 (prod):** rasmlar bucket'i va uning custom domeni (`R2_PUBLIC_BASE_URL`, masalan `https://img.<domen>`), cheklar bucket'i (ommaviy kirishsiz, 100 kunlik lifecycle), zaxira bucket'i (3.4), API token; `RECEIPTS_ENCRYPTION_KEY` (`openssl rand -base64 32`, oflayn nusxasi bilan).
5. **Telegram:** prod platforma boti (BotFather, Bot Management yoqilgan), `/setdomain` → `<ADMIN_DOMAIN>` (admin login); har oshpaz botining Main Mini App URL'i (`https://<APP_DOMAIN>/?b=<botId>`) BotFather'da qo'lda.
6. **Deploy:** `.env` uchun joriy relizni qayta deploy qiling (2.4), 3-qadamdagi yangi `master` build'ini esa tugma bilan → `check-webhook` platforma botining webhook'ini tekshiradi.
7. **Keyin, alohida PR:** xarita tile'larini o'z serverimiz orqali o'tkazish (OpenFreeMap style JSON'idagi absolyut URL'lar qayta yoziladi).

### 6.1. DNS: `www` va xat yubormaydigan domen

`www.<LANDING_DOMAIN>`ni Caddy landing'ga doimiy yo'naltiradi (301, yo'l va so'rov saqlanadi). Sizdan faqat tunnel hostname'i kerak (1-qadam). Test: `curl -sI https://www.<LANDING_DOMAIN>/ru/ | grep -i ^location` → `https://<LANDING_DOMAIN>/ru/`.

Domen xat yubormaydi va qabul qilmaydi. Quyidagi yozuvlarsiz istalgan kishi `…@<domen>` nomidan xat yubora oladi, sertifikatni esa istalgan markaz bera oladi. Cloudflare → domen → **DNS → Records → Add record**, hammasi "DNS only":

| Type | Name | Qiymat | Nima uchun |
| --- | --- | --- | --- |
| TXT | `@` | `v=spf1 -all` | hech bir server bu domendan xat yubormaydi |
| TXT | `_dmarc` | `v=DMARC1; p=reject; sp=reject; adkim=s; aspf=s` | soxta xat rad etilsin, subdomenlarda ham |
| TXT | `*._domainkey` | `v=DKIM1; p=` | birorta imzo kaliti yaroqli emas |
| MX | `@` | Mail server `.` (nuqta), Priority `0` | xat qabul qilinmaydi (RFC 7505, "null MX"); domenda boshqa MX bo'lmasin |
| CAA | `@` | Tag `issue` (panelda "Only allow specific hostnames"), `letsencrypt.org` | Universal SSL markazi; `issue` wildcard sertifikatga ham tegishli |
| CAA | `@` | shu tag, `pki.goog; cansignhttpexchanges=yes` | Universal SSL markazi (Google Trust Services) |
| CAA | `@` | shu tag, `ssl.com` | Universal SSL markazi |
| CAA | `@` | shu tag, `sectigo.com` | zaxira sertifikat markazi |

CAA ro'yxati Cloudflare hujjatidan (2026-12-22: [Certificate authorities](https://developers.cloudflare.com/ssl/reference/certificate-authorities/), [CAA records](https://developers.cloudflare.com/ssl/edge-certificates/caa-records/)). Universal SSL yoqilgan zonada Cloudflare o'z markazlarining yozuvini o'zi ham qo'shadi (panelda ko'rinmaydi, `dig`da ko'rinadi): ro'yxat eskirsa ham sayt sertifikatsiz qolmaydi. Sertifikatni Cloudflare'dan tashqarida olsangiz (masalan, Caddy'ning o'zi), uning markazi ham ro'yxatda turishi shart. Panel MX uchun nuqtani qabul qilmasa, MX yozuvini qo'shmang: SPF va DMARC o'zi yetarli.

Tekshirish (yozuvlardan 5 daqiqa keyin):

```bash
dig +short TXT <domen>; dig +short TXT _dmarc.<domen>; dig +short MX <domen>; dig +short CAA <domen>
```

**Keyin pochta ulansa** (Google Workspace, Yandex 360, xabarnoma xizmati): null MX o'rniga provayderning MX yozuvlari; SPF `v=spf1 include:<provayder> -all` (bitta SPF yozuvi, ikkinchisi qo'shilmaydi); provayder bergan `<selector>._domainkey` yozuvi (aniq nom `*`dan ustun turadi); DMARC avval `p=none; rua=mailto:<pochta>`, bir-ikki hafta hisobotlar toza bo'lsa yana `p=reject`. Tartib shu: avval SPF va DKIM, keyin birinchi xat. Aks holda hozirgi `p=reject` haqiqiy xatlarni ham rad ettiradi.

### 6.2. Maxfiylik siyosati va shartlar

`/privacy/` va `/terms/` sahifalari (uch tilda) yurist uchun qoralama, saytda hali yo'q. Yurist matnni tasdiqlagach, shu tartibda:

1. **GitHub variables:** `PROD_LANDING_LEGAL_OPERATOR` (huquqiy shakl va nom, qo'shtirnoq faqat «»), `PROD_LANDING_LEGAL_TIN` (STIR 9 xona yoki JShShIR 14 xona), `PROD_LANDING_LEGAL_ADDRESS`. `PROD_LANDING_CONTACT_PHONE` yoki `PROD_LANDING_CONTACT_TELEGRAM` ham kerak: biri yetishmasa, build to'xtaydi.
2. **Yangi `master` build va deploy** (2.1): sahifalar, footer va Mini App'dagi havolalar shu build bilan birga chiqadi. Variable'ni saqlash build'ni boshlamaydi: `master`ga yangi commit kerak.
3. **Bot:** `https://<LANDING_DOMAIN>/privacy/` brauzerda ochilgach (oldin emas: havola yo'q sahifaga olib borardi), serverdagi `.env`ga `PRIVACY_URL=https://<LANDING_DOMAIN>/privacy/` → 2.4. Endi platforma boti telefon so'ragan xabarda (ro'yxatdan o'tish, topshirish) siyosatga va oshpazlar uchun shartlarga havola beradi, uchala tilda o'z sahifasiga. Boshqa manzilda (yo'li `/privacy/` emas) API ishga tushmaydi.

Tekshirish: oshpaz bo'lmagan Telegram hisobidan platforma botida `/start` → "Men oshpazman" → ism. Telefon so'ragan xabar oxirida `Maxfiylik siyosati: https://…` va `Oshpazlar uchun shartlar: https://…` turadi, ikkala sahifa ochiladi.

Yuristga savollar (matnlar bularni ataylab aytmaydi):

1. Mijoz ma'lumotining operatori kim: Preppa, oshpaz yoki ikkalasi.
2. Rozilik kerakmi, kerak bo'lsa qayerda so'raladi (platforma botida ro'yxatdan o'tish, Mini App'da telefon bosqichi) va qanday qayd etiladi.
3. Chet eldagi xizmatlar (Telegram, Cloudflare: shifrlangan zaxira va cheklar, Sentry, xarita) va ma'lumotni O'zbekistonda saqlash talabi.
4. Huquqiy asos, so'rovga javob muddati, shikoyat tartibi, eng kichik yosh.
5. Oshpaz ketgandan keyin buyurtma va to'lov yozuvlari qancha saqlanadi.
6. Shartlar: taqiqlangan ishlar, javobgarlik, o'zgartirish tartibi, nizolar, rozilik qanday qayd etiladi, telefon mijozini kiritgan oshpazning majburiyati, oshpazning huquqiy maqomi (YaTT, o'zini o'zi band qilgan).

### 6.3. Oshpaz saytlari (`<nom>.preppa.uz`, 21-qadam)

Sozlanmaguncha serverda sayt yo'q va hech narsa o'zgarmaydi. Yoqish tartibi (avval Cloudflare, keyin `.env`):

1. **Tunnel:** `preppa-prod` → Public Hostnames → Subdomain `*`, Domain `preppa.uz`, Service HTTP → `caddy:80`. **Ro'yxatda eng oxirgi tursin:** tunnel qoidalarni yuqoridan pastga o'qiydi, `*` tepada bo'lsa `app.` va `admin.`ni ham oladi (ular Caddy'da baribir to'g'ri ochiladi, lekin tartibga tayanmang).
2. **DNS:** `*` yozuvi: CNAME → `<tunnel id>.cfargotunnel.com`, Proxied. Cloudflare wildcard uchun uni o'zi yaratmasligi mumkin. Universal SSL `*.preppa.uz`ni qoplaydi.
3. **Server `.env`:** `STORE_HOSTS=*.preppa.uz`, `STORE_HOST_SUFFIX=.preppa.uz` (ikkalasi birga) → joriy relizni qayta deploy qiling (2.4).
4. **Tekshiruv:** `curl -sI https://bunday-oshpaz-yoq.preppa.uz/ | head -1` 404; `app.`, `admin.`, `api.` va `preppa.uz` avvalgidek 200.

O'chirish: ikkala qatorni bo'shatib, 2.4. Saytlar qidiruvda faqat production'da chiqadi (`LANDING_INDEXABLE`).

## 7. Ulanishlar va xotira

| | Chegara |
| --- | --- |
| api | 700M, `DOTNET_gcServer=0`, pool 16, Hangfire 8, so'rov ko'pi bilan 60 soniya (`statement_timeout`) |
| postgres | 600M, `shared_buffers=256MB`, `effective_cache_size=768MB`, `work_mem=4MB`, `maintenance_work_mem=64MB`, `max_connections=40`, unutilgan tranzaksiya 2 daqiqada uziladi (`idle_in_transaction_session_timeout`) |
| caddy, cloudflared | 128M dan |
| `migrate`/`backup`/`check-webhook` | pool 2, Hangfire va hosted service'larsiz |

Eng yomon holat (deploy paytida eski API ishlab turganda): 16 + 8 + 2 + pg_dump 1 + superuser zaxirasi 3 + qo'lda psql 1 = 31 < 40 (`CliTests.ConnectionBudget_StaysUnderPostgresMaxConnections`, `deploy/tests/prod-compose.sh`). RAM yoki disk 80% dan oshsa owner'larga xabar (6 soatda bir marta).

60 soniyalik chegara `migrate`ga (chegarasiz), zaxiraga (`pg_dump` o'zi o'chiradi) va hisobot ko'rinishini (`v_cook_daily_stats`) yangilashga (o'ziniki: 5 daqiqa) tegmaydi.

**Fon ishlari (Hangfire).** API to'satdan o'lsa (xotira tugadi, server o'chdi), undan qolgan qulflarni keyingi ishga tushishning o'zi o'chiradi, bazada qo'lda hech narsa qilinmaydi (logda `Removed job locks that nobody holds any more`). Monitoring sahifasida biror ish vaqtida ishlamay qolgan bo'lsa, `dc restart api` yetadi.

**Konteynerlar nima qila oladi.** Hech birida Linux imtiyozlari yo'q (Caddy'da faqat 80-port uchun bittasi), yangisini ham ololmaydi, fayl tizimi faqat o'qiladi: yoziladigan joylar — volume'lar, API'ning `/backups`i va `/tmp`. Shuning uchun `dc exec` ichida paket o'rnatib yoki fayl tahrirlab bo'lmaydi. Tarmoqlar uchta: `default` (baza va API), `web` (API va Caddy), `edge` (Caddy va cloudflared): Caddy va cloudflared bazaga ulana olmaydi. Test serveri va lokal stack ham shunday. CI: `deploy/tests/compose-hardening.sh`, `deploy/smoke/isolation.sh`.

### 7.1. Sekin so'rovlar

PostgreSQL yarim soniyadan uzun so'rovni logga yozadi, faqat matnini: qiymatlar o'rnida `$1`, `$2` turadi, xato qatorlarida ham ism yoki telefon yo'q (CI: `deploy/tests/prod-postgres.sh`). `pg_stat_statements` hamma so'rovning soni va vaqtini yig'adi; uni `migrate` yaratadi. Serverda, 1-bo'limdagi `dc` va `db` bilan:

```bash
dc logs --since 24h postgres | grep duration      # oxirgi sutkaning sekin so'rovlari
db 'select round(total_exec_time) as jami_ms, calls as soni, round(mean_exec_time) as ortacha_ms, left(query, 100) as sorov from pg_stat_statements order by total_exec_time desc limit 15'
db 'select pid, now() - xact_start as davomi, state, left(query, 80) as sorov from pg_stat_activity where xact_start is not null order by xact_start'   # hozir ochiq tranzaksiyalar
```

### 7.2. Cheklangan baza roli

Sozlamasiz API bazaga uning egasi bo'lib kiradi (`POSTGRES_USER`, PostgreSQL superuser'i). `.env`da `POSTGRES_APP_PASSWORD` bo'lsa, u `preppa_app` rolida ishlaydi: qatorlarni o'qiydi va yozadi, hisobot ko'rinishini yangilaydi, boshqa hech narsa. Jadval yoki rol yarata olmaydi, o'chira olmaydi, server fayllari va dasturlariga yeta olmaydi; egasining paroli API konteynerida umuman yo'q. Rolni `migrate` yaratadi va har deploy'da yangilaydi. Deploy oldidagi zaxira va migratsiyalar egasi nomidan ishlaydi (compose'dagi `commands`), kechki zaxira `preppa_app` nomidan, u ham hamma jadvalni oladi.

**Yoqish.** Faqat shu imkoniyat bor reliz ishlab turganda (eski `update.sh` bilan deploy zaxira qadamida to'xtaydi, sayt ishlayveradi), kechqurun:

```bash
cd /opt/preppa && cp -p .env .env.old
sed -i -e '/^POSTGRES_APP_PASSWORD=/d' -e '$a\' .env && echo "POSTGRES_APP_PASSWORD=$(openssl rand -hex 32)" >> .env
./update.sh "$(cat state/current)" --force
```

Logda `database role preppa_app is up to date` qatori bo'lsin. Keyin (`db`: 1-bo'lim) API kim bo'lib kirganini tekshiring, faqat `preppa_app` chiqadi:

```bash
db "select usename, count(*) from pg_stat_activity where backend_type = 'client backend' and pid <> pg_backend_pid() group by 1"
```

Mini App va admin panelni oching, bitta test buyurtma bering; ertasiga Monitoring'da `nightly-backup` yashil ekanini ko'ring. Keyin `.env.old`ni o'chiring va `.env`ning parol menejeridagi nusxasini yangilang.

- **O'chirish:** qatorni bo'shating (`POSTGRES_APP_PASSWORD=`) va 2.4. Rol bazada qoladi, undan hech kim foydalanmaydi.
- **Oldingi relizga qaytish** sozlamaga bog'liq emas: eski compose fayli bu qatorni o'qimaydi, API yana egasi bo'lib kiradi.
- **Parolni almashtirish:** yangi qiymat va 2.4, kechqurun: `migrate` parolni almashtirgandan API qayta yaratilguncha (bir necha soniya) eski API yangi ulanish ocha olmaydi.
- **Zaxiradan tiklagandan keyin** `migrate` shart (4-bo'limda bor): tiklangan jadvallarda rolning huquqlari yo'q.

## 8. GitHub Actions daqiqalari (Free: oyiga 2000)

| | Taxminan |
| --- | --- |
| PR push, hammasi (backend, 3 ta web, compose) | ~18 daqiqa |
| PR push, faqat backend o'zgarsa (Mini App e2e'siz) | ~13 daqiqa |
| PR push, faqat Mini App o'zgarsa (backenddan faqat `Domain.Tests`) | ~15 daqiqa |
| PR push, faqat admin, landing, `deploy/` yoki hujjat o'zgarsa | ~10 daqiqa |
| `staging` push (doim hammasi) | ~18 daqiqa |
| `master` push (+ images) | ~31 daqiqa |
| Rollback testi (faqat `deploy/**` yoki `ci.yml` o'zgarsa, yoki qo'lda) | ~8 daqiqa |
| Deploy production | ~2 daqiqa |

PR'da nima o'tkazib yuborilishini o'zgargan fayllar bo'yicha `.github/scripts/changed-areas.sh` hal qiladi: u bilmagan yo'l hammasini ishga tushiradi. Joblar hech qachon o'tkazib yuborilmaydi, faqat ichidagi qadamlar: branch qoidalari har jobni nomi bilan kutadi.

Dependabot guruhlangan PR'lar ochadi: haftada bir marta ko'pi bilan 4 ta (NuGet va 3 ta npm), oyda bir marta yana 3 ta (Actions, Dockerfile'lar, compose fayllari). Har biri bitta PR push'i (`deploy/**` o'zgarsa rollback testi ham). Daqiqa yetmay qolsa `.github/dependabot.yml`da qolganlarini ham `interval: monthly` qiling.

### 8.1. "No secrets in the pushed commits" qizil bo'lsa

CI har push va PR'ning commit'larida bot tokeni, kalit va parol qidiradi (gitleaks, `.github/scripts/secret-scan.sh`). Logda faqat joyi yoziladi: `"fayl":qator`, qoida, commit.

**Test qiymati** bo'lsa: `test-` bilan boshlanadigan matn yoki uning base64'i o'tadi, boshqasi `.github/gitleaks.toml`ga qiymatning o'zi bilan yoziladi (fayl yoki papka nomi bilan emas).

**Haqiqiy kalit** bo'lsa: GitHub'ga chiqqan kalit oshkor bo'lgan hisoblanadi, commit'dan o'chirish yetmaydi. Avval almashtiring, `.env`ga yozib joyiga qo'ying (2.4), keyin commit'ni branch'dan olib tashlang: u PR'da qolsa tekshiruv qizil turadi.

| Kalit | Yangisi |
| --- | --- |
| Platforma botining tokeni | BotFather, `/revoke` |
| R2, WLCM, Cloudflare tunnel | o'z kabinetida yangisi yaratiladi, eskisi o'chiriladi |
| `JWT_SIGNING_KEY` | `openssl rand -base64 32`. Hamma qayta kiradi; oldin yuborilgan guruh postlari va to'lov xabarlaridagi havolalar imzosi yaroqsiz bo'ladi |
| `POSTGRES_PASSWORD` | `.env`ning o'zi yetmaydi: avval bazada `dc exec postgres sh -c 'psql -U "$POSTGRES_USER" "$POSTGRES_DB"'` ichida `\password`, keyin darhol `.env` va qayta deploy |
| `RECEIPTS_ENCRYPTION_KEY` | yangi kalit yangi `RECEIPTS_ENCRYPTION_KEY_ID` bilan; eskisi `RECEIPTS_PREVIOUS_ENCRYPTION_KEYS`da qoladi (`id:kalit`), eski cheklar shu bilan ochiladi |
| `TELEGRAM_TOKEN_ENCRYPTION_KEY` | shunchaki almashtirmang: bazadagi oshpaz botlarining tokenlari shu kalit bilan shifrlangan, botlar to'xtaydi. Avval reja kerak |

### 8.2. "The NuGet packages and their lock files do not match" qizil bo'lsa

CI va API image'i faqat `packages.lock.json` fayllarida yozilgan paketlarni oladi: versiyasi ham, tarkibi ham o'sha bo'lishi shart. Paket qo'shilgan, yangilangan yoki o'chirilgan bo'lsa (`Directory.Packages.props` yoki `.csproj`), shu branch'da repo ildizida:

```bash
dotnet restore --force-evaluate
```

O'zgargan `packages.lock.json` fayllarini ham commit qiling (Windows'da `git status` hammasini o'zgargan deb ko'rsatadi, `git add`dan keyin faqat chindan o'zgarganlari qoladi). Branch'lar qo'shilganda shu fayllar to'qnashsa: istalgan tomonini oling va shu buyruqni ishlating. Dependabot o'z PR'ida bu fayllarni o'zi yangilaydi.

Xato `NU1403` bo'lsa bu buyruqni **ishlatmang**, u o'zgargan paketni qabul qilib yuboradi: yuklangan paketning tarkibi lock fayldagidan boshqa. Avval nega o'zgarganini aniqlang.

## 9. WLCM: obunani ilova orqali to'lash (19c-qadam)

Kalitlarsiz o'chiq: tugma, `/pay`, webhook va `wlcm-reconcile` yo'q, billing avvalgidek (karta va "To'landi"). Yoqish tartibi:

**Haqiqiy kalitlar kelguncha (`WLCM_ENVIRONMENT=Sandbox`).** Sinov to'lovi haqiqiy pul emas, shuning uchun ilovalar faqat `WLCM_SANDBOX_COOK_IDS`dagi oshpazlarga ochiq (id'lar vergul bilan; faqat o'zingizning sinov oshpazingiz, id'si admin paneldagi karta manzilida: `/cooks/<id>`). Boshqa oshpaz uchun hammasi o'chirilgandek: xabarda tugma yo'q, `/pay` 404, kelib qolgan sinov to'lovi hisob-fakturani yopmaydi va owner'larga `owner.wlcm_payment_unapplied` boradi. Bo'sh bo'lsa hech kimga ochiq emas. Start'da API log'i kimga ochiqligini yozadi: `WLCM has sandbox keys in production: payment apps are on for …`. `WLCM_ENVIRONMENT=Production` bo'lgach bu kalit hech narsani o'zgartirmaydi.

1. **Release.** Prod kalitlari faqat 19c bor release ishlab turganda yoziladi. Yangi usul (`click`, `uzum`…) bilan to'langan hisob-faktura paydo bo'lgach, 19c'dan oldingi release'ga qaytib bo'lmaydi: eski admin panel ro'yxati bu qiymatni o'qiy olmaydi. Qaytish kerak bo'lsa, avval `WLCM_*` kalitlari bo'shatiladi va API qayta ishga tushiriladi (tugmalar yo'qoladi), keyin faqat 19c yoki undan keyingi release'ga qaytiladi.
2. **IP.** Eskiz serverining statik IP'si WLCM kabinetida whitelist'ga qo'shiladi (aks holda har chaqiruv `403`, `wlcm-reconcile` fail bo'ladi va owner'larga `owner.wlcm_unavailable` keladi).
3. **Kalitlar** `/opt/preppa/.env`ga (`deploy/prod/.env.example`): `WLCM_API_KEY`, `WLCM_API_SECRET` (WLCM kabineti, production), `WLCM_WEBHOOK_SECRET` (o'zimizniki: `openssl rand -hex 32`; uchalasi birga, aks holda API ishga tushmaydi). `WLCM_ENVIRONMENT=Production`, `WLCM_ORDER_PREFIX=preppa` (test server `stg`, dev `dev`: bir kalitni bo'lishgan muhitlar buyurtmalarini shu ajratadi), `WLCM_PROVIDERS=click,payme`. `.env` nusxasi parol menejeriga. Keyin joriy reliz qayta deploy qilinadi (2.4).
4. **Webhook** API start'ida o'zi ro'yxatdan o'tadi: `https://api.preppa.uz/wlcm/webhook`, id `settings.wlcm_webhook`da. WLCM'da partnerga ko'pi bilan 3 ta webhook (test server bilan umumiy bo'lsa ham), API faqat o'zinikiga tegadi: saqlangan id yoki aynan shu URL. API log'ida `WLCM webhook … registered` yoki `not registered (…)` ogohlantirishi; xato bo'lsa to'lovlar baribir 10 daqiqada reconcile orqali yoziladi. WLCM javobi kelmay qolgan bo'lsa ham webhook yaratilgan bo'lishi mumkin: keyingi start uni topib oladi (`… taken over`), shu URL'dagi ortiqchasini o'chiradi (`… deleted`).
5. **Birinchi to'lov.** Egasi o'z oshpaz hisobidagi kichik hisob-fakturani Click bilan to'laydi: hisob-faktura `paid`, `method` = `click`, oshpazga `bot.invoice_paid`, auditda `invoice.paid_online`.
6. **Ilovalarni qo'shish.** Uzum, Alif, Paylov faqat production'da ishlaydi: har biri bittadan haqiqiy to'lovdan keyin `WLCM_PROVIDERS`ga qo'shiladi (tartib = tugmalar tartibi). UzQR qo'shilmaydi (QR kod o'sha telefonda foydasiz).
7. **Landing.** Shu kuni GitHub variable `PROD_LANDING_PAYMENT_APPS` = `WLCM_PROVIDERS` bilan bir xil ro'yxat (UzQR'siz), keyin `master`ga yangi build (Caddy image'iga yig'ish paytida kiradi). Ikkalasi alohida: biri build, biri runtime sozlamasi; landing ishlamaydigan ilovani ko'rsatmasin.

Qo'llab bo'lmaydigan to'lov (`owner.wlcm_payment_unapplied`: hisob-faktura allaqachon yopilgan, summa mos emas, ikkinchi to'lov) yoki qaytarish (`owner.wlcm_refunded`) kelsa, pulni owner WLCM kabinetidan qaytaradi yoki hisob-fakturani qo'lda yopadi: Preppa avtomatik qaytarmaydi.

## 10. Caddy: HTTPS, kesh va qidiruv

- **HTTPS.** Tunnel ortida Caddy hamma bilan oddiy HTTP'da gaplashadi; tashrif buyuruvchi qanday kelganini Cloudflare `X-Forwarded-Proto`da aytadi (mijoz o'zi yuborgan qiymatni ustidan yozadi). `http` bo'lsa sahifa (GET, HEAD) shu manzilning HTTPS'iga doimiy yo'naltiriladi (301), qolgan so'rovlar 403 oladi: tanasi va tokeni tarmoqdan ochiq o'tib bo'lgan, yo'naltirish xato manzilni yashirib qo'yardi. HTTPS javoblarda `Strict-Transport-Security` bir yil, faqat shu domen uchun (subdomenlarsiz, preload'siz). Sarlavhasiz so'rovlar (stack ichidagi tekshiruvlar) o'zgarishsiz o'tadi.
- **Cloudflare sozlamalari** (domen zonasida, bir marta; Caddy qoidasi ikkinchi himoya): SSL/TLS → **Edge Certificates** → **Always Use HTTPS**: On (yo'naltirish Cloudflare'ning o'zida, serverga yetmasdan); **Minimum TLS Version**: TLS 1.2. Shu sahifadagi **HSTS** yoqilmaydi: sarlavhani Caddy yuboradi, ikki joyda turmasin.
- **HSTS nimani anglatadi:** sahifani bir marta ochgan brauzer bir yil davomida shu domenni faqat HTTPS'da ochadi. Domen Cloudflare'dan olinsa ham, unda HTTPS ishlab turishi shart.
- **Tashrif buyuruvchining IP manzili:** API so'rovlarni manzil bo'yicha cheklaydi. Tunnel ortida Caddy uni Cloudflare'ning `CF-Connecting-IP`idan oladi (`TRUSTED_PROXIES: private_ranges`, production va tunnel'li test server); mijoz o'zi yozgan `X-Forwarded-For` API'ga yetmaydi. Portlari ochiq stack'da (`deploy/docker-compose.yml`ning o'zi) bu sozlama yo'q va qo'yilmaydi: u yerda mijoz istalgan manzilni yozib yubora olardi.
- **Qidiruv tizimlari:** API, Mini App va admin `X-Robots-Tag: noindex, nofollow` yuboradi. Landing va oshpaz saytlari faqat production'da indekslanadi: `LANDING_INDEXABLE: "true"` faqat `deploy/prod/docker-compose.yml`da, `.env`da emas.
- **Nomida xesh bor fayllar** (`/assets/*`, landing'da `/_astro/*`): fayl bor bo'lsa bir yillik kesh. Fayl yo'q bo'lsa 404 va `no-store`: brauzer ham, Cloudflare ham uni saqlamaydi, aks holda fayl paydo bo'lgandan keyin ham 404 qaytaverardi.
- **HTML va qolgan fayllar:** `no-cache`, har ochilganda serverdan tekshiriladi, yangi reliz darhol ko'rinadi.
- **Keshni tozalash:** Cloudflare → domen → Caching → Configuration → **Purge Everything**. Oddiy deploy'da kerak emas; sahifa eski yoki buzuq ko'rinsa birinchi qadam shu.

CI: `deploy/tests/caddy.sh` (production va test server sozlamalari bilan), `deploy/smoke/frontends.sh`.

### 10.1. CSP va himoya sarlavhalari

Har sayt ikkita Content-Security-Policy yuboradi:

- **Kichik qism, doim majburiy:** saytni kim o'z sahifasi ichida (frame) ko'rsata oladi, `base-uri 'self'`, `object-src 'none'`, `form-action 'self'`. Mini App'ni faqat Telegram Web (`web.telegram.org`, `*.telegram.org`) ko'rsata oladi, admin, landing va API'ni hech kim. Kuryer havolasi oddiy brauzerda ochiladi, unga ta'siri yo'q.
- **To'liq ro'yxat:** sahifa skript, uslub, rasm va shriftni qayerdan olishi, qayerga so'rov yuborishi mumkin. Hozircha faqat xabar beradi (`Content-Security-Policy-Report-Only`): ro'yxatda yo'q narsa ham ishlayveradi, brauzer esa `/api/client-errors/csp`ga hisobot yuboradi.

Bulardan tashqari `X-Content-Type-Options: nosniff`, `Referrer-Policy: strict-origin-when-cross-origin` (API'ning `/pay` va kuryer javoblarida o'ziniki: `no-referrer`), `Permissions-Policy` (geolokatsiya faqat Mini App'da: xaritadagi "Hozirgi joylashuvim").

**Hisobotlarni o'qish** (serverda, 1-bo'limdagi `dc` bilan): har qatorda sayt, qoida (`img-src`, `connect-src`…) va rad etilgan manzil bor.

```bash
dc logs --since 168h api | grep -i csp
dc logs -t api | head -1        # log qachondan beri bor
```

Log konteynerniki: har deploy va `.env` o'zgarishi (2.4) uni yangidan boshlaydi. Shuning uchun tekshiruv haftasida har deploy'dan oldin ham o'qing yoki haftani oxirgi deploy'dan sanang: log bir haftalik bo'lmasa, bo'sh javob hech narsani isbotlamaydi.

**Majburiy qilish.** Bir hafta odatdagi ishda (menyu, buyurtma, xarita, kuryer havolasi, admin panelning hamma sahifasi, landing) yangi qator chiqmasa:

1. `/opt/preppa/.env`: `CSP_ENFORCE=true` (faqat shu qiymat; boshqasi hisobot rejimida qoldiradi) → joriy relizni qayta deploy qiling (2.4).
2. `curl -sI https://<APP_DOMAIN>/ | grep -i '^content-security-policy'` ikki qator chiqarsin, `-report-only`siz.
3. Mini App'ni telefonda oching (xarita bilan), admin panelga Telegram orqali kiring, Hangfire'ni oching. Biror narsa ishlamasa qatorni bo'shating va yana 2.4: reliz almashtirilmaydi.

**Yangi tashqi manzil qo'shilsa** (majburiy rejimda ro'yxatda yo'q manzil ishlamaydi):

- Rasm domeni `R2_PUBLIC_BASE_URL`dan, xarita uslubining domeni `MAPS_STYLE_URL`dan o'zi olinadi. Uslubning plitka, shrift yoki belgilari boshqa domenda bo'lsa: `MAPS_EXTRA_ORIGINS=https://… https://…`.
- Boshqasi: `deploy/caddy/Caddyfile`da o'sha saytning `csp_full` qatori.

**Nima yumshoq qoldi va nega:**

- Skriptlar uchun `'unsafe-inline'` hech qayerda yo'q. Landing'ning ichki skript va uslublari image yig'ilganda hisoblangan xesh bilan ruxsat etiladi (`deploy/caddy/csp-hashes.mjs`); sahifaga `style="…"` yoki `onclick="…"` qo'shilsa yig'ish to'xtaydi.
- Admin'da `'unsafe-eval'`: Telegram Login Widget'ning o'zi `eval()` chaqiradi.
- Admin va API'da (Hangfire) uslublar uchun `'unsafe-inline'`: Astryx va Hangfire grafigi ish paytida o'z `<style>`ini yozadi.
- Telegram Web Mini App'ga o'z scrollbar ko'rinishini qo'shadi; majburiy rejimda u qo'shilmaydi, boshqa ta'siri yo'q.
- Cloudflare sahifaga o'zi qo'shadigan skriptlar rad etiladi: **Rocket Loader** va Scrape Shield'ning **Email Address Obfuscation**i yoqilmasin. **Bot Fight Mode** ishlaydi, faqat brauzer konsolida bitta xato (va hisobot) qoldiradi.

## 11. 2026-12-22 relizidan keyin bir marta

**Deploy'dan oldin** (serverda, `preppa`): bu deploy hali serverdagi eski skriptlar bilan boradi, eskisi esa SSH uzilsa yarim yo'lda to'xtab, saytni o'chiq qoldiradi. Bitta qatorni tuzating:

```bash
sed -i 's/ | tee -a / | tee -p -a /' /opt/preppa/ssh-deploy.sh && grep -c 'tee -p -a' /opt/preppa/ssh-deploy.sh   # 1
```

Bu deploy'ni tugma bilan qiling (2.1): bu qator faqat tugma ishga tushiradigan skriptni tuzatadi. Qo'lda (2.2) qilsangiz, faqat `tmux` ichida (yo'q bo'lsa `sudo apt-get install -y tmux`): serverdagi eski `update.sh` terminal yopilsa yarim yo'lda to'xtaydi, 2.1 dagi va'da keyingi relizlardan boshlab amal qiladi.

**Deploy paytida:** PostgreSQL konteyneri yangi sozlamalar bilan qayta yaratiladi, sayt bir necha soniya javob bermasligi mumkin (ma'lumot volume'da, joyida qoladi). Serverdagi `update.sh` bu deploy'da hali eskisi: logda `PostgreSQL did not come up` chiqsa, bazani joriy reliz fayli bilan qo'lda qaytaring (1-bo'limdagi `dc` bilan): `dc up -d --wait postgres`. Keyingi relizlardan boshlab skript buni o'zi qiladi.

Shu reliz production'ga chiqqandan keyin, tartib bilan:

1. **Cloudflare keshini tozalang** (10-bo'lim, Purge Everything): oldingi reliz yo'q fayllarga bir yillik kesh bilan javob bergan, ular Cloudflare'da qolgan bo'lishi mumkin.
2. **Cloudflare HTTPS sozlamalari** (10-bo'lim): Always Use HTTPS va Minimum TLS 1.2. Tekshirish:

   ```bash
   curl -sI http://<APP_DOMAIN>/ | grep -i '^HTTP\|^location'          # 301, https://…
   curl -sI https://<APP_DOMAIN>/ | grep -i strict-transport-security   # max-age=31536000
   ```

3. **`www` va DNS yozuvlari** (6.1): tunnel'ga `www.<LANDING_DOMAIN>` hostname'i, keyin SPF, DMARC, DKIM, null MX va CAA.
4. **CSP** (10.1): bir haftadan keyin hisobotlarni o'qing, toza bo'lsa `CSP_ENFORCE=true`.
5. **Cheklangan baza roli** (7.2): reliz bir necha kun tinch ishlagach yoqing.
6. **Tashqi kuzatuv** (`docs/deploy/server-setup.md`, 6-bo'lim): uy serverida skript yoki UptimeRobot. Usiz server yiqilganini hech kim xabar qilmaydi.
7. **Sentry** (server xatolari va ochilmay qolgan ekranlar shu yerga yig'iladi). Kalit qo'yilganmi (serverda):

   ```bash
   grep -c '^SENTRY_DSN=https' /opt/preppa/.env   # 1
   ```

   `0` chiqsa, xatolar faqat konteyner logida qolyapti: Sentry → loyihaning **Settings** → **Client Keys (DSN)** → DSN'ni `.env`dagi `SENTRY_DSN=` qatoriga yozing → 2.4. Ishlayotganini sinov xatosi ko'rsatadi:

   ```bash
   curl -s -o /dev/null -w '%{http_code}\n' -H 'Content-Type: application/json' \
     -d '{"app":"admin","kind":"render","message":"Sentry sinovi"}' https://<API_DOMAIN>/api/client-errors   # 204
   ```

   Bir-ikki daqiqada Sentry'ning **Issues** ro'yxatida `Client error in admin (render) … Sentry sinovi` chiqadi, platforma boti owner'larga "Ilovada xato: admin, render" deb yozadi. Shundan keyin 6 soat davomida admin panelning haqiqiy xatosi haqida bot xabar bermaydi, u faqat Sentry va logda bo'ladi.
