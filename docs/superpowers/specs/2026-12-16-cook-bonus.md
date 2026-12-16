# "Har bir taomga bonus" — bonus katalogi va menyudagi taomga biriktirish (SPEC checklist, v2, 2026-12-16)

Asos: `origin/master` `7e65b70` (#57 merge qilingan), kod bo'yicha tekshirilgan. Branch: `feat/cook-bonus` (alohida worktree).
**Holat:** v2 **tasdiqlangan** (Sokhib, 2026-12-16 14:15; rasm bo'yicha tuzatish 14:16). v1 (oshpaz sozlamalaridagi bitta "portion_bonus" matni, dizaynlar `/workspace/designs/cook-bonus/`) **bekor qilindi**; uning nusxasi `/workspace/designs/cook-bonus-v2/_spec-v1-superseded.md` da. v2 dizaynlari: `/workspace/designs/cook-bonus-v2/`.
Til eslatmasi: kodda "bonus" so'zi ilgari manzil bonuslari (19-qadamda olib tashlangan, `legacy_bonus_*`) va backlog'dagi "Sodiqlik bonusi" uchun ishlatilgan. Yangi jadvallar `bonus_items`, `menu_item_bonuses`, `order_item_bonuses` — `legacy_*` bilan to'qnashmaydi.

## 0. Muammo

- Ixlos Food ~55 ta taomni 40 000 so'mdan sotadi; har bir porsiyaga tekin non, salat va qahva qo'shiladi. Hozir bu har bir taom tavsifiga ("Non, salat va qahva bilan") yozilgan: 55 ta joyda takror, savatda, buyurtmada, oshpaz xulosasida va guruh postida ko'rinmaydi.
- v1 da bonus oshpaz sozlamasidagi bitta matn edi. Sokhib (2026-12-16) boshqa modelni tanladi: bonuslar **alohida katalog elementlari**, va **har bir taomga (va setga) menyu yaratishda alohida biriktiriladi**. Sabab: bonus kunga va taomga qarab farq qilishi mumkin (bugun qahva, ertaga kompot); oshpaz qadoqlashda har bir bonusni alohida sanaydi ("Non × 9, Salat × 9, Qahva × 7").

## 1. Qarorlar

**Sokhib qarorlari (2026-12-16):**
1. Bonuslar — Taomlar bo'limida "Taomlar | Setlar" yonidagi uchinchi tab **"Bonuslar"**da yaratiladigan alohida katalog elementlari.
2. Menyuga biriktirilgan bonus **har bir taomga alohida** tanlanadi (har bir taom/set qatori uchun).
3. Yangi menyuda bonus **oxirgi menyudan avtomatik** qo'yiladi, o'zgartirish mumkin.

**Sokhib qarorlari (2026-12-16 14:15–14:16, ochiq savollarga javob):** bonusga **rasm ixtiyoriy** ("Rasm qo'yish ixtiyoriy bo'lsin"); e'lon qilingan menyuda bonus **narx kabi qotadi**; hamma qatorda bonus bir xil bo'lsa menyu tepasida "Har bir porsiyaga: …" **ham chiqadi**.

**Qolgan qarorlar (v2 SPEC va dizaynlar bilan birga tasdiqlangan, 14:15):**
4. **Bonus elementi:** nom (1–30 belgi), **ixtiyoriy rasm**, faol/arxiv. **Narx yo'q**: bonus tekin, alohida sotilmaydi. Rasm taom rasmi bilan aynan bir xil ishlaydi: `PUT/DELETE /api/cook/bonuses/{id}/photo`, multipart `file`, `ImageUploads` (800 px WebP, metadata'siz, 10 MB gacha, jpeg/png/webp), R2 papkasi `cooks/{cookId}/bonuses`, URL `ImageUrls` (img.preppa.uz), almashtirilgan rasm o'chiriladi. Yangi bonusda tanlangan rasm bonus saqlangandan keyin yuklanadi (taom formasi kabi). Rasm oshpaz panelidagi "Bonuslar" ro'yxatida va formada ko'rinadi; rasmsiz bonusda bosh harf plitkasi (`DishThumb` kabi). **Mijoz tomoni faqat matn** ("+ Non, salat, qahva" kartada va savatda); buyurtma nusxasi faqat nomni saqlaydi.
5. **Nom noyob** (bir oshpazda, katta-kichik harf farqisiz, arxivdagilar bilan ham): bir xil "Non" ikki marta bo'lsa, tanlash va sanash chalkashadi. Arxivdagi nom bilan yaratishga urinish → 409 `bonus_archived_exists` ("arxivdan tiklang").
6. **Cheklovlar:** bitta menyu qatoriga ko'pi bilan **5** bonus; bir oshpazda ko'pi bilan **30** bonus elementi (arxivdagilar bilan).
7. **Setlar** ham bonus oladi (Sokhib v1 da "set ham bonus oladi" degan): set qatoriga tanlangan bonuslar har set porsiyasiga beriladi. Set tarkibidagi taomlarning o'z bonuslari setga **meros bo'lmaydi**.
8. **Yashirin porsiya qatorlari** (faqat set tarkibidagi taomning limiti, `listed = false`) bonus olmaydi.
9. **"Hammasiga qo'llash"**: formada bonus chiplarini tanlab "Hammasiga qo'llash" bosilsa, menyudagi barcha **belgilangan** qatorlar (setlar va alohida taomlar) shu tanlovni oladi; keyin har birini alohida o'zgartirish mumkin. Hech narsa tanlanmasa, tugma "Hammasidan olib tashlash" bo'lib ishlaydi.
10. **Avtomatik to'ldirish (yangi menyu):** formada taom/set **belgilanganda**, uning bonuslari shu taom/set oxirgi marta chiqqan menyudan (sana bo'yicha eng oxirgi, bekor qilinmagan menyu; yangi menyu sanasidan oldingi) olinadi. Hech qachon chiqmagan taom — bonussiz. Server `GET /api/cook/bonus-defaults` bilan har bir taom/set uchun oxirgi tanlovni beradi.
11. **"Oxirgi menyudan nusxa" (copy-last):** manba menyudagi har bir qatorning bonuslari nusxalanadi.
12. **Arxivlash:** arxivlangan bonus yangi tanlovlarda ko'rinmaydi. **Qoralama va rejalashtirilgan** menyularda u biriktirilgan bo'lsa, formada ogohlantirish bilan ko'rinadi ("Arxivda — e'lon qilishda olib tashlanadi") va **e'lon qilishda olib tashlanadi**. E'lon qilingan/ochiq menyular va buyurtmalar o'zgarmaydi. Nusxa va avtomatik to'ldirish arxivlangan bonusni olmaydi. Tiklansa, bonus yana tanlanadi.
13. **E'lon qilingan (ochiq) menyu:** narx kabi, bonuslar e'lon qilingandan keyin o'zgarmaydi (Sokhib tasdiqladi). Ochiq menyuga keyin qo'shilgan taom/set avtomatik to'ldirish qoidasi bo'yicha bonus oladi (§12 savol 2).
14. **Buyurtma nusxasi:** buyurtma yaratilganda (mijoz yoki oshpaz telefon buyurtmasi, `OrderService.PlaceAsync`) har bir buyurtma qatori uchun o'sha menyu qatorining bonuslari `order_item_bonuses`ga **nom nusxasi** bilan yoziladi. Bonus keyin qayta nomlansa yoki arxivlansa, eski buyurtmalar o'zgarmaydi. Buyurtma tahriri (miqdor) nusxani o'zgartirmaydi; tahrirda yangi qo'shilgan qator o'sha paytdagi menyu qatori bonuslarini oladi.
15. **Mijozga ko'rsatish qoidasi:**
    - Har bir taom va set kartasida narx ostida kichik yashil "+ Non, salat, qahva" (shu qatorning bonuslari, oshpaz tanlagan tartibda). Bonussiz qatorda hech narsa yo'q.
    - Menyudagi **barcha** sotiladigan qatorlar (setlar + alohida taomlar) **bir xil va bo'sh bo'lmagan** bonus to'plamiga ega bo'lsa, qo'shimcha ravishda menyu tepasida "Har bir porsiyaga: Non, salat, qahva" qatori chiqadi (Sokhib tasdiqladi; Ixlos holati: mijoz menyuni ochishi bilan ko'radi). Bonuslar qatorlar bo'yicha farq qilsa yoki biror qatorda bonus bo'lmasa, tepa qatori chiqmaydi — faqat kartalardagi yozuv.
    - Sabab: kartadagi yozuv har doim to'g'ri (bonus taomga qarab farq qilishi mumkin); tepa qatori faqat hammaga bir xil bo'lganda rost gapiradi.
    - "Barcha taomlar" katalogi menyuga bog'liq emas, bonus ko'rsatmaydi.
