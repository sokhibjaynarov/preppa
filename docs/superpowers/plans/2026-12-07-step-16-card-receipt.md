# 16-qadam: karta cheki (oshpaz kartasi, mijoz chek rasmi, tasdiq/rad, ledger) — amalga oshirish rejasi

> **Agent uchun:** vazifalar tartib bilan, har birida avval yiqiladigan test, keyin kod (TDD). **Bu hujjat faqat reja: kod yo'q, egasi SPEC diff va rejani tasdiqlamaguncha boshlanmaydi.** Dizayn (9 ekran) va 8 qaror egasi tomonidan 2026-12-07 da tasdiqlangan: `/workspace/payment-design/screens/`.

**Goal:** karta bilan to'lagan mijoz o'tkazma chekining rasmini (ixtiyoriy) yuboradi; oshpaz tasdiqlaydi yoki rad etadi; tasdiq ledger'ga bitta to'lov bo'lib yoziladi (yopilishdan oldin tasdiqlansa — yopilganda). Chek rasmi R2'ning alohida yopiq bucket'ida, serverda AES-256-GCM bilan shifrlangan holda (egasi 2026-12-07 da shunday tanladi), 90 kun, faqat API orqali shu oshpaz va shu mijozga.

**Spec:** `docs/SPEC.md` — "Bonuslar, to'lov va qarz hisobi" → "Karta cheki" (asosiy), "Mijoz Mini App'i" 3–4, "Oshpaz paneli" 5 va 10, "Rollar" (jadval, mijoz filtri, impersonation), "Ma'lumotlar modeli" (`payment_receipts`, `receipt_deletions`), "Background job'lar" (`PurgeExpiredReceipts`, NightlyBackup), "Qabul mezonlari" → "Karta cheki (16-qadam)".

