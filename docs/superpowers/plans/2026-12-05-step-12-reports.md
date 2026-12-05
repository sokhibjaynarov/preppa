# 12-qadam: oshpaz hisobotlari (tushum, taomlar, manzillar reytingi, to'lanmagan summa) — amalga oshirish rejasi

> **Agent uchun:** vazifalar tartib bilan bajariladi, har birida avval yiqiladigan test, keyin kod (TDD). Checkbox (`- [ ]`) — kuzatish uchun. **Bu hujjat faqat reja: kod yo'q, egasi ochiq qarorlarni tasdiqlamaguncha boshlanmaydi.**

**Goal:** oshpaz Mini App'ida ("Ko'proq → Hisobotlar") o'z ishini pul bilan ko'radi: kunlik, haftalik va oylik **sotuv** va **tushum** (olingan pul, qaytarilgani ayirilgan), eng ko'p sotilgan taomlar, umumiy manzillar reytingi, to'lanmagan summa. Raqamlar admin dashboard'dagi raqamlar bilan bir xil chiqadi (testda isbotlanadi). Landing'dagi "Hisobotlar" kartasidan "Tez orada" olinadi. Yangi jadval yo'q, yangi bot xabari yo'q, admin panelga tegilmaydi.

**Architecture:**
- **Bitta manba, ikki ko'rinish.** Sotuv — `v_cook_daily_stats` (admin dashboard o'qiydigan o'sha view), `CookDay` va `CookMetrics` formulalari. Oshpaz hisoboti o'z formulasini o'ylab topmaydi: kunlik qatorlar admin `CookOverview` bilan bir xil, hafta va oy — shu kunlik qatorlar yig'indisi.
- **Tushum alohida manbadan:** `ledger_entries`dagi `payment` (+) va `refund` (−) yozuvlari, yozilgan Toshkent kuni bo'yicha (SPEC: `created_at`ga asoslangan hisoblar Toshkent kuni bilan). `order_charge` va `adjustment` tushum emas (qarz yozuvi, pul emas).
- **To'lanmagan summa** — mavjud `CustomerDebt.ComputeManyAsync` yig'indisi: mijozlar ro'yxati va "Qarzim" bilan bir xil formula. Yangi formula yo'q.
- **Servis `src/Infrastructure/Reports/CookReports`** (to'g'ridan-to'g'ri `DbContext`, tenant filtri **o'chirilmaydi**; xom SQL yo'q, shunda boshqa oshpazning qatori hech qachon tushmaydi). Endpoint `src/Api/Cooks/CookReportEndpoints.cs` ingichka. Servis Infrastructure'da turadi, chunki pul invarianti testi (10-qadamdagi tasodifiy ketma-ketlik) Infrastructure testlarida.
- **Davr chegaralari sof domen funksiyada** (`src/Domain/Analytics/ReportPeriods`): hafta dushanba–yakshanba, oy — kalendar oyi, hammasi Asia/Tashkent (`TashkentTime`). Pul chegaralari `[kun 00:00 Toshkent, keyingi kun 00:00)` instantlari bilan so'raladi.
- **Grafik kutubxonasiz:** CSS/SVG ustunlar, yangi npm paket yo'q. Ekran `lazy` chunk, asosiy bundle'ga faqat marshrut va i18n qatorlari tushadi.

**Tech Stack:** .NET 10 / EF Core 10 + Npgsql, xUnit v3 (lokal Postgres usuli); Mini App: React 19 + Vite + Tailwind v4 + TanStack Query + vitest; landing: Astro + Playwright.

