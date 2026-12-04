# Oshpazim — texnik topshiriq

2026-yil 3-dekabr holatiga

Platforma uy oshpazlariga kunlik menyuni Telegram guruhiga chiqarish, ofislardan buyurtma yig'ish, bonus va qarzlarni hisoblashni bitta Telegram Mini App ichida avtomatlashtiradi. Asosiy stack: .NET, PostgreSQL va React. Birinchi versiyaning maqsadi: 3–5 oshpaz 2 hafta davomida uni har kuni ishlatib ko'rishi.

## Mahsulot va doira

Platforma uyda ovqat tayyorlab ofislarga yetkazadigan kichik oshpazlar uchun. Mijoz yangi ilova yuklamaydi: hamma narsa Telegram guruhi va Mini App ichida bo'ladi.

| Rol | Kim | Qayerda ishlaydi | Asosiy ishi |
| --- | --- | --- | --- |
| Mijoz | Ofis xodimi | Mini App (guruhdagi tugma orqali) | Taom tanlash, buyurtma berish, qarzini ko'rish |
| Oshpaz | Uy oshpazi yoki kichik oshxona | Mini App (oshpaz rejimi) + bot | Menyu, buyurtmalar, ofislar, bonus, qarzlar |
| Kuryer | Oshpazning yetkazuvchisi | Bir martalik havola, login yo'q | Yetkazish ro'yxatini ko'rish, "yetkazildi" belgisi |
| Owner | Platforma egasi (siz) | Veb-panel + owner-bot | Oshpazlar, obuna, monitoring, sozlamalar |
| Support | Yordamchi xodim | Veb-panel, cheklangan | Ko'rish, oshpaz nomidan kirish, billingsiz |

| Bosqich | Nima kiradi | Maqsad |
| --- | --- | --- |
| 1 — MVP | Oshpazning o'z boti (managed bot), guruhga ulash, taomlar katalogi, kunlik menyu, Mini App'da buyurtma, deadline xulosasi, ofis bonus chegarasi, "to'ladi" belgisi, kechki owner-hisobot, oddiy super-admin (oshpazlar + faollik), landing page | 3–5 oshpaz 2 hafta har kuni ishlatsin |
| 2 | Mijoz balansi va qarz eslatmalari, oshpaz hisobotlari, kuryer havolasi, to'liq super-admin (billing, xabarnoma, oshpaz nomidan kirish) | Birinchi to'lovchi oshpazlar |
| 3 | Click/Payme (oshpazning o'z merchanti orqali), do'konlarga shirinlik (ulgurji) rejimi, kompaniya hisoblari (HR limitlari), ofislar uchun oshpazlar katalogi | Daromadni kengaytirish |

Doiradan tashqari: platforma mijozlar pulini o'z hisobidan o'tkazmaydi, o'z kuryerlar tarmog'ini yuritmaydi va restoranlarga mo'ljallanmagan.

## Arxitektura

```
Mijoz ──> Telegram guruhi (oshpaz botining menyu posti) ──tugma──> Mini App (React)
Oshpaz ──> Mini App (oshpaz rejimi)
Owner / support ──> Admin panel (React 19 + Astryx)
Telegram Bot API <──> /tg/{botId} webhook'lari (platforma boti + har bir oshpaz boti)

VPS (O'zbekiston), Docker Compose:
  Caddy (HTTPS, reverse proxy; har bir frontend domeni /api'ni backend'ga proxy qiladi)
    └─> .NET 10 ilova (ASP.NET Core): REST API, bot webhook'lari va xabar navbati, Hangfire job'lari
          ├─> PostgreSQL (ma'lumotlar, Hangfire, statistika view'lari)
          ├─> Cloudflare R2 (taom rasmlari; Mini App ularni R2 domenidan o'qiydi)
          └─> Sentry (xatolar)
  PostgreSQL ── har kecha pg_dump, age bilan shifrlanib ──> Cloudflare R2 (yopiq zaxira bucket)
Landing (Astro) ──> Cloudflare Pages
```

Guruh posti, Mini App va admin panel bitta .NET ilovaga murojaat qiladi. CORS ishlatilmaydi: Mini App va admin panel o'z domenidan `/api`ni chaqiradi, Caddy shu domenning `/api` yo'lini backend'ga proxy qiladi (bir xil origin). Caddy sozlamasi deploy qadamida qilinadi. Shu ilova platforma botini ham, har bir oshpazning botini ham boshqaradi; owner-bot hisobotlari platforma boti orqali keladi. Taom rasmlari Cloudflare R2'da: API ularni yuklaydi, Mini App esa to'g'ridan-to'g'ri R2 domenidan o'qiydi.

## Texnologiyalar

Backend bitta .NET ilova: API, bot webhook'i va background job'lar bitta jarayonda ishlaydi. Shunda MVP'ni bitta serverga Docker Compose bilan qo'yish mumkin.

| Qism | Tanlov | Nega |
| --- | --- | --- |
| Backend API | ASP.NET Core, .NET 10 (LTS) | Asosiy stackingiz; API, bot va job'lar bitta joyda |
| Ma'lumotlarga kirish | EF Core + Npgsql; hisobotlar uchun SQL view'lar | CRUD tez yoziladi, og'ir hisobotlar SQL'da |
| Ma'lumotlar bazasi | PostgreSQL 16+ | JSONB (event'lar), materialized view, ishonchli |
| Telegram bot | Telegram.Bot (NuGet), webhook rejimi, har bir bot uchun alohida klient | .NET uchun eng ko'p ishlatiladigan kutubxona |
| Background job'lar | Hangfire + Hangfire.PostgreSql | Takrorlanuvchi job'lar, retry, o'z dashboard'i; Redis kerak emas |
| Mini App (mijoz + oshpaz) | React, TypeScript, Vite, @tma.js/sdk-react 3.0.23 (oldingi `@telegram-apps/*` paketlari eskirgan); UI kutubxonasiz: Tailwind CSS v4 (utility), Telegram mavzusi CSS o'zgaruvchilari `@theme` orqali, o'z komponentlari | Kichik bundle, Telegram mavzusidagi ranglar |
| Frontend ma'lumotlari | TanStack Query | Kesh, qayta so'rov, optimistik yangilash |
| Super-admin panel | React 19 + Vite, Astryx (Meta; beta, versiya aniq qotiriladi), Recharts; jadval yetmasa TanStack Table | Tayyor komponentlar va mavzu; CLI komponentlar ro'yxatini CLAUDE.md'ga yozadi, AI bilan qurish oson |
| Kirish | Mini App: Telegram initData HMAC tekshiruvi → JWT. Panel: Telegram Login Widget + ruxsat ro'yxati → JWT | Parolsiz |
| Rasmlar | Cloudflare R2 (S3 bilan mos API, .NET'da AWSSDK.S3), o'z domeni orqali o'qiladi; yuklashdan oldin SkiaSharp (MIT) bilan 800 px va WebP (ImageSharp emas: 3.2+ build'da litsenziya kaliti talab qiladi) | Chiqish trafigi uchun to'lov yo'q, 10 GB gacha bepul; rasmlar shaxsiy ma'lumot emas |
| Loglar va xatolar | Serilog (fayl + konsol), Sentry | Xatoni tez topish |
| Deploy | Docker Compose: api, postgres, caddy | Caddy HTTPS sertifikatni o'zi oladi, webhook uchun HTTPS majburiy |
| Zaxira nusxa | Har kecha pg\_dump, age bilan shifrlanib Cloudflare R2'dagi yopiq bucket'ga; 14 kun saqlanadi (lifecycle qoidasi), kalit faqat sizda | Ma'lumot yo'qolmasligi uchun |
| CI/CD | GitHub Actions: build, test, image, SSH orqali deploy | Qo'lda deploy qilmaslik |
| Landing page | Statik sayt (Astro), Cloudflare Pages, Cloudflare Web Analytics | Shaxsiy ma'lumot yig'maydi, hosting arzon va tez |

Repozitoriy tuzilmasi:

```
/src/Api             ASP.NET Core: REST API, bot webhook, Hangfire
/src/Domain          entity'lar va qoidalar (bonus, deadline, balans)
/src/Infrastructure  EF Core, Telegram klienti, R2 (rasmlar)
/tests               unit va integratsion testlar
/web/miniapp         React: mijoz va oshpaz rejimi
/web/admin           React + Astryx: super-admin panel
/web/landing         Astro: landing page
/deploy              docker-compose.yml, Caddyfile
```