16. **Savat:** har bir qator ostida "+ Non, salat, qahva"; summalar oldidan "Bonuslar: Non × 3, Salat × 3, Qahva × 2" (har bonus uchun, uni oladigan qatorlar `qty` yig'indisi). Buyurtma ekrani — buyurtma nusxasi bo'yicha xuddi shunday.
17. **Oshpaz:** "Xulosa" oshxona ro'yxati oxirida "Bonuslar: Non × 9, Salat × 9, Qahva × 7"; qadoqlash ro'yxatida har buyurtma ostida "+ Non × 3, Salat × 3, Qahva × 3" (shu buyurtma bo'yicha); "Buyurtmalar" ro'yxatida va buyurtma tahrirlash formasida xuddi shu. Bot deadline xulosasi, `cook.new_order`, `cook.late_order` — xuddi shu qatorlar.
18. **Guruh menyu posti:** barcha qatorlar bir xil bonusli bo'lsa — sarlavha ostida bitta "Har bir porsiyaga: …" qatori (kesilmaydi). Aks holda har bir qator ostida "  + Non, salat" qatori; bu qatorlar foto izohi chegarasida (1024) set tarkibi qatorlari bilan birga birinchi bo'lib tashlanadi.
19. **Sozlamalar ekranida bonus maydoni yo'q** (v1 dagi `cooks.portion_bonus` olib tashlandi). Admin panelda bonus UI yo'q. Egasiz oshpaz (Ixlos) bonuslarini owner "Oshpaz nomidan kirish → O'zgartirish bilan" orqali kiritadi; support faqat o'qiydi.
20. **Bonus nomi tarjima qilinmaydi** (taom nomlari kabi); atrofidagi yorliqlar uz/ru/en.

## 2. Foydalanuvchi hikoyalari

**Oshpaz**
- Bonuslarimni (Non, Salat, Qahva) bir marta Taomlar → Bonuslar'da yarataman.
- Menyu yaratayotganda har bir taomga qaysi bonuslar kelishini tanlayman; hammasi bir xil bo'lsa "Hammasiga qo'llash" bilan bir bosishda qo'yaman.
- Yangi menyuda kechagi tanlovlarim o'zi qo'yilgan bo'ladi, faqat o'zgarganini tuzataman.
- Xulosada "Non × 9, Salat × 9, Qahva × 7" ni ko'rib, har birini alohida sanab qadoqlayman.

**Mijoz**
- Menyuda har bir taom ostida unga tekin keladigan narsalarni ko'raman; hammaga bir xil bo'lsa, menyu tepasida ham ko'raman.
- Savatda va buyurtmamda bonuslarni ko'raman.

## 3. Qabul mezonlari (checklist)

**Bonus katalogi (API)**
- [ ] 1. `GET /api/cook/bonuses?archived=false|true` — oshpazning bonuslari, yaratilgan tartibda: `{ id, name, archived, photoUrl }`; `GET /api/cook/bonuses/{id}` — bittasi.
- [ ] 2. `POST /api/cook/bonuses { name }` — nom trim va ichki bo'shliqlar siqiladi; 1–30 belgi; aks holda 400 `ValidationProblem` `name`. Bir xil nom (harf registrisiz) → 409 `bonus_exists`; arxivdagi bilan bir xil → 409 `bonus_archived_exists`. 30 tadan ortiq → 409 `bonus_limit`.
- [ ] 3. `PUT /api/cook/bonuses/{id} { name }` — qayta nomlash, xuddi shu tekshiruvlar. Eski menyular nomi yangilanadi (ular `bonus_item_id` orqali o'qiydi); buyurtma nusxalari eski nomda qoladi.
- [ ] 4. `POST /api/cook/bonuses/{id}/archive` va `/restore`. O'chirish (DELETE) yo'q. Rasm: `PUT /api/cook/bonuses/{id}/photo` (multipart `file`) va `DELETE /api/cook/bonuses/{id}/photo` — taom rasmi bilan bir xil (`ImageUploads` 800 px WebP, R2 `cooks/{cookId}/bonuses/…`; fayl yo'q → 400 `file_required`, rasm emas → 400, R2 yo'q → 503 `images_unavailable`; almashtirilgan/o'chirilgan rasm R2'dan o'chiriladi).
- [ ] 5. Boshqa oshpazning bonusi → 404. Support "faqat o'qish" impersonation sessiyasi yoza olmaydi; owner "O'zgartirish bilan" sessiyasi yoza oladi (egasiz oshpaz uchun).

**Menyu (API)**
- [ ] 6. `POST /api/cook/menus` va `PUT /api/cook/menus/{id}` (qoralama/rejalashtirilgan): har bir `items[]` da `bonusIds?: long[]`. `bonusIds` yo'q (`null`) bo'lsa — §1.10 avtomatik to'ldirish; `[]` — bonussiz; ro'yxat — aynan shu bonuslar (tartib saqlanadi).
- [ ] 7. Tekshiruvlar: 5 tadan ortiq → 400 `bonusIds`; takror id → 400; boshqa oshpazniki yoki yo'q id → 400 `bonus_not_found`; arxivlangan id ni yangi tanlash → 400 `bonus_archived` (qoralamada allaqachon biriktirilgan arxivlangan bonus saqlanishi mumkin, §1.12). Yashirin porsiya qatorida (`listed: false`) `bonusIds` → 400.
- [ ] 8. `PUT` qoralama qatorlarini o'chirib qayta yozadi (`CookMenuRows.DeleteAllAsync`); bonuslar yangi qatorlarga payload bo'yicha yoziladi, yetim `menu_item_bonuses` qolmaydi.
- [ ] 9. `GET /api/cook/menus/{id}`: har bir qatorda `bonuses: [{ id, name, archived }]`.
- [ ] 10. `POST /api/cook/menus/{id}/items` (ochiq menyuga taom/set qo'shish): `bonusIds` yo'q bo'lsa avtomatik to'ldirish.
- [ ] 11. `POST /api/cook/menus/copy-last`: har bir nusxalangan qator manba qatorining bonuslarini oladi, arxivlanganlari tushib qoladi.
- [ ] 12. `GET /api/cook/bonus-defaults`: `{ dishes: { [dishId]: bonusIds[] }, sets: { [setId]: bonusIds[] } }` — har biri oxirgi marta chiqqan (yangi menyu sanasidan oldingi, bekor qilinmagan) menyudagi tanlov; arxivlanganlar chiqarib tashlanadi.
- [ ] 13. E'lon qilishda qoralamadagi arxivlangan bonuslar biriktirmalari o'chiriladi.
- [ ] 14. E'lon qilingan menyuda bonuslarni o'zgartirish yo'q (v1): `PATCH /items/{itemId}` `bonusIds`ni qabul qilmaydi.

**Buyurtma nusxasi**
- [ ] 15. Buyurtma yaratilganda har bir `order_items` qatori uchun menyu qatori bonuslari `order_item_bonuses (order_item_id, bonus_item_id, name, position)` ga yoziladi.
- [ ] 16. Bonus keyin qayta nomlansa/arxivlansa yoki menyu o'zgarsa, eski buyurtma nusxasi o'zgarmaydi; `client_request_id` takrori nusxani qayta yozmaydi.
- [ ] 17. Buyurtma tahririda miqdor o'zgarsa nusxa qoladi; yangi qo'shilgan qator o'sha paytdagi menyu bonusi bilan yoziladi.
- [ ] 18. Migration'dan oldingi buyurtmalarda nusxa yo'q → bonus qatori yo'q.

**Oshpaz Mini App**
- [ ] 19. Taomlar ekranida "Taomlar | Setlar | Bonuslar" segmenti; "Bonuslar"da ro'yxat (rasm yoki bosh harf plitkasi, nom, holat belgisi), "Bonus qo'shish", bo'sh holat matni, "Arxivni ko'rsatish".
- [ ] 20. Bonus formasi: "Nomi" maydoni (maxLength 30), ixtiyoriy "Rasm" (`PhotoPicker`; yangi bonusda saqlangandan keyin yuklanadi, yuklash xato bo'lsa bonus saqlangan qoladi va xabar chiqadi), izoh "Bonus tekin beriladi va alohida sotilmaydi"; tahrirlashda "Arxivlash"/"Tiklash"; nom xatolari (band, arxivda bor) maydon ostida.
- [ ] 21. Menyu formasi (yangi/tahrirlash): har bir **belgilangan** set va taom ostida "Bonuslar" chiplari (ko'p tanlov); 5 tadan ortiq tanlashga urinish → chip tanlanmaydi va izoh "Ko'pi bilan 5 ta bonus".
- [ ] 22. Bonuslar bo'lsa, formada "Hammasiga qo'llash" bloki: chiplar + "Hammasiga qo'llash" tugmasi; hech biri tanlanmagan bo'lsa "Hammasidan olib tashlash".
- [ ] 23. Yangi menyuda taom belgilanganda uning chiplari `bonus-defaults` bo'yicha oldindan tanlanadi; oshpaz o'zgartira oladi; belgini olib qayta qo'ysa, o'zgartirilgan tanlov saqlanadi.
- [ ] 24. Qoralamada arxivlangan bonus biriktirilgan bo'lsa, chip "Arxivda" belgisi va ogohlantirish bilan ko'rinadi.
- [ ] 25. Faol bonus yo'q bo'lsa, menyu formasida bonus chiplari va "Hammasiga qo'llash" ko'rinmaydi (forma avvalgidek).
- [ ] 26. Menyu ekrani (qoralama va ochiq): har bir qator ostida "+ Non, salat, qahva" (faqat o'qish).
- [ ] 27. "Buyurtmalar" ro'yxatida buyurtma ostida "+ Non × 3, Salat × 3, Qahva × 3" (nusxa bo'yicha); buyurtma tahrirlash formasida xuddi shu.
- [ ] 28. "Xulosa": oshxona ro'yxati oxirida "Bonuslar: Non × 9, Salat × 9, Qahva × 7"; qadoqlash ro'yxatida har buyurtma ostida (olib ketish ham) shu buyurtma bonuslari.

**Mijoz Mini App**
- [ ] 29. Menyu: har bir taom va set kartasida narx ostida "+ Non, salat, qahva" (shu qator bonuslari).
- [ ] 30. Barcha sotiladigan qatorlar bir xil bo'sh bo'lmagan bonusli bo'lsa, menyu tepasida "Har bir porsiyaga: Non, salat, qahva"; aks holda tepa qatori yo'q.
- [ ] 31. Savat: har qator ostida "+ …"; summalar oldidan "Bonuslar: Non × 3, …". Yetkazish va olib ketishda bir xil.
- [ ] 32. Mijoz buyurtma ekrani: nusxa bo'yicha qator bonuslari va "Bonuslar: …" jami. Bekor qilingan buyurtmada ham (tarix).
- [ ] 33. Hech bir qatorda bonus bo'lmasa, 29–32 dagi yangi elementlar yo'q.

**Bot va guruh posti**
- [ ] 34. Bot deadline xulosasi: 28 bilan bir xil qatorlar, oshpaz tilidagi yorliq bilan.
- [ ] 35. `cook.new_order` va `cook.late_order`: "Bonuslar: Non × 3, Salat × 3, Qahva × 3" qo'shiladi (yangi shablon kaliti; mavjud matnlar o'zgarmaydi).
- [ ] 36. Guruh posti: §1.18 qoidasi; umumiy qator kesilmaydi; 1024 izoh chegarasida avval bonus qatorlari va set tarkibi tashlanadi.
- [ ] 37. Bonus o'zgarganda chiqqan ochiq postlar darhol yangilanmaydi (e'lon qilingan menyuda bonus o'zgarmaydi, §1.13).

**Umumiy**
- [ ] 38. Yangi matnlar uz/ru/en (Mini App i18n va `message_templates`, `DefaultTemplates` qayta generatsiya).
- [ ] 39. Ranglar faqat theme token'lardan, ikonkalar `Icon.tsx`dan; bonus nomi faqat matn.
- [ ] 40. Narx, summa, yetkazish narxi, porsiya limitiga bonus ta'sir qilmaydi.
- [ ] 41. `docs/SPEC.md` yangilanadi (Taomlar katalogi, menyu formasi, Mijoz Mini App'i, xulosa, menyu posti, ma'lumotlar modeli).

## 4. Ma'lumotlar modeli va migration (`BonusItems`)

- `bonus_items`: `id`, `cook_id` (FK cooks), `name text` (CHECK `char_length(name) BETWEEN 1 AND 30`), `photo_key text NULL` (R2 kaliti, `dishes.photo_key` kabi), `archived bool default false`, `created_at`. Unique index `ux_bonus_items_cook_name` on (`cook_id`, `lower(name)`).
- `menu_item_bonuses`: `menu_item_id` (FK `daily_menu_items` **ON DELETE CASCADE** — qoralama `PUT` qatorlarni o'chirib qayta yozadi), `bonus_item_id` (FK `bonus_items` ON DELETE RESTRICT), `cook_id`, `position smallint`. PK (`menu_item_id`, `bonus_item_id`).
- `order_item_bonuses`: `order_item_id` (FK `order_items` ON DELETE CASCADE), `bonus_item_id` (FK RESTRICT, faqat tarix uchun), `cook_id`, `name text` (nusxa), `position`. PK (`order_item_id`, `bonus_item_id`).
- Entitylar: `BonusItem`, `MenuItemBonus`, `OrderItemBonus` — hammasi `ICookOwned`, global tenant filter; `TenantFilterCoverageTests` o'tadi.
- Mavjud ma'lumot o'zgarmaydi. `Down`: uchala jadvalni o'chiradi.
- `message_templates` yangi kalitlar (uz/ru/en): `menu_post.portion_bonus` ("Har bir porsiyaga: {bonuses}"), `menu_post.item_bonus` ("  + {bonuses}"), `cook.summary.bonuses` ("Bonuslar: {bonuses}"), `cook.summary.order_bonuses` ("+ {bonuses}"), `cook.order.bonuses` ("Bonuslar: {bonuses}."). `{bonuses}` = "Non × 9, Salat × 9" yoki postda nomsiz "Non, salat".

### 4a. Amalga oshirishdagi farqlar (2026-12-16)

- Bog'lovchi jadvallarda kompozit PK o'rniga surrogat `id` PK + unique index (`menu_item_id, bonus_item_id`), (`order_item_id, bonus_item_id`): loyihadagi tenant testlari (`CookGraph`) har bir qatorni `Id` orqali tekshiradi. Uchala jadvalda `created_at` bor (sxema konvensiyasi).
- FK'lar CASCADE emas, RESTRICT (loyiha konvensiyasi, `ModelConventionTests`): qoralama qatorlari va buyurtma qatorlari o'chirilishidan oldin bog'lamalar kodda aniq o'chiriladi. Kompozit FK (`x_id, cook_id`), `order_items`ga `(id, cook_id)` alternate key qo'shildi.
- Shablon kalitlari 5 ta emas, 3 ta: `menu_post.portion_bonus`, `cook.summary.bonuses`, `cook.order.bonuses`. Postdagi "  + …" va qadoqlashdagi "  + Non × 2" qatorlari kodda quriladi (uchala tilda bir xil matn).
- Bonus nomlari oshpaz yozganicha chiqadi ("+ Non, Salat, Qahva"), dizayndagi kabi kichik harfga o'tkazilmaydi.
- `GET /api/cook/bonus-defaults` `?date=yyyy-MM-dd` oladi (shu sanadan oldingi oxirgi menyu).
- Yangi va kech buyurtma xabarida "Bonuslar: …." birinchi qatordan keyin yangi qatorda; oshxona matni oxiriga "\n\nBonuslar: …" qo'shiladi (kech buyurtmadagi "Oshxona jami endi" ham).

## 5. API o'zgarishlari

| Endpoint | O'zgarish |
|---|---|
| `GET/POST /api/cook/bonuses`, `GET/PUT /api/cook/bonuses/{id}`, `POST …/archive`, `POST …/restore`, `PUT/DELETE …/photo` | yangi (`CookBonusEndpoints`) |
| `GET /api/cook/bonus-defaults` | yangi: har taom/set uchun oxirgi tanlov |
| `POST /api/cook/menus`, `PUT /api/cook/menus/{id}`, `POST /api/cook/menus/{id}/items` | `items[].bonusIds` |
| `GET /api/cook/menus/{id}` | `items[].bonuses` |
| `GET /api/customer/menus/{id}`, `/today` | `items[].bonuses: string[]` (nomlar, tartibda) |
| `GET /api/customer/orders…`, joylash javobi | `items[].bonuses: string[]` (nusxa) |
| `GET /api/cook/menus/{id}/orders` | `items[].bonuses` (nusxa) |
| `GET /api/cook/menus/{id}/summary` | qadoqlash qatorlarida `bonuses`; javobda `bonuses: [{ name, qty }]` jami |

Bonus jami (har bonus nomi bo'yicha son) frontend va serverda bir xil qoida: qator bonuslari × qator `qty`, nom bo'yicha yig'indi; tartib — bonus yaratilgan tartib (nusxada `position`).

## 6. UI joylari (fayl yo'llari)

**Oshpaz Mini App**
- `web/miniapp/src/cook/screens/DishesScreen.tsx` — "Bonuslar" tabi; yangi `BonusScreen.tsx` (forma); `cook/routes.ts`, `cook/CookApp.tsx` — yangi `bonus` route; `cook/queries.ts`.
- `web/miniapp/src/cook/screens/MenuFormScreen.tsx`, `web/miniapp/src/ui/DishPick.tsx` — qator ostidagi bonus chiplari; "Hammasiga qo'llash" bloki.
- `web/miniapp/src/cook/screens/MenuScreen.tsx` — qator ostida bonus (faqat o'qish).
- `web/miniapp/src/cook/screens/OrdersScreen.tsx`, `OrderFormScreen.tsx`, `SummaryScreen.tsx`.
- Yangi `web/miniapp/src/ui/BonusChips.tsx` (ko'p tanlov chiplari) va `ui/bonusText.ts` (ro'yxat va jami matni).

**Mijoz Mini App**
- `customer/screens/MenuScreen.tsx` (tepa qatori sharti), `customer/DishCard.tsx`, `customer/SetCard.tsx`, `customer/screens/CartScreen.tsx`, `customer/screens/OrderScreen.tsx`, `api/customerTypes.ts`.

**Backend**
- `src/Domain/Menus/{BonusItem,MenuItemBonus}.cs`, `src/Domain/Orders/OrderItemBonus.cs`; konfiguratsiyalar; migration `BonusItems`.
- `src/Api/Cooks/CookBonusEndpoints.cs`, `CookMenuEndpoints.cs`, `CookMenuRows.cs` (bonuslarni yozish, nusxa), `CookOrderEndpoints.cs`, `MenuSummaryResponse.cs`.
- `src/Api/Customers/CustomerContracts.cs`, `CustomerMenuEndpoints.cs`, `CustomerOrderEndpoints.cs`.
- `src/Infrastructure/Orders/OrderService.cs` (nusxa).
- `src/Api/Deadlines/DeadlineSummary.cs`, `CookNotifications.cs`; `src/Api/Telegram/MenuPosts/MenuPostRenderer.cs` (`Fit`).
- `src/Domain/Platform/DefaultTemplates.cs` + shablonlar migratsiyasi.

## 7. Chekka holatlar

- **Bonus nomi bo'sh / uzun:** 1–30; bo'shliqlar siqiladi.
- **Bir xil nom:** 409; katta-kichik harf farqi hisobga olinmaydi.
- **Arxivlangan bonus:** §1.12.
- **Bonus qayta nomlandi:** menyular yangi nomni ko'rsatadi; buyurtmalar nusxadagi eski nomni. Jamida nusxa nomi bo'yicha guruhlanadi.
- **Taom menyudan olib tashlandi:** uning bonus biriktirmalari cascade bilan o'chadi.
- **Set:** set qatorining o'z bonuslari; tarkibidagi taom bonuslari qo'shilmaydi. Set porsiyasi × bonus.
- **Yashirin porsiya qatorlari:** bonus yo'q.
- **"Faqat set" menyusi:** setlar bonus oladi, qoida bir xil.
- **Yangi taom (hech qachon menyuda bo'lmagan):** bonussiz boshlanadi.
- **Oxirgi menyuda taom bonussiz edi:** bonussiz keladi (ataylab olib tashlangan bo'lishi mumkin).
- **Ochiq menyuga qo'shilgan taom:** avtomatik to'ldirish.
- **Eski buyurtmalar:** nusxa yo'q, bonus qatori yo'q.
- **Tillar:** nom tarjima qilinmaydi; yorliqlar uz/ru/en.
- **Ixlos ma'lumoti:** chiqqandan keyin "Non", "Salat", "Qahva" bonuslari yaratiladi, 55 taom tavsifidan "Non, salat va qahva bilan" olib tashlanadi, joriy/kelgusi menyularda biriktiriladi (ma'lumot ishi).

## 8. Test rejasi (avval failing testlar)

**Domain (unit)** — `tests/Domain.Tests/Menus/BonusRulesTests.cs`: nom normalizatsiya va uzunlik; jami hisoblash (set qatori × qty, nom bo'yicha); "hammasi bir xil" sharti.

**API integratsiya** (`tests/Api.Tests`)
- Yangi `Cooks/BonusEndpointsTests.cs`: CRUD, arxiv/tiklash, nom tekshiruvlari, 409 lar, limit, tenant 404, impersonation.
- `Cooks/MenuEndpointsTests.cs` / `MenuSetsTests.cs`: `bonusIds` saqlash, `PUT` qayta yozishda yetim qolmasligi, 5 limit, arxivlangan, yashirin qator, defaults, copy-last, e'lon qilishda arxivlanganni olib tashlash, ochiq menyuga qo'shish.
- `Customers/CustomerOrderTests.cs`: nusxa, qayta nomlash/arxivdan keyin o'zgarmaslik, tahrir.
- `Customers/CustomerMenuTests.cs`: `items[].bonuses`.
- `Deadlines/SetSummaryTests.cs`: "Bonuslar:" jami va qadoqlash qatorlari; `new_order`/`late_order`.
- `Telegram/MenuPostTests.cs`: bir xil bonus → bitta qator; farqli → qator ostida; 1024 chegara.

**Frontend** (`web/miniapp`, vitest)
- Taomlar "Bonuslar" tabi, bonus formasi.
- Menyu formasi: chiplar, 5 limit, "Hammasiga qo'llash", defaults bilan oldindan tanlash, arxiv ogohlantirishi, bonus yo'q holat.
- Mijoz menyu: karta yozuvi, tepa qatori sharti (bir xil / farqli / bir qismi bonussiz).
- Savat va buyurtma: qator bonuslari va jami.
- Oshpaz buyurtmalar, tahrirlash, xulosa.
- i18n testlari.

## 9. Doiradan tashqari (v1)

- Bonus narxi; mijoz tomonida bonus rasmi; pullik qo'shimchalar; mijoz bonusni olib tashlashi ("salatsiz").
- E'lon qilingan menyuda bonuslarni o'zgartirish.
- Taom katalogida taomning "standart bonuslari" (menyudan tashqari).
- Admin panel, kuryer sahifasi, hisobotlar.
- Oshpaz sozlamalaridagi bonus matni (v1 modeli, bekor qilindi).

## 10. Jarayon

SPEC tasdig'i → dizayn screenshot'lari tasdig'i → failing testlar → kod → mustaqil review → PR (`staging`ga) + yashil CI + oldin/keyin screenshot'lar + o'zbekcha iPhone/Telegram qo'lda test ro'yxati → Sokhib testi → Sokhib merge.

## 11. Dizayn ekranlari (`/workspace/designs/cook-bonus-v2/`)

1. **T1** Taomlar → "Bonuslar" tabi ro'yxati.
2. **T2** Yangi bonus formasi; **T3** bonusni tahrirlash (arxivlash bilan).
3. **M1** Yangi menyu formasi: har bir taom/set ostida bonus chiplari, "Hammasiga qo'llash".
4. **C1** Mijoz menyusi: kartalarda "+ …"; **C1s** hammasi bir xil bo'lganda tepa qatori bilan.
5. **C3** Savat (qator bonuslari + "Bonuslar:" jami).
6. **C4** Mijoz buyurtmasi.
7. **K1** Oshpaz "Buyurtmalar" va buyurtma tahrirlash.
8. **K2** "Xulosa": "Bonuslar: Non × 9, …" va qadoqlash.
9. **B1** Bot xulosasi (B1a), yangi/qo'shimcha buyurtma (B1b), guruh posti: hamma taomda bir xil bonus (B1c) va bonuslar har xil (B1d).
(S1 sozlamalar ekranlari bekor qilindi.)

## 12. Ochiq savollar

Yo'q. Sokhib javoblari (2026-12-16 14:15–14:16):
1. **Bonusga rasm:** ixtiyoriy (§1.4).
2. **E'lon qilingan menyuda bonusni o'zgartirish:** yo'q, narx kabi qotadi (§1.13).
3. **Hamma qatorda bonus bir xil bo'lsa tepa qatori:** ha, kartalardagi yozuv bilan birga (§1.15).