**Spec:** `docs/SPEC.md` — "Oshpaz paneli" 9-band (Hisobotlar), "Metrikalar ta'riflari" (sana qoidasi, GMV, o'rtacha chek, platforma yig'indilari), "Bonuslar, to'lov va qarz hisobi" ("Qarz (balans)": `CustomerDebt`, mijoz krediti yo'q, "12-qadam hisobotlari tushumdan refund'larni ayiradi"), "Manzillar va xarita" (shaxsiy manzil maxfiyligi), "Landing page" ("Tez orada" qoidasi), "Ma'lumotlar modeli" (`ledger_entries`, `payments`, `orders`, `order_items`), "Qabul mezonlari", "Qurish tartibi" 12-band; `docs/BOSHLASH-2.md` 12-qadam; `CLAUDE.md`; `docs/HANDOFF.md`.

**Branch:** `step-12-reports`, `master`dan (`e87e142`, PR #13 merge'idan keyin).

## Muhit holati (2026-12-05)

- Branch `step-12-reports` yaratildi, `master` yangi (`e87e142`).
- **Docker yo'q**, lokal Postgres (port 55432, PostgreSQL 18.4) ishlayapti. .NET SDK 10.0.403, Node 24.22.1. `runtest.sh` patchi toza `master`ga qo'llanadi, Domain 118 test o'tdi. `web/miniapp` va `web/admin` `node_modules` bor. Lokal usul faqat lokal; yakuniy yashil — CI'dan keyin.
- **Allaqachon bor:** `v_cook_daily_stats` (menyu sanasi bo'yicha: buyurtma o'z menyusining kuniga tushadi; `DataModelReviewFixes` migratsiyasi), `CookDay`, `CookMetrics`, `PlatformStats.CooksAsync` (admin `GmvToday`, `Gmv7Days`, `Orders7Days`, `Orders30Days`) va `RefreshAsync`; `CustomerDebt.ComputeManyAsync`; `ledger_entries` (`payment`, `refund`, `adjustment`, `order_charge`); `payments`; `TashkentTime`; `DebtInvariantTests` (tasodifiy ketma-ketlik invarianti); `CookIsolationTests` (har `/api/cook` route'ga probe majburiy); Mini App `ui/tokens.ts`, `bundle-size.mjs` (250/300 KB); landing `SoonBadge`.
- **Yo'q:** oshpaz uchun hisobot endpoint'i va ekrani; hafta/oy chegaralari funksiyasi; "to'langan/olingan pul" hisobi; taomlar va manzillar bo'yicha agregatlar; "Ko'proq"da "Hisobotlar" qatori.
- **Bu qadamda bo'lmaydigan narsa:** oshpaz uchun CSV/Excel eksport (SPEC'da yo'q; CSV faqat admin ro'yxatida, 14-qadam), bot orqali haftalik hisobot xabari (SPEC'da yo'q), owner/support uchun oshpaz hisobotlari (admin "Daromad hisoboti" 11-qadamda tayyor va platforma-oshpaz pulini ko'rsatadi, mijoz pulini emas).

## Global Constraints

- **Pul:** `long`, butun so'm, `decimal`/`double` yo'q. Yig'indilar `checked`. O'rtacha chek = `sotuv / buyurtmalar` butun so'mga **pastga** (SPEC chegirma yaxlitlashi bilan bir xil), buyurtma 0 bo'lsa 0 (nolga bo'lish yo'q).
- **Bitta formula:** admin va oshpaz hisoboti bir xil raqamni ko'rsatadi. Hisobot yangi "GMV" yozmaydi, `CookDay`/view'dan o'qiydi.
- **Vaqt:** kun, hafta (dushanba–yakshanba), oy — Asia/Tashkent (+05:00, DST yo'q). Sotuv — menyu sanasi bo'yicha (view qoidasi), tushum — ledger yozuvi yozilgan Toshkent kuni. Server mahalliy vaqtiga tayanilmaydi. Testlar 19:00 UTC (= Toshkent 00:00) atrofida.
- **Mijoz krediti yo'q:** ledger hech qachon musbat emas. Tushum manfiy kun bo'lishi mumkin (refund kuni) — bu haqiqat, ekranda to'g'ri ko'rsatiladi, jimgina 0 ga qirqilmaydi.
- **Izolyatsiya:** barcha o'qishlar tenant filtri bilan; yangi `GET /api/cook/reports` `CookIsolationTests` probe'iga qo'shiladi (boshqa oshpazning taom, manzil va mijoz nomlari javobda bo'lmasligi).
- **Maxfiylik:** shaxsiy manzillar reytingda **bitta qator** "Shaxsiy manzillar" bo'lib yig'iladi (soni va summasi); alohida shaxsiy manzil, uy raqami, mijoz ismi hisobotga chiqmaydi (9-qadam tamoyili).
- **Server tomonidan tekshirish:** granularity, davr, sahifa chegarasi serverda; mijoz va admin tokeni bilan `/api/cook/*` — rad (mavjud siyosat).
- **Matnlar:** Mini App uz va ru (`i18n/uz.ts`, `ru.ts`, `i18n.test.ts` paritet testi); yangi xato kodi yo'q (faqat `ValidationProblem`).
- **UI:** Mini App — `ui/tokens.ts` tizimi (`controlBox` 44 px, `rowGap`, `fieldGap`), 390 va 360 px da gorizontal aylanish yo'q, rang faqat `tg-*` tokenlaridan (`noHardcodedColors.test.ts`). Grafik ustunlari 44 px'dan tor, shuning uchun ular bosilmaydi: davr tanlash ostidagi 44 px qatorlar orqali.
- **Bundle:** asosiy 250 KB, xarita 300 KB gzip (`bundle-size.mjs`); hozir main 163.2 KB. Yangi paket yo'q.
- Har commit oldidan: `dotnet build` (ogohlantirishlar xato), tegishli `dotnet test`, `npm --prefix web/miniapp test` va `build`, landing uchun `npm --prefix web/landing test`.

## Pul to'g'riligi jadvali — qaysi raqamga qaysi ledger yozuvi kiradi

Ledger turlari: `order_charge` (−, menyu yopilganda), `payment` (+), `adjustment` (±, yopilgan menyudagi tahrir farqi), `refund` (−, to'langanidan ortig'i mijozga qaytariladi).

| Raqam | Manba | Kirishi | Kirmaydi | Sana qoidasi |
|---|---|---|---|---|
| **Sotuv** (= admin GMV) | `v_cook_daily_stats.gmv`: bekor qilinmagan buyurtmalar `total` yig'indisi (yetkazish haqi bilan, bonus chegirmasi ayirilgan) | ochiq, yopilgan, yetkazilgan menyudagi buyurtmalar; tahrir va bekor qilishdan keyingi joriy summa | bekor qilingan buyurtma; ledger turlari umuman ishlatilmaydi | menyu sanasi (buyurtma qachon berilganidan qat'i nazar) |
| **Buyurtmalar** | view `orders` | bekor qilinmagan | bekor qilingan | menyu sanasi |
| **O'rtacha chek** | `sotuv / buyurtmalar` (pastga) | — | — | tanlangan davr |
| **Qabul qilingan to'lov** (`Received`) | `payment` yozuvlari yig'indisi (+) | naqd va karta, umumiy summa bilan ham, buyurtma bo'yicha "To'landi" ham | `order_charge`, `adjustment`, `refund` | yozuv `created_at`, Toshkent kuni |
| **Qaytarilgan** (`Refunded`) | `refund` yozuvlari yig'indisi, musbat son bilan ko'rsatiladi | bekor qilingan yoki kamaytirilgan to'langan buyurtma ortig'i | boshqa turlar | yozuv `created_at`, Toshkent kuni (to'lov kunidan boshqa kun bo'lishi mumkin) |
| **Tushum** (`Net`) | `Received − Refunded` | | | yozuv kuni |
| **To'lanmagan summa** (hozirgi holat, davrga bog'liq emas) | `Σ CustomerDebt.Total` = `Σ max(0, −Σ ledger) + ochiq nasiya` | hamma 4 tur (mijoz bo'yicha yig'indi) va hali ledger'ga tushmagan ochiq nasiya buyurtmalari | | "hozir"; mijozlar ro'yxati va "Qarzim" bilan bir xil |
| **Taom bo'yicha** (soni, summa) | `order_items.qty`, `line_total` | bekor qilinmagan buyurtmalar qatorlari | bekor qilingan; yetkazish haqi; chegirma (qator summasi chegirmagacha) | buyurtmaning menyu sanasi |
| **Manzillar reytingi** | `orders.address_id` bo'yicha `count`, `Σ total` | umumiy manzillar alohida qator; shaxsiy manzillar bitta qator | | menyu sanasi |

**Hisobotning o'z ichidagi mosliklari (testlar shuni tekshiradi):**
1. Manzillar qatorlari yig'indisi = sotuv va buyurtmalar soni (shaxsiy qator bilan birga).
2. Barcha taomlarning `line_total` yig'indisi = buyurtmalar `subtotal` yig'indisi (ya'ni `sotuv = taomlar − chegirma + yetkazish haqi`).
3. Barcha davr uchun, faqat yopilgan menyular bo'lganda: `Σ sotuv − Σ tushum = −Σ ledger = to'lanmagan (ledger qismi)`. Tasodifiy to'lov, tahrir, bekor qilish ketma-ketligida (10-qadam invarianti kengaytmasi).
4. To'lov dushanba, refund seshanba: tushum dushanba `+30 000`, seshanba `−10 000`, hafta `20 000`; sotuv faqat joriy buyurtma summasi (refund sotuvdan **ikkinchi marta ayirilmaydi**: bekor qilingan buyurtma sotuvdan o'zi chiqib ketgan).
5. Kunlik qatorlar = admin `CookOverview` (`GmvToday`, `Gmv7Days`, `Orders7Days`, `Orders30Days`) bir xil oshpaz uchun.

## Review Focus

1. **"Tushum" ikki marta ayirilishi.** Sotuvdan (GMV) refund ayirilsa, bekor qilingan buyurtma ikki marta ayirilgan bo'lardi. Refund faqat olingan pul hisobida ayriladi → jadval, 4-moslik.
2. **Toshkent chegarasi:** 19:00 UTC dagi to'lov ertasi kunga, yakshanba 23:59 va dushanba 00:00, oy almashuvi, yanvar/dekabr, kabisa fevrali → Task 1, 3.
3. **Admin bilan bir xil raqam** (view, `CookDay`): oshpaz va admin ikki xil "bugun" ko'rmasligi; view 5 daqiqagacha kechikadi → qaror 9.
4. **Ledger turlarini adashtirish:** `adjustment` pul emas; `order_charge` pul emas. Faqat `payment` va `refund` → Task 3, jadval.
5. **Izolyatsiya va maxfiylik:** boshqa oshpazning ma'lumoti va shaxsiy manzil hisobotga tushmasligi → Task 4, 5.
6. **Manfiy tushum kuni va bo'sh holat** UI'da to'g'ri chiqishi (nolga qirqilmaydi, yo'qolmaydi) → Task 7, 8.
7. **Bundle hajmi va 44 px / 360 px** → Task 8, 10.

## SPEC checklist

**Oshpaz paneli, 9-band "Hisobotlar" (12-qadam)**
- [ ] Kunlik, haftalik va oylik **tushum** (olingan pul, qaytarilgani ayirilgan) va **sotuv**; har bir davr qatorida ikkalasi
- [ ] Eng ko'p sotilgan taomlar (tanlangan davr bo'yicha, soni va summasi)
- [ ] Umumiy manzillar reytingi (buyurtmalar soni va summasi; shaxsiy manzillar bitta qatorda)
- [ ] To'lanmagan summa (mijozlar ro'yxati bilan bir xil formula; "Mijozlar va qarzlar"ga o'tish)

**Metrikalar ta'riflari**
- [ ] Raqamlar `v_cook_daily_stats` va SPEC formulalari bilan; admin dashboard bilan bir xil (testda)
- [ ] Sana: sotuv — menyu sanasi; to'lovlar — Toshkent kuni
- [ ] SPEC jadvaliga yangi qatorlar: Sotuv, Tushum, Qaytarilgan, To'lanmagan summa; hafta ta'rifi (dushanba–yakshanba)

**Bonuslar, to'lov va qarz hisobi**
- [ ] Tushumdan refund'lar ayiriladi (10-qadam SPEC eslatmasi)

**Landing**
- [ ] "Hisobotlar" kartasidan "Tez orada" belgisi olinadi (landing testi: sahifada "Tez orada" qolmaydi)

**Qabul mezonlari:** pastdagi "Qabul mezonlari → test" jadvali SPEC'ning "Qabul mezonlari" bo'limiga qo'shiladi.

**Boshqa qadamga qoldirilganlar (aniq belgilangan)**
- [ ] **14-qadam:** admin panelda oshpaz hisobotini ko'rish (oshpaz nomidan kirish bilan birga), admin CSV eksporti.
- [ ] **15-qadam (backlog):** o'tgan davr bilan solishtirish (% o'zgarish), mijoz bo'yicha hisobot, oshpazga haftalik hisobotni botda yuborish, oshpaz CSV eksporti, to'lov usuli bo'yicha taqsimot (naqd/karta), davr uchun unikal mijozlar (kunlik `unique_customers`ni qo'shib bo'lmaydi, davr bo'yicha alohida hisob kerak).
- [ ] **3-bosqich:** Click/Payme tushumi, online to'lovlar hisoboti.

## Qabul mezonlari → test (SPEC "Qabul mezonlari"ga qo'shiladi)

| Mezon | Test |
|---|---|
| Hafta dushanba–yakshanba, oy kalendar oyi, Toshkent chegarasi (19:00 UTC, yakshanba/dushanba, yanvar/dekabr, kabisa fevrali) | Domain: `ReportPeriodsTests` |
| Sotuv va buyurtmalar oshpaz hisobotida admin `CookOverview` bilan bir xil (bugun, 7, 30 kun) | `CookReportsAdminParityTests` |
| Tushum = qabul qilingan to'lov − qaytarilgan, yozuv Toshkent kuni bo'yicha; refund kuni manfiy bo'lishi mumkin | `CookReportsRevenueTests` |
| `adjustment` va `order_charge` tushumga kirmaydi | `…IgnoresChargesAndAdjustments` |
| Bekor qilingan to'langan buyurtma: sotuvdan chiqadi, refund tushumdan ayriladi, ikki marta ayirilmaydi | `…CancelledPaidOrder_SubtractedOnce` |
| Tasodifiy ketma-ketlikdan keyin: `Σ sotuv − Σ tushum = to'lanmagan (ledger qismi)`; manzillar yig'indisi = sotuv; taomlar `line_total` = `subtotal` | `DebtInvariantTests` kengaytmasi |
| To'lanmagan summa mijozlar ro'yxati va "Qarzim" yig'indisi bilan bir xil | `…UnpaidEqualsCustomersList` |
| Eng ko'p sotilgan taomlar: bekor qilingan buyurtma kirmaydi, soni bo'yicha, teng bo'lsa summa va nom bo'yicha barqaror | `CookReportsTopDishesTests` |
| Manzillar reytingi: shaxsiy manzillar bitta qatorda, nomi/uyi/mijoz ismi yo'q | `CookReportsAddressesTests` |
| Boshqa oshpazning ma'lumoti hisobotda yo'q; yangi route izolyatsiya probe'ida | `CookIsolationTests` (yangi probe) |
| Mijoz va admin tokeni `/api/cook/reports` ga 403, tokensiz 401 | mavjud rol meta testlari + yangi qator |
| Noto'g'ri `granularity`/`anchor` → 400, kelajak sanasi joriy davrga tushadi | `…Validation` |
| Mini App: hisobot ekrani 390 va 360 px da gorizontal aylanishsiz, kontrollar 44 px, uz va ru | `reports.test.tsx`, `tokens.test.ts`, `i18n.test.ts`, brauzerda qo'lda |
| Asosiy bundle < 250 KB, xarita < 300 KB | `bundle-size.mjs` (build) |
| Landing'da "Tez orada" qolmadi, "Hisobotlar" kartasi bor | Playwright `landing.spec.ts` |

## API shakli (taklif)

`GET /api/cook/reports?granularity=day|week|month&anchor=yyyy-MM-dd` (cook siyosati; `anchor` ixtiyoriy: shu sana tushgan davr tanlanadi, standart — bugun).

```
ReportResponse(
  Granularity, Today,                       // Today: Toshkent sanasi
  Buckets: [ReportBucket(Start, End, Orders, Sales, Received, Refunded, Net)],   // eskidan yangiga, bo'sh davrlar nol bilan: kun 14, hafta 8, oy 12
  Selected: ReportBucket,                   // anchor tushgan davr (oynada bo'lishi shart, aks holda 400)
  AverageCheck,                             // Selected.Sales / Selected.Orders, pastga
  Dishes: [ReportDish(DishId, Name, Qty, Total)],        // Selected davr, top 10
  Addresses: [ReportAddress(AddressId?, Name, Personal, Orders, Total)],  // Selected davr; shaxsiy bitta qator (AddressId null)
  Unpaid: ReportUnpaid(Total, LedgerDebt, OpenCredit, Customers))        // hozirgi holat
```

Hamma pul maydonlari `long`. Yangi migratsiya: faqat `ledger_entries (cook_id, created_at) WHERE type IN ('payment','refund')` indeksi (qo'shiladigan, orqaga mos).

## Vazifalar

### Task 1: Davr chegaralari (sof domen)
**Files:** `src/Domain/Analytics/ReportPeriods.cs`, `ReportGranularity.cs`, `tests/Domain.Tests/Analytics/ReportPeriodsTests.cs`
- [ ] Yiqiladigan testlar: `BucketOf(granularity, date)` — kun, hafta (dushanba boshi, yakshanba oxiri), oy; `Window(granularity, today)` — kun 14, hafta 8, oy 12, eskidan yangiga, oxirgisi joriy davr; yanvar/dekabr, kabisa fevrali, 31 va 30 kunlik oy; `Instants(bucket)` → `[00:00 Toshkent, keyingi 00:00)` UTC instantlari (19:00 UTC chegarasi); `AverageCheck(sales, orders)` — pastga, nol buyurtma.
- [ ] Kod.

### Task 2: Sotuv (view'dan) va admin bilan moslik
**Files:** `src/Infrastructure/Reports/CookReports.cs` (sotuv qismi), `tests/Infrastructure.Tests/Reports/CookReportsSalesTests.cs`
- [ ] Yiqiladigan testlar: kunlik qatorlar view qatorlariga teng, bo'sh kunlar nol; hafta/oy = kunlar yig'indisi; bekor qilingan buyurtma kirmaydi; ochiq menyu buyurtmasi kiradi (admin bilan bir xil); boshqa oshpaz qatori kirmaydi (tenant filtri).
- [ ] Kod (`CookDay`, `CookDailyStats` tenant filtri bilan).

### Task 3: Tushum (ledger'dan)
**Files:** `CookReports.cs` (tushum qismi), migratsiya `ReportIndexes`, `tests/Infrastructure.Tests/Reports/CookReportsRevenueTests.cs`, `SchemaExpectations.cs`
- [ ] Yiqiladigan testlar: faqat `payment` va `refund` hisoblanadi (`order_charge`, `adjustment` e'tiborsiz); `Received`, `Refunded`, `Net`; yozuv 19:00 UTC da → ertasi Toshkent kuni; yakshanba 23:59 / dushanba 00:00 hafta chegarasi; oy chegarasi; refund boshqa kunda → o'sha kun manfiy `Net`, hafta yig'indisi to'g'ri; bekor qilingan to'langan buyurtma: sotuv kamayadi, tushum refund bilan kamayadi, ikki marta ayirilmaydi; tahrir kamayishi (refund) va ko'payishi (to'lanmagan bo'lib qoladi, tushum o'zgarmaydi).
- [ ] Kod: `(CreatedAt, Amount, Type)` proeksiyasi, Toshkent kuni bo'yicha xotirada guruhlash (xom SQL yo'q), indeks migratsiyasi.

### Task 4: Taomlar, manzillar, to'lanmagan summa
**Files:** `CookReports.cs`, `tests/Infrastructure.Tests/Reports/CookReportsBreakdownTests.cs`
- [ ] Yiqiladigan testlar: top 10 taom soni bo'yicha, teng bo'lsa summa, so'ng nom bo'yicha (barqaror); arxivlangan taom ham chiqadi (joriy nomi bilan); bekor qilingan buyurtma qatori kirmaydi; manzillar: umumiy manzil nomi, shaxsiy manzillar bitta qator (nom/uy/mijoz ismi yo'q), `Σ = sotuv`; `Σ line_total = Σ subtotal`; to'lanmagan = `Σ CustomerDebt.Total` = mijozlar ro'yxati yig'indisi, ledger va ochiq nasiya qismlari alohida.
- [ ] Kod.

### Task 5: Endpoint, validatsiya, izolyatsiya
**Files:** `src/Api/Cooks/CookReportEndpoints.cs`, `Program.cs`, `tests/Api.Tests/Cooks/CookReportEndpointsTests.cs`, `tests/Api.Tests/Isolation/CookIsolationTests.cs`
- [ ] Yiqiladigan testlar: javob shakli; noto'g'ri `granularity`/`anchor` → 400; kelajak `anchor` → joriy davr; oynadan tashqari `anchor` → 400; mijoz tokeni, admin tokeni → 403, tokensiz → 401; `EveryCookEndpoint_HasAnIsolationProbe` yiqiladi (probe yo'q) → probe qo'shiladi: oshpaz A javobida B ning taom/manzil/mijoz nomlari yo'q; suspended/churned oshpaz o'qiy oladi (faqat o'qish).
- [ ] Kod: ingichka endpoint, `now` `TimeProvider`dan.

### Task 6: Admin bilan moslik va pul invarianti
**Files:** `tests/Api.Tests/Cooks/CookReportsAdminParityTests.cs`, `tests/Infrastructure.Tests/Orders/DebtInvariantTests.cs`
- [ ] Yiqiladigan testlar: bir oshpaz uchun hisobotdagi bugun/7/30 kun sotuvi va buyurtmalari `PlatformStats.CooksAsync` (`GmvToday`, `Gmv7Days`, `Orders7Days`, `Orders30Days`) bilan bir xil (view yangilangandan keyin); tasodifiy ketma-ketlikdan (to'lov, tahrir, bekor qilish) keyin 1–3-mosliklar (jadvaldagi). Ledger'ni ataylab buzish (mutatsiya tekshiruvi) testni yiqitishi qo'lda tasdiqlanadi.
- [ ] Kod (agar yiqilsa — tuzatish).

### Task 7: Mini App — API, tiplar, i18n, marshrut
**Files:** `web/miniapp/src/api/types.ts`, `cook/queries.ts`, `cook/routes.ts` (+`routes.test.ts`), `i18n/uz.ts`, `ru.ts`, `format.ts`
- [ ] Yiqiladigan testlar: `useReports(granularity, anchor)` va so'rov kaliti; `reports` marshruti `more` tabiga tegishli; uz/ru kalitlar paritet; `formatPeriod` (kun: "5-dekabr", hafta: "1–7-dekabr", oy: "dekabr 2026"; uz va ru); manfiy pul "−10 000 so'm".
- [ ] Kod.

### Task 8: Mini App — "Hisobotlar" ekrani
**Files:** `web/miniapp/src/cook/screens/ReportsScreen.tsx`, `ui/ui.tsx` (`Segmented`), `cook/CookApp.tsx` (lazy), `cook/screens/MoreScreen.tsx`, `cook/reports.test.tsx`, `ui/tokens.test.ts`
- [ ] Yiqiladigan testlar: "Ko'proq"da ikkinchi qator "Hisobotlar"; Kun/Hafta/Oy `Segmented` (44 px, `controlBox`); tanlangan davr kartalari (Sotuv, Tushum, Buyurtmalar, O'rtacha chek; "Qaytarilgan: X" faqat noldan katta bo'lsa); ustunli grafik (`aria-hidden`, ma'lumot ostidagi qatorlarda); davr qatorlari 44 px tugma, bosilsa `anchor` almashadi va ro'yxatlar yangilanadi; manfiy tushum to'g'ri; bo'sh holat (ma'lumot yo'q); "Taomlar", "Manzillar" bo'limlari; "To'lanmagan summa" kartasi → "Mijozlar va qarzlar" (`customers` marshruti); xato va yuklanish holati; "Raqamlar bir necha daqiqa kechikishi mumkin" izohi yo'q (qaror 9 bo'yicha yangilash), `tokens.test.ts` yangi ekranni aylanib o'tadi.
- [ ] Kod: faqat `tg-*` ranglari, grafik CSS ustunlar, yangi paket yo'q.

### Task 9: Landing
**Files:** `web/landing/src/components/Features.astro`, `web/landing/tests/landing.spec.ts`
- [ ] Yiqiladigan test: "Hisobotlar" kartasida "Tez orada" yo'q va sahifada umuman `Tez orada` qolmadi (hozir 1 ta). `SoonBadge` komponenti qoladi (keyingi "tez orada" uchun), lekin ishlatilmaydi.
- [ ] Kod: belgi olinadi. Karta matni ("Kunlik va oylik tushum, eng ko'p sotilgan taomlar, eng faol manzillar") haqiqatga mos qoladi.

### Task 10: Hujjatlar
**Files:** `docs/SPEC.md`, `CLAUDE.md`, `docs/HANDOFF.md`
- [ ] SPEC: "Hisobotlar" bandi aniqlanadi; "Metrikalar ta'riflari" jadvaliga Sotuv, Tushum, Qaytarilgan, To'lanmagan summa, hafta; landing eslatmasi; "Qabul mezonlari"ga yuqoridagi jadval; 12-qadam qarorlari. `CLAUDE.md`: hisobot bitta formuladan (`CookReports`), tushum = `payment + refund`, sotuvdan refund ayrilmaydi. `HANDOFF.md`: holat, 12-qadam qarorlari, keyingi qadam (13).

### Task 11: Yakuniy tekshiruv, screenshot'lar, PR
- [ ] To'liq Api, Infrastructure, Domain; Mini App test + build + `bundle-size`; landing build va test (`PUBLIC_PLATFORM_BOT_USERNAME` bilan); mustaqil review (faqat to'g'rilik, har topilma avval yiqiladigan test bilan); maxfiy kalit skani (karta faqat soxta `8600 0000 0000 0000`); demo ma'lumot bilan 2 screenshot (390 px) va 360 px tekshiruvi; push, PR, CI yashil. **Merge qilinmaydi.**

## Xavflar

- **GMV va tushumni adashtirish.** Eng katta xavf: oshpaz "tushum" deb sotuvni ko'rib, pul tushganini o'ylashi yoki aksincha. Shuning uchun ikkalasi yonma-yon, alohida nom bilan; refund faqat tushumda ayriladi.
- **View kechikishi (≤ 5 daqiqa).** Oshpaz buyurtma qo'shib, ochgan hisobotida eski raqamni ko'rishi mumkin; "Bugun" ekrani esa jonli. Yechim — qaror 9. Tushum, to'lanmagan summa, taomlar va manzillar jonli (view'dan emas).
- **Sotuv va tushum bir davrga mos kelmaydi.** Kechikib to'langan buyurtma sotuvni o'z kunida, tushumni to'lov kunida ko'rsatadi: bu to'g'ri, lekin ekranda qisqa izoh kerak ("Tushum — pul olingan kun bo'yicha").
- **Manfiy tushum kuni** (refund kuni to'lov bo'lmagan). Grafikda faqat sotuv ustunlari turadi, tushum matnda; manfiy son testda va UI'da tekshiriladi.
- **Eski ochiq nasiya.** "To'lanmagan summa" ochiq nasiya buyurtmalarini ham o'z ichiga oladi (menyu hali yopilmagan): mijozlar ro'yxati bilan bir xil, lekin tushum bilan ayirmasi faqat yopilgan menyular uchun nolga teng (3-moslik shuni aniq ayiradi).
- **Hajm.** Oy rejimida 12 oylik ledger yozuvlari xotirada guruhlanadi: pilot hajmida (oshpazga yuzlab yozuv) arzimas; indeks bor. 1000+ yozuv/oy bo'lsa SQL'ga o'tkaziladi (tenant filtri bilan).
- **Shaxsiy manzillar maxfiyligi.** Alohida shaxsiy manzil hisobotga tushsa, 9-qadam tamoyili buziladi: bitta qatorga yig'iladi, testda.
- **Mini App bundle.** Hozir 163.2 KB, chegara 250 KB; ekran lazy va kutubxonasiz, o'sish ~ i18n qatorlari. `bundle-size.mjs` build'da ushlaydi.
- **44 px va 360 px.** 14 ustun 360 px da 44 px'dan tor: ustunlar bosilmaydi, tanlash — 44 px qatorlar orqali; qatorlar bir satrga sig'ishi (so'm summalari uzun) brauzerda 360 px da tekshiriladi.
- **Suspended/churned oshpaz.** O'qishga ruxsat (faqat ko'rish), bloklanmaydi; aks holda oshpaz o'z tarixini yo'qotadi.

## Screenshot rejasi (2 ta, 390 px, demo ma'lumot bilan)

Demo seed (faqat `/workspace`'da): bir oshpaz, 3–4 hafta kunlik menyu va buyurtmalar, bir nechta mijoz (qarzdor va qarzsiz), bir to'lov, bitta refund (to'langan buyurtma bekor qilingan), umumiy manzillar va bitta shaxsiy manzil.
1. **Hisobotlar — Hafta rejimi:** kartalar (Sotuv, Tushum, "Qaytarilgan"), ustunli grafik, davr qatorlari.
2. **Hisobotlar — pastki qismi:** eng ko'p sotilgan taomlar, manzillar reytingi ("Shaxsiy manzillar" qatori bilan), to'lanmagan summa.

Qo'shimcha: 360 px da gorizontal aylanish va 44 px tekshiruvi (screenshotsiz). Saqlash joyi `/workspace/step12-screens/`.

## Qo'lda sinov (Sohib, Telegram, merge'dan oldin)

1. Oshpaz Mini App → "Ko'proq → Hisobotlar" ochiladi. Hali buyurtmasi yo'q oshpazda bo'sh holat chiroyli.
2. Bir necha kunlik menyu va buyurtma bering. Kun/Hafta/Oy rejimlarida "Sotuv" va "Buyurtmalar" admin panelda shu oshpaz kartasidagi bugungi/7 kunlik raqamlar bilan bir xil (admin raqamlari 5 daqiqagacha kechikadi).
3. Menyuni yoping, mijoz uchun to'lov kiriting (masalan, yarmini): "Tushum" shu summaga oshadi, "To'lanmagan" kamayadi, "Mijozlar va qarzlar"dagi jami bilan teng.
4. To'langan buyurtmani bekor qiling (yoki kamaytiring): "Sotuv" shu buyurtmaga kamayadi, "Qaytarilgan" ko'rinadi va "Tushum" refund summasiga kamayadi. Bir xil summa ikki marta ayirilmaganini hisoblab ko'ring.
5. Kechqurun 00:00 dan keyin (yoki soatni surib) kiritilgan to'lov ertasi kunga tushishini tekshiring.
6. Eng ko'p sotilgan taomlar soni sizning qo'lda sanog'ingiz bilan mos; bekor qilingan buyurtma kirmaydi.
7. Manzillar reytingida umumiy manzillar nomi bilan, shaxsiy manzillar bitta "Shaxsiy manzillar" qatorida (uy raqami yoki mijoz ismi yo'q).
8. Telefonda 390 va 360 px'ga yaqin ekranda gorizontal aylanish yo'q; uz va ru tilida matnlar sig'adi.
9. Landing'da "Hisobotlar" yonida "Tez orada" yo'q.

## Ochiq qarorlar (Sohib javobi kerak)

1. **"Tushum" nima?** SPEC'da "tushum" ham sotuv (admin GMV), ham olingan pul deb o'qilishi mumkin, refund ayirish qoidasi esa faqat olingan pulga to'g'ri keladi. **Tavsiya:** ikkita alohida raqam: **Sotuv** (buyurtmalar summasi, admin GMV bilan bir xil) va **Tushum** (olingan pul − qaytarilgan). *Sabab:* bittasini "tushum" deb atash oshpazni chalg'itadi, ikkalasi ham SPEC talabiga mos.
2. **Hafta ta'rifi.** **Tavsiya:** kalendar haftasi dushanba–yakshanba, joriy hafta to'liq emas (bugungacha); admin'ning "7 kun" hisobi alohida qoladi va test shu bilan kunlik qatorlar orqali tenglashtiriladi. *Sabab:* oshpazlar haftani dushanbadan sanaydi, ish kunlari ham shunday (`work_days`).
3. **Davr oynasi.** **Tavsiya:** Kun — oxirgi 14 kun, Hafta — oxirgi 8 hafta, Oy — oxirgi 12 oy; tanlangan davr bo'yicha taomlar va manzillar. *Sabab:* ekranga sig'adi, pilot uchun yetarli, eski tarix 15-qadam backlog'iga (solishtirish bilan).
4. **Taomlar va manzillar qaysi davr uchun.** **Tavsiya:** faqat tanlangan davr (qator bosilsa almashadi), standart — joriy davr; ro'yxat uzunligi taomlar 10, manzillar hammasi (shaxsiy bitta qator). *Sabab:* "bu hafta nima ko'p sotildi" eng foydali savol; butun oyna bo'yicha ro'yxat aralashib ketadi.
5. **Manzillar reytingi mezoni.** **Tavsiya:** buyurtmalar soni bo'yicha, teng bo'lsa summa bo'yicha; ikkala raqam ham ko'rsatiladi. *Sabab:* bonus chegaralari ham buyurtma soniga bog'liq, oshpaz shu raqamga o'rganib qolgan.
6. **Shaxsiy manzillar.** **Tavsiya:** reytingda bitta "Shaxsiy manzillar" qatori (soni va summasi), alohida manzil ko'rsatilmaydi. *Sabab:* 9-qadam maxfiylik tamoyili va yuqoridagi izolyatsiya; oshpazga foydasi kam.
7. **O'rtacha chek.** **Tavsiya:** ko'rsatilsin (`sotuv / buyurtmalar`, pastga) — SPEC metrikasi tayyor, qo'shimcha ish deyarli yo'q. Unikal mijozlar ko'rsatilmasin (davr bo'yicha alohida hisob kerak, 15-qadam). *Sabab:* birinchisi bepul, ikkinchisi kunlik qiymatlarni qo'shganda noto'g'ri chiqadi.
8. **Joylashuv.** **Tavsiya:** "Ko'proq"da ikkinchi qator (Mijozlar va qarzlar ostida), yangi tab yo'q va "Bugun"ga tile qo'shilmaydi. *Sabab:* tablar 5 tadan oshmasin (9-qadam qarori), hisobot kundalik emas.
9. **View kechikishi.** Sotuv (view) 5 daqiqagacha kechikadi, "Bugun" ekrani jonli. **Tavsiya:** hisobot ochilganda view'ni yangilash (`RefreshAsync`, jarayon bo'yicha 30 soniyadan ko'p bo'lmagan chastota bilan), shunda oshpaz hozirgina qo'shgan buyurtmasini ko'radi va admin bilan bir xil raqam chiqadi. *Sabab:* pilotda oshpaz hisobotni buyurtmadan keyin darrov ochadi va kechikishni xato deb o'ylaydi; oshpazlar o'nlab, yangilash arzon. (Muqobil: kechikish haqida izoh yozish, lekin foydalanuvchiga chalkash.)
10. **Manfiy tushum kuni.** **Tavsiya:** haqiqiy manfiy son ko'rsatilsin ("−10 000 so'm"), nolga qirqilmasin. *Sabab:* refund haqiqiy pul chiqimi, yashirilsa hisob mos kelmaydi.
11. **Eksport va bot hisoboti.** **Tavsiya:** bu qadamda yo'q (oshpaz CSV, haftalik hisobotni botda yuborish) — 15-qadam backlog'i. *Sabab:* SPEC bu qadamda talab qilmaydi; avval ekran pilotda ko'riladi.
12. **Landing karta matni.** **Tavsiya:** "Tez orada" belgisi olinadi, matn o'zgarmaydi ("Kunlik va oylik tushum, eng ko'p sotilgan taomlar, eng faol manzillar" — hammasi 12-qadamda bor). *Sabab:* matn haqiqatga mos, va'da oshmaydi.
