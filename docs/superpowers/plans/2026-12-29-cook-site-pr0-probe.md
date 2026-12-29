# 21-qadam, 0-PR: oshpaz sayti uchun sinov — reja

**Holat:** tasdiqlangan (Sokhib, 2026-12-29), bajarilmoqda. 1–3-bosqichlar tayyor (A savoli: ishlaydi), 4–5: iPhone'da story va Direct ishlaydi. Android va profil havolasi ochiq: egasi "Android'da ham ishlasa kerak" deb ishni boshlashni aytdi, bu taxmin, sinov emas; 2-PR'dan oldin tekshiriladi. Spec: `docs/superpowers/specs/2026-12-29-cook-site.md`.

**Maqsad:** mahsulot kodini yozishdan oldin uch savolga haqiqiy tarmoq va telefonda javob olish. Javoblar spec'ning §3.5, §7 va §11 bandlarini tasdiqlaydi yoki o'zgartiradi.

| # | Savol | Nega oldin bilish kerak |
|---|---|---|
| A | Cloudflare Tunnel `*.preppa.uz`ni bitta sozlama bilan o'tkazadimi, `app.`, `admin.`, `api.` buzilmaydimi | Ishlamasa, har sayt uchun hostname alohida qo'shiladi |
| B | Instagram ichki brauzeridagi tugma Telegram'ni ochadimi va qaysi ko'rinishdagi tugma | Butun buyurtma yo'li shunga bog'liq |
| C | Havola rasmi (`og:image`) WebP bo'lsa Telegram va Instagram'da chiqadimi | Chiqmasa, JPEG nusxa kerak: rasm saqlash o'zgaradi |

## Hozirgacha ma'lum (2026-12-29)

- [x] Sertifikat bor: `preppa.uz` sertifikati `*.preppa.uz`ni ham qoplaydi (`openssl s_client`, 2027-03-15 gacha).
- [x] `aziza.preppa.uz` va `www.preppa.uz` hozir DNS'da yo'q. `app`, `admin`, `api`, `img` va asosiy domen bor.
- [x] Aniq DNS yozuvi wildcard'dan ustun (Cloudflare hujjati): mavjud nomlar o'z joyida qoladi.
- [ ] Masofadan boshqariladigan tunnel'da wildcard hostname haqida Cloudflare hujjatidan aniq javob topilmadi. Boshqa manba (Dokploy) bo'yicha u ishlaydi, lekin DNS yozuvi qo'lda qo'shiladi.
- [ ] Instagram'dan `t.me` ochilishi haqida rasmiy ma'lumot yo'q, forumlarda qarama-qarshi javoblar.
- [ ] WebP: Facebook qabul qiladi deyilgan, Telegram va Instagram bo'yicha tasdiq topilmadi.

## Xavfsizlik chegaralari

- **Production server va `preppa-prod` tunnel'iga tegilmaydi.** Sinov uchun alohida tunnel (`preppa-sinov`) va shu kompyuterda alohida konteynerlar ishlatiladi.
- Production zonasida faqat bitta narsa qo'shiladi: `*` DNS yozuvi. Sinov davomida hali yo'q nomlar (`www` ham) sinov sahifasini ochadi, oxirida yozuv o'chiriladi.
- Kompyuterdagi boshqa konteynerlarga (boshqa loyihalar va eski test stack) tegilmaydi, port ochilmaydi.
- Sahifada haqiqiy oshpaz, narx yoki mijoz ma'lumoti yo'q, `noindex` bor. Forma va login yo'q.
- Tunnel tokeni chatga yozilmaydi, uni egasi o'zi faylga kiritadi.

## Ish tartibi

### 1. Sinov sahifasi (Claude)

Papka: `~/preppa-sinov/`, repo'dan tashqarida, commit qilinmaydi.

- [x] `docker-compose.yml`: `caddy:2.11.9-alpine` va `cloudflare/cloudflared:2026.12.0`, loyiha nomi `preppa-sinov`, host porti yo'q.
- [x] `Caddyfile`: `http://*.preppa.uz` bloki va undan ustun turishi kerak bo'lgan aniq `http://aniq.preppa.uz` bloki. Sahifa o'zi kelgan host nomini ko'rsatadi.
- [x] Bosh sahifada 5 ta tugma. Hammasi demo bot `@preppafood_bot`ni ochadi:

| Tugma | Turi | Nimani tekshiradi |
|---|---|---|
| 1 | oddiy havola `https://t.me/<bot>?start=w_sinov` | asosiy yo'l |
| 2 | oddiy havola `https://t.me/<bot>?startapp=w_sinov` | Mini App darhol ochiladimi |
| 3 | bosilgach 1 soniyalik so'rov, keyin JavaScript bilan `t.me`ga o'tish | savatni serverga yozib, keyin o'tish mumkinmi |
| 4 | oddiy havola `tg://resolve?domain=<bot>&start=w_sinov` | zaxira ko'rinish |
| 5 | "Havolani nusxalash" | clipboard ichki brauzerda ishlaydimi |

