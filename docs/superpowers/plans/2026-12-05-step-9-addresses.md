# 9-qadam: manzillar va xarita — amalga oshirish rejasi

> **Agent uchun:** vazifalar tartib bilan bajariladi, har birida avval yiqiladigan test, keyin kod (TDD). Checkbox (`- [ ]`) — kuzatish uchun.

**Goal:** "Ofis" o'rniga yagona tushuncha — manzil: umumiy (`shared`, oshpazniki) va shaxsiy (`personal`, mijozniki). `offices` → `addresses` bitta migratsiyada, buyurtmada manzil nusxasi (`orders.address_snapshot`), xarita (MapLibre GL + OpenFreeMap, lazy chunk), joylashuv (Telegram LocationManager, zaxira yo'l — oshpaz boti orqali `request_location`), oshpaz panelida xarita ("Manzillar", "Xulosa"). UI, i18n va `message_templates`da "ofis" so'zi qolmaydi.

**Architecture:**
- Ma'lumot: `addresses` (oshpazga tegishli, `cook_id` + `TenantFilter`; mijoz sessiyasida qo'shimcha `CustomerFilter`: umumiy qatorlar va faqat o'z shaxsiy qatorlari). Buyurtma `address_id` (guruhlash, bonus) va `address_snapshot` (jsonb; xulosa, ro'yxatlar, tarix shundan o'qiydi).
- Server buyurtma manzilini o'zi tekshiradi: o'z faol shaxsiy manzili, o'z standart umumiy manzili yoki so'rovdagi imzolangan guruh havolasiga bog'langan faol umumiy manzil. Boshqasi — 404.
- Joylashuv: Mini App LocationManager → xaritada pin. Xarita ishlamasa (WebGL yo'q, style/tile xatosi, 10 s) — `location_requests` (10 daqiqa) + oshpaz botida `request_location` tugmasi, telefon tasdig'i sxemasi bilan bir xil.
- Xarita: `maplibre-gl` faqat lazy chunk'da (`manualChunks`), style URL `GET /api/maps/config` dan (`Maps:StyleUrl`). `scripts/bundle-size.mjs` ikki chegaraga bo'linadi.

**Tech Stack:** .NET 10 / EF Core 10 + Npgsql 10.0.4, xUnit v3 + Testcontainers (postgres:18.7-trixie); Mini App: React 19, Vite 8, `@tma.js/sdk-react` 3.0.23 (`locationManager`), Vitest + happy-dom, `maplibre-gl` (versiya — Qaror 1, aniq qotiriladi); Landing: Astro + Playwright.

**Spec:** `docs/SPEC.md` — "Manzillar va xarita" (to'liq), "Mijoz Mini App'i" (onboarding, savat, profil, menyu progressi), "Oshpaz paneli" (2 "Bugun", 5 "Buyurtmalar", 6 "Xulosa" xaritasi, 7 "Manzillar", 10 "Sozlamalar" `default_delivery_fee`), "Telegram bot" (guruh posti progressi, `/today`), "Bonuslar, to'lov va qarz hisobi" (faqat umumiy manzil), "Owner-bot" (kechki hisobot, "Mening ofisim yo'q" olib tashlanadi), "Landing page", "Rollar, kirish va xavfsizlik" (shaxsiy manzil ruxsatlari, `CustomerFilter`), "Ma'lumotlar modeli", "Background job'lar va texnik talablar" (tezlik, loglar), "Qabul mezonlari" → "Manzillar va xarita". Kontekst: `docs/HANDOFF.md` → "9-qadam uchun kodni o'rganish natijalari".

**Branch:** `step-9-addresses`, `master`dan (`b22ed5e`, PR #9 merge'idan keyin).

## Global Constraints

- Izolyatsiya: begona oshpazning yoki boshqa mijozning manzili id bilan so'ralsa 404. Har bir yangi `/api/customer/*` endpoint'ga `CustomerIsolationTests`da probe (meta test `EveryCustomerEndpoint_HasAnIsolationProbe` probesiz endpoint'ni yiqitadi). Yangi `/api/cook/*` endpoint'lar `CookIsolationTests`da.
- Shaxsiy manzil matni, nuqtasi va boshqa maydonlari `/api/admin/*`, owner-bot, loglar, Sentry va `events`ga chiqmaydi (faqat soni).
- Pul `long`, butun so'm. Buyurtma + nusxa + `sold_count` bitta tranzaksiyada (mavjud qoida). Manzil yaratish ikki marta bosilganda ikkita qator yaratmaydi (Qaror 4).
- Vaqt: `location_requests.expires_at` UTC, 10 daqiqa (`PhoneVerificationRequest.Lifetime` bilan bir xil konstanta uslubi).
- Bundle: asosiy JS (xarita chunk'isiz) ≤ 250 KB gzip, xarita chunk'i ≤ 300 KB gzip, MapLibre kirish chunk'iga yoki uning statik importlariga tushsa build yiqiladi.
- `tile.openstreetmap.org` kodda yo'q (test). Style URL kodda qattiq yozilmaydi (faqat `appsettings.json` standart qiymati).
- Yangi xato kodlari uz va ru matni bilan (`ErrorCodeTranslationsTests`). Yangi i18n kalitlari `uz.ts` va `ru.ts`ga birga.
- Mini App: ranglar faqat `@theme` tokenlaridan, ikonkalar `Icon`dan, bosiladigan element ≥ 44×44 px, asosiy amal MainButton'da.
- Har commit oldidan: `dotnet build`, tegishli `dotnet test --project ...`, `npm --prefix web/miniapp run lint && npm --prefix web/miniapp test`.

## Review Focus

1. **Migratsiya ma'lumotni yo'qotmasin:** eski `offices` qatorlari, `orders.office_id`, bonus qoidalari va `group_offices` qayta nomlanadi, o'chirilib qayta yaratilmaydi; eski buyurtmalarning `address_snapshot`i to'ldiriladi → Task 2 dagi "eski sxemadan ko'chirish" testi.
2. **Shaxsiy manzil oqib chiqishi:** `CustomerFilter`, buyurtma manzili tekshiruvi, admin va owner-bot javoblari, loglar → Task 3, 5, 9 testlari.
3. **Bonus faqat umumiy manzilda:** shaxsiy manzildagi 10 ta buyurtma tekin yetkazish bermaydi va chegaraga sanalmaydi → Task 5.
4. **Snapshot haqiqatan ishlatiladi:** manzil tahrirlangach yoki faol emas qilingach xulosa, qadoqlash va yetkazish ro'yxati eski matnni ko'rsatadi → Task 5 va 8.
5. **Bundle:** MapLibre statik import bilan kirish chunk'iga tushmasin → Task 12 dagi build tekshiruvi.

## SPEC checklist

**Manzillar va xarita — tushuncha va model**
- [ ] Yagona tushuncha "manzil": `shared` (oshpaz yaratadi, guruhlarga bog'lanadi, bonus faqat shu yerda, mas'ul shaxs, telefon, o'z yetkazish narxi) va `personal` (mijoz yaratadi; telefon mijozinikini oshpaz kiritadi; bonus yo'q; narx `cooks.default_delivery_fee`)
- [ ] `offices` → `addresses`, `group_offices` → `group_addresses`, `office_id` → `address_id` (`cook_customers` → `default_address_id`, `orders`, `bonus_rules`, `bonus_applications`), `courier_links.office_ids` → `address_ids`; entity, endpoint, rate limit, DTO, i18n kalitlari nomlari — bitta migratsiya
- [ ] Maydonlar: `kind`, `cook_customer_id` (faqat personal'da, majburiy), `name`, `lat`, `lng`, `address_text`, `entrance`, `floor`, `apartment`, `landmark`, `note`, `contact_name`, `contact_phone`, `delivery_fee` (uchalasi faqat shared'da), `active`; `floor_note` bo'linadi (eski qiymat `note`ga ko'chadi)
- [ ] Nuqta majburiy; istisno: oshpaz telefon mijozi uchun kiritgan shaxsiy manzil (unda `address_text` majburiy). Nuqtasiz manzil xaritada chiqmaydi, faqat ro'yxatda
- [ ] Bir nechta shaxsiy manzil, bittasi standart (`cook_customers.default_address_id`; guruhdan tanlangan umumiy manzil ham standart bo'la oladi); standart savatda oldindan tanlanadi
- [ ] Manzil o'chirilmaydi, `active = false`; faol emas manzilga yangi buyurtma berilmaydi
- [ ] Shaxsiy manzil har bir oshpazda alohida (A oshpazdagi "Uy" B oshpazda ko'rinmaydi)
- [ ] `cooks.default_delivery_fee` (yangi ustun) va oshpaz "Sozlamalar"ida maydon
- [ ] `location_requests` (user_id, bot_id, expires_at, lat, lng, received_at; unique (user_id, bot_id))

**Buyurtmadagi nusxa**
- [ ] Buyurtma berilganda va tahrirda manzil almashsa `orders.address_snapshot`: tur, nom, nuqta, matn, kirish, qavat, xonadon, mo'ljal, izoh, umumiy manzilda mas'ul shaxs va telefoni; mijoz telefoni nusxaga kirmaydi
- [ ] Xulosa, qadoqlash va yetkazish ro'yxatlari, buyurtmalar tarixi nusxadan o'qiydi; `orders.address_id` guruhlash va bonus uchun qoladi. Kuryer sahifasi — **13-qadam**

**Mijoz manzili qanday tanlanadi**
- [ ] Onboarding: guruh havolasi bilan kelgan va guruhga umumiy manzil bog'langan bo'lsa, o'sha manzillar; bitta bo'lsa avtomatik. Aks holda xaritada nuqta → shaxsiy manzil
- [ ] Server tekshiruvi: o'z faol shaxsiy, o'z standart umumiy yoki imzolangan guruh havolasiga bog'langan faol umumiy manzil; boshqasi 404
- [ ] Umumiy manzillar mijozga hech qachon to'liq ro'yxat bo'lib ko'rinmaydi
- [ ] 6-qadamdagi "Mening ofisim yo'q" (`office-request`, `RateLimits.OfficeRequests`, `cook.office_request` shabloni, UI) olib tashlanadi

**Joylashuv va xarita**
- [ ] "Hozirgi joylashuvim" → `locationManager.requestLocation()`; ruxsat yo'q yoki qo'llanmasa — xaritadan qo'lda
- [ ] MapLibre GL JS + OpenFreeMap; `Maps:StyleUrl` (standart `https://tiles.openfreemap.org/styles/liberty`), Mini App API'dan oladi; `tile.openstreetmap.org` yo'q; OSM attribution doim ko'rinadi (yig'ilmaydi, `compact: false`)
- [ ] Pin: olingan nuqta pin bilan; pin surilsa yoki xaritaning boshqa joyi bosilsa saqlanadigan nuqta o'zgaradi
- [ ] Geokoder yo'q, Yandex Maps API yo'q; matn maydonlarini mijoz o'zi yozadi
- [ ] MapLibre lazy chunk: faqat manzil yoki xarita ekranida; menyu, savat, buyurtmalar uni yuklamaydi
- [ ] Zaxira yo'l: WebGL yo'q yoki xarita 10 soniyada yuklanmasa "Joylashuvni bot orqali yuborish": `POST /api/customer/location-request` (outbox orqali `request_location` tugmali xabar), `can_message` yo'q bo'lsa avval `requestWriteAccess`; webhook'da shaxsiy chatdagi `location` faqat shu `from.id` + shu bot uchun muddati o'tmagan so'rov bo'lsa yoziladi; so'rovsiz, muddati o'tgan, guruhdagi joylashuv e'tiborsiz; bot klaviaturani olib tashlab Mini App'ga qaytish (web_app) tugmasi bilan javob beradi; Mini App so'rov holatini so'rab turadi va "Joylashuv olindi" ko'rsatadi

**Oshpaz paneli**
- [ ] 7 "Manzillar": umumiy manzillar xaritada va ro'yxatda; nom, nuqta (xaritadan yoki "Hozirgi joylashuvim"), matn, kirish, qavat, xonadon, mo'ljal, izoh, mas'ul shaxs va telefoni, yetkazish narxi, bog'langan guruhlar, bonus qoidalari; shaxsiy manzillar bu ro'yxatda yo'q
- [ ] 6 "Xulosa": yetkazish ro'yxati — avval umumiy (nomi bo'yicha), keyin shaxsiy (mijoz ismi bo'yicha); matn, kirish, qavat, xonadon, mo'ljal, izoh, telefon (umumiyda mas'ul, shaxsiyda mijoz), naqd summa; hammasi nusxadan; Mini App'da nuqtalar xaritada
- [ ] 5 "Buyurtmalar": manzil bo'yicha guruhlash; telefon mijozi buyurtmasida manzil tanlash (uning shaxsiy manzili, nuqtasiz ham) yoki umumiy manzil
- [ ] 2 "Bugun": umumiy manzillar bo'yicha bonus holati
- [ ] "To'landi" manzil bo'yicha (`/menus/{id}/addresses/{addressId}/cash-paid`)
- [ ] 10 "Sozlamalar": shaxsiy manzilga yetkazish narxi
- [ ] Mijoz kartasidagi shaxsiy manzillar — **10-qadam** (mijozlar ekrani)

**Telegram, bonus, hisobotlar**
- [ ] Guruh posti: faqat shu guruhga bog'langan umumiy manzillar progressi; shaxsiy hech qachon; bog'langani yo'q — progress yo'q
- [ ] CloseDeadlines (`MenuCloser`): faqat umumiy manzildagi buyurtmalar sanaladi va bonus oladi
- [ ] `/today`, deadline xulosasi, "Qo'shimcha buyurtma" va "Yangi buyurtma" xabarlari — manzil nusxasi bilan
- [ ] Kechki hisobot: ikki va undan ko'p manzil bo'lsa umumiy manzillar nomi bilan, shaxsiylar bitta "shaxsiy" soni bilan
- [ ] Admin statistikasi va owner-bot shaxsiy manzil matni va nuqtasini qaytarmaydi (faqat soni)

**Maxfiylik**
- [ ] Support va owner shaxsiy manzilni ko'rmaydi (faqat soni). Oshpaz nomidan kirish UI va sessiyasi — **14-qadam**; API'da shaxsiy maydonlarni bitta mapper'dan berish hozir (Qaror 9)
- [ ] Mijoz sessiyasida `addresses`ga `CustomerFilter`
- [ ] Koordinata va manzil matni loglarga, Sentry'ga va `events`ga yozilmaydi

**Landing va matnlar**
- [ ] Landing matni "manzil"ga: "Jamoaviy bonus: bitta manzildan (masalan, ofisdan) 10 ta buyurtma bo'lsa, yetkazish tekin"; `Hero`, `Features`, `HowItWorks`, `BeforeAfter`, `PhoneMock`, `BaseLayout` (og:image:alt), `index.astro` (title). OG rasmda "ofis" bo'lsa, `npm run og` bilan qayta yaratiladi
- [ ] Mini App va admin i18n (uz, ru) va `message_templates`da "ofis"/"офис" yo'q (test)
- [ ] Landing rus versiyasi — **15-qadam**

**Backlog'da qoladi**
- Tile'larni o'z serverimiz orqali proxy/kesh yoki OpenFreeMap self-host — **15-qadam**
- Kuryer sahifasi (xarita, Yandex/Google havolalari, telefonlar) — **13-qadam**; bu qadamda faqat `courier_links.address_ids` qayta nomlanadi va `/api/maps/config` anonim qilinadi
- Admin "Manzillar" tabi (har bir umumiy manzil statistikasi, shaxsiylar soni) va buyurtmalar jadvali — **14-qadam**

## Qabul mezonlari ("Manzillar va xarita", 9-qadam) → test

| # | Mezon | Test |
| --- | --- | --- |
| Q1 | Guruhdan kelgan yangi mijozga guruh manzillari, bittasi avtomatik; guruh/manzil yo'q — shaxsiy manzil va buyurtma | `CustomerOnboardingTests` (API), `onboarding.test.tsx` |
| Q2 | Bir nechta shaxsiy manzil, bittasi standart, savatda oldindan tanlangan | `CustomerAddressTests`, `cart.test.tsx` |
| Q3 | Mijoz manzili nuqtasiz saqlanmaydi; oshpaz telefon mijozi uchun nuqtasiz (matn bilan) saqlaydi, xaritada chiqmaydi | `CustomerAddressTests`, `CookCustomerAddressTests`, `summaryMap.test.tsx` |
| Q4 | Manzil tahrirlansa yoki faol emas qilinsa eski buyurtma, xulosa, yetkazish ro'yxati eski manzilni ko'rsatadi | `OrderServiceAddressTests` (Infra), `MenuSummaryTests` (API) |
| Q5 | Shaxsiy manzilni boshqa mijoz (shu/boshqa oshpazda) va boshqa oshpaz ko'rmaydi, buyurtma bera olmaydi: 404; admin va owner-bot matn/nuqta qaytarmaydi | `CustomerIsolationTests`, `CookIsolationTests`, `CustomerOrderTests`, `AdminPersonalAddressPrivacyTests`, `OwnerBotTests` |
| Q6 | Bonus faqat umumiy manzilda; guruh postida faqat bog'langan umumiy manzillar progressi | `MenuCloserTests`, `OfficeBonuses`→`AddressBonuses` domen testlari, `MenuPostRendererTests` |
| Q7 | "Hozirgi joylashuvim" nuqtasi pin bo'ladi; pin surilsa yoki xarita bosilsa nuqta o'zgaradi | `mapPicker.test.tsx` (maplibre mock) |
| Q8 | Zaxira yo'l: faqat shu foydalanuvchining muddati o'tmagan so'rovi qabul qilinadi; so'rovsiz, eskirgan, guruhdagi — e'tiborsiz | `LocationRequestTests` (API, webhook), `locationFallback.test.tsx` |
| Q9 | MapLibre faqat xarita ekranida; asosiy ≤ 250 KB, xarita ≤ 300 KB; MapLibre kirish chunk'iga tushsa build yiqiladi | `bundle-size.test.ts`, `lazyMap.test.tsx`, `npm run build` |
| Q10 | Style URL sozlamadan, kodda `tile.openstreetmap.org` yo'q, OSM attribution ko'rinadi | `MapsConfigTests` (API), `noOsmTileServer.test.ts`, `mapPicker.test.tsx` |
| Q11 | i18n (uz, ru; Mini App va admin) va `message_templates`da "ofis" yo'q; `offices` → `addresses` | `noOfficeWord.test.ts` (Mini App, admin), `MessageTemplateWordingTests` (Infra), `SchemaTests` |
| Q12 | "Manzillar" va "Xulosa" ekranlarida manzillar xaritada | `addresses.test.tsx`, `summaryMap.test.tsx` |

Qo'shimcha (oldingi qadamlardan, 9-qadamda o'zgaradi): 659 (A oshpaz → B manzili 404), 662 (onboarding/profilda faqat guruh manzillari; soxta imzo — ro'yxat yo'q), 653 (chegarasi 10 — tekin yetkazish, endi umumiy manzil), 639 (yangi mijoz 1 daqiqada: telefon + manzil — qo'lda sinov).

## Migratsiya rejasi (`20261205xxxxxx_Addresses`, bitta migratsiya)

EF `migrations add` bilan yaratiladi, keyin qo'lda tahrirlanadi: hamma qayta nomlash `RenameTable`/`RenameColumn`/`RenameIndex` va `ALTER TABLE ... RENAME CONSTRAINT` bilan, hech bir jadval o'chirilib qayta yaratilmaydi. Oxirida `dotnet ef migrations has-pending-model-changes` toza bo'lishi kerak.

1. **Qayta nomlash:** `offices` → `addresses` (PK, FK, indekslar: `pk_addresses`, `ix_addresses_*`, `fk_*_addresses_*`); `offices.address` → `address_text`; `group_offices` → `group_addresses`, `office_id` → `address_id`; `cook_customers.office_id` → `default_address_id`; `orders.office_id` → `address_id`; `bonus_rules.office_id` → `address_id`; `bonus_applications.office_id` → `address_id`; `courier_links.office_ids` → `address_ids`.
2. **Yangi ustunlar:** `addresses.kind text NOT NULL DEFAULT 'shared'` (keyin default olib tashlanadi), `cook_customer_id bigint NULL` (FK `(cook_customer_id, cook_id)` → `cook_customers`), `entrance`, `floor`, `apartment`, `landmark`, `note` (text NULL), `client_request_id uuid NULL` (Qaror 4); `delivery_fee` NULL bo'ladi (shaxsiyda NULL). `cooks.default_delivery_fee bigint NOT NULL DEFAULT 0` (Qaror 5). `orders.address_snapshot jsonb`.
3. **Ma'lumot ko'chirish:** `floor_note` → `note` (`UPDATE addresses SET note = floor_note`), keyin `floor_note` o'chiriladi (production'da foydalanuvchi yo'q — SPEC qarori). Eski buyurtmalar: `UPDATE orders o SET address_snapshot = jsonb_build_object('kind','shared','name',a.name,'lat',a.lat,...) FROM addresses a WHERE a.id = o.address_id`, keyin `address_snapshot SET NOT NULL`.
4. **CHECK'lar:** `ck_addresses_kind` (`kind IN ('shared','personal')`); `ck_addresses_owner` (shared ⇔ `cook_customer_id IS NULL`); `ck_addresses_shared_only` (personal'da `contact_name`, `contact_phone`, `delivery_fee` NULL; shared'da `delivery_fee` NOT NULL, ≥ 0); `ck_addresses_point_pair` (`(lat IS NULL) = (lng IS NULL)`); `ck_addresses_point_or_text` (nuqta yoki `address_text`); `ck_addresses_shared_point` (shared'da nuqta majburiy — eski nuqtasiz dev qatorlari: Qaror 2); lat/lng diapazoni. Mijoz yaratgan shaxsiy manzilda nuqta majburiyligi API darajasida (DB'da "kim yaratgan" ustuni yo'q) va test bilan.
5. **Indekslar:** `ix_addresses_cook_customer_id_cook_id` (`WHERE kind='personal'`), unique `(cook_id, client_request_id) WHERE client_request_id IS NOT NULL`. `group_addresses` faqat shared'ga ishora qilishi — API tekshiruvi + test (trigger yo'q).
6. **`location_requests`:** `id`, `user_id` (FK users), `bot_id` (Telegram bot id, `phone_verification_requests` kabi), `expires_at`, `lat`, `lng`, `received_at`, `created_at`; unique `(user_id, bot_id)`; `ck_location_requests_point_pair`. Tenant'siz (telefon so'rovi kabi platforma jadvali), muddati o'tganlari `cleanup-expired-links` job'ida o'chiriladi.
7. **`message_templates` matnlari** (yangi migratsiyada `UPDATE`, eski migratsiyalar o'zgarmaydi): `customer.order_accepted` ("Ofis: {office}" → "Manzil: {address}"), `cook.summary.office` → `cook.summary.address`, `post.bonus.*` va qo'shimcha/yangi buyurtma xabarlarida `{office}` → `{address}`, `owner.report.cook` `{offices}` → `{addresses}`, platforma bot matnlari va oshpaz boti tavsifidagi "ofis"/"офис" (`BotProvisioning`) — yangi matn; `cook.office_request` o'chiriladi. Yangi shablonlar: `customer.location_request` (tugmali xabar), `customer.location_request.button`, `customer.location_received` (+ "Mini App'ga qaytish" tugmasi). Oshpaz o'zi o'zgartirgan nusxalar (`cook_id` NOT NULL) ham shu kalitlar bo'yicha yangilanadi.
8. **Down():** teskari qayta nomlash (dev uchun); `floor_note` qayta `note`dan to'ldiriladi, yangi ustunlar va `location_requests` o'chiriladi.

## Vazifalar

### Task 1: Domen — manzil, tur, nusxa, qoidalar
**Files:** `src/Domain/Addresses/{Address,AddressKind,AddressSnapshot,AddressRules}.cs`, `src/Domain/Users/LocationRequest.cs`, `tests/Domain.Tests/Addresses/*`
- [ ] Yiqiladigan testlar: `AddressRules.Validate` — mijoz yaratgan shaxsiyda nuqta majburiy; oshpaz kiritgan shaxsiyda nuqta ixtiyoriy, matn majburiy; shared'da nuqta, nom majburiy; lat [-90,90], lng [-180,180]; `AddressSnapshot.From(address)` personal'da mas'ul shaxs/telefon yo'q; `DeliveryFee.For(address, cook)` (shared → `address.DeliveryFee`, personal → `cook.DefaultDeliveryFee`).
- [ ] Kod; `OfficeBonuses` → `AddressBonuses` (`BonusOrder.AddressId`, faqat shared buyurtmalar kiradi — test).

### Task 2: Qayta nomlash va migratsiya
**Files:** `src/Domain/**` (entity'lar), `src/Infrastructure/Persistence/Configurations/*`, `Migrations/20261205*_Addresses.cs`, `tests/Infrastructure.Tests/Schema/*`, `tests/Infrastructure.Tests/Migrations/AddressesMigrationTests.cs`
- [ ] Yiqiladigan testlar: `SchemaExpectations` (`addresses`, `group_addresses`, `location_requests`, yangi ustunlar, `offices` yo'q); `ConstraintTests` (har bir CHECK uchun bittadan rad etiladigan INSERT); `AddressesMigrationTests` — baza `OwnerBot` migratsiyasigacha ko'tariladi, eski sxemada ofis + guruh bog'lanishi + bonus qoidasi + buyurtma yoziladi, keyin oxirgi migratsiya: qatorlar saqlangan, `note` = eski `floor_note`, buyurtmada `address_snapshot` to'ldirilgan; `MessageTemplateWordingTests` — barcha `message_templates` qatorlarida `ofis`/`офис` (registrsiz) va `{office` yo'q, `cook.office_request` yo'q.
- [ ] Kod: entity va konfiguratsiyalar qayta nomlanadi (mexanik, butun `src` va `tests`), migratsiya qo'lda tahrirlanadi, `has-pending-model-changes` toza. Mavjud 750 test yashil qoladi (faqat nomlar o'zgaradi).

### Task 3: `CustomerFilter` va tenant
**Files:** `OshpazimDbContext.Tenancy.cs`, `tests/Infrastructure.Tests/Tenancy/*`
- [ ] Yiqiladigan test: mijoz konteksida `Addresses` faqat `kind = shared` va o'z `cook_customer_id`li qatorlarni beradi; boshqa mijozning shaxsiy manzili `Find`/`FirstOrDefault`da yo'q; boshqa oshpazniki `TenantFilter` bilan yo'q.
- [ ] Kod: `modelBuilder.Entity<Address>().HasQueryFilter(CustomerFilter.Name, ...)`. (Umumiy manzilning mijozga ko'rinishi endpoint darajasida: imzolangan guruh havolasi yoki standart manzil.)

### Task 4: Xaritalar sozlamasi `GET /api/maps/config`
**Files:** `src/Api/Maps/{MapsOptions,MapsEndpoints}.cs`, `appsettings.json`, `deploy/.env.example`, `docker-compose.yml` (`MAPS_STYLE_URL` → `Maps__StyleUrl`), `tests/Api.Tests/Maps/MapsConfigTests.cs`
- [ ] Yiqiladigan testlar: anonim so'rov 200 va sozlamadagi URL; sozlama o'zgarsa javob o'zgaradi; bo'sh yoki `https` bo'lmagan URL startda validatsiya xatosi; repo bo'ylab `tile.openstreetmap.org` yo'q (`src`, `web/*/src`).
- [ ] Kod (Qaror 8: anonim, `Cache-Control: public, max-age=300`).

### Task 5: Buyurtma servisi — manzil tekshiruvi, nusxa, narx, bonus
**Files:** `src/Infrastructure/Orders/OrderService.cs`, `OrderPayments.cs`, `Menus/MenuCloser.cs`, `tests/Infrastructure.Tests/Orders/OrderServiceAddressTests.cs`, `Menus/MenuCloserTests.cs`
- [ ] Yiqiladigan testlar: (a) mijoz o'z faol shaxsiy manziliga → OK, nusxa to'liq, `delivery_fee = cooks.default_delivery_fee`; (b) boshqa mijozning shaxsiy manzili, boshqa oshpazniki, boshqa guruhning umumiy manzili, imzosi soxta guruh, faol emas manzil → `AddressNotFound` (API'da 404); (c) standart umumiy manzil guruh havolasisiz → OK; (d) tahrirda manzil almashsa nusxa va narx yangilanadi, almashmasa nusxa o'zgarmaydi; (e) buyurtmadan keyin manzil tahrirlansa/faol emas qilinsa buyurtma nusxasi eski (Q4); (f) shaxsiy manzildan chegarasi 10 bo'lgan 10 ta buyurtma — bonus yo'q, umumiy manzil sanog'iga kirmaydi; umumiydan 10 ta — hammasida 0 so'm (Q6, 653); (g) oshpaz telefon buyurtmasi: telefon mijozining nuqtasiz manzili → OK; Telegram mijozining shaxsiy manzili → OK; (h) "Hammasi to'landi" manzil bo'yicha (shaxsiy manzil ham guruh kaliti).
- [ ] Kod: `FindActiveAddressAsync(cookCustomer, addressId, groupRef)`, nusxa buyurtma tranzaksiyasi ichida.

### Task 6: Mijoz API — manzillar, standart manzil, onboarding
**Files:** `src/Api/Customers/{CustomerAddressEndpoints,CustomerProfileEndpoints,CustomerContracts,CustomerOrderEndpoints}.cs`, `RateLimits.cs`, `tests/Api.Tests/Customers/*`
- [ ] Yiqiladigan testlar:
  - `GET /api/customer/addresses?g=<imzolangan guruh>` — o'z shaxsiy manzillari + standart umumiy + shu guruhga bog'langan faol umumiy; imzo soxta → guruh manzillari yo'q (662); boshqa guruh manzili, mas'ul telefoni chiqmaydi.
  - `POST /api/customer/addresses` — nuqtasiz 400 `address_point_required` (Q3); `client_request_id` takrori → bitta qator (Qaror 4); `PATCH /{id}`, `POST /{id}/deactivate` (standart bo'lsa `default_address_id = NULL`); `PUT /api/customer/default-address` (shaxsiy yoki imzolangan guruhdagi umumiy).
  - Buyurtma so'rovida `addressId` (+ `g`); yo'q bo'lsa standart; ikkalasi ham yo'q → 400 `address_required`.
  - Onboarding (Q1): guruhda bitta manzil → avtomatik standart; bir nechta → tanlov; guruhsiz → shaxsiy manzil yaratish va buyurtma.
  - `office-request` endpoint'i va rate limit'i yo'q (404/route yo'q), uning testlari o'chiriladi.
  - Preview sessiyasida barcha yozuvchi manzil endpoint'lari 403 `cook_preview`.
  - `CustomerIsolationTests`: har bir yangi route uchun probe (boshqa mijozning manzil id'si → 404; boshqa oshpazniki → 404).
- [ ] Kod; xato kodlari uz/ru (`ErrorCodeTranslationsTests`).

### Task 7: Zaxira yo'l — `location_requests` va bot
**Files:** `src/Api/Customers/LocationRequestEndpoints.cs`, `src/Api/Telegram/LocationMessageHandler.cs`, `Telegram/CookBots/CookBotUpdateHandler.cs`, `Jobs/CleanupExpiredLinks*`, `tests/Api.Tests/Telegram/LocationRequestTests.cs`
- [ ] Yiqiladigan testlar (Q8): `POST /api/customer/location-request` — so'rov yoziladi (takror — yangilanadi, unique), outbox'da `request_location` tugmali xabar; `can_message = false` → 409 `write_access_required` (Mini App avval `requestWriteAccess`); webhook: shaxsiy chatda shu `from.id` + shu bot, muddati o'tmagan → nuqta yoziladi, bot `remove_keyboard` + web_app tugmali javob; so'rovsiz, eskirgan (11 daqiqa, `ManualTimeProvider`), guruhdagi, boshqa botniki, boshqa foydalanuvchiniki → e'tiborsiz (bazada o'zgarish yo'q, javob yo'q); `GET /api/customer/location-request` → `pending` / `received` (nuqta bilan) / `expired`; rate limit; preview → 403; cleanup eskirganlarni o'chiradi; loglarda koordinata yo'q (`CapturingLoggerProvider`).
- [ ] Kod; `/api/cook/location-request` — Qaror 7.

### Task 8: Oshpaz API — umumiy manzillar, telefon mijozi manzili, xulosa, sozlamalar
**Files:** `src/Api/Cooks/{CookAddressEndpoints (eski CookOfficeEndpoints),CookCustomerEndpoints,CookGroupEndpoints,CookOrderEndpoints,CookTodayEndpoints,MenuSummaryResponse,AddressBonusProgress,CookReadEndpoints}.cs`, `Deadlines/{DeadlineSummary,CookNotifications}.cs`, `tests/Api.Tests/Cooks/*`, `Isolation/CookIsolationTests.cs`
- [ ] Yiqiladigan testlar:
  - `/api/cook/addresses` (faqat shared; yangi maydonlar; nuqtasiz 400; arxiv/tiklash), guruhga faqat shared bog'lanadi (personal id → 404).
  - `/api/cook/customers/{id}/addresses` — telefon mijozi uchun shaxsiy manzil (nuqta ixtiyoriy, matn majburiy); Telegram mijozi uchun → Qaror 6.
  - Sozlamalar: `defaultDeliveryFee` (≥ 0, `long`).
  - Xulosa (`GET /menus/{id}/summary`) va deadline xabarlari: yetkazish ro'yxati tartibi (umumiy nomi bo'yicha, keyin shaxsiy mijoz ismi bo'yicha), telefonlar (umumiyda mas'ul, shaxsiyda `users.phone`), nuqtalar ro'yxati (xarita uchun, nuqtasizlar `lat = null`), hammasi nusxadan (manzil tahririda eski matn — Q4); 4096 belgi bo'linishi saqlanadi.
  - `/today` va "Bugun": bonus holati faqat umumiy manzillar bo'yicha.
  - `cash-paid` yangi route'da.
  - `CookIsolationTests`: B oshpazning manzili, mijoz manzili → 404 (659). Topilma: hozir cook endpoint'lari uchun "har bir endpoint'da probe bor" meta testi yo'q — `CustomerIsolationTests`dagi kabi qo'shiladi (tamoyil: barcha endpoint'larni aylanib chiqadigan umumiy test).
- [ ] Kod.

### Task 9: Guruh posti, owner-bot, admin — maxfiylik
**Files:** `Telegram/MenuPosts/MenuPostRenderer.cs`, `Owner/OwnerBot.cs`, `src/Api/Admin/*`, `tests/Api.Tests/Telegram/*`, `Owner/*`, `tests/Api.Tests/Admin/AdminPersonalAddressPrivacyTests.cs`
- [ ] Yiqiladigan testlar: post progressida faqat shu guruhga bog'langan umumiy manzillar, shaxsiy buyurtmalar sanoqqa kirmaydi (Q6); kechki hisobot: "IT Park 7, shaxsiy 3" ko'rinishi; admin meta testi — noyob belgili shaxsiy manzil (matn + koordinata) yaratiladi, barcha `GET /api/admin/*` javoblari va owner-bot buyruqlari (`/stats`, `/cook`, kechki hisobot) matnida belgi va koordinata yo'q (Q5); `events` jadvalida koordinata/matn yo'q.
- [ ] Kod: shaxsiy manzil DTO'si bitta mapper'dan (`AddressView.ForCook`, Qaror 9).

### Task 10: Mini App — SDK, API, i18n
**Files:** `web/miniapp/src/telegram/sdk.ts`, `src/api/*`, `src/i18n/{uz,ru}.ts`, `src/customer/text.ts`, `src/i18n/noOfficeWord.test.ts`, `web/admin/src/i18n/noOfficeWord.test.ts`
- [ ] Yiqiladigan testlar: `getCurrentLocation()` — `locationManager.isSupported` yo'q → `unsupported`; ruxsat berilmasa → `denied`; nuqta → `{lat,lng}` (SDK mock); i18n (Mini App, admin) qiymatlari va kalitlarida `ofis`/`офис`/`office` yo'q (Q11); API turlari `Address`, `AddressSnapshot`.
- [ ] Kod: `office*` kalitlari `address*`ga, uz/ru matnlar.

### Task 11: Mini App — xarita komponenti, lazy chunk, bundle tekshiruvi
**Files:** `src/map/{MapPicker,MapView,loadMap,webgl}.tsx`, `vite.config.ts` (`manualChunks: maplibre-gl → map`, `build.manifest`), `scripts/bundle-size.mjs`, `scripts/bundle-size.test.ts`, `package.json` (`maplibre-gl` aniq versiya)
- [ ] Yiqiladigan testlar: `bundle-size.test.ts` — soxta `dist` bilan: asosiy (xarita chunk'isiz) 251 KB → yiqiladi; xarita chunk'i 301 KB → yiqiladi; manifest bo'yicha kirish chunk'i yoki uning statik importlarida MapLibre belgisi (`@license` banneri / chunk nomi) bo'lsa → yiqiladi; to'g'ri holat → o'tadi. `mapPicker.test.tsx` (`maplibre-gl` mock): style URL API'dan; `AttributionControl({ compact: false })`; LocationManager nuqtasi pin (Q7); `dragend` va `click` saqlanadigan nuqtani o'zgartiradi; WebGL yo'q → zaxira tugma; `load` 10 soniyada kelmasa yoki `error` → zaxira tugma (fake timers). `lazyMap.test.tsx`: menyu, savat, buyurtma ekranlari `loadMap`ni chaqirmaydi.
- [ ] Kod; `npm run build` chiqishida ikki qator: `Main JS gzip: … (limit 250 KB)`, `Map chunk gzip: … (limit 300 KB)`. MapLibre CSS ham lazy chunk bilan.

### Task 12: Mini App — mijoz ekranlari
**Files:** `customer/screens/{Onboarding,Cart,Profile,Menu,Order,History}Screen.tsx`, `customer/AddressPicker.tsx` (eski `OfficePicker`), `customer/screens/AddressFormScreen.tsx`, `customer/LocationFallback.tsx`, testlar
- [ ] Yiqiladigan testlar: onboarding (Q1: bitta guruh manzili avtomatik; bir nechta — tanlov; guruhsiz — xarita + forma); savat (Q2: standart oldindan tanlangan, almashtirish, `addressId` so'rovda); profil (qo'shish, tahrirlash, faol emas qilish, standart qilish; umumiy faqat guruhdan/standart); menyu progressi faqat tanlangan manzil umumiy bo'lsa; buyurtma va tarix nusxadan; zaxira yo'l (`requestWriteAccess` → so'rov → chatni ochish → polling → "Joylashuv olindi"); "Mening ofisim yo'q" yo'q.
- [ ] Kod.

### Task 13: Mini App — oshpaz ekranlari
**Files:** `cook/screens/{Addresses,Address (eski Offices/Office),BonusRules,Group,OrderForm,Orders,Summary,Today,Settings,More}Screen.tsx`, `cook/StartCard.tsx`, `cook/routes.ts`, testlar
- [ ] Yiqiladigan testlar (Q12): "Manzillar" — xarita (nuqtasi borlar) + ro'yxat; forma — xaritadan yoki "Hozirgi joylashuvim", yangi maydonlar; buyurtma formasida telefon mijozi uchun nuqtasiz shaxsiy manzil qo'shish va tanlash; "Buyurtmalar" manzil bo'yicha guruhlash; "Xulosa" — xarita (nuqtasizlar faqat ro'yxatda, Q3) va tartib; "Sozlamalar" — shaxsiy manzilga yetkazish narxi; "Boshlash" checklist'ida "Manzillar".
- [ ] Kod.

### Task 14: Landing
**Files:** `web/landing/src/components/{Hero,Features,HowItWorks,BeforeAfter,PhoneMock}.astro`, `layouts/BaseLayout.astro`, `pages/index.astro`, `tests/*`
- [ ] Yiqiladigan test: sahifa matnida "ofis" faqat "(masalan, ofisdan)" misolida; bonus kartasi matni SPEC'dagidek; mavjud Playwright testlari ("Tez orada" belgilari) yashil.
- [ ] Kod; OG rasm kerak bo'lsa qayta yaratiladi.

### Task 15: Hujjatlar
- [ ] SPEC: "Ma'lumotlar modeli" (`addresses.client_request_id` — Qaror 4; `location_requests.created_at`), "Texnologiyalar" (MapLibre versiyasi, Qaror 1), bajarilgan bandlar, 13/14/15-qadamga qolganlar "(N-qadam)" bilan; CLAUDE.md "Commands" (`bundle-size` ikki chegara, `Maps:StyleUrl`/`MAPS_STYLE_URL`), "Gotchas" (MapLibre faqat `src/map/loadMap`dan dinamik import; manzil DTO'si bitta mapper'dan); HANDOFF (holat, qarorlar, ochiq savollar); `deploy/.env.example`.

### Task 16: Yakuniy tekshiruv
- [ ] `dotnet build`, `dotnet test` (to'liq), `npm --prefix web/{miniapp,admin,landing} run lint|build|test`, compose smoke (`docker compose -f deploy/docker-compose.yml up -d --build --wait` + `deploy/smoke/*`).
- [ ] Subagent tekshiruvi (BOSHLASH-2 tekshiruv prompti), har kamchilik avval yiqiladigan test bilan.
- [ ] Push va PR — egasining ruxsati bilan; `gh pr checks`.

## Litsenziya va foydalanish shartlari (2026-12-05 tekshirildi)

- **MapLibre GL JS** — BSD-3-Clause ([LICENSE.txt](https://github.com/maplibre/maplibre-gl-js/blob/main/LICENSE.txt), npm `license: BSD-3-Clause`). Bepul, tijoriy foydalanish mumkin; shart: binar tarqatishda copyright va litsenziya matni saqlanadi. Build'dagi `@license` banneri xarita chunk'ida qolishi tekshiriladi (Task 11). Mapbox GL JS v1.13 kodi ham BSD-3 (shu faylda).
- **OpenFreeMap** ([openfreemap.org](https://openfreemap.org/), [ToS](https://openfreemap.org/tos/), oxirgi yangilanish 2026-11-24): ommaviy instansiya bepul, ko'rishlar va so'rovlar soniga cheklov yo'q, ro'yxatdan o'tish, API kalit va cookie yo'q. Shartlar: attribution majburiy ("OpenFreeMap" qismi ixtiyoriy, OpenMapTiles va OpenStreetMap — majburiy; TileJSON'dagi attribution: "OpenFreeMap © OpenMapTiles Data from OpenStreetMap"); xizmat "as-is", kafolatsiz va ogohlantirishsiz to'xtatilishi mumkin (shuning uchun `Maps:StyleUrl` sozlamada, 15-qadam backlog'ida self-host); integratsiya qiluvchi 18+ (oxirgi foydalanuvchilarga yosh cheklovi yo'q); avtomatik ma'lumot yig'ish taqiqlangan, offline yuklab olishda 3 000 tile / 50 MB / 4 parallel so'rov chegarasi (bizda offline yo'q); so'rovlar Cloudflare CDN orqali o'tadi (mijoz IP'si Cloudflare'ga ko'rinadi — SPEC'da tile proxy backlog'i shu uchun). Huquq: Vengriya qonuni.
- **OpenStreetMap ma'lumotlari** — ODbL ([openstreetmap.org/copyright](https://www.openstreetmap.org/copyright)): "Provide credit to OpenStreetMap by displaying our attribution notice." → `AttributionControl({ compact: false })`, yig'ib bo'lmaydi.
- `tile.openstreetmap.org` ishlatilmaydi (OSM tile usage policy), Yandex Maps API yo'q (oldingi tekshiruvdan o'tolmagan).

## Bundle o'lchovi (2026-12-05, `gzip -9`, Vite qayta minify qilishidan oldin)

| Paket | Fayl | gzip |
| --- | --- | --- |
| `maplibre-gl@6.21.0` | `maplibre-gl.mjs` (asosiy) | 295 KB |
| `maplibre-gl@6.21.0` | `maplibre-gl-worker.mjs` (alohida fayl, `new URL(..., import.meta.url)`) | 147 KB |
| `maplibre-gl@5.24.1` | `maplibre-gl.js` (worker ichida) | 269 KB |
| `maplibre-gl@5.24.1` | `maplibre-gl-csp.js` + `-csp-worker.js` | 242 + 121 KB |

Hozirgi Mini App: 145,4 KB gzip (33 fayl), xarita yo'q. 6.x'da 300 KB chegarasigacha atigi ~5 KB qoladi, o'z xarita komponentlarimiz ham shu chunk'ka tushadi va worker alohida 147 KB — Qaror 1.

## Qo'lda sinov (Sohib, Telegram, merge'dan oldin)

1. Lokal baza (Qaror 2 bo'yicha) va dev stack; `dotnet run tools/dev-seed/seed-cook-bot.cs ...`.
2. Oshpaz: "Manzillar" → yangi umumiy manzil "Hozirgi joylashuvim" bilan; pinni surib saqlash; guruhga bog'lash; bonus qoidasi (tekin yetkazish, 2 ta).
3. Mijoz (guruh postidan, iPhone va Android): onboarding'da guruh manzili avtomatik tanlanadi → buyurtma; postda progress faqat shu manzil.
4. Ikkinchi mijoz (botning shaxsiy chatidan, guruhsiz): xaritada nuqta → "Uy" → buyurtma; savatda standart manzil tanlangan; profilda ikkinchi manzil "Ish" qo'shib standart qilish.
5. Zaxira yo'l: (Android'da WebGL o'chirib yoki style URL'ni vaqtincha buzib) "Joylashuvni bot orqali yuborish" → botda tugma → joylashuv → Mini App'da "Joylashuv olindi". Guruhga joylashuv yuborish e'tiborsiz qolishini tekshirish.
6. Oshpaz: telefon mijozi uchun nuqtasiz manzil (faqat matn) bilan buyurtma.
7. Deadline: xulosa xabarlari va Mini App "Xulosa" — umumiy manzil nomi bo'yicha, keyin shaxsiylar; xaritada nuqtalar, nuqtasiz faqat ro'yxatda; manzilni tahrirlagach xulosa eski matnni ko'rsatadi.
8. Xaritada OSM attribution ochiq turadi; menyu ekranida tarmoq oynasida MapLibre yuklanmaydi (Telegram Desktop devtools yoki Android `chrome://inspect`).
9. Owner-bot kechki hisobotida shaxsiy manzil faqat soni bilan; admin panelda shaxsiy manzil matni yo'q.
10. UI (uz va ru) va bot xabarlarida "ofis" so'zi yo'q; landing'da faqat "(masalan, ofisdan)".

## Ochiq qarorlar (Sohib javobi kerak)

1. **MapLibre versiyasi.** Tavsiya: `maplibre-gl` **5.24.1** (aniq qotiriladi), 6.x — 15-qadamda qayta ko'riladi. Sabab: 5.24.1 bitta chunk ~269 KB (worker ichida) va 300 KB chegarasida joy qoladi; 6.21.0 asosiy fayli ~295 KB + alohida 147 KB worker, chegaraga sig'maslik xavfi bor. (5.x 2026-11-11 da ham patch olgan.)
2. **Nuqtasiz eski dev qatorlari.** Tavsiya: umumiy manzilda nuqtani DB CHECK bilan majburiy qilish va lokal bazani tozalash (`dotnet ef database drop --force` + `update`, CLAUDE.md "Commands"). Sabab: production'da foydalanuvchi yo'q, `NOT VALID` yoki "faol emas"ga o'tkazish kabi aylanma yo'llar sxemani chalkashtiradi. Tozalash faqat sizning ruxsatingiz bilan.
3. **`floor_note` → `note`.** Tavsiya: eski qiymat `note`ga ko'chadi, `floor_note` shu migratsiyada o'chiriladi. Sabab: SPEC bitta migratsiyaga ruxsat beradi, qavatni avtomatik ajratib bo'lmaydi.
4. **Manzil yaratishda idempotentlik.** Tavsiya: `addresses.client_request_id` (unique `(cook_id, client_request_id)`), SPEC modeliga qo'shiladi. Sabab: tamoyil "ikki marta bosish ikkita yozuv yaratmasin"; telefonda sekin tarmoqda MainButton ikki marta bosiladi.
5. **`cooks.default_delivery_fee` standart qiymati.** Tavsiya: `0`, "Sozlamalar"da maydon va "Boshlash" checklist'ida "Shaxsiy manzilga yetkazish narxi" bandi. Sabab: majburiy qilish mavjud oshpazlarni bloklaydi, checklist esa unutilishiga yo'l qo'ymaydi.
6. **Oshpaz kimning shaxsiy manzilini kirita oladi.** Tavsiya: faqat telefon mijozlari (Telegram'siz) uchun; Telegram mijozi manzilini o'zi boshqaradi, oshpaz faqat ko'radi. Sabab: SPEC jadvali — shaxsiy manzilni "mijoz o'zi" yaratadi, istisno faqat telefon mijozi.
7. **Oshpazda xarita ishlamasa.** Tavsiya: oshpaz uchun ham xuddi shu zaxira yo'l (`POST /api/cook/location-request`, o'z boti orqali). Sabab: umumiy manzilda nuqta majburiy, eski telefonli oshpaz aks holda manzil saqlay olmaydi.
8. **`GET /api/maps/config` anonim.** Tavsiya: ha, faqat `styleUrl` qaytaradi. Sabab: maxfiy emas va 13-qadamdagi kuryer token sahifasi ham ishlatadi.
9. **Oshpaz nomidan kirishda yashirish.** Tavsiya: hozir shaxsiy manzil DTO'si bitta mapper'dan va admin API'da umuman yo'q (test bilan); sessiya belgisi (claim) va UI — 14-qadamda. Sabab: hozir bunday sessiya yo'q, token formatini oldindan o'ylab topish keyin qayta yozishga olib keladi.
10. **Faol emas manzilga buyurtma.** Tavsiya: 404 `address_not_found` (boshqa ruxsatsiz manzillar bilan bir xil), Mini App standartni tushirib, manzil tanlashni so'raydi. Sabab: SPEC "boshqasi 404", alohida kod mavjudlik haqida ma'lumot bermaydi.
11. **`message_templates` kalit va placeholder'lari.** Tavsiya: kalitlar (`cook.summary.office` → `cook.summary.address`) va `{office}` → `{address}` ham qayta nomlanadi, oshpaz o'zgartirgan nusxalar ham. Sabab: SPEC "unga bog'liq hamma narsa" deydi, aralash nomlar keyingi qadamlarda xato beradi.
12. **Cook endpoint'lari uchun meta izolyatsiya testi.** Tavsiya: shu qadamda qo'shish (hamma `/api/cook/*` route'ida probe bo'lmasa test yiqiladi). Sabab: tamoyil talab qiladi, hozir faqat mijoz tomonida bor; manzil endpoint'lari ko'payadi.
