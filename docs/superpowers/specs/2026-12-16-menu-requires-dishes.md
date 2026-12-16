# "Taom yo'q bo'lsa menyu yaratilmaydi" — SPEC checklist (Sokhib tasdiqlagan, 2026-12-16)

Asos: \`origin/master\` \`7e65b70\` (#57 merge qilingan), kod bo'yicha tekshirilgan. Branch: \`feat/menu-requires-dishes\` (worktree \`/workspace/oshpazim-wt-menu-guard\`).
**Holat:** SPEC va dizayn tasdiqlangan (Sokhib, 2026-12-16, §11a). Dizayn: `/workspace/designs/menu-guard/` (`overview.png`, 6 ta ekran; repoga kiritilmaydi, oldingi SPEC'lar kabi). Keyingi qadam: failing testlar, keyin kod.
Talab (Sokhib, 2026-12-16): "menu yaratishda taomlar hali yaratilmagan bo'lsa menu yarata olmasligi kerak".

## 0. Muammo (kod bo'yicha hozirgi holat)

- **Menyu tabi** (\`web/miniapp/src/cook/screens/MenusScreen.tsx\`): "Oxirgi menyuni nusxalash" va "Yangi menyu" tugmalari har doim chiqadi, oshpazning taomi bormi-yo'qmi tekshirilmaydi.
- **Bugun tabi** (\`web/miniapp/src/cook/screens/TodayScreen.tsx\`, ~176-qator): hech qaysi kunga menyu bo'lmasa "Menyu yo'q" + "Yangi menyu" tugmasi — bu ham taomsiz oshpazga chiqadi. Menyuga ikkinchi kirish yo'li.
- **Yangi menyu formasi** (\`web/miniapp/src/cook/screens/MenuFormScreen.tsx\`): taom bo'lmasa ham ochiladi; "Taomlar" bo'limida faqat \`dishesEmpty\` ("Hali taom yo'q. Birinchi taomni qo'shing") matni, taom qo'shish tugmasi yo'q. "Saqlash" bosilsa bo'sh menyu saqlanadi.
- **\`POST /api/cook/menus\`** (\`CookMenuEndpoints.CreateAsync\`): \`items\` bo'sh yoki \`null\` bo'lsa ham 201 qaytaradi va qoralama yaratadi. \`PUT /api/cook/menus/{id}\` ham qoralamani bo'sh qilib saqlashga ruxsat beradi. \`DELETE .../items/{itemId}\` oxirgi qatorni ham o'chiradi.
- **\`POST /api/cook/menus/{id}/publish\`**: bo'sh menyuni allaqachon rad etadi — 400 \`no_items\` (\`CookMenuRows.CheckPublishableAsync\`), uz matni \`code_no_items\` = "Avval taom qo'shing". Ya'ni oshpaz xatoni faqat e'lon qilishda ko'radi, bo'sh qoralama esa ro'yxatda qolib ketadi.
- **\`POST /api/cook/menus/copy-last\`**: manba menyudagi hamma taom/set arxivlangan bo'lsa, nusxa bo'sh qoralama bo'lib chiqadi (izohda: "it stays a draft and the publish check stops it").
- **Taomlar katalogi**: taom o'chirilmaydi, arxivlanadi (\`Dish.Archived\`; UI'da arxivlanmagani "Faol"). \`GET /api/cook/dishes\` faqat faollarni beradi. Setlar ham arxivlanadi; tarkibida arxivdagi taom bor set yangi menyuga qo'yilmaydi (\`set_has_archived_dish\`).
- **Taomni arxivlash** (\`CookDishEndpoints.SetArchivedAsync\`) mavjud qoralama/menyudagi qatorlarga tegmaydi: qoralamada arxivlangan taom qatori qoladi va hozir e'lon tekshiruvi uni sanaydi.
- **Bot**: oshpaz boti menyu yaratmaydi (\`/menu\` faqat mijozga menyuni ochadi). Menyu yaratadigan bot buyrug'i yo'q.
- **Admin "oshpaz nomidan kirish"**: admin o'sha Mini App va o'sha \`/api/cook/menus\` endpoint'laridan foydalanadi (\`RequireCookTenant\`); menyu yaratish/e'lon qilish taqiqlanganlar ro'yxatida yo'q (\`TenantEndpointExtensions.ImpersonationForbidden\`). Alohida yo'l yo'q, qoida o'zi qo'llanadi.
- Natija: yangi oshpaz (yoki egasiz Ixlos Food, admin taom kiritishidan oldin) bo'sh menyu qoralamasini yaratib, "nega hech narsa chiqmayapti?" holatiga tushadi.

## 1. Qarorlar (tasdiqlangan, §11a)

1. **Menyu yaratish uchun "mos taom"** = kamida bitta **faol (arxivlanmagan) taom**. Arxivdagi taomlar hisobga olinmaydi ("Faol" holati). Setlar alohida hisoblanmaydi: set kamida 2 porsiyali tarkibdan iborat, tarkibdagi taom arxivlansa set menyuga qo'yilmaydi — shuning uchun "faol taom 0, lekin ishlatiladigan set bor" holati amalda uchramaydi; tekshiruvni bitta shartga (\`dishes\` ichida \`!Archived\`) soddalashtiramiz.
2. **Bo'sh menyu qoralamasi endi yaratilmaydi va saqlanmaydi.** \`POST\` va \`PUT\` so'rovida sotiladigan qator bo'lmasa (alohida taom yoki set; faqat yashirin tarkib qatorlari \`listed = false\` yetarli emas) — 400 \`no_items\`. Bu mavjud e'lon tekshiruvi bilan bir xil kod va bir xil matn.
3. **Oshpazda umuman mos taom bo'lmasa** — \`POST\` va \`copy-last\` 400 \`no_dishes\` (yangi kod) qaytaradi. Bu UI'ga "taom qo'shing" holatini ko'rsatish uchun aniq signal; \`no_items\` esa "taom bor, lekin tanlanmagan".
4. **Nusxalash** (\`copy-last\`): mos taom yo'q → \`no_dishes\`; mos taom bor, lekin nusxada birorta sotiladigan qator qolmasa (hammasi arxivlangan) → \`no_items\`, qoralama yaratilmaydi.
5. **Qoralamadan oxirgi qatorni o'chirish** (\`DELETE .../items/{itemId}\`) — ruxsat beriladi (tahrirlash erkin), lekin qoralama ekranida ogohlantirish chiqadi va e'lon \`no_items\` bilan rad etiladi (hozirgidek). Qoralama o'chirilmaydi.
6. **Qoralama bor, keyin hamma taom arxivlangan**: mavjud qoralamalar va menyular o'chirilmaydi va o'zgartirilmaydi. Menyu tabida ro'yxat ko'rinadi, tepada "Avval taom qo'shing" kartasi; yangi menyu va nusxalash tugmalari yashirin. Qoralamani e'lon qilish serverda rad etiladi (§4.4).
7. **Migration yo'q**, ma'lumotlar o'zgarmaydi. Eski bo'sh qoralamalar joyida qoladi; ularni e'lon qilib bo'lmaydi (mavjud \`no_items\`).

## 2. Foydalanuvchi hikoyalari

- Yangi oshpaz sifatida taom qo'shmasdan Menyu tabini ochsam, "Yangi menyu" o'rniga "Avval taom qo'shing" va "Taom qo'shish" tugmasini ko'rmoqchiman, shunda bo'sh menyu yaratib adashib qolmayman.
- Oshpaz sifatida menyuda birorta taom tanlamasdan saqlasam, saqlash paytida aniq xabar olmoqchiman, e'lon paytida emas.
- Admin sifatida egasiz oshpaz (Ixlos Food) nomidan ishlaganda ham xuddi shu qoida ishlashini xohlayman.

## 3. Qabul mezonlari (checklist)

**UI — Menyu tabi**
1. [ ] Oshpazda faol taom 0 ta bo'lsa (taom umuman yo'q yoki hammasi arxivda), Menyu tabida "Oxirgi menyuni nusxalash" va "Yangi menyu" tugmalari **chiqmaydi**.
2. [ ] O'rniga bo'sh holat: "Avval taom qo'shing" sarlavhasi, qisqa izoh va "Taom qo'shish" tugmasi; tugma yangi taom formasini ochadi (\`{ name: 'dish' }\`).
3. [ ] Faol taom 0, lekin menyular (eski qoralama/menyular) bor bo'lsa, menyular ro'yxati ko'rinadi, tepada 2-banddagi karta; qatorga bosilsa menyu ochiladi.
4. [ ] Kamida bitta faol taom bo'lsa, Menyu tabi hozirgidek (ikkala tugma, ro'yxat).
5. [ ] Taomlar ro'yxati yuklanayotganda tugmalar "miltillab" chiqmaydi (yuklanish holati), so'rov xato bo'lsa \`ErrorText\` va qayta urinish.

**UI — Bugun tabi**
6. [ ] Bugun tabidagi "Menyu yo'q" + "Yangi menyu" bloki: faol taom 0 bo'lsa, "Yangi menyu" o'rniga "Taom qo'shish" tugmasi (yoki Menyu tabiga olib boruvchi yo'l — dizaynda).

**UI — yangi menyu formasi va qoralama**
7. [ ] \`menu-new\` to'g'ridan-to'g'ri ochilsa (orqaga qaytish, eski havola) va faol taom 0 bo'lsa, forma o'rniga 2-banddagi bo'sh holat.
8. [ ] Formada birorta taom yoki set belgilanmasa, "Saqlash" so'rov yubormaydi va formada "Menyuga kamida bitta taom qo'shing" xabari chiqadi (yoki server \`no_items\` xabari ko'rsatiladi).
9. [ ] Qoralama ekranida (\`MenuScreen\`) sotiladigan qator qolmasa, e'lon bo'limi ustida "Menyuda taom yo'q" ogohlantirishi va "Tahrirlash" yo'li; e'lon urinishi \`code_no_items\` matnini ko'rsatadi.
10. [ ] Barcha yangi matnlar uz/ru/en da (\`i18n/*.ts\`), \`i18n.test.ts\` o'tadi.

**Backend**
11. [ ] \`POST /api/cook/menus\`: oshpazda faol taom 0 → **400** \`{"code":"no_dishes"}\`, menyu yaratilmaydi.
12. [ ] \`POST /api/cook/menus\`: faol taom bor, lekin sotiladigan qator yo'q (\`items\` yo'q, \`[]\`, yoki faqat \`listed:false\` qatorlar) → **400** \`{"code":"no_items"}\`.
13. [ ] \`PUT /api/cook/menus/{id}\` (qoralama yoki rejalashtirilgan): sotiladigan qator qolmasa → **400** \`no_items\`, menyu o'zgarmaydi.
14. [ ] \`POST /api/cook/menus/copy-last\`: faol taom 0 → **400** \`no_dishes\`; nusxada sotiladigan qator qolmasa → **400** \`no_items\`; ikkala holatda ham qoralama yaratilmaydi.
15. [ ] \`POST /api/cook/menus/{id}/publish\`: menyudagi sotiladigan qatorlarning hammasi arxivlangan taom/set bo'lsa → **400** \`no_items\` (qoralama e'lon qilinmaydi).
16. [ ] 11–15 dagi hamma javoblar \`ProblemDetails\` + \`code\`, hech qachon 5xx emas; mavjud tekshiruvlar tartibi (sana, \`menu_exists\`, \`item_kind\` va h.k.) o'zgarmaydi — yangi tekshiruv mavjud validatsiyadan keyin.
17. [ ] \`sets\` usulidagi faqat setli menyu va \`mixed\` menyu avvalgidek yaratiladi va e'lon qilinadi (regressiya yo'q).
18. [ ] Admin "oshpaz nomidan kirish" (yozish sessiyasi) orqali yuborilgan so'rovlar ham 11–15 qoidalariga bo'ysunadi; faqat o'qish sessiyasi avvalgidek 403 \`impersonation_read_only\`.
19. [ ] Boshqa oshpazning taomlari hisobga olinmaydi (tenant filtri; izolatsiya testi).

## 4. API va validatsiya o'zgarishlari

| Endpoint | Hozir | Taklif |
|---|---|---|
| \`POST /api/cook/menus\` | bo'sh \`items\` → 201 qoralama | faol taom 0 → 400 \`no_dishes\`; sotiladigan qator yo'q → 400 \`no_items\` |
| \`PUT /api/cook/menus/{id}\` | bo'sh qilib saqlash mumkin | sotiladigan qator yo'q → 400 \`no_items\` |
| \`POST /api/cook/menus/copy-last\` | bo'sh nusxa qoralama bo'lishi mumkin | faol taom 0 → 400 \`no_dishes\`; nusxa bo'sh → 400 \`no_items\` |
| \`POST /api/cook/menus/{id}/publish\` | qatorlar soni bo'yicha \`no_items\` | + sotiladigan qatorlar arxivlangan bo'lsa \`no_items\` |
| \`DELETE /api/cook/menus/{id}/items/{itemId}\` | oxirgi qatorni o'chiradi | o'zgarmaydi (UI ogohlantiradi, e'lon rad etadi) |

Fayllar:
- \`src/Api/Cooks/CookMenuEndpoints.cs\` — \`CreateAsync\`, \`UpdateAsync\`, \`CopyLastAsync\`, \`PublishAsync\`.
- \`src/Api/Cooks/CookMenuRows.cs\` — umumiy yordamchi: \`HasActiveDishAsync(db)\` va \`HasSellableRow(plan)\` / \`CheckPublishableAsync\` ichida arxivni hisobga olish.
- \`src/Api/Cooks/CookProblems.cs\` — o'zgarmaydi (\`BadRequest(code, title)\` yetarli).
- Xato kodlari: \`no_items\` (mavjud), \`no_dishes\` (yangi). Javob tanasi hozirgi kabi inglizcha \`title\`; Mini App \`code\` bo'yicha o'z matnini ko'rsatadi.

### 4.1 "Sotiladigan qator" ta'rifi
Rejalashtirilgan qatorlar ichida kamida bitta set qatori yoki \`listed = true\` taom qatori. Usul bo'yicha to'liqlik (\`sets\`/\`mixed\`/\`separate\`) saqlashda tekshirilmaydi — u avvalgidek faqat e'londa (\`mixed_needs_both\` va h.k.).

### 4.2 Tekshiruv tartibi (POST)
Mavjud \`Validate\` (sana, yetkazish oralig'i) → \`menu_exists\` → \`PlanAsync\` (taom/set validatsiyasi) → **yangi**: sotiladigan qator yo'q bo'lsa, faol taom bormi? yo'q → \`no_dishes\`, bor → \`no_items\`. Shunda noto'g'ri taom id'si avvalgidek o'z xatosini beradi.

### 4.3 copy-last
\`no_previous_menu\` (404) avvalgidek birinchi; keyin yangi tekshiruvlar.

### 4.4 Publish va arxiv
\`CheckPublishableAsync\` hozir qatorlarni arxiv holatisiz sanaydi. Taklif: taom qatori faqat taomi faol bo'lsa, set qatori faqat set faol va tarkibida arxivdagi taom bo'lmasa sanaladi. Rejalashtirilgan menyuni ochadigan fon ishi (\`MenuPostSender.OpenScheduledAsync\`) qatorlarni qayta tekshirmaydi — bu holat §6.6 da, doiradan tashqari.

## 5. UI joylari (fayl yo'llari)

- \`web/miniapp/src/cook/screens/MenusScreen.tsx\` — bo'sh holat, tugmalarni yashirish.
- \`web/miniapp/src/cook/screens/TodayScreen.tsx\` — "Menyu yo'q" blokidagi "Yangi menyu".
- \`web/miniapp/src/cook/screens/MenuFormScreen.tsx\` — taomsiz holat; hech narsa tanlanmaganda saqlashni to'xtatish.
- \`web/miniapp/src/cook/screens/MenuScreen.tsx\` — bo'sh qoralama ogohlantirishi.
- \`web/miniapp/src/cook/queries.ts\` — \`useDishes()\` (faol taomlar) mavjud; alohida API kerak emas. Yangi komponent: \`NoDishesState\` (\`web/miniapp/src/cook/\` yoki \`ui/\`).
- \`web/miniapp/src/i18n/uz.ts\`, \`ru.ts\`, \`en.ts\` — yangi kalitlar: \`menuNeedsDishesTitle\` ("Avval taom qo'shing"), \`menuNeedsDishesHint\`, \`menuNoItems\` ("Menyuga kamida bitta taom qo'shing"), \`code_no_dishes\` ("Avval taom qo'shing"). \`addDish\` ("Taom qo'shish") mavjud.
- Admin panel (\`web/admin\`): o'zgarish yo'q (oshpaz nomidan kirish Mini App'ni ochadi).

## 6. Chekka holatlar

1. **Faqat arxivdagi taomlar**: faol taom 0 deb hisoblanadi; bo'sh holat izohi arxivdagilarni tiklash mumkinligini aytishi mumkin (dizaynda).
2. **Faqat setlar bilan ishlaydigan oshpaz**: set uchun tarkibidagi taomlar faol bo'lishi kerak, shuning uchun faol taom bor.
3. **Qoralama bor, keyin hamma taom arxivlangan**: ro'yxat qoladi, yangi menyu/nusxa yashirin; qoralamani tahrirlashda katalog bo'sh; e'lon \`no_items\` (4.4).
4. **Qoralamadan oxirgi qator o'chirildi**: qoralama qoladi, ogohlantirish, e'lon \`no_items\`.
5. **Nusxada hamma taom arxivlangan**: \`no_items\`, bo'sh qoralama yaratilmaydi; UI \`code_no_items\` ni ko'rsatadi.
6. **Rejalashtirilgan menyu**: rejalashtirilgandan keyin qatorlar o'chirilishi yoki taom arxivlanishi mumkin; fon ishi ochishda tekshirmaydi → bo'sh menyu ochilishi mumkin. Doiradan tashqari, alohida backlog.
7. **Arxivlangan taom qatori qolgan e'lon qilingan menyu**: o'zgarmaydi (mavjud xatti-harakat).
8. **Eski bo'sh qoralamalar** (deploy'dan oldin yaratilgan): joyida qoladi; tahrirlab saqlashda endi kamida bitta qator kerak.
9. **Parallel so'rovlar**: tekshiruv va saqlash orasida taom arxivlansa, qoralama yaratiladi; e'lon 4.4 bilan to'xtatadi. Qulf qo'shilmaydi.
10. **Faqat o'qish impersonatsiyasi**: yozishlar avvalgidek 403.

## 7. Bog'liq ma'lum xato (bu qadamda tuzatilmaydi)

Yangi menyu formasi sanani **ertangi kunga**, deadline'ni sozlamadagi standart yoki **11:00** ga qo'yadi (\`MenuFormScreen\`: \`addDays(tashkentToday(), 1)\`, \`hhmm(settings.defaultDeadline) || '11:00'\`). Oshpaz sanani bugunga o'zgartirsa va 11:00 o'tgan bo'lsa, saqlash o'tadi (server \`Validate\` faqat sanani tekshiradi, deadline vaqtini emas), xato faqat e'londa chiqadi: 409 \`deadline_passed\` ("Qabul vaqti o'tib ketgan"). Taklif: alohida kichik o'zgarish — bugungi sana tanlansa va deadline o'tgan bo'lsa formada ogohlantirish, yoki saqlashda 400.

## 8. Test rejasi (avval failing testlar)

**Backend** (\`tests/Api.Tests/Cooks/MenuEndpointsTests.cs\`, \`MenuSetsTests.cs\`):
1. Taomsiz oshpaz \`POST /api/cook/menus\` (bo'sh va taomli tana) → 400 \`no_dishes\`, \`daily_menus\` da qator yo'q.
2. Taomli oshpaz \`POST\` \`items\` yo'q / \`[]\` → 400 \`no_items\` (hozir 201 — qizil).
3. \`PUT\` qoralamani bo'sh qilish → 400 \`no_items\`, eski qatorlar saqlanadi.
4. \`copy-last\`: hamma taom arxivlangan → 400 \`no_dishes\`; manbadagi taomlar arxivlangan, lekin boshqa faol taom bor → 400 \`no_items\`.
5. Qoralama yaratildi, undagi taom arxivlandi, \`publish\` → 400 \`no_items\`.
6. Faqat arxivdagi taomlari bor oshpaz → \`no_dishes\`.
7. \`sets\` va \`mixed\` menyular avvalgidek yaratiladi/e'lon qilinadi.
8. Yozish impersonatsiyasi bilan \`POST\` → xuddi shu 400; faqat o'qish → 403.
9. Boshqa oshpazning faol taomi hisobga olinmaydi.
10. Mavjud testlarni moslash: \`Publish_Rejections\` bo'sh qoralamani \`POST\` bilan yaratadi (145-qator) — bo'sh qoralama DB'ga to'g'ridan-to'g'ri yoziladi; \`MenuSetsTests\` 201/210-qatorlardagi bo'sh \`sets\`/\`mixed\` qoralamalar ham shunday; \`no_items\` e'lon testi saqlanadi (oxirgi qatorni o'chirish orqali).

**Frontend** (\`web/miniapp/src/cook/menus.test.tsx\`, \`today.test.tsx\`):
11. Faol taom 0: Menyu tabida ikkala tugma yo'q, "Avval taom qo'shing" va "Taom qo'shish" bor; tugma taom formasiga olib boradi.
12. Faol taom 0 va menyular bor: ro'yxat + karta.
13. Faol taom bor: hozirgi ko'rinish.
14. Bugun tabida taomsiz holat.
15. \`menu-new\` taomsiz ochilsa bo'sh holat; hech narsa tanlanmagan saqlash so'rov yubormaydi.
16. Bo'sh qoralama ekranida ogohlantirish.

Buyruqlar: \`dotnet test --project tests/Api.Tests\`, \`cd web/miniapp && npm test && npm run build && npm run lint\`.

## 9. Doiradan tashqari

- §7 dagi bugungi sana/deadline xatosi.
- Rejalashtirilgan menyuni fon ishi ochishda qayta tekshirish (6.6).
- Arxivlangan taomni mavjud qoralamalardan olib tashlash.
- Eski bo'sh qoralamalarni tozalash.
- "Har bir taomga bonus" funksiyasi (alohida SPEC, \`feat/cook-bonus\`).
- Bot va admin panelda o'zgarish (kerak emas).

## 10. Koddan oldin dizayn screenshot'i kerak bo'lgan ekranlar

1. Menyu tabi — faol taom yo'q, menyular ham yo'q: "Avval taom qo'shing" + "Taom qo'shish".
2. Menyu tabi — faol taom yo'q, lekin eski menyular/qoralamalar bor.
3. Bugun tabi — menyu yo'q va taom yo'q holati.
4. Yangi menyu formasi — to'g'ridan-to'g'ri ochilgan, taom yo'q; va formada hech narsa tanlanmagan saqlash xatosi.
5. Qoralama menyu ekrani — sotiladigan qator qolmagan holatdagi ogohlantirish.

Har bir ekran uz tilida, iPhone o'lchamida; faqat o'qish impersonatsiyasida tugmalar holati ham ko'rsatiladi.

## 11. Ochiq savollar (faqat Sokhib hal qiladi) — javoblar §11a da

1. **Bo'sh qoralama umuman taqiqlansinmi?** Taklif: **ha** — saqlashda kamida bitta taom yoki set (400 \`no_items\`). Muqobil: qoralama bo'sh bo'lishi mumkin, faqat taomsiz oshpazga taqiq.
2. **Setlar "taom" hisoblanadimi?** Taklif: alohida hisoblanmaydi — kamida bitta **faol taom** yetarli va zarur (set baribir faol taomlardan tuziladi).
3. **Bugun tabidagi "Yangi menyu" ham shu qoidaga kirsinmi?** Taklif: **ha**, bir xil bo'sh holat.

## 11a. Qabul qilingan qarorlar (Sokhib, 2026-12-16)

1. Bo'sh qoralama menyuni saqlash — **taqiqlanadi**: saqlash uchun kamida 1 ta taom yoki set shart (400 `no_items`). §1.2, §3.8, §3.12, §3.13 shunga mos.
2. Setlar — **alohida hisoblanmaydi** (standart qabul qilindi): menyu yaratish uchun kamida bitta **faol** (arxivlanmagan) taom kerak; arxivdagi taomlar hisobga olinmaydi.
3. Bugun tabidagi "Yangi menyu" — **shu qoidaga kiradi** (standart qabul qilindi): faol taom 0 bo'lsa, "Yangi menyu" o'rniga "Avval taom qo'shing" holati va "Taom qo'shish".
4. Dizayn screenshot'lari (`/workspace/designs/menu-guard/`, 6 ta ekran) va dizayn qarorlari — **tasdiqlandi** (Sokhib, 2026-12-16):
   - Menyu tabi, Bugun tabi va to'g'ridan-to'g'ri ochilgan "Yangi menyu" — bitta "Avval taom qo'shing" kartasi (taom belgisi, izoh, "Taom qo'shish" → yangi taom formasi); hamma taom arxivda bo'lsa izoh "Barcha taomlaringiz arxivda…".
   - Bugun tabida taom yo'q bo'lsa "Menyu yo'q" qatori ko'rinmaydi (karta sarlavhasi yetarli).
   - Hech narsa tanlanmagan "Saqlash" — so'rov yuborilmaydi, ro'yxat ostida qizil xato "Menyuga kamida bitta taom yoki set qo'shing".
   - Qoralamada sotiladigan qator yo'q — sariq ogohlantirish "Menyuda taom yo'q", alohida tugmasiz (yuqoridagi "Tahrirlash" bor), bo'sh "Taomlar" bo'limi yashiriladi; "E'lon qilish" faol qoladi, server `no_items` xabarini ko'rsatadi.