- [x] Ikki taom sahifasi: `/t/webp` va `/t/jpeg`, farqi faqat `og:image` formatida.
- [x] Lokal tekshiruv: Caddy'ga har xil `Host` bilan so'rov, wildcard va aniq nom to'g'ri ajraladi, notanish domen javob olmaydi.

Natija (2026-12-29, lokal, `Host` sarlavhasi bilan): `aziza.` va tasodifiy nom wildcard blokiga, `aniq.` o'z blokiga tushdi, notanish domen 404. Chromium'da 1–3-tugmalar to'g'ri manzilga o'tdi. 5-tugma HTTP'da ishlamadi (brauzer clipboard'ni faqat HTTPS'da beradi), HTTPS'da qayta tekshiriladi.

Sahifa bosilgan tugma, joy (`?j=`), brauzer turi va sahifa orqaga ketganini o'zi log'ga yozadi (IP va sarlavhalarsiz). Bu jadvalni to'ldirishga yordam beradi, lekin Telegram haqiqatan ochilganini odam tasdiqlaydi.

**3-tugma nega muhim:** hozirgi spec'da bosishdan keyin avval savat serverga yoziladi, so'ng Telegram ochiladi. Telefon ilovani ochishga odatda bevosita bosilganda ruxsat beradi, kutishdan keyin esa bloklashi mumkin. Unda savatni savat ekrani ochilganda oldindan yozib, tugmani oddiy havola qilamiz.

### 2. Tunnel va DNS (egasi, Cloudflare panelida)

- [x] Tunnels → Create, nom `preppa-sinov`. Token `~/preppa-sinov/.env`ga `TUNNEL_TOKEN=` qatoriga yoziladi.
- [x] Shu tunnel'ga hostname: subdomain `*`, domen `preppa.uz`, service `http://caddy:80`.
- [x] DNS → Records: `*` yozuvi paydo bo'lganini ko'rish. Bo'lmasa: CNAME, nom `*`, qiymat `<tunnel id>.cfargotunnel.com`, Proxied.

### 3. A savoli: wildcard (Claude)

- [x] `aziza.preppa.uz` va tasodifiy bir nom HTTPS bilan 200 beradi, sahifada to'g'ri host ko'rinadi.
- [x] `aniq.preppa.uz` o'z blokiga tushadi.
- [x] `preppa.uz`, `app.`, `admin.` va `api.preppa.uz/health/ready` oldingidek javob beradi. DNS yozuvidan oldin va keyin solishtiriladi. Biri o'zgarsa, sinov to'xtaydi va egasi `*` yozuvini o'chiradi.
- [x] Keyin production'da wildcard `preppa-prod` tunnel'iga qo'shiladi (2-PR ishi). Bitta tunnel ichida aniq nomlar bilan wildcard tartibi ham bilinishi uchun sinov tunnel'iga `aniq.preppa.uz` boshqa service (`http://caddy:81`) bilan qo'shiladi va qaysi biri yutgani yoziladi.

