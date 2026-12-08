# 18-qadam: ingliz tili (reja)

Egasining so'rovi: 2026-12-08, "hammasi uchun" (Mini App, botlar, admin, landing, kuryer sahifasi).
Branch: `step-18-english` `master`dan, #33 merge bo'lgandan keyin. Agar #33 hali ochiq bo'lsa, branch shu holatda
ochiladi va keyin rebase qilinadi (#33 `owner.receipts_unavailable` shablonini va chekka oid i18n kalitlarini qo'shadi,
ularga ham inglizcha matn kerak). SPEC'da yangi 18-qadam paydo bo'ladi, "3-bosqich" 19-qadamga suriladi.

## Egasining qarorlari (2026-12-08)

1. **Telegram `en` → o'zbek.** Yangi odamga til avtomatik tanlanganda hozirgi qoida qoladi: `ru` → rus, qolgan hamma kod
   (`en` ham) → o'zbek. Ingliz tili faqat odamning o'zi tanlasa yoqiladi: `/language` (ikkala botda), Mini App profili
   (mijoz) va sozlamalari (oshpaz), shuningdek platforma botining `/start` dagi til savoli. Bu savol uchta tugmali bo'ladi
   va yozuvi yo'q, Telegram tili uz ham, ru ham bo'lmagan odamga hozirgidek beriladi. Bot tavsifi va buyruqlar menyusini
   Telegram ilova tiliga qarab o'zi ko'rsatadi, shuning uchun ular uchun `en` til kodi o'rnatilmaydi: inglizcha
   Telegram'da ular o'zbekcha ko'rinadi.
2. **Admin panelda til almashtirgich bo'ladi:** uz / ru / en, tanlov `localStorage`da saqlanadi. Tanlanmagan bo'lsa,
   hozirgidek brauzer tilidan olinadi: `ru` → rus, qolgani o'zbek.
3. **Pul inglizchada `72,000 UZS`** ko'rinishida yoziladi: Mini App, admin, bot va landing'da bir xil.

## Talablar va qabul mezonlari (checklist)

### Ma'lumotlar va backend
- [ ] `Language.En` qo'shiladi. Migratsiya `English`: `ck_users_language`, `ck_tg_groups_language` va
  `ck_message_templates_lang` cheklovlariga `'en'` qo'shiladi; har bir umumiy shablon uchun (hozir 175 + #33 dagisi)
  `en` qatori yoziladi. Down migratsiyada `en` qatorlari o'chiriladi va `en` tilidagi foydalanuvchi va guruhlar `uz`ga
  qaytariladi.
- [ ] `DefaultTemplates`: `Entry(Uz, Ru, En)` va `TryGet` `En` ni qaytaradi (fayl `export-templates.cs` bilan qayta
  yaratiladi). `DefaultTemplatesTests` ikki tomonlama tekshiruvni `en` uchun ham bajaradi.
- [ ] `TemplateTextChanges` `en` qatorlarini ham qabul qiladi.
- [ ] Matn topilmasa shu tartibda qidiriladi: tanlangan til → `uz` (`BotTexts`, `MenuPostRenderer`). Oshpazning o'z
  shabloni bo'lsa, tanlangan tilda bo'lmagan holda ham avvalgidek o'zbekchasiga tushadi.
- [ ] `TelegramLanguageCode`: `ToLanguage` o'zgarmaydi (`en` → `Uz`, 1-qaror). `IsSpoken` bo'yicha `/start` dagi savol
  faqat uz/ru bo'lmagan kodga beriladi, `en` ham shunga kiradi (hozirgidek).
- [ ] `BotLanguage`: `lang:en` callback'i, uchinchi tugma `language.button_en` ("English"). Callback data 64 baytdan
  oshmaydi.
- [ ] Hozirgi ikki tilli savol matnlari ("Tilni tanlang / Выберите язык": `platform.language_prompt`,
  `bot.language_prompt`) uch tilga kengaytiriladi: `TemplateTextChanges` orqali (`Tilni tanlang / Выберите язык /
  Choose a language`).
