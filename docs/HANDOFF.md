# Oshpazim — ishni topshirish

2026-yil 5-dekabr holatiga. Qoidalar va tuzoqlar `CLAUDE.md`da, mahsulot talablari `docs/SPEC.md`da, 2-bosqich jarayoni `docs/BOSHLASH-2.md`da. Bu faylda qolgan kontekst bor: holat, qabul qilingan qarorlar, ochiq savollar, keyingi qadamlar. Uni yangilab boring.

## Holat

- 1–8-qadamlar (1-bosqich, MVP) tayyor va `master`da. GitHub'dagi PR'lar: 5-qadam #1, 6-qadam #3, 7-qadam #4, 8-qadam #5. 1–4-qadamlar repo GitHub'ga chiqishidan oldin qurilgan.
- Mini App qayta bezatildi (Tailwind CSS v4), PR #6. Egasi bundle'ni 145.4 KB gzip holatida qabul qildi.
- SPEC'ga manzillar qarori yozildi, PR #7, 2026-12-05 merge qilindi. "Qurish tartibi" yangilandi: 9 manzillar, 10 qarzlar, 11 billing, 12 hisobotlar, 13 kuryer, 14 to'liq admin panel, 15 backlog va rus tili, 16 — 3-bosqich.
- 9-qadam hali boshlanmagan: na branch, na reja, na kod. Egasi 2026-12-05 da "9-qadamga boshlama" dedi.

## Ochiq PR'lar

- **#2 — Dependabot: Npgsql 10.0.4 → 11.0.0** (`dependabot/nuget/Npgsql-11.0.0`). CI'ning beshala job'i o'tgan, lekin 2026-12-04 dagi eski `master` ustida. `mergeable_state` = clean. PR faqat `Npgsql`ni ko'taradi, `Npgsql.EntityFrameworkCore.PostgreSQL` esa 10.0.4 da qoladi. EF provider 10 Npgsql 10 uchun chiqarilgan, shuning uchun major versiyalarning bunday aralashishi xavfli. Odatda EF provider 11 chiqishini kutish kerak. Merge qilinmagan: egasi qaror qiladi.
- Boshqa ochiq PR yo'q.

## Qabul qilingan qarorlar

**Manzillar (2026-12-05, egasi tasdiqlagan; batafsil SPEC "Manzillar va xarita").**
- "Ofis" o'rniga yagona tushuncha — manzil. Umumiy manzilni (ofis, bino, tashkilot) oshpaz yaratadi va guruhlarga bog'laydi, bonus chegaralari faqat shu manzillarda ishlaydi. Shaxsiy manzilni mijoz o'zi yaratadi. Uni faqat mijoz, oshpaz va yetkazish kuni kuryer (o'z havolasi ichida) ko'radi.
- UI'da (uz va ru i18n, `message_templates`) "ofis" so'zi qolmaydi. Kodda `offices` → `addresses` bitta migratsiya bilan qayta nomlanadi: production'da hali foydalanuvchi yo'q.
- Buyurtma manzilning nusxasini saqlaydi (`orders.address_snapshot`).
- Joylashuv Telegram LocationManager orqali olinadi. Xarita: MapLibre GL + OpenFreeMap, style URL sozlamada (`Maps:StyleUrl`), OSM attribution ko'rinadi. MapLibre lazy chunk bo'lib yuklanadi. Geokoder yo'q, Yandex Maps API yo'q. Zaxira yo'l: oshpaz botining chatida `request_location` tugmasi (telefon tasdig'i sxemasi bilan bir xil, `location_requests`).
- Egasi tasdiqlagan qo'shimchalar:
  - Build tekshiruvi ikkiga bo'linadi: asosiy bundle 250 KB, xarita chunk'i 300 KB.
  - Shaxsiy manzilga yetkazish narxi `cooks.default_delivery_fee`dan olinadi.
  - Shaxsiy manzil har bir oshpazda alohida turadi.
  - Telefon mijozining manzilini oshpaz kiritadi. Unda xaritadagi nuqta ixtiyoriy; nuqta bo'lmasa, kuryer manzil matnini va shu matn bo'yicha Yandex va Google'da "Xaritada qidirish" havolalarini ko'radi.
  - "Mening ofisim yo'q" so'rovi olib tashlanadi.
  - Support va owner shaxsiy manzilni ko'rmaydi (faqat sonini), oshpaz nomidan kirishda ham.
  - Mijoz bot orqali joylashuv yuborishi uchun bot unga yoza olmasa, avval `requestWriteAccess` so'raladi.