**Natija (2026-12-29): wildcard ishlaydi.**
- Bitta `*` hostname va bitta `*` DNS yozuvi yetdi: `aziza.`, tasodifiy nom va `www.` HTTPS bilan 200, sahifa to'g'ri hostni ko'rdi.
- `preppa.uz`, `app.`, `admin.`, `api./health/ready` oldin ham, keyin ham 200.
- **Tunnel ichida tartib muhim, aniqlik emas:** `*` ro'yxatda `aniq`dan oldin turganda `aniq.preppa.uz` ham wildcard service'iga (`caddy:80`) tushdi, `*` yo'q paytda esa o'zinikiga (`caddy:81`). Production'da hamma nom bitta `http://caddy:80`ga boradi va ularni Caddy ajratadi, shuning uchun bu xavfli emas. Baribir `*` oxirida tursin.
- **Ehtiyot chorasi:** Subdomain bo'sh qolsa, Cloudflare `preppa.uz`ning o'zini saqlaydi (sinovda shunday bo'ldi, asosiy saytga ta'siri bo'lmadi). Production'da qo'shgandan keyin ro'yxatda `*.preppa.uz` turganini va to'rt domenni tekshirish kerak.

### 4. B savoli: Instagram (egasi, telefonda)

Telegram o'rnatilgan iPhone va Android'da. Havolalar: profil `https://aziza.preppa.uz/?j=profil`, story `https://aziza.preppa.uz/?j=story`, Direct `https://aziza.preppa.uz/?j=direct`.

- [ ] Instagram profil havolasi (bio), story'dagi link stiker va Direct xabari orqali ochiladi.
- [ ] Har joydan 1–4-tugmalar bosiladi, 5-tugma bir marta. Har safar natija yoziladi: **T** Telegram ochildi, **S** `t.me` sahifasi ochildi va undagi tugma ishladi, **X** ochilmadi.

| Telefon | Joy | 1 | 2 | 3 | 4 | 5 |
|---|---|---|---|---|---|---|
| iPhone | profil | | | | | |
| iPhone 16 | story | T (log) | T (log) | ishladi | T (log) | nusxalandi |
| iPhone 16 | Direct | T (log) | T (log) | ishladi | T (log) | nusxalandi |
| Android | profil | | | | | |
| Android | story | | | | | |
| Android | Direct | | | | | |

- [ ] Telefon modeli, iOS/Android va Instagram versiyasi.
- [ ] Telegram o'rnatilmagan telefon bo'lsa: 1-tugma nima ko'rsatadi (ixtiyoriy).

**Oraliq natija (2026-12-29, iPhone 16, iOS 26.6.1, Instagram 459; log va egasining so'zi: "hammasi ishladi"):**
- 1, 2 va 4-tugmada sahifa bosilgandan 1,03–1,05 s keyin orqaga ketdi. 4-tugma (`tg://`) faqat ilovani ocha oladi, 1 va 2 ham xuddi shu vaqtni berdi: uchalasi ilovani ochgan.
- 3-tugma boshqacha: o'tish buyrug'idan 0,3–0,4 s keyin sahifa almashdi va ikkala joyda ham sinov sahifasi keyin qaytadan ochildi. Log bo'yicha avval `t.me` sahifasi Instagram ichida ochilgan ko'rinadi. Egasi bu tugma ham ishlaganini aytdi, orada sahifa chiqqan-chiqmagani aniqlanmadi. Qaror o'zgarmaydi: savat oldindan yoziladi, tugma oddiy havola (ikkala holatda ham ishlaydi).
- 5-tugma ikkala joyda ishladi.
- **Sinalmagan:** profil (bio) telefondan va Android (14:09 gacha log'da yo'q).
- Havola ulashilgan paytda Windows Chrome ko'rinishidagi kirishlar bor, birorta tugma bosilmagan. Katta ehtimol bilan bu Instagram'ning havola tekshiruvchisi: u JavaScript ishlatadi, shuning uchun oddiy tashrif hisobiga tushib qolardi.

Bot oddiy salomlashishni yuboradi: `w_` hali qurilmagan, bu kutilgan holat. 2-tugma faqat demo botda Main Mini App yoqilgan bo'lsa Mini App'ni ochadi. Boshlashdan oldin BotFather'da qarab yoziladi.

### 5. C savoli: havola rasmi (egasi)

- [ ] Telegram'da "Saqlangan xabarlar"ga `/t/webp` va `/t/jpeg` yuboriladi: rasm chiqdimi.
- [ ] Instagram Direct'da ham shunday.
- [ ] Ixtiyoriy: Facebook Sharing Debugger'da ikkalasi.

**Natija (2026-12-29): WebP yetadi, JPEG nusxa kerak emas.** Instagram Direct'da WebP ham, JPEG ham rasm, nom va domen bilan chiqdi (skrinshot). Telegram'da ham ishlagan (egasining so'zi).

### 6. Tozalash

- [ ] Egasi: `*` DNS yozuvi va `preppa-sinov` tunnel'i o'chiriladi, Instagram'dagi havola olinadi.
- [ ] Claude: `docker compose -p preppa-sinov down`, `aziza.preppa.uz` DNS'da yo'qolgani va to'rt domen ishlashi tekshiriladi.

### 7. PR (Claude)

- [ ] `step-21-cook-site` branch'i `staging`dan. Ichida faqat hujjatlar: spec, shu reja va to'ldirilgan natijalar, SPEC "Qurish tartibi"ga 21-qadam, `HANDOFF.md`. Kod va migratsiya yo'q.

## Natijaga qarab nima o'zgaradi

| Natija | Spec'dagi o'zgarish |
|---|---|
| Wildcard ishladi | O'zgarish yo'q |
| Wildcard tunnel'da ishlamadi | Har sayt uchun hostname Cloudflare API orqali yoki dastlab qo'lda. Birinchi 10–20 oshpazga yetadi |
| 1-tugma hamma joyda T yoki S | §3.5 o'zgarmaydi |
| 1 ishlaydi, 3 ishlamaydi | Savat oldindan yoziladi, tugma oddiy havola (§3.5, §6) |
| 1 biror joyda X, 4 ishlaydi | O'sha brauzer uchun `tg://` tugmasi qo'shiladi |
| Biror joyda hech biri ishlamaydi | "Brauzerda ochish" ko'rsatmasi va nusxalash asosiy yo'l bo'ladi. Telegram'siz so'rovni 2-bosqichdan oldinga surish egasi bilan hal qilinadi |
| 2 ishlamaydi yoki Main Mini App o'chiq | Hamma botda `?start=` ishlatiladi |
| WebP chiqmadi | Taom rasmi yuklanganda JPEG nusxa ham saqlanadi, eski rasmlar uchun bir martalik job (1-PR) |

## Tugadi deb hisoblash

1. A, B, C savollarining har biriga shu faylda natija yozilgan.
2. Kerakli o'zgarishlar spec'ga kiritilgan.
3. Sinov DNS yozuvi, tunnel va konteynerlar o'chirilgan, production to'rt domeni ishlaydi.
4. Hujjat PR'i `staging`ga ochilgan. Merge egasining so'zi bilan.