- [ ] Bot summalari: `DeadlineSummary.Format(amount)` (15 joyda chaqiriladi) tilga bog'liq bo'ladi: `uz` va `ru`da
  `72 000` (o'zgarmaydi), `en`da `72,000`. Inglizcha shablonlarda valyuta `UZS`.
- [ ] Bot ichida koddan chiqadigan matnlar (sanalar, oy nomlari, "×", buyurtma raqami) `en` uchun tekshiriladi va
  uchrasa inglizcha qilinadi.
- [ ] API: `uz`/`ru` ni qabul qiladigan joylarning hammasi `en` ni ham qabul qiladi: mijoz profili, oshpaz sozlamalari,
  guruh tili, `CookBotProfileEndpoints`, admin shablonlari (`?lang=en`, `PUT`, reset), kuryer sahifasining `language`
  maydoni. Bot profili (`bot.description` va boshqalar): 1-qarorga ko'ra Telegram'ga faqat standart (uz) va `ru` til
  kodi yuboriladi; oshpaz `en` profil matnini kiritsa, 400 qaytariladi.
- [ ] `AdminEnumMappingTests` va API'dagi enum ↔ nom jadvallariga `en` qo'shiladi.
- [ ] Testlar:
  - har bir umumiy shablonning `en` matni bor, bo'sh emas, placeholder'lari uz bilan bir xil, Cyrillic yo'q, o'zbekcha
    bilan bir xil emas (ruxsat ro'yxatidan tashqari);
  - `en` foydalanuvchiga bot xabari inglizcha keladi (deadline xulosasi, buyurtma, chek, kuryer);
  - `lang:en` callback'i `users.language` ni `en` qiladi;
  - `en` matnlarida "office" va "debt", "credit", "loan" so'zlari yo'q (`MessageTemplateWordingTests`).

### Mini App (mijoz, oshpaz, kuryer)
- [ ] `src/i18n/en.ts`: `uz.ts`dagi hamma kalit (728 qator, #33 qo'shganlari bilan). `Language = 'uz' | 'ru' | 'en'`.
  Til hozirgidek tanlanadi: saqlangan til, keyin Telegram `ru`, keyin uz. Telegram `en` bo'lsa ham saqlanmagan til uz
  bo'ladi (1-qaror).
- [ ] Profil va sozlamalarda uchta til, har biri o'z tilida yozilgan: "O'zbekcha", "Русский", "English".
- [ ] `format.ts`: inglizcha oy nomlari va davrlar ("5 Dec", "1–7 Dec", "December 2026"), pul `72,000 UZS` (kalit
  `sum` = `UZS`, guruhlash `en-US`), sana maydonidagi namuna `dd.mm.yyyy`. `<html lang="en">`.
- [ ] Kuryer sahifasidagi almashtirgichda uz / ru / en, `localStorage` qiymati `en` ni ham qabul qiladi.
- [ ] Testlar:
  - `i18n.test.ts`: `en` kalitlari `uz` bilan bir xil; qiymati o'zbekcha bilan teng bo'lsa faqat ruxsat ro'yxati
    orqali; Cyrillic yo'q; placeholder'lar bir xil;
  - `noDebtWord`, `noOfficeWord`: inglizcha so'zlar ("debt", "credit", "loan", "office");
  - `noHardcodedCurrency`: `UZS` komponentlarda qo'lda yozilmaydi;
  - `format` testlari `en` uchun;
  - e2e: bitta mijoz yo'li (menyu → savat → buyurtma) va oshpazning "Bugun" ekrani `en`da, 390 va 360 px, WebKit va
    Chromium. Inglizcha matnlar uzunroq bo'lgani uchun tugmalar sig'ishi tekshiriladi.

### Admin
- [ ] `en.ts` (672 qator) va `audit.action.*` yorliqlari. Astryx'ning `en-US` katalogi (uning o'z matnlari).
- [ ] Sarlavhada til almashtirgichi (2-qaror). `locale()` `en-US` qaytaradi, sanalar `Intl` orqali.
- [ ] Shablonlar sahifasida uz / ru / en tanlovi. `bot.*` va `cmd.*` shablonlari tahrirlanganda ogohlantirish
  chiqadi: Telegram profilida faqat uz va ru ishlatiladi.
- [ ] Testlar: `enTranslated.test.ts` (`ruTranslated` kabi), `labels.test.ts` `en` uchun, almashtirgich `localStorage`
  bilan.

### Landing
- [ ] `/en/` sahifasi, `src/i18n/en.ts`. `hreflang`: uz, ru, en; x-default → `/`. `og:locale en_US`, `og-en.png`.
  Almashtirgich uchta tilga o'tadi.
- [ ] Inglizcha Mini App skrinshotlari `public/shots/en` ga Mini App e2e'ning `SCREENS_DIR` rejimi bilan olinadi.
  Telefon raqamlari xiralashtiriladi.
- [ ] Testlar: `node --test` (i18n kalitlari, `hreflang`); Playwright `/en/` da 375 px kenglikda gorizontal scroll yo'q,
  tugmalar ≥ 44 px, `<html lang="en">`, tugmalar botni `src_landing` bilan ochadi.

### Hujjatlar
- [ ] SPEC: "Telegram bot" → "Til", "Texnik talablar" → "Til", "Landing page" → "Til", "Super-admin panel" (panel tili),
  "Qabul mezonlari" → yangi "Ingliz tili (18-qadam)" bo'limi, "Qurish tartibi" → 18-qadam.
- [ ] CLAUDE.md: konvensiyalardagi i18n qoidasiga `en` va inglizcha ruxsat ro'yxatlari qo'shiladi; landing buyrug'i
  (`/en/`, `og-en.png`) yangilanadi.
- [ ] HANDOFF: PR yozuvi va egasining qo'lda sinovi ro'yxati.

## Qilinmaydi (keyingi qadamlar uchun)
- Bot tavsifi va buyruqlar menyusi inglizcha bo'lmaydi (1-qaror). Kerak bo'lsa, keyin `en` ni tanlagan odamga
  `setMyCommands`ni shu chatning o'zi uchun (`BotCommandScopeChat`) o'rnatish mumkin. SPEC'ga "(backlog)" deb yoziladi.
- Oshpaz kiritadigan matnlar (taom nomlari, tavsiflar, manzil nomlari) tarjima qilinmaydi.

## Ishlash tartibi
1. Backend: enum, migratsiya, `DefaultTemplates` va inglizcha shablonlar, bot tugmalari, summa formati va testlar.
2. Mini App: `en.ts`, format, til tanlovlari, unit va e2e testlar.
3. Admin: `en.ts`, almashtirgich, Astryx `en-US`, shablonlar.
4. Landing: `/en/`, skrinshotlar va OG rasmi.
5. SPEC, CLAUDE.md va HANDOFF; to'liq tekshiruv (`dotnet test`, uchala frontend test/lint/build/e2e); PR va CI.

Inglizcha matnlarni men yozaman. Egasi PR'da asosiy ekranlarni (skrinshotlar ilova qilinadi) va bot xabarlarini
ko'rib chiqadi.
