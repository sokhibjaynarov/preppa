# Mini App dizaynini yangilash (Tailwind v4, "katta rasmli kartalar")

**Sana:** 2026-12-04
**Doira:** `web/miniapp` (mijoz va oshpaz rejimi). Backend, admin, landing va bot xabarlari doiradan tashqarida.
**Maketlar:** `.superpowers/brainstorm/393230-1796390632/content/customer-menu.html` (B varianti) va `cook-today.html` (tasdiqlangan).

## Nima uchun

Egasi Mini App'ni ishlatib ko'rdi: elementlar bir-biriga yopishgan, ekranlar tushunarsiz va foydalanish noqulay. Sabablari kodda ko'rinadi:

- bo'shliqlar bitta shkalada emas: `.section p` brauzerning `1em` chetini oladi, qolgan joylarda qo'lda 4/8/10/12 px;
- taom kartasida ikkita 44 px dumaloq tugma va 72 px rasm 340 px ekranda nom ustunini siqib qo'yadi;
- eng muhim raqamlar (deadline taymeri, buyurtmalar soni, summa) oddiy `<p>` matni, hamma narsa bir xil kulrang `Section` blokida;
- tugmalar `screen-actions` ichida tasodifiy qatorlarga o'raladi, pastki menyu faqat matn.

Maqsad: ekranlar bir qarashda tushunarli, bosish qulay, ishtahani ochadigan ko'rinishga ega bo'lsin. Funksiya, oqim va API o'zgarmaydi.

## Maqsadlar

- Hamma 22 ta ekran (mijoz 6, oshpaz 16) va ularning umumiy qobig'i (sarlavha, pastki menyu, "Mijoz ko'rinishi" banneri) B uslubida.
- Bo'shliq, shrift, radius bitta shkaladan (Tailwind tokenlari); qo'lda yozilgan px qiymatlar yo'q.
- Ranglar faqat Telegram mavzusidan (`--tg-theme-*`): yorug' va qorong'i mavzuda o'z-o'zidan ishlaydi.
- Bosiladigan har bir element kamida 44×44 px; matn kontrasti WCAG AA.

## Maqsad emas

