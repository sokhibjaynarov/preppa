# Oshpazim — 2-bosqich: Claude Code bilan qurish

2-bosqich (9–15-qadamlar) va xavfsiz deploy (NightlyBackup, `update.sh`) birinchi oshpazlar ulanishidan oldin quriladi. Qadamlar 1-bosqichdagidek o'tadi. 15-qadam va deploy'dan keyin birinchi oshpazlar platformada ishlay boshlaydi; ularning fikri (4-bo'lim) 3-bosqich rejasiga ta'sir qiladi. Production qoidalari (2-bo'lim) birinchi oshpazlar ishlay boshlagandan keyin majburiy.

Tartib SPEC "Qurish tartibi"dagidek, o'zgarmaydi: 9 manzillar, 10 qarzlar, 11 billing, 12 hisobotlar, 13 kuryer, 14 to'liq admin panel, 15 backlog va rus tili, 16 — 3-bosqich.

## 1. Har bir qadam qanday o'tadi

1. `/clear` qiling, Claude yangi branch ochadi.
2. Qadamning promptini yuboring (3-bo'lim).
3. Claude SPEC'dan checklist va qarorlar bilan reja ko'rsatadi. Qarorlarga javob bering. Ishonchingiz komil bo'lmasa, rejani claude.ai'dagi chatga tashlang, birga ko'rib chiqamiz.
4. Claude kodni avval test yozib, keyin quradi (TDD).
5. Tekshiruv promptini yuboring (pastda).
6. Kamchiliklar tuzatiladi, PR ochiladi, CI yashil bo'ladi.
7. Dev stack'da Telegram orqali qo'lda sinaysiz.
8. Merge qilasiz. Production'ga chiqarish 2-bo'limdagi qoidalar bilan: ular birinchi oshpazlar ishlay boshlagandan keyin majburiy; undan oldingi birinchi production deploy ham xuddi shu ehtiyotkorlik bilan (kechki vaqt, zaxira, tekshiruv) qilinadi.

Tekshiruv prompti (har qadamdan keyin):

```
Subagent orqali shu qadamdagi o'zgarishlarni docs/SPEC.md bilan solishtir: shu qadamga tegishli har bir talab bajarilganmi va "Qabul mezonlari"dagi tegishli bandlarning testi bormi. Faqat to'g'rilikka ta'sir qiladigan kamchiliklarni yoz, uslubga oid izohlarni o'tkazib yubor. Har bir kamchilikni avval yiqiladigan test bilan tasdiqla.
```

## 2. Production'ga chiqarish qoidalari

Bu qoidalar birinchi oshpazlar ishlay boshlagandan keyin majburiy. 9-qadamdagi `offices` → `addresses` qayta nomlash bitta migratsiyada qoladi (SPEC qarori: production'da hali foydalanuvchi yo'q).

- **Vaqt:** deploy faqat kechqurun, yetkazish tugagandan keyin (masalan, 18:00 dan keyin). 08:00–14:00 oralig'ida hech narsa o'zgartirilmaydi: bu vaqtda oshpazlar menyu chiqaradi, mijozlar esa buyurtma beradi.
- **Zaxira:** har bir deploy'dan oldin baza zaxiralanadi.
- **Migratsiyalar orqaga mos bo'ladi:** ustunni o'chirish yoki uning nomini o'zgartirish ikki alohida deploy'ga bo'linadi. Bu qoida CLAUDE.md'ga deploy qadamida yoziladi va birinchi oshpazlar ishlay boshlagandan keyin amal qiladi.
- **Deploy'dan keyin 5 daqiqalik tekshiruv:** `/stats`, test oshpaz bilan test menyu va bitta buyurtma.

## 3. Qadamlar bo'yicha promptlar

Tartib yuqoridagidek. Har bir promptni o'zgartirmasdan yuboring.

### 9-qadam: manzillar

Branch: `step-9-addresses`.

```
docs/SPEC.md'dagi "Manzillar va xarita" bo'limini, "Mijoz Mini App'i" (onboarding, savat, profil), "Oshpaz paneli" (7-band "Manzillar" va "Xulosa"dagi xarita), "Landing page" (matn "manzil"ga almashadi) va "Qabul mezonlari"dagi "Manzillar va xarita" bandlarini o'qi. docs/HANDOFF.md'dagi "9-qadam uchun kodni o'rganish natijalari"ni ham o'qi: hajm, fayllar va tuzoqlar shu yerda. 9-qadamni bajar. Branch: step-9-addresses.
- "Ofis" o'rniga yagona tushuncha — manzil: umumiy (`shared`, oshpaz yaratadi, guruhlarga bog'lanadi, bonus chegaralari faqat shu manzillarda) va shaxsiy (`personal`, mijoz o'zi yaratadi; telefon mijozinikini oshpaz kiritadi, nuqta ixtiyoriy). UI'da (uz va ru i18n, `message_templates`) "ofis" so'zi qolmaydi. Landing matni "manzil"ga almashadi, ofis misol sifatida qoladi. Masalan: "Jamoaviy bonus: bitta manzildan (masalan, ofisdan) 10 ta buyurtma bo'lsa, yetkazish tekin". (19-qadamda manzil bonuslari va manzil narxi olib tashlandi: oshpazning yagona yetkazish shartlari, olib ketish; `docs/superpowers/specs/2026-12-09-step-19-delivery-terms.md`.)
- Kodda `offices` va unga bog'liq hamma narsa (jadval, ustunlar, entity'lar, endpoint'lar, rate limit nomlari) `addresses`ga bitta migratsiya bilan qayta nomlanadi: production'da hali foydalanuvchi yo'q.
- Buyurtma manzil maydonlarini `orders.address_snapshot`ga nusxalaydi; xulosa, qadoqlash va yetkazish ro'yxatlari shu nusxadan o'qiydi.
- Joylashuv Telegram LocationManager orqali olinadi. Xarita: MapLibre GL + OpenFreeMap, style URL sozlamada (`Maps:StyleUrl`), OSM attribution ko'rinadi. MapLibre lazy chunk. Geokoder yo'q, Yandex Maps API yo'q. Build tekshiruvi (`scripts/bundle-size.mjs`) ikkiga bo'linadi: asosiy bundle 250 KB gzip, xarita chunk'i 300 KB gzip; MapLibre kirish chunk'iga tushsa yiqiladi.
- Zaxira yo'l: WebGL yo'q yoki xarita yuklanmasa, oshpaz botining chatida `request_location` tugmasi (telefon tasdig'i sxemasi bilan bir xil, `location_requests`, 10 daqiqa). Bot mijozga yoza olmasa, avval `requestWriteAccess` so'raladi.
- Shaxsiy manzilga yetkazish narxi `cooks.default_delivery_fee`dan olinadi. Shaxsiy manzil har bir oshpazda alohida.
- 6-qadamdagi "Mening ofisim yo'q" so'rovi olib tashlanadi: uning o'rnini shaxsiy manzil egallaydi.
- Support va owner shaxsiy manzilni ko'rmaydi (faqat sonini); oshpaz nomidan kirishda ham matn va nuqta yashiriladi (14-qadam UI'si keyin, lekin API hozirdan qaytarmasin).
- Mijoz sessiyasida `addresses` ham `CustomerFilter` bilan toraytiriladi; id bilan so'ralsa 404. `CustomerIsolationTests`ga yangi endpoint'lar uchun probe qo'shiladi. i18n va `message_templates`da "ofis" so'zi qolmaganini test tekshiradi.
- Kuryer sahifasi 13-qadamda: bu qadamda kuryer UI'sini qurma. Style URL'ni beradigan endpoint keyinroq token havolasi bilan ham ochilishi mumkinligini hisobga ol.
Rejada SPEC'dan checklist va "Qabul mezonlari"dagi "Manzillar va xarita" bandlari bo'lsin. Avval reja ko'rsat.
```

### 10-qadam: mijozlar va qarzlar

```
docs/SPEC.md'dagi "Oshpaz paneli" (8-band), "Bonuslar, to'lov va qarz hisobi" bo'limlarini, "Mijoz Mini App'i"dagi yopilgan menyudagi buyurtmani tahrirlash bandini (10-qadam) va "Qabul mezonlari"dagi shu qadamga tegishli bandlarni o'qi. 10-qadamni bajar:
- oshpaz Mini App'ida "Mijozlar va qarzlar" ekrani: ro'yxat va qidiruv, balans (`CustomerDebt` formulasi bilan: ledger'dagi qarz + ledger'ga hali tushmagan ochiq nasiya buyurtmalari; mijozning "Qarzim" ekrani bilan bir xil), nasiya limitini o'zgartirish, to'lovni belgilash (qisman to'lov ham; umumiy summa bilan to'lov, buyurtmalar eng eskisidan boshlab "to'landi"), mijozga hisob-kitob xabarini yuborish;
- haftalik qarz eslatmasi: DebtReminders, juma 16:00, oshpaz sozlamasi bilan, mijoz va hafta bo'yicha bir marta;
- yopilgan menyudagi buyurtmani tahrirlash: ledger'ga farq bo'yicha adjustment yoziladi, bonus qayta hisoblanmaydi, mijozga xabar ketadi;
- landing'dagi "Qarz daftari"dagi mijozlar balansi ro'yxati va haftalik eslatmadan "Tez orada" belgisini olib tashla.
Rejada SPEC'dan checklist va qabul mezonlari bo'lsin. Mezon yetishmasa, taklif qil, men tasdiqlagach SPEC'ga yoz. Avval reja ko'rsat.
```

### 11-qadam: billing

Bu qadamdan oldin oylik narxni belgilang va landing'dagi `PUBLIC_PRICE_MONTHLY` o'zgaruvchisini to'ldiring (bo'sh qolsa, FAQ faqat "Sinov davri bepul." deb chiqadi).

```
docs/SPEC.md'dagi "Super-admin panel" (Billing va "Oshpaz holatlari"), "Background job'lar va texnik talablar" (GenerateInvoices, TrialAndDueChecks) va "Owner-bot va bildirishnomalar" bo'limlarini o'qi. 11-qadamni bajar:
- tariflar (plans): admin panelda yaratish va tahrirlash;
- GenerateInvoices: har oyning 1-sanasida, (cook_id, period_start) bo'yicha bir marta, oylik narx va buyurtma boshiga narx bilan;
- TrialAndDueChecks: sinov tugashidan 3 kun oldin eslatma; to'lov muddatidan 7 kun o'tsa past_due; 30 kun faolliksiz bo'lsa churned; suspended holatini faqat owner qo'lda qo'yadi;
- oshpazga hisob-faktura va to'lov rekvizitlari platforma boti orqali yuboriladi;
- admin panelda hisob-fakturalar ro'yxati, "to'landi" belgisi, eslatma yuborish va daromad hisoboti; oshpaz kartasining "Billing" tabi.
Oshpazlar hozircha menga karta o'tkazmasi bilan to'laydi, Click/Payme 3-bosqichda. Avval reja ko'rsat.
```

### 12-qadam: oshpaz hisobotlari

```
docs/SPEC.md'dagi "Oshpaz paneli" (9-band) va "Metrikalar ta'riflari" bo'limlarini o'qi. 12-qadamni bajar:
- oshpaz Mini App'ida hisobotlar: kunlik, haftalik va oylik tushum, eng ko'p sotilgan taomlar, umumiy manzillar reytingi, to'lanmagan summa;
- raqamlar v_cook_daily_stats va SPEC formulalari bilan hisoblansin va admin dashboard'dagi raqamlar bilan bir xil chiqsin (buni test qil);
- grafiklar yengil bo'lsin, Mini App asosiy bundle'i 250 KB chegarasidan oshmasin (xarita chunk'i alohida);
- landing'dagi "Hisobotlar" kartasidan "Tez orada" belgisini olib tashla.
Avval reja ko'rsat.
```

### 13-qadam: kuryer

```
docs/SPEC.md'dagi "Kuryer" bo'limini, "Manzillar va xarita"dagi "Oshpaz paneli va kuryer" qismini va "Qabul mezonlari"dagi "Kuryer va zaxira" bo'limining 13-qadam belgili bandlarini o'qi. 13-qadamni bajar:
- kuryer havolasi: token, 24 soat amal qiladi, faqat tanlangan manzillar uchun (ikkita kuryer bo'lsa, manzillar ikkita havolaga bo'linadi);
- kuryer sahifasi: havoladagi barcha nuqtalar xaritasi; "Yandex Navigator'da ochish" va "Google Maps'da ochish"; qo'ng'iroq tugmasi; mijozlar va taomlar ro'yxati; manzil bo'yicha naqd summa. Nuqtasiz manzilda manzil matni va shu matn bo'yicha Yandex va Google "Xaritada qidirish" havolalari;
- "Yo'lga chiqdim" va "Yetkazildi" (bitta buyurtma yoki butun manzil): buyurtma holatlari o'zgaradi va mijozlarga bot xabari ketadi;
- kuryer naqd summani kiritadi, oshpaz tasdiqlaydi (payments.status pending → confirmed); tasdiqlanmaguncha balans o'zgarmaydi;
- kun oxirida solishtirma ko'rsatiladi.
Kuryer umumiy manzilda mas'ul shaxsning, shaxsiy manzilda mijozning telefonini ko'radi, faqat havola amal qilgan vaqtda; umumiy manzildagi mijozlarning telefoni ko'rinmaydi. Avval reja ko'rsat.
```

### 14-qadam: to'liq admin panel

```
docs/SPEC.md'dagi "Super-admin panel" va "Rollar, kirish va xavfsizlik" ("Oshpaz nomidan kirish") bo'limlarini o'qi. 14-qadamni bajar:
- oshpaz kartasining qolgan tablari: bot va guruhlar, manzillar (umumiy manzillar; shaxsiy manzillar faqat soni bilan), xatolar, audit. Billing tabi 11-qadamda qilingan, bu qadamda qayta qurma;
- oshpaz nomidan kirish: sabab yozish majburiy, sessiya 30 daqiqa, sariq banner, standart rejim faqat ko'rish uchun, o'zgartirish faqat owner tasdig'i bilan, hammasi audit'ga yoziladi; shaxsiy manzil matni va nuqtasi yashiriladi;
- bloklash va "Telegram'da yozish" tugmalari;
- sahifalar: Buyurtmalar (shaxsiy manzil matni ko'rsatilmaydi), Texnik monitoring, Xabarnoma (avval o'zingizga test yuboriladi), Sozlamalar (admin foydalanuvchilar, kechki hisobot vaqti, sinov muddati, to'lov muddati, matn shablonlari, ish kunlari), Audit log;
- panel telefon ekraniga ham moslashsin.
Avval reja ko'rsat.
```

### 15-qadam: backlog va rus tili

```
docs/SPEC.md'dagi "Qurish tartibi" 15-qadam backlog'ini va "Tez orada" hamda "keyin ko'rib chiqiladi" belgili bandlarni ro'yxat qilib ko'rsat. Har biri uchun yoz: foydalanuvchiga ta'siri, xavfi va taxminiy hajmi. Men tanlaganlarini bajar. Landing'ning rus versiyasi (/ru) ham shu qadamda qilinadi.
```

### 15-qadamdan keyin, birinchi oshpazlardan oldin: NightlyBackup va deploy/update.sh

```
Production'ga xavfsiz chiqarish uchun avval NightlyBackup'ni, keyin deploy/update.sh ni yoz. Kodda NightlyBackup hozir yo'q.

1) NightlyBackup (SPEC "Background job'lar va texnik talablar"dagi qator): har kuni 03:30, pg_dump → age bilan shifrlash → R2'dagi yopiq zaxira bucket'ga yuklash; 14 kun saqlanadi (lifecycle); sana bo'yicha bitta fayl. Muvaffaqiyatsiz bo'lsa, owner'ga ogohlantirish yuboriladi. age'ning maxfiy kaliti serverda turmaydi, unda faqat public key bo'ladi (maxfiy kalit faqat owner'da).
2) deploy/update.sh shu zaxira funksiyasidan foydalanadi:
   a) pg_dump bilan zaxira oladi (NightlyBackup bilan bir xil shifrlash va joy), zaxira muvaffaqiyatsiz bo'lsa to'xtaydi;
   b) yangi image'larni build qiladi;
   c) migratsiyalarni qo'llaydi va api'ni qayta ishga tushiradi;
   d) /health va platforma botining webhook'ini tekshiradi, xato bo'lsa oldingi image'ga qaytaradi.
3) Bazani zaxiradan qaytarish qo'lda qilinadi: buni DEPLOY.md'da qadamma-qadam yoz.
4) CLAUDE.md'ga qoida qo'sh: migratsiyalar orqaga mos bo'lishi kerak; ustunni o'chirish yoki nomini o'zgartirish ikki alohida deploy'da qilinadi. Bu qoida birinchi oshpazlar ishlay boshlagandan keyin majburiy (9-qadamdagi offices → addresses allaqachon bitta migratsiyada qilingan bo'ladi).

"Qabul mezonlari"dagi zaxira bandi shu qadamga tegishli: kechagi zaxira R2'da shifrlangan holda turadi va undan bazani tiklash mumkin. Avval reja ko'rsat.
```

## 4. Birinchi oshpazlar fikri (15-qadam va deploy'dan keyin)

15-qadam va deploy'dan keyin platformaga ulangan birinchi oshpazlar uni odatdagidek ishlatadi. Ularning birinchi haftalarida (kamida 2 hafta) quyidagilarni kuzating va so'rang.

Har bir oshpazdan so'rang:

- [ ] Nimaga ko'p vaqt ketadi (menyu tuzish, buyurtmalarni yig'ish, yetkazish, pul va qarz hisobi)?
- [ ] Nima yetishmaydi?
- [ ] Oyiga qancha to'lashga tayyor?

O'zingiz kuzating:

- [ ] Har kuni ishlatyaptimi: kechki hisobot (`[!]` belgisi, menyusiz ish kunlari) va admin dashboard (haftalik faol, ketib qolish xavfi).
- [ ] Mijozlar buyurtmani o'zi beryaptimi yoki oshpaz hali ham telefon buyurtmalarini qo'lda kiritadimi.
- [ ] Sentry va "Texnik monitoring"dagi xatolar; Sentry'da "UpdateMenuPosts cycles are slow" ogohlantirishi (postlarni parallel yangilash kerakligining signali).

Backlog'dagi bandlarga talab (SPEC'da "(backlog: birinchi oshpazlar talabiga qarab)" belgisi bilan). Oshpaz o'zi so'rasa yoki ishida kerakligi ko'rinsa, yozib qo'ying:

