# 13-qadam: kuryer (havola, sahifa, yo'lga chiqdim / yetkazildi, naqd pul va solishtirma) — amalga oshirish rejasi

> **Agent uchun:** vazifalar tartib bilan bajariladi, har birida avval yiqiladigan test, keyin kod (TDD). Checkbox (`- [ ]`) — kuzatish uchun. **Bu hujjat faqat reja: kod yo'q, egasi ochiq qarorlarni tasdiqlamaguncha boshlanmaydi.**

**Goal:** oshpaz yopilgan menyu uchun kuryerga 24 soatlik havola beradi (kerak bo'lsa manzillarni ikkiga bo'lib, ikki havola). Kuryer akkauntsiz, telefonda havolani ochadi: xarita, manzillar, "Yandex Navigator" / "Google Maps" havolalari, qo'ng'iroq, mijoz va taomlar, olinadigan naqd. "Yo'lga chiqdim" va "Yetkazildi" buyurtma holatini o'zgartiradi va mijozga bot xabari ketadi. Kuryer olgan naqd summani kiritadi; bu **tasdiqlanmagan** to'lov: oshpaz tasdiqlamaguncha qarz (balans) o'zgarmaydi. Oshpaz kun oxirida solishtirmani ko'radi ("olinishi kerak" va "kuryer belgilagan"). Eng muhim talab — **maxfiylik**: kuryer faqat o'z havolasidagi manzillarni, faqat havola amal qilgan vaqtda ko'radi.

