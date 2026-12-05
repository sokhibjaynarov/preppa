# 11-qadam: billing (tariflar, hisob-fakturalar, sinov va muddat tekshiruvlari) — amalga oshirish rejasi

> **Agent uchun:** vazifalar tartib bilan bajariladi, har birida avval yiqiladigan test, keyin kod (TDD). Checkbox (`- [ ]`) — kuzatish uchun. **Bu hujjat faqat reja: kod yo'q, egasi ochiq qarorlarni tasdiqlamaguncha boshlanmaydi.**

**Goal:** platforma oshpazlardan oylik to'lov oladi. Egasi admin panelda tariflarni (oylik narx, buyurtma uchun narx, sinov kunlari) yaratadi va oshpazga biriktiradi. Har oyning boshida har bir oshpaz uchun bitta hisob-faktura avtomatik yaratiladi va platforma boti orqali rekvizitlar bilan oshpazga yuboriladi. Kunlik tekshiruv: sinov tugashiga 3 kun qolganda eslatma, to'lov muddatidan 7 kun o'tsa `past_due`, 30 kun faolsiz bo'lsa `churned`. Egasi admin panelda hisob-fakturalarni ko'radi, "to'landi" deb belgilaydi, eslatma yuboradi, tushum hisobotini ko'radi; oshpaz kartasida "Billing" tabi bor. **Click/Payme (onlayn to'lov) bu qadamda yo'q — 3-bosqich.** Oshpazlar hozircha egasiga karta o'tkazmasi bilan to'laydi, egasi qo'lda "to'landi" deb belgilaydi.