- [ ] Bir kunda bir nechta menyu (masalan, nonushta va tushlik).
- [ ] Sodiqlik bonusi: har 10-tushlik tekin.
- [ ] Xato bosilgan "Yetkazildi"ni qaytarish.
- [ ] Oshpaz hisobotini eksport qilish.
- [ ] Botda haftalik hisobot.
- [ ] Postlarni parallel yangilash (oshpaz va guruh ko'payganda; signal yuqorida).
- [ ] Admin panelda til almashtirgich (sizga yoki support xodimiga kerak bo'lsa).

Javoblar `docs/FEEDBACK.md` fayliga yoziladi: har bir oshpaz uchun alohida bo'lim, iloji boricha ularning o'z so'zlari bilan.

Keyin Claude Code'ga 3-bosqich rejasini birinchi oshpazlar fikriga moslashtirishni topshirasiz:

```
docs/FEEDBACK.md'dagi birinchi oshpazlar fikrini o'qi va docs/SPEC.md'dagi 3-bosqich rejasi (16-qadam: Click/Payme, ulgurji rejim, kompaniya hisoblari) hamda "(backlog: birinchi oshpazlar talabiga qarab)" belgili bandlar bilan solishtir. Menga ko'rsat:
- oshpazlar so'ragan, lekin SPEC'da yo'q narsalar;
- SPEC'da bor, lekin hech kim so'ramagan narsalar;
- backlog bandlaridan qaysilariga talab bo'ldi;
- 3-bosqich tartibi bo'yicha taklifing.
Hech narsani o'zgartirma. Men tasdiqlagach, SPEC'dagi "Qurish tartibi" va belgilarni yangila.
```

## 5. Esda tuting

- Pulga oid kodni (billing, ledger, to'lovlar) o'zingiz o'qib chiqing.
- Birinchi oshpazlar ishlayotganda yangi imkoniyat yoki tuzatish chiqqanda oshpazlarga admin paneldagi xabarnoma orqali qisqa xabar yuboring.
- Asosiy manba repozitoriydagi `docs/SPEC.md`. claude.ai'dagi texnik topshiriq hujjati endi eskirgan.