**Architecture:**
- **Yangi rol emas, yangi "token doirasi".** Kuryerda JWT ham, `cook_id` claim ham yo'q. Har so'rovda token (sarlavha `X-Courier-Token`, qaror 4) `courier_links`dan topiladi, amal qilishi tekshiriladi, keyin so'rov `CourierScope(linkId, cookId, menuId, addressIds)` bilan davom etadi va `CookTenant` shu `cook_id`ga o'rnatiladi, shuning uchun global tenant filtri ishlayveradi. Undan tashqari **har so'rov** `menu_id == link.menu_id` va `address_id ∈ link.address_ids` bilan alohida toraytiriladi (filtr oshpaz darajasida, torayish havola darajasida).
- **Yagona javob shakli.** Kuryer sahifasi javobi bitta "oq ro'yxat" DTO (`CourierPageResponse`): maydonlari qo'lda sanab o'tilgan, `SummaryAddressResponse` yoki entity qaytarilmaydi. Shaxsiy ma'lumot (telefon) faqat shu DTO yig'ilganda va faqat qoidaga ko'ra qo'shiladi. Testda javobning xom JSON'ida "begona" qiymatlar (boshqa manzil, boshqa mijoz telefoni, balans, karta raqami) yo'qligi tekshiriladi.
- **Holatlar mavjud enum'da:** `OrderStatus.Preparing → OnTheWay → Delivered` (`orders.delivered_at` bor). Menyu holati **o'zgarmaydi** (`Closed` qoladi, qaror 8). Yangi holat yo'q.
- **Pul mavjud mexanizmda:** kuryer kiritgan summa `payments` qatori (`status = pending`, `courier_link_id`, **yangi** `order_id`), ledger'ga **tasdiqlanguncha tegmaydi**. Tasdiqlash — 10-qadamdagi `payment` ledger yozuvi (bitta buyurtmaga), buyurtma to'liq yopilsa `paid`. Mijoz krediti yo'q qoidasi saqlanadi: summa buyurtma qoldig'idan oshmaydi.
- **Bot xabari — mavjud outbox** (`BotOutbox.Send`, buyurtma holati o'zgargan tranzaksiyada, `can_message` bo'lsa). Takror xabar bo'lmasligi holat o'tishining o'zidan (buyurtma qatori `FOR UPDATE`, o'tish faqat bir marta) kelib chiqadi; yangi dedup jadvali kerak emas.
- **Servislar `src/Infrastructure/Courier/`:** `CourierLinks` (yaratish, bekor qilish, topish), `CourierDeliveries` (yo'lga chiqdim, yetkazildi), `CourierCash` (naqd kiritish), `CourierPaymentConfirmations` (oshpaz tasdiqlaydi/rad etadi), `CourierReconciliation` (solishtirma). Endpoint'lar ingichka: `src/Api/Courier/*` (kuryer, anonim + token filtri) va `src/Api/Cooks/CookCourierEndpoints.cs` (oshpaz, `RequireCookTenant`).
- **Mini App:** kuryer sahifasi — o'sha SPA'dagi `/c/<token>` yo'li, **Telegram autentifikatsiyasidan oldin** ajratiladi (`main.tsx`: yo'l `/c/…` bo'lsa `AuthProvider` ishga tushmaydi), alohida `lazy` chunk. Xarita — mavjud `MapView` (lazy `map` chunk) va anonim `GET /api/maps/config`. Oshpaz tomoni — yangi lazy ekran "Kuryer" ("Xulosa"dan ochiladi).

**Tech Stack:** .NET 10 / EF Core 10 + Npgsql, xUnit v3 (lokal Postgres usuli); Mini App: React 19 + Vite + Tailwind v4 + TanStack Query + vitest.

**Spec:** `docs/SPEC.md` — "Kuryer" (1–7 bandlar va oxirgi xatboshi), "Manzillar va xarita → Oshpaz paneli va kuryer", "Rollar, kirish va xavfsizlik" (kuryer havolasi, ruxsatlar jadvali, `audit_log`), "Oshpaz paneli" (naqd oqimi, 153–159), "Mijoz Mini App'i" (holat: qabul qilindi → tayyorlanmoqda → yo'lda → yetkazildi; bot xabarlari, 127), "Ma'lumotlar modeli" (`courier_links`, `payments`, `orders.address_snapshot`, `audit_log`), "Background job'lar" (`CleanupExpiredLinks`), "Qabul mezonlari → Kuryer va zaxira" (13-qadam belgili bandlar), "Landing page" (belgilar). BOSHLASH-2 "13-qadam".

**Branch:** `step-13-courier`, `master`dan (`abd57a6`, PR #14 merge'idan keyin).

## Muhit holati (2026-12-05)

- `master` yangilandi (`abd57a6`), branch `step-13-courier` yaratildi, ish daraxti toza.
- **Docker yo'q**, lokal Postgres (port 55432, PostgreSQL 18.4) ishlayapti. .NET SDK 10.0.403, Node 24.22.1. Lokal test usuli (`runtest.sh`) o'zgarmagan; yakuniy yashil — CI'dan keyin.
- **Allaqachon bor (qayta ishlatiladi, qayta yozilmaydi):**
  - `courier_links` jadvali va entity (`CourierLink`: `cook_id`, `menu_id`, `courier_name`, `address_ids` (null = hammasi), `token` (unique; revoke'da NULL), `expires_at`, `started_at`, `revoked_at`); `ck_courier_links_token_or_revoked`; `payments.courier_link_id` FK bilan (havola o'chirilmaydi: RESTRICT, `ConstraintTests` shuni tekshiradi).
  - `PaymentStatus.Pending`/`Confirmed`, `AuditActorType.Courier` va `ck_audit_log_courier_link` (kuryer harakati havolani nomlaydi).
  - `CleanupExpiredLinksJob` muddati o'tgan kuryer tokenini NULL qiladi va `revoked_at` yozadi, qatorni o'chirmaydi (SPEC "7-qadam" bandi allaqachon bajarilgan; 13-qadamda faqat sahifa va endpoint'lar bilan birga qayta tekshiriladi).
  - `GET /api/maps/config` anonim (9-qadam qarori 8: "kuryer sahifasi sessiyasiz"); `MapView` (marker raqamlari bilan), `useMapsConfig`, `loadMap` (MapLibre faqat lazy chunk'da).
  - `orders.address_snapshot` va `AddressSnapshot` (nomi, nuqta, matn, kirish, qavat, xonadon, mo'ljal, izoh, umumiy manzilda mas'ul shaxs va telefon; mijoz telefoni snapshot'da **yo'q**: kuryer uni `users.phone`dan oladi). `DeadlineSummary` / `SummaryAddress` — yetkazish ro'yxati (oshpaz uchun) va `CashFor(address)`.
  - Outbox (`BotOutbox`, 429 `retry_after`, 403 → `can_message = false`), `BotTexts` va `message_templates` (yangi matnlar migratsiyada seed qilinadi, 10-qadam `DebtLedger` kabi).
  - `CustomerPayments` (to'lov taqsimoti, `payment_exceeds_debt`, `client_request_id` idempotentligi), `OrderPayments` ("To'landi" va "Hammasi to'landi"), `CustomerLock`.
  - `CookIsolationTests` va `CustomerIsolationTests` meta testlari (har route uchun probe majburiy).
- **Yo'q (shu qadamda quriladi):** kuryer havolasini yaratish/bekor qilish/ko'rish endpoint'lari va ekrani; token bilan kirish va doira filtri; kuryer sahifasi; `OnTheWay`/`Delivered` ga o'tkazadigan hech qanday kod (hozir buyurtma `Preparing`da qoladi); mijozga "yo'lda"/"yetkazildi" xabari; kuryer naqd kiritishi va oshpaz tasdiqlashi; solishtirma; `payments.order_id` ustuni; xarita havolalari yordamchisi.
- **Bu qadamda bo'lmaydigan narsa:** kuryer uchun Telegram bot yoki push-xabar; real vaqtda kuryer joylashuvini kuzatish; marshrut optimallashtirish (nuqtalar tartibi — oshpaz ro'yxati tartibida); kuryerga to'lov (maosh); kartali to'lovni kuryer orqali olish; oshpaz uchun "Yetkazildi"ni qaytarish tugmasi (15-qadam backlog, qaror 9).

## Global Constraints

- **Maxfiylik (asosiy qoida):** kuryer faqat o'z havolasidagi manzillarni ko'radi. Umumiy manzilda — mas'ul shaxsning telefoni; shaxsiy manzilda — shu manzil egasi mijozning telefoni; umumiy manzildagi mijozlarning telefoni **hech qachon** chiqmaydi. Muddati o'tgan yoki bekor qilingan havola hech narsa ochmaydi (404, sabab aytilmaydi). Kuryer qarz balansini, karta rekvizitlarini, boshqa menyu/manzil/mijozlarni ko'rmaydi.
- **Izolyatsiya:** yangi kuryer yo'li uchun alohida meta test (`CourierIsolationTests`: har `/api/courier/*` route uchun probe), yangi oshpaz route'lari `CookIsolationTests`ga probe bilan qo'shiladi. Token boshqa oshpazning, boshqa menyuning yoki havolada bo'lmagan manzilning ma'lumotini ochmaydi; kuryer tokeni `/api/cook/*`, `/api/customer/*`, `/api/admin/*`da 401; oshpaz/mijoz/admin JWT'si `/api/courier/*`da kuryer huquqini bermaydi.
- **Pul:** `long`, butun so'm. Kuryer kiritgan summa `0 < summa ≤ buyurtma qoldig'i` (mijoz krediti yo'q); pending to'lov ledger'ga va qarz formulasiga (`CustomerDebt`) **kirmaydi**; faqat tasdiqlashda `payment` ledger yozuvi paydo bo'ladi. Pul yozuvlari kuryerga hech qachon balans ko'rsatmaydi.
- **Qulf tartibi (CLAUDE.md):** `CustomerLock` → menyu `FOR SHARE` → buyurtmalar `FOR UPDATE` (id tartibida). Kuryer holat o'zgartirishi ham, naqd kiritish ham, tasdiqlash ham shu tartibda.
- **Idempotentlik:** "Yo'lga chiqdim", "Yetkazildi", naqd kiritish va tasdiqlash ikki marta bosilsa (qayta urinish, ikki tap) ikkinchi xabar, ikkinchi to'lov, ikkinchi ledger yozuvi yaratmaydi. Naqd — `client_request_id` (`payments (cook_id, client_request_id)` unique indeksi bor).
- **Audit:** kuryer harakati (`courier_departed`, `courier_delivered`, `courier_cash_entered`) `actor_type = courier`, `courier_link_id` va `cook_id` bilan; oshpaz tasdiqlashi/rad etishi `actor_type = cook`; har bir pulga oid o'zgarish oldingi/keyingi qiymat bilan.
- **Vaqt:** havola muddati `created_at + 24 soat` (UTC instant, `TimeProvider`); "kun oxiri" va menyu kuni — Asia/Tashkent.
- **Tashqi havolalar (tekshirilgan, 2026-12-05):** Google: `https://www.google.com/maps/dir/?api=1&destination=<lat>%2C<lng>` va `https://www.google.com/maps/search/?api=1&query=<matn>` — rasmiy hujjatda bor (kalit kerak emas; hujjat vergulni `%2C`, bo'shliqni `%20`/`+` kodlashni talab qiladi; 2048 belgi chegarasi). Yandex Navigator: `yandexnavi://build_route_on_map?lat_to=<lat>&lon_to=<lon>` hujjatda bor, **lekin** hujjat production uchun `client` va `signature` (kirish kaliti) qo'shishni talab qiladi, aks holda Navigator 2.40+ da cheklov bo'lishi mumkin: SPEC'dagi "kalit kerak emas" tasdiqlanmadi (qaror 5). Yandex qidiruv: hujjatlashtirilgan manzil `https://yandex.ru/maps/?text=<matn>&ll=<uzunlik,kenglik>&z=<zoom>`; SPEC'dagi `yandex.uz` hujjatda yo'q; `ll` bo'lmasa qidiruv "avvalgi seans" joyida bajariladi (qaror 6). Hech biri taxmin bilan yozilmaydi: shu qarorlargacha kod faqat hujjatlashtirilgan shaklni ishlatadi.
- **Sir:** token URL'da (sahifa manzili), lekin API'ga sarlavhada boradi; logga, Sentry'ga, xato matniga, `audit_log`ga token yozilmaydi (faqat `courier_link_id`). Test kartalari faqat soxta (`8600 0000 0000 0000`).
- **UI:** `ui/tokens.ts` (`controlBox` 44 px, `rowGap`, `fieldGap`), 390 va 360 px da gorizontal aylanish yo'q, ranglar faqat `tg-*` (`noHardcodedColors.test.ts`), uz va ru (paritet testi), telefon va navigator havolalari 44 px balandlikda.
- **Bundle:** asosiy 250 KB (hozir 165.8), xarita chunk 300 KB (hozir 264.3) gzip. Kuryer sahifasi alohida lazy chunk; asosiy bundle'ga faqat yo'l ajratgich va i18n qatorlari tushadi. Yangi paket yo'q.
- Har commit oldidan: `dotnet build` (ogohlantirishlar xato), tegishli `dotnet test`, `npm --prefix web/miniapp test` va `build`.

## Pul to'g'riligi jadvali — kuryer naqdi

| Voqea | `payments` | `ledger_entries` | Qarz (`CustomerDebt`) | Buyurtma `paid_status` | Kim ko'radi |
|---|---|---|---|---|---|
| Menyu yopildi (7-qadam, mavjud) | — | `order_charge −total` | oshadi | `unpaid` | oshpaz, mijoz |
| Kuryer "Yo'lga chiqdim" / "Yetkazildi" | — | **yozilmaydi** (SPEC: yetkazish zaryadni qayta yozmaydi) | o'zgarmaydi | o'zgarmaydi | — |
| Kuryer naqd kiritdi (`X ≤ qoldiq`) | yangi qator: `status = pending`, `method = cash`, `amount = X`, `courier_link_id`, `order_id`, `created_by = NULL`, `client_request_id` | **yo'q** | **o'zgarmaydi** | o'zgarmaydi | kuryer ("Siz belgilagan"), oshpaz ("Kutilmoqda") |
| Kuryer summani o'zgartirdi (hali pending) | shu qator `amount` yangilanadi (buyurtmaga bitta pending) | yo'q | o'zgarmaydi | o'zgarmaydi | |
| Oshpaz **tasdiqladi** | `status = confirmed` | `payment +X` (shu buyurtma, shu `payment_id`) | kamayadi (`X`) | `X = qoldiq` bo'lsa `paid`, aks holda `unpaid` va qoldiq kamayadi | mijoz "Qarzim", oshpaz kartasi |
| Oshpaz **rad etdi** | qator o'chiriladi (audit'da qoladi) | yo'q | o'zgarmaydi | o'zgarmaydi | |
| Tasdiqlash paytida qoldiq `X`dan kam (oshpaz oraliqda boshqa to'lov kiritgan) | o'zgarmaydi | yozilmaydi | o'zgarmaydi | | oshpazga xato `courier_payment_exceeds_debt` (qoldiq ko'rsatiladi); oshpaz rad etadi |
| Oshpaz "Hammasi to'landi" bosdi, manzilda pending bor | — | — | — | — | **409** `pending_courier_payments`: avval tasdiqlang yoki rad eting (ikki marta sanash yo'q, hech narsa jimgina yo'qolmaydi) |
| Buyurtma bekor qilindi, pending bor | pending qator o'chiriladi (audit) | to'langanidan ortig'i bo'lsa — mavjud `refund` qoidasi | | | |

**Solishtirma** (oshpaz uchun, havola va menyu bo'yicha): `Olinishi kerak = Σ (havola manzillaridagi, bekor qilinmagan naqd buyurtmalar qoldig'i, ledger bo'yicha) + Σ (shu havola orqali tasdiqlangan summa)`; `Kuryer belgilagan = Σ pending + Σ confirmed (shu havola)`; `Farq = Olinishi kerak − Kuryer belgilagan`. Shuningdek ajratib ko'rsatiladi: "Tasdiqlangan", "Kutilmoqda", "Oshpaz o'zi belgilagan" (kuryersiz "To'landi"). Karta va nasiya buyurtmalari kirmaydi.

**Moslik testlari:**
1. Pending to'lov har qanday ketma-ketlikda (kiritish, o'zgartirish, rad etish) `CustomerDebt.Total` va ledger yig'indisini **o'zgartirmaydi**.
2. Tasdiqlashdan keyin: qarz aynan `X`ga kamayadi; `Σ order_charge + Σ payment + Σ refund + Σ adjustment = −qarz` (10-qadam invarianti) buziladigan holat yo'q; ledger hech qachon musbat emas.
3. Kuryer summa kiritib, oshpaz ham "To'landi" bosa olmaydi (409) va ikkala yo'l bir buyurtmani ikki marta yopa olmaydi (parallel testi).
4. Solishtirma: `Olinishi kerak − Kuryer belgilagan = Farq`; tasdiqlashdan oldin va keyin `Olinishi kerak` o'zgarmaydi (qoldiq kamayadi, tasdiqlangan qism qo'shiladi).
5. 24 soatdan keyin pending qoladi va oshpaz uni baribir tasdiqlay/rad eta oladi (link qatori saqlanadi, FK RESTRICT).

## Izolyatsiya va maxfiylik modeli

| Ma'lumot | Kuryer (token doirasida) | Oshpaz | Boshqalar |
|---|---|---|---|
| Havolaning manzillari (nom, matn, kirish, qavat, xonadon, mo'ljal, izoh, nuqta) | ha, **faqat** `address_ids` ichidagi | hammasi | — |
| Menyuning boshqa manzillari / boshqa menyu | **yo'q** | ha | — |
| Umumiy manzil: mas'ul shaxs ismi va telefoni | ha (qo'ng'iroq tugmasi) | ha | — |
| Umumiy manzil: mijozlar ismi va taomlari | ha (ism + taom + soni) | ha | — |
| Umumiy manzil: mijozlarning telefoni | **yo'q** | ha | — |
| Shaxsiy manzil: egasi mijozning telefoni va ismi | ha, **faqat** havola amal qilganda | ha | — |
| Buyurtma izohi, sovg'a (bonus) matni, narx, yetkazish haqi, chegirma | **yo'q** (qaror 14) | ha | — |
| Olinadigan naqd (buyurtma bo'yicha va manzil bo'yicha) | ha (nasiya va karta buyurtmalari uchun "naqd yo'q") | ha | — |
| Mijoz qarzi, balans, karta rekvizitlari, to'lov tarixi | **yo'q** | ha | — |
| Boshqa oshpaz ma'lumoti | **yo'q** (token bitta `cook_id`ga bog'liq, `CookTenant` shu bilan o'rnatiladi) | — | — |

**Token modeli:** 24 bayt kriptografik tasodifiy → base64url, 32 belgi (192 bit); `courier_links.token` unique indeksi bilan topiladi (SPEC modeli). Havola holati: `faol` (token bor, `revoked_at` yo'q, `expires_at > now`), aks holda — noma'lum token bilan bir xil javob (404 `courier_link_unavailable`, vaqt bo'yicha farq qilmaydi). Tezlik cheklovi: topilgan havola bo'yicha daqiqasiga 60 so'rov (token xeshi bo'yicha bo'lak), noma'lum tokenlar uchun umumiy bo'lak daqiqasiga 30 (taxmin qilishni sekinlashtiradi; sezilarli xavf emas: 192 bit). Javoblar `Cache-Control: no-store`, `Referrer-Policy: no-referrer`; tashqi havolalar `rel="noopener noreferrer"`.

## Review Focus

1. **Maxfiylik chizig'i.** Kuryerga ortiqcha maydon chiqib ketmasligi (mijoz telefoni umumiy manzilda, izoh, narx, balans) → oq ro'yxat DTO, xom JSON canary testi (Task 6).
2. **Token doirasi va izolyatsiya.** Bitta oshpaz/menyu/manzillar doirasidan chiqmaslik, muddati o'tgan/bekor token, boshqa rollar tokeni → `CourierIsolationTests` meta testi (Task 6).
3. **Pul:** pending balansga tegmasligi; tasdiqlashda ikki marta sanamaslik ("Hammasi to'landi" bilan to'qnashuv); qoldiqdan oshiq summa → Task 3–5, jadval.
4. **Takror xabar / ikki marta bosish:** bir buyurtmaga "yetkazildi" xabari bir marta → Task 4, 7.
5. **Holat o'tishlari** (`Preparing → OnTheWay → Delivered`; bekor qilingan o'tmaydi; `OnTheWay` buyurtmani oshpaz hamon bekor qila oladi) va kech qo'shilgan/o'zgargan buyurtma havolada → Task 4, 8.
6. **Tashqi havolalar:** hujjatda bor shakl, to'g'ri kodlash (vergul, bo'shliq, kirill), kalit talabi (Yandex Navigator) → Task 9, qaror 5–6.
7. **Token sirlari:** URL'dan keyin sarlavhada, loglar/Sentry/audit'da yo'q → Task 6.
8. **Mini App:** `/c/<token>` Telegram auth'idan oldin ajratiladi (aks holda "Telegram'da oching" xatosi), bundle, 44 px/360 px → Task 10–12.
9. **Hosting:** `https://app.<domen>/c/<token>` SPA'ga qaytishi (repo'da frontend hosting sozlamasi yo'q) → qaror 2, qo'lda sinov.

## SPEC checklist

**"Kuryer" bo'limi (13-qadam)**
- [ ] 1–2. Qabul yopilgach oshpaz "Kuryerga havola" bosadi, manzillarni tanlaydi (ikki kuryer = ikki havola, manzillar bo'linadi); havola `https://app.<domen>/c/<token>`, shu menyu va tanlangan manzillar, 24 soat; oshpaz uni Telegram orqali yuboradi (ulashish tugmasi)
- [ ] 3. Kuryer sahifasi: tepada havoladagi barcha nuqtalar xaritasi, pastda manzillar; har manzilda matn, kirish, qavat, xonadon/xona, mo'ljal, izoh; "Yandex Navigator'da ochish" va "Google Maps'da ochish"; nuqtasiz manzilda matn bo'yicha "Xaritada qidirish" (Yandex, Google); telefon (bosib qo'ng'iroq); har mijozning ismi va taomlari; shu manzildan olinadigan naqd
- [ ] 4. "Yo'lga chiqdim": havola manzillaridagi buyurtmalar `on_the_way`, mijozlarga bot xabari
- [ ] 5. "Yetkazildi" (bitta buyurtma yoki butun manzil): `delivered` + `delivered_at`, mijozga xabar; ledger qayta yozilmaydi
- [ ] 6. Naqd olinganda kuryer summani kiritadi: tasdiqlanmagan to'lov; oshpaz pulni olgach panelda tasdiqlaydi
- [ ] 7. Kun oxirida oshpaz solishtirmani ko'radi ("olinishi kerak … so'm, kuryer belgilagan … so'm")
- [ ] Oxirgi xatboshi: telefon va shaxsiy manzil faqat o'sha kungi havola ichida; umumiy manzilda mas'ul shaxsning, shaxsiy manzilda egasining telefoni; shu manzildagi boshqa mijozlar raqami yo'q; eskirgan/bekor havola hech narsa ochmaydi; oshpaz o'zi yetkazsa o'sha sahifani o'zi ochadi (qaror 16)

**Manzillar va xarita → Oshpaz paneli va kuryer**
- [ ] Har nuqtada ikki havola, koordinata bilan; Google/Yandex qidiruv havolalari URL-kodlangan matn bilan (shakl hujjat bo'yicha, qaror 5–6)
- [ ] Kuryer telefon qoidasi (yuqoridagi bilan bir xil)

**Rollar, kirish va xavfsizlik**
- [ ] Kuryer havolasi: tasodifiy 32 belgili token, bitta menyu, 24 soat; ko'rish, "yo'lga chiqdim/yetkazildi" va naqd kiritishdan **boshqa ruxsat yo'q** (SPEC "yetkazildi"ni aytadi; naqd kiritish va "yo'lga chiqdim" 6 va 4-bandlardan kelib chiqadi, shu hujjat SPEC'ga aniqlik kiritadi)
- [ ] `audit_log`: `actor_type = courier`, `courier_link_id`; pulga oid o'zgarish oldingi/keyingi qiymat bilan

**Ma'lumotlar modeli / job'lar**
- [ ] `courier_links` va `payments.courier_link_id` mavjud; **yangi**: `payments.order_id` (qaror 11) va `message_templates` matnlari
- [ ] `CleanupExpiredLinks` kuryer havolasini o'chirmaydi, faqat tokenini bekor qiladi (mavjud; 13-qadamda sahifa bilan integratsion test)

**Landing**
- [ ] Tekshiriladi: kuryerga oid "Tez orada" belgisi yo'q (landing'da `Tez orada` allaqachon qolmagan: 12-qadam); o'zgarish kerak emas (qaror 18)

**Qabul mezonlari:** pastdagi jadval SPEC'ning "Qabul mezonlari → Kuryer va zaxira" bo'limiga qo'shiladi (13-qadam belgili bandlar belgilanadi).

**Boshqa qadamga qoldirilganlar (aniq belgilangan)**
- [ ] **15-qadam (backlog):** oshpazda "Yetkazildi"ni qaytarish tugmasi (xato bosish); kuryerga Telegram bot/push; havola muddatini uzaytirish; kuryer joylashuvini mijozga ko'rsatish; marshrut tartibini avtomatik tuzish; kuryer sahifasida rus/o'zbek almashtirgich; kun oxirida oshpazga botda solishtirma eslatmasi; Yandex Navigator `client`/`signature` kaliti (agar qo'lda sinov cheklovni ko'rsatsa — egasi kalit olishi kerak, tashqi harakat).
- [ ] **14-qadam:** admin panelda kuryer havolalari va solishtirma ko'rinishi.
- [ ] **3-bosqich:** kuryer orqali karta/Click/Payme to'lovi.

## Qabul mezonlari → test (SPEC "Qabul mezonlari"ga qo'shiladi)

| Mezon | Test |
|---|---|
| Havola 24 soatdan keyin ochilmaydi (404, sabab farqi yo'q); bekor qilingan ham | `CourierLinkAccessTests` (soat `ManualTimeProvider`) |
| Havola faqat tanlangan manzillarni ko'rsatadi; ikkinchi havolaning manzili birinchisida yo'q | `CourierPageScopeTests` |
| Umumiy manzilda mas'ul shaxsning telefoni, mijozlarniki yo'q; shaxsiy manzilda egasining telefoni; xom JSON'da begona telefon/izoh/narx/balans/karta yo'q | `CourierPrivacyTests` (canary qiymatlar) |
| Har `/api/courier/*` route'ning izolyatsiya probe'i bor; begona oshpaz/menyu/manzil, boshqa rol tokeni, oshpaz JWT'si kuryer huquqini bermaydi | `CourierIsolationTests` (meta + probe'lar) |
| Yangi oshpaz route'lari izolyatsiya probe'iga ega (boshqa oshpazning havolasi/to'lovi 404) | `CookIsolationTests` kengaytmasi |
| Har nuqtada Yandex Navigator va Google Maps havolasi shu koordinata bilan; nuqtasiz manzilda matn bo'yicha Yandex/Google qidiruv (kodlash: kirill, bo'shliq, `&`, `#`, vergul) | Mini App: `mapLinks.test.ts`; sahifa testi |
| "Yo'lga chiqdim": faqat `preparing` buyurtmalar `on_the_way`; bekor qilingan o'zgarmaydi; ikkinchi bosish xabar bermaydi | `CourierDeliveriesTests` |
| "Yetkazildi" bir buyurtma yoki manzil; mijozga bot xabari (faqat `can_message`), 1 daqiqa ichida, takror yo'q; ledger yozuvi yangi yaratilmaydi | `CourierDeliveriesTests`, `CourierNotificationTests` (`FakeTelegramApi`, `Outbox.DrainedAsync`) |
| Kuryer naqdi tasdiqlanmaguncha balans o'zgarmaydi; tasdiqlangach aynan shu summaga kamayadi; rad etilsa o'zgarmaydi | `CourierCashTests`, `DebtInvariantTests` kengaytmasi |
| Qoldiqdan oshiq summa rad; ikki marta yuborish (bir `client_request_id`) bitta to'lov; buyurtmaga bitta pending (o'zgartirish) | `CourierCashTests` |
| "Hammasi to'landi" pending bo'lganda 409; parallel (kuryer+oshpaz) bir buyurtmani ikki marta yopmaydi | `CourierCashConcurrencyTests` |
| Solishtirma formulasi (kerak / belgilagan / farq; tasdiqlashdan oldin va keyin) | `CourierReconciliationTests` |
| `CleanupExpiredLinks` kuryer qatorini o'chirmaydi, tokenini NULL qiladi; naqd olgan kuryer saqlanadi; muddati o'tgach pending tasdiqlanadi | `JobsTests` kengaytmasi, `CourierCashTests` |
| Token URL'dan boshqa joyda yo'q (log, `audit_log`, xato javobi) | `CourierTokenSecrecyTests` (`CapturingLoggerProvider`) |
| `/c/<token>` Telegram auth'siz ochiladi; bundle chegaralari saqlanadi | Mini App `courierRoute.test.tsx`, `bundle-size.mjs` |
| 44 px va 360 px | `ui/tokens.test.ts` kengaytmasi, brauzer tekshiruvi |

## Vazifalar (TDD)

### Task 1: Domen qoidalari (sof funksiyalar)
**Files:** `src/Domain/Delivery/CourierLinkRules.cs`, `tests/Domain.Tests/Delivery/CourierLinkRulesTests.cs`
- [ ] Yiqiladigan testlar: token 32 belgi, base64url alifbosi, har safar boshqacha; `Lifetime = 24 soat`; `State(link, now)` → `Active`/`Expired`/`Revoked` (chegara: `expires_at` aynan `now`da muddati o'tgan); `CoversAddress(link, addressId)` (`address_ids == null` → hammasi; aks holda faqat ro'yxat); ikki havola manzillari kesishishi (`Overlaps`); bekor qilingan havola tokeni NULL.
- [ ] Holat o'tish jadvali (`OrderStatus`): `Preparing → OnTheWay`, `Preparing|OnTheWay → Delivered`; `Cancelled`, `Delivered` dan hech qayoqqa. `CourierCashLimit(remaining, amount)`.
- [ ] Kod: tokenni `RandomNumberGenerator`dan; vaqt parametr sifatida.

### Task 2: Migratsiya `CourierDelivery`
**Files:** `src/Domain/Finance/Payment.cs`, `PaymentConfiguration.cs`, yangi migratsiya, `tests/Infrastructure.Tests/Schema/SchemaExpectations.cs`, `ConstraintTests.cs`, `Tenancy/CookGraph.cs`
- [ ] Yiqiladigan testlar: `payments.order_id` (nullable, `(order_id, cook_id)` → `orders` FK); `ck_payments_pending_courier`: `status = 'pending'` ⇒ `courier_link_id` va `order_id` NULL emas; `ux_payments_pending_order` — buyurtmaga bitta pending (qisman unique indeks); boshqa oshpazning buyurtmasi bilan to'lov FK'da rad; `CookGraph`dagi kuryer to'lovi yangi ustun bilan.
- [ ] `message_templates` seed (uz/ru): `bot.order_on_the_way`, `bot.order_delivered` (`{cook}` bilan; matnlar qaror 10). 
- [ ] Kod: yangi ustun, indeks va check; migratsiya `dotnet ef migrations add CourierDelivery`; eski ma'lumot buzilmaydi (ustun nullable).

### Task 3: `CourierLinks` servisi (yaratish, bekor qilish, topish)
**Files:** `src/Infrastructure/Courier/CourierLinks.cs`, `tests/Infrastructure.Tests/Courier/CourierLinksTests.cs`
- [ ] Yiqiladigan testlar: faqat `Closed`/`Delivered` menyuga havola (aks holda `MenuNotClosed`); `address_ids` shu menyuning buyurtmali manzillari ichida bo'lishi shart (begona/yo'q manzil → xato); bo'sh tanlov rad; **kesishmaslik**: boshqa faol havolada bor manzil → `address_already_assigned` (qaror 3); bekor qilingan va muddati o'tgan havola manzilni bo'shatadi; `courier_name` ixtiyoriy, uzunlik cheklovi; bekor qilish tokenni NULL qiladi va `revoked_at` yozadi, qator o'chmaydi; boshqa oshpazning menyusi/havolasi → not found; audit (`courier_link_created`, `courier_link_revoked`, `actor_type = cook`).
- [ ] `FindActiveAsync(token, now)` — tenant filtri aniq o'chiriladi (platforma kodi), faqat faol havola; hech qanday `Include`siz `CourierScope` qaytaradi.
- [ ] Kod: manzillar to'plami buyurtmali manzillardan (`DeadlineSummary` bilan bir xil manba).

### Task 4: `CourierDeliveries` (yo'lga chiqdim, yetkazildi)
**Files:** `src/Infrastructure/Courier/CourierDeliveries.cs`, `OrderService.cs` (OnTheWay tahriri/bekor qilish, qaror 9), testlar
- [ ] Yiqiladigan testlar: `DepartAsync(scope)` havola manzillaridagi `Preparing` buyurtmalarni `OnTheWay` qiladi, `started_at` bir marta yoziladi; bekor qilingan, `Delivered` va boshqa manzil buyurtmasi tegilmaydi; ikkinchi chaqiruv o'zgarish ham, "o'zgargan ro'yxat" ham bermaydi (xabar uchun); `DeliverAsync(scope, orderIds | addressId)` — `Preparing`/`OnTheWay` → `Delivered`, `delivered_at = now`; havolada bo'lmagan buyurtma id'si → not found (mavjudligi bildirilmaydi); butun manzil — faqat havola ichidagi manzil; kech qo'shilgan buyurtma (`late`) ham `Preparing` bo'lgani uchun kiradi; oshpaz `OnTheWay` buyurtmani bekor qila/tahrirlay oladi, `Delivered`ni yo'q; audit `courier_departed`/`courier_delivered` (`courier_link_id`).
- [ ] Qulf tartibi testi: parallel "Yetkazildi" + oshpaz bekor qilishi — bittasi yutadi, ledger/refund izchil.
- [ ] Kod: buyurtmalar `FOR UPDATE` id tartibida; o'tgan buyurtmalar ro'yxati qaytariladi (xabar faqat shularga); menyu holati o'zgarmaydi.

### Task 5: Naqd: `CourierCash` va tasdiqlash
**Files:** `src/Infrastructure/Courier/CourierCash.cs`, `CourierPaymentConfirmations.cs`, `OrderPayments.cs` (409), `CourierReconciliation.cs`, testlar
- [ ] Yiqiladigan testlar: `EnterAsync(scope, orderId, amount, clientRequestId)` — buyurtma havola doirasida, naqd, bekor qilinmagan, qoldiq > 0; `0 < amount ≤ qoldiq`; pending qator, **ledger yo'q, qarz o'zgarmaydi**; bir `client_request_id` → o'sha qator; buyurtmada pending bo'lsa — summa yangilanadi (yangi qator emas); karta/nasiya buyurtmasi rad; havolada bo'lmagan buyurtma not found; audit `courier_cash_entered` oldingi/keyingi summa bilan.
- [ ] `ConfirmAsync(paymentId)` (oshpaz): `CustomerLock`, buyurtma `FOR UPDATE`, qoldiq qayta o'qiladi; `amount ≤ qoldiq` bo'lsa `confirmed` + `payment` ledger yozuvi (shu buyurtma) + to'liq yopilsa `paid`; ikki marta tasdiqlash bitta yozuv; `amount > qoldiq` → `courier_payment_exceeds_debt` (maks. qoldiq bilan), hech narsa yozilmaydi; `RejectAsync` — pending qatorni o'chiradi; `ConfirmAllAsync(linkId)` — har pending alohida tranzaksiyada (bittasi xato bo'lsa qolganlari o'tadi, natija ro'yxati qaytadi); audit `courier_payment_confirmed|rejected` (`actor_type = cook`, oldingi/keyingi qarz).
- [ ] `OrderPayments.MarkAddressCashPaidAsync`: manzilda pending bo'lsa `pending_courier_payments` (409); `MarkOrderPaidAsync` ham buyurtmada pending bo'lsa. Bekor qilinayotgan buyurtmaning pending qatori o'chiriladi.
- [ ] `CourierReconciliation.ForLinkAsync/ForMenuAsync` — jadvaldagi formula; tasdiqlashdan oldin/keyin; kuryersiz "To'landi" alohida qator.
- [ ] Pul invarianti: `DebtInvariantTests`dagi tasodifiy ketma-ketlikka `courier-enter / courier-change / confirm / reject / cook-mark-paid / cancel` qadamlari qo'shiladi; har qadamdan keyin ledger ≤ 0, qarz formulasi, "pending balansga tegmaydi".

### Task 6: Kuryer API: token filtri, DTO, tezlik chegarasi, izolyatsiya
**Files:** `src/Api/Courier/CourierEndpoints.cs`, `CourierScopeFilter.cs`, `CourierPageResponse.cs`, `src/Api/Auth/RateLimits.cs`, `Program.cs`, `tests/Api.Tests/Courier/*`
- [ ] Yiqiladigan testlar (**avval meta**): `EveryCourierEndpoint_HasAnIsolationProbe` (barcha `/api/courier/*` route'lar probe'ga ega, `CookIsolationTests` kabi).
- [ ] Route'lar (token sarlavhada `X-Courier-Token`): `GET /api/courier/page`, `POST /api/courier/depart`, `POST /api/courier/deliver` (`{ orderIds?, addressId? }`), `POST /api/courier/cash` (`{ orderId, amount, clientRequestId }`). Hammasi `AllowAnonymous` + `CourierScopeFilter`: tokensiz, noma'lum, muddati o'tgan, bekor qilingan → bir xil 404 `courier_link_unavailable`; `CookTenant` `cook_id` bilan o'rnatiladi.
- [ ] Maxfiylik testlari: umumiy manzilda mas'ul shaxs telefoni bor, mijozlar telefoni yo'q; shaxsiy manzilda egasi telefoni; telefonsiz mijoz/telefonsiz mas'ul → maydon `null` (tugma yo'q); javob maydonlari oq ro'yxat bilan teng (reflection testi: yangi maydon qo'shilsa test yiqiladi); xom JSON'da canary: boshqa manzil nomi, boshqa mijoz telefoni, buyurtma izohi, sovg'a matni, narx, karta raqami, balans — yo'q; tokenlar: oshpaz/mijoz/admin JWT'si kuryer yo'lida huquq bermaydi, kuryer tokeni `/api/cook|customer|admin/*`da 401.
- [ ] Token sirlari testi: so'rov va xato loglarida, `audit_log`da token yo'q; javoblarda `Cache-Control: no-store`, `Referrer-Policy: no-referrer`.
- [ ] Tezlik cheklovi: `courier` siyosati (token xeshi bo'yicha 60/daq; noma'lum tokenlar umumiy 30/daq).
- [ ] Kod: DTO qo'lda yig'iladi (entity/`SummaryAddressResponse` qaytarilmaydi); telefon qoidasi bitta joyda (`CourierPhones`); `Maps` endpoint o'zgarmaydi.

### Task 7: Mijozga bot xabarlari
**Files:** `src/Api/Courier/CourierNotifications.cs`, testlar
- [ ] Yiqiladigan testlar: "Yo'lga chiqdim" — holati o'zgargan har buyurtma egasiga bitta xabar (cook boti nomidan); "Yetkazildi" — xuddi shunday; `can_message = false`, telefon mijoz (Telegram yo'q), o'chirilgan foydalanuvchi — xabar yo'q, xatosiz; bir mijozning bir nechta buyurtmasi (bir manzil/bir havola) — mijoz bo'yicha guruhlanib **bitta** xabar (qaror 10); ikkinchi bosish xabar bermaydi; xabar `Yetkazildi`dan keyin 1 daqiqa ichida chiqadi (outbox `PollInterval` 2 s); 429 `retry_after` va 403 → `can_message = false` mavjud yo'l bilan; til — mijozning tili.
- [ ] Kod: `TellCustomerCancelledAsync` namunasi (o'sha tranzaksiyada `BotOutbox.Send`); xabar matniga shaxsiy manzil nomi/telefon kirmaydi.

### Task 8: Oshpaz API
**Files:** `src/Api/Cooks/CookCourierEndpoints.cs`, `CookIsolationTests.cs`, testlar
- [ ] Route'lar: `POST /api/cook/menus/{menuId}/courier-links` (`{ courierName?, addressIds }` → havola URL bilan), `GET /api/cook/menus/{menuId}/courier-links` (havolalar: holat, manzillar, `started_at`, URL, solishtirma, pending to'lovlar ro'yxati, "havolada yo'q manzillar"), `POST /api/cook/courier-links/{id}/revoke`, `POST /api/cook/courier-payments/{id}/confirm`, `.../reject`, `POST /api/cook/courier-links/{id}/payments/confirm-all`.
- [ ] Yiqiladigan testlar: har biri `CookIsolationTests` probe'i bilan (boshqa oshpazning menyu/havola/to'lovi 404, begona manzil id'si rad); mijoz/admin JWT 403; URL asosi `Telegram:MiniAppUrl` (sozlanmagan bo'lsa aniq xato, taxminiy domen yo'q); token faqat oshpazga qaytadi; "havolada yo'q manzil" kech qo'shilgan manzil uchun ko'rsatiladi; xato kodlari (`address_already_assigned`, `menu_not_closed`, `courier_payment_exceeds_debt`, `pending_courier_payments`) Mini App tarjimasi bilan (`ErrorCodeTranslationsTests`).
- [ ] Kod: ingichka endpoint'lar, mantiq Infrastructure servislarida.

### Task 9: Mini App: xarita havolalari yordamchisi
**Files:** `web/miniapp/src/courier/mapLinks.ts`, `mapLinks.test.ts`
- [ ] Yiqiladigan testlar (hujjatdagi shakllar): `googleDirectionsUrl(lat, lng)` = `https://www.google.com/maps/dir/?api=1&destination=<lat>%2C<lng>`; `googleSearchUrl(text)` = `…/maps/search/?api=1&query=<kodlangan>`; `yandexNaviUrl(lat, lng)` = `yandexnavi://build_route_on_map?lat_to=…&lon_to=…` (`client`/`signature` qaror 5 bo'yicha); `yandexSearchUrl(text)` (qaror 6 bo'yicha, `ll` bilan); o'nlik nuqta har doim `.` (locale'dan mustaqil); NaN/Infinity/diapazondan tashqari koordinata → havola yo'q; kirill, bo'shliq, `&`, `#`, `+`, vergul va juda uzun matn (2048 belgidan oshmaydi: matn qirqiladi) kodlanadi.
- [ ] Kod: faqat sof funksiyalar, kutubxonasiz.

### Task 10: Mini App: kuryer sahifasi
**Files:** `web/miniapp/src/main.tsx`, `web/miniapp/src/courier/CourierApp.tsx`, `courierApi.ts`, `CourierPage.tsx`, `courier/courier.test.tsx`, `courierRoute.test.tsx`, `i18n/uz.ts`, `i18n/ru.ts`
- [ ] Yiqiladigan testlar: yo'l `/c/<token>` bo'lsa `AuthProvider` ishga tushmaydi va "Telegram'da oching" xatosi chiqmaydi; token `X-Courier-Token` sarlavhasida (URL, `localStorage`, loglarda emas; sahifa ochilgach adres satri tozalanmaydi — havola qayta ochiladi); 404 → "Havola amal qilmaydi, oshpazdan yangisini so'rang" (sabab aytilmaydi, qayta urinish tugmasi yo'q); sahifa tarkibi: tepada `MapView` (nuqtali manzillar, raqamli), manzil kartalari (matn, kirish, qavat, xonadon/xona, mo'ljal, izoh), ikki tugma-havola, nuqtasiz manzilda ikki "Xaritada qidirish", telefon tugmasi (`tel:`, 44 px; telefon `null` bo'lsa yo'q), mijoz ismi va taomlar, "Olinadigan naqd: X so'm"; "Yo'lga chiqdim" (tepada, bosilgach "Yo'lda"); "Yetkazildi" buyurtmaga va manzilga (butun manzil uchun tasdiqlash oynasi); har buyurtmada naqd kiritish (summa, standart qiymat = qoldiq, "Naqd oldim"), yuborilgach "Siz belgilagan: X (tasdiqlanmagan)"; ikki tap himoyasi (`busy`, bir `clientRequestId` qayta yuborishda); tarmoq xatosida qayta urinish; kuryer tilini javobdagi oshpaz tili belgilaydi (qaror 15).
- [ ] Kod: alohida `lazy` chunk; `createCourierClient(token)` — `Authorization`siz, `X-Courier-Token` bilan; `MapView` uchun anonim `api`; faqat `tg-*` ranglari; `ui/tokens.ts` o'lchamlari; yangi paket yo'q.

### Task 11: Mini App: oshpazning "Kuryer" ekrani
**Files:** `web/miniapp/src/cook/screens/CourierScreen.tsx`, `SummaryScreen.tsx`, `cook/CookApp.tsx`, `cook/routes.ts`, `cook/courier.test.tsx`, i18n
- [ ] Yiqiladigan testlar: "Xulosa"da (menyu yopilgach) "Kuryerga havola" tugmasi; ekran: manzillar ro'yxati (belgilanadigan, "Hammasi"), kuryer ismi (ixtiyoriy), "Havola yaratish"; yaratilgach havola kartasi: ulashish (`https://t.me/share/url?url=…` `openTelegramLink`, nusxalash zaxirasi), holat belgisi (faol/muddati o'tgan/bekor), manzillar, "Yo'lga chiqdi" vaqti, "Bekor qilish" (tasdiq bilan); "Havolada yo'q manzil" ogohlantirishi; "O'zim yetkazaman" (o'zi uchun havola yaratadi va `openLink` bilan ochadi, qaror 16); solishtirma bloki (Olinishi kerak / Kuryer belgilagan / Farq; tasdiqlangan, kutilmoqda, oshpaz o'zi belgilagan); pending to'lovlar ro'yxati (buyurtma/mijoz nomi, summa, "Tasdiqlash" va "Rad etish" 44 px, "Hammasini tasdiqlash"); `courier_payment_exceeds_debt`/`pending_courier_payments` xatolari tushunarli matn bilan; "Hammasi to'landi" tugmasi pending bor manzilda tushuntirish bilan.
- [ ] Kod: lazy ekran; `Segmented`/`Button`/`Section` mavjud bloklari; yangi paket yo'q.

### Task 12: Landing tekshiruvi
**Files:** `web/landing/tests/landing.spec.ts` (faqat agar yangi qator kerak bo'lsa)
- [ ] Mavjud test "Tez orada" qolmaganini tekshiradi; yangi belgi/qator qo'shilmaydi (qaror 18). Landing'da "Kuryer" faqat `BeforeAfter` matnida; o'zgarmaydi.

### Task 13: Hujjatlar
**Files:** `docs/SPEC.md`, `CLAUDE.md`, `docs/HANDOFF.md`
- [ ] SPEC: "Kuryer" bo'limiga 13-qadam aniqliklari (token sarlavhada, doira, naqd modeli, solishtirma formulasi, holatlar); "Qabul mezonlari"ga yuqoridagi jadval; xarita havolalari qarori (5–6); 13-qadam qarorlari. `CLAUDE.md`: kuryer doirasi (`CourierScope`, anonim endpoint + token filtri), har `/api/courier/*` route'ga probe majburiy, kuryer DTO'si oq ro'yxat, pending to'lov ledger'ga tegmaydi, `payments.order_id`. `HANDOFF.md`: holat va ochiq PR.

### Task 14: Yakuniy tekshiruv, screenshot'lar, PR
- [ ] To'liq Api, Infrastructure, Domain; Mini App test + build + `bundle-size`; mustaqil review (faqat to'g'rilik; har topilma avval yiqiladigan test bilan); maxfiy kalit va haqiqiy karta skani; screenshot'lar (quyida); PR ochiladi, **merge qilinmaydi** (egasining qo'lda sinovi va "merge qil" buyrug'i kerak).

## Xavflar

- **Mijoz telefoni va shaxsiy manzil sizib chiqishi.** Eng katta xavf: kuryer havolasi tarqalsa yoki DTO'ga ortiqcha maydon tushsa, uy manzili va telefon ochiladi. Choralar: oq ro'yxat DTO + reflection testi, 24 soat, bekor qilish, 404 bir xil javob, "Cache-Control: no-store". Qoldiq xavf: havolani olgan odam 24 soat ichida ko'ra oladi (SPEC modeli shunday) — oshpaz tanlovi.
- **Token sirlari.** URL'dagi token brauzer tarixida, Telegram chatida, ba'zi hollarda `Referer`da bo'lishi mumkin; API chaqiruvi sarlavhada, javoblarda `no-referrer`. Sentry (`SendDefaultPii = false`) so'rov yo'lini yozadi: shuning uchun token yo'lda emas, sarlavhada (qaror 4). Test: log/audit/xato javobida yo'q.
- **Pul: ikki marta sanash.** Kuryer kiritdi + oshpaz "Hammasi to'landi" bosdi → ikki to'lov. Chora: 409 `pending_courier_payments`, parallel testi, qulf tartibi.
- **Pending va qarz.** Oshpaz tasdiqlamaguncha mijoz "qarzdor" ko'rinadi (kuryer pul olgan bo'lsa ham): bu SPEC talabi ("balans o'zgarmaydi"). Mijoz ekranida "kuryer olgan, oshpaz tasdiqlagan emas" ko'rsatilmaydi (ichki ma'lumot, qaror 12). Eslatma xabari (juma 16:00) shu qarzni hisobga olishi mumkin: oshpaz tasdiqlashni kechiktirmasligi uchun solishtirma bor.
- **Tasdiqlashda qoldiq o'zgargan** (oshpaz oraliqda boshqa to'lov kiritgan, buyurtma tahrirlangan): `courier_payment_exceeds_debt`; oshpaz rad etadi va qo'lda kiritadi. Jimgina kesilmaydi.
- **Havola muddati va yarim tundan keyingi naqd.** Havola yaratilgandan 24 soat; kech yetkazish yoki ertasi kuni naqd kiritish yopiladi. Pending va tasdiqlash baribir ishlaydi (havola qatori saqlanadi). Uzaytirish yo'q (qaror 17): oshpaz yangi havola beradi (eskisini bekor qilgach).
- **Kesishmaydigan manzillar va "havolada yo'q manzil".** Kech qo'shilgan buyurtma yangi manzilda bo'lsa hech bir havolada ko'rinmaydi; oshpaz ekranida ogohlantirish va yangi havola. Aks holda kuryer o'sha buyurtmani bilmaydi.
- **Holat qo'lda o'zgarishi kerak bo'lganda:** kuryer xato bosdi ("Yetkazildi"). Qaytarish tugmasi 15-qadamda; hozir butun manzil uchun tasdiqlash oynasi va oshpaz uchun "ko'rish" — to'liq yechim emas (qaror 9).
- **Yandex Navigator havolasi.** Hujjat kirish kalitini talab qiladi (SPEC: kerak emas); iPhone/Android'da `yandexnavi://` o'rnatilmagan bo'lsa jim ishlamaydi, Telegram ichki brauzeri maxsus sxemani bloklashi mumkin. Qo'lda sinov (iPhone va Android, Navigator bor/yo'q, Telegram ichki brauzeri va tashqi brauzer). Chora: qaror 5.
- **Yandex qidiruv joyi.** `ll` bo'lmasa qidiruv avvalgi seans joyida bajariladi (boshqa shaharda chiqishi mumkin) → `ll` Toshkent markazi bilan (qaror 6). Matn bo'yicha qidiruv aniq manzil bermaydi; bu SPEC chegarasi (geokoder yo'q).
- **Hosting.** `https://app.<domen>/c/<token>` yo'li statik hostda `index.html`ga qaytishi kerak; repo'da frontend hosting sozlamasi yo'q (`deploy/Caddyfile` faqat API). Agar qaytarish yo'q bo'lsa havola 404 beradi (qaror 2, qo'lda sinov 1).
- **Mini App bundle va xarita.** Kuryer chunk'i lazy, `MapView` mavjud map chunk'ni ishlatadi (264.3/300 KB); WebGL yo'q telefonda xarita tushib ketadi, ro'yxat qoladi (mavjud xatti-harakat). Bundle `bundle-size.mjs`da tekshiriladi.
- **Tezlik cheklovi proksi ortida.** Hozirgi `RateLimits` foydalanuvchi `sub`i bo'yicha; anonim so'rovlar bitta "anonymous" bo'lakka tushadi, IP proksi (Caddy) ortida ishonchli emas (`ForwardedHeaders` sozlanmagan). Shuning uchun token xeshi bo'yicha bo'laklash; noma'lum tokenlar uchun umumiy bo'lak (DoS bilan bir bo'lakni to'ldirib qo'yish xavfi: faqat noma'lum tokenlar bo'lagiga ta'sir qiladi, haqiqiy havolalarga emas).
- **Pul yozuvi `created_by = NULL`.** Kuryer to'lovi foydalanuvchisiz; audit `courier_link_id` bilan; tasdiqlangach ledger yozuvi `created_by` — tasdiqlagan oshpaz.

## Screenshot rejasi (2 ta, 390 px, demo ma'lumot bilan)

Demo seed (faqat `/workspace`'da; soxta ismlar, soxta karta `8600 0000 0000 0000`): bir oshpaz, yopilgan menyu, umumiy manzil (3 mijoz, mas'ul shaxs) va shaxsiy manzil (telefon mijozi emas), bittasida nuqta yo'q, naqd va nasiya buyurtmalar; bitta kuryer havolasi.
1. **Kuryer sahifasi** (`/c/<token>`): tepada xarita, "Yo'lga chiqdim", manzil kartalari: ikki navigator tugmasi, telefon, mijoz va taomlar, naqd summa.
2. **Oshpazning "Kuryer" ekrani:** havola kartasi (holat, ulashish), solishtirma ("Olinishi kerak / Kuryer belgilagan / Farq") va pending to'lovlar ("Tasdiqlash / Rad etish").

Qo'shimcha (screenshotsiz): 360 px da gorizontal aylanish yo'q, 44 px tekshiruvi, uz va ru. Saqlash joyi `/workspace/step13-screens/`.

## Qo'lda sinov (Sohib, Telegram va telefon, merge'dan oldin)

1. **Hosting:** brauzerda `https://app.<domen>/c/<token>` (yaratilgan havola) ochiladi (404 bo'lmasa, SPA qaytarishi ishlayapti). Telegram ichida va tashqi brauzerda ham.
2. Menyuni yoping. "Xulosa" → "Kuryerga havola": manzillarni tanlang, havola yarating, Telegram orqali ulashing (o'zingizga yuboring). Havolani **Telegram ilovasi bo'lmagan** brauzerda (yoki boshqa telefonda) oching: kirish talab qilinmaydi.
3. Kuryer sahifasida faqat tanlangan manzillar bor. Umumiy manzilda faqat mas'ul shaxsning telefoni, mijozlarniki yo'q; shaxsiy manzilda egasi mijozning telefoni. Qo'ng'iroq tugmasi dialerni ochadi.
4. "Yandex Navigator'da ochish": Navigator o'rnatilgan telefonda marshrut ochiladi; o'rnatilmagan telefonda nima bo'ladi (jim emasmi) — natijani yozing (qaror 5). "Google Maps'da ochish": Google Maps ochiladi, manzil to'g'ri nuqtada.
5. Nuqtasiz manzil: matn va ikki "Xaritada qidirish" havolasi; Yandex Toshkentda qidiradi.
6. Ikkinchi havola: boshqa manzillar bilan. Bir manzilni ikkala havolaga qo'shishga urinib ko'ring — rad etiladi.
7. "Yo'lga chiqdim": mijoz telefonida (Telegram) "yo'lda" xabari keladi (bitta buyurtmaga bitta); mijoz Mini App'ida holat "Yo'lda". Ikki marta bosing — ikkinchi xabar kelmaydi. Botni bloklagan mijozga xabar bormaydi, xato yo'q.
8. "Yetkazildi" (bitta buyurtma va butun manzil): mijozga 1 daqiqa ichida xabar, holat "Yetkazilgan". Qarz o'zgarmagan.
9. Naqd: kuryer sahifasida buyurtmaga summa kiriting (qoldiqdan ko'p kiritib ko'ring — rad etiladi). Oshpaz mijoz kartasida qarz **o'zgarmagan**. Oshpaz "Kuryer" ekranida "Tasdiqlash": qarz aynan shu summaga kamaydi, buyurtma "To'langan".
10. Pending bor manzilda "Hammasi to'landi" bosing: tushuntirish chiqadi, ikki marta sanalmaydi. "Rad etish": qarz o'zgarmaydi.
11. Solishtirma: "Olinishi kerak", "Kuryer belgilagan", "Farq" qo'lda hisoblaganingiz bilan mos.
12. "Bekor qilish": havola darhol ochilmaydi. 24 soatdan keyin ham ochilmaydi (soatni surib yoki ertasi kuni); pending tasdiqlash hamon ishlaydi.
13. "O'zim yetkazaman": o'zingiz uchun havola ochiladi, xuddi shu sahifa.
14. Telefonda 390 va 360 px ga yaqin ekranda gorizontal aylanish yo'q; uz va ru da matnlar sig'adi; tugmalar bosishga qulay (44 px).

## Ochiq qarorlar (Sohib javobi kerak)

1. **Kuryer sahifasi qayerda?** SPEC "akkaunt ham, ilova ham kerak emas" deydi. **Tavsiya:** oddiy veb-sahifa — o'sha Mini App SPA'sida `/c/<token>` yo'li, Telegram'siz ochiladi (alohida lazy chunk). Telegram boti yoki Mini App sifatida emas. *Sabab:* kuryer yollangan odam bo'lishi mumkin va Telegram'i bo'lmasligi mumkin; mavjud xarita va komponentlar qayta ishlatiladi.
2. **Havola ko'rinishi va hosting.** SPEC: `https://app.<domen>/c/<token>`. Repo'da frontend hosting sozlamasi yo'q, shuning uchun yo'l `index.html`ga qaytishi kafolatlanmagan. **Tavsiya:** SPEC'dagi `/c/<token>` shakli, asos manzil `Telegram:MiniAppUrl`dan; qo'lda sinov 1-band hostni tekshiradi; qaytarish ishlamasa `?c=<token>` (so'rov parametri) zaxira shakliga o'tamiz. *Sabab:* SPEC'ga mos, zaxira yo'li bor.
3. **Havola doirasi.** **Tavsiya:** havola faqat **yopilgan** menyu uchun; oshpaz har doim manzillarni aniq tanlaydi ("Hammasi" — hozirgi manzillar to'plami); bir manzil bir vaqtda bitta faol havolada (kesishsa rad); kech qo'shilgan yangi manzil hech bir havolada bo'lmasa oshpazga ogohlantirish. `address_ids = null` (hammasi) ustun sifatida qoladi, lekin UI uni yaratmaydi. *Sabab:* ikki kuryer bir manzilga bormasin va bir naqdni ikki marta kiritmasin; kuryer faqat ko'rishi kerak bo'lganini ko'radi.
4. **Token qayerda yuradi.** **Tavsiya:** URL'da sahifa uchun, API'ga `X-Courier-Token` sarlavhasida (yo'lda emas); 32 belgi (24 bayt, base64url), bazada ochiq holda (SPEC modeli), noma'lum/muddati o'tgan/bekor — bir xil 404; token xeshi bo'yicha tezlik cheklovi. *Sabab:* Sentry va server loglari so'rov yo'lini yozadi; sarlavha logga tushmaydi. Muddati o'tgan token 04:00 job bilan NULL bo'ladi.
5. **Yandex Navigator havolasi va kalit.** Hujjat (yandex.ru/dev/navigator) production uchun `client` + `signature` talab qiladi, SPEC "kalit kerak emas" deydi. **Tavsiya:** hozircha SPEC shakli `yandexnavi://build_route_on_map?lat_to=…&lon_to=…` kalitsiz; qo'lda sinov (4-band) cheklov ko'rsatsa, kalitni siz olasiz (tashqi harakat) va biz `client`/`signature` qo'shamiz yoki Yandex Xarita veb-marshrutini zaxira qilamiz (`https://yandex.ru/maps/?rtext=~<lat>,<lon>&rtt=auto`, hujjatda bor). *Sabab:* cheklov darajasi hujjatda aniq emas; taxmin bilan imzo yozmaymiz, sinab ko'ramiz.
6. **Yandex qidiruv havolasi.** SPEC `https://yandex.uz/maps/?text=…`; hujjatlashtirilgani `https://yandex.ru/maps/?text=…` (+ `ll` va `z`). `yandex.uz` ochiladi (tekshirildi: 200, o'zbekcha interfeys), lekin parametrlari hujjatda yo'q. **Tavsiya:** hujjatlashtirilgan `yandex.ru/maps/?text=<matn>&ll=69.240562,41.311081&z=12` (`ll` — Toshkent markazi, `uzunlik,kenglik` tartibida). *Sabab:* `ll`siz Yandex avvalgi seans joyida qidiradi, shaharni adashtirishi mumkin; faqat hujjatlashtirilgan parametrlar.
7. *(Google havolalari — qaror emas, qayd):* hujjat bo'yicha `destination=<lat>%2C<lng>` (vergul kodlanadi), `query` URL-kodlanadi; SPEC shakli bilan mos, o'zgartirish kerak emas.
8. **Holatlar va menyu holati.** **Tavsiya:** "Yo'lga chiqdim" — `Preparing → OnTheWay`; "Yetkazildi" — `Preparing/OnTheWay → Delivered`; menyu holati `Closed` qoladi (hamma yetkazilganda ham `Delivered`ga o'tkazilmaydi). *Sabab:* kech buyurtma va tahrirlash yo'llari menyu `Closed` bo'lishini kutadi (`OrderService`); `Delivered` menyu ularni buzardi. Buyurtma darajasidagi holat SPEC talabi uchun yetarli.
9. **Holat yetkazishdan keyin.** **Tavsiya:** oshpaz `OnTheWay` buyurtmani (mijoz uyda yo'q, rad etdi) mavjud qoidalar bilan bekor qila/tahrirlay oladi; `Delivered` buyurtma qulflanadi (hozirgidek); xato "Yetkazildi" uchun "qaytarish" 15-qadam backlog'iga (butun manzilda tasdiqlash oynasi bor). *Sabab:* hozir `OnTheWay` tahrirlanmaydi (`OrderService`: faqat `Accepted/Preparing`), real hayotda yo'lda rad etish bo'ladi; qaytarish esa qo'shimcha xabar/qoida talab qiladi.
10. **Mijozga xabar matni va soni.** **Tavsiya:** har bir buyurtma egasiga alohida qisqa xabar, faqat `can_message` va Telegram'i bor mijozga: "{cook}: buyurtmangiz yo'lga chiqdi." va "{cook}: buyurtmangiz yetkazildi. Yoqimli ishtaha!" (uz/ru, `message_templates`, oshpaz tahrirlay oladi mavjud mexanizm bilan); manzil nomi va telefon yo'q. Bir mijozning bir manzildagi bir nechta buyurtmasi — har biriga alohida emas, **bitta** xabar (mijoz bo'yicha guruhlanadi). *Sabab:* shaxsiy manzil nomi xabar ichida kerak emas; ko'p xabar bezovta qiladi.
11. **Naqd kiritish darajasi va saqlash.** SPEC "kuryer summani kiritadi", BOSHLASH "manzil bo'yicha naqd summa". To'lov esa mijozga bog'liq, shuning uchun manzil yig'indisini mijozlarga ajratib bo'lmaydi. **Tavsiya:** summa **buyurtma bo'yicha** kiritiladi (standart qiymat — qoldiq; "Manzildagi hammasini olindi" yorlig'i har naqd buyurtma uchun to'liq qoldiqni yuboradi); `payments.order_id` (nullable) ustuni qo'shiladi, shunda tasdiqlash aynan shu buyurtmani yopadi, eski qarz emas; buyurtmaga bitta pending (o'zgartirish mumkin). *Sabab:* "eng eski qarz birinchi" taqsimoti kuryer olgan buyurtmani ochiq qoldirib, naqd summani noto'g'ri ko'rsatardi; migratsiya kichik va qo'shimcha (nullable).
12. **Tasdiqlash qoidasi.** **Tavsiya:** oshpaz pending'ni **o'zi kiritilgancha** tasdiqlaydi yoki rad etadi (summani o'zgartirib tasdiqlash yo'q), "Hammasini tasdiqlash" tugmasi bor; rad etish pending qatorni o'chiradi (audit'da qoladi); tasdiqlashda qoldiq kamaygan bo'lsa xato (`courier_payment_exceeds_debt`); pending bo'lgan manzilda "Hammasi to'landi" 409 (`pending_courier_payments`). Mijoz ekranida pending ko'rinmaydi. *Sabab:* oddiy va xavfsiz: jimgina summa o'zgartirilmaydi, ikki marta sanash yo'q; mijoz tasdiqlanmagan ichki ma'lumotni ko'rmaydi.
13. **Solishtirma qanday va qayerda.** **Tavsiya:** oshpazning "Kuryer" ekranida har havola va menyu bo'yicha: Olinishi kerak (havola manzillaridagi naqd buyurtmalar qoldig'i + shu havola orqali tasdiqlangani), Kuryer belgilagan (pending + tasdiqlangan), Farq; alohida: "Oshpaz o'zi belgilagan". Bot eslatmasi yo'q (15-qadam). *Sabab:* SPEC "kun oxirida oshpaz ko'radi" deydi, eslatma talab qilmaydi.
14. **Kuryer nimani ko'radi (SPEC ro'yxatidan tashqari).** **Tavsiya:** SPEC ro'yxati tugal: manzil maydonlari, mijoz ismi, taom va soni, naqd summa, telefon. Buyurtma izohi, bonus sovg'asi matni, narxlar, yetkazish haqi, qarz va karta ko'rsatilmaydi. Naqd bo'lmagan (karta/nasiya) buyurtmalar uchun "naqd yo'q". *Sabab:* eng kam ma'lumot tamoyili; izohda kuryerga kerakli ko'rsatma bo'lsa, oshpaz uni manzil izohiga yozadi.
15. **Kuryer sahifasi tili.** **Tavsiya:** oshpazning tili (javobda), almashtirgich yo'q. *Sabab:* kuryer oshpazning odami, oshpaz u bilan shu tilda gaplashadi; almashtirgich 15-qadam backlog'i.
16. **Oshpaz o'zi yetkazsa.** **Tavsiya:** "O'zim yetkazaman" o'zi uchun oddiy havola yaratadi (`courier_name` = oshpaz ismi) va xuddi shu sahifani brauzerda ochadi (`openLink`); alohida rejim yo'q. Audit'da `actor_type = courier`. *Sabab:* bitta kod yo'li, SPEC "xuddi shu sahifani o'zi ochadi" deydi.
17. **Havola muddati.** **Tavsiya:** yaratilgandan 24 soat, uzaytirish yo'q; oshpaz eskisini bekor qilib yangisini beradi (manzillar bo'shaydi); muddati o'tgach pending to'lovlar tasdiqlanadi (havola qatori saqlanadi). *Sabab:* SPEC "24 soat" deydi; uzaytirish xavfsizlik oynasini kengaytiradi.
18. **Landing.** **Tavsiya:** o'zgartirmaymiz (kuryerga oid "Tez orada" belgisi yo'q; "Kuryer" faqat `BeforeAfter` matnida), mavjud test yetarli. *Sabab:* SPEC bu qadamda landing o'zgarishini talab qilmaydi.
