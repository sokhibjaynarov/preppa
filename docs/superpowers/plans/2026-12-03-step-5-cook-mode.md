# 5-qadam: Mini App'ning oshpaz rejimi — amalga oshirish rejasi

**Goal:** Oshpaz Mini App ichida: "boshlash" checklist'i, taomlar katalogi, kunlik menyu va e'loni (guruh postlari bilan), jonli buyurtmalar (qo'lda buyurtma va telefon mijozi bilan), ofislar va bonus qoidalari, sozlamalar. Rasmlar R2'ga 800 px WebP bo'lib tushadi. Buyurtma servisi shu qadamda yoziladi; 6-qadamda mijoz API'si shu servis ustiga quriladi (ikkinchi nusxa yo'q).

**Architecture:**
- Backend: `/api/cook/*` endpoint'lari `RequireCookTenant()` ostida; vaqt kiritish Asia/Tashkent, saqlash UTC; pul `long`.
- Buyurtma servisi (`src/Infrastructure/Orders`): deadline serverda, porsiya limiti bitta atomik `UPDATE`, buyurtma + qatorlar + `sold_count` bitta tranzaksiyada, `client_request_id` bo'yicha idempotent.
- Rasmlar: `IImageStore` (R2, AWSSDK.S3) va `ImageProcessor` (SkiaSharp): 10 MB gacha yuklash, piksel bo'yicha dekodlash chegarasi, 800 px WebP, EXIF/XMP/IPTC/ICC metadata to'liq o'chiriladi; rasm bo'lmagan fayl → 400. Bazada faqat object key.
- Menyu postlari: `menu_posts` doimiy navbat; `MenuPostPublisher` (BackgroundService) `pending` → `posted`/`failed`, `MenuPostUpdater` (BackgroundService) har 30 soniyada, faqat o'zgarish bo'lsa `editMessageCaption`. Hangfire 7-qadamda.
- Frontend: React 19 + TypeScript + Vite, TanStack Query, o'z yengil router'i, `@tma.js/sdk-react` (BackButton, MainButton), o'z komponentlari Telegram mavzusi CSS o'zgaruvchilari (`--tg-theme-*`) bilan, UI kutubxonasi yo'q; matnlar `uz.ts`/`ru.ts`; ekranlar lazy.

**Spec:** `docs/SPEC.md` — "Oshpaz paneli", "Kunlik buyurtma jarayoni", "Telegram bot" → "Menyu posti", "Bonuslar, to'lov va qarz hisobi" (bonus qoidalari), "Background job'lar va texnik talablar", "Rollar, kirish va xavfsizlik" → "Mijoz profillari", "Qabul mezonlari".

**Branch:** `step-5-cook-mode`, `master`dan.

## Qarorlar (tasdiqlangan)

1. Ro'yxatdan o'tish platforma botida qoladi (4-qadam). Mini App'da "boshlash" checklist'i: bot holati va Main Mini App, guruh havolasi va ulangan guruhlar, ofislar, taomlar, menyu.
2. Buyurtma servisi shu qadamda; uning uchta qabul mezoni shu qadamda test qilinadi. 6-qadam mijoz API'si shu servisni ishlatadi.
3. **SkiaSharp (MIT), ImageSharp emas.** Sabab: ImageSharp 3.2+ build vaqtida litsenziya kalitini talab qiladi (tekshirildi: 3.2.1 va 4.1.4 Release build'da kalitsiz xato, Debug'da ogohlantirish; 3.1.12 kalitsiz, lekin ma'lum zaifliklar GHSA-gwg2-r3hj-4w44, GHSA-wmxv-xphr-5c9g bilan).
   - `SkiaSharp` va `SkiaSharp.NativeAssets.Linux.NoDependencies` versiyalari `Directory.Packages.props`da aniq qotiriladi.
   - Docker image'da Release build ham, runtime ham ishlashi tekshiriladi: container ichida bitta rasm yuklash testi o'tadi.
   - EXIF orientation (`SKCodec.EncodedOrigin`) metadata o'chirilishidan oldin piksellarga qo'llanadi; test: orientation=6 rasm natijada to'g'ri turadi va metadata qolmaydi.
   - Qayta kodlashda EXIF, XMP, IPTC (va ICC) to'liq o'chiriladi; GPS'li rasm testi.
   - Yuklash 10 MB, dekodlash piksel bo'yicha cheklangan (sarlavhadan, dekodlashdan oldin); rasm bo'lmagan fayl → 400.
   - SPEC va CLAUDE.md'da ImageSharp → SkiaSharp, sababi bir qatorda.
   - GitHub repo ochilgach NuGet uchun Dependabot yoqiladi (kutubxona begona rasmlarni ochadi) — repo ochilganda, hozir remote yo'q.
4. MinIO yo'q. API testlarida soxta saqlagich; dev va bitta Infrastructure integratsion testi uchun alohida R2 bucket `oshpazim-dev`, kalitlar `.env`dan; kalit bo'lmasa (CI) shu test skip. SPEC va CLAUDE.md'ga yoziladi.
5. "Qabulni hozir yopish" deadline'ni hozirga suradi (server shu zahoti qabulni to'xtatadi); to'liq yopish (bonus, ledger, xulosa, post "Qabul yopildi") — 7-qadam.
6. Post rasmi: rasmi bor birinchi taom, bo'lmasa oshpaz rasmi, bo'lmasa matnli xabar. Telegram'ga JPEG yuboriladi (R2'dagi WebP'dan o'giriladi). Tugma: `has_main_web_app` bo'lsa `t.me/<bot>?startapp=m_<id>`, aks holda `t.me/<bot>?start=m_<id>`.
7. Jonli buyurtmalar: 10 soniyada bir so'rov (TanStack Query `refetchInterval`).
8. Ro'yxatdan o'tishdagi rasm (`cooks.photo_file_id`) R2'ga ko'chiriladi (`cooks.photo_key`); bot rasmi R2'dan (JPEG'ga o'girib) qo'yiladi.

## SPEC checklist

**Oshpaz paneli**
- [ ] 1. Ro'yxatdan o'tish: Mini App'da "boshlash" checklist'i (bot, Main Mini App, guruh havolasi, guruhlar, ofislar, taomlar)
- [ ] 2. Bugun: menyu holati, buyurtmalar soni va summasi, deadline taymeri, ofislar bo'yicha bonus progressi, "Qabulni hozir yopish" (deadline → hozir)
- [ ] 3. Taomlar katalogi: nom, tarkib, narx, rasm, kategoriya, standart porsiya limiti, faol/arxiv
- [ ] 4. Kunlik menyu: katalogdan tanlash, shu kunlik narx va limit; deadline, yetkazish oralig'i, guruhlar; "Kechagi menyuni nusxalash"; darhol yoki rejalashtirilgan e'lon; e'londan keyin taom qo'shish va "tugadi"
- [ ] 5. Buyurtmalar (jonli): ro'yxat, taom bo'yicha jami, ofis bo'yicha guruhlash; mijoz nomidan qo'lda qo'shish, tahrirlash, bekor qilish; telefon mijozi (ism + telefon)
- [ ] 7. Ofislar: nom, manzil, xaritadagi nuqta, qavat va izoh, mas'ul shaxs, yetkazish narxi, bonus qoidalari (tekin yetkazish, sovg'a, chegirma; ofis yoki hammasi)
- [ ] 10. Sozlamalar: bot profili (nom, tavsif, rasm), ish kunlari, standart deadline va yetkazish vaqti, to'lov ma'lumotlari, nasiyaga ruxsat (ogohlantirish yoki bloklash), til, obuna holati va tarif (ko'rish)
- 6. Deadline xulosasi — **7-qadam**
- 8–9. Mijozlar va qarzlar, hisobotlar — **2-bosqich (9-qadam)**

**Menyu posti va job'lar**
- [ ] E'lon qilinganda tanlangan har bir guruh uchun `menu_posts`da `pending` qator
- [ ] `pending` postlar `publish_at` kelganda yuboriladi: `posted` (`message_id`, `posted_at`) yoki `failed` (`error`); rasm va matn (taomlar, narxlar, deadline, yetkazish vaqti); url tugma
- [ ] Post hisoblagichi ko'pi bilan 30 soniyada, faqat o'zgarish bo'lsa yangilanadi (`editMessageCaption`)
- Deadline'da post "Qabul yopildi" va tugma olib tashlanadi — **7-qadam**

**Buyurtma servisi**
- [ ] Deadline serverda tekshiriladi
- [ ] Porsiya limiti bitta atomik `UPDATE`; 0 qator → "tugadi"
- [ ] Buyurtma, qatorlari va `sold_count` bitta tranzaksiyada
- [ ] `client_request_id` bo'yicha idempotent; bekor qilinmagan buyurtma (menyu, mijoz) bo'yicha bitta
- [ ] Nasiya limiti: ogohlantirish yoki bloklash (`cooks.credit_block`) — balans 9-qadamda paydo bo'ladi, hozir balans 0

**Rasmlar**
- [ ] Taom va oshpaz rasmi R2'ga 800 px WebP, metadata o'chirilgan; bazada faqat key; Mini App R2 domenidan o'qiydi
- [ ] 10 MB chegarasi, piksel chegarasi, rasm bo'lmagan fayl → 400
- [ ] Ro'yxatdan o'tishdagi rasm R2'ga ko'chiriladi; bot rasmi R2'dan

**Qabul mezonlari**
- [ ] Mijoz: deadline'dan 1 soniya keyin yuborilgan buyurtma rad etiladi (buyurtma servisi)
- [ ] Mijoz: limit 5, 6 ta parallel buyurtma → 5 tasi o'tadi, 1 tasiga "tugadi" (buyurtma servisi)
- [ ] Mijoz: bir xil `client_request_id` → bitta buyurtma (buyurtma servisi)
- [ ] Mijoz: buyurtmadan keyin 30 soniya ichida post yangilanadi — oshpaz qo'shgan buyurtma bilan shu qadamda; mijoz buyurtmasi bilan **6-qadam**
- [ ] Oshpaz: "Kechagi menyuni nusxalash" va e'lon birgalikda 1 daqiqadan kam
- [ ] Oshpaz: menyu e'lonida har bir guruh uchun `pending` qator
- [ ] Oshpaz: bot guruhga qo'shilgandan 1 daqiqa ichida guruh panelda (UI)
- [ ] Platforma: A oshpaz tokeni bilan B oshpazning menyusi, buyurtmasi, mijozi (va yangi: taomi, ofisi, bonus qoidasi) → 404
- [ ] Botlar: guruhdagi menyu posti oshpaz botining nomi va rasmi bilan
- [ ] Rasmlar: taom rasmi R2'ga 800 px WebP, Mini App uni R2 domenidan ochadi
- [ ] Rasmlar: oshpaz rasmi R2'ga ko'chiriladi va panelda almashtiriladi
- [ ] Tezlik: JS bundle gzip'da 250 KB dan kichik (build'da tekshiruv)
- Oshpaz: deadline'dan keyin 1 daqiqa ichida ro'yxatlar — **7-qadam**
- Oshpaz: bonus chegarasi va bekor qilish — **7-qadam**

## Vazifalar

1. Rasmlar: SkiaSharp + AWSSDK.S3, `ImageProcessor`, `IImageStore`/`R2ImageStore`, sozlamalar; testlar (GPS metadata, EXIF orientation=6, 800 px WebP, rasm emas → xato, 10 MB va piksel chegarasi; R2 integratsion testi kalit bo'lmasa skip; Docker image ichida rasm yuklash).
2. Buyurtma servisi va uchta mezon testi.
3. Oshpaz API: taomlar (+rasm), ofislar, bonus qoidalari, sozlamalar (+rasm), menyular (yaratish, nusxalash, e'lon, taom qo'shish, "tugadi", qabulni yopish), bugun, buyurtmalar, telefon mijozi, "boshlash" holati; izolyatsiya testlari.
4. Menyu postlari: publisher va updater, post matni/rasmi/tugmasi; testlar.
5. Oshpaz rasmini R2'ga ko'chirish, bot rasmi R2'dan.
6. Frontend: API klienti, TanStack Query, router, komponentlar, ekranlar, i18n; Vitest testlari; bundle tekshiruvi.
7. Hujjatlar: SPEC, CLAUDE.md, `.env.example`, compose.
