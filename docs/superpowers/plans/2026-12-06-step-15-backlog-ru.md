# 15-qadam: backlog va rus tili — amalga oshirish rejasi

> **Agent uchun:** vazifalar tartib bilan bajariladi, har birida avval yiqiladigan test, keyin kod (TDD). Checkbox (`- [ ]`) — kuzatish uchun. Egasi tanlovni 2026-12-06 da berdi (A1, A2, B1, B2, B3, B4, C1, C2, D1, D3, D4; B5 o'rniga kuzatuv; E3 — 5.24.1 qoladi; E1b — yo'q). Qarorlar 2026-12-06 da "tavsiya bo'yicha" tasdiqlandi, pastdagi "Egasining aniqliklari" bilan; aniqlik qaror matnidan ustun turadi.
>
> **Ikki PR:** Task 1–12 va 14 — `step-15-backlog-ru` (har vazifa alohida commit); Task 13 (landing `/ru`) — alohida branch `step-15-landing-ru` va alohida PR (egasi ruscha matnni merge'dan oldin o'qiydi).

## Egasining aniqliklari (2026-12-06)

1. **Matn migratsiyalari** (D1, D4) qatorni faqat joriy matn eski standart bilan aynan teng bo'lsa almashtiradi (`WHERE text = <eski standart>`). Tahrirlangan qatorga tegilmaydi, lekin yangilanmagan kalitlar log'ga yoziladi. Amalga oshirish: har matn migratsiyasi o'zgarishlarini bitta ro'yxatda e'lon qiladi (`TemplateTextChange(key, lang, old, new)`); migratsiya `Up` shu ro'yxatdan `UPDATE … WHERE … AND text = old` yasaydi; `DatabaseMigrator` migratsiyadan oldin kutilayotgan migratsiyalarni oladi, keyin ular orasidagi matn migratsiyalari uchun matni `new`ga teng bo'lmagan qatorlarni Warning bilan yozadi ("owner matni saqlandi").
2. **B2.** E'lon tranzaksiyasida Telegram'ga tarmoq so'rovi yo'q — tekshirildi: `PublishAsync` faqat `menu_posts` (`pending`) qatorlarini yozadi, commit qiladi, keyin `MenuPostSignal.Notify()`; postlarni `MenuPostPublisher` commit'dan keyin `BotGateway` orqali yuboradi (`outbox_messages` emas, `menu_posts` navbati — tamoyil bir xil). Taom yozuvlari `SET LOCAL lock_timeout = '5s'` bilan; oshsa (`55P03`) 409 `menu_busy` (Mini App matni bilan), 500 emas. 20 martalik parallel test faqat invariantlarni tekshiradi (500 yo'q, deadlock yo'q, yakuniy narx javobga mos); barqaror bo'lmasa `[Trait("Category", "Concurrency")]`ga chiqariladi va egasiga aytiladi.
3. **D1 — bitta qoida:** qiymat faqat raqam bo'lsa yorliq qo'shiladi, aks holda qiymat o'zgarishsiz ("3" → "3-qavat", "3-qavat" → "3-qavat"). Qoida kirish, qavat va xonadonga (C# va Mini App TS); mo'ljal har doim "mo'ljal: …" (erkin matn, raqam emas). C# va TS formatlovchilari bitta JSON fixture'dan (`tests/fixtures/address-details.json`) tekshiriladi.
4. **B3.** Menyular ekrani hozir faqat sana, deadline vaqti va holatni ko'rsatadi (`MenusScreen.tsx`): boshqa maydon yo'qolmaydi. Qabul mezoni: "ekran avvalgidek ko'rinadi" (Mini App testi qatorlarni tekshiradi).
5. **B4.** `refetchIntervalInBackground: false`: Mini App fonda yoki yopiq bo'lsa so'rov ketmaydi.
6. **C1.** Bekor qilish ham, qabul qilish ham bitta shartli so'rov (`WHERE used_at IS NULL`). Tekshirildi: qabul allaqachon shunday (`UseInviteAsync`); oshpaz taklifidagi `/start` paytidagi `IsInviteOpenAsync` faqat erta javob uchun, ro'yxatdan o'tishni yakuniy shartli `UPDATE` hal qiladi (bekor qilingan bo'lsa qoralama o'chadi, `InvalidInvite`).
7. **A1.** Narx, bot username va kontaktlar ikkala sahifa uchun bitta `landing-config`dan; `hreflang` x-default → `/`; har sahifada o'z canonical'i; alohida PR.
8. **Pilot** → "birinchi oshpazlar" mazmuni; BOSHLASH-2'da "birinchi oshpazlardan nimani kuzatish" ro'yxati qoladi.

**Goal:** rus tilida gaplashadigan oshpaz landing'ni (`/ru`), Mini App'ni, admin panelni va bot matnlarini to'liq ruscha ko'radi va bu testlar bilan himoyalanadi. Backlog'dan tanlangan kichik bandlar yopiladi: R2 xatosi 503, menyu taomini tahrirlash qulf bilan, menyular ro'yxati bitta so'rovda, "Bugun" o'zi yangilanadi, admin taklifini bekor qilish, shablonni standartga qaytarish, bot xulosasidagi manzil tafsilotlari Mini App bilan bir xil, kuryer sahifasida til almashtirgich, mijoz haftalik qarz eslatmasini o'zi o'chiradi. Postlarni yangilash aylanishining davomiyligi kuzatiladi (B5 qachon kerakligini raqam bilan bilish uchun).

