# Nasiyani olib tashlash (A variant) — reja

Egasining qarori (2026-12-07): "hech kim qarzga ishlamaydi". Nasiya (qarzga sotish) va unga bog'liq hamma narsa olib tashlanadi. Hisob daftari (`ledger_entries`) qoladi: u endi faqat "to'lanmagan" summani hisoblaydi (naqd pul hali olinmagan, karta o'tkazmasi hali tasdiqlanmagan, pul qaytarish). Hech bir oshpazda nasiya yoqilmagan (egasi).

Branch: `remove-credit` (`master`dan), PR `master`ga.

## Qarorlar (tavsiyalar, egasi tasdiqlaydi)

1. **To'lov usullari faqat naqd va karta.** `OrderPaymentMethod.Credit` olib tashlanadi. Migratsiya bazada qolgan `credit` buyurtmalarni `cash` qiladi (test ma'lumoti; nasiya hech kimda yoqilmagan, shuning uchun bunday qator bo'lmasligi kerak).
2. **Olib tashlanadigan ustunlar:** `cooks.credit_allowed`, `cooks.credit_block`, `cook_customers.credit_limit`, `orders.credit_alert_sent_at`, `cooks.debt_reminders_enabled`, `cook_customers.debt_reminders_enabled`. `debt_notices` jadvali olib tashlanadi.
3. **Haftalik qarz eslatmasi (DebtReminders) olib tashlanadi**: job, Hangfire'dagi recurring yozuv (start'da `RemoveIfExists`), `DebtReminderSchedule`, Sozlamalardagi kalit, mijoz profilidagi kalit, mijoz kartasidagi "Haftalik eslatmani o'chirgan" belgisi.
4. **Hisob-kitob xabari ham olib tashlanadi**: `GET/POST /api/cook/customers/{id}/statement`, `DebtMessages`, "Botda yuborish" / "Matnni nusxalash". Impersonation'ning taqiqlangan ro'yxatidan ham chiqadi.
5. **Nasiya limiti olib tashlanadi**: `PATCH /api/cook/customers/{id}` (faqat limitni yozardi), limit tekshiruvi, `credit_limit_exceeded` / `credit_not_allowed` / `credit_limit_invalid` kodlari, oshpazga keladigan "limitdan oshdi" xabari, `PlacedOrderResponse.CreditLimitExceeded`.
6. **Bot matnlari:** `cook.credit_limit_exceeded`, `bot.debt.card`, `bot.debt.more`, `bot.debt.order_line`, `bot.debt_reminder`, `bot.debt_statement` qatorlari migratsiyada o'chiriladi (oshpaz tahrirlagan matn bo'lsa ham). `DefaultTemplates`dan ham olib tashlanadi. Platforma salomlashuvi: "bonus va qarzlar o'zi hisoblanadi" → "bonus va to'lovlar o'zi hisoblanadi" (ru: "бонусы и оплаты"). Bu `TemplateTextChanges` orqali qilinadi: egasi tahrirlagan matn o'zgarmaydi.
7. **Formula:** `CustomerDebt` = `max(0, −ledger)` ("ochiq nasiya" qismi yo'qoladi). Ichki nomlar (`CustomerDebt`, `ledger_entries`, `/api/cook/customers/{id}/debt`, `payment_exceeds_debt`, `/api/customer/balance`) **o'zgarmaydi**, shunda o'zgarish kichik bo'ladi. Faqat foydalanuvchi ko'radigan so'zlar almashadi. Tashqarida doim "to'lanmagan" ishlatiladi.
8. **Mini App matnlari (uz/ru):**
   - Oshpaz: "Mijozlar va qarzlar" → "Mijozlar"; "Faqat qarzdorlar" → "To'lanmaganlar"; "Jami qarz" → "To'lanmagan"; "Qarzi yo'q" → "Hammasi to'langan"; "Ochiq nasiya" bloki olib tashlanadi; tahrirdagi "summa farqi mijoz qarziga yoziladi" → "…to'lanmagan summaga qo'shiladi"; "Qarzga farq" → "Farq"; hisobotdagi qator → "Mijozlar".
   - Mijoz: "Qarzim" → "To'lanmagan"; "Qarzingiz: X" → "To'lanmagan: X so'm"; "Qarzni to'lash: karta raqamini nusxalash" → "To'lash: karta raqamini nusxalash"; savatda "Nasiya" usuli olib tashlanadi.
   - Xato matni `payment_exceeds_debt`: "To'lov to'lanmagan summadan ko'p".
9. **Admin:** `orderMethod.credit` yorlig'i va API nomi xaritasidan `Credit` chiqadi. "Platformaga qarz", "Qarzdorlik" va "Qarzdor oshpazlar" oshpazning platformaga to'lovi haqida (billing), ular **qoladi**.
10. **Landing (uz/ru):** "qarz daftari" → "to'lovlar daftari" ma'nosida qayta yoziladi. "naqd, karta yoki nasiya" → "naqd yoki karta". Narx bloki: "Qarz daftari va eslatmalar" → "To'lovlar hisobi". Skrinshotdagi "qarz daftari" ekrani matni ham tekshiriladi. OG rasmlari qayta yaratiladi, agar ularda shu so'z bo'lsa.
11. **SPEC va CLAUDE.md:** nasiya, limit, haftalik eslatma va hisob-kitob xabari bandlari olib tashlanadi yoki "to'lanmagan" ma'nosida qayta yoziladi. Tegishli "Qabul mezonlari" ham shunday. "Qurish tartibi"ga yangi qator: "Nasiyani olib tashlash (2026-12-07)". HANDOFF yangilanadi.

12. **Kuryerga berilgan naqd mijoz uchun "to'landi"** (egasi, 2026-12-08): kuryer naqd summani kiritishi bilan (`payments` pending) mijoz ekranida u to'langan hisoblanadi. Mijozning "To'lanmagan" summasi = `CustomerDebt.Total − Σ shu mijozning pending kuryer to'lovlari`; buyurtma mijozga `paidStatus = paid` bo'lib ko'rinadi, agar pending summa uning qoldig'ini (`total − Σ payment+refund`) to'liq qoplasa. Oshpaz tomonida hech narsa o'zgarmaydi: ledger'ga faqat oshpaz tasdig'i yozadi, oshpaz "Kuryerdan kutilmoqda"ni ko'radi. Oshpaz rad etsa, buyurtma mijozda yana to'lanmagan. Ledger, `CustomerDebt` (oshpaz), hisobot va kuryer solishtirmasi formulasi o'zgarmaydi.

## API shartnomasi (o'zgarishlar)

- `paymentMethod`: faqat `cash` | `card`; `credit` → 400 (JSON enum o'qilmaydi).
- `GET /api/customer/me` → `cook`: `creditAllowed`, `debtRemindersEnabled` yo'q.
- `PATCH /api/customer/profile`: `debtRemindersEnabled` yo'q.
- `GET /api/customer/balance` → `{ debt, card }`. `debt` — mijozga ko'rinadigan to'lanmagan summa (kuryer pending'i chegirilgan).
- `GET /api/customer/orders*`: `paidStatus` mijoz nuqtai nazaridan (12-qaror).
- `CustomerPlacedOrderResponse` → `{ order }` (`creditLimitExceeded` yo'q); cookdagi `PlacedOrderResponse` → `{ order, refunded }`.
- `GET /api/cook/customers` qatori: `debt, ledgerBalance` qoladi; `openCreditOrders`, `creditLimit` yo'q. `CookCustomerResponse`: `debtRemindersEnabled` yo'q.
- `GET /api/cook/customers/{id}/debt`: `debtRemindersEnabled`, `creditLimit`, `openCreditOrders`, `openOrders` yo'q.
- O'chiriladi: `PATCH /api/cook/customers/{id}`, `GET|POST /api/cook/customers/{id}/statement`.
- `GET/PUT /api/cook/settings`: `creditAllowed`, `creditBlock`, `debtRemindersEnabled` yo'q.
- `GET /api/cook/reports` → `unpaid`: `openCredit` yo'q.
- Admin buyurtmalar: `paymentMethod` `cash` | `card`.

## Tegadigan SPEC bandlari va qabul mezonlari (checklist)

- [ ] SPEC 5 (maqsad), 13–14 (rollar jadvali): "qarz" → "to'lov / to'lanmagan".
- [ ] SPEC "Mijoz" 3 (savat: to'lov usuli naqd yoki karta), 5 ("To'lanmagan" + "To'lash"), 6 (profildan haftalik eslatma kaliti olib tashlanadi), bot xabarlari ro'yxatidan haftalik eslatma olib tashlanadi.
- [ ] SPEC "Oshpaz paneli" 8 ("Mijozlar": ro'yxat, to'lanmagan summa, umumiy summa bilan to'lov, shaxsiy manzillar, to'lovlar; limit, hisob-kitob va eslatma belgisi yo'q), 9 (hisobot qatori), 10 (Sozlamalar: nasiya va eslatma yo'q).
- [ ] SPEC "Kuryer": "Karta va nasiya kirmaydi" → "Karta kirmaydi".
- [ ] SPEC "Bonuslar, to'lov va qarz hisobi" → "Bonuslar, to'lov va to'lanmagan summa": "Qarz (balans)" bo'limi formula `max(0, −ledger)` bilan qayta yoziladi; limit va haftalik eslatma bandlari olib tashlanadi.
- [ ] SPEC "Oshpazga bildirishnomalar" va bot jadvallari: "nasiya limitidan oshgan mijoz" olib tashlanadi.
- [ ] SPEC ma'lumotlar modeli: `cooks`, `cook_customers`, `orders` ustunlari, `debt_notices` qatori, `ledger_entries` izohi.
- [ ] SPEC joblar jadvali: DebtReminders qatori olib tashlanadi.
- [ ] SPEC impersonation: taqiqlanganlar ro'yxatidan hisob-kitob xabari chiqadi; "nasiya limiti" audit eslatmasi.
- [ ] Qabul mezonlari: "…nasiya limiti…" (oshpaz boti, 2026-12-07) → olib tashlanadi; "ro'yxat, karta, limit, Qarzim bir xil summa" → "ro'yxat, karta, mijozning 'To'lanmagan'i va hisobot bir xil summa (`max(0, −ledger)`)"; DebtReminders mezoni va hisob-kitob xabari mezoni olib tashlanadi; "Mijozlar va qarzlar 390/360 px" → "Mijozlar"; 16-qadamdagi "naqd/nasiya buyurtmaga" → "naqd buyurtmaga".
- [ ] Yangi mezon: bazada `credit` usuli yo'q; API `paymentMethod: "credit"`ni 400 bilan rad etadi; Mini App savatida va oshpazning buyurtma formasida faqat naqd va karta bor.
- [ ] Yangi mezon: Mini App uz/ru i18n'da (admin billing kalitlaridan tashqari) "qarz", "nasiya", "долг", "в долг" so'zlari yo'q (`noOfficeWord.test.ts` kabi test) va `message_templates`da ham yo'q (`MessageTemplateWordingTests`ga qo'shiladi).

## Ishlar

1. **Domain va baza**: enum, entity xossalari, `DebtNotice`, `DebtReminderSchedule` olib tashlanadi. Bitta migratsiya `RemoveCredit` (ustunlar, `debt_notices`, `credit` → `cash`, shablon qatorlarini o'chirish, salomlashuv matni `TemplateTextChanges` orqali). `v_cook_daily_stats` bu ustunlarni o'qimaydi (tekshiriladi). `DefaultTemplates` `export-templates.cs` bilan qayta yaratiladi.
2. **Infrastructure**: `CustomerDebt` (bitta qism), `OrderService` (credit tekshiruvlari va `CreditAlertSentAt`), `CookReports` (`OpenCredit` maydoni), `CourierReconciliation` (izohlar).
3. **API**: `Debts/` (job, `DebtMessages`), statement va limit route'lari, `Jobs.cs`, `CookSettingsEndpoints`, `CustomerProfileEndpoints` (`creditAllowed`, `debtRemindersEnabled`), `CookReadEndpoints`, `CookOrderEndpoints`, `AdminOrderEndpoints`, `TenantEndpointExtensions` (impersonation ro'yxati), `CookMessenger` izohi.
4. **Testlar**: `DebtRemindersTests`, `DebtStatementTests`, `DebtReminderScheduleTests` o'chiriladi. Credit'ga oid holatlar `OrderServiceTests`, `CustomerOrderTests`, `CustomerDebtTests`, `CustomerDebtEndpointsTests`, `DebtInvariantTests`, `CookIsolationTests` va `CustomerIsolationTests` probe'lari, `ImpersonationTests` va `ImpersonationReadOnlyTests` ro'yxatlari, `SchemaExpectations`, `AdminEnumMappingTests`dan olib tashlanadi yoki yangilanadi. Yangi mezonlar uchun testlar yoziladi.
5. **Mini App**: `CartScreen`, `OrderFormScreen` (usul tanlovi), `SettingsScreen`, `CustomersScreen`, `CustomerDebtScreen` (limit, statement, ochiq nasiya), `ProfileScreen`, `HistoryScreen`/`OrderScreen`, tiplar, i18n uz/ru, testlar va fixture'lar.
6. **Admin**: tip, i18n, `OrdersPage.test.tsx`.
7. **Landing**: uz/ru matnlar, testlar; OG kerak bo'lsa qayta yaratiladi.
8. **Hujjatlar**: SPEC, CLAUDE.md (Conventions'dagi "Debt has one formula…", "Debt messages…", impersonation ro'yxati, Commands'dagi Hangfire ro'yxatida DebtReminders bo'lsa), HANDOFF.

## Tekshiruv

`dotnet build`, `dotnet test`, `npm --prefix web/miniapp run lint && build && test && test:e2e`, `npm --prefix web/admin run lint && build && test`, `npm --prefix web/landing run build && test`, CI (compose smoke bilan). Egasining qo'lda sinovi: savatda faqat naqd/karta; "Mijozlar" ekrani va mijoz kartasi; mijozning "To'lanmagan" ekrani; Sozlamalarda nasiya va eslatma yo'q.