**Branch:** `card-receipt-payment` (hozir faqat SPEC va shu reja). Kod uchun alohida branch `step-16-card-receipt`, `master`dan (PR #24 merge'idan keyin).

## Mavjud narsa (qayta ishlatiladi)

- `OrderPayments` (qo'lda "To'landi", `FOR UPDATE`, qisman to'lov qoldig'i), `MenuCloser` (`order_charge` yozadi), `OrderService.CancelAsync/ChangeAsync` (refund qoidasi), `CustomerLock`, `BotOutbox`, `BotTexts`/`message_templates`, `CookNotifications` (platforma boti orqali oshpazga), `ImageProcessor`/`ImageGate` (SkiaSharp), Hangfire `RecurringJobsRegistrar`, `CookIsolationTests` va `CustomerIsolationTests` meta testlari, `ModelConventionTests`, `ErrorCodeTranslationsTests`, uz/ru paritet testi.
- Eslatma: hozirgi soxta karta `8600 0000 0000 0000` Luhn'dan o'tmaydi; yangi standart soxta karta — `8600 0000 0000 0007` (Luhn to'g'ri). Eski qiymatni saqlash to'silmaydi (o'zgarmagan raqamda Luhn tekshirilmaydi), lekin sozlamani yangi qiymat bilan saqlaydigan testlar yangilanadi (`CourierWorld`, `CustomerApi`, `CustomerOrderTests`, `BillingSettingsTests`, `BillingSeed`, `BillingAuthorizationTests`, `DebtStatementTests`, `SettingsTodayStartTests`).

## Global qoidalar

- **Pul:** `bigint`, butun so'm; mijoz krediti yo'q (ledger hech qachon musbat bo'lmaydi).
- **Qulf tartibi:** `CustomerLock` → menyu `FOR SHARE` → buyurtma `FOR UPDATE` → chek `FOR UPDATE`.
- **Maxfiylik:** rasm faqat JWT bilan `GET .../image`; boshqaniki 404; impersonation 403; logga, Sentry'ga, audit'ga rasm yoki baytlar yozilmaydi.
- **Xabar:** faqat holat o'tishida, o'zgarish bilan bitta tranzaksiyada (outbox); takror bosish ikkinchi xabar bermaydi.
- **UI:** `controlBox` 44 px, 390/360 px da gorizontal aylanish yo'q, faqat `tg-*` ranglar, safe area, uz+ru, yangi ekranlar lazy chunk (asosiy ≤ 250 KB).
- Har commit oldidan: `dotnet build` (ogohlantirish = xato), tegishli `dotnet test`, `npm --prefix web/miniapp test` va `build`.

## Qadamlar (kichik, har biri alohida commit; har birida avval yiqiladigan testlar)

**1. Oshpaz kartasi: Luhn, bank, mijozga to'liq karta**
- Yiqiladigan testlar — Api.Tests: raqam Luhn'dan o'tmasa 400 `card_invalid`; 15/17 raqam 400; o'zgarmagan eski raqam (Luhn'dan o'tmaydigan) saqlanadi; `cardBank` saqlanadi va 32 belgidan uzun 400; bank/egasi raqamsiz 400; `GET /api/customer/me` (`cook.card`) va balans/order javobi `bank` bilan to'liq karta; boshqa oshpazning kartasi chiqmaydi. vitest: `CardField` (4-4-4-4 maska, qo'yib yuborish, o'chirish, faqat raqam), Sozlamalarda bitta karta (ikkinchi maydon yo'q), uz/ru paritet.
- Kod: `CookSettingsEndpoints` (`card_bank`, `CardNumber.IsValid` Luhn), `PaymentCardResponse(bank)`, `CardField` komponenti.

**2. Ma'lumotlar modeli va migratsiya**
- Yiqiladigan testlar — Infrastructure.Tests: `ModelConventionTests` 42 jadval; `payment_receipts` qisman unique (order, status in pending/confirmed): ikkinchi `pending` DB xatosi, `rejected` ko'p bo'lishi mumkin; `client_request_id` unique; `receipt_deletions.object_key` unique; global `cook_id` filtri va `CustomerFilter` (boshqa oshpaz/mijoz qatorni ko'rmaydi); migratsiya to'ldirilgan bazada ishlaydi.
- Kod: `PaymentReceipt`, `ReceiptStatus`, `ReceiptImage` entity va konfiguratsiya, migratsiya, `EventType`ga 3 qiymat.

**3. Chek rasmini qayta kodlash va saqlash**
- Yiqiladigan testlar — Infrastructure.Tests: mavjud fixture'lar bilan EXIF/GPS/XMP/ICC o'chadi, orientation qo'llanadi, eng uzun tomon ≤ 1600 px (kichigi kattalashmaydi), 10 MB+, rasm bo'lmagan fayl va piksel chegarasidan oshgan (decompression bomb) rad etiladi; `ReceiptCipher`: shifrlash–ochish aylanmasi, har safar boshqa nonce, o'zgartirilgan bayt/teg, boshqa obyekt kaliti va boshqa kalit bilan ochilmaydi, eski kalit versiyasi rotatsiyadan keyin ochiladi; `ReceiptOptions` validatsiyasi (32 bayt base64, bucket taom rasmlari bucket'idan boshqa); saqlagichga faqat shifrlangan bayt ketadi (soxta saqlagich).
- Kod: `ImageProcessor.ToWebp(maxSide)` (800 px o'zgarmaydi), `ReceiptCipher`, `ReceiptOptions`, `IReceiptStore` + `R2ReceiptStore` (yopiq bucket, `Cache-Control: private, no-store`), `ReceiptImages`.

**4. Mijoz: chek yuklash va o'qish**
- Yiqiladigan testlar — Api.Tests: 201 + chek `pending`; naqd/nasiya buyurtma 409 `receipt_not_card`; bekor qilingan 409 `order_cancelled`; boshqa mijozning buyurtmasi 404; preview 403 `cook_preview`; `pending`/`confirmed` bor 409 `receipt_exists`; rad etilgandan keyin yangi yuklash 201; 6-urinish 409 `receipt_attempts_exceeded`; bir xil `clientRequestId` (ketma-ket va parallel) bitta qator; yaroqsiz fayl 400; `RateLimits.Receipts`; `GET .../image` o'ziniki 200 (sarlavhalar: `private, no-store`, `nosniff`), boshqa mijoz va boshqa oshpaz 404, tokensiz 401; buyurtma javobida `receipt` (joriy holat) va urinishlar tarixi; menyu yopilgan va yetkazilgan buyurtmaga ham yuklanadi; oshpazga bitta outbox xabar (`cook.receipt_uploaded`), takroriy `clientRequestId` xabar bermaydi, oshpazning Telegram'i yo'q bo'lsa xabar yo'q.
- Kod: `CustomerReceiptEndpoints`, `ReceiptService.UploadAsync`, `RateLimits.Receipts`, `CookNotifications.ReceiptUploadedAsync`.

**5. Oshpaz: ko'rish, tasdiqlash va rad etish (menyu yopilishidan oldin)**
- Yiqiladigan testlar — Api.Tests: `GET /api/cook/orders/{id}/receipts` va `.../image` faqat o'z oshpaziga; buyurtmalar ro'yxatida `receiptStatus`; `confirm` oldin: chek `confirmed`, buyurtma `paid`, `confirmed_amount` = joriy jami, `payments` va `ledger_entries` o'zgarmaydi; ikkinchi `confirm` 200, o'zgarishsiz; mijoz tahriri/bekori 409 `receipt_confirmed`; `reject` sabab bilan va sababsiz; sabab 200 belgidan uzun 400; `confirmed`ni `reject` 409; rad qilingach mijoz qayta yuklaydi; mijozga bitta bot xabari (faqat `can_message`, uz/ru, sabab `parse_mode`siz); telefon mijozga xabar yo'q; takroriy bosish ikkinchi xabar bermaydi; `audit_log` (`receipt.confirm`/`receipt.reject`, oldingi/keyingi holat) va event; impersonation: faqat ko'rish sessiyasida `confirm`/`reject` 403 `impersonation_read_only`, rasm 403 `impersonation_not_allowed` (har ikki rejimda); `CookIsolationTests`/`CustomerIsolationTests`ga yangi route probe'lari (meta test yiqiladi, probe qo'shilmaguncha).
- Kod: `CookReceiptEndpoints`, `ReceiptService.ConfirmAsync/RejectAsync`, mijoz bot shablonlari.

**6. Yopilishda to'lovni yozish (MenuCloser)**
- Yiqiladigan testlar — Infrastructure.Tests: tasdiqlangan chekli buyurtma yopilganda `order_charge` + `payments` (card, confirmed) + ledger `payment`, qarz 0, `receipt.payment_id`; tasdiqdan keyin oshpaz summani kamaytirgan (`confirmed > total`) — `payment=total` va `refund=ortiq`; oshirgan — to'lov `confirmed_amount`, buyurtma `unpaid`, qarz farq; bekor qilingan va 0 so'mlik buyurtmaga yozuv yo'q; kech buyurtma ta'sirlanmaydi; `pending`/`rejected` chekli buyurtma to'lanmagan qoladi; ikkinchi yopish urinishi hech narsani qayta yozmaydi; Σ sotuv − Σ tushum = −Σ ledger invarianti (tasodifiy ketma-ketlik testida chek bilan); hisobotda tushum yopilgan kunda.
- Kod: `MenuCloser`da chekli buyurtmalar bo'yicha qo'shimcha blok (shu tranzaksiya).

**7. Yopilgandan keyin tasdiqlash va qo'lda tugma bilan takrorsizlik**
- Yiqiladigan testlar — Infrastructure.Tests/Api.Tests: yopiq menyuda `confirm` bitta `payments` + ledger `payment` (qoldiqqa), buyurtma `paid`; avval qo'lda "To'landi: karta", keyin `confirm` — yangi to'lov yo'q, chek `confirmed`, `payment_id` bo'sh; avval `confirm`, keyin qo'lda tugma — o'tkazib yuboriladi; parallel `confirm` + qo'lda tugma + ikkinchi `confirm` — aynan bitta `payments` (mavjud parallel test uslubida); qisman to'langan buyurtmada faqat qoldiq; kuryer `pending` naqdi bor buyurtmada mavjud 409 kodi; `audit_log` va `payment_marked` event bir marta.
- Kod: `OrderPayments`dan umumiy ichki metod (chek va qo'lda tugma bir yo'l), `ReceiptService.ConfirmAsync` shuni chaqiradi.

**8. Buyurtma o'zgarishi/bekori bilan o'zaro ta'sir**
- Yiqiladigan testlar: mijoz `pending` chekli buyurtmani tahrirlasa chek `pending` qoladi, oshpaz DTO'sida `amountAtUpload` ≠ `orderTotal`, tasdiq joriy summaga; mijoz bekor qilsa `pending` chek `rejected` (xabarsiz); oshpaz tasdiqlangan, yozilmagan chekli buyurtmani bekor qilsa javobda `receiptRefund` summasi, mijozga `bot.order_refunded` qatorli xabar, ledger'ga yozuv yo'q, audit'da summa; yopilgandan keyin bekor/tahrir mavjud `refund`/"to'lanmagan" qoidasi bilan (regressiya testlari); karta o'zgarsa chek `card_last4` saqlaydi va avtomatik rad etilmaydi, oshpaz DTO'sida `cardChanged = true`.
- Kod: `OrderService` (cancel/change) chek tekshiruvlari, DTO maydonlari.

**9. Saqlash muddati, anonimlash, R2 obyektlarini o'chirish navbati**
- Yiqiladigan testlar — Api.Tests (`ManualTimeProvider`): `PurgeExpiredReceipts` 90 kun + 1 soniyada qatorni o'chiradi va obyektni navbatga qo'yadi, 90 kun − 1 soniyada tegmaydi; to'lov/ledger qoladi; qayta ishga tushirish zararsiz; 500 tadan partiyalab; navbat: R2 xatosida qator qoladi (attempts, next_attempt_at oshib boradi), yo'q obyekt muvaffaqiyat; yuklashdagi parallel takror va DB xatosidan qolgan obyekt navbatga tushadi; `RecurringJobsRegistrar` testida ikkala job (04:30 va har 10 daqiqa); o'chgan chekning `GET .../image` 404; `ForgetCustomerAsync` mijozning cheklarini darhol o'chiradi. NightlyBackup'ga hech narsa qo'shilmaydi (cheklar R2'da).
- Kod: `ReceiptRetention`, `ReceiptDeletions` (outbox kabi navbat), `PurgeExpiredReceiptsJob`, `ReceiptDeletionsJob`, registrar.

**10. Bot matnlari va xato kodlari**
- Yiqiladigan testlar: har yangi shablon (`cook.receipt_uploaded`, `bot.receipt_confirmed`, `bot.receipt_rejected`, `bot.receipt_reason`) uz va ru'da bor (mavjud to'liqlik testi); yangi xato kodlari (`card_invalid`, `receipt_exists`, `receipt_confirmed`, `receipt_not_card`, `receipt_attempts_exceeded`, `receipt_image_deleted`) uchun `ErrorCodeTranslationsTests` (Mini App uz/ru matni).
- Kod: `DefaultTemplates` + seed migratsiyasi (owner tahrir qilgan shablonga tegmaydi), i18n kalitlari.

**11. Mini App: mijoz**
- Yiqiladigan testlar — vitest: savatda "Karta" tanlanganda karta bloki va nusxalash (to'liq raqam, egasi, bank, summa), boshqa usulda yo'q; karta kiritilmagan oshpazda "Karta" varianti yo'q (karta buyurtmasini tahrirlashdan tashqari); buyurtma ekranining 5 holati (yuborilmagan, ko'rib chiqish, kutilmoqda, qabul qilindi, rad etildi); fayl tanlash → ko'rish → almashtirish → o'chirish → yuborish (multipart, `clientRequestId` qayta urinishda bir xil); ikki marta bosish bitta so'rov; xato kodlari matn bilan; urinishlar tarixi; o'chirilgan rasm holati; preview rejimida yuklash yo'q; uz/ru paritet; `noHardcodedColors`.
- Kod: `CartScreen` karta bloki, `ReceiptSection` (`OrderScreen`), `api.uploadForm`, so'rovlar va kalitlarni bekor qilish.

**12. Mini App: oshpaz**
- Yiqiladigan testlar — vitest: Sozlamalarda bitta karta (maska, bank, validatsiya xabarlari); buyurtmalar ro'yxatida holat belgilari ("Chek yuborildi", "To'langan", "Chek rad etildi") va "Chekni ko'rish"; chek ekrani: rasm, tarix, "To'lov qabul qilindi" ikki bosqichli (`Confirm tone="neutral"`), "Rad etish" sabab bilan; "Summa o'zgargan" va "eski karta" ogohlantirishlari; tasdiq/rad etishdan keyin ro'yxat yangilanadi; impersonation faqat ko'rish rejimida tugmalar yashirin; qo'lda "To'landi: karta" saqlanadi.
- Kod: `SettingsScreen`, `OrdersScreen`, yangi `ReceiptScreen` (`order-receipt` route, `isFormRoute`).

**13. e2e va yakuniy tekshiruv**
- Playwright (WebKit + Chromium, 390 va 360 px): yuklash → oshpaz tasdiqlaydi → "To'langan"; yuklash → rad → qayta yuklash → tasdiq; gorizontal aylanish yo'q, 44 px, safe area, yangi ekranlar bundle chegarasida (`bundle-size.mjs`); `layout.e2e.ts`ga yangi ekranlar.
- Mustaqil review, SPEC checkbox'larini belgilash, skrinshotlar, qo'lda sinov ro'yxati (iPhone: kamera va galereya, HEIC), PR. **Merge'ni egasi qiladi.**

## Xavflar va chegaralar

- Haqiqiy R2 bilan avtomatik test yo'q (CI'da kalitlar yo'q): yopiq bucket, token huquqi va ommaviy kirish yo'qligini egasi qo'lda tekshiradi (PR tavsifidagi ro'yxat).
- Shifrlash kaliti faqat serverdagi `.env`da: kalit yo'qolsa cheklar ochilmaydi. Egasi kalit nusxasini oflayn saqlaydi (HANDOFF → qo'lda vazifalar).
- Telegram iOS'da `capture` atributi kamerani ochishi qurilmaga bog'liq: iPhone'da qo'lda sinov majburiy.
- Bu qadamda yo'q: qarz to'lovi cheki, chek summasini avtomatik o'qish, ikkinchi karta, tasdiqni qaytarish, Click/Payme.