**Architecture:**
- **Shablonlar katalogi (C2, A2).** Hozir katalog yo'q: 138 kalit × uz/ru 14 ta migratsiyada (`InsertData`/SQL massivlari) seed qilingan, ba'zilari keyingi migratsiyada yangilangan (`Addresses`). Admin tahriri `cook_id IS NULL` qatorini joyida almashtiradi, oldingi matn faqat `audit_log`da. Yangi: `src/Domain/Platform/DefaultTemplates.cs` — C# katalog (kalit → uz va ru matni, ko'p qatorli matnlar raw string literal bilan). U bir marta toza migratsiya qilingan bazadan skript bilan yaratiladi, keyin qo'lda yuritiladi. Migratsiyalar o'zgarmaydi (tarix). Test toza bazadagi umumiy qatorlar katalog bilan aynan bir xilligini (kalit, til, matn; ikki tomonlama) tekshiradi. Shuning uchun shablon qo'shadigan yoki o'zgartiradigan har yangi migratsiya katalogni ham o'zgartirishi shart, aks holda test yiqiladi. DB'ga ustun qo'shilmaydi (egasining 1-qarori).
- **Matn o'zgarishi faqat tegilmagan qatorga.** D1 va D4 shablon matnlarini migratsiya `UPDATE … WHERE cook_id IS NULL AND key = … AND text = '<eski seed>'` bilan almashtiradi: owner tahrirlagan matn saqlanadi.
- **Landing ikki sahifa, bitta komponentlar to'plami.** `src/pages/index.astro` (uz) va `src/pages/ru/index.astro`; matnlar `src/i18n/{uz,ru}.ts` lug'atlarida (bir xil kalitlar), komponentlar `lang` prop oladi.
- **Qulf tartibi (B2).** Menyu taomiga yozadigan har endpoint avval menyuni `FOR UPDATE` bilan qulflaydi, holatni qulfdan keyin tekshiradi, keyin taomga yozadi (bitta tranzaksiya). E'lon: cook `FOR SHARE` → menyu `FOR UPDATE`; buyurtma: menyu `FOR SHARE` → taomlar. Taom tahriri cook qulfini olmaydi, shuning uchun sikl yo'q.

**Tech Stack:** .NET 10 / EF Core 10 + Npgsql, xUnit v3 + Testcontainers, Sentry; Mini App: React + Vite + Tailwind v4, vitest; admin: React 19 + Astryx 0.7.17 (aniq); landing: Astro, `node --test`, Playwright.