- Yangi funksiya, yangi ekran, oqim yoki API o'zgarishi.
- Astryx yoki boshqa komponent kutubxonasi (bundle va Telegram mavzusi sababli rad etilgan, o'lchov: 6 ta oddiy Astryx komponenti +67 KB JS +44 KB CSS gzip).
- Animatsiyali o'tishlar, skeleton yuklash, rasm karuseli.

## Anti-maqsadlar (texnik ishlasa ham muvaffaqiyatsizlik)

- Qorong'i mavzuda o'qib bo'lmaydigan matn yoki ko'rinmaydigan tugma (qattiq yozilgan oq/qora rang).
- JS bundle 250 KB gzip chegarasiga yaqinlashishi (hozir 137,4 KB; o'sish 5 KB dan oshmasin).
- Testlarning rol/matn bo'yicha qidiruvlari buzilib, ularni "yashil qilish" uchun a11y yomonlashtirilishi.
- Telegram MainButton o'rniga doim sahifa ichidagi tugma (SPEC: "Pastda Telegram MainButton").

## Cheklovlar

- SPEC "Texnik talablar": JS gzip < 250 KB, 4G'da < 2 s. `npm run build` buni tekshiradi.
- SPEC "Texnologiyalar": Mini App UI kutubxonasiz, Telegram mavzusi bilan o'z komponentlari. Tailwind komponent kutubxonasi emas; SPEC qatori "Tailwind CSS v4 (utility), o'z komponentlari" deb yangilanadi, CLAUDE.md "Conventions"ga bir qator qo'shiladi.
- Matnlar `i18n/uz.ts` va `ru.ts` orqali; yangi matnlar ikkala faylga.
- `prefers-reduced-motion` hurmat qilinadi (hozirgi qoida saqlanadi).
- Mavjud xatti-harakat testlari (`*.test.tsx`) o'zgarmagan holda o'tishi kerak; markup o'zgarganda faqat tanlovchi o'zgaradi, tekshiriladigan xatti-harakat emas. Ikkita test `closest('li')` va `data-done` ga tayanadi (`today.test.tsx`, `menu.test.tsx`): ro'yxat elementlari `li` bo'lib, checklist `data-done` atributini saqlaydi.

## Yondashuvlar

| | Yondashuv | Afzalligi | Kamchiligi |
|---|---|---|---|
| 1 | O'z CSS + tokenlar, bosqichma-bosqich PR'lar | Hech qanday yangi bog'liqlik yo'q, har PR alohida sinaladi | Bo'shliq shkalasini qo'lda ushlab turish kerak; bir muddat aralash ko'rinish |
| 2 | O'z CSS, bitta PR | Aralash holat yo'q | 1 dagi shkala muammosi qoladi, katta diff |
| **3** | **Tailwind v4, bitta PR (tanlandi)** | Shkala majburiy (yopishish qaytmaydi), JS 0 KB, CSS ~6–10 KB gzip, `@theme` orqali Telegram ranglari, `preflight` boshidan yoqiladi, egasining umumiy stack'i (Tailwind v4) bilan mos | Har ekranning `className`lari qayta yoziladi (baribir hammasi qayta bezaladi); katta diff |

Vizual yo'nalish: A (Telegram sozlamalari kabi guruhlangan ro'yxat) va B (katta rasmli kartalar) ko'rsatildi; egasi **B** ni tanladi va oshpaz "Bugun" ekranidagi B talqinini va qorong'i mavzudagi mijoz menyusini ma'qulladi. Egasi Tailwind v4 va bitta PR'ni tanladi.

## Egasi hal qilgan qismlar

1. **Uslub B**: mijoz menyusida to'liq kenglikdagi rasmli taom kartalari (rasm ~140 px balandlik), rangli banner'da katta deadline taymeri va yetkazish vaqti, bonus yashil chiziqda, kategoriyalar tepada chip ko'rinishida, pastki menyu ikonkali.
2. **Oshpaz "Bugun"**: banner'da holat belgisi ("● Qabul ochiq"), katta taymer, ikki statistika plitkasi (buyurtmalar soni, jami so'm); "+15 daqiqa" va "Hozir yopish" yonma-yon; Menyu / Buyurtmalar / Xulosa ikonkali plitkalar; ofislar progress chiziqli kartalarda; "Boshlash" checklist'i bitta ixcham kartada (halqa "5/7" + keyingi qadam), bosilganda ochiladi.
3. **Ranglar Telegram mavzusidan**; maketdagi qora tugmalar tugma rangiga almashtirildi (qorong'i mavzu uchun).
4. **Rasmsiz taom**: karta rasmsiz, ixcham (bo'sh joy qoldirmaydi). **Tugagan taom**: karta xira, qizil "Tugadi" belgisi, stepper yo'q.
5. **Tailwind v4**, **bitta PR**.
6. **Savat va oshpaz buyurtmalari** (`cart-orders.html`, tasdiqlangan): savatda taomlar `List` kartasida, izoh va to'lov bitta blokda, to'lov usuli `select` o'rniga uchta katta tugma (radio guruh: Naqd / Karta / Nasiya), ofis bonus chizig'i bilan, jami alohida blokda eng katta yozuvda. Oshpaz "Buyurtmalar": tepada ikki raqam plitkasi (buyurtma, so'm jami), taomlar bo'yicha `× N`, ofislar (soni va summasi), buyurtma qatorlari (ism, ofis · taomlar · vaqt, izoh, summa), yopilgandan keyin har qator ostida "To'landi: naqd / karta", to'langan va bekor qilingan holatlar belgi bilan.

## Dizayn

### Tailwind sozlamasi

- `tailwindcss` va `@tailwindcss/vite` (4.3.x; Vite 8'ni qo'llaydi) `devDependencies`ga; `vite.config.ts` ga plagin.
- `src/index.css` qayta yoziladi: `@import "tailwindcss";` (preflight bilan), keyin `@theme` ichida Telegram ranglari:
  - `--color-tg-bg`, `--color-tg-text`, `--color-tg-hint`, `--color-tg-link`, `--color-tg-button`, `--color-tg-button-text`, `--color-tg-section` (secondary bg), `--color-tg-danger` (destructive), har biri `var(--tg-theme-…, <hozirgi fallback>)`; `--color-tg-line` hint'dan `color-mix` bilan.
  - Telegram'da yo'q ikki rang: `--color-success` (bonus chizig'i, "olindi") va `--color-warning` ("Boshlash" kartasi, "Mijoz ko'rinishi" banneri); ikkalasi yorug'/qorong'ida kontrast bilan tekshiriladi (pastda "Kontrast").
  - Radiuslar: karta 16 px, tugma 14 px, chip to'liq yumaloq.
- Eski `.cook`, `.section`, `.list`, `.dish-card` … klasslari o'chiriladi; faqat global narsalar qoladi (body foni/rangi, `prefers-reduced-motion`, `:focus-visible` halqasi).
- Tailwind `opacity` modifikatorlari (`bg-tg-button/15`) CSS o'zgaruvchili ranglarda `color-mix` bilan ishlaydi; hozirgi `color-mix(... 14%, transparent)` naqshlari shularga almashadi.

### Komponentlar (`src/ui/`)

Mavjudlar API'si saqlanadi (ekranlar ularni chaqirishda davom etadi), ichki markup Tailwind bilan qayta yoziladi: `Screen`, `Section`, `Button`, `Field`, `TextArea`, `Select`, `Check`, `Loading`, `Empty`, `ErrorText`, `Confirm`, `PhotoInput`, `Status`.

Yangilari (maketdagi bloklar):

- `Hero` — rangli banner (tugma rangidan gradient, matn `button-text`): ixtiyoriy holat belgisi, kichik yorliq, katta qiymat (`tabular-nums`), ichida `Stat` plitkalari yoki yon matn.
- `Stat` — banner ichidagi raqam + yorliq.
- `Tile` / `TileGrid` — ikonkali tezkor o'tish plitkalari (3 ustun), `button`.
- `Progress` — `role="progressbar"` + `aria-valuenow/max`, yashil to'ldirish, ostida matn.
- `Chips` — kategoriya chip'lari; bosilganda shu kategoriya bo'limiga aylantiradi (`scrollIntoView`, reduced-motion'da animatsiyasiz). Tepada `sticky`. Hamma kategoriyalar sahifada qoladi (filtr emas): SPEC kategoriyalarni ro'yxat sifatida ko'rsatadi.
- `DishCard` — mijoz taom kartasi: rasm (bo'lsa, `aspect-[16/9]` yoki 140 px, `object-cover`, `loading="lazy"`), nom (`h3`), tarkib, narx + "N ta qoldi", o'ngda "Qo'shish" tugmasi; soni > 0 bo'lsa `Stepper`; tugagan bo'lsa xira + "Tugadi" belgisi. `li` bo'lib qoladi.
- `Stepper` — "−  N  +" yumaloq pill, tugmalari 44×44 px bosish maydoni, mavjud `aria-label`lar saqlanadi.
- `ListCard` / `ListRow` — oq (section) fonli yumaloq kartadagi qatorlar, ajratuvchi chiziq, o'ngda qiymat yoki "›"; ekran ichidagi ro'yxatlar (buyurtmalar, taomlar, ofislar, guruhlar, tarix) shular bilan.
- `StatusPill` — menyu/buyurtma holati belgisi (rangi holatga qarab).
- `StartCard` — "Boshlash" checklist'i: yopiq holatda halqa + "Keyingi qadam: …", bosilganda `li[data-done]` ro'yxati ochiladi (`aria-expanded`).
- `TabBar` — pastki menyu: ikonka + yorliq, `aria-current="page"`, safe-area chekkasi; mijozda 3, oshpazda 5 ta.
- `Icon` — o'z inline SVG to'plami (~15 ta: home, calendar, receipt, dish, more, user, plus, minus, clock, truck, gift, check, chevron, phone, edit), `currentColor`, `aria-hidden`. Emoji ishlatilmaydi (platformalarda har xil, mavzu rangini olmaydi).

### Ekranlar

Har ekran shu bloklardan quriladi; tuzilma va matnlar hozirgidek, faqat ko'rinish:

- **Mijoz**: qobiq (oshpaz avatari 48 px + nom + sana), `MenuScreen` (Hero: taymer + yetkazish; bonus chizig'i; Chips; kategoriya bo'limlari `DishCard`lar bilan; "buyurtmangiz bor" kartasi), `CartScreen` (ListCard: taomlar va summa; izoh, to'lov usuli, ofis; jami bloki), `OrderScreen` (StatusPill + holat bosqichlari, tarkib, tahrirlash/bekor qilish), `HistoryScreen` (balans Hero, buyurtmalar ListCard), `ProfileScreen` va `OnboardingScreen` (formalar).
- **Oshpaz**: `TodayScreen` (maket bo'yicha), `OrdersScreen` (taom bo'yicha jami, ofislar, buyurtma qatorlari; "To'landi" tugmalari qatorda), `SummaryScreen`, `MenusScreen`/`MenuScreen`/`MenuFormScreen`, `DishesScreen` (rasmli qatorlar)/`DishScreen`, `OfficesScreen`/`OfficeScreen`, `BonusRulesScreen`, `GroupsScreen`/`GroupScreen`, `MoreScreen` (ListCard menyu), `SettingsScreen`, `OrderFormScreen`.
- **Formalar**: maydonlar section fonida, yorliq tepada, xato maydon ostida; asosiy saqlash amali MainButton (mavjud bo'lsa) yoki pastdagi to'liq kenglikdagi tugma.
- **Holatlar**: yuklash, xato (qayta urinish bilan), bo'sh holat (ikonka + matn + kerak bo'lsa amal) har ekranda bir xil komponentlardan.

### Telegram MainButton

Asosiy amal (buyurtma berish, tasdiqlash, saqlash) avvalgidek Telegram'ning native MainButton'ida (`useMainButton`); u Telegram mavzusi rangida chiziladi. Sahifa ichidagi zaxira tugma (MainButton yo'q muhit: brauzer, testlar) maketdagi pastki yopishgan tugma ko'rinishida: chapda amal, o'ngda summa. Maketdagi "Buyurtma berish · 1 ta | 28 000 so'm" ko'rinishi faqat zaxira tugmaga tegishli; native tugma matni hozirgi `custOrderButton` kalitida qoladi.

### Matnlar va maket farqi (quruvchining qarori, egasi tekshiradi)

- **Joylashuvda maket ustun.** Maket bitta jumlani bo'laklarga ajratgan joyda (Bugun: "23 / buyurtma", "712 000 / so'm jami"; ofis kartasi: nom, "7 ta", chiziq, "Tekin yetkazishgacha yana 3 ta"; mijoz: "6 ta qoldi", qisqa bonus matni) yangi i18n kalitlari qo'shiladi (`uz.ts` va `ru.ts`). Eski butun-jumla kalitlari boshqa joyda ishlatilmasa o'chiriladi.
- **Tugma va sarlavha matnlari hozirgidek.** "Qabulni hozir yopish", "Buyurtmalar" tab yorlig'i va mavjud `aria-label`lar o'zgarmaydi: maketdagi qisqartmalar ("Hozir yopish", "Buyurtma") joy uchun edi, 340 px kenglikda to'liq matn ham sig'adi. Ekran `h1` sarlavhasi har ekranda qoladi (mijoz menyusida "Bugungi menyu" sana ustida, kichikroq), chunki a11y va testlar unga tayanadi.
- **Testlar.** Matn tekshiruvlari yangi ko'rinishdagi aynan shu ma'lumotni tekshiradigan qilib yangilanadi (masalan, "Buyurtmalar: 2" o'rniga "buyurtma" plitkasidagi "2"). Tekshiriladigan ma'lumot va xatti-harakat kamaymaydi.

### Kontrast va qo'shimcha ranglar (quruvchining qarori, egasi tekshiradi)

- **AA biz yaratgan har bir rang juftligi uchun majburiy.** Banner gradienti oqqa ochilmaydi: tugma rangidan 15% gacha qoraygan tomonga boradi, banner ichidagi kichik matn kamida 14 px, qalinligi 600, shaffofligi 100%. Katta raqamlar (≥ 24 px, qalin) AA'ning katta matn chegarasiga (3:1) tushadi.
- **Telegram bergan juftliklar o'zgartirilmaydi.** Mavzuning `hint` rangi (yorug'da `#999`, oq fonda taxminan 2,9:1) va tugma matni o'z holicha qoladi, chunki ular Telegram'ning o'z ilovalaridagi ko'rinish. Lekin `hint` faqat ikkinchi darajali ma'lumotda ishlatiladi: narx, son va holat kabi asosiy ma'lumot hech qachon faqat `hint` bilan yozilmaydi.
- **Ikkinchi qo'shimcha rang `--color-warning`** (sariq: "Boshlash" kartasi, uning halqasi va "Mijoz ko'rinishi" banneri). U `--color-success` kabi yorug' va qorong'i mavzuda alohida tekshiriladi, matn esa sariq fonga emas, mavzuning matn rangida yoziladi.

## Tekshiruv (bajarilgan deb hisoblash)

- `npm --prefix web/miniapp run lint`, `test`, `build` yashil; build chiqishidagi JS gzip ≤ 142 KB (137,4 + 5). Natija 145,4 KB (+8 KB): egasi qo'lda sinovdan keyin shu hajmda qabul qildi (2026-12-05); chunk'larni qayta guruhlash (≈130 KB) alohida ish.
- Mavjud testlar o'tadi; yangi komponentlar uchun testlar: `Progress` (progressbar atributlari), `StartCard` (ochish/yopish, `data-done`), `Chips` (bosish kerakli bo'limga olib boradi), `DishCard` (rasmsiz, tugagan, soni > 0 holatlari), `TabBar` (`aria-current`).
- Brauzerda (Vite dev, Telegram'siz) yorug' va qorong'i `--tg-theme-*` qiymatlari bilan har ekran skrinshoti; maketlar bilan solishtiriladi.
- Egasi Telegram'da (tunnel orqali) mijoz va oshpaz rejimini qo'lda sinaydi, keyin merge (PR oqimi).
- SPEC "Texnologiyalar" qatori va CLAUDE.md yangilangan.

## Quruvchiga qoldirilganlar

- Aniq Tailwind klass tanlovi, komponent fayllarining bo'linishi (`ui/` ichida bir nechta fayl bo'lishi mumkin).
- Maketda chizilmagan ekranlarning (savat, buyurtmalar, formalar va h.k.) tafsilotlari — yuqoridagi bloklar va B uslubidan kelib chiqadi. Savat va oshpaz buyurtmalari ro'yxati kodga tushishdan oldin egasiga tez maket sifatida ko'rsatiladi.
- Ikonkalarning aniq chizilishi (oddiy 24 px chiziqli, 2 px stroke).
