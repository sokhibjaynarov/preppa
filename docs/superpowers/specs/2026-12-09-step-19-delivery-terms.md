# 19-qadam: Yetkazish shartlari va olib ketish — SPEC checklist (tasdiqlangan, 2026-12-09)

Asos: `origin/master` `9c6021e` (#35 va #36 merge qilingan). Dizayn maketlari: K1, K2, C1–C5 (PR tavsifida yakuniy skrinshotlar). Egasi tasdig'i: 2026-12-09 (t84u, t85u, t86u "Olib ketishni ham qilaver").

## 0. Qarorlar (egasi: 2026-12-09, t84u/t85u/t86u)

- Oshpazning yetkazish shartlari **hamma manzilga bir xil** ishlaydi. Manzil bo'yicha narx ham, bonus ham yo'q.
- `Address.DeliveryFee`, `AddressBonuses` (FreeDelivery/Gift/Discount chegaralari) va `MenuCloser`dagi bonus hisobi **olib tashlanadi**.
- Oshpaz rejimi: **free** (bepul) / **fixed** (qat'iy narx) / **distance** (masofaga qarab) / **taxi** (taksi narxida).
- Bepullik sharti (istalgan biri bajarilsa bepul; `distance`, `fixed` va `taxi` rejimlarida): **min summa**, **min porsiya**, **N km ichida**.
- Olib ketish (`pickup`) hamma mijozga ochiq (oshpaz yoqsa); olib ketish buyurtmasida **manzil yo'q**, yetkazish narxi 0.
- Taksi: oshpaz taksi chaqiradi, mijoz haydovchiga o'zi to'laydi. Oshpaz kartasida "Yetkazish: taksi" belgisi, manzil va telefon. Taksi puli `Total`ga, to'lanmagan summaga, chekka va hisobotlarga **kirmaydi**. Taksi rejimida bepullik sharti bajarilsa, mijoz uchun bepul (taksini oshpaz to'laydi).
- Radius (`max_radius_km`) qat'iy chegara: undan uzoqqa yetkazilmaydi (olib ketish taklif qilinadi).
- Porsiya = savat qatorlari `qty` yig'indisi (set = 1 qator).
- Narx **faqat serverda** hisoblanadi va buyurtma paytida qotadi. Oshpaz shartlarini o'zgartirsa, eski buyurtmalarga ta'sir qilmaydi. Manzil almashsa yoki olib ketishga o'tsa, qayta hisoblanadi.
- Mavjud oshpazlar: `fixed` + hozirgi `default_delivery_fee`; ataylab 0 qo'yilgan — `free`; hech qachon kiritilmagan — `fixed`, "Boshlash" bandi ochiq qoladi.
- Olib ketishda oshpaz "Tayyor" desa, bot mijozga xabar yuboradi. "Qanday olasiz?" tanlovi izohdan **yuqorida**. Barcha matnlar uz/ru/en, ranglar faqat theme token'lardan.

**SPEC ko'rigidagi savollar — hal qilingan** (1–5 taklif bo'yicha qabul qilindi, 6 egasi qarori bilan doiraga kirdi):
1. Buyurtma qatorlari (miqdor) o'zgarsa, narx qayta hisoblansinmi? Taklif: **ha**, chunki bepullik sharti summa/porsiyaga bog'liq (faqat izoh yoki to'lov usuli o'zgarsa, narx qotib turadi). Yopilgandan keyin hech qachon qayta hisoblanmaydi.
2. `Address.Kind` (shared/personal) **qoladi**, lekin faqat guruhdan tanlash va maxfiylik uchun (shaxsiy manzilni faqat egasi, oshpaz va kuryer ko'radi), narx uchun emas. Umumiy manzilning nomi, mas'ul shaxsi, guruhga bog'lanishi saqlanadi. Rozimisiz?
3. Radius faqat `distance` rejimida (K1). `fixed`/`taxi`da radius yo'q. Kerak bo'lsa keyin qo'shiladi.
4. Nuqtasiz manzil (oshpaz telefon mijozi uchun kiritgan) va `distance` rejimi: oshpaz buyurtma formasida narxni **qo'lda** kiritadi (mijoz bu holatga tushmaydi: uning manzili nuqtasiz saqlanmaydi).
5. `bonus_rules`/`bonus_applications` jadvallari bir release `legacy_*` nomi bilan saqlanadi (tarix), keyingi migration'da o'chiriladi.
6. **Doirada (t86u):** oshpaz olib ketishni yoqqan bo'lsa, mijoz onboarding'da manzilsiz o'tadi ("Olib ketaman") va manzilsiz buyurtma beradi (savatda faqat olib ketish). Olib ketish o'chiq bo'lsa, manzil avvalgidek majburiy.

## 1. Doira (scope)

- [x] Oshpaz sozlamalarida yangi "Yetkazish" ekrani (K1, K2); "Sozlamalar"dagi "Shaxsiy manzilga yetkazish narxi" maydoni o'rniga qator.
- [x] Mijoz menyusida shartlar xulosasi (C1), savatda "Yetkazish | Olib ketish" tanlovi, narx, bepullikkacha progress, taksi izohi, radiusdan tashqari holat (C2–C5).
- [x] `DeliveryRules.Quote` (Domain), narx buyurtma paytida serverda hisoblanib qotadi.
- [x] Oshpaz buyurtma kartasida "Yetkazish: taksi" / "Olib ketish" belgisi, "Tayyor" va "Berildi" tugmalari, mijozga bot xabari.
- [x] Olib tashlash: manzil narxi, bonuslar (§7).
- [x] Manzilsiz (faqat olib ketish) mijoz: onboarding'da "Olib ketaman", menyudan to'g'ri savatga (savol 6).
- [x] Ma'lumot migratsiyasi (§2) va hujjatlar (§12).

## 2. Ma'lumotlar modeli va migration (`DeliveryTerms`)

- [x] Yangi jadval `delivery_terms` (1:1 oshpaz bilan, `ICookOwned`, tenant filter, `unique (cook_id)`):
  `mode` (snake_case enum: free/fixed/distance/taxi), `fixed_fee`, `base_fee`, `per_km_fee` (bigint, 0–1 000 000 / per_km 0–100 000), `max_radius_km` (numeric(4,1) null, 0,5–100), `kitchen_lat/kitchen_lng` (null), `free_from_subtotal` (bigint null), `free_from_portions` (int null, 1–1000), `free_within_km` (numeric(4,1) null),
  `pickup_enabled`, `pickup_text`, `pickup_landmark`, `pickup_note`, `pickup_lat/pickup_lng`, `configured_at` (`default_delivery_fee_set_at` o'rniga), `updated_at`.
- [x] CHECK'lar: nuqta juftligi va diapazoni (`addresses` kabi); `mode = 'distance'` yoki `free_within_km` bor bo'lsa `kitchen_lat` majburiy; `pickup_enabled` bo'lsa `pickup_text` bo'sh emas; barcha qiymatlar manfiy emas.
- [x] `orders`: yangi ustunlar `fulfillment` (delivery/taxi/pickup, NOT NULL, default delivery), `delivery_km numeric(4,1) null`, `customer_pays_driver bool` (default false), `ready_at timestamptz null`.
- [x] `orders.address_id` **nullable** (`CookCustomer.DefaultAddressId` kabi composite FK: `(address_id, cook_id)`). CHECK'lar: `(fulfillment = 'pickup') = (address_id IS NULL)`; `customer_pays_driver` faqat `fulfillment = 'taxi'`da true bo'lishi mumkin va shunda `delivery_fee = 0`; `pickup`da `delivery_fee = 0`. `ck_orders_total_matches_parts` o'zgarmaydi.
- [x] Olib ketish buyurtmasi `address_snapshot`ga olib ketish joyini yozadi (nom = olib ketish matni, mo'ljal, izoh, nuqta; `kind` umumiy manzil kabi): ro'yxatlar, tarix va bot matnlari snapshot'dan o'qiydi (CLAUDE.md qoidasi o'zgarmaydi).
- [x] Ma'lumotni ko'chirish (bitta migration, `Up`): har bir `cooks` qatori uchun `delivery_terms`:
  `default_delivery_fee_set_at IS NULL` → `fixed`, `fixed_fee = default_delivery_fee`, `configured_at = NULL` (Boshlash bandi ochiq);
  `set_at` bor va `fee = 0` → `free`, `configured_at = set_at`;
  `set_at` bor va `fee > 0` → `fixed`, `fixed_fee = fee`, `configured_at = set_at`. `pickup_enabled = false`.
- [x] `cooks.default_delivery_fee`, `cooks.default_delivery_fee_set_at` o'chiriladi. `CookSettings` javobi/so'rovidan `defaultDeliveryFee*` olib tashlanadi.
- [x] Mavjud buyurtmalar: `fulfillment = 'delivery'`, `delivery_fee`, `discount`, `total`, `address_snapshot` **o'zgarmaydi** (qotgan). `orders.discount` ustuni va CHECK'lari tarix uchun qoladi, yangi kod doim 0 yozadi.
- [x] `addresses.delivery_fee` o'chiriladi; `ck_addresses_delivery_fee_non_negative` o'chadi, `ck_addresses_kind_owner` fee shartisiz qayta yoziladi. Umumiy manzillarning eski narxlari **yo'qoladi** (tarix buyurtmalarda qotgan).
- [x] `bonus_rules` va `bonus_applications` jadvallari `legacy_bonus_rules`/`legacy_bonus_applications` deb qayta nomlanadi (EF'da xaritalanmaydi, tenant filter'siz, hech kim o'qimaydi); o'chirish — keyingi release migration'i. `AddressBonuses`, `BonusRule*`, `BonusApplication`, `BonusType` kodi olib tashlanadi.
- [x] `message_templates`: eski kalitlar o'chadi (§8), yangilari uz/ru/en bilan qo'shiladi (`OtherOpenDaysText` migration namunasi); `DefaultTemplates.cs` shu migration'larga mos (`DefaultTemplatesTests`).
- [x] `Down` jadval/ustunlarni qaytaradi (yo'qolgan manzil narxlari tiklanmaydi: hujjatlanadi).
- [x] **Release'dan oldin hisobot** (migration emas, bir martalik so'rov): qaysi oshpazlarda faol bonus qoidasi bor va umumiy manzil narxi `default_delivery_fee`dan farq qiladi. Egasi admin "Xabarnoma" orqali ularga ogohlantirish yuboradi. Chunki ofis mijozlari endi hamma uchun bir xil narxni to'laydi.
- [x] Deploy paytidagi ochiq menyularda bonus kutayotgan buyurtmalar bonus **olmaydi** (yopishda hisoblanmaydi): release'ni menyular yopilgan paytda (tunda) qilish, shu haqda egasiga eslatma.

## 3. API shartnomalari

Cook (`RequireCookTenant`, impersonation: yozuv ruxsat, auditda):
- [x] `GET /api/cook/delivery` → `DeliveryTermsResponse { mode, fixedFee, baseFee, perKmFee, maxRadiusKm?, kitchen?{lat,lng}, freeFromSubtotal?, freeFromPortions?, freeWithinKm?, pickup{enabled,text?,landmark?,note?,point?}, configured }`.
- [x] `PUT /api/cook/delivery` (xuddi shu shakl): validatsiya §4 dagi chegaralar bilan, 400 `ValidationProblem`; `configured_at` birinchi saqlashda qo'yiladi.
- [x] `POST /api/cook/orders/{id}/ready` (faqat `pickup`, qabul yopilgandan keyin; idempotent: `ready_at` bir marta, xabar bir marta), `POST /api/cook/orders/{id}/complete` (`pickup` va `taxi` → `Delivered`).
- [x] Oshpaz buyurtma ro'yxati/kartasi javobiga: `fulfillment`, `customerPaysDriver`, `deliveryKm`, `readyAt`; `addressId`/`address` olib ketishda null (snapshot'dagi joy bilan).
- [x] Oshpaz telefon buyurtmasi (`POST/PUT .../orders`): `fulfillment`, ixtiyoriy `deliveryFee` (faqat nuqtasiz manzil + `distance` rejimida majburiy, 0–1 000 000).
- [x] `GET /api/cook/today`: `addresses[]` dan `bonuses` olinadi (faqat `addressId, name, orders`), qo'shiladi `pickupOrders`, `taxiOrders`; `deliveryFeeSet` → `deliveryConfigured`.
- [x] Olib tashlanadi: `/api/cook/bonus-rules` (GET/POST/PUT/{id}), cook `Address` so'rov/javobidagi `deliveryFee`, `MenuSummaryResponse.Gifts`, admin `AdminCookAddressEndpoints`dagi `BonusReached/BonusShare`.

Customer:
- [x] `GET /api/customer/me`: `cook.delivery` = ommaviy shartlar (`mode, fixedFee, baseFee, perKmFee, maxRadiusKm, freeFrom*, freeWithinKm, pickup{enabled, text, landmark, note, point}`); **oshpaz oshxonasining nuqtasi (`kitchen`) hech qachon qaytmaydi**.
- [x] Manzil javobi: `deliveryFee`, `hasBonuses` o'rniga `distanceKm` (0,1 km aniqlikda; nuqtasi bor va shartlarga kerak bo'lsa, aks holda null; hisob serverda).
- [x] `GET /api/customer/menus/{id}`: `progress` (bonus) olib tashlanadi.
- [x] `POST /api/customer/menus/{id}/orders` va `PUT .../orders/{id}`: `fulfillment: "delivery"|"pickup"` (standart delivery); `addressId` faqat delivery uchun. Javob/`CustomerOrder`: `fulfillment`, `deliveryKm`, `customerPaysDriver`, `readyAt`, `address` olib ketishda snapshot'dagi joy.
- [x] Yangi xato kodlari (409/422, `CookProblems`/customer problem uslubida) va uz/ru/en tarjimalari (`ErrorCodeTranslationsTests`): `outside_radius`, `pickup_unavailable`, `address_required` (delivery), `order_fulfillment_locked` (yopilgandan keyin tur almashtirib bo'lmaydi), `delivery_point_required` (faqat oshpaz formasida).
- [x] Yangi customer route yo'q (narx mijoz ekranida `terms + distanceKm`dan hisoblanadi, server buyurtmada qayta hisoblaydi): `CustomerIsolationTests` probe ro'yxati o'zgarmaydi, lekin `me` javobida kitchen nuqtasi yo'qligi testlanadi. "Mijoz ko'rinishi" (preview) faqat GET: shartlar va masofa ko'rinadi, buyurtma bermaydi.

## 4. Domain qoidalari (`Oshpazim.Domain.Delivery`, yangi `DeliveryRules`)

- [x] `DeliveryRules.DistanceKm(Point a, Point b)` — haversine, yer radiusi 6371,0088 km; natija **0,1 km gacha yaxlitlanadi** (`MidpointRounding.AwayFromZero`) va butun hisobda (radius, "N km ichida", narx, ko'rsatish) shu yaxlitlangan qiymat ishlatiladi.
- [x] `DeliveryRules.Quote(DeliveryTerms, DeliveryRequest{ Fulfillment, DistanceKm?, Subtotal, Portions, ManualFee? }) → DeliveryQuote{ Kind, Fee, FreeBy?, CustomerPaysDriver, DistanceKm }`. Tartib:
  1. `pickup` → `pickup_enabled` bo'lmasa `pickup_unavailable`; aks holda `Fee = 0`.
  2. `distance` rejimi, radius belgilangan va `km > max_radius_km` → `Outside` (chegaraning o'zi — ruxsat). `distance`da nuqta yo'q → `NeedsPoint` (`ManualFee` bo'lsa shu).
  3. `free` → `Fee = 0`.
  4. Bepullik sharti (OR): `Subtotal >= free_from_subtotal` yoki `Portions >= free_from_portions` yoki `km <= free_within_km` → `Fee = 0`, `FreeBy` shu shart (taksida `Fulfillment = taxi`, `CustomerPaysDriver = false`).
  5. `fixed` → `fixed_fee`; `distance` → `round100(base_fee + per_km_fee × km)`; `taxi` → `Fee = 0`, `CustomerPaysDriver = true`.
- [x] `round100`: eng yaqin 100 so'mga, o'rtasi yuqoriga (`decimal`, `AwayFromZero`; 16 450 → 16 500). Misol: 10 000 + 2 000 × 3,2 = 16 400.
- [x] `DeliveryTermsRules.Validate` (chegaralar §2, §3); `DeliveryRules.Portions(lines)` = `Σ qty`.
- [x] Ikki tilda bir xil natija: umumiy test vektorlari `tests/fixtures/delivery-quote.json` (`address-details.json` kabi umumiy fixture) Domain va Vitest testlarida o'qiladi.
- [x] `AddressRules.DeliveryFee` olib tashlanadi; qolgan `AddressRules` o'zgarmaydi.
- [x] `OrderService`: yaratishda `Quote` chaqiriladi va `delivery_fee`, `fulfillment`, `delivery_km`, `customer_pays_driver`, snapshot yoziladi; `Total = Subtotal + DeliveryFee − Discount` (Discount doim 0). Tahrirda (yopilishdan oldin): manzil, tur yoki qatorlar o'zgarsa, joriy shartlar bilan qayta hisoblanadi; aks holda qotadi. Yopilgandan keyin: narx va tur qotadi (`order_fulfillment_locked`, mavjud `order_address_locked` kabi).
- [x] `MenuCloser`: `AddressBonuses.Apply`, `BonusRules` o'qish, `order.DeliveryFee/Discount/Total` qayta yozish, `bonus_applications` yozish olib tashlanadi; qolgani (qulf, "preparing", `order_charge`, xulosa) o'zgarmaydi; `ClosedMenu.BonusApplications` va job log'idagi bonus soni olib tashlanadi. Ledger'ga `Total` (qotgan) yoziladi, taksi puli hech qaerga tushmaydi.

## 5. Mijoz UI (Mini App)

- [x] **Menyu (C1)**: sarlavha ostida shartlar kartasi (truck belgisi, har jumla alohida qator); jumlalar `terms`dan avtomatik, oddiy o'zbekcha: "Yetkazish: 10 000 so'm + har km uchun 2 000 so'm. 7 km gacha yetkazamiz. / 5 porsiyadan — yetkazish bepul. / Olib ketish mumkin — bepul." Barcha rejimlar va shartlar kombinatsiyalari uchun ru/en ham. Bonus progress bloki o'chadi.
- [x] **Savat**: "Qanday olasiz? Yetkazish | Olib ketish" (olib ketish yoqilgan bo'lsa) **izohdan yuqorida**; tanlov savat holatida saqlanadi (`Cart.fulfillment`).
- [x] **Yetkazish (C2)**: manzil bloki + kartochka "Yetkazish: 3,2 km · 16 400 so'm" (`distance`da km bilan), "Yana 2 porsiya — yetkazish bepul" va `Progress` (porsiya/summa/km bo'yicha eng yaqin shart; shart bo'lmasa yoki bajarilgan bo'lsa yo'q); jami = taomlar + yetkazish.
- [x] **Taksi (C3)**: "Yetkazish taksi narxida — haydovchiga o'zingiz to'laysiz" + "Taksi narxi jami summaga kirmaydi"; jami faqat taomlar. Shart bajarilsa — "Yetkazish: bepul".
- [x] **Olib ketish (C4)**: olib ketish manzili, mo'ljal, oshpaz izohi, "Xaritada ochish" havolasi; "Olib ketish: bepul"; manzil bloki va "Manzilni almashtirish" yo'q.
- [x] **Radiusdan tashqari (C5)**: xato kartasi ("oshxonadan 9,0 km, biz 7 km gacha"), "Olib ketishni tanlash" tugmasi (olib ketish yoqilgan bo'lsa), asosiy tugma o'chiq ("Yetkazish mumkin emas"); MainButton yashiriladi.
- [x] Buyurtma berilgach/tahrirda: `OrderScreen`da tur (yetkazish/taksi/olib ketish), olib ketishda manzil va holat ("Tayyor" bo'lsa belgi); yopilgandan keyin tur tanlovi o'chiq.
- [x] "Takrorlash" (`HistoryScreen`): oldingi buyurtma turi saqlanadi, bo'lmasa yetkazish.
- [x] Olib tashlanadi: `custBonus*`, `bonusLine`, "Manzil bonusi qabul yopilganda hisoblanadi" izohi, `hasBonuses`, `AddressPicker`dagi manzil narxi.
- [x] Mini App'da narx hisobi `quote()` — Domain bilan bir xil vektorlarda tekshiriladi; server javobi (buyurtma) har doim yakuniy.
- [x] Chiplar, safe-area, 44 px nishon, `aria-live`/`role="alert"`, theme token'lar (radius doirasi uchun ham: hex yo'q), `mavjud rang testi (`noHardcodedColors`) o'tadi.

## 6. Oshpaz UI (Mini App)

- [x] **"Yetkazish" ekrani (K1/K2)**, route `delivery` (forma ekrani, MainButton/`SaveBar`): usul tanlovi (4 karta, bir qatorli izoh), tanlangan usul maydonlari (`fixed`: narx; `distance`: xarita + nuqta + radius doirasi, boshlang'ich narx, har km, eng uzoq masofa, misol qatori; `taxi`: izoh bloki), "Shart bilan bepul" (porsiya, summa, N km ichida; "biri yetarli"), "Olib ketish" (manzil, mo'ljal, izoh, nuqta: oshxona nuqtasi bilan bir xil yoki alohida), jonli "Mijoz shunday ko'radi:" kartasi (mijoz ekrani bilan bir xil generator).
- [ ] Xarita: `MapPicker` + `radiusKm` (doira — **keyingi qadam**: theme token'li doira uchun xarita qatlami kerak, hozir radius raqam bilan va misol qatorida ko'rinadi; WebGL yo'q bo'lsa mavjud bot-joylashuv fallback'i, `CookLocationFallback`); nuqta faqat `distance`/N km sharti/oshxona uchun majburiy.
- [x] "Sozlamalar": narx maydoni o'rniga "Yetkazish" qatori (hozirgi usul bir qatorda) → ekranga o'tadi; "Boshlash" bandi `stepDeliveryFee` → "Yetkazish shartlari" (`deliveryConfigured`).
- [x] **Buyurtma kartasi/ro'yxati**: belgi "Yetkazish: taksi" (manzil va telefon bilan; "mijoz haydovchiga to'laydi" yoki "bepul — oshpaz to'laydi") yoki "Olib ketish"; olib ketishda "Tayyor" (bosilgach "Tayyor ✓", mijozga xabar), "Berildi"; taksida "Berildi". Buyurtma formasi (telefon buyurtmasi): "Yetkazish | Olib ketish" va, nuqtasiz manzil + `distance`da, narxni qo'lda kiritish maydoni.
- [x] "Bugun": manzillar bo'yicha sonlar bonus progresssiz, "Olib ketish: N", "Taksi: N".
- [x] "Xulosa" va "Buyurtmalar": olib ketish buyurtmalari alohida "Olib ketish" guruhi (manzil guruhlarida emas), taksi buyurtmalari belgi bilan. "Hisobotlar": manzillar reytingida olib ketish alohida qator, jami sonlarga kiradi (taksi puli yo'q).
- [x] Olib tashlanadi: `BonusRulesScreen`, route `bonus-rules`, "Ko'proq"dagi "Bonus qoidalari", `AddressScreen`/`AddressesScreen`dagi narx, `GroupScreen` izohi ("bonus progressi"), "Bugun"dagi progress, bonus i18n kalitlari.
- [x] Kuryer: olib ketish va taksi buyurtmalari kuryer havolasi va ro'yxatiga kirmaydi (`ScopeOrders`, `CourierDeliveries`, `CourierReconciliation`: `address_id IS NOT NULL` va `fulfillment = delivery`).
- [x] Admin panel: "Manzillar" tabidan "Bonusga yetgan"/ulush ustunlari (`AddressesTab`, tiplar, i18n uz/ru/en) olib tashlanadi. Buyurtmalar jadvalida olib ketish buyurtmasi hozircha joy nomi bilan (snapshot) ko'rinadi; alohida "Olib ketish" turi va filtri — keyingi qadam.

## 7. Olib tashlash ro'yxati (kod bo'yicha tekshirilgan)

- [x] **Domain**: `Bonuses/AddressBonuses.cs`, `BonusRule.cs`, `BonusRuleValue.cs`, `BonusApplication.cs`, `BonusType.cs`; `Address.DeliveryFee`; `AddressRules.DeliveryFee`; `Cook.DefaultDeliveryFee(+SetAt)`; kommentlar (`Address`, `AddressKind`, `GroupAddress`, `Order`).
- [x] **Infrastructure**: `MenuCloser` (bonus bloki, `BonusApplications`), `OrderService` (`DeliveryFeeAsync`, bonus kommentlari), `OshpazimDbContext` (`BonusRules`, `BonusApplications`), `BonusRuleConfiguration`, `BonusApplicationConfiguration`, `AddressConfiguration` (fee CHECK'lari), `CustomerFilter` izohi.
- [x] **Api**: `CookAddressEndpoints` (bonus-rules, `MaxDeliveryFee`, `BonusRuleRequest/Response`, fee validatsiyasi), `AddressBonusProgress.cs`, `CookTodayEndpoints` (`BonusProgress`, qoidalar, `DeliveryFeeSet`), `CookSettingsEndpoints` (`DefaultDeliveryFee*`), `CustomerAddressEndpoints` (`CookDefaultFeeAsync`, `BonusAddressesAsync`, `hasBonuses`), `CustomerProfileEndpoints` (`BonusAddresses`), `CustomerMenuEndpoints` (`CustomerAddressProgress`), `CustomerContracts` (`DeliveryFee`, `HasBonuses`, `Progress`), `MenuPostRenderer` (`BonusLinesAsync`, `ReadValue`, `Fit` bonus bloki), `DeadlineSummary` + `MenuSummaryResponse` (`Gifts`), `AdminCookAddressEndpoints` (`BonusReached/BonusShare`), `CookGroupEndpoints` izohi, `CloseDeadlinesJob` log.
- [x] **Bot matnlari** (`DefaultTemplates` + migration'da `DELETE`): `menu_post.bonus.discount`, `.discount.reached`, `.free_delivery`, `.free_delivery.reached`, `.gift`, `.gift.reached`, `cook.summary.gift`. `platform.welcome` ("...bonus va to'lovlar...") yangilanadi: egasi tahrirlamagan satr yangilanadi, tahrirlangani tegilmaydi (log'da ogohlantirish).
- [x] **Mini App**: `BonusRulesScreen`, route/lazy/`MoreScreen` havolasi, `customer/text.ts` (`bonusLine`), i18n uz/ru/en: `bonus*`, `noBonus`, `bonusRulesTitle`, `bonusType`, `type_gift/discount`, `giftText`, `discountPercent`, `custBonus*`, `custBonusNote`, `summaryGift`, `deliveryFee`, `defaultDeliveryFee(+Hint)`, `stepDeliveryFee*`, `groupAddressesHint`ning bonus qismi; `api/types.ts`, `customerTypes.ts`, test fixture'lar (`fixtures.ts`, `customerFixtures.ts`), e2e (`landingShots`, `english`, `receipt`).
- [x] **Admin**: `AddressesTab`, `types.ts`, i18n `addresses.col.bonus` (uz/ru/en), `AddressesTab.test.tsx`.
- [x] **Landing** (uz/ru/en): `more2` ("Jamoaviy bonus: bitta manzildan 10 ta buyurtma bo'lsa, yetkazish tekin") yangi da'vo bilan almashadi: "Yetkazish shartlarini o'zingiz belgilang: bepul, qat'iy narx, masofaga qarab yoki taksi narxida; olib ketish ham bor"; `landing.spec.ts` (3 joy), `tests/unit/i18n.test.ts` ("ofis faqat jamoaviy bonus misoli" qoidasi), landing skrinshotlari qayta olinadi.
- [x] **Hujjatlar**: §12.
- [x] Saqlanadi (aralashtirmaslik): `GroupAddress` (guruhdan tanlanadigan umumiy manzillar), `orders.discount` (tarix), "Sodiqlik bonusi" backlog bandi (boshqa narsa), `ck_orders_total_matches_parts`.

## 8. Bot xabarlari (uz/ru/en, `message_templates`, migration bilan)

- [x] Mijozga: `bot.order_ready_pickup` — "Buyurtmangiz tayyor! Olib ketish manzili: {address}. {note}" (`CourierNotifications.TellAsync` mexanizmi; mijoz `CanMessage` bo'lsa; takror bosishda ikkinchi xabar yo'q).
- [x] Oshpazga "Yangi buyurtma" xabari va `/today`, `/summary`: olib ketish va taksi buyurtmasi belgisi (`cook.order.fulfilment_pickup`, `cook.order.fulfilment_taxi`), xulosada "Olib ketish:" bloki (`cook.summary.pickup_title`), taksi qatorida telefon va manzil.
- [x] Guruh posti: bonus qatorlari olib tashlanadi; (keyingi qadam: bitta "Yetkazish: ..." qatori, hozir doirada emas, §11).

## 9. Test ro'yxati (avval qizil testlar, keyin kod; TDD)

**Domain.Tests**
- [x] `DeliveryRulesTests`: har rejim; shartlar OR (har biri alohida va aralash); chegara qiymatlar (`==` min, `km == max_radius` ruxsat, `>` tashqarida); `round100` o'rtasi; km 0,1 ga yaxlitlash; haversine ma'lum juftlik (±0,05 km); nuqtasiz; olib ketish; taksi + shart = bepul va `CustomerPaysDriver = false`; set = 1 porsiya; umumiy vektorlar JSON.
- [x] `DeliveryTermsRulesTests`: chegaralar, nuqta majburiyligi. `AddressBonusesTests` va `AddressRulesTests` (fee) o'chadi.

**Infrastructure.Tests**
- [x] `OrderService`: delivery/taksi/olib ketish yaratish; oshpaz shartni o'zgartirsa eski buyurtma o'zgarmaydi; manzil/tur/qator o'zgarsa qayta hisob, izoh o'zgarsa qotadi; yopilgandan keyin `order_fulfillment_locked`; tahrirda `ready_at` saqlanadi.
- [x] `MenuCloser`: summa/narx/jami **o'zgarmaydi**, "preparing" va `order_charge` yoziladi, taksi puli ledger'da yo'q, ikkinchi yopish hech narsa qo'shmaydi.
- [x] Migration testi: eski sxemada oshpazlar (kiritilmagan / 0 / >0) → `delivery_terms` kutilgan rejim va `configured_at`; eski buyurtmalar `delivery_fee/discount/total` o'zgarmagan; `legacy_*` jadvallari bor; `addresses.delivery_fee` yo'q; eski shablon kalitlari yo'q, yangilari uz/ru/en bor (`DefaultTemplatesTests`); `Down` ishlaydi.
- [x] Schema/Constraint: `SchemaExpectations` yangilanadi; `orders` CHECK'lari (olib ketish manzilsiz, yetkazish manzilsiz rad etiladi, taksi/olib ketishda fee 0); `delivery_terms` CHECK'lari va `unique (cook_id)`; `CookGraph` yangilanadi; `CookReports` olib ketish (left join).

**Api.Tests**
- [x] `DeliveryTermsEndpointsTests`: GET/PUT, validatsiya, `configured`, impersonation audit; **tenant isolation** (A oshpaz B ning shartini ko'rmaydi/yozmaydi); `CookIsolationTests` probe'lari (`/api/cook/delivery`, `/orders/{id}/ready`, `/complete` boshqa oshpazda 404).
- [x] mijoz profil/`me` testlari: `cook.delivery` bor, **javob matnida kitchen lat/lng yo'q**; manzil `distanceKm`; mavjud preview testlari (GET ishlaydi, buyurtma yozish rad etiladi).
- [x] `CustomerOrderTests`: delivery narx server hisobi (mijoz yuborgan narx e'tiborsiz), `outside_radius`, `pickup_unavailable`, olib ketish manzilsiz, taksi fee 0 va `customer_pays_driver`, bepullik sharti (summa/porsiya/km), narx qotishi, qayta hisob, yopilgandan keyin `order_fulfillment_locked`, ikkita buyurtma bir menyuda yo'q (mavjud qoida), `already_ordered`.
- [x] `OrderEndpointsTests` (Cooks): telefon buyurtmasi (olib ketish, nuqtasiz + qo'lda narx), `ready` idempotent va bot xabari bir marta, `complete`; taksi/olib ketish to'lanmagan summaga va chek/hisobotga to'g'ri kiradi (taksi puli yo'q: `CustomerDebt`, `ReportParityTests`).
- [x] Kuryer: olib ketish va taksi buyurtmalari ro'yxat/havola/`CourierReconciliation`ga kirmaydi.
- [x] Xulosa va bot (`RemindersAndCommandsTests`, `AddressSummaryTests`): olib ketish bloki, taksi belgisi, gift/bonus matni yo'q; `MenuPostTests`: bonus qatorlari yo'q; `/api/cook/bonus-rules` 404; `TodayUpcomingTests`/`SettingsTodayStartTests` yangi shakl; `ErrorCodeTranslationsTests` yangi kodlar; `ImpersonationReadOnlyTests`/`ImpersonationPrivacyTests` yangilanadi.
- [x] Mavjud bonus testlari qayta yoziladi yoki o'chadi: `AddressAndBonusEndpointsTests`, `CloseDeadlinesTests`, `AfterCloseTests`, `CustomerMenuTests`, `CustomerAddressTests`, `CustomerOnboardingTests`, `AdminCookAddressTests`, `GroupSettingsTests`, `MenuPostSetsTests`, `CourierWorld`, `DeadlineWorld`, `ApiSeed`, `StatsSeed`.

**Mini App Vitest**
- [x] `delivery/terms` xulosa jumlalari (har rejim × shart × til; uz/ru/en kalitlari bir xil: `i18n.test.ts` parity testi; admin/landing'dagi `noOfficeWord` qoidalari bonus misollarisiz yangilanadi) va `quote()` umumiy vektorlar bilan.
- [x] `DeliveryScreen`: usul almashganda to'g'ri maydonlar, validatsiya, radius → xarita doirasi (`fakeMaplibre`), WebGL yo'q fallback, jonli preview, saqlash so'rovi tanasi; "Sozlamalar" qatori.
- [x] Savat: tanlov izohdan yuqorida (DOM tartibi), 4 holat (distance/taksi/olib ketish/tashqarida), progress matni, MainButton yo'q tashqarida, so'rov tanasida `fulfillment`, xato kodlari matni; menyu shartlar kartasi; `HistoryScreen` takrorlash; `OrderScreen` olib ketish.
- [x] Oshpaz: buyurtma kartasi belgilari va "Tayyor"/"Berildi", telefon buyurtmasi, "Bugun" sonlari, "Xulosa" olib ketish guruhi; bonus UI yo'qligi (`queryByText`), `BonusRulesScreen` route yo'q; mavjud testlar fixture'lari yangilanadi.
- [x] Admin Vitest (`AddressesTab`), Landing unit/Playwright testlari yangilanadi.

**Playwright e2e (chromium + webkit, 390 va 360 px)**
- [x] "Yetkazish" ekrani maketi (forma maydonlari kartadan chiqmaydi, gorizontal scroll yo'q), savat 4 holati, menyu kartasi; `english.e2e`, `receipt.e2e`, `landingShots.e2e` mock'lari yangilanadi.

**CI/qo'lda**
- [x] `dotnet test`, `npm test/lint/build` (bundle chegarasi: asosiy 250 KB, xarita chunk 300 KB), `test:e2e`, landing/admin build; PR'da oldin/keyin skrinshotlar va iPhone Telegram qo'lda tekshiruv ro'yxati (o'zbekcha).

## 10. Xavflar (kuzatish uchun)

- [x] **Ofis mijozlari narxi o'zgaradi** (umumiy manzil narxi va bonuslar yo'qoladi): release'dan oldin hisobot va owner xabarnomasi (§2).
- [x] **`orders.address_id` nullable**: ~25 joy guruhlaydi/join qiladi (kuryer, xulosa, hisobotlar, bot, admin buyurtmalar, `OwnerBot`, `CookReports`). Har biri null'ga mos qilinadi, testlar §9. Muqobil (olib ketish uchun soxta `Address` qatori) rad etildi: "manzilsiz buyurtma" qarori va maxfiylik qoidalari buziladi.
- [x] **Oshxona nuqtasi maxfiyligi** (oshpazning uyi bo'lishi mumkin): faqat serverda, mijozga faqat `distanceKm`; olib ketish nuqtasi ataylab ommaviy (oshpaz belgilaydi, "oshxona bilan bir xil" tanlovida ogohlantirish).
- [x] **Narx hisobi ikki joyda** (server va Mini App): umumiy test vektorlari; server yakuniy, mijoz yuborgan narx e'tiborsiz.
- [x] **Deploy tartibi**: API va Mini App bitta release'da; eski keshdagi Mini App `deliveryFee`ni kutadi (savat bo'sh/NaN bo'lmasligi uchun Mini App yangi maydon yo'q bo'lsa xatosiz ishlaydi: `delivery` bo'lmasa shartlar kartasi va tanlov ko'rinmaydi, narx 0 ko'rsatilmaydi).
- [x] **Ochiq menyudagi buyurtmalar bonussiz qoladi** (release paytida); tunda release.
- [x] **To'g'ri chiziq masofa** yo'ldan qisqa (daryo, yo'l aylanishi): oshpaz uchun K1da "to'g'ri chiziqda" izohi; keyin marshrut API'si mumkin (§11).
- [x] **Qaytarib bo'lmaydigan o'chirishlar**: `addresses.delivery_fee` qiymatlari tiklanmaydi; `legacy_*` jadvallar bir release saqlanadi.
- [x] Telegram WebView'da `maps.google.com` havolasi: `openLink` orqali ochiladi (mavjud havola uslubi tekshiriladi).

## 11. Doiradan tashqari (keyingi qadamlar)

Quyidagilar **qilinmagan** (ro'yxat sifatida):

- [ ] Yandex/Taxi API integratsiyasi (narx taxmini, avtomatik chaqirish) — taksi hozir faqat belgi va izoh.
- [ ] Marshrut bo'yicha masofa (OSRM/Google), yetkazish vaqt oynalari, tirband soat narxi.
- [ ] Manzil/mijoz bo'yicha alohida shartlar; bir nechta olib ketish nuqtasi; Click/Payme.
- [ ] Guruh postida "Yetkazish: ..." qatori (server tomonda xulosa generatori, uz/ru/en; bonus qatorlarining o'rniga qulay).
- [ ] Taksi/olib ketish bo'yicha alohida hisobot ustunlari, taksi narxini oshpaz kartasida taxmin qilish.
- [ ] `legacy_bonus_*` jadvallarini o'chirish migration'i; "Sodiqlik bonusi" (backlog, boshqa funksiya).

## 12. Hujjatlar va qabul mezonlari (definition of done)

- [x] `docs/SPEC.md`: "Mijoz Mini App'i" 1 va 3 (bonus progressi, narx), "Oshpaz paneli" 2, 5, 7, 10 va yangi "Yetkazish" bandi, "Manzillar va xarita" (umumiy manzil narxi, savatdagi bonus izohi, `default_delivery_fee`), "Telegram bot" (post bonus qatorlari, yangi xabarlar), "Bonuslar, to'lov va to'lanmagan summa" (bonus qismlari chiqadi, bo'lim nomi o'zgaradi), "Super-admin" (manzillar tabi va "Bonus chegarasiga yetish ulushi" metrikasi), "Landing page", "Ma'lumotlar modeli" (`cooks`, `addresses`, `bonus_*`, yangi `delivery_terms`, `orders`), "Background job'lar" (CloseDeadlines'dan bonus), "Qurish tartibi" (19-qadam).
- [x] "Qabul mezonlari": bonus bilan bog'liq bandlar (907, 920, 926, 966, 1022, 1071 atrofi) o'chiriladi/yangilanadi; yangi blok **"Yetkazish shartlari va olib ketish"** (bu SPEC'ning §0–§9 bandlari).
- [x] `CLAUDE.md` (bonus, `default_delivery_fee`, "address_id faqat guruhlash uchun", MenuCloser tavsifi), `docs/HANDOFF.md`, `docs/BOSHLASH-2.md` yangilanadi.
- [x] CI yashil; PR tavsifida shu checklist belgilangan, test hisoboti, oldin/keyin skrinshotlar (390×844 DSF2), o'zbekcha iPhone ro'yxati; PR **merge qilinmaydi** (egasi merge qiladi).