**Spec:** `docs/SPEC.md` — "Qurish tartibi" 15 (backlog ro'yxati), "Landing page" (til), "Texnologiyalar" (MapLibre qatori), "Oshpaz paneli" (4 menyular, 9 hisobotlar — eksport belgisi, 10 sozlamalar), "Mijoz Mini App'i" (6 Profil), "Kuryer" (sahifa tili, xato "Yetkazildi"), "Bonuslar, to'lov va qarz hisobi" (haftalik eslatma, sodiqlik), "Super-admin panel" (14-qadam qarorlari: taklif, shablon), "Background job'lar va texnik talablar" (DebtReminders, UpdateMenuPosts), "Ma'lumotlar modeli" (`cook_customers`, `message_templates`, `invites`), "Qabul mezonlari"; `docs/BOSHLASH-2.md` 15-qadam prompti; `CLAUDE.md`; `docs/HANDOFF.md`.

**Branch:** `step-15-backlog-ru`, `origin/master`dan (`c184a90`, PR #17 merge'idan keyin).

## Muhit holati (2026-12-06)

- `master`da 1–14-qadamlar. PR #15 (test serveri) va PR #2 (Npgsql 11) ochiq, bu qadamga tegmaydi. `master`dagi HANDOFF eskirgan (PR #17 "ochiq" deb yozilgan, aslida 2026-12-05 da merge qilingan): Task 14 da yangilanadi.
- **Allaqachon bor:** Mini App `ru.ts` (576 qator) va admin `ru.ts` (647 qator), ikkalasida kalitlar mosligi testi; bot shablonlari uz/ru 138 tadan, ruscha yetishmagani yo'q (lokal bazada tekshirildi; Cyrillic'siz yagona ruscha matn `owner.errors.item` — faqat placeholder'lar); oshpaz `language` sozlamasi; mijoz profilida til; admin tili brauzer tilidan; kuryer sahifasi oshpaz tilida (`setLanguage(data.language)`).
- **Topilgan kamchiliklar:** Mini App'da qo'lda yozilgan `so'm` (`CustomersScreen.tsx:40`, `CustomerDebtScreen.tsx:20`); bot shablonlari uchun umumiy uz/ru moslik testi yo'q (faqat `bot.location_*`); landing faqat o'zbekcha; bot xulosasida `{value}-kirish`, `{value}-xonadon`, `{value}-qavat` har qanday qiymatga qo'shiladi ("3-qavat" yozilsa "3-qavat-qavat"), Mini App esa "kirish 2", "xonadon 17" va faqat raqamga "4-qavat" yozadi; ruscha `этаж {value}` Mini App'dagi `{value} этаж`dan farq qiladi.
- **"Tez orada"** landing'da qolmagan (10 va 12-qadamlarda olingan) — ish yo'q.
- `cook_customers.reminders_enabled` — deadline eslatmasi (profil), haftalik qarz eslatmasi emas. D4 uchun yangi ustun kerak.
- `BotProvisioner` rasm qadamida `AmazonS3Exception or HttpRequestException`ni ushlaydi: B1 dan keyin `ImageStoreUnavailableException` ham qo'shilishi kerak.
- Testlarda mock kutubxonasi yo'q (NSubstitute/Moq yo'q): soxtalar qo'lda yoziladi.

## SPEC checklist (15-qadam)

**Rus tili (A1, A2)**
- [ ] Landing'ning rus versiyasi `/ru` (SPEC "Landing page": "Til: o'zbek (lotin); rus versiyasi 15-qadamda")
- [ ] Mini App, admin va bot matnlarining rus tarjimasi to'liq ("Qurish tartibi" 15): yetishmagan joylar yopiladi va testlar bilan himoyalanadi
- [ ] Landing ruscha sahifasi ham "Landing page" talablarida: bitta harakat (platforma boti `src_landing`), forma yo'q, title/description/OG, 375 px, 44 px tugmalar, "Tez orada" qoidasi

**Backlog (5-qadam review'idan)**
- [ ] B1: R2'ga yozishda xato bo'lsa (`AmazonS3Exception`, tarmoq) rasm yuklash 500 emas, 503 `images_unavailable`
- [ ] B2: `PATCH /api/cook/menus/{id}/items/{itemId}` bitta tranzaksiyada, menyu `FOR UPDATE` bilan; qulf tartibi CLAUDE.md'da (egasining 2-qarori)
- [ ] B3: `GET /api/cook/menus` N+1 qilmaydi, ro'yxatga faqat sana, holat va deadline
- [ ] B4: "Bugun" ekrani o'zi yangilanadi, "Buyurtmalar" kabi
- [ ] B5 qilinmaydi; o'rniga postlarni yangilash aylanishining davomiyligi log'ga, 20 soniyadan oshsa Sentry ogohlantirishi (dedupe bilan) (egasining 3-qarori)

**Backlog (14-qadamdan)**
- [ ] C1: admin taklifini bekor qilish
- [ ] C2: matn shablonini standartga qaytarish; standart kod katalogida, tasdiqlash oynasi bilan (egasining 1-qarori)

**9–13-qadamlardan qolganlar**
- [ ] D1: bot xulosasidagi qavat qatori Mini App formatlovchisi qoidasi bilan (HANDOFF: "`cook.summary.floor` yangi formatlovchini ishlatmaydi")
- [ ] D3: kuryer sahifasida til almashtirgich (SPEC "Kuryer" → "Sahifa": hozir "almashtirgich yo'q")
- [ ] D4: mijoz haftalik qarz eslatmasini o'zi o'chiradi (10-qadam qarori: "mijozning o'z o'chirishi yo'q (15-qadam backlog)")

**Tanlanmagan bandlar SPEC'da belgilanadi (egasining 4-qarori)**
- [ ] "(backlog: birinchi oshpazlar talabiga qarab)": A3 admin til almashtirgichi, B5 postlarni parallel yangilash, D2 xato "Yetkazildi"ni qaytarish, D5 hisobot eksporti, D6 botda haftalik hisobot, E2 sodiqlik bonusi, E4 bir kunda bir nechta menyu
- [ ] "(deploy qadamida)": E1 xarita tile'lari o'z serverimiz orqali (Caddy va domen yakuniy sozlangach)
- [ ] E1b OpenFreeMap self-host — "qilinmaydi"; E3 MapLibre — "15-qadamda qayta ko'rildi: 5.24.1 qoladi"

## Qabul mezonlari (SPEC'ga "(15-qadam)" belgisi bilan yoziladi)

1. Landing `/ru` 375 px kenglikda gorizontal scroll'siz, tugmalar 44 px dan kichik emas; `<html lang>` mos; ikkala sahifada `hreflang` (uz, ru, x-default) va bir-biriga almashtirgich; ruscha sahifadagi tugmalar ham platforma botini `src_landing` bilan ochadi. (Playwright)
2. Har bir umumiy bot shabloni uz va ru tilida bor, bo'sh emas, placeholder'lari bir xil; ruscha matnda Cyrillic bor (ruxsat ro'yxatidan tashqari); katalog toza migratsiya qilingan bazadagi umumiy shablonlar bilan aynan bir xil (ikki tomonlama). Mini App va admin'ning ruscha lug'atida o'zbekcha bilan bir xil qiymat faqat ruxsat ro'yxatidan; komponentlarda `so'm` qo'lda yozilmagan.
3. "Standartga qaytarish" shu kalit va tilning katalogdagi matnini tiklaydi, `audit_log`da `template.reset` (oldin/keyin); support 403; katalogda yo'q kalit 404.
4. Bekor qilingan taklif havolasi botda "havola yaroqsiz" javobini beradi, oshpaz ham admin ham qo'shilmaydi; ishlatilgan taklifni bekor qilib bo'lmaydi (404); `audit_log`da `invite_revoked`; support 403.
5. R2'ga yozish xatosida rasm yuklash 503 `images_unavailable` qaytaradi, bazadagi rasm o'zgarmaydi.
6. E'lon tranzaksiyasi menyuni qulflab turganda kelgan taom `PATCH`i kutadi va e'londan keyin 409 `price_locked` oladi, narx o'zgarmaydi; qulf 5 soniyadan uzoq ushlansa 409 `menu_busy`; parallel e'lon va `PATCH` hech qachon 500 yoki deadlock bermaydi. E'lon tranzaksiyasida Telegram'ga tarmoq so'rovi yo'q.
7. `GET /api/cook/menus` faqat id, sana, deadline va holatni qaytaradi (bitta so'rov); menyular ekrani avvalgidek ko'rinadi.
8. "Bugun" ekrani buyurtmalar soni va summasini 10 soniyada yangilaydi; Mini App fonda yoki yopiq bo'lsa so'rov ketmaydi.
9. Bot xulosasidagi va Mini App'dagi manzil tafsilotlari bitta qoida bilan (bitta JSON fixture): kirish, qavat va xonadon faqat raqam bo'lsa yorliq oladi ("kirish 2", "4-qavat", "xonadon 17"; "подъезд 2", "4 этаж", "кв. 17"), aks holda o'zgarishsiz ("3-qavat" → "3-qavat"). Matn migratsiyasi owner tahrirlagan shablonga tegmaydi va uni log'ga yozadi.
10. Kuryer sahifasi standart holda oshpaz tilida; almashtirgich bilan tanlangan til shu qurilmada eslab qolinadi; brauzer xotirasi ishlamasa ham sahifa ishlaydi.
11. Haftalik eslatmani o'chirgan mijozga DebtReminders xabar yubormaydi, boshqalarga yuboradi; oshpaz mijoz kartasida buni ko'radi; "Mijoz ko'rinishi" (preview) bu sozlamani o'zgartira olmaydi (403); boshqa mijozning sozlamasiga tegib bo'lmaydi.
12. Postlarni yangilash aylanishining davomiyligi log'da; ketma-ket 3 aylanish 20 soniyadan oshsa bitta Sentry ogohlantirishi ketadi, oddiy aylanishdan keyin qayta qurollanadi.

## Qarorlar (egasi 2026-12-06 da "tavsiya bo'yicha" tasdiqladi; yuqoridagi aniqliklar ustun)

**C2 — shablon katalogi**
1. **Katalog qayerda va qanday.** **Tavsiya:** `src/Domain/Platform/DefaultTemplates.cs`, C# raw string literal'lar bilan (ko'p qatorli bot matnlari JSON'dagi `\n`dan o'qilishi oson). Bir marta toza bazadan skript bilan yaratiladi. Migratsiyalar o'z matnlarini saqlaydi; katalog = "standart" manbai. Test ikkalasini bir-biriga bog'laydi. *Sabab:* migratsiyalar tarix, ularni o'zgartirmaymiz; yangi shablon qo'shganda katalog esdan chiqsa, test yiqiladi.
2. **API.** **Tavsiya:** `POST /api/admin/templates/reset {key, lang}` (Owner). Matn standart bilan bir xil bo'lsa — 200, audit yozilmaydi. `GET /api/admin/templates` har qatorda `defaultText` va `isDefault`ni qaytaradi. *Sabab:* tasdiqlash oynasi nima tiklanishini ko'rsata oladi.
3. **UI.** **Tavsiya:** ro'yxatda tahrirlangan matn yonida "O'zgartirilgan" belgisi; tahrir oynasida "Standartga qaytarish" faqat o'zgartirilgan matnda; tasdiqlash oynasi standart matnni ko'rsatadi ("Qaytarish" / "Bekor qilish").

**C1 — taklifni bekor qilish**
4. **Qanday bekor qilinadi.** **Tavsiya:** ishlatilmagan qator o'chiriladi (`DELETE … WHERE id = @id AND used_at IS NULL`), migratsiya yo'q. `CleanupExpiredLinks` eskirganlarini baribir o'chiradi. Bot noma'lum token uchun eskirgandagi javobni beradi (`platform.invite_invalid`). Taklifni qabul qilish ham `used_at IS NULL` sharti bilan yozadi, shuning uchun bekor qilish va qabul poygasida bittasi yutadi.
5. **Qamrov va joy.** **Tavsiya:** ikkala tur (admin va oshpaz taklifi) bitta "Faol takliflar" kartasida, Sozlamalarda (sahifa faqat owner'ga). Qatorda: tur, kim yaratgan, qachon, qachongacha, "Bekor qilish" (tasdiqlash bilan). Havolaning o'zi qayta ko'rsatilmaydi.

**B2 — qulf**
6. **Qamrov.** **Tavsiya:** `PATCH` bilan birga taom qo'shish va o'chirish (`POST …/items`, `DELETE …/items/{itemId}`) ham shu qoidaga o'tadi: ularda ham "holatni o'qib, keyin yozish" poygasi bor. CLAUDE.md qoidasi: "menyu taomiga yozuv — avval menyu `FOR UPDATE`, holat qulfdan keyin tekshiriladi, keyin taom; taom hech qachon menyudan oldin qulflanmaydi".
7. **Test.** **Tavsiya:** (a) deterministik: test o'z tranzaksiyasida menyuni `FOR UPDATE` qulflaydi va holatni `open` qiladi (e'lon aynan shunday qiladi), `PATCH` yuboriladi va kutishi tekshiriladi (`pg_locks`da kutayotgan qulf), commit'dan keyin 409 `price_locked`, narx eski. Tuzatishdan oldin bu test yiqiladi. (b) haqiqiy HTTP: 20 marta parallel e'lon va `PATCH`; 500 yoki deadlock yo'q, har juftlikda natija izchil.

**B3, B4**
8. **B3 javob shakli.** **Tavsiya:** yangi `MenuListItem(id, date, deadlineAt, status)`, bitta proyeksiya so'rovi. Mini App ro'yxati faqat shu to'rttasini ishlatadi (`MenusScreen.tsx`), shuning uchun ekran o'zgarmaydi.
9. **B4.** **Tavsiya:** "Bugun" `useToday`ni `ORDERS_REFETCH_MS` (10 s) bilan yangilaydi, "Buyurtmalar" bilan bir xil.

**B5 o'rniga kuzatuv (egasining 3-qarori)**
10. **Log.** **Tavsiya:** postli aylanish Information darajasida (`{Posts}` va `{ElapsedMs}`), bo'sh aylanish Debug'da. Aks holda kuniga 2880 ta bo'sh qator chiqadi.
11. **Sentry va dedupe.** Sentry'ning standart log integratsiyasi Warning'ni event qilib yubormaydi (faqat breadcrumb), shuning uchun alohida `CaptureMessage(…, Warning)` kerak. **Tavsiya (7-qadamdagidek):** har sekin aylanish (> 20 s, `MenuPosts:SlowCycleWarning`) — log'da Warning. Sentry'ga **ketma-ket 3 ta** sekin aylanishdan keyin bitta ogohlantirish ketadi va oddiy aylanish bo'lmaguncha boshqasi ketmaydi (jarayon xotirasida). *Sabab:* 7-qadamda ham 3 marta ketma-ket yopilmagan menyu haqida bir marta ogohlantiriladi; bitta 429 sakrashi B5 signali emas. DSN bo'lmasa (test serveri) faqat log qoladi.

**D1**
12. **Qamrov.** **Tavsiya:** qavat bilan birga kirish va xonadon ham Mini App shakliga o'tadi: uz "kirish {value}", "xonadon {value}", ru "подъезд {value}", "кв. {value}"; qavat formatlovchi bilan (faqat raqam bo'lsa "{value}-qavat" / "{value} этаж"). *Sabab:* "{value}-kirish" ham raqam bo'lmagan qiymatda buziladi.

**D3**
13. **Almashtirgich.** **Tavsiya:** sarlavhada "O'z / Рус" segmentli tugma (44 px). Tanlov `localStorage`da (try/catch) va oshpaz tilidan ustun turadi. Faqat sahifa matnlari almashadi; mijozlarga bot xabarlari mijoz tilida qoladi.

**D4 — mijoz eslatmani o'chiradi**
14. **Ma'lumot.** **Tavsiya:** migratsiya `cook_customers.debt_reminders_enabled boolean NOT NULL DEFAULT true`. Yangi route yo'q: mavjud `PATCH /api/customer/profile` maydon oladi (izolyatsiya va preview testlari bu route'ni allaqachon yuradi).
15. **Qachon ko'rinadi.** **Tavsiya:** profildagi kalit faqat oshpaz haftalik eslatmani yoqqan bo'lsa ko'rinadi (`/api/customer/me` oshpaz holatini beradi). *Sabab:* eslatma o'chiq oshpazda bu kalit chalg'itadi.
16. **Qamrov.** **Tavsiya:** faqat haftalik eslatma o'chadi. Oshpaz qo'lda yuboradigan hisob-kitob xabari o'chmaydi (u oshpazning aniq harakati).
17. **Xabarda ko'rsatma.** **Tavsiya:** haftalik eslatma matniga bitta qator qo'shiladi ("Eslatmani Mini App → Profil'da o'chirishingiz mumkin" / ruschasi). U migratsiya bilan faqat tegilmagan qatorga yoziladi va katalogga ham kiradi.
18. **Oshpaz ko'radi.** **Tavsiya:** oshpazning mijoz kartasida "Haftalik eslatmani o'chirgan" belgisi (`GET /api/cook/customers/{id}` yangi maydon). *Sabab:* oshpaz nega xabar ketmaganini biladi.

**A1 — landing `/ru`**
19. **Yo'l va almashtirgich.** **Tavsiya:** `/` — uz, `/ru/` — ru; sarlavhada "Русский" / "Oʻzbekcha" havolasi (44 px). Brauzer tiliga qarab avtomatik yo'naltirish yo'q. *Sabab:* statik Cloudflare Pages; JS yo'naltirish LCP va SEO'ga zarar.
20. **Bot havolasi.** **Tavsiya:** ruscha sahifada ham `?start=src_landing`. Tashriflar Cloudflare Analytics'da yo'l bo'yicha ajraladi, `cooks.source` qiymatlari o'zgarmaydi.
21. **OG rasm.** **Tavsiya:** alohida `og-ru.png` (`npm run og` ikkalasini yaratadi). *Sabab:* Telegram'da ulashilganda rasm matni sahifa tilida chiqadi.
22. **Tarjima.** **Tavsiya:** atamalar Mini App ruscha lug'atidan olinadi (bir xil so'zlar). "Ofis" uz'dagidek faqat misol: "(например, из офиса)". Matnni PR'da egasi o'qib chiqadi (qo'lda sinov ro'yxatida).

**Hujjatlar (egasining 4-qarori bilan bog'liq)**
23. **"Pilot yo'q".** SPEC "Qurish tartibi"da ("pilot 15-qadamdan keyin o'tadi", "3-bosqichni oshpazlarning (pilot) fikriga qarab o'zgartiring"), BOSHLASH-2 (kirish qismi, 1-bo'lim 8-band, 4-bo'lim "Pilot") va HANDOFF'da pilot eslatmalari bor. **Tavsiya:** ularni "birinchi oshpazlar" mazmuniga o'zgartiraman, BOSHLASH-2'ning 4-bo'limi "Birinchi oshpazlar fikri" bo'ladi (`docs/PILOT.md` o'rniga `docs/FEEDBACK.md`). Pilot umuman qolmasa — shunday deng, olib tashlayman.

**Bu qadamda bo'lmaydi:** A3, B5 (faqat kuzatuv), D2, D5, D6, E2, E4 — "(backlog: birinchi oshpazlar talabiga qarab)"; E1 — "(deploy qadamida)"; E1b — qilinmaydi; E3 — 5.24.1 qoladi. NightlyBackup va `deploy/update.sh` — 15-qadamdan keyin (BOSHLASH-2).

## Global Constraints

- TDD: har vazifada avval yiqiladigan test, uning chiqishi yoziladi.
- Yangi `/api/cook/*` route yo'q (B3 mavjud route shaklini o'zgartiradi, `CookIsolationTests` probe'i qoladi). Yangi `/api/customer/*` route yo'q (D4 mavjud `PATCH profile`). Yangi admin route'lar (`/api/admin/templates/reset`, `/api/admin/invites` GET/DELETE) — `Policies.Owner`, support 403 testi; GET'lar `AdminPersonalAddressPrivacyTests`ga avtomatik tushadi.
- Ikki migratsiya: `AddressDetailTexts` (D1) va `CustomerDebtReminderOptOut` (D4, ustun va eslatma matni). Ikkalasi ham shablonni faqat seed matni o'zgarmagan bo'lsa almashtiradi; katalog bir commit'da yangilanadi. `v_cook_daily_stats` o'qiydigan ustunlarga tegilmaydi.
- Pul kodiga tegilmaydi (ledger, to'lov, bonus).
- Mini App: ranglar faqat `@theme` tokenlaridan, ikonalar `Icon.tsx`dan, 44 px kontrollar, i18n uz/ru kalitlari mos. Admin: Astryx 0.7.17 aniq.
- Matnlarda "ofis" yo'q (landing'dagi misoldan tashqari).
- Token, telefon, shaxsiy manzil log va Sentry'ga tushmaydi (B1 logida faqat exception turi va HTTP status; B5 ogohlantirishida faqat sonlar).

## Review Focus

- B2 qulf tartibi: e'lon (cook → menyu), buyurtma (menyu → buyurtma → taomlar), taom tahriri (menyu → taom) bilan sikl yo'qligi.
- C2 katalog bilan seed tengligi testi haqiqatan ikki tomonlama ekanligi (katalogda ortiqcha kalit ham yiqitadi).
- D4: mijoz sessiyasi faqat o'z profilini o'zgartiradi (`CustomerSession.ProfileAsync`); preview 403.
- A1: `/ru` sahifasida o'zbekcha matn qolmaganligi.

---

### Task 1: Shablonlar katalogi va til mosligi testlari (C2 asosi, A2 bot qismi)

**Files:** Create `src/Domain/Platform/DefaultTemplates.cs`, `tools/dev-seed/export-templates.cs` (bir martalik generator, repoda qoladi); Test `tests/Infrastructure.Tests/Migrations/DefaultTemplatesTests.cs`.

- [ ] Yiqiladigan test: toza migratsiya qilingan bazadagi har umumiy qator (kalit, til, matn) katalogda bor va aksincha; katalogdagi har kalitda uz va ru, bo'sh emas, placeholder'lar bir xil (`TemplatePlaceholders.Of`), ruscha matnda Cyrillic (ruxsat ro'yxati: `owner.errors.item`).
- [ ] Generator toza bazadan katalogni yozadi; katalog fayli qo'lda formatlanadi (raw string literal'lar).
- [ ] `DefaultTemplates.TryGet(key, lang, out text)`, `DefaultTemplates.Keys`.

### Task 2: Bot xulosasidagi manzil tafsilotlari (D1) va matn migratsiyalari mexanizmi

**Files:** Create `src/Domain/Addresses/AddressDetailFormat.cs`, `tests/fixtures/address-details.json`, `src/Infrastructure/Persistence/Migrations/TemplateTextChanges.cs` (ro'yxat + `UPDATE` yasovchi), migratsiya `AddressDetailTexts`; Modify `src/Infrastructure/Persistence/DatabaseMigrator.cs` (yangilanmagan kalitlar logi), `src/Api/Deadlines/DeadlineSummary.cs`, `DefaultTemplates.cs`, `web/miniapp/src/ui/address.ts`; Test `tests/Domain.Tests/Addresses/AddressDetailFormatTests.cs`, `web/miniapp/src/ui/address.test.ts` (ikkalasi fixture'dan), `tests/Infrastructure.Tests/Migrations/TemplateTextMigrationTests.cs`, mavjud xulosa testi.

- [ ] Fixture: `{field, lang, value, expected}` qatorlari — "4" → "4-qavat" / "4 этаж"; "3-qavat" → "3-qavat"; "yerto'la" → "yerto'la"; kirish "2" → "kirish 2" / "подъезд 2", "2-kirish" → "2-kirish"; xonadon "17" → "xonadon 17" / "кв. 17"; bo'sh/probel → yo'q.
- [ ] Yiqiladigan testlar: C# va TS formatlovchilari fixture bo'yicha; xulosa matnida "3-qavat-qavat" yo'q.
- [ ] Yiqiladigan migratsiya testi: alohida toza bazada oldingi migratsiyagacha, bitta qatorni "owner" sifatida tahrirlash, keyin migratsiya: tahrirlangani o'zgarmagan, qolganlari yangi; migrator logida tahrirlangan kalit.
- [ ] Migratsiya `cook.summary.entrance|apartment` (uz) va `cook.summary.floor` (ru) matnlarini `WHERE text = <eski>` bilan almashtiradi; katalog shu commit'da; Task 1 testi yashil.

### Task 3: Shablonni standartga qaytarish (C2)

**Files:** Modify `src/Api/Admin/MessageTemplateEndpoints.cs` (`reset`, `defaultText`, `isDefault`), `web/admin/src/pages/settings/TemplatesCard.tsx`, `web/admin/src/api/settings.ts`, admin i18n (uz/ru, `audit.action.template.reset`); Test `tests/Api.Tests/Owner/MessageTemplateEditTests.cs`, `web/admin/src/pages/settings/TemplatesCard.test.tsx`.

- [ ] Yiqiladigan testlar: tahrirlangan matn reset'dan keyin katalog matni, audit `template.reset` oldin/keyin bilan; standart matnda reset — 200, audit yo'q; katalogda yo'q kalit — 404; support — 403; ro'yxatda `isDefault`/`defaultText`.
- [ ] Admin: "O'zgartirilgan" belgisi, oynada "Standartga qaytarish", tasdiqlash oynasi standart matn bilan; vitest.

### Task 4: Taklifni bekor qilish (C1)

**Files:** Modify `src/Api/Admin/InviteEndpoints.cs` (`GET`, `DELETE {id}`), `web/admin/src/pages/settings/SettingsPage.tsx`; Create `web/admin/src/pages/settings/InvitesCard.tsx`; admin i18n (`audit.action.invite_revoked`); Test `tests/Api.Tests/Admin/InviteRevokeTests.cs`, `InvitesCard.test.tsx`.

- [ ] Yiqiladigan testlar: ro'yxatda faqat ishlatilmagan va eskirmaganlar; bekor qilingan `c_`/`i_` havola bilan `/start` — `platform.invite_invalid`, oshpaz ham admin ham yaratilmaydi; ro'yxatdan o'tish o'rtasida bekor qilingan oshpaz taklifi yakunda bog'lanmaydi; ishlatilgan taklif — 404; parallel bekor qilish va qabul — bittasi yutadi; audit `invite_revoked`; support — 403.
- [ ] Bekor qilish bitta shartli `DELETE … WHERE id = @id AND used_at IS NULL` (o'qib-yozish yo'q); 0 qator — 404.
- [ ] Admin karta, tasdiqlash oynasi; vitest.

### Task 5: R2 xatosi 503 (B1)

**Files:** Modify `src/Infrastructure/Images/R2ImageStore.cs`, `ImageStoreUnavailableException.cs` (inner exception), `src/Api/Telegram/Provisioning/BotProvisioner.cs` (catch ro'yxati); Test `tests/Infrastructure.Tests/Images/R2ImageStoreFailureTests.cs`, `tests/Api.Tests/Cooks/DishEndpointsTests.cs`.

- [ ] Yiqiladigan test: `R2ImageStore` lokal soxta S3 endpoint'iga (500 qaytaradigan `HttpListener`) va yopiq portga `PutAsync` — `ImageStoreUnavailableException` (retry 0). Test uchun ichki konstruktor (`AmazonS3Config`).
- [ ] `PutAsync`/`GetAsync` (404 dan boshqa)/`DeleteAsync`: `AmazonServiceException`, `HttpRequestException`, so'rov bekor qilinmagan holdagi timeout → `ImageStoreUnavailableException`; log'da faqat exception turi va status.
- [ ] Api: yuklash 503 `images_unavailable`, taomning rasmi o'zgarmagan; bot rasm qadami ochiq qoladi (mavjud provisioning testi).

### Task 6: Menyu taomiga yozish qulf bilan (B2)

**Files:** Modify `src/Api/Cooks/CookMenuEndpoints.cs` (`PatchItemAsync`, `AddItemAsync`, `DeleteItemAsync`), `CLAUDE.md`; Test `tests/Api.Tests/Cooks/MenuItemLockTests.cs`.

- [ ] Yiqiladigan test (qaror 7a): e'lon qulfi ostida `PATCH` narxi kutadi, keyin 409 `price_locked`, narx eski.
- [ ] Yiqiladigan test: qulf 5 s dan uzoq ushlansa `PATCH` 409 `menu_busy` oladi (500 emas), narx eski.
- [ ] Qaror 7b: 20 × parallel e'lon va `PATCH` — faqat invariantlar (500 yo'q, deadlock yo'q, yakuniy narx javobga mos); barqaror bo'lmasa `Concurrency` kategoriyasi.
- [ ] Bitta tranzaksiya: `SET LOCAL lock_timeout = '5s'` → menyu `FOR UPDATE` → holat → taom; mavjud limit `UPDATE … sold_count <= limit` shu tranzaksiyada; Mini App `code_menu_busy` (uz/ru).
- [ ] CLAUDE.md "Conventions"ga qulf qoidasi (e'lon tranzaksiyasida tarmoq so'rovi yo'qligi bilan).

### Task 7: Menyular ro'yxati bitta so'rovda (B3)

**Files:** Modify `src/Api/Cooks/CookMenuEndpoints.cs` (`ListAsync`, `MenuListItem`), `web/miniapp/src/api/types.ts`, `web/miniapp/src/cook/queries.ts`; Test mavjud menyu testlari, `web/miniapp/src/cook/*.test.tsx`.

- [ ] Yiqiladigan test: ro'yxat elementida faqat `id`, `date`, `deadlineAt`, `status`; tartib (yangisi avval), `from`, 100 chegarasi; izolyatsiya o'zgarmagan.
- [ ] Mini App testi: ekran avvalgidek — har qatorda sana, deadline vaqti, holat belgisi; bosilganda menyu ochiladi.
- [ ] Bitta `Select` proyeksiyasi; Mini App turi `MenuListItem`.

### Task 8: "Bugun" o'zi yangilanadi (B4)

**Files:** Modify `web/miniapp/src/cook/queries.ts`, `web/miniapp/src/cook/screens/TodayScreen.tsx`; Test `web/miniapp/src/cook/today.test.tsx` (yoki mavjud).

- [ ] Yiqiladigan test (soxta taymerlar): 10 s dan keyin ikkinchi `GET /api/cook/today`, yangi son ekranda; ilova fonda (`focusManager.setFocused(false)`) bo'lsa so'rov ketmaydi (`refetchIntervalInBackground: false`).

### Task 9: Postlarni yangilash aylanishini kuzatish (B5 o'rniga)

**Files:** Create `src/Api/Telegram/MenuPosts/SlowCycleMonitor.cs` (sof mantiq), `ISlowCycleAlert` + `SentrySlowCycleAlert`; Modify `MenuPostWorkers.cs` (`MenuPostUpdater`: `TimeProvider.GetTimestamp` bilan o'lchash, log), `MenuPostOptions` (`SlowCycleWarning` = 20 s); Test `tests/Api.Tests/Telegram/SlowCycleMonitorTests.cs` (yoki Domain.Tests).

- [ ] Yiqiladigan test: 3 ketma-ket sekin → bitta alert; 4-sekin → yo'q; oddiy → qayta qurollanadi; yana 3 sekin → alert; 2 sekin + oddiy + 2 sekin → yo'q.
- [ ] Log: postli aylanish Information, bo'sh — Debug, sekin — Warning; Sentry'ga faqat sonlar (posts, elapsed ms).

### Task 10: Kuryer sahifasida til almashtirgich (D3)

**Files:** Modify `web/miniapp/src/courier/CourierPage.tsx`, Mini App i18n (uz/ru); Test `web/miniapp/src/courier/courier.test.tsx`.

- [ ] Yiqiladigan testlar: standart — oshpaz tili; almashtirish matnlarni o'zgartiradi; saqlangan tanlov keyingi ochilishda ustun; `localStorage` xato bersa ham ishlaydi; tugma 44 px (`tokens` qoidasi).

### Task 11: Mijoz haftalik eslatmani o'chiradi (D4)

**Files:** Migratsiya `CustomerDebtReminderOptOut`; Modify `src/Domain/Cooks/CookCustomer.cs`, `src/Api/Customers/{CustomerContracts,CustomerProfileEndpoints}.cs` (+ `me`), `src/Api/Debts/DebtRemindersJob.cs`, oshpaz mijoz kartasi endpoint'i va DTO, `DefaultTemplates.cs`, Mini App profil ekrani va oshpaz mijoz kartasi, i18n; Test `tests/Api.Tests/Deadlines/DebtRemindersTests.cs`, `tests/Api.Tests/Customers/CustomerProfileTests.cs` (yoki mavjud), Mini App testlari.

- [ ] Yiqiladigan testlar: o'chirgan mijozga eslatma yo'q, boshqasiga bor (bir job yurishida); `PATCH profile {debtRemindersEnabled:false}` faqat o'z profilini o'zgartiradi; preview — 403 (`CustomerPreviewTests`); oshpaz kartasida maydon; `me`da oshpaz holati.
- [ ] Mini App: kalit faqat oshpaz eslatmani yoqqanda; oshpaz kartasida belgi.
- [ ] Eslatma matniga ko'rsatma qatori (migratsiya, faqat tegilmagan qator) va katalog.

### Task 12: Mini App va admin ruscha tekshiruvlari (A2 frontend qismi)

**Files:** Modify `web/miniapp/src/cook/screens/{CustomersScreen,CustomerDebtScreen}.tsx`, `web/miniapp/src/i18n/i18n.test.ts`, `web/admin/src/i18n/*.test.ts`; Create `web/miniapp/src/i18n/noHardcodedCurrency.test.ts` (admin uchun ham).

- [ ] Yiqiladigan testlar: komponentlarda `so'm`/`сум` literal yo'q; ruscha qiymat o'zbekcha bilan bir xil faqat ruxsat ro'yxatidan (Mini App: `dishQty`, `lang_uz`, `lang_ru`; admin: texnik atamalar — Hangfire, Webhook, Username, GMV, MRR, Click, Payme, …).
- [ ] Ikki joy i18n kalitiga o'tadi.

### Task 13: Landing `/ru` (A1) — alohida PR, branch `step-15-landing-ru`

Narx, bot username, kontaktlar — bitta `lib/landing-config.ts`dan ikkala sahifaga. `hreflang`: uz → `/`, ru → `/ru/`, x-default → `/`; har sahifada o'z canonical'i (`PUBLIC_SITE_URL` bo'lsa absolyut). SPEC'dagi landing qabul mezoni va "Til" qatori shu PR'da.

**Files:** Create `web/landing/src/i18n/{uz,ru,index}.ts`, `web/landing/src/pages/ru/index.astro`, `web/landing/scripts/og-ru.svg`; Modify hamma `components/*.astro` (`lang` prop), `layouts/BaseLayout.astro` (`lang`, `hreflang`, `og:locale`, `og:locale:alternate`, canonical, skip-link matni), `SiteHeader.astro` (almashtirgich), `scripts/og.mjs`, `lib/landing-config.ts` (FAQ narx matni ikki tilda); Test `web/landing/tests/unit/i18n.test.ts`, `web/landing/tests/landing.spec.ts`.

- [ ] Yiqiladigan unit test: lug'atlar kalitlari mos, bo'sh yo'q, placeholder'lar bir xil.
- [ ] Yiqiladigan Playwright: `/ru` 375 px scroll yo'q, tugmalar ≥ 44 px, `html[lang=ru]`, `hreflang` ikkala sahifada, almashtirgich ikki tomonga, hamma bot havolalari `start=src_landing`, ko'rinadigan matnda `oʻ`/`gʻ` yo'q, "Скоро" yo'q; o'zbekcha sahifa testlari o'zgarmay yashil.
- [ ] `npm --prefix web/landing run og` ikkala rasmni yaratadi.

### Task 14: Hujjatlar, to'liq tekshiruv, PR

- [ ] SPEC: checklist bandlari, 12 ta qabul mezoni "(15-qadam)" bilan, "Qurish tartibi" 15 (bajarildi va qoldirilganlar belgilari), "Landing page" (til), "Kuryer" (sahifa tili), "Texnologiyalar" (MapLibre qayta ko'rildi), "Mijoz Mini App'i" 6 (eslatma), "Bonuslar…" (haftalik eslatma, sodiqlik belgisi), "Background job'lar" (DebtReminders, UpdateMenuPosts kuzatuvi), "Ma'lumotlar modeli" (`cook_customers.debt_reminders_enabled`), "Super-admin panel" (taklifni bekor qilish, standartga qaytarish), pilot eslatmalari → "birinchi oshpazlar" (BOSHLASH-2 4-bo'limi: birinchi oshpazlardan nimani kuzatish ro'yxati, backlog bandlariga talab ham shu ro'yxatda).
- [ ] CLAUDE.md: B2 qulf qoidasi; katalog qoidasi ("shablon qo'shadigan migratsiya `DefaultTemplates`ni ham o'zgartiradi"); landing `/ru` buyrug'i va OG; `MenuPosts:SlowCycleWarning`.
- [ ] HANDOFF: holat (13, 14 merge qilingan), 15-qadam qarorlari, keyingi qadam (NightlyBackup va `update.sh`).
- [ ] `dotnet build`, `dotnet test` (to'liq), `npm --prefix web/{miniapp,admin,landing} run lint|build|test`; chiqishlar PR tavsifida.
- [ ] Tekshiruv prompti (BOSHLASH-2) subagent bilan; topilganlar yiqiladigan test bilan tasdiqlanib tuzatiladi.
- [ ] Maxfiy kalit skani, push, PR, `gh pr checks`.

**Egasining qo'lda sinovi (PR'da):** landing `/ru` ni telefonda o'qib chiqish (tarjima sifati, almashtirgich, bot tugmasi, Telegram'da havola ulashilganda ruscha OG); admin'da shablonni o'zgartirib "Standartga qaytarish"; admin taklifini yaratib bekor qilish va havolani bosib ko'rish; Mini App mijoz profilida haftalik eslatmani o'chirish va oshpaz kartasida belgini ko'rish; kuryer havolasini ochib tilni almashtirish; "Bugun" ekrani ochiq turganda boshqa telefondan buyurtma berish (10 soniyada yangilanadi); deadline xulosasida manzil qatori ("kirish 2, 4-qavat, xonadon 17").