Hosting: "Shaxsga doir ma'lumotlar to'g'risida"gi qonunning 27-1-moddasi fuqarolar ma'lumotlarini O'zbekistondagi serverlarda saqlashni talab qilgan ([kun.uz](https://kun.uz/news/2021/06/16/ijtimoiy-tarmoqlarga-oid-bahsli-qonun-xavotirlar-va-taxminlar)). 2026-yil martdagi o'zgartirishdan keyin ayrim toifalarni shartlar bilan xorijda saqlash mumkin bo'ldi ([spot.uz](https://www.spot.uz/oz/2026/03/27/personal-information/)). Platforma mijozlarning ismi va telefonini saqlaydi, shuning uchun eng xavfsiz yo'l serverni O'zbekistonda joylash. Aniq talabni yurist bilan tekshiring.

Ma'lumotlar qayerda saqlanadi: taom rasmlari shaxsiy ma'lumot emas, shuning uchun ular Cloudflare R2'da turadi. R2'da chiqish trafigi uchun to'lov yo'q, bepul tarifda oyiga 10 GB saqlash bor ([narxlar](https://developers.cloudflare.com/r2/pricing/)). Mijozlarning ismi va telefoni bo'lgan PostgreSQL O'zbekistondagi serverda ishlaydi. Zaxiralar R2'ga shifrlangan holda yuboriladi: Cloudflare ularni o'qiy olmaydi, kalit faqat sizda. Shifrlangan bo'lsa ham, bu shaxsiy ma'lumotni chet eldagi serverda saqlash deb hisoblanishi mumkin. Shuning uchun ishga tushirishdan oldin yurist bilan tekshiring; ruxsat bo'lmasa, zaxira O'zbekistondagi ikkinchi serverga yoziladi.

## Kunlik buyurtma jarayoni

```
1. Oshpaz:     menyu tuzadi (katalogdan, limit va deadline bilan)
2. Platforma:  guruhga post chiqaradi (belgilangan vaqtda, tugmali)
3. Mijoz:      buyurtma beradi (taom, ofis, tasdiqlash)
4. Platforma:  buyurtmani qabul qiladi (porsiya limiti, bonus progressi, post yangilanadi)
               3–4-qadamlar deadline'gacha har bir mijoz uchun takrorlanadi
5. Platforma:  qabul yopiladi (bonus, ledger, xulosa)  <- asosiy job: CloseDeadlines
6. Oshpaz:     xulosani oladi (oshxona, qadoqlash, yetkazish ro'yxatlari)
7. Oshpaz yoki kuryer: pishiradi va yetkazadi
8. Mijoz:      oladi va to'laydi (naqd, karta yoki nasiya)
9. Oshpaz:     to'lovni belgilaydi, balans yangilanadi
```

Oshpaz faqat 1, 6, 7 va 9-qadamlarni o'zi bajaradi, qolganini platforma qiladi. 3–4-qadamlar deadline'gacha har bir mijoz uchun takrorlanadi.

## Mijoz Mini App'i

Mijoz Mini App'ni guruhdagi post tugmasidan ochadi va uch qadamda buyurtma beradi: taom, ofis, tasdiqlash.

1. **Bugungi menyu** (`startapp=m_<menuId>` bilan ochiladi)
   - Oshpaz rasmi va nomi, sana, deadline'gacha qolgan vaqt (taymer), yetkazish vaqti oralig'i
   - Taom kartochkasi: rasm, nom, qisqa tarkib, narx, qolgan porsiya (limit bo'lsa), +/− tugmalari
   - Kategoriyalar: 1-taom, 2-taom, salat, ichimlik, shirinlik
   - Pastda Telegram MainButton: "Buyurtma berish — 72 000 so'm"
   - Ofis bonus progressi: "IT ofis, 3-qavat: 7/10 — yana 3 ta buyurtma bo'lsa, yetkazish tekin"
   - Deadline o'tgan bo'lsa: "Qabul yopildi", menyuni faqat ko'rish mumkin
2. **Birinchi kirish** (bir marta)
   - Ism Telegram'dan oldindan to'ldiriladi, telefon `requestContact` orqali bir bosishda olinadi. Telefon oshpaz botiga kelgan contact xabari bilan tasdiqlanadi ("Mijoz profillari"ga qarang); mijozning shu oshpazdagi profili telefon tasdiqlangandan keyin yaratiladi
   - Telefon har bir oshpazda alohida, shu oshpaz botiga kelgan contact bilan tasdiqlanadi (boshqa oshpazda tasdiqlangani hisobga olinmaydi)
   - Ofisni faqat Mini App ochilgan guruhga bog'langan ofislar (`group_offices`) ichidan tanlaydi: oshpazning boshqa mijoz kompaniyalari ro'yxati ko'rinmaydi. Guruh posti tugmasi guruhni imzolangan havola bilan uzatadi: `m_<menuId>_g_<groupId>_<imzo>` (imzo — server kalitidan HMAC-SHA256, 16 hex belgi; ketma-ket `groupId`ni almashtirib boshqa guruh ofislarini ko'rib bo'lmaydi). Guruhda bitta ofis bo'lsa, u avtomatik tanlanadi va bu qadam o'tkazib yuboriladi. Guruh konteksti bo'lmasa (masalan, `/menu` orqali), ro'yxat ko'rsatilmaydi, faqat "Mening ofisim yo'q" qoladi. Ofisi yo'q bo'lsa, "Mening ofisim yo'q" tugmasi oshpazga platforma boti orqali so'rov yuboradi (ism, telefon, guruh, izoh; bir foydalanuvchidan soatiga 3 tagacha)
   - `requestWriteAccess`: oshpaz boti mijozga shaxsiy xabar yubora olishi uchun
3. **Savat va tasdiqlash**: taomlar, izoh ("piyozsiz"), ofis, jami summa, qo'llangan bonus, to'lov usuli (naqd, karta o'tkazmasi yoki oshpaz ruxsat bergan bo'lsa nasiya)
4. **Buyurtmam**: holat (qabul qilindi → tayyorlanmoqda → yo'lda → yetkazildi), deadline'gacha tahrirlash yoki bekor qilish
5. **Tarix va balans**: o'tgan buyurtmalar, shu oshpazdagi qarz, "Qarzni to'lash" (karta raqamini nusxalash; 3-bosqichda Click/Payme havolasi), "Takrorlash" tugmasi
6. **Profil**: ism, telefon, ofis, til (o'zbek yoki rus), deadline eslatmasi (`reminders_enabled`). Ofis almashtirishda ham yuqoridagi qoida: faqat Mini App ochilgan guruhning ofislari
7. **Oshpazning "Mijoz ko'rinishi"**: oshpaz o'z Mini App'ida menyuni mijoz ko'zi bilan ko'radi. Bu alohida, faqat o'qish uchun sessiya: oshpazning o'z tokeni (faqat `cook` roli) mijoz sessiyasi emas; "Mijoz ko'rinishi" `POST /api/auth/miniapp/preview` orqali alohida token oladi (`customer` roli + `preview` belgisi, oshpaz tokenidan uzoq yashamaydi). Barcha yozuvchi `/api/customer` endpoint'lari bu sessiyaga, oshpazning profili bor-yo'qligidan qat'i nazar, 403 `cook_preview` qaytaradi: buyurtma berib bo'lmaydi, onboarding yo'q va oshpaz uchun `cook_customers` qatori yaratilmaydi

Bot mijozga shaxsiy xabar yuboradi: buyurtma qabul qilinganda (6-qadam), yo'lga chiqqanda va yetkazilganda (9-qadam, kuryer bilan) va haftada bir marta qarz bo'lsa (9-qadam). Deadline'dan 15 daqiqa oldin eslatma faqat mijoz uni yoqib qo'ygan bo'lsa yuboriladi (sozlama 6-qadamda, yuborish DeadlineReminders bilan 7-qadamda). Bot faqat `cook_customers.can_message` bo'lsa yozadi: mijoz botga yozganda yoki `requestWriteAccess`ga ruxsat berganda (`write_access_allowed` yoki Mini App'dagi "allowed") yoqiladi, shaxsiy xabar 403 bilan rad etilsa (mijoz botni bloklagan) o'chadi.

Qoidalar:

- Buyurtma faqat deadline'gacha qabul qilinadi, vaqtni server tekshiradi.
- Istisno (7-qadam): oshpaz yopilgan, lekin hali yetkazilmagan menyuga kech buyurtma qo'sha oladi (telefon buyurtmasi). Kech buyurtma darhol "tayyorlanmoqda" bo'ladi, bonus olmaydi (bonus qayta hisoblanmaydi) va uning ledger yozuvi shu tranzaksiyada yoziladi. Butun xulosa qayta yuborilmaydi: oshpazga platforma boti orqali qisqa "Qo'shimcha buyurtma" xabari ketadi (kim, qaysi ofis, nima va yangilangan oshxona jami). Oshpaz yopilgan menyudagi buyurtmani bekor qila oladi: porsiyalar bo'shatiladi, ledger'ga +total `adjustment` yoziladi, bonus qayta hisoblanmaydi, mijozga oshpaz botidan xabar ketadi (`can_message` bo'lsa). Mijoz yopilgan menyudagi buyurtmasini bekor qila olmaydi. Deadline o'tgan, lekin job menyuni hali yopmagan oraliqda (bir daqiqagacha) mijoz buyurtmasi rad etiladi; oshpazning telefon buyurtmasi yoki bekor qilishi esa avval menyuni job bilan bir xil yo'l bilan yopadi, keyin yopilgandan keyingi amal sifatida bajariladi. Yopilgan menyudagi buyurtmani tahrirlash (ledger tuzatishi bilan) — 9-qadam. "Bugun" ekranida deadline'ni 15 daqiqaga uzaytirish tugmasi bor: menyu ochiq va deadline o'tmagan bo'lsagina ishlaydi (menyu `FOR UPDATE` bilan qulflanadi). (7-qadam)
- Porsiya tugasa, taom "Tugadi" bo'ladi. Oxirgi porsiyani ikki kishi bir vaqtda olsa, faqat bittasiniki o'tadi.
- Bir mijoz bitta menyuga bitta buyurtma beradi va uni deadline'gacha tahrirlay oladi.
- Buyurtmani faqat deadline'gacha tahrirlash yoki bekor qilish mumkin. Tahrirda `sold_count` farq bo'yicha o'zgaradi: kamaygan taomlar porsiyasi bo'shatiladi, ko'payganlari limit bilan bitta atomik UPDATE orqali olinadi; hammasi bitta tranzaksiyada. Birorta taomga porsiya yetmasa, butun tahrir rad etiladi va hech narsa o'zgarmaydi. Buyurtma bekor qilinganda ham porsiyalar bo'shatiladi.
- Mijozning shu menyuda bekor qilinmagan buyurtmasi bor bo'lsa: so'rov xuddi shu `client_request_id` bilan kelsa, 200 va o'sha buyurtma qaytadi; boshqa `client_request_id` bilan kelsa, 409 va mavjud buyurtmaning id'si qaytadi. Bunda Mini App yangi buyurtma yaratmaydi, mavjudini tahrirlash ekranini ochadi. Oshpaz mijoz nomidan buyurtma qo'shganda ham shu qoida amal qiladi.
- Mijoz bir nechta oshpazdan buyurtma berishi mumkin, balans har bir oshpaz bo'yicha alohida yuritiladi.

## Oshpaz paneli

Oshpaz paneli ham Mini App ichida (oshpaz rejimi), chunki uy oshpazlari telefondan ishlaydi. Botdagi menyu tugmasi oshpazga panelni ochadi.

1. **Ro'yxatdan o'tish**: /start → "Men oshpazman" → ism, telefon, tuman, rasm → sinov davri boshlanadi → "Botimni yaratish" (oshpazning o'z boti yaratiladi va sozlanadi) → "Botni guruhga qo'shish" tugmasi (`startgroup` deep link) → bot guruhni shu oshpazga bog'laydi.
2. **Bugun** (bosh ekran): bugungi menyu holati, buyurtmalar soni va summasi, deadline taymeri, ofislar bo'yicha bonus holati, "Qabulni hozir yopish" tugmasi.
3. **Taomlar katalogi**: nom, tarkib, narx, rasm, kategoriya, standart porsiya limiti, faol yoki arxivda. Taom bir marta kiritiladi va har kuni qayta ishlatiladi.
4. **Kunlik menyu**
   - Katalogdan taom tanlash, shu kun uchun narx va limitni o'zgartirish
   - Deadline, yetkazish vaqti oralig'i, menyu chiqadigan guruhlar
   - "Kechagi menyuni nusxalash" va rejalashtirilgan e'lon (masalan, ertalab 08:00). Nusxa oshpazning shu sanadan oldingi oxirgi bekor qilinmagan menyusidan olinadi (dushanba juma menyusini oladi): taomlar, narx va limitlar, deadline va yetkazish soatlari; arxivdagi taomlar tushib qoladi
   - Bir oshpazda bir kunda bitta menyu (bekor qilingan menyu hisobga olinmaydi). Keyin ko'rib chiqiladi: bir kunda bir nechta menyu, masalan nonushta va tushlik
   - Rejalashtirilgan e'lon vaqti deadline'dan oldin bo'lishi kerak (rejalashtirishda tekshiriladi)
   - E'londan keyin taom qo'shish yoki "tugadi" deb belgilash; limitni o'zgartirish mumkin, lekin sotilgan porsiyadan pastga emas; narx e'londan keyin o'zgarmaydi
5. **Buyurtmalar** (jonli): ro'yxat, taom bo'yicha jami, ofis bo'yicha guruhlash. Telefon orqali kelgan buyurtmani mijoz nomidan qo'lda qo'shish, tahrirlash va bekor qilish. Telegram'dan foydalanmaydigan mijozni oshpaz ism va telefon bilan qo'shadi ("Rollar, kirish va xavfsizlik" → "Mijoz profillari"). Qabul yopilgach (7-qadam): har bir buyurtmani "To'landi" (naqd yoki karta) deb belgilash, "Xulosa" ekranida ofis bo'yicha "Hammasi to'landi" (to'lanmagan naqd buyurtmalar; kuryer naqdni olib kelgach).
6. **Deadline xulosasi** (avtomatik, platforma botiga ham keladi; Mini App'da "Xulosa" ekrani `GET /api/cook/menus/{id}/summary`; 7-qadam). Qabul yopilguncha xuddi shu ro'yxatlar "joriy holat" sifatida ko'rinadi
   - Oshxona ro'yxati: taom × soni
   - Qadoqlash ro'yxati: ofis → mijoz → taomlar va izoh
   - Yetkazish ro'yxati: ofislar tartibi (nomi bo'yicha), manzil va qavat, mas'ul shaxs va telefoni, yig'iladigan naqd summa (to'lanmagan naqd buyurtmalar)
   - Har bir ro'yxat alohida xabar; 4096 belgidan oshsa, qatorlar bo'yicha bo'linadi
   - Kuryer uchun havola (2-bosqich)
7. **Ofislar**: nom, manzil, xaritadagi nuqta, qavat va izoh, mas'ul shaxs, yetkazish narxi, bonus qoidalari.
8. **Mijozlar va qarzlar** (2-bosqich): ro'yxat, balans, nasiya limiti, to'lovni belgilash, hisob-kitob xabarini yuborish.
9. **Hisobotlar** (2-bosqich): kunlik, haftalik va oylik tushum, eng ko'p sotilgan taomlar, ofislar reytingi, to'lanmagan summa.
10. **Sozlamalar**: bot profili (nom, tavsif, rasm), ish kunlari, standart deadline va yetkazish vaqti, to'lov ma'lumotlari (mijozga ko'rsatiladigan karta raqami, keyinroq Click/Payme), nasiyaga ruxsat, til, "har bir yangi buyurtma haqida xabar" (`cooks.notify_each_order`, standart: faqat xulosa), obuna holati va tarif.

## Kuryer

Kuryerga akkaunt ham, ilova ham kerak emas: oshpaz unga shu kungi yetkazish ro'yxatining havolasini yuboradi (2-bosqich). Kuryer oshpazning o'zi, oila a'zosi yoki yollangan odam bo'lishi mumkin.

1. Qabul yopilgach, oshpaz panelda "Kuryerga havola" tugmasini bosadi. Kerak bo'lsa, ofislarni tanlaydi: ikki kuryer bo'lsa, ofislar ikkita havolaga bo'linadi.
2. Tizim havola yaratadi: `https://app.<domen>/c/<token>`. U faqat shu menyu va tanlangan ofislar uchun, 24 soat amal qiladi. Oshpaz havolani Telegram orqali kuryerga yuboradi.
3. Kuryer havolani telefonda ochadi va ofislar ro'yxatini ko'radi: manzil (xaritada ochish tugmasi bilan), qavat, mas'ul shaxs telefoni (bosib qo'ng'iroq qilish), har bir mijozning ismi va taomlari, ofisdan olinadigan naqd summa.
4. "Yo'lga chiqdim" bosilganda shu ofislardagi buyurtmalar "yo'lda" bo'ladi va mijozlarga bot xabari ketadi.
5. Kuryer har bir buyurtmani yoki butun ofisni "Yetkazildi" deb belgilaydi, mijozga xabar ketadi. Buyurtma qarz daftariga qabul yopilganda yozilgan (7-qadam qarori), yetkazish uni qayta yozmaydi.
6. Naqd pul olganda kuryer summani kiritadi. Bu tasdiqlanmagan to'lov bo'ladi va oshpaz pulni kuryerdan olgach, panelda tasdiqlaydi.
7. Kun oxirida oshpaz solishtirmani ko'radi, masalan: "olinishi kerak 420 000 so'm, kuryer belgilagan 380 000 so'm".

Kuryer faqat ofis mas'ullarining telefonini ko'radi, mijozlarning shaxsiy raqamlari unga ko'rsatilmaydi. Oshpaz o'zi yetkazsa, xuddi shu sahifani o'zi ochadi.

## Telegram bot

Platformada ikki turdagi bot bor: bitta platforma boti va har bir oshpazning o'z boti. Guruhdagi post va mijozga keladigan xabarlar oshpazning nomi va rasmi bilan chiqadi.

| Bot | Egasi | Nima qiladi |
| --- | --- | --- |
| Platforma boti | Siz | Oshpazni ro'yxatdan o'tkazadi, uning botini yaratadi va boshqaradi (manager bot), owner-bot va support |
| Oshpaz boti | Oshpaz (managed bot) | Guruhga menyu chiqaradi, mijozlarga xabar yuboradi, Mini App'ni ochadi. Faqat mijozlar bilan ishlaydi: oshpazga tegishli hamma narsa (xulosa, bildirishnomalar, `/today`, `/summary`) platforma botida (7-qadam qarori) |

**Oshpaz botini yaratish** (Managed Bots, Bot API 9.6, aprel 2026, [changelog](https://core.telegram.org/bots/api-changelog))

1. Platforma boti manager bot bo'lishi kerak: `getMe` javobida `can_manage_bots: true`. Bu BotFather'da qanday yoqilishini test botda tekshiring.
2. Oshpaz ro'yxatdan o'tgach, platforma boti "Botimni yaratish" tugmasini yuboradi. Tugma `https://t.me/newbot/<platforma_bot>/<taklif_username>?name=<oshpaz nomi>` havolasini ochadi, masalan `malika_oshxona_x7k2q9_bot` (username'da tasodifiy qism bor, oshpaz ID'si yo'q). Havola kimga berilsa (oshpazga va har bir owner'ga), o'sha odam uchun `bot_creation_requests`da 24 soatlik kutilayotgan so'rov yoziladi.
3. Oshpaz Telegram'da yaratishni tasdiqlaydi. Bot oshpazning mulki bo'ladi, platforma uni boshqaradi.
4. Platforma `managed_bot` update'ini oladi va tokenni `getManagedBotToken` bilan oladi. Bot faqat yaratuvchisi muddati o'tmagan so'rov egasi bo'lsa bog'lanadi; yaratuvchida bir nechta oshpaz uchun so'rov bo'lsa, taklif qilingan username bo'yicha tanlanadi. Aks holda bot bog'lanmaydi va owner'ga ogohlantirish ketadi: username o'zi hech narsani isbotlamaydi, uni istalgan odam band qilishi mumkin. 429 kelsa `retry_after` kutib qayta uriniladi; boshqa 4xx yakuniy.
5. Platforma botni API orqali sozlaydi: avval `setWebhook` (`/tg/{botId}`, alohida `secret_token` bilan), keyin `setMyName`, `setMyDescription`, `setMyShortDescription`, `setMyProfilePhoto` (oshpaz rasmi R2'dan, JPEG'ga o'girilib; ro'yxatdan o'tishda yuborilgan rasm avval R2'ga 800 px WebP bo'lib ko'chiriladi, `cooks.photo_key`), `setMyCommands`, `setChatMenuButton` (Mini App) va `setMySettings` (privacy mode). Har bir qadamning holati `cook_bot_setup_steps`da alohida; qadamlar bir-biriga bog'liq emas, muvaffaqiyatsizi job orqali o'sib boruvchi kutish bilan qayta uriniladi. `profile_synced_at` hammasi bajarilganda qo'yiladi.
6. Oshpaz panelda nom, tavsif yoki rasmni o'zgartirsa, o'zgarish shu metodlar bilan botga qo'llanadi. Uzunlik kiritish paytida Telegram limitlari bo'yicha tekshiriladi: nom 64, tavsif 512, qisqa tavsif 120 belgi (`PATCH /api/cook/bot-profile`). Rasm panelda almashtirilsa (`PUT /api/cook/photo`), u R2'ga yoziladi va botning rasm qadami qayta ochiladi: bot rasmi R2'dan qayta qo'yiladi.
7. Token almashsa, `managed_bot` update'i keladi: platforma yangi tokenni oladi va webhook'ni qayta o'rnatadi. Bitta bot bo'yicha operatsiyalar (sozlash, token yangilanishi, profil o'zgarishi) Postgres advisory lock bilan navbatma-navbat bajariladi; `cook_bots`da `xmin` concurrency token.

**Botning egasi.** Bot yaratishni tasdiqlagan Telegram akkaunti uning egasi bo'ladi. Ikki variant bor:

| Variant | Kim tasdiqlaydi | Afzalligi | Kamchiligi |
| --- | --- | --- | --- |
| A (MVP uchun tavsiya) | Platforma egasi o'z akkauntidan | Oshpaz hech narsa qilmaydi; Main Mini App kabi BotFather sozlamalarini owner o'zi qiladi; oshpaz ketsa, bot platformada qoladi | Bitta akkaunt yarata oladigan botlar soni cheklangan: ko'paysa, Telegram Premium yoki ikkinchi akkaunt kerak |
| B | Oshpazning o'zi | Bot boshidan oshpazniki | Onboarding'da oshpaz ishtirok etadi; BotFather sozlamalarini u qiladi |

A variantda oshpaz bilan oldindan kelishiladi: platformadan ketsa, bot unga topshiriladi.

**Mini App**

- Bitta React ilova hamma botlar uchun ishlaydi, URL'da bot ID bo'ladi: `https://app.<domen>/?b=<botId>`. Qo'shimcha parametrlar: `m` (menyu), `g` (imzolangan guruh havolasi, "Mijoz Mini App'i" 2), `p=orders` (`/orders`). Main Mini App'da ular `start_param` orqali keladi: `m_<menuId>_g_<groupId>_<imzo>`.
- Server `initData`ni shu botning tokeni bilan tekshiradi. Boshqa botning tokeni bilan imzolangan `initData` rad etiladi.
- `requestContact` natijasi Mini App'da tasdiq hisoblanmaydi: uning imzosi Telegram hujjatida yozilmagan. Mini App faqat "kontakt kutilmoqda" holatini boshlaydi (10 daqiqa), telefon esa `/tg/{botId}` webhook'iga kelgan contact xabari bilan tasdiqlanadi.
- Sarlavhada oshpazning rasmi va nomi turadi.
- Main Mini App'ni Bot API orqali yoqib bo'lmaydi (Bot API 10.5 holatiga, 4-qadamda tekshirilgan): faqat BotFather'da, botning egasi yoqadi. A variantda bu owner. Platforma botni sozlaganda `getMe` javobidagi `has_main_web_app`ni `cook_bots.has_main_web_app`ga yozadi. Yoqilmagan bo'lsa, guruhdagi tugma `t.me/<oshpaz_bot>?start=m_<menuId>`ni ochadi va bot shaxsiy chatda Mini App tugmasi bilan javob beradi (2 bosish).

**Guruhga ulash**

- Oshpaz o'z botini `t.me/<oshpaz_bot>?startgroup=g_<token>` havolasi orqali guruhga qo'shadi. Telegram guruhga `/start@<bot> g_<token>` yuboradi va guruh token egasi bo'lgan oshpazga bog'lanadi, botni kim qo'shganidan qat'i nazar. Token oshpazga tegishli (`group_link_tokens`), bir nechta guruhda ishlaydi va bekor qilinadi (`POST /api/cook/group-link/rotate`). Noma'lum, bekor qilingan yoki boshqa oshpazning tokeni guruhni bog'lamaydi, bot guruhdan chiqadi. Tokensiz qo'shilgan bot guruhni bog'lamaydi. `my_chat_member` bog'langan guruhdagi bot holatini kuzatadi.
- Privacy mode yoqilgan: bot guruh xabarlarini o'qimaydi, faqat o'zi post qiladi.
- Bot guruhdan chiqarilsa, `bot_removed_at` yoziladi, oshpaz va owner ogohlantiriladi.
- Bitta ofis guruhida bir nechta oshpazning boti bo'lishi mumkin.

**Menyu posti**

- Post oshpaz botidan chiqadi: rasm va matn (taomlar, narxlar, deadline, yetkazish vaqti).
- Tugma url turida: Main Mini App havolasi `t.me/<oshpaz_bot>?startapp=m_<menuId>_g_<groupId>_<imzo>` yoki yuqoridagi ikki bosishli yo'l (`start=` xuddi shu parametr bilan; bot javobidagi Mini App tugmasi `m` va `g`ni uzatadi, imzosi noto'g'ri `g` tashlab yuboriladi). web\_app turidagi inline tugma guruhda ishlamaydi, faqat shaxsiy chatda ishlaydi ([Bot API](https://core.telegram.org/bots/api)).
- Post rasmi: rasmi bor birinchi taom, bo'lmasa oshpaz rasmi, bo'lmasa matnli xabar. Telegram'ga JPEG yuboriladi (R2'dagi WebP'dan o'giriladi). Matn rasm izohining 1024 belgilik chegarasidan oshsa, rasm o'rniga matnli xabar (4096 belgigacha) yuboriladi.
- Post tili guruhniki: `tg_groups.language`, guruh ulanganda oshpazning tili qo'yiladi; oshpaz uni panelda har bir guruh uchun o'zgartiradi.
- Guruhga ofislar biriktiriladi (`group_offices`): oshpaz panelda har bir guruhga bir yoki bir nechta ofisni bog'laydi. Guruh postida faqat shu guruhga bog'langan ofislarning bonus progressi ko'rinadi ("IT ofis: 7/10 — yana 3 ta buyurtma bo'lsa, yetkazish tekin"); boshqa ofislarning nomi va progressi ko'rinmaydi, aks holda oshpazning mijozlari boshqa kompaniyalarga ochilib qoladi. Bog'langan ofis bo'lmasa, progress umuman ko'rsatilmaydi. Qolgan porsiyalar va "tugadi" belgisi hamma postlarda bir xil.
- Post jonli yangilanadi (`editMessageCaption`, matnli postda `editMessageText`): ko'pi bilan 30 soniyada bir marta va faqat matn o'zgargan bo'lsa (`menu_posts.last_text`). Rasmli post izohi 1024 belgidan oshsa, avval bonus qatorlari, keyin oxirgi taomlar ("…") tushib qoladi. Bot chiqarilgan guruhdagi postlar tahrirlanmaydi; tahrir doimiy rad etilsa (xabar o'chirilgan, huquq yo'q), shu post boshqa tahrirlanmaydi (`menu_posts.edits_stopped_at`).
- Yuborish: post `message_id` javob kelishi bilan darhol saqlanadi. Vaqtinchalik xato (429, 5xx, javob kelmadi) bo'lsa post `pending` qoladi va o'sib boruvchi kutish bilan qayta yuboriladi (`menu_posts.attempts`, `next_attempt_at`); 5 urinishdan keyin yoki doimiy xatoda `failed` bo'ladi. Guruh a'zolarga rasm yuborishni taqiqlasa (`sendPhoto` 400), post matn bilan yuboriladi. Doimiy xato Telegram'ning description'i bo'yicha ajratiladi: 403 yoki "bot was kicked", "not enough rights", "have no rights" va shu kabilar — bot guruhda yo'q yoki yozish taqiqlangan; "chat not found" — guruh topilmadi; "group chat was upgraded to a supergroup" — botni qaytadan ulash kerak. Bular oshpazga tushunarli matn bilan boradi. Qolgan 400 (va 401, 404) bizning xatomiz: Sentry'ga (Error log) va owner'ga yoziladi, oshpazga esa "texnik xato, tekshiryapmiz" ko'rsatiladi. Post `failed` bo'lsa, oshpazga platforma boti orqali (outbox) xabar ketadi: qaysi guruhga va nima sababdan chiqmadi. Panelda "Qayta yuborish" tugmasi postni yana `pending` qiladi.
- Rejalashtirilgan menyu `publish_at` kelganda ochiladi (`scheduled` → `open`) va postlari yuboriladi. Shu paytda deadline allaqachon o'tgan bo'lsa (masalan, server ishlamay qolgan), menyu ochilmaydi, qoralamaga qaytadi va oshpazga xabar ketadi.
- Deadline kelganda post "Qabul yopildi" deb o'zgaradi va tugma olib tashlanadi (7-qadam): menyu yopilishi updater'ni darhol uyg'otadi, u yopilgan menyuning postini bir marta tahrirlaydi (`menu_posts.closed_shown_at`). Yopilgan menyuning `pending` postlari yuborilmaydi.

**Buyruqlar**

| Buyruq | Qaysi bot | Kim uchun | Nima qiladi |
| --- | --- | --- | --- |
| /start | Platforma | Oshpaz, admin | Ro'yxatdan o'tish va "Botimni yaratish" tugmasi. Parametrlar: `c_` oshpaz taklifi, `i_` admin taklifi, src\_ oshpaz qayerdan kelgani |
| /start | Oshpaz boti | Mijoz | Salomlashish va Mini App tugmasi. `m_` parametri menyuni ochadi |
| /menu | Oshpaz boti | Mijoz | Bugungi menyu |
| /orders | Oshpaz boti | Mijoz | Mening buyurtmalarim |
| /today | Platforma | Oshpaz | Bugungi holat qisqacha: menyu holati, buyurtmalar soni va summasi, ofislar bo'yicha (7-qadam) |
| /summary | Platforma | Oshpaz | Bugungi xulosa hozir: qabul yopilgan bo'lsa yakuniy, aks holda joriy holat (7-qadam) |
| /stats, /cook, /errors, /trials | Platforma | Owner | "Owner-bot" bo'limiga qarang |
| /help | Ikkalasi | Hamma | Yordam va support kontakti (`settings.support_contact`, bo'lmasa platforma boti) |

**Texnik qoidalar**

- Har bir bot o'z webhook manzili (`/tg/{botId}`) va alohida `secret_token`ga ega. `X-Telegram-Bot-Api-Secret-Token` sarlavhasi shu botning siri bilan tekshiriladi.
- Tokenlar `cook_bots` jadvalida AES-GCM bilan shifrlanadi, kalit environment o'zgaruvchisida turadi. Token panelda ham, loglarda ham ko'rinmaydi.
- `TelegramBotClient` har bir token uchun bir marta yaratiladi va keshda saqlanadi.
- Har bir bot uchun alohida yuborish navbati bor. Taxminiy cheklovlar har bir bot uchun: soniyasiga 25 tadan, bitta guruhga daqiqasiga 20 tadan kam. 429 kelsa, `retry_after` kutiladi.
- Har bir update (bot ID, `update_id`) juftligi bo'yicha faqat bir marta qayta ishlanadi. Update bandi handler'ning o'zgarishlari bilan bitta tranzaksiyada commit qilinadi: handler o'rtasida xato yoki jarayon o'lsa, Telegram qayta yuborgan update qaytadan ishlanadi.
- Telegram'ga yuboriladigan xabarlar va ogohlantirishlar (transactional outbox, `outbox_messages`) o'zgarish bilan bitta tranzaksiyada yoziladi; ularni alohida sender yuboradi va xato bo'lsa qayta urinadi. Bitta chatga xabarlar tartib bilan, turli chatlarga parallel ketadi.
- Xatolar `bot_errors`ga bot ID bilan yoziladi.
- Matnlar ikki tilda (o'zbek lotin, rus), shablon sifatida bazada saqlanadi.

## Bonuslar, to'lov va qarz hisobi

Bonus deadline paytida bir marta, yakuniy hisoblanadi. Undan oldin mijoz faqat progressni ko'radi. Platforma pulni o'zi orqali o'tkazmaydi: pul doim to'g'ridan-to'g'ri oshpazga tushadi.

**Bonus qoidalari** (oshpaz har bir ofis yoki barcha ofislar uchun belgilaydi)

| Turi | Misol | Qanday qo'llanadi |
| --- | --- | --- |
| Ofis chegarasi: tekin yetkazish | Ofisdan kuniga 10+ buyurtma → yetkazish 0 so'm | Shu ofisdagi har bir buyurtmadan yetkazish haqi olib tashlanadi |
| Ofis chegarasi: sovg'a | 15+ buyurtma → har kishiga kompot | Sovg'a qadoqlash ro'yxatiga qo'shiladi |
| Ofis chegarasi: chegirma | 20+ buyurtma → 5% | Har bir buyurtma summasidan ayriladi |
| Sodiqlik (2-bosqich) | Har 10-tushlik tekin | Mijoz va oshpaz juftligi bo'yicha hisoblagich |

- Ofis bo'yicha bir xil turdagi qoidalardan faqat erishilgan eng yuqori chegara qo'llanadi. Chegara teng bo'lsa, ofisning o'z qoidasi umumiy qoidadan ustun; har xil turlar (tekin yetkazish, sovg'a, chegirma) birga qo'llanadi.
- Chegirma faqat taomlar summasidan (`subtotal`) olinadi, yetkazish haqidan emas, butun so'mga pastga yaxlitlanadi.
- Deadline'gacha bekor qilingan buyurtmalar hisobga olinmaydi.
- Qo'llangan har bir bonus `bonus_applications` jadvaliga yoziladi (buyurtma va qoida bo'yicha bitta; sovg'a summasi 0).
- Yopilganda buyurtmalar "qabul qilindi"dan "tayyorlanmoqda"ga o'tadi (7-qadam qarori).

**To'lov**

- MVP: mijoz naqd yoki karta o'tkazmasi bilan to'laydi, oshpaz buyurtmani "to'landi" deb belgilaydi (7-qadam, minimal shakl): bitta buyurtma (naqd yoki karta) yoki ofisning barcha to'lanmagan naqd buyurtmalari. Har bir buyurtma uchun bitta tranzaksiyada `payments` (confirmed), ledger'da `payment` (+total), buyurtma "to'landi" va `audit_log` (`actor_type = cook`). Faqat yopilgan menyudagi buyurtma belgilanadi (undan oldin ledger'da qarz yo'q). Ikki marta bosilsa, ikkinchi to'lov yaratilmaydi (buyurtma `FOR UPDATE`, ledger'da buyurtma bo'yicha unique indeks).
- 3-bosqich: Click va Payme to'lov havolasi oshpazning o'z merchant hisobiga ochiladi, webhook kelganda buyurtma avtomatik "to'landi" bo'ladi.

**Qarz (balans)**

- Har bir oshpaz va mijoz juftligi uchun yozuvlar daftari (`ledger_entries`) yuritiladi: yopilgan menyudagi buyurtma — qarz, to'lov — kirim. Balans shu yozuvlar yig'indisi. Qarz yozuvi menyu yopilganda (CloseDeadlines) barcha to'lov usullari uchun yoziladi: naqd buyurtma ham oshpaz "to'landi" deguncha qarz bo'lib turadi (7-qadam qarori). Kech buyurtma qarzi u qo'shilganda yoziladi.
- Qarz yozuvi manfiy, to'lov musbat summa bilan yoziladi. 0 so'mlik buyurtma uchun ledger yozuvi umuman yaratilmaydi.
- To'lov belgilanganda buyurtmalar eng eskisidan boshlab "to'landi" bo'ladi (umumiy summa bilan to'lov, 9-qadam; 7-qadamda buyurtma bo'yicha belgilanadi).
- Nasiya limitini oshpaz belgilaydi (masalan, 300 000 so'm). Limitdan oshganda yangi buyurtma yo ogohlantirish bilan o'tadi, yo bloklanadi: bu sozlamada tanlanadi.
- Limit tekshirilganda qarz = ledger'dagi qarz + ledger'ga hali tushmagan ochiq (bekor qilinmagan, yetkazilmagan) nasiya buyurtmalari, shu buyurtmaning o'zi bilan. (6-qadam, mijoz API'si bilan birga; 5-qadamda faqat ledger hisoblanadi) Mijozning "Qarzim" ekranidagi summa ham aynan shu formula bilan hisoblanadi (shu buyurtmasiz): aks holda mijoz "qarzim 0"ni ko'rib, buyurtmada limit xatosini oladi.
- Haftalik eslatma: oshpaz yoqib qo'ygan bo'lsa, qarzi bor mijozlarga har juma 16:00 da bot xabari yuboriladi.

**Oshpazlarning huquqiy maqomi.** 2026-yildan qandolat mahsulotlari hamda salat va gazak tayyorlash o'zini o'zi band qilganlar ro'yxatidan chiqarilgan ([spot.uz](https://www.spot.uz/oz/2025/03/26/self-employment/)). Soliq qo'mitasi bunday holda faoliyat turini almashtirish yoki YaTT sifatida ro'yxatdan o'tishni tavsiya qiladi ([soliq.uz](https://gov.uz/oz/soliq/news/view/112855)). Click/Payme merchant odatda rasmiy maqomni talab qiladi, shuning uchun 3-bosqichdagi to'lov integratsiyasi YaTT bo'lgan oshpazlar uchun bo'ladi.

## Super-admin panel

Panel kompyuter uchun alohida veb-ilova (`/web/admin`). U uchta savolga javob beradi: oshpazlar ishlatyaptimi, kim to'layapti va nima buzildi.

8-qadamda: dashboard, oshpazlar ro'yxati, oshpaz kartasining "Umumiy" va "Faollik" tablari, Hangfire dashboard'i (owner). Qolgani 9-qadamda (quyida belgilangan). Support hamma narsani ko'radi (telefonlar qisman), o'zgartirishlar faqat owner'da va har biri `audit_log`ga oldingi va keyingi qiymati bilan yoziladi.

1. **Dashboard**
   - KPI kartalari: faol oshpazlar (bugun va 7 kunda), bugungi buyurtmalar, bugungi GMV, MRR, sinovdagilar, muddati o'tgan to'lovlar
   - Grafik: 30 kunlik buyurtmalar va faol oshpazlar
   - "E'tibor talab qiladi" ro'yxati: 2+ ish kuni menyu chiqarmaganlar, sinovi 3 kun ichida tugaydiganlar, to'lovi kechikkanlar, bot guruhdan chiqarilganlar (oxirgi 7 kun), 24 soatda 5+ xato bo'lganlar
   - Raqamlar `v_cook_daily_stats`dan (5 daqiqada yangilanadi), "Metrikalar ta'riflari" formulalari bilan; "muddati o'tgan to'lov" — `due_at`i o'tgan `pending` hisob-faktura (hisob-fakturalar 9-qadamda yaratiladi)
2. **Oshpazlar ro'yxati**
   - Ustunlar: ism, telefon, tuman, holat, tarif, sinov tugashi, 7 kunlik buyurtmalar, oxirgi faollik, ketma-ket faol kunlar, platformaga qarz
   - Filtr (holat, tarif, faollik: haftalik faol, ketib qolish xavfi, faol emas; manba), qidiruv (ism, telefon; support telefon bo'yicha qidira olmaydi, aks holda yashirin raqamlarni topib olardi), saralash, CSV eksport (`audit_log`ga yoziladi; support uchun telefonlar qisman)
   - "Oshpaz taklif qilish": bir martalik taklif havolasini yaratadi
3. **Oshpaz kartasi** (tablar)
   - Umumiy: profil, holatni o'zgartirish, sinovni uzaytirish, tarif, manba (OLX, tanish), ichki izohlar
   - Faollik: 30 kunlik grafik, menyular, o'rtacha chek, unikal mijozlar, eng ko'p sotilgan taomlar
   - Bot va guruhlar: oshpaz boti (username, webhook holati, tokenni yangilash), ulangan guruhlar, oxirgi post, a'zolar soni (9-qadam)
   - Ofislar: har bir ofisning buyurtmalari va bonus chegarasiga necha marta yetgani (9-qadam)
   - Billing, Xatolar, Audit (9-qadam)
   - Tugmalar: "Oshpaz nomidan kirish", "Bloklash", "Telegram'da yozish" (9-qadam)
   - "Umumiy"da holat `suspended` qilinsa, oshpazning rejalashtirilgan menyulari qoralamaga qaytadi va yangi menyu e'lon qilinmaydi (409 `cook_suspended`) (8-qadam)
4. **Buyurtmalar**: barcha buyurtmalar jadvali (sana, oshpaz, ofis, mijoz, summa, holat, to'lov), filtrlar bilan. Faqat ko'rish uchun. (9-qadam)
5. **Billing** (9-qadam)
   - Tariflar: nom, oylik narx, buyurtma boshiga narx, sinov kunlari
   - Har oy 1-sanasida hisob-faktura avtomatik yaratiladi
   - Hisob-fakturalar ro'yxati, "to'landi" belgisi (naqd, karta, Click, Payme), eslatma yuborish
   - Daromad hisoboti: oy bo'yicha tushum, kutilayotgan summa, qarzdorlik
6. **Texnik monitoring**: bot xatolari jadvali, webhook holati (`getWebhookInfo`: kutayotgan update'lar, oxirgi xato), Hangfire job'lari holati (9-qadam) va dashboard'iga havola (8-qadam; dashboard faqat owner'ga ochiq: `/api/admin/hangfire`, `POST /api/admin/hangfire-session` beradigan 15 daqiqalik HttpOnly cookie bilan — Secure, SameSite=Strict, faqat shu yo'l uchun; bearer token sifatida qabul qilinmaydi).
7. **Xabarnoma**: oshpazlarga xabar (auditoriya: hamma, faol, sinovdagi, qarzdor), avval o'zingizga test yuborish, natija: yuborildi va xato soni. (9-qadam)
8. **Sozlamalar**: admin foydalanuvchilar (owner, support), standart sinov muddati (14 kun), to'lov muddati, kechki hisobot vaqti, matn shablonlari, ish kunlari. (9-qadam; kechki hisobot vaqti hozir `settings.nightly_report_time`da, `"HH:mm"`, standart 21:00)
9. **Audit log**: kim, qachon, nimani o'zgartirdi; filtr bilan. (9-qadam)

**Oshpaz holatlari**

| Holat | Qachon | Nima bo'ladi |
| --- | --- | --- |
| trial | Ro'yxatdan o'tganda | Hamma funksiya ochiq, sinov tugashiga 3 kun qolganda eslatma |
| active | Birinchi to'lovdan keyin | Odatdagi ish |
| past\_due | Hisob-faktura muddatidan 7 kun o'tsa | Ishlayveradi, oshpazga va owner'ga eslatma |
| suspended | Faqat owner qo'lda qo'yadi | Yangi menyu chiqarib bo'lmaydi, ma'lumotlar saqlanadi |
| churned | Owner belgilaydi yoki 30 kun faolliksiz | Statistikada alohida |

8-qadamda holatni owner paneldan qo'lda o'zgartiradi (`suspended` 8-qadamda ishlaydi). Avtomatik o'tishlar (sinov eslatmasi, `past_due`, 30 kun faolliksiz `churned`) TrialAndDueChecks bilan 9-qadamda.

## Owner-bot va bildirishnomalar

Owner-bot alohida bot emas, platforma botining owner rejimi: `admin_users` jadvalidagi Telegram ID'lar uchun ishlaydi. Sinov davrida eng foydali narsa kechki hisobot: "0 buyurtma"ni ko'rsangiz, ertasi kuni ertalab oshpazga qo'ng'iroq qilasiz.

**Kechki hisobot** (har kuni 21:00, sozlanadi: `settings.nightly_report_time`). Har bir owner'ga, sana bo'yicha bir marta (`alert_key = nightly:<sana>`). Job daqiqada bir tekshiradi: server 21:00 da ishlamay qolgan bo'lsa, shu kechqurun qaytganda yuboradi. Ro'yxatda trial, active va past\_due oshpazlar: `[OK]` — bugun faol (ikki va undan ko'p ofis bo'lsa, ofislar bo'yicha), `[!]` — ish kuni, lekin faol emas (menyusiz ish kunlari soni bilan), `[-]` — dam olish kuni. Namuna:

```
Bugun, 2-dekabr
Faol oshpazlar: 4/6 | Buyurtmalar: 87 | GMV: 3 480 000 so'm

[OK]  Malika opa: 31 buyurtma (IT Park 12, Bank 19)
[OK]  Shoira: 24 buyurtma
[!]   Dilnoza: 0 buyurtma, 2 ish kunidan beri menyu yo'q

Sinov tugayapti: Nodira (3 kun)
Xatolar: 2 (bot guruhdan chiqarilgan: 1)
```

**Owner buyruqlari**

| Buyruq | Nima qaytaradi |
| --- | --- |
| /stats | Bugungi va 7 kunlik asosiy raqamlar |
| /cook \<ism yoki telefon> | Oshpazning qisqa kartasi va paneldagi sahifasiga havola (`Admin:PanelUrl`); bir nechta topilsa, 5 tagacha ro'yxat |
| /errors | Oxirgi 10 ta xato |
| /trials | Sinovdagi oshpazlar va qolgan kunlar |

Buyruqlar owner va support uchun ishlaydi (support telefonni qisman ko'radi va telefon bo'yicha qidira olmaydi). Boshqa foydalanuvchining shu buyruqlari oddiy matn kabi ishlanadi: platforma ma'lumoti chiqmaydi.

**Darhol yuboriladigan ogohlantirishlar**

| Hodisa | Kimga | Qanchalik tez-tez |
| --- | --- | --- |
| Yangi oshpaz ro'yxatdan o'tdi | Owner | Darhol |
| Bot guruhdan chiqarildi | Oshpaz va owner | Darhol |
| Deadline xulosasi yuborilmadi | Owner | Darhol, menyu bo'yicha bir marta (xulosaning qaysi qismi yetmasa ham; `outbox_messages.failure_alert`, `alert_key`) |
| Menyu 3 marta ketma-ket yopilmadi | Owner | Darhol |
| Webhook'da 50+ kutayotgan update yoki 5 daqiqada xato | Owner | 30 daqiqada ko'pi bilan bir marta, bot bo'yicha (`alert_throttles`, `webhook:<botId>`) |
| Sinov 3 kundan keyin tugaydi (9-qadam) | Oshpaz | Kuniga bir marta |
| Hisob-faktura muddati o'tdi (9-qadam) | Oshpaz va owner | Bir marta, keyin haftada bir |

**Oshpazga bildirishnomalar**: yangi buyurtma (har biri yoki faqat xulosa, `cooks.notify_each_order`; 7-qadam, xulosa bilan birga), deadline'dan 30 daqiqa oldin joriy holat (7-qadam), qo'shimcha (kech) buyurtma (7-qadam), "Mening ofisim yo'q" so'rovi (6-qadam), nasiya limitidan oshgan mijoz (6-qadam; oshpaz faqat ogohlantiradigan rejimda, buyurtma berilganda yoki tahrirlanganda limitdan oshsa; bitta buyurtma bo'yicha bir marta, `orders.credit_alert_sent_at`). Hammasi platforma boti orqali (outbox).

## Landing page

Landing page oshpazlarni jalb qiladi va bitta harakatga chaqiradi: platforma botiga yozish. Dizayn manbasi: [Oshpazim — landing page](https://claude.ai/artifact/FFA4EgVeCkwpRrgbn45Ja4).

| Bo'lim | Mazmuni |
| --- | --- |
| Bosh qism | Sarlavha, qisqa tavsif, "Bepul sinab ko'rish" tugmasi, telefon ekranida guruhdagi menyu posti namunasi |
| Hozir va platforma bilan | Qo'lda sanash va daftar o'rniga avtomatik hisob |
| Qanday ishlaydi | 3 qadam: menyu, buyurtma, tayyor ro'yxatlar |
| Imkoniyatlar | O'z bot, ofis bonuslari, qarz daftari, qabul vaqti va porsiya limiti, yetkazish ro'yxati, hisobotlar |
| Pul | To'lov to'g'ridan-to'g'ri oshpazga, komissiya yo'q |
| Savollar | Ilova yuklash, botni kim yaratadi, telefon buyurtmalari, narx |
| Yakuniy chaqiruv | "Telegram'da yozish" tugmasi |

- Tugmalar `t.me/<platforma_bot>?start=src_landing` havolasini ochadi. `src_` parametri `cooks.source`ga yoziladi, shunda oshpaz qayerdan kelgani ko'rinadi.
- Landing pilotda hali yo'q imkoniyatni va'da qilmaydi (8-qadam qarori): 1-bosqichda yo'q narsa "Tez orada" belgisi bilan chiqadi. Hozir: "Hisobotlar" kartasi va "Qarz daftari"dagi mijozlar balansi ro'yxati bilan haftalik eslatma (9-qadam).
- Build paytidagi o'zgaruvchilar (`web/landing/.env.example`): `PUBLIC_PLATFORM_BOT_USERNAME` (majburiy, bo'lmasa build to'xtaydi), `PUBLIC_PRICE_MONTHLY` (bo'sh bo'lsa FAQ javobi faqat "Sinov davri bepul."), `PUBLIC_CONTACT_PHONE`, `PUBLIC_CONTACT_TELEGRAM` (bo'sh bo'lsa ko'rinmaydi), `PUBLIC_CF_ANALYTICS_TOKEN`, `PUBLIC_SITE_URL`.
- Sahifa shaxsiy ma'lumot yig'maydi: forma yo'q, faqat Telegram havolasi.
- Texnik: statik sayt (Astro), Cloudflare Pages'da, o'z domeni va HTTPS bilan.
- SEO va ulashish: title, description, favicon va Open Graph rasmi, havola Telegram'da ulashilganda chiroyli ko'rinishi uchun.
- Analitika: tashriflar Cloudflare Web Analytics'da, tugmani bosib kelgan oshpazlar esa botdagi `src_landing` orqali sanaladi.
- Til: o'zbek (lotin); rus versiyasi 2-bosqichda.
- To'ldirish kerak: mahsulot nomi, narx, bot username, telefon va Telegram kontaktlari.

## Rollar, kirish va xavfsizlik

Hech qayerda parol yo'q: kirish Telegram orqali tasdiqlanadi, server esa rollar va `cook_id` bo'yicha har bir so'rovni cheklaydi.

**Kirish**

- Mini App: frontend `initData`ni API'ga yuboradi. Server uni Mini App havolasidagi bot ID bo'yicha o'sha botning tokeni bilan HMAC-SHA256 orqali tekshiradi, `auth_date` 24 soatdan eski bo'lsa rad etadi, keyin rollari yozilgan 12 soatlik JWT beradi: oshpaz o'z botining Mini App'ida faqat `cook` roli bilan kiradi (o'z oshxonasida mijoz emas), boshqa oshpazning Mini App'ida va har qanday boshqa foydalanuvchi `customer` roli bilan. Oshpazning "Mijoz ko'rinishi" alohida, faqat o'qish uchun sessiya ("Mijoz Mini App'i" 7).
- Admin panel: Telegram Login Widget. Server hash'ni tekshiradi, `auth_date` 10 daqiqadan eski bo'lsa rad etadi va Telegram ID `admin_users`da bo'lsa, 8 soatlik JWT beradi.
- Kuryer havolasi: tasodifiy 32 belgili token, faqat bitta menyu uchun, 24 soatda eskiradi. Ko'rish va "yetkazildi" belgisidan boshqa ruxsat yo'q.

**Ruxsatlar**

| Harakat | Mijoz | Oshpaz | Kuryer | Support | Owner |
| --- | --- | --- | --- | --- | --- |
| Buyurtma berish | Ha | Mijoz nomidan | — | — | — |
| Oshpaz ma'lumotlari (menyu, ofis, mijozlar) | — | O'ziniki | — | Ko'rish | Ha |
| Yetkazish ro'yxati | — | Ha | O'z havolasi | Ko'rish | Ha |
| Barcha oshpazlar va statistika | — | — | — | Ha | Ha |
| Oshpaz nomidan kirish | — | — | — | Faqat ko'rish | Ha |
| Billing, bloklash, xabarnoma | — | — | — | — | Ha |
| Sozlamalar va adminlar | — | — | — | — | Ha |

**Oshpazlar ma'lumotini ajratish**: oshpazga tegishli har bir jadvalda `cook_id` bor. API'da EF Core global query filter har bir so'rovni JWT'dagi `cook_id` bilan cheklaydi. Integratsion test A oshpaz B oshpazning birorta ham ma'lumotini ololmasligini tekshiradi.

**Mijoz profillari**

- `cook_customers.user_id` o'zgarmas: oshpaz API uni hech qachon o'zgartirmaydi va mavjud foydalanuvchining `user_id`sini ko'rsatib profil yarata olmaydi.
- Yangi profilni yo mijozning o'z sessiyasi (Mini App, `initData`) yaratadi, yo oshpaz telefon mijozini qo'shganda yangi foydalanuvchi bilan birga yaratiladi.
- Telefon mijozi: oshpaz uni ism va telefon bilan qo'shadi, `users.telegram_user_id` NULL bo'ladi. Bunday foydalanuvchi faqat shu oshpazga ko'rinadi va bot unga xabar yubormaydi.
- Shu odam keyin shu oshpazning Mini App'ini ochib telefonini tasdiqlasa, tizim shu oshpazdagi telefon profilini uning Telegram profiliga birlashtiradi. Birlashtirish faqat contact kelgan botning oshpazi doirasida: A oshpazning botida tasdiqlash B oshpaz qo'shgan telefon profiliga tegmaydi; u shu odam telefonini B'ning botida tasdiqlaganda birlashadi (6-qadam qarori: telefon har bir oshpazda alohida tasdiqlanadi). Tasdiq faqat bot webhook'idan keladi: Mini App `requestContact` chaqirganda "kontakt kutilmoqda" holati (`phone_verification_requests`, 10 daqiqa) yoziladi; oshpaz botiga shaxsiy chatda contact xabari kelib, `contact.user_id` yuboruvchining `from.id`siga teng bo'lsa, telefon tasdiqlangan hisoblanadi. Mini App callback'ining o'zi hech narsani birlashtirmaydi.
- Mijoz sessiyasida (Mini App, `initData`) mijoz faqat o'z qatorlarini ko'radi: `cook_customers`, `orders`, `order_items`, `ledger_entries` va `payments`da `cook_id` filtridan tashqari mijoz filtri (`CustomerFilter`) ham bor, shuning uchun biror endpoint'da filtr unutilsa ham boshqa mijozning ma'lumoti chiqmaydi. Boshqa mijozning buyurtmasi 404 qaytaradi. Faqat ommaviy agregat (ofis bonus progressi uchun buyurtmalar soni) shu filtrni aylanib o'tadi va qator qaytarmaydi.
- Telefon mijozning shu oshpazdagi profili yaratilishidan oldin tasdiqlanadi. Aks holda oshpaz qo'shgan telefon profili (buyurtmalari va balansi bilan) birlashtirilmay qoladi, chunki bir oshpazda bitta odamning ikkita profili bo'lmaydi. Bu `user_id` o'zgaradigan yagona holat: uni faqat shu tizim jarayoni bajaradi, oshpaz API hech qachon.

**Oshpaz nomidan kirish**

- Sabab yozish majburiy, sessiya 30 daqiqa davom etadi.
- Ekranda sariq banner turadi: "Siz Malika opa nomidan ko'ryapsiz".
- Standart rejim faqat ko'rish uchun. O'zgartirish uchun owner alohida tasdiqlaydi.
- Kirish va har bir o'zgarish `audit_log`ga yoziladi.

**Boshqa qoidalar**

- `audit_log`ga admin harakatlari va pulga oid har bir o'zgarish (to'lov, balans tuzatish, bonusni qo'lda o'zgartirish) oldingi va keyingi qiymati bilan yoziladi. Har yozuvda kim qilgani turadi: `actor_type` (owner, support, cook, courier, system); owner, support va oshpaz uchun `actor_user_id`, kuryer uchun `courier_link_id`. Oshpaz ma'lumotiga oid yozuvda `cook_id` bor va `audit_log` shu `cook_id` bo'yicha filtrlanadi. Oshpaz uchun audit endpoint yo'q.
- Rate limit: buyurtma API'siga bir foydalanuvchidan daqiqasiga 30 tagacha so'rov.
- CORS yo'q: har bir frontend domeni `/api`ni Caddy orqali backend'ga proxy qiladi. Maxfiy kalitlar environment o'zgaruvchilarida saqlanadi.
- Support telefon raqamlarni qisman ko'radi (+998 90 \*\*\* \*\* 12), owner to'liq ko'radi. CSV eksport audit'ga yoziladi.
- Mijoz ma'lumotini o'chirishni so'rasa, profil anonimlashtiriladi, buyurtmalar tarixi summalar bilan qoladi.

## Ma'lumotlar modeli

Model 36 ta jadvaldan iborat. Pul `bigint`da butun so'm bilan saqlanadi, vaqt `timestamptz`da (UTC), ekranda esa Asia/Tashkent vaqtida ko'rsatiladi.

| Jadval | Asosiy maydonlar | Izoh |
| --- | --- | --- |
| users | telegram\_user\_id (unique; telefon mijozida NULL), first\_name, username, phone (telegram\_user\_id NULL bo'lsa majburiy), language, deleted\_at | Har qanday Telegram foydalanuvchi yoki oshpaz qo'shgan telefon mijozi |
| admin\_users | user\_id, role (owner, support) | Panelga kira oladiganlar |
| cooks | owner\_user\_id, display\_name, photo\_key (R2), phone, district, status, trial\_ends\_at, plan\_id, source, work\_days, default\_deadline, payment\_details (jsonb), credit\_allowed, credit\_block, last\_active\_at, notes, photo\_file\_id (ro'yxatdan o'tishdagi rasmning Telegram file\_id'si; botni sozlashda R2'ga ko'chiriladi), default\_delivery\_from, default\_delivery\_to (Toshkent soati); payment\_details: `{"card_number", "card_holder"}` | Oshpaz (tenant) |
| cook\_bots | cook\_id, bot\_id (unique), username, token\_encrypted, webhook\_secret, status (active, token\_revoked, disabled), profile\_synced\_at, has\_main\_web\_app; unique (cook\_id) | Oshpazning managed boti |
| cook\_customers | cook\_id, user\_id (o'zgarmas), office\_id, credit\_limit, reminders\_enabled, can\_message; unique (cook\_id, user\_id) | Mijozning shu oshpazdagi profili |
| invites | type (cook, admin), token (unique), created\_by, used\_by, expires\_at, used\_at | Taklif havolalari |
| tg\_groups | cook\_id, cook\_bot\_id, chat\_id, title, member\_count, bot\_status, bot\_removed\_at, linked\_at, language (post tili; standart oshpazning tili); unique (cook\_bot\_id, chat\_id) | Ulangan guruhlar |
| group\_offices | cook\_id, group\_id, office\_id; unique (group\_id, office\_id) | Guruhga biriktirilgan ofislar: post shu ofislarning bonus progressini ko'rsatadi |
| offices | cook\_id, name, address, lat, lng, floor\_note, contact\_name, contact\_phone, delivery\_fee, active | Yetkazish nuqtalari |
| dishes | cook\_id, name, description, category, price, photo\_key (R2), default\_limit, archived | Taomlar katalogi |
| daily\_menus | cook\_id, date (bekor qilinmaganlar orasida unique (cook\_id, date): kuniga bitta menyu), deadline\_at, delivery\_from, delivery\_to, status (draft, scheduled, open, closed, delivered, cancelled), publish\_at, closed\_at, close\_failures (ketma-ket yopilmagan urinishlar), last\_close\_error | Kunlik menyu |
| daily\_menu\_items | menu\_id, dish\_id, price, portion\_limit, sold\_count, sold\_out | Menyudagi taom |
| menu\_posts | cook\_id, menu\_id, group\_id, status (pending, posted, failed), message\_id (posted bo'lganda), posted\_at, error, last\_edited\_at, attempts, next\_attempt\_at, last\_text, has\_photo, edits\_stopped\_at; unique (menu\_id, group\_id) | Menyuning guruhdagi posti: e'lon nishoni va yuborilgan xabar |
| orders | cook\_id, menu\_id, cook\_customer\_id, office\_id, status, subtotal, delivery\_fee, discount, total, payment\_method, paid\_status, comment, delivered\_at, created\_by, credit\_alert\_sent\_at (oshpazga limit ogohlantirishi yuborilgan vaqt), client\_request\_id (unique) | Buyurtma |
| order\_items | order\_id, menu\_item\_id, qty, unit\_price, line\_total | Buyurtma qatorlari |
| bonus\_rules | cook\_id, office\_id (null = hammasi), type, threshold, value (jsonb: tekin yetkazish — null, sovg'a — `{"text"}`, chegirma — `{"percent": 1–100}`), active | Bonus qoidalari |
| bonus\_applications | rule\_id, menu\_id, office\_id, order\_id, amount | Qo'llangan bonuslar |
| ledger\_entries | cook\_id, cook\_customer\_id, type (order\_charge, payment, adjustment), amount, order\_id, payment\_id, created\_by | Qarz daftari |
| payments | cook\_id, cook\_customer\_id, amount, method (cash, card, click, payme), external\_id, status (confirmed, pending), courier\_link\_id, note, created\_by | Mijoz to'lovlari |
| plans | name, monthly\_price, per\_order\_price, trial\_days, active | Platforma tariflari |
| invoices | cook\_id, period\_start, period\_end, amount, status, due\_at, paid\_at, method; unique (cook\_id, period\_start) | Oshpazga hisob-faktura |
| courier\_links | cook\_id, menu\_id, courier\_name, office\_ids (null = hammasi), token (unique; bekor qilinganda NULL), expires\_at, started\_at, revoked\_at | Kuryer havolalari; o'chirilmaydi |
| events | cook\_id, user\_id, type, payload (jsonb) | Analitika hodisalari |
| bot\_errors | cook\_id, bot\_id, chat\_id, method, error\_code, description, resolved\_at | Telegram xatolari |
| audit\_log | actor\_type (owner, support, cook, courier, system), actor\_user\_id, courier\_link\_id, cook\_id, impersonating\_cook\_id, action, entity, entity\_id, before, after, reason | Admin harakatlari va pulga oid o'zgarishlar |
| broadcasts | text, audience (jsonb), sent\_count, failed\_count, created\_by | Oshpazlarga xabarnoma |
| message\_templates | key, lang, text, cook\_id (null = umumiy) | Bot matnlari |
| settings | key, value (jsonb) | Platforma sozlamalari |
| phone\_verification\_requests | user\_id, bot\_id, expires\_at, verified\_at; unique (user\_id, bot\_id) | Telefon tasdig'ini kutish holati (10 daqiqa); tasdiq bot webhook'idagi contact xabaridan |
| cook\_registrations | user\_id (unique), step (name, phone, district, photo), source, invite\_token, display\_name, phone (E.164), district | Platforma botida davom etayotgan oshpaz ro'yxatdan o'tishi |
| bot\_creation\_requests | cook\_id, creator\_telegram\_id, suggested\_username, expires\_at, used\_at | "Botimni yaratish" havolasi berilgan odam; bot faqat shu orqali bog'lanadi |
| cook\_bot\_setup\_steps | cook\_id, cook\_bot\_id, kind (webhook, name, description, short\_description, photo, commands, menu\_button, settings), done\_at, attempts, next\_attempt\_at, last\_error; unique (cook\_bot\_id, kind) | Botni sozlash qadamlari |
| group\_link\_tokens | cook\_id, token (unique), revoked\_at | `startgroup=g_<token>` havolasi tokeni |
| outbox\_messages | bot\_id, chat\_id, method, payload (jsonb), attempts, next\_attempt\_at, sent\_at, failed\_at, last\_error | Telegram'ga yuboriladigan chaqiruvlar (transactional outbox) |
| telegram\_updates | bot\_id, update\_id (birgalikda PK), kind, created\_at | Qabul qilingan update'lar: har biri bir marta ishlanadi; tanasi saqlanmaydi, 7 kun turadi |
| alert\_throttles | key (PK, masalan `webhook:<botId>`), sent\_at | Ma'lum oraliqda bir martadan ko'p yuborilmaydigan owner ogohlantirishlari (8-qadam) |

`orders`da (menu\_id, cook\_customer\_id) juftligi bekor qilinmagan buyurtmalar orasida unique bo'ladi. `events.type` qiymatlari: menu\_published, order\_created, order\_cancelled, menu\_closed, summary\_sent, payment\_marked, cook\_registered, group\_linked, group\_unlinked.

## Metrikalar ta'riflari

Har bir raqam panel, owner-bot va hisobotlarda bitta formula bilan hisoblanadi. Hammasi `v_cook_daily_stats` materialized view'iga tayanadi: cook\_id, date, menu\_published, orders, gmv, unique\_customers. View har 5 daqiqada yangilanadi.

Sana: buyurtma o'z menyusining sanasi (`daily_menus.date`) hisobiga tushadi, qachon berilganidan qat'i nazar. `created_at`ga asoslangan hisoblar (masalan, to'lovlar) Toshkent kuni bo'yicha.

Platforma yig'indilari (faol oshpazlar, buyurtmalar, GMV, 30 kunlik grafik) faqat hozir trial, active va past\_due holatidagi oshpazlar bo'yicha hisoblanadi: `suspended` yoki `churned` oshpazning ochiq menyusi buyurtma olsa ham, u panel, `/stats` va kechki hisobotdagi yig'indilarga kirmaydi (8-qadam qarori).

| Metrika | Formula |
| --- | --- |
| Ish kuni | Oshpazning `work_days` ro'yxatidagi kun (standart: dushanba–juma) |
| Faol oshpaz (kun) | Shu kuni menyu e'lon qilgan va kamida 1 ta bekor qilinmagan buyurtma olgan |
| Haftalik faol oshpaz | Oxirgi 7 kunda kamida 3 ish kuni faol |
| Ketma-ket faol kunlar | Bugundan orqaga uzilmagan faol ish kunlari soni. Bugungi deadline hali o'tmagan bo'lsa, kechadan sanaladi |
| Oxirgi faollik | Panelga oxirgi kirish yoki oxirgi menyu e'loni, qaysi biri keyinroq bo'lsa. Panelga kirish `cooks.last_active_at`ga oshpaz rejimidagi so'rovda yoziladi, 5 daqiqada ko'pi bilan bir marta |
| Menyusiz ish kunlari | Bugundan orqaga uzilmagan, menyu e'lon qilinmagan ish kunlari (ro'yxatdan o'tgan kundan beri). Bugun deadline'i (menyu bo'lmasa oshpazning standart deadline'i, u ham bo'lmasa 12:00) o'tgach sanaladi |
| Buyurtmalar soni | status ≠ cancelled bo'lgan buyurtmalar |
| GMV | Bekor qilinmagan buyurtmalar `total` yig'indisi (to'langan va to'lanmagan) |
| O'rtacha chek | GMV / buyurtmalar soni |
| Unikal mijozlar | Davr ichidagi turli `cook_customer_id`lar soni |
| MRR | active va past\_due oshpazlar bo'yicha: monthly\_price + per\_order\_price × oxirgi 30 kun buyurtmalari |
| Ketib qolish xavfi | trial yoki active oshpaz 2 ketma-ket ish kuni menyu chiqarmagan |
| Bonus chegarasiga yetish ulushi | Chegaraga yetgan (ofis, menyu) juftliklari / buyurtma bo'lgan barcha (ofis, menyu) juftliklari |
| Sinovdan to'lovga o'tish | Oy ichida sinovi tugab active bo'lgan oshpazlar / shu oyda sinovi tugagan oshpazlar |

MVP muvaffaqiyat mezoni: 2 hafta ichida kamida 2–3 oshpaz haftalik faol bo'lsa va kamida bittasi to'lashga rozi bo'lsa.

## Background job'lar va texnik talablar

Platformaning yuragi — deadline'ni yopadigan job. U har daqiqada ishlaydi va har bir menyu uchun alohida tranzaksiyada menyuni yopadi, bonusni hisoblaydi, qarz yozuvlarini yaratadi.

| Job | Qachon | Nima qiladi | Takrorlanmaslik |
| --- | --- | --- | --- |
| PublishScheduledMenus | Har 5 soniya (BackgroundService, e'londa darhol) | `publish_at` vaqti kelgan menyularni ochadi va `pending` postlarni guruhlarga yuboradi | Faqat `pending` qator yuboriladi; (menu\_id, group\_id) unique |
| CloseDeadlines | Har daqiqa (Hangfire) | Deadline o'tgan menyuni yopadi, bonus va ledger yozadi, xulosani oshpazga yuboradi (platforma boti), postni yangilaydi | `FOR UPDATE SKIP LOCKED`, holat open → closed bir marta; ledger va bonus uchun unique indekslar |
| UpdateMenuPosts | Har 30 soniya (BackgroundService; menyu yopilganda darhol) | O'zgargan menyular postidagi hisoblagichni yangilaydi; yopilgan menyu postini "Qabul yopildi" qiladi | Faqat o'zgarish bo'lsa; yopilish bir marta (`closed_shown_at`) |
| DebtReminders | Juma 16:00 | Qarzi bor mijozlarga eslatma | Mijoz va hafta bo'yicha bir marta |
| NightlyOwnerReport | Har kuni 21:00 (`settings.nightly_report_time`; Hangfire har daqiqa tekshiradi) | Owner-botga hisobot | Sana bo'yicha bir marta (`alert_key`) |
| GenerateInvoices (9-qadam) | Har oy 1-sanasi 03:00 | Oshpazlarga hisob-faktura | unique (cook\_id, period\_start) |
| TrialAndDueChecks (9-qadam) | Har kuni 09:00 | Sinov va to'lov muddatlari, holat o'tishlari | Har bir o'tish bir marta |
| WebhookHealthCheck | Har 5 daqiqa | `getWebhookInfo`, platforma boti va har bir faol oshpaz boti bo'yicha, muammo bo'lsa ogohlantirish | Bot bo'yicha 30 daqiqada bir marta (`alert_throttles`) |
| RefreshStatsView | Har 5 daqiqa | `REFRESH MATERIALIZED VIEW CONCURRENTLY` | — |
| CleanupExpiredLinks | Har kuni 04:00 | Eskirgan taklif havolalarini o'chiradi; eskirgan kuryer havolasini o'chirmaydi, tokenini bekor qiladi (`token` = NULL, `revoked_at`) | — |
| DeadlineReminders | Har daqiqa (Hangfire) | 30 daqiqa qolganda oshpazga joriy holat (platforma boti), 15 daqiqa qolganda eslatmani yoqqan, `can_message` va shu menyuda buyurtmasi yo'q mijozlarga oshpaz botidan xabar | Menyu va xabar turi bo'yicha bir marta (`daily_menus.cook_reminder_sent_at`, `customer_reminder_sent_at`) |
| NightlyBackup | Har kuni 03:30 | pg\_dump → age bilan shifrlash → R2'ga yuklash; muvaffaqiyatsiz bo'lsa owner'ga ogohlantirish | Sana bo'yicha bitta fayl |

Hangfire'da eng qisqa takrorlanish 1 daqiqa, shuning uchun UpdateMenuPosts va PublishScheduledMenus oddiy `BackgroundService` bo'ladi. Hangfire jadvallari PostgreSQL'ning `hangfire` sxemasida; cron UTC'da (Toshkent doimiy +05:00), scheduler 5 soniyada bir tekshiradi. "Qabulni hozir yopish" menyuni shu so'rovning o'zida, job bilan bir xil yo'l bilan yopadi.

**Menyu e'loni.** Menyu e'lon qilinganda (darhol yoki `publish_at` bo'yicha) tanlangan har bir guruh uchun `menu_posts`da `pending` qator yaratiladi. PublishScheduledMenus shu qatorlarni yuboradi: muvaffaqiyatli bo'lsa `posted` (`message_id`, `posted_at`), xato bo'lsa `failed` va `error`.

**CloseDeadlines xatolari.** Har bir menyu alohida tranzaksiyada yopiladi: bitta menyuning xatosi qolganlarini to'xtatmaydi. Xato Sentry'ga yoziladi, menyuning `close_failures` hisoblagichi oshadi va `last_close_error` saqlanadi; muvaffaqiyatli yopilganda hisoblagich nolga qaytadi. Bitta menyu 3 marta ketma-ket yopilmasa, owner'ga bir marta ogohlantirish ketadi. Xato bergan menyu shu aylanishda qayta olinmaydi, keyingi daqiqada qayta uriniladi. Buyurtma tranzaksiyasi menyuni `FOR SHARE` bilan ushlab turgan bo'lsa, job uni o'tkazib yuboradi (SKIP LOCKED) va keyingi aylanishda yopadi.

**Kuryer havolalari** o'chirilmaydi: naqd pulni qaysi kuryer olgani `payments.courier_link_id` orqali tarixda qoladi. Eskirgan havolaning faqat tokeni bekor qilinadi.

**Texnik talablar**

- **Vaqt**: hamma hisob Asia/Tashkent (UTC+5) bo'yicha.
- **Pul**: butun so'm, `bigint`; kasr sonlar ishlatilmaydi.
- **Takroriy so'rov**: buyurtma `client_request_id` (UUID) bilan yuboriladi, takroriy so'rov o'sha buyurtmani qaytaradi (parallel kelgan takroriy so'rov ham). Shu mijozning shu menyudagi boshqa `client_request_id` bilan kelgan ikkinchi buyurtmasi 409 oladi ("Mijoz Mini App'i" → "Qoidalar").
- **Porsiya limiti** bitta atomik so'rov bilan: `UPDATE daily_menu_items SET sold_count = sold_count + @qty WHERE id = @id AND (portion_limit IS NULL OR sold_count + @qty <= portion_limit)`. 0 qator o'zgarsa, taom "tugadi".
- **Deadline** serverda tekshiriladi; Mini App'dagi taymer faqat ko'rsatish uchun.
- **Tranzaksiyalar**: buyurtma, uning qatorlari va `sold_count` bitta tranzaksiyada; deadline yopish, bonus va ledger ham bitta tranzaksiyada (har bir menyu uchun alohida).
- **Indekslar**: orders (cook\_id, created\_at), orders (menu\_id), daily\_menus (status, deadline\_at), events (cook\_id, created\_at), ledger\_entries (cook\_customer\_id).
- **Tezlik**: Mini App 4G'da 2 soniyadan tez ochiladi, JS bundle gzip'da 250 KB dan kichik, API javoblarining p95 qiymati 300 ms dan past.
- **Rasmlar**: yuklash 10 MB gacha; faqat JPEG, PNG, WebP (Mini App fayl tanlashda shularni so'raydi, iPhone HEIC'ni JPEG'ga o'giradi); piksel chegarasi sarlavhadan, dekodlashdan oldin: oddiy (baseline) JPEG va WebP 100 MP (kichik o'lchamda dekodlanadi), PNG va progressive JPEG 40 MP (to'liq o'lchamda dekodlanadi); EXIF orientation piksellarga qo'llanadi; EXIF/GPS, XMP, IPTC, ICC to'liq o'chiriladi; eng uzun tomoni 800 px WebP; bir vaqtda ko'pi bilan 2 ta rasmga ishlov beriladi. Telegram'ga R2'dagi WebP'dan JPEG qilib yuboriladi. Testlarda R2 o'rniga soxta saqlagich; dev uchun alohida `oshpazim-dev` bucket, unga qarshi bitta integratsion test (kalit bo'lmasa, masalan CI'da, skip); MinIO ishlatilmaydi.
- **Til**: o'zbek (lotin) va rus; interfeys matnlari i18n fayllarda, bot matnlari `message_templates`da.
- **Loglar**: har bir so'rovda correlation id, xatolar Sentry'da, Telegram update'lari debug uchun 7 kun saqlanadi.
- **Zaxira**: har kecha pg\_dump, 14 kun saqlanadi, oyiga bir marta tiklab sinaladi.
- **Migratsiyalar**: EF Core migrations, deploy paytida avtomatik qo'llanadi.
- **Muhitlar**: dev (lokal, webhook uchun cloudflared tunnel, alohida test bot) va prod.

## Qabul mezonlari

AI yozgan kodni shu ro'yxat bo'yicha tekshiring: har bir band avtomatik test yoki qo'lda sinov bo'ladi.

**Mijoz**

- [ ] Guruhdagi tugma Mini App'ni shu menyu bilan ochadi (iOS, Android, Desktop).
- [ ] Yangi mijoz telefon va ofisni kiritib, 1 daqiqadan kam vaqtda buyurtma beradi.
- [ ] Deadline'dan 1 soniya keyin yuborilgan buyurtma rad etiladi. (buyurtma servisi 5-qadam; mijoz API'si 6-qadam)
- [ ] Limit 5 porsiya bo'lib, 6 kishi bir vaqtda buyurtma bersa: 5 tasi o'tadi, 1 tasiga "tugadi" deyiladi. (buyurtma servisi 5-qadam; mijoz API'si 6-qadam)
- [ ] Bir xil `client_request_id` bilan ikki marta yuborilgan so'rov bitta buyurtma yaratadi. (buyurtma servisi 5-qadam; mijoz API'si 6-qadam)
- [ ] Buyurtmadan keyin 30 soniya ichida guruh postidagi bonus progressi yangilanadi. (oshpaz qo'shgan buyurtma bilan 5-qadam; mijoz buyurtmasi bilan 6-qadam)
- [ ] Oshpaz telefon orqali qo'shgan profil, shu odam shu oshpazning Mini App'ini ochib telefonini tasdiqlagach, uning Mini App'dagi profili bilan birlashtiriladi. Tasdiq faqat shu oshpaz botining webhook'iga kelgan contact xabaridan (`contact.user_id` = `from.id`); soxta Mini App callback'i birlashtirmaydi. Boshqa oshpazning botida tasdiqlash bu profilni birlashtirmaydi: A'da tasdiqlansa faqat A'dagi profil birlashadi, B'dagisi B'da tasdiqlangandagina. (3-qadam; oshpaz doirasi 6-qadamda)
- [ ] Yangi mijoz onboarding'ida telefon shu oshpazdagi profil yaratilishidan oldin tasdiqlanadi: oshpaz telefon orqali qo'shgan odam Mini App'ni birinchi marta ochganda uning buyurtmalari va balansi shu profilda qoladi, ikkinchi profil yaratilmaydi. (6-qadam)

**Oshpaz**

- [ ] Bot guruhga qo'shilgandan keyin 1 daqiqa ichida guruh oshpaz panelida ko'rinadi. (4-qadam)
- [ ] Platforma botida oshpaz uchun `/today` bugungi holatni qisqacha, `/summary` joriy xulosani hozir yuboradi; boshqa foydalanuvchiga oshpaz ma'lumoti chiqmaydi. (7-qadam; 7-qadam qarori: oshpaz boti faqat mijozlar uchun)
- [ ] "Kechagi menyuni nusxalash" va e'lon qilish birgalikda 1 daqiqadan kam vaqt oladi. (5-qadam)
- [ ] Deadline'dan keyin 1 daqiqa ichida oshpazga oshxona, qadoqlash va yetkazish ro'yxatlari keladi. (7-qadam; ishlab turgan Hangfire bilan CI compose smoke testida ham tekshiriladi)
- [ ] Chegarasi 10 bo'lgan ofisdan 10 ta buyurtma kelsa, hammasida yetkazish 0 so'm bo'ladi. Deadline'gacha bittasi bekor qilinsa, bonus qo'llanmaydi. (7-qadam)
- [ ] To'lov belgilansa, balans darhol yangilanadi va buyurtmalar eng eskisidan boshlab "to'landi" bo'ladi. (7-qadam: buyurtma va ofis bo'yicha "To'landi", balans darhol; umumiy summani eng eskisidan taqsimlash 9-qadam)
- [ ] Menyu e'lon qilinganda tanlangan har bir guruh uchun `menu_posts`da `pending` qator yaratiladi. (4–5-qadam)

**Platforma va xavfsizlik**

- [ ] A oshpaz tokeni bilan B oshpazning menyusi, buyurtmasi yoki mijozini so'rash 404 qaytaradi. Taom, ofis, bonus qoidasi va guruh uchun ham (5-qadam).
- [ ] A oshpaz B mijozining `user_id`si bilan profil yarata ham, profil `user_id`sini o'zgartira ham olmaydi.
- [ ] Mijoz boshqa mijozning (shu yoki boshqa oshpazdagi) buyurtmasini, qarzini va profilini hech bir `/api/customer` endpoint'i orqali ko'ra ham, o'zgartira ham olmaydi: id bilan so'ralsa 404. Yangi endpoint ham shu testga avtomatik tushadi. (6-qadam)
- [ ] Mijoz onboarding'da va profilda faqat Mini App ochilgan guruhga bog'langan ofislarni ko'radi; boshqa guruhning ofisi, mas'ul shaxs va telefon ko'rinmaydi; imzosi soxta guruh havolasi ro'yxat bermaydi. (6-qadam)
- [ ] Soxta `initData` bilan kelgan so'rov 401 qaytaradi.
- [ ] Support roli hisob-fakturani o'zgartira olmaydi (403).
- [ ] Oshpaz nomidan kirish 30 daqiqadan keyin tugaydi, `audit_log`da sababi bilan yozuv qoladi. (9-qadam)
- [ ] Bot guruhdan chiqarilsa, 1 daqiqa ichida owner va oshpaz xabar oladi, xabar yuborilmasa qayta uriniladi (4-qadam); dashboard'da ko'rinadi (8-qadam).
- [ ] Kechki hisobot 21:00 da keladi, 0 buyurtmali oshpazlar alohida belgilangan. (8-qadam)
- [ ] GenerateInvoices ikki marta ishga tushsa, dublikat hisob-faktura yaratilmaydi. (9-qadam)
- [ ] Bitta buzilgan menyu boshqa menyularni yopishga xalaqit bermaydi; 3 marta ketma-ket yopilmagan menyu haqida owner ogohlantiriladi. (7-qadam)
- [ ] Buyurtma o'z menyusining sanasi hisobiga tushadi; `created_at`ga asoslangan hisoblar (masalan, to'lovlar) Toshkent kuni bo'yicha.

**Botlar**

- [ ] Oshpaz "Botimni yaratish"ni tasdiqlagach, 1 daqiqa ichida botning nomi, tavsifi va rasmi qo'yilgan, webhook ulangan bo'ladi.
- [ ] Guruhdagi menyu posti oshpaz botining nomi va rasmi bilan chiqadi.
- [ ] A oshpaz botining `initData`si bilan B oshpaz botining Mini App'iga yuborilgan so'rov 401 qaytaradi.
- [ ] Token almashtirilsa, 1 daqiqa ichida yangi token olinadi va bot ishlashda davom etadi.
- [ ] Token hech qaysi logda va API javobida uchramaydi.
- [ ] Boshqa odam oshpazga taklif qilingan username bilan bot yaratsa, bot bog'lanmaydi va owner ogohlantiriladi; muddati o'tgan so'rov ham bog'lamaydi. (4-qadam)
- [ ] Ro'yxatdan o'tish: ism, telefon (faqat o'z kontakti), tuman, rasm, keyin "Botimni yaratish". (4-qadam)
- [ ] `g_<token>` havolasi bilan qo'shilgan guruh token egasiga bog'lanadi; bekor qilingan yoki boshqa oshpazning tokeni bog'lamaydi. (4-qadam)

**Rasmlar va landing page**

- [ ] Taom rasmi yuklanganda R2'ga 800 px WebP bo'lib tushadi va Mini App uni R2 domenidan ochadi. (5-qadam)
- [ ] Landing page 375 px kenglikda gorizontal scroll'siz ochiladi, tugmalar 44 px dan kichik emas. (8-qadam, Playwright)
- [ ] Landing'dagi tugma platforma botini `src_landing` bilan ochadi (8-qadam) va oshpaz `cooks.source = landing` bilan yoziladi (bot tomoni 4-qadam).
- [ ] Ro'yxatdan o'tishda yuborilgan oshpaz rasmi R2'ga 800 px WebP bo'lib ko'chiriladi va panelda almashtiriladi. (5-qadam)

**Kuryer va zaxira**

- [ ] Kuryer havolasi 24 soatdan keyin ochilmaydi va faqat tanlangan ofislarni ko'rsatadi.
- [ ] CleanupExpiredLinks kuryer havolasini o'chirmaydi, faqat tokenini bekor qiladi; naqd pulni qaysi kuryer olgani saqlanadi. (7-qadam)
- [ ] "Yetkazildi" belgisidan keyin 1 daqiqa ichida mijozga bot xabari keladi.
- [ ] Kuryer kiritgan naqd summa oshpaz tasdiqlamaguncha balansni o'zgartirmaydi.
- [ ] Kechagi zaxira R2'da shifrlangan holda turadi va undan bazani tiklash mumkin.

## Qurish tartibi va AI bilan ishlash

AI'ga hujjatni bir yo'la bermang: bo'limma-bo'lim qurdiring va har qadamdan keyin qabul mezonlari bo'yicha tekshiring. 8-qadamdan keyin 1-bosqich tayyor bo'ladi va uni oshpazlarga ko'rsatsa bo'ladi.

1. **Skelet**: repozitoriy tuzilmasi, Docker Compose (api, postgres, caddy), CI. AI'ga "Texnologiyalar" bo'limini bering.
2. **Ma'lumotlar modeli**: EF Core entity'lari, migratsiyalar, `cook_id` global filtri.
3. **Kirish**: `initData` tekshiruvi, Telegram Login Widget, JWT, rollar va oshpazlar orasidagi izolyatsiya testlari.
4. **Bot**: platforma boti, oshpaz botini yaratish (managed bot), har bir bot uchun webhook, guruhga ulash, menyu posti.
5. **Oshpaz rejimi**: taomlar katalogi, kunlik menyu, jonli buyurtmalar.
6. **Mijoz rejimi**: menyu, savat, buyurtma, porsiya limiti.
7. **CloseDeadlines job**: bonus, ledger, xulosa. Eng muhim qism, shuning uchun testlari bilan birga yozilsin.
8. **Owner-bot va oddiy super-admin**: kechki hisobot, oshpazlar ro'yxati va faollik. Landing page ham shu qadamda chiqadi.
9. **2-bosqich**: qarz va to'lov, oshpaz hisobotlari, kuryer havolasi, to'liq super-admin.
   Backlog (5-qadam review'idan, mayda kamchiliklar):
   - R2'ga yozishda xato bo'lsa (`AmazonS3Exception`, tarmoq) rasm yuklash 500 emas, 503 `images_unavailable` qaytarsin.
   - Menyu taomini o'zgartirish (`PATCH /api/cook/menus/{id}/items/{itemId}`) bitta tranzaksiyada, menyu `FOR UPDATE` bilan bo'lsin: e'lon bilan bir vaqtda narx o'zgarib qolmasin.
   - `GET /api/cook/menus` har menyu uchun alohida so'rov qilmasin (N+1): ro'yxatga faqat sana, holat va deadline kerak.
   - "Bugun" ekrani o'zi yangilansin (buyurtmalar soni va summasi), "Buyurtmalar" kabi.
   - Postlarni yangilash oralig'i aylanish boshidan hisoblansin (hozir 30 s + aylanish vaqti); postlar ko'p bo'lsa botlar parallel ishlansin.
10. **3-bosqich**: Click/Payme, ulgurji rejim, kompaniya hisoblari.

**AI bilan ishlash**

- Hujjatni Markdown'ga eksport qilib, repozitoriyga `docs/SPEC.md` qilib qo'ying. Har qadamda AI'ga kerakli bo'limni ko'rsating.
- Har qadam oxirida AI'dan shu qadamga tegishli qabul mezonlarini test qilib yozishni so'rang.
- Pul, deadline va porsiya limiti kodini o'zingiz o'qib chiqing: eng qimmat xatolar shu joylarda bo'ladi.
- 2- va 3-bosqichni oshpazlarning fikriga qarab o'zgartiring.