- Kuryer keyinga qoldirilmaydi: u 2-bosqichda, 13-qadamda quriladi.
- Landing matni "manzil"ga almashadi, lekin ofis misol sifatida qoladi. Masalan: "Jamoaviy bonus: bitta manzildan (masalan, ofisdan) 10 ta buyurtma bo'lsa, yetkazish tekin". Bu 9-qadamda qilinadi.
- 15-qadam backlog'iga o'tganlar:
  - Xarita tile'larini o'z serverimiz orqali proxy yoki kesh qilish, yoki OpenFreeMap'ni self-host qilish. Shunda tashqi xizmat mijozning IP manzilini ko'rmaydi.
  - "Sodiqlik" bonusi.

**2-bosqich tartibi (2026-12-05, egasi tasdiqlagan).**
- 2-bosqich (9–15-qadamlar) va xavfsiz deploy (NightlyBackup, `update.sh`) to'liq pilotdan oldin quriladi. Pilot 15-qadamdan keyin o'tadi (kamida 2 hafta, `docs/PILOT.md`); natijasi 3-bosqich rejasiga ta'sir qiladi. Jarayon: `docs/BOSHLASH-2.md`.

**Zaxira R2'da (2026-12-05, egasi tasdiqlagan).**
- R2'da faqat age bilan shifrlangan zaxira turadi; maxfiy kalit faqat owner'da; egasi 2026-12-05 da qaror qilgan.

**Telefon tasdig'i (2026-12-03).** `POST /api/customer/phone` faqat kutilayotgan so'rov yozadi (10 daqiqa). Telefon `/tg/{botId}` webhook'iga shaxsiy chatda `contact.user_id == from.id` bo'lgan contact xabari kelgandagina tasdiqlanadi. Onboarding telefonni `cook_customers` profili yaratilishidan oldin tasdiqlaydi, aks holda telefon profillarini birlashtirish o'tkazib yuboriladi. Bu SPEC'da ham, CLAUDE.md'da ham yozilgan.

## Ochiq savollar (egasiga)

- Telefon profillari birlashgandan keyin oshpaz mijozning Telegram'dagi ismini ko'radi, o'zi yozgan ismni emas. Shu ma'qulmi?
- Tasdiqlangan telefon foydalanuvchining profili bor har bir oshpazga ko'rinadi. Shu ma'qulmi?
- Telefon tasdiqlangandan keyin oshpaz qo'shgan telefon mijozi, foydalanuvchi telefonini qayta tasdiqlamaguncha, hech qachon birlashmaydi. Shu ma'qulmi?
- PR #2 (Npgsql 11): merge qilinsinmi yoki EF provider 11 kutilsinmi?

## Keyingi qadamlar

1. **9-qadam (manzillar) rejasi.** Egasi aytganda boshlanadi. `CLAUDE.md` → "Working style" bo'yicha: avval SPEC checklist'i bilan reja ko'rsatiladi va tasdiq kutiladi. Reja `docs/superpowers/plans/` ga yoziladi, oldingi qadamlar rejalari formatida (o'zbekcha). Branch: `step-9-addresses`.
2. 10–16-qadamlar SPEC "Qurish tartibi" va `docs/BOSHLASH-2.md` bo'yicha. 15-qadamdan keyin, pilotdan oldin: NightlyBackup va `deploy/update.sh`.

**9-qadam uchun kodni o'rganish natijalari** (2026-12-05, reja yozilmagan):
- **Hajm.** "office" so'zi `src`, `tests`, `web` ichida ~110 faylda, ~1060 marta uchraydi (migratsiyalarsiz). `web/admin`da uchramaydi.
- **Backend asoslari:**
  - `Domain/Cooks/Office.cs` va `GroupOffice.cs`, `CookCustomer.OfficeId`, `Order.OfficeId`.
  - `Domain/Bonuses/OfficeBonuses.cs` (`BonusOrder`, `BonusRuleInput`), `BonusRule.OfficeId`, `BonusApplication.OfficeId`, `Delivery/CourierLink` (`office_ids`).
  - `Office.FloorNote` → `entrance`, `floor`, `apartment`, `landmark`, `note` maydonlariga bo'linadi.