**Architecture:**
- **Invoice — yagona pul yozuvi.** Alohida "billing ledger" yo'q: platforma-oshpaz hisobi `invoices` jadvali (har oy bitta qator, holati `pending → paid | cancelled`) + `audit_log`. Mijoz `ledger_entries` daftariga tegilmaydi (u mijoz-oshpaz hisobi). Summa `bigint` butun so'm.
- **Summa hisob-faktura yaratilgan paytda qotiriladi** va tarkibi bilan saqlanadi (`plan_id`, `monthly_price`, `per_order_price`, `order_count`): keyin tarif narxi o'zgarsa, eski hisob-faktura o'zgarmaydi va xabar/panelda tarkibini ko'rsatish mumkin. Summa formulasi bitta sof domen funksiyada (`InvoiceAmount`), job ham, panel ham shuni ishlatadi.
- **Idempotentlik:** `unique (cook_id, period_start)` (mavjud) + `INSERT … ON CONFLICT DO NOTHING`; xabar hisob-faktura qatori bilan bir tranzaksiyada outbox'ga qo'yiladi (faqat qator haqiqatan yaratilganda). GenerateInvoices ikki marta (yoki ikki instansda parallel) ishga tushsa ham dublikat va ikkinchi xabar yo'q.
- **Holat o'tishlari — compare-and-set:** `UPDATE cooks SET status=… WHERE id=… AND status=<eski>` + `audit_log` (`actor_type = system`) + outbox xabari bitta tranzaksiyada. Ikkinchi ishga tushishda qator topilmaydi → ikkinchi xabar ham, ikkinchi audit ham yo'q. "To'landi" ham shu usulda (mavjud: `status = pending` sharti bilan `ExecuteUpdate`).
- **Job'lar** mavjud `RecurringJobsRegistrar` (UTC cron), `AutomaticRetry(Attempts = 0)`, `DisableConcurrentExecution`; xabar dedup — `outbox_messages.alert_key` (chat bo'yicha unique, `PlatformAlerts.NotifyOwnersOnceAsync` namunasida). `now` parametr bilan (testda soat o'rnatiladi), `onlyCookIds` filtri (testlar bitta bazani bo'lishadi) — `NightlyOwnerReportJob`/`DebtRemindersJob` shakli.
- **Xabarlar faqat platforma boti orqali** (`PlatformAlerts.NotifyCookAsync`/`NotifyOwnersAsync`, `message_templates` uz+ru, migratsiyada seed). Oshpazga yetmasa (bot bloklangan, `can_message` o'chgan) — egasiga `OutboxFailureAlert`.

**Tech Stack:** .NET 10 / EF Core 10 + Npgsql, Hangfire, xUnit v3 (+ Testcontainers CI'da; bu boxda lokal Postgres usuli); admin: React 19 + Vite + Astryx + TanStack Query + vitest.

**Spec:** `docs/SPEC.md` — "Super-admin panel" (1 Dashboard: MRR, muddati o'tgan to'lov; 2 ro'yxat ustunlari; 3 oshpaz kartasi, "Billing" tabi; **5 Billing**), "Oshpaz holatlari" (trial/active/past_due/suspended/churned), "Owner-bot" (darhol ogohlantirishlar: sinov 3 kundan keyin tugaydi, hisob-faktura muddati o'tdi), "Rollar va ruxsatlar" ("Billing, bloklash, xabarnoma" — faqat owner), "Background job'lar" (GenerateInvoices, TrialAndDueChecks), "Ma'lumotlar modeli" (`plans`, `invoices`, `cooks.*`, `settings`, `alert_throttles`, `audit_log`), "Metrikalar ta'riflari" (MRR, platforma jami faqat trial/active/past_due), "Qabul mezonlari", "Qurish tartibi" 11-band; `docs/BOSHLASH-2.md` 11-qadam; `CLAUDE.md` (Conventions, Working style); `docs/HANDOFF.md`.

**Branch:** `step-11-billing`, `master`dan (`b41fcbd`, PR #11 merge'idan keyin).

## Muhit holati (2026-12-05)

- Branch `step-11-billing` yaratildi, `master` yangi (`b41fcbd`). `dotnet build` — 0 xato.
- **Docker yo'q.** Lokal Postgres (port 55432) ishlayapti (PostgreSQL 18.4), `runtest.sh` tekshirildi: Domain (81 test) va bitta Infrastructure sinfi o'tdi. Qolgan sinflar kod yozish bosqichida ishga tushiriladi. Lokal usul faqat lokal (`localpg-*.patch` commit qilinmaydi), yakuniy yashil — faqat CI'dan keyin.
- **Allaqachon bor (8-qadamdan):** `plans`, `invoices` jadvallari (`unique (cook_id, period_start)`, `amount >= 0`, `period_end > period_start`), `Plan`/`Invoice`/`InvoiceStatus` (`Pending`, `Paid`, `Cancelled`), `PaymentMethod` (cash, card, click, payme), `POST /api/admin/invoices/{id}/mark-paid` (owner, compare-and-set, audit), `GET /api/admin/plans` (faqat o'qish), `PUT /api/admin/cooks/{id}` (status, tarif), `POST …/extend-trial`, `CookMetrics.Mrr`, dashboard'dagi "muddati o'tgan to'lov" (`pending` va `due_at < now`), ro'yxatdagi "platformaga qarz" (`PlatformStats`), `/trials` va "sinovi 3 kunda tugaydi" (`TrialEndingDays = 3`), `cook_suspended` (menyu chiqarishni bloklaydi), `PlatformAlerts`, `BotOutbox` (`alert_key`).
- **Yo'q:** tariflarni yaratish/tahrirlash, `plans` seed (hech qanday narx bazada yo'q), hisob-faktura yaratish, ro'yxat/hisobot endpoint'lari, job'lar, oshpazga hisob-faktura xabari, platforma to'lov rekvizitlari saqlanadigan joy, "Billing" ekranlari. Ro'yxatdan o'tganda oshpazga tarif biriktirilmaydi (`PlanId = null`), sinov muddati `settings.trial_days` (standart 14).

## Global Constraints

- **Pul:** `bigint`/`long`, butun so'm, kasr yo'q; `decimal`/`double` yo'q. Summa maydonlari `>= 0` CHECK bilan (mavjud), yangi ustunlar ham.
- **Mijoz krediti yo'q (egasi qarori 2026-12-05):** bu qoida mijoz daftari uchun, lekin billingda ham o'sha tamoyil: hisob-faktura **faqat to'liq summaga** to'lanadi (qisman va ortiqcha to'lov, oldindan to'lov, oshpaz hisobida "kredit" yo'q). Mijoz `ledger_entries`iga hech narsa yozilmaydi va undan o'qilmaydi.
- **Bitta tranzaksiya:** hisob-faktura qatori + outbox xabari; holat o'tishi + audit + xabar; "to'landi" + oshpaz holati (trial/past_due → active) + audit + xabar.
- **Idempotentlik:** hisob-faktura — `(cook_id, period_start)`; "to'landi" va bekor qilish — `status = pending` sharti; holat o'tishlari — eski holat sharti; xabarlar — `alert_key`.
- **Vaqt:** barcha sana va davr chegaralari Asia/Tashkent (+05:00, DST yo'q) bo'yicha, `TashkentTime` yordamchisi orqali; serverning mahalliy vaqtiga tayanilmaydi. Cron UTC'da. Oy chegarasi testlari 19:00 UTC (= Toshkent 00:00) atrofida.
- **Server tomonidan tekshirish:** summa, davr, oshpaz holati, rol — faqat serverda; panel faqat ko'rsatadi. Mijoz/oshpaz tokeni bilan `/api/admin/*` — rad.
- **Ruxsat:** billing endpoint'lari (o'qish ham, yozish ham) faqat `Policies.Owner`; support billingni ko'rmaydi (Tab yashirin, API 403). Mavjud ro'yxat ustunlari (tarif, sinov tugashi, platformaga qarz) o'zgarmaydi.
- **Hech qachon avtomatik `suspended` yo'q** va job `suspended`/`churned` oshpazga tegmaydi (faqat `trial/active/past_due` o'tishlari).
- **Izolyatsiya:** yangi `/api/cook/*` route yo'q (oshpaz billingni faqat bot orqali oladi) — bo'lsa, `CookIsolationTests`da probe. Admin yangi route'lari `RoleAuthorizationTests` jadvaliga (owner 200, support 403, cook/mijoz 401/403, tokensiz 401).
- **Matnlar:** bot xabarlari `message_templates` (uz, ru; migratsiyada seed); loglarga summa, ism, karta yozilmaydi (faqat id); har yangi xato kodi `ErrorCodeTranslationsTests` talabi bilan uz+ru, admin i18n'da ham ikkala til (`uz.ts`, `ru.ts`).
- **Sirlar:** platforma rekviziti (karta) faqat `settings` jadvalida, egasi panelda kiritadi; kod, test, seed, log va chatga haqiqiy karta raqami yozilmaydi (testlarda soxta `8600 0000 0000 0000`). Maxfiy kalitlar faqat `.env`da.
- **UI:** admin — faqat Astryx komponentlari (`Table`, `TabList`, `Dialog`, `Form` va h.k.), o'zimizning o'lcham/rang yozmaymiz. Mini App'ga bu qadamda tegilmaydi (qaror 15); tegilsa — `ui/tokens.ts` tizimi (`controlBox`, `rowGap`, `fieldGap`), 390 va 360 px, `tokens.test.ts`.
- Har commit oldidan: `dotnet build` (ogohlantirishlar xato), tegishli `dotnet test`, `npm --prefix web/admin run lint && npm --prefix web/admin test`.

## Pul tamoyillari — qanday ta'minlanadi

| Tamoyil | Qanday | Test |
|---|---|---|
| Butun so'm, `bigint` | `Invoice.Amount`, `Plan.*Price` — `long`; `InvoiceAmount.Of(monthly, perOrder, orders)` `checked` arifmetika (toshib ketsa — xato, jim noto'g'ri summa emas) | Domain: chegara qiymatlar, `long` toshishi |
| Bitta formula | `amount = monthly_price + per_order_price × order_count`; hisob-faktura, panel tarkibi va (MRR'dan tashqari, u 30 kunlik hisob — SPEC) bitta funksiyadan | Domain; panel javobi `Amount == Monthly + PerOrder×Count` |
| Bitta tranzaksiya | generator, `mark-paid`, holat o'tishi — `BeginTransactionAsync` ichida qator + audit + outbox | Infratuzilma: o'rtada xato → hech narsa yozilmaydi |
| Dublikat yo'q | `unique (cook_id, period_start)` + `ON CONFLICT DO NOTHING`; parallel generator — bitta qator, bitta xabar | Ikki marta, parallel ikki marta |
| Takroriy "to'landi" | `WHERE status = 'pending'` (mavjud) → ikkinchisi 409, bitta audit, bitta xabar | Mavjud test + yangilari (holat o'tishi bilan) |
| Kredit yo'q | summa `Amount`dan farq qilsa (qisman/ortiqcha) — so'rovda summa umuman yo'q (to'liq `Amount`), mijoz ledgeri o'zgarmaydi | Test: "to'landi" mijoz `ledger_entries`ni o'zgartirmaydi; so'rovda `amount` maydoni e'tiborsiz/rad |
| Davr = Toshkent oyi | `BillingPeriod.Previous(now)` → `[oyning 1-si, keyingi oyning 1-si)` Toshkent sanasi bilan; buyurtma soni menyu sanasi bo'yicha | Domain: 31 dekabr 19:00 UTC (= 1 yanvar Toshkent) chegarasi |
| Tarkib o'zgarmaydi | yaratilgandan keyin tarif narxi o'zgarsa yoki buyurtma bekor qilinsa, hisob-faktura o'zgarmaydi | Test |
| Server tekshiruvi | rol, holat, summa serverda; `due_at`, `period_*` mijozdan olinmaydi | RoleAuthorizationTests, validatsiya testlari |

## Review Focus

1. **Dublikat hisob-faktura va dublikat xabar** (ikki instans, job qayta ishga tushishi, qo'lda ishga tushirish) → Task 4.
2. **Oy chegarasi Toshkent vaqtida** (UTC'da hali oldingi kun) va "1-sanada bo'lmagan ishga tushish" (ushlab olish: faqat oldingi oy, eski oylar emas) → Task 2, 4.
3. **Birinchi tarif biriktirilganda ommaviy ortga qarab hisob-faktura chiqmasligi** (faqat oldingi oy; sinov tugamagan oy hisoblanmaydi) → Task 2, 4.
4. **Holat o'tishlari poygasi:** job va egasining qo'lda o'zgartirishi (`PUT /api/admin/cooks/{id}`), "to'landi" bilan `past_due` job'i — compare-and-set; egasi qo'yagan `suspended` va `churned` hech qachon yozilib ketmaydi → Task 6, 7.
5. **Xabar ikki marta ketmasligi va yo'qolmasligi:** `alert_key` har bir hodisa uchun (hisob-faktura id + hafta, sinov tugash sanasi) → Task 5, 7.
6. **Rol:** support billing ma'lumotini hech qaerdan (shu jumladan oshpaz kartasi javobidan) olmasligi → Task 10.

## SPEC checklist

**Super-admin panel, 5-band "Billing" (11-qadam)**
- [ ] Tariflar: nomi, oylik narx, buyurtma uchun narx, sinov kunlari; yaratish va tahrirlash (faqat owner); faolsizlantirish (o'chirish emas)
- [ ] Hisob-faktura har oyning 1-sanasida avtomatik yaratiladi (har oshpaz uchun bitta, `unique (cook_id, period_start)`)
- [ ] Hisob-fakturalar ro'yxati (holat, davr, oshpaz bo'yicha filtr) va "to'landi" belgisi: naqd / karta / Click / Payme (usul yozib qo'yiladi; Click/Payme faqat belgi, onlayn to'lov emas)
- [ ] Eslatma yuborish tugmasi (oshpazga, platforma boti orqali)
- [ ] Tushum hisoboti: oylik tushum, kutilayotgan summa, qarzdorlik (muddati o'tgan)

**Super-admin panel, 1-band Dashboard va 2-band ro'yxat (mavjud, 11-qadamda tekshiriladi)**
- [ ] MRR kartasi (mavjud formula: active + past_due, oylik narx + buyurtma narxi × oxirgi 30 kun buyurtmalari) — hisob-faktura yaratilgach ham o'zgarmasligi testda
- [ ] "Muddati o'tgan to'lov" = `pending` va `due_at` o'tgan (mavjud) — yangi hisob-fakturalar bilan ishlashi testda
- [ ] Ro'yxat ustunlari: tarif, sinov tugashi, platformaga qarz (mavjud) — `pending` hisob-fakturalar yig'indisi

**Super-admin panel, 3-band oshpaz kartasi**
- [ ] "Billing" tabi: tarif, holat, sinov tugashi, platformaga qarz, shu oshpazning hisob-fakturalari, "to'landi" va eslatma (support ko'rmaydi)
- [ ] "Umumiy"dagi tarif biriktirish va "sinovni uzaytirish" (mavjud) o'zgarishsiz ishlaydi

**Oshpaz holatlari (SPEC jadvali)**
- [ ] `trial → active`: birinchi to'lovdan keyin (to'landi belgisi bilan avtomatik)
- [ ] `active/trial → past_due`: hisob-faktura muddatidan 7 kun o'tsa; oshpaz ishlayveradi; oshpazga va owner'ga eslatma
- [ ] `past_due → active`: barcha muddati o'tgan hisob-faktura to'langach (SPEC aytmagan: ochiq qaror 6)
- [ ] `suspended`: faqat owner qo'lda (mavjud, 8-qadam); yangi menyu 409 `cook_suspended` — job hech qachon qo'ymaydi, testda
- [ ] `churned`: 30 kun faolsizlikdan keyin avtomatik, yoki owner qo'lda
- [ ] Platforma jami faqat trial/active/past_due (mavjud `WorkingStatuses`) — `churned` o'tishidan keyin jami kamayishi testda

**Owner-bot (darhol ogohlantirishlar)**
- [ ] "Sinov 3 kundan keyin tugaydi" — oshpazga, bir marta (SPEC: "kuniga bir marta" — ochiq qaror 12)
- [ ] "Hisob-faktura muddati o'tdi" — oshpazga va owner'ga, bir marta, keyin haftada bir
- [ ] `/trials` buyrug'i (mavjud)

**Background job'lar**
- [ ] GenerateInvoices: har oyning 1-sanasida 03:00 (Toshkent); `unique (cook_id, period_start)`; ikki marta ishga tushsa dublikat yo'q
- [ ] TrialAndDueChecks: har kuni 09:00 (Toshkent); har bir o'tish bir marta

**Ma'lumotlar modeli:** `plans`, `invoices`, `cooks.status/trial_ends_at/plan_id`, `settings`, `audit_log` — mavjud; yangi: `invoices`ga tarkib ustunlari (ochiq qaror 3), `settings` kalitlari `platform_payment_details`, `invoice_due_days`.

**Qabul mezonlari:** "GenerateInvoices ikki marta ishga tushsa, dublikat hisob-faktura yaratilmaydi."

**Boshqa qadamga qoldirilganlar (aniq belgilangan)**
- [ ] **14-qadam:** admin "Sozlamalar" sahifasi (standart sinov kunlari, to'lov muddati UI'si), admin panelning telefon moslashuvi. 11-qadamda `invoice_due_days` va `platform_payment_details` "Billing" sahifasida; 14-qadam ularni Sozlamalarga ko'chirmaydi, o'sha formani qayta ishlatadi. Oshpaz kartasining "Billing" tabi **11-qadamda** quriladi, 14-qadamda qayta qurilmaydi.
- [ ] **3-bosqich:** Click/Payme onlayn to'lov, avtomatik "to'landi", to'lov havolasi, qaytarish.
- [ ] Qisman to'lov, oldindan to'lov, hisob-faktura qaytarish (refund), soliq/NDS hisob-fakturasi — SPEC'da yo'q, qilinmaydi.
- [ ] Oshpazning Mini App'ida hisob-faktura ekrani — SPEC'da yo'q (BOSHLASH-2: bot orqali) (qaror 15).

## Qabul mezonlari → test

| Mezon | Test |
|---|---|
| GenerateInvoices ikki marta → dublikat yo'q | `GenerateInvoicesTests.RunTwice_OneInvoicePerCookAndPeriod` (+ parallel ikki instans, bitta xabar) |
| Faqat oldingi oy; eski oylar uchun to'ldirilmaydi | `…Catchup_OnlyPreviousMonth` |
| Sinov oy boshigacha tugamagan oshpazga hisob-faktura yo'q | `…TrialStillRunning_Skipped` |
| Tarifsiz, `suspended`, `churned` oshpazga yo'q; summa 0 bo'lsa yo'q | `…NotBillable_Skipped` |
| Summa = oylik + buyurtma narxi × buyurtma soni; bekor qilingan va yopilmagan menyu hisoblanmaydi | `InvoiceAmountTests`, `…CountsOnlyDeliveredOrders` |
| Toshkent oyi chegarasi | `BillingPeriodTests` (19:00 UTC) |
| "To'landi": pending → paid, trial → active; past_due → active (qolgan muddati o'tganlar bo'lmasa) | `MarkPaidTests` |
| "To'landi" ikki marta → 409; poyga → bitta g'olib | mavjud + yangi |
| Sinov eslatmasi: bir marta, sinov uzaytirilsa yangi eslatma | `TrialAndDueChecksTests.TrialReminder_*` |
| `past_due` faqat 7 kundan keyin, bir marta; oshpaz menyu chiqara oladi | `…PastDue_*` |
| `churned` 30 kun faolsizlikdan keyin, bir marta; `suspended` ga tegmaydi | `…Churn_*` |
| Muddati o'tdi xabari: bir marta, keyin haftada bir; oshpazga va owner'ga | `…OverdueAlert_*` |
| Support billing endpoint'lariga 403, kartada billing maydonlari yo'q | `RoleAuthorizationTests`, `AdminPanelTests` |
| Dashboard MRR/qarz yangi hisob-fakturalar bilan to'g'ri | `AdminPanelTests` kengaytmasi |
| Tarif CRUD: faqat owner, validatsiya, faolsiz tarif biriktirilmaydi | `PlanEndpointsTests` |
| Xato kodlari uz+ru | `ErrorCodeTranslationsTests`, admin i18n testi |

## Ma'lumotlar modeli va migratsiya (`20261205xxxxxx_Billing`, bitta migratsiya)

- `invoices` ustunlari qo'shiladi: `plan_id bigint NULL → plans`, `monthly_price bigint NOT NULL DEFAULT 0`, `per_order_price bigint NOT NULL DEFAULT 0`, `order_count bigint NOT NULL DEFAULT 0` (hammasi `>= 0` CHECK). Mavjud qatorlar (agar bor bo'lsa) buzilmaydi.
- CHECK'lar: `status = 'paid'` ⇔ `paid_at` va `method` bor (`ck_invoices_paid_consistent`); `pending/cancelled` uchun ikkalasi NULL. Indeks `(status, due_at)` (muddati o'tganlar, ro'yxat), `(cook_id, period_start desc)` mavjud unique bilan qoplanadi.
- `plans`: unique `lower(name)` (nomi takrorlanmasin); `name` uzunlik CHECK.
- `settings` (migratsiyada seed yo'q, kod standart qiymat bilan o'qiydi): `invoice_due_days` (butun son, standart ochiq qaror 5), `platform_payment_details` (JSON `{card_number, card_holder}` — `cooks.payment_details` shakli bilan bir xil, qiymat egasi panelda kiritadi).
- `message_templates` seed (uz+ru, `cook_id NULL`): `bot.invoice_issued`, `bot.invoice_reminder`, `bot.invoice_paid`, `bot.invoice_overdue`, `bot.trial_ending`, `bot.cook_past_due`, `owner.invoice_overdue`, `owner.cook_past_due`, `owner.cook_churned`, `owner.trial_ended`, `owner.invoice_undelivered`, `owner.cooks_without_plan`. Matnda summa "35 000 so'm" ko'rinishida (`DebtMessages` formati), karta qatori `platform_payment_details`dan, bo'lmasa "rekvizitlar egasi bilan aniqlashtiriladi" o'rniga support kontakti (`SupportContact`).
- Yangi `audit_log` amallari: `plan.create`, `plan.update`, `invoice.generate` (system), `invoice.mark_paid` (mavjud), `invoice.cancel`, `invoice.remind`, `cook.status_auto` (system; before/after), `settings.platform_payment_details`.
- Yangi jadval **yo'q**: eslatma dedup `outbox_messages.alert_key` orqali (mavjud unique indeks).

## Vazifalar

### Task 1: Domen va migratsiya
**Files:** `src/Domain/Finance/Invoice.cs`, `InvoiceConfiguration.cs`, `PlanConfiguration.cs`, migratsiya, model snapshot, `tests/Infrastructure.Tests/Migrations/BillingMigrationTests.cs`, `SchemaExpectations.cs`, `ConstraintTests.cs`
- [ ] Yiqiladigan migratsiya/constraint testlari: yangi ustunlar va CHECK'lar bor; `paid` qator `paid_at`/`method`siz rad etiladi, `pending` qator `paid_at` bilan rad etiladi; manfiy summa rad; `plans` nomi (katta-kichik harfsiz) takrorlanmaydi; seed matnlar uz va ru'da to'liq (har kalit ikkala tilda); eski sxemadagi `invoices` qatori migratsiyadan keyin saqlanadi.
- [ ] Kod: domen, EF konfiguratsiya, migratsiya (`dotnet ef migrations add Billing`), snapshot.

### Task 2: Sof domen qoidalar (bazasiz)
**Files:** `src/Domain/Finance/BillingPeriod.cs`, `InvoiceAmount.cs`, `BillingRules.cs`, `tests/Domain.Tests/Finance/*`
- [ ] Yiqiladigan testlar: `BillingPeriod.Previous(now)` — Toshkent oyi, yanvar/dekabr o'tishi, kabisa yili fevral, 19:00 UTC chegarasi; `InvoiceAmount.Of` — oddiy, nol buyurtma, katta qiymat (`checked` toshishi), manfiy kirish rad; `IsBillable(cook, plan, period)` — tarif bor, holat `trial/active/past_due`, sinov sanasi (Toshkent) davr boshidan oldin tugagan, `suspended/churned/tarifsiz` — yo'q; `DueAt(createdAt, days)`; `PastDueFrom(dueAt)` = `due_at + 7 kun`; `ChurnedAfter` = 30 kun; oxirgi faollik = `max(last_active_at, oxirgi menyu e'loni, created_at)`; ogohlantirish kaliti `OverdueKey(invoiceId, now)` — birinchi marta (`n=0`) muddat o'tgan kuni, keyin har 7 kunda (`n = ⌊kunlar/7⌋`); `TrialKey(cookId, trialEndsAt)` — sinov tugash sanasi (Toshkent) bilan.
- [ ] Kod: faqat sof funksiyalar, `TimeProvider`/`DateTimeOffset` parametr bilan. Mavjud `CookMetrics`ga (MRR, `TrialDaysLeft`) tegilmaydi.

### Task 3: Tarif API (owner)
**Files:** `src/Api/Admin/PlanEndpoints.cs`, `AdminCookEndpoints.cs` (`GET plans` shu faylga ko'chiriladi, javob o'zgarmaydi), `Program.cs`/DI, `tests/Api.Tests/Admin/PlanEndpointsTests.cs`
- [ ] Yiqiladigan testlar: `POST /api/admin/plans`, `PUT /api/admin/plans/{id}` — faqat owner (support 403); validatsiya (bo'sh/uzun nom, takroriy nom, manfiy narx, sinov kunlari 0–90, ochiq qaror 13 chegaralari, butun son, 64-bit toshish); faolsizlantirish (`active=false`) mavjud oshpazlarni buzmaydi, lekin yangi biriktirish (`PUT cooks/{id}` `planId`) faolsiz tarifga 400; narx o'zgarishi mavjud hisob-fakturalarga ta'sir qilmaydi; har amalga `audit_log`; o'chirish endpoint'i yo'q; `GET plans` support uchun ham ishlaydi (ro'yxat filtri uchun mavjud).
- [ ] Kod: endpoint'lar, `audit_log` (`plan.create/update` before/after), uz+ru xato kodlari.

### Task 4: `InvoiceGenerator` va GenerateInvoices job
**Files:** `src/Api/Billing/InvoiceGenerator.cs`, `GenerateInvoicesJob.cs`, `src/Api/Deadlines/Jobs.cs` (registrar), `tests/Api.Tests/Billing/GenerateInvoicesTests.cs`
- [ ] Yiqiladigan testlar: tarifli `active` oshpaz uchun oldingi oyga bitta hisob-faktura (`period_start/end`, `amount`, tarkib, `due_at = yaratilgan payt + invoice_due_days` — Toshkent), ikkinchi ishga tushish — dublikat va ikkinchi xabar yo'q (**qabul mezoni**); ikki parallel instans — bitta qator, bitta xabar; buyurtma soni: bekor qilinmagan, menyu `open/closed/delivered`, menyu sanasi davrda (stats qoidasi), boshqa oshpaz buyurtmalari kirmaydi; eski oylar uchun to'ldirilmaydi; 1-sanadan keyingi kunlarda ham (job tushib qolgan bo'lsa) oldingi oy yaratiladi; sinovi oy boshidan keyin tugagan oshpaz o'tkaziladi; tarifsiz/`suspended`/`churned`/summa 0 — o'tkaziladi; `invoice.generate` audit (actor `system`); tarifsiz oshpazlar bo'lsa owner'ga bitta xabar (`alert_key` = oy); oshpazga xabar outbox'da, rekvizitlar bilan; rekvizit sozlanmagan bo'lsa ham xabar ketadi (support kontakti bilan) va owner'ga bir marta ogohlantirish; o'rtada xato — hech qanday qator/xabar qolmaydi; bitta oshpazda xato qolganlarni to'xtatmaydi.
- [ ] Kod: `InvoiceGenerator.RunAsync(now, onlyCookIds)`, `INSERT … ON CONFLICT (cook_id, period_start) DO NOTHING` (qaytgan qatorga qarab xabar), cron `0 22 * * *` UTC (= 03:00 Toshkent, **har kuni**; oy 1-sanasi sharti ichkarida emas — ushlab olish va idempotentlik shuni talab qiladi), `[AutomaticRetry(Attempts = 0)]`, `[DisableConcurrentExecution]`; `HangfireGlobalState` kollektsiyasi.

### Task 5: Platforma rekvizitlari va oshpazga xabarlar
**Files:** `src/Api/Billing/BillingMessages.cs`, `PaymentDetailsEndpoints.cs`, `tests/Api.Tests/Billing/BillingMessagesTests.cs`
- [ ] Yiqiladigan testlar: `GET/PUT /api/admin/billing/payment-details` (faqat owner; karta raqami 16 raqam, egasi ismi uzunligi; to'liq karta raqami API javobida — faqat owner'ga, auditda **niqoblangan** `8600 **** 0000`); `bot.invoice_issued` uz va ru (oshpazning tilida), tarkibi (davr, summa, buyurtma soni, muddat, karta); log'da karta/summa yo'q; oshpazga yuborib bo'lmasa (`can_message=false`, 403) owner'ga `owner.invoice_undelivered` (`OutboxFailureAlert`).
- [ ] Kod: `BillingMessages` (matn yig'ish, `DebtMessages` formati: "35 000"), endpoint, audit.

### Task 6: Hisob-fakturalar API: ro'yxat, to'landi, bekor qilish, eslatma
**Files:** `src/Api/Admin/InvoiceEndpoints.cs`, `src/Api/Billing/InvoicePayments.cs`, `tests/Api.Tests/Billing/InvoiceEndpointsTests.cs`, `RoleAuthorizationTests.cs`
- [ ] Yiqiladigan testlar:
  - `GET /api/admin/invoices?status=&period=&cookId=&page=` — owner; saralash (muddati o'tganlar birinchi), sahifalash, javobda oshpaz nomi, davr, summa, tarkib, `overdue` bayrog'i (`pending` va `due_at < now`), `paidAt`, `method`; support 403.
  - `mark-paid` (mavjud): usul talab qilinadi (mavjud), **summa so'rovda yo'q**; `trial → active`; `past_due → active` faqat boshqa muddati o'tgan `pending` qolmasa; `suspended/churned` o'zgarmaydi; oshpazga `bot.invoice_paid`; holat o'zgarishi va xabar bitta tranzaksiyada; ikki marta/parallel → bitta g'olib, bitta audit, bitta xabar; mijoz `ledger_entries` o'zgarmaydi; bekor qilingan hisob-faktura 409.
  - `POST /api/admin/invoices/{id}/cancel` (owner; `pending → cancelled`, sabab matni, audit) — xato yaratilgan hisob-faktura uchun; `paid`ni bekor qilib bo'lmaydi (409).
  - `POST /api/admin/invoices/{id}/remind` — faqat `pending`; oshpazga `bot.invoice_reminder`; bir kunda bir hisob-faktura uchun bitta (`alert_key = invoice-remind:<id>:<Toshkent sana>`, takror → 200 `already_sent` yoki 409 — qaror 12), audit.
- [ ] Kod: endpoint'lar, `InvoicePayments` servisi (to'landi + holat o'tishi), compare-and-set; uz+ru xato kodlari.

### Task 7: TrialAndDueChecks job
**Files:** `src/Api/Billing/TrialAndDueChecksJob.cs`, `Jobs.cs`, `tests/Api.Tests/Billing/TrialAndDueChecksTests.cs`
- [ ] Yiqiladigan testlar (soat o'rnatiladi, har biri ikki marta ishga tushiriladi):
  - **Sinov eslatmasi:** `trial` va sinov tugashiga ≤ 3 kun (≥ 0) → oshpazga `bot.trial_ending` bir marta (kalit — sinov tugash sanasi); uzaytirilgan sinov yangi sana → yana bir marta; 4 kun qolganda yo'q; `active` oshpazga yo'q.
  - **Sinov tugadi:** `trial` va sinov sanasi o'tgan → owner'ga bir marta `owner.trial_ended`; holat o'zgarmaydi, oshpaz bloklanmaydi (qaror 8).
  - **`past_due`:** `trial/active` va `pending` hisob-faktura `due_at + 7 kun` o'tgan → `past_due` (compare-and-set), `cook.status_auto` audit, oshpazga `bot.cook_past_due` va owner'ga `owner.cook_past_due` bir marta; 6 kun 23 soatda yo'q; `suspended/churned` ga tegmaydi; `past_due` oshpaz menyu chiqara oladi (409 emas).
  - **`churned`:** `trial/active/past_due` va oxirgi faollik ≥ 30 kun → `churned`, audit, owner'ga `owner.cook_churned` bir marta; 29 kun — yo'q; `suspended` ga tegmaydi; yangi ro'yxatdan o'tgan (faollik `created_at`dan) o'tkaziladi; churned bo'lgach platforma jami (`WorkingStatuses`) kamayadi.
  - **Muddati o'tdi xabari:** muddat o'tgan kuni oshpazga (`bot.invoice_overdue`) va owner'ga (`owner.invoice_overdue`) bir marta, keyin har 7 kunda; to'langan/bekor qilingan hisob-faktura uchun to'xtaydi.
  - Egasi qo'lda holatni job'dan oldin o'zgartirgan bo'lsa (masalan `suspended`) — job yozib yubormaydi (CAS).
  - Bitta oshpazdagi xato qolganlarni to'xtatmaydi.
- [ ] Kod: `TrialAndDueChecksJob.RunOnceAsync(now, onlyCookIds)`, cron `0 4 * * *` UTC (= 09:00 Toshkent), `[AutomaticRetry(Attempts = 0)]`, `[DisableConcurrentExecution]`, `HangfireGlobalState`.

### Task 8: Tushum hisoboti va Dashboard mosligi
**Files:** `src/Api/Admin/BillingReportEndpoints.cs`, `PlatformStats.cs` (faqat o'qish tekshiruvi), `tests/Api.Tests/Billing/BillingReportTests.cs`, `AdminPanelTests.cs`
- [ ] Yiqiladigan testlar: `GET /api/admin/billing/report?months=12` (owner): oylar bo'yicha **tushum** (`paid` hisob-fakturalar `paid_at` Toshkent oyiga qarab), **kutilayotgan** (`pending`, muddati o'tmagan), **qarzdorlik** (`pending`, `due_at < now`), oshpaz bo'yicha qarzdorlar ro'yxati; bekor qilingan hisobga kirmaydi; summalar oddiy yig'indi bilan teng; Dashboard `OverdueAmount` va hisobot qarzdorligi bir xil son; MRR formulasi o'zgarmagan (mavjud testlar yashil); support 403.
- [ ] Kod: bitta SQL, `PlatformStats` bilan bir xil "muddati o'tgan" ta'rifi (umumiy yordamchi, ikki joyda ikkita formula bo'lmasin).

### Task 9: Isolation va rol meta testlari
**Files:** `tests/Api.Tests/Auth/RoleAuthorizationTests.cs`, `tests/Api.Tests/Isolation/*`
- [ ] Yiqiladigan testlar: har yangi `/api/admin/*` billing route uchun jadval (owner 200/2xx, support 403, tokensiz 401, oshpaz va mijoz tokeni rad); meta test — `Policies.Owner`siz billing route'i yiqiladi (route manifestini endpoint data'dan o'qish); oshpaz kartasi (`GET cooks/{id}`) javobi support uchun billing tarkibini (hisob-fakturalar, rekvizit) bermaydi; boshqa oshpazning hisob-fakturasi ID bilan boshqa oshpaz tokeniga (`/api/cook/*`) hech qaerda chiqmaydi (yangi cook route yo'q — test shuni qotiradi); `invoices` `ICookOwned` tenant filtri qamrovi testi (mavjud) yashil.
- [ ] Kod: kerak bo'lsa route'larga `Policies.Owner`; ruxsat jadvali.

### Task 10: Admin web — API, tiplar, i18n
**Files:** `web/admin/src/api/billing.ts`, `types.ts`, `queryKeys.ts`, `i18n/uz.ts`, `ru.ts`, `labels.ts`, testlar
- [ ] Yiqiladigan testlar: tiplar va so'rovlar (plans, invoices, report, payment-details); `uz.ts` va `ru.ts` kalitlari bir xil to'plamda (mavjud i18n testi); xato kodlari tarjimasi; mutatsiyadan keyin `plans`, `invoices`, `cooks`, `dashboard` so'rovlari yangilanadi; summa formati "35 000 so'm"; hisob-faktura va oshpaz holati yorliqlari (`pending/paid/cancelled`, `past_due`).
- [ ] Kod: `useInvoices`, `usePlans`, `useBillingReport`, mutatsiyalar; "Billing" menyu bandi faqat owner'ga (`auth` roli).

### Task 11: Admin web — "Billing" sahifasi
**Files:** `web/admin/src/pages/billing/*` (`BillingPage`, `PlansTab`, `InvoicesTab`, `ReportTab`, `PaymentDetailsForm`), `routing`, `shell` (menyu), testlar
- [ ] Yiqiladigan testlar: owner menyuda "Billing" ko'radi, support ko'rmaydi va `/billing` ga kirsa 403 ekrani; **Tariflar** — jadval, yaratish/tahrirlash dialogi (validatsiya xatolari), faolsizlantirish; **Hisob-fakturalar** — jadval (oshpaz, davr, summa va tarkibi, holat, muddat, "muddati o'tgan" belgisi), holat/davr filtri, "To'landi" dialogi (usul tanlash: naqd/karta/Click/Payme), "Eslatma", "Bekor qilish" (tasdiqlash bilan); **Tushum** — oylik tushum, kutilayotgan, qarzdorlik, qarzdorlar ro'yxati; **To'lov rekvizitlari** formasi (karta, egasi); bo'sh holat ("Hisob-faktura yo'q"), yuklanish, xato; ikki marta bosish tugmani o'chiradi (409 holati yaxshi ko'rsatiladi).
- [ ] Kod: Astryx `TabList`, `Table`, `Dialog`; sahifa kodi 14-qadamdagi Sozlamalar uchun qayta ishlatiladigan forma komponenti bilan.

### Task 12: Admin web — oshpaz kartasining "Billing" tabi
**Files:** `web/admin/src/pages/cook/BillingTab.tsx`, `CookPage.tsx` (`TABS`), `CookPage.test.tsx`, `api/cooks.ts`
- [ ] Yiqiladigan testlar: tab faqat owner'ga ko'rinadi (support: tab yo'q, `?tab=billing` → "umumiy"ga qaytadi); mazmun: tarif, holat, sinov tugashi, platformaga qarz va muddati o'tgan qismi, shu oshpazning hisob-fakturalari (to'landi/eslatma/bekor, Task 11 bilan bir xil dialog komponentlari), "to'landi"dan keyin holat va qarz yangilanadi; hisob-faktura yo'q holati.
- [ ] Kod: `GET /api/admin/invoices?cookId=` qayta ishlatiladi (yangi endpoint yo'q).

### Task 13: Hujjatlar
**Files:** `docs/SPEC.md`, `CLAUDE.md`, `docs/HANDOFF.md`, `web/landing` (faqat tekshiruv)
- [ ] SPEC: qabul qilingan qarorlar (davr, summa formulasi, muddat, `past_due` qaytishi, churned ta'rifi, rekvizit joyi) aniq yoziladi; `CLAUDE.md`: job'lar (`generate-invoices`, `trial-and-due-checks`), admin "Billing" va yangi sozlama kalitlari; HANDOFF: 11-qadam holati, qarorlar, ochiq masalalar.
- [ ] Landing: kod o'zgarmaydi; narx berilgach `PUBLIC_PRICE_MONTHLY` egasi tomonidan to'ldiriladi (bu reja kodi uni o'zgartirmaydi); landing build + Playwright mavjud testlari yashil (narx bilan va narxsiz).

### Task 14: Yakuniy tekshiruv, screenshot'lar, PR
- [ ] `dotnet build`, to'liq `dotnet test` (lokal usul), `npm --prefix web/admin run lint|test|build`, Mini App tegilmagani uchun `npm --prefix web/miniapp test` va `build` (limitlar), landing build + Playwright; natijalar PR tavsifiga.
- [ ] Lokal demo ma'lumot (faqat `/workspace` ichida, repoga kirmaydi): tarif, bir nechta oshpaz (har xil holat), o'tgan oy buyurtmalari, rekvizit soxta qiymat bilan; job qo'lda Hangfire dashboard'dan ishga tushiriladi.
- [ ] **2 ta screenshot** (talab bo'yicha, ortiqcha emas): 1) admin "Billing" → "Hisob-fakturalar" (pending, muddati o'tgan va to'langan qatorlar, filtr); 2) oshpaz kartasi → "Billing" tabi (tarif, holat, qarz, hisob-fakturalar). Brauzer 1280 px; qo'shimcha: 390 va 768 px da gorizontal siljish yo'qligi tekshiriladi (faqat tekshiruv, screenshot emas).
- [ ] Mustaqil review (har topilma yiqiladigan test bilan tasdiqlanadi), PR (`step-11-billing` → `master`), CI yashil, Sohibning qo'lda sinovi, merge faqat uning buyrug'i bilan.

## Xavflar

- **Narx yo'q.** Bazada hech qanday tarif/narx yo'q va SPEC summa bermaydi. Sohib tarif narxlarini panelda o'zi kiritadi (kodga narx yozilmaydi); `PUBLIC_PRICE_MONTHLY` ham uning ishi. Narxsiz hisob-faktura yaratilmaydi (tarifsiz oshpaz o'tkaziladi), jim 0 so'm hisob-faktura chiqmaydi.
- **Noto'g'ri hisob-faktura haqiqiy oshpazga ketishi** (xato tarif, noto'g'ri davr): xabar darhol ketadi. Himoya: tarifni biriktirgunga qadar hisob-faktura yo'q; faqat oldingi oy; summa tarkibi bilan xabarda; "bekor qilish" owner'da. Ishga tushirishdan oldin demo bilan tekshiriladi, production'da birinchi marta owner kuzatadi (qo'lda sinov ro'yxati).
- **Sinov tugagandan keyin bepul oraliq:** SPEC hisob-fakturani oy boshida deydi, sinov oy o'rtasida tugasa, keyingi oy boshigacha to'lov yo'q (qaror 4). Egasi xabar oladi (`owner.trial_ended`) va xohlasa qo'lda holat/sinovni boshqaradi.
- **Soat va oy chegarasi:** server UTC'da, Toshkent 5 soat oldinda; oy bo'yicha xatolar eng ko'p shu yerda. Domain testlari 19:00 UTC chegarasi, job har kuni ishlaydi (tushib qolish zararsiz).
- **Hangfire job'lari testlari:** `HangfireGlobalState` kollektsiyasi (10-qadamdagi flaky tuzatish), aks holda `ObjectDisposedException`.
- **Egasi qo'lda va job poygasi:** panel `PUT cooks/{id}` butun holatni yozadi (hozir CAS yo'q). Job CAS bilan yozadi; egasining PUT'i keyin yozsa u g'olib — bu to'g'ri (egasi so'nggi so'z). Aksincha poygada job egasining `suspended`ini ezmasligi testda.
- **Yopilgan menyudagi keyingi tahrirlar** (10-qadam) buyurtma sonini o'zgartiradi: hisob-faktura yaratilgan paytdagi son qotiriladi, keyingi bekor qilishlar uni o'zgartirmaydi (qaror 3, tarkib saqlanadi).
- **Hisob-faktura xabari yetmasligi:** oshpaz botni bloklagan bo'lsa — owner'ga ogohlantirish; hisob-faktura panelda baribir bor, owner qo'lda aloqa qiladi.
- **Rekvizit va PII:** karta raqami faqat `settings`da va faqat owner API'sida; auditda niqoblangan; loglarda yo'q.
- **Hajm:** `invoices` oyiga oshpaz soniga teng qator — kichik; ro'yxat sahifalanadi, indeks bor.
- **`past_due` va `churned` bir vaqtda:** bitta kunda ikkala shart bajarilsa tartib: avval `past_due`, so'ng `churned` (ikki o'tish ham yoziladi, har biri bir marta) — testda qotiriladi.
- **Admin panel:** Astryx komponentlari bilan yangi jadval/dialoglar; `web/admin` bundle hajmi tekshiriladi (Billing sahifasi `lazy`, Recharts chunk'i qayta ishlatiladi).

## Qo'lda sinov (Sohib, Telegram, merge'dan oldin)

1. Admin panelda (owner) "Billing" → tarif yarating (o'zingiz belgilagan narx bilan), "To'lov rekvizitlari"ni kiriting; support hisobi bilan kirsangiz "Billing" ko'rinmasligini tekshiring.
2. Test oshpazga tarifni biriktiring (oshpaz kartasi → "Umumiy"). Demo skript bilan (men beraman) uning sinovi o'tgan oy boshidan oldin tugagan va o'tgan oy 2–3 buyurtmasi bor holatga keltiriladi.
3. Hangfire dashboard'dan GenerateInvoices'ni ishga tushiring → oshpaz platforma botidan hisob-faktura xabarini oladi (summa, davr, muddat, karta); ikkinchi marta ishga tushirsangiz yangi xabar kelmaydi, panelda bitta qator.
4. Panelda "Eslatma" → oshpazga eslatma keladi; bir kunda ikkinchi marta bosilsa yangisi ketmaydi.
5. "To'landi" (karta) → oshpaz "to'lov qabul qilindi" xabarini oladi, holati `trial → active`; tugmani ikkinchi marta bosganda xato matni chiroyli.
6. Muddatni demo skript bilan o'tkazing → TrialAndDueChecks'ni ishga tushiring: "muddati o'tdi" xabari oshpazga va sizga bir marta; 7 kundan keyin holat `past_due`, oshpaz menyu chiqara oladi; "to'landi" → yana `active`.
7. Sinov tugashiga 3 kun qolgan oshpazga eslatma keladi (bir marta); `suspended` qo'yilgan oshpazga job tegmaydi.
8. Dashboard: MRR, muddati o'tgan to'lov, "Tushum" hisoboti raqamlari qo'lda hisobingiz bilan mos.

## Ochiq qarorlar (Sohib javobi kerak)

1. **Narxlar va tariflar.** SPEC va bazada narx yo'q; kod hech narx o'ylab topmaydi. **Tavsiya:** siz tarifni (nomi, oylik narx, buyurtma narxi, sinov kunlari) admin panelda qadam tugagach o'zingiz kiritasiz, landing'dagi `PUBLIC_PRICE_MONTHLY`ni ham siz to'ldirasiz. *Sabab:* narx — biznes qarori, kodga yozilsa yashirin noto'g'ri raqam chiqadi.
2. **Hisob-faktura davri.** Oldingi kalendar oy uchun, har oyning 1-sanasida (03:00 Toshkent) yaratiladi (buyurtma narxi o'tgan buyurtmalarga bog'liq bo'lgani uchun "keyin to'lash" modeli). Job har kuni ishlaydi va tushib qolgan bo'lsa faqat oldingi oyni to'ldiradi. **Tavsiya:** shunday. *Sabab:* oy boshidan oldindan to'lov buyurtma narxini hisoblab bo'lmaydi; kunlik job tushib qolishdan himoya qiladi.
3. **Summa formulasi va tarkib.** `oylik narx + buyurtma narxi × buyurtma soni`; hisoblanadigan buyurtmalar: bekor qilinmagan, menyu `open/closed/delivered`, menyu sanasi o'sha oyda (stats ko'rinishi bilan bir xil qoida). Summa va tarkib (`plan_id`, narxlar, soni) hisob-faktura yaratilganda `invoices`ga qotiriladi (yangi 4 ustun). **Tavsiya:** shunday. *Sabab:* keyin tarif/buyurtma o'zgarsa ham eski hisob-faktura tushuntiriladigan va o'zgarmas bo'ladi.
4. **Birinchi oy va sinov.** Sinov oy boshidan oldin tugagan oshpazdan boshlab to'liq oy uchun hisob-faktura; sinov tugagan oy (qisman oy) bepul, proratsiya yo'q. `trial → active` birinchi hisob-faktura to'langanda. **Tavsiya:** shunday. *Sabab:* eng sodda, oshpazga adolatli, qo'lda hisoblash kerak emas; bepul oraliq xavfi egasi `owner.trial_ended` xabari bilan nazorat qiladi.
5. **To'lov muddati** (`settings.invoice_due_days`): SPEC standart qiymat bermagan. **Tavsiya:** hisob-faktura yaratilgandan 7 kun. *Sabab:* `past_due` (muddatdan +7 kun) bilan birga jami 14 kun to'lash vaqti — oshpaz uchun yetarli, qarz uzoq cho'zilmaydi. Panelda o'zgartiriladi.
6. **`past_due` dan qaytish.** Barcha muddati o'tgan hisob-faktura to'langanda avtomatik `active` (SPEC aytmagan). **Tavsiya:** avtomatik. *Sabab:* aks holda oshpaz to'lab ham "kechikkan" bo'lib qoladi va egasi qo'lda tuzatishi kerak; `suspended/churned` o'zgarmaydi.
7. **`churned` ta'rifi.** "Faolsiz" = oxirgi faollik (`max(last_active_at, oxirgi menyu e'loni, ro'yxatdan o'tgan payt)`) 30 kundan oldin; `trial/active/past_due` holatlari uchun; oshpaz qaytib kelsa avtomatik qaytarilmaydi, egasi qo'lda tuzatadi. **Tavsiya:** shunday. *Sabab:* SPEC "30 kun faolsiz"ni boshqacha aniqlamagan, "Oxirgi faollik" metrikasi panelda allaqachon bor; avtomatik qaytarish — SPEC'da yo'q holatlar zanjiri.
8. **Sinov tugagandan keyin.** Holat o'zgarmaydi (bloklanmaydi), egasiga bir marta "sinov tugadi" xabari. **Tavsiya:** shunday. *Sabab:* SPEC bloklashni faqat egasiga beradi; xabar bilan e'tibordan chetda qolmaydi.
9. **Tarifsiz oshpaz.** Ro'yxatdan o'tganda tarif biriktirilmaydi (hozir shunday); GenerateInvoices tarifsizni o'tkazadi va egasiga oyiga bir marta ro'yxat yuboradi; "standart tarif" sozlamasi yo'q. **Tavsiya:** shunday. *Sabab:* tarif yo'q — narx yo'q; avtomatik biriktirish noto'g'ri narxni jim qo'llaydi.
10. **Platforma to'lov rekvizitlari** (`settings.platform_payment_details`, `{card_number, card_holder}`): "Billing" sahifasida owner kiritadi, hisob-faktura xabariga qo'shiladi. Karta raqami kodda yo'q, auditda niqoblangan. **Tavsiya:** shunday. *Sabab:* oshpaz kartasi (`cooks.payment_details`) bilan bir xil shakl; Sozlamalar sahifasi 14-qadamda, shuning uchun hozir shu yerda.
11. **"To'landi" va bekor qilish.** Faqat to'liq summa (qisman, ortiqcha, oldindan to'lov va kredit yo'q — mijoz kreditiga qarshi qaror bilan bir xil); to'langan hisob-faktura qaytarilmaydi; xato yaratilgan `pending` hisob-fakturani owner bekor qila oladi (sabab bilan); qo'lda hisob-faktura yaratish yo'q. **Tavsiya:** shunday. *Sabab:* "bekor qilish" ham, "to'landi" ham bitta tranzaksiya va auditda; qo'lda yaratish ikkinchi haqiqat manbaiga yo'l ochadi.
12. **Eslatma qoidalari.** Sinov eslatmasi: sinov tugash sanasiga bir marta (SPEC jadvali "kuniga bir marta" deydi, lekin "har bir o'tish bir marta" — ikkalasini birlashtirib: kuniga ko'pi bilan bir marta, bir sana uchun bir marta). Muddati o'tdi: birinchi marta muddat o'tgan kuni, keyin haftada bir, to'languncha. Qo'lda eslatma: bir hisob-faktura uchun kuniga bitta (takror — 409 `reminder_already_sent`). **Tavsiya:** shunday. *Sabab:* spam bo'lmaydi, kalitlar `alert_key` orqali takrorlanmaydi.
13. **Tarif validatsiya chegaralari** (faqat xato kiritishdan himoya): oylik narx ≤ 10 000 000, buyurtma narxi ≤ 100 000, sinov 0–90 kun (uzaytirish chegarasi 90 bilan bir xil). **Tavsiya:** shunday, o'zgartirish bir konstantada. *Sabab:* bitta qo'shimcha nol urib yuborilsa, noto'g'ri hisob-faktura ketmaydi; haqiqiy narxingiz shu chegaradan yuqori bo'lsa ayting.
14. **Summa 0.** Hisob-faktura summasi 0 bo'lsa qator yaratilmaydi. **Tavsiya:** shunday. *Sabab:* 0 so'mlik "to'lanmagan" hisob-faktura `past_due`ga olib kelardi.
15. **Oshpaz tomoni.** Oshpaz billingni faqat platforma boti xabarlari orqali oladi, Mini App'da hisob-faktura ekrani va yangi `/api/cook/*` route yo'q (Mini App Sozlamalardagi mavjud "Obuna" qatori o'zgarishsiz). **Tavsiya:** shunday. *Sabab:* SPEC va BOSHLASH-2 shuni aytadi; onlayn to'lov ekrani 3-bosqich.
16. **Support va billing.** Support billingni umuman ko'rmaydi ("Billing" tabi va sahifa yo'q, API 403); ro'yxatdagi mavjud ustunlar (tarif, sinov tugashi, platformaga qarz) support'ga ham ko'rinaveradi (SPEC 2-band, 8-qadamda tasdiqlangan). **Tavsiya:** shunday. *Sabab:* SPEC ruxsat jadvali: "Billing, bloklash, xabarnoma — faqat owner"; ro'yxat ustunlari SPEC'da rol cheklovisiz.