- **API:**
  - `Api/Cooks/CookOfficeEndpoints.cs`: `/api/cook/offices` va bonus qoidalari.
  - `Api/Customers/CustomerProfileEndpoints.cs`: `GET offices` imzolangan guruh havolasi bilan, `PATCH profile` da `OfficeId`, `office-request` va uning `RateLimits.OfficeRequests` rate limiti.
  - `CustomerContracts.cs`: hozir buyurtma manzili profil ofisi, buyurtma so'rovida yo'q. SPEC bo'yicha manzil savatda tanlanadi, standart manzil oldindan belgilanadi.
  - `Api/Cooks/CookOrderEndpoints.cs`: `/menus/{id}/offices/{officeId}/cash-paid`, `OfficeTotal`.
- **Infrastructure:**
  - `Orders/OrderService.cs` (`FindActiveOfficeAsync`, `OrderError.OfficeNotFound`, yetkazish narxi ofisdan).
  - `Menus/MenuCloser.cs` (bonuslar), `Orders/OrderPayments.cs` (`MarkOfficeCashPaidAsync`).
  - `Persistence/OshpazimDbContext.Tenancy.cs`: `CustomerFilter` `addresses`ning shaxsiy qatorlarini ham qamrashi kerak. `CustomerIsolationTests`ga yangi endpoint'lar uchun probe qo'shiladi.
- **Matnlar va hisobotlar:**
  - `Api/Deadlines/DeadlineSummary.cs` (`SummaryOffice`), `Telegram/MenuPosts/MenuPostRenderer.cs` (guruh progressi), `Owner/OwnerBot.cs` (kechki hisobot ofislar bo'yicha), `Cooks/OfficeBonusProgress.cs`.
  - `message_templates`da "ofis"/"офис" bor: `20261203133947_BotProvisioning` (platforma bot matnlari, oshpaz boti tavsifi), `20261204050522_CustomerTexts` (`customer.order_accepted` `{office}` bilan, `cook.office_request`). Bularni yangi migratsiya bilan almashtirish kerak. Bazada bu so'zlar qolmaganini test tekshiradi.
- **Joylashuvning zaxira yo'li uchun namuna:** `Api/Telegram/PhoneContactHandler.cs` va `Api/Customers/PhoneEndpoints.cs` (kutilayotgan so'rov, webhook). Webhook tarmoqlanishi `Telegram/CookBots/CookBotUpdateHandler.cs`da. Mini App havolalari `Telegram/MiniAppLinks.cs`da.
- **Mini App:**
  - `@tma.js/sdk` 3.0.23 da `LocationManager` bor (`requestLocation`, `isSupported`, `isAccessGranted`). Uni `src/telegram/sdk.ts`ga o'rash kerak.
  - Ekranlar: `customer/OfficePicker.tsx`, `customer/screens/{Onboarding,Cart,Profile,Menu,Order}Screen.tsx`, `cook/screens/{Offices,Office,BonusRules,Group,OrderForm,Orders,Summary,Today}Screen.tsx`, `cook/routes.ts`, `i18n/uz.ts`, `i18n/ru.ts`, `customer/text.ts`.
  - `scripts/bundle-size.mjs` (+ `bundle-size.test.ts`) qayta yoziladi; `vite.config.ts`da hozir `manualChunks` yo'q.
  - Courier sahifasi token havolasi bilan ochiladi (13-qadam), shuning uchun style URL'ni beradigan endpoint anonim bo'lishi mumkin.
- **Landing.** "ofis" so'zi bor fayllar: `components/{Hero,Features,HowItWorks,BeforeAfter,PhoneMock}.astro`, `layouts/BaseLayout.astro` (og:image:alt), `pages/index.astro` (title). Playwright testlari matnni tekshirishi mumkin.
- **Ma'lumotlar bazasi.** Umumiy manzilda nuqtani DB darajasida majburiy qilish nuqtasiz eski dev qatorlarini buzadi. Lokal bazani tozalash buyrug'i `CLAUDE.md` → "Commands"da. Avval egasidan so'rang.

## Lokal branch'lar

`step-1-skeleton` … `step-8-owner-admin-landing` va `spec-addresses` allaqachon `master`ga kirgan. Ularni o'chirishdan oldin egasidan so'rang.
