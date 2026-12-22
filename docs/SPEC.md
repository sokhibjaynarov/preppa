# Preppa — texnik topshiriq

2026-yil 6-dekabr holatiga

Platforma uy oshpazlariga kunlik menyuni Telegram guruhiga chiqarish, ofis va uylardan buyurtma yig'ish, yetkazish va to'lovlarni hisoblashni bitta Telegram Mini App ichida avtomatlashtiradi. Asosiy stack: .NET, PostgreSQL va React. Birinchi versiyaning maqsadi: 3–5 oshpaz 2 hafta davomida uni har kuni ishlatib ko'rishi.

## Mahsulot va doira

Platforma uyda ovqat tayyorlab ofislarga va uylarga yetkazadigan kichik oshpazlar uchun. Mijoz yangi ilova yuklamaydi: hamma narsa Telegram guruhi va Mini App ichida bo'ladi.

| Rol | Kim | Qayerda ishlaydi | Asosiy ishi |
| --- | --- | --- | --- |
| Mijoz | Ofis xodimi yoki uyga buyurtma beruvchi | Mini App (guruhdagi tugma yoki bot orqali) | Taom tanlash, buyurtma berish, to'lanmaganini ko'rish |
| Oshpaz | Uy oshpazi yoki kichik oshxona | Mini App (oshpaz rejimi) + bot | Menyu, buyurtmalar, manzillar, yetkazish shartlari, to'lovlar |
| Kuryer | Oshpazning yetkazuvchisi | Bir martalik havola, login yo'q | Yetkazish ro'yxatini ko'rish, "yetkazildi" belgisi |
| Owner | Platforma egasi (siz) | Veb-panel + owner-bot | Oshpazlar, obuna, monitoring, sozlamalar |
| Support | Yordamchi xodim | Veb-panel, cheklangan | Ko'rish, oshpaz nomidan kirish, billingsiz |

| Bosqich | Nima kiradi | Maqsad |
| --- | --- | --- |
| 1 — MVP | Oshpazning o'z boti (managed bot), guruhga ulash, taomlar katalogi, kunlik menyu, Mini App'da buyurtma, deadline xulosasi, ofis bonus chegarasi (9-qadamdan umumiy manzil; 19-qadamda oshpazning yetkazish shartlari bilan almashdi), "to'ladi" belgisi, kechki owner-hisobot, oddiy super-admin (oshpazlar + faollik), landing page | 3–5 oshpaz 2 hafta har kuni ishlatsin |
| 2 | Manzillar (ofis va uy, xarita), mijoz balansi (to'lanmagan summa), billing, oshpaz hisobotlari, kuryer havolasi, to'liq super-admin (xabarnoma, oshpaz nomidan kirish), rus tili (9–15-qadamlar) | Birinchi to'lovchi oshpazlar |
| 3 | Click/Payme (oshpazning o'z merchanti orqali), do'konlarga shirinlik (ulgurji) rejimi, kompaniya hisoblari (HR limitlari), ofislar uchun oshpazlar katalogi | Daromadni kengaytirish |

Doiradan tashqari: platforma mijozlar pulini o'z hisobidan o'tkazmaydi, o'z kuryerlar tarmog'ini yuritmaydi va restoranlarga mo'ljallanmagan.

## Arxitektura

```
Mijoz ──> Telegram guruhi (oshpaz botining menyu posti) ──tugma──> Mini App (React)
Mini App (faqat manzil va xarita ekranlarida) ──> OpenFreeMap (xarita tile'lari)
Oshpaz ──> Mini App (oshpaz rejimi)
Owner / support ──> Admin panel (React 19 + Astryx)
Telegram Bot API <──> /tg/{botId} webhook'lari (platforma boti + har bir oshpaz boti)

Cloudflare Tunnel (TLS Cloudflare'da; serverda tashqariga ochiq port yo'q)
VPS (O'zbekiston, Eskiz), Docker Compose (image'lar GitHub Actions'da yig'iladi, GHCR'dan tortiladi):
  cloudflared ──> Caddy (oddiy HTTP; reverse proxy; har bir frontend domeni /api'ni backend'ga proxy qiladi; Mini App, admin va landing build'lari shu image'da)
    └─> .NET 10 ilova (ASP.NET Core): REST API, bot webhook'lari va xabar navbati, Hangfire job'lari
          ├─> PostgreSQL (ma'lumotlar, Hangfire, statistika view'lari)
          ├─> Cloudflare R2 (taom rasmlari; Mini App ularni R2 domenidan o'qiydi)
          └─> Sentry (xatolar)
  PostgreSQL ── har kecha pg_dump, age bilan shifrlanib ──> serverdagi zaxira papkasi (7 kun)
                                                       ├─> R2'dagi yopiq zaxira bucket'i (30 kun; sozlama bilan yoqiladi)
                                                       └─> ikkinchi joy (uy serveri, Tailscale; sozlama bilan yoqiladi)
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
| Xarita (9-qadam) | MapLibre GL JS 5.24.1 (aniq qotirilgan; 6.x asosiy fayli va alohida worker'i bilan 300 KB chegarasiga sig'maydi — 15-qadamda qayta ko'rildi, qoladi; alohida lazy chunk), OpenFreeMap vektor tile'lari (style URL sozlamada); joylashuv Telegram LocationManager'dan; geokoder va Yandex Maps API yo'q | Bepul, API kalitisiz, provayderni almashtirish oson |
| Super-admin panel | React 19 + Vite, Astryx (Meta; beta, versiya aniq qotiriladi), Recharts; jadval yetmasa TanStack Table | Tayyor komponentlar va mavzu; CLI komponentlar ro'yxatini CLAUDE.md'ga yozadi, AI bilan qurish oson |
| Kirish | Mini App: Telegram initData HMAC tekshiruvi → JWT. Panel: Telegram Login Widget + ruxsat ro'yxati → JWT | Parolsiz |
| Rasmlar | Cloudflare R2 (S3 bilan mos API, .NET'da AWSSDK.S3), o'z domeni orqali o'qiladi; yuklashdan oldin SkiaSharp (MIT) bilan 800 px va WebP (ImageSharp emas: 3.2+ build'da litsenziya kaliti talab qiladi) | Chiqish trafigi uchun to'lov yo'q, 10 GB gacha bepul; rasmlar shaxsiy ma'lumot emas |
| To'lov cheklari (16-qadam) | Cloudflare R2, alohida yopiq bucket (`R2_RECEIPTS_BUCKET`, ommaviy havolasiz); serverda qayta kodlanadi (1600 px WebP, EXIF o'chiriladi), keyin AES-256-GCM bilan shifrlanib yuklanadi; 90 kundan keyin o'chiriladi | Chek rasmi shaxsiy moliyaviy ma'lumot: R2'ga faqat shifrlangan holda tushadi (kalit faqat serverdagi `.env`da), faqat API orqali, faqat shu oshpaz va shu mijozga ochiladi |
| Loglar va xatolar | Serilog (fayl + konsol), Sentry | Xatoni tez topish |
| Deploy | Docker Compose: api, postgres, caddy, cloudflared (Caddy image'ida Mini App, admin va landing build'lari, to'rt domen). Production: Eskiz VPS (Toshkent), image'lar GitHub Actions'da yig'iladi va GHCR'ga yuklanadi, serverda `deploy/update.sh <sha>` faqat tortadi, zaxira oladi, migratsiyani qo'llaydi, tekshiradi va xatoda oldingi versiyaga qaytadi ("Production deploy"; `docs/deploy/DEPLOY.md`). Tashqi kirish faqat Cloudflare Tunnel orqali. Test serveri: uy kompyuteri, faqat test ma'lumotlari, `master`dan avtomatik deploy (`docs/DEPLOY-TEST.md`) | Serverda port ochilmaydi, HTTPS'ni Cloudflare beradi; webhook uchun HTTPS majburiy |
| Zaxira nusxa | Har kecha va har deploy'dan oldin pg\_dump, age bilan shifrlanib serverdagi zaxira papkasiga; 7 kun saqlanadi; nusxasi R2'dagi alohida yopiq bucket'ga yuklanadi (`Backup:Offsite:Bucket`, 30 kunlik lifecycle; egasi 2026-12-16: qonun o'zgargan, shifrlangan zaxirani xorijda saqlash mumkin); ikkinchi joy (uy serveri, Tailscale orqali, faqat yozish huquqi bilan) ixtiyoriy, sozlama bilan yoqiladi. age kaliti egasining kompyuterida yaratiladi, serverda faqat public key (recipient) | Ma'lumot yo'qolmasligi uchun |
| CI/CD | GitHub Actions: build, test; `master` push'ida image'lar GHCR'ga; production deploy — egasi bosadigan "Deploy production" tugmasi (`workflow_dispatch`), SSH kaliti faqat `update.sh <sha>`ni ishga tushira oladi | Qo'lda buyruq yozmaslik, lekin deploy vaqtini egasi tanlaydi |
| Landing page | Statik sayt (Astro), Caddy image'ida o'z domenida (egasi 2026-12-12: Cloudflare Pages emas), Cloudflare Web Analytics | Shaxsiy ma'lumot yig'maydi, bitta image bilan birga chiqadi |

Repozitoriy tuzilmasi:

```
/src/Api             ASP.NET Core: REST API, bot webhook, Hangfire
/src/Domain          entity'lar va qoidalar (yetkazish narxi, deadline, balans)
/src/Infrastructure  EF Core, Telegram klienti, R2 (rasmlar)
/tests               unit va integratsion testlar
/web/miniapp         React: mijoz va oshpaz rejimi
/web/admin           React + Astryx: super-admin panel
/web/landing         Astro: landing page
/deploy              docker-compose.yml, Caddyfile
```

Hosting: "Shaxsga doir ma'lumotlar to'g'risida"gi qonunning 27-1-moddasi fuqarolar ma'lumotlarini O'zbekistondagi serverlarda saqlashni talab qilgan ([kun.uz](https://kun.uz/news/2021/06/16/ijtimoiy-tarmoqlarga-oid-bahsli-qonun-xavotirlar-va-taxminlar)). 2026-yil martdagi o'zgartirishdan keyin ayrim toifalarni shartlar bilan xorijda saqlash mumkin bo'ldi ([spot.uz](https://www.spot.uz/oz/2026/03/27/personal-information/)). Platforma mijozlarning ismi va telefonini saqlaydi, shuning uchun eng xavfsiz yo'l serverni O'zbekistonda joylash. Aniq talabni yurist bilan tekshiring. Baza zaxirasi 2026-12-12 dan xorijga yuborilmagan edi; egasi 2026-12-16 da qonun o'zgarganini aytib qaror qildi: age bilan shifrlangan zaxira R2'dagi yopiq bucket'da ham saqlanadi (kaliti faqat egasida, serverda yo'q). Bazaning o'zi O'zbekistondagi serverda qoladi.

Ma'lumotlar qayerda saqlanadi: taom rasmlari shaxsiy ma'lumot emas, shuning uchun ular Cloudflare R2'da turadi. R2'da chiqish trafigi uchun to'lov yo'q, bepul tarifda oyiga 10 GB saqlash bor ([narxlar](https://developers.cloudflare.com/r2/pricing/)). Mijozlarning ismi, telefoni va manzillari (koordinatalar bilan) bo'lgan PostgreSQL O'zbekistondagi serverda ishlaydi. Xarita tile'larini mijozning brauzeri OpenFreeMap'dan oladi: u yerda hech narsa saqlanmaydi, lekin so'ralgan tile'lar xaritaning qaysi hududi ko'rilganini bildiradi. R2'da taom rasmlaridan tashqari faqat shifrlangan ma'lumot turadi: karta to'lovi cheklarining rasmlari (16-qadam; egasi 2026-12-07 da qaror qilgan) va baza zaxiralari (age bilan shifrlangan, kalit faqat egasida; egasi 2026-12-16). Chek shaxsiy moliyaviy ma'lumot, shuning uchun u serverda AES-256-GCM bilan shifrlanadi va alohida yopiq bucket'ga yuklanadi: Cloudflare faqat shifrlangan baytlarni ko'radi, kalit (`RECEIPTS_ENCRYPTION_KEY`) faqat serverdagi `.env`da. Chek 90 kundan keyin R2'dan ham, bazadan ham o'chiriladi ("To'lov va to'lanmagan summa" → "Karta cheki").

## Kunlik buyurtma jarayoni

```
1. Oshpaz:     menyu tuzadi (katalogdan, limit va deadline bilan)
2. Platforma:  guruhga post chiqaradi (belgilangan vaqtda, tugmali)
3. Mijoz:      buyurtma beradi (taom, manzil, tasdiqlash)
4. Platforma:  buyurtmani qabul qiladi (porsiya limiti, yetkazish narxi hisoblanib qotadi, post yangilanadi)
               3–4-qadamlar deadline'gacha har bir mijoz uchun takrorlanadi
5. Platforma:  qabul yopiladi (ledger, xulosa)  <- asosiy job: CloseDeadlines
6. Oshpaz:     xulosani oladi (oshxona, qadoqlash, yetkazish ro'yxatlari)
7. Oshpaz yoki kuryer: pishiradi va yetkazadi
8. Mijoz:      oladi va to'laydi (naqd yoki karta; nasiya yo'q, egasi 2026-12-07); karta bo'lsa chek rasmini ham yuborishi mumkin (16-qadam, ixtiyoriy)
9. Oshpaz:     to'lovni belgilaydi (chek kelgan bo'lsa, chekni tasdiqlaydi), balans yangilanadi
```

Oshpaz faqat 1, 6, 7 va 9-qadamlarni o'zi bajaradi, qolganini platforma qiladi. 3–4-qadamlar deadline'gacha har bir mijoz uchun takrorlanadi.

## Mijoz Mini App'i

Mijoz Mini App'ni guruhdagi post tugmasidan ochadi va uch qadamda buyurtma beradi: taom, manzil, tasdiqlash.

1. **Bugungi menyu** (`startapp=m_<menuId>` bilan ochiladi)
   - Oshpaz rasmi va nomi, sana, deadline'gacha qolgan vaqt (taymer), yetkazish vaqti oralig'i
   - Taom kartochkasi: rasm, nom, qisqa tarkib, narx, qolgan porsiya (limit bo'lsa), +/− tugmalari
   - Kategoriyalar: 1-taom, 2-taom, salat, ichimlik, shirinlik, non va boshqa (17-qadam)
   - Setlar (17-qadam; menyuning sotuv usuliga qarab, "Setlar" bo'limi): `mixed` menyuda tepada "Setlar", pastda "Alohida taomlar" kategoriyalar bo'yicha; `sets` menyuda faqat setlar ("Bugun menyu faqat setlar bilan."). Set kartochkasi: rasm (yo'q bo'lsa belgi) va "N so'm tejaysiz" belgisi, nom, tarkib belgilari ("2 × Non"), set narxi va ustidan chizilgan alohida yig'indi, qolgan porsiya, Qo'shish/+/− tugmalari. Tugagan set xira va "Tugadi", sababi bilan ("Lag'mon tugadi"). Kategoriya chiplariga "Setlar" qo'shiladi
   - Set ekrani ("Tarkibini ko'rish"): rasm, tarkib (taom × soni, har birining narxi), "Alohida olsangiz", "Set narxi", "Tejaysiz: N so'm · P%", "Set tarkibini o'zgartirib bo'lmaydi" (`mixed`da: "Boshqacha kerak bo'lsa, taomlarni alohida tanlang"), "Savatga qo'shish"
   - Pastda Telegram MainButton: "Buyurtma berish — 72 000 so'm"
   - Yetkazish shartlari kartasi (19-qadam; "Yetkazish shartlari va olib ketish"): oshpaz shartlaridan avtomatik jumlalar, masalan "Yetkazish: 10 000 so'm + har km uchun 2 000 so'm. 7 km gacha yetkazamiz. / 5 porsiyadan — yetkazish bepul. / Olib ketish mumkin — bepul." (bonus progressi 19-qadamda olib tashlandi)
   - Deadline o'tgan bo'lsa: "Qabul yopildi", menyuni faqat ko'rish mumkin
   - Kelgusi kunlar (egasi, 2026-12-09): mijoz e'lon qilingan har bir kun menyusini e'lon qilinishi bilan ko'radi, guruh posti shart emas. Sarlavha ostida kun chiplari ("Bugun · Ertaga · 8-dekabr"; `GET /api/customer/menus/available`: bugundan 14 tagacha kun, oldingi kun faqat qabuli hali ochiq bo'lsa); qabul yopilgan kunda "yopildi", buyurtma berilgan kunda belgi. Standart kun — havoladagi menyu, aks holda birinchi qabul ochiq kun. Savatda "Ertaga, 10.12 uchun buyurtma · Qabul 11:00 gacha" yozuvi, "Takrorlash" birinchi qabul ochiq kunga qo'shadi
   - "Barcha taomlar": oshpazning arxivlanmagan taomlari kategoriyalar bo'yicha, faqat ko'rish uchun (`GET /api/customer/dishes`; standart limit va arxiv belgisi berilmaydi). Buyurtma faqat kun menyusidan
2. **Birinchi kirish** (bir marta)
   - Ism Telegram'dan oldindan to'ldiriladi, telefon `requestContact` orqali bir bosishda olinadi. Telefon oshpaz botiga kelgan contact xabari bilan tasdiqlanadi ("Mijoz profillari"ga qarang); mijozning shu oshpazdagi profili telefon tasdiqlangandan keyin yaratiladi
   - Telefon har bir oshpazda alohida, shu oshpaz botiga kelgan contact bilan tasdiqlanadi (boshqa oshpazda tasdiqlangani hisobga olinmaydi)
   - Manzil ("Manzillar va xarita"ga qarang; 9-qadam): mijoz guruhdan kelgan va guruhga umumiy manzil bog'langan bo'lsa (`group_addresses`), o'sha manzillar taklif qilinadi; bitta bo'lsa, avtomatik tanlanadi. Aks holda mijoz xaritada nuqta tanlab, shaxsiy manzil yaratadi. Oshpazning boshqa umumiy manzillari ro'yxati ko'rinmaydi. Guruh posti tugmasi guruhni imzolangan havola bilan uzatadi: `m_<menuId>_g_<groupId>_<imzo>` (imzo — server kalitidan HMAC-SHA256, 16 hex belgi; ketma-ket `groupId`ni almashtirib boshqa guruh manzillarini ko'rib bo'lmaydi). 6-qadamdagi "Mening ofisim yo'q" so'rovi 9-qadamda olib tashlanadi: uning o'rnini shaxsiy manzil egallaydi
   - `requestWriteAccess`: oshpaz boti mijozga shaxsiy xabar yubora olishi uchun
3. **Savat va tasdiqlash**: taomlar va setlar (set qatori tarkibi bilan, "Setdan tejadingiz: N so'm"), "Qanday olasiz? Yetkazish | Olib ketish" (oshpaz olib ketishni yoqqan bo'lsa, izohdan yuqorida; 19-qadam), manzil (standart manzil oldindan tanlangan, almashtirish mumkin) yoki olib ketish joyi, yetkazish narxi (masofa bilan; bepullikkacha progress; taksida "haydovchiga o'zingiz to'laysiz"), izoh ("piyozsiz"), jami summa, to'lov usuli (naqd yoki karta o'tkazmasi; nasiya yo'q, egasi 2026-12-07). "Karta" tanlanganda oshpazning kartasi to'liq ko'rinadi (raqam 4-4-4-4, egasi, bank, o'tkaziladigan summa) va "Raqamni nusxalash" tugmasi bor; oshpaz karta kiritmagan bo'lsa "Karta" varianti ko'rinmaydi (karta bilan berilgan buyurtmani tahrirlashdan tashqari). Chek buyurtma berishda so'ralmaydi (16-qadam)
4. **Buyurtmam**: holat (qabul qilindi → tayyorlanmoqda → yo'lda → yetkazildi), deadline'gacha tahrirlash yoki bekor qilish. Karta buyurtmasida "Chek rasmi" bloki (16-qadam): rasm tanlash (kamera yoki galereya), ko'rib chiqish, almashtirish, o'chirish, yuborish; holatlari: yuborilmagan, tasdiq kutilmoqda, qabul qilindi, rad etildi (sabab bilan, qayta yuborish mumkin)
5. **Tarix va balans**: o'tgan buyurtmalar, shu oshpazdagi "To'lanmagan" summa, "To'lash: karta raqamini nusxalash" (3-bosqichda Click/Payme havolasi; umumiy summa uchun chek rasmi keyingi bosqichda, 16-qadamda yo'q), "Takrorlash" tugmasi. Kuryer naqd pulni olib, summani kiritgan bo'lsa, mijoz uchun bu pul to'langan hisoblanadi (egasi, 2026-12-08): "To'lanmagan" summa kamayadi, qoldig'ini to'liq qoplagan buyurtma "to'landi" ko'rinadi; oshpaz tomonida pul oshpaz tasdiqlaguncha kutilmoqda bo'lib turadi, rad etilsa mijozda yana to'lanmagan bo'ladi ("Kuryer" → "Naqd")
6. **Profil**: ism, telefon, manzillar (shaxsiy manzil qo'shish, tahrirlash, o'chirish, standart qilish; umumiy manzil faqat Mini App ochilgan guruhnikidan), til (o'zbek yoki rus), deadline eslatmasi (`reminders_enabled`). Haftalik qarz eslatmasi yo'q (nasiya bilan birga olib tashlandi, egasi 2026-12-07)
7. **Oshpazning "Mijoz ko'rinishi"**: oshpaz o'z Mini App'ida menyuni mijoz ko'zi bilan ko'radi. Bu alohida, faqat o'qish uchun sessiya: oshpazning o'z tokeni (faqat `cook` roli) mijoz sessiyasi emas; "Mijoz ko'rinishi" `POST /api/auth/miniapp/preview` orqali alohida token oladi (`customer` roli + `preview` belgisi, oshpaz tokenidan uzoq yashamaydi). Barcha yozuvchi `/api/customer` endpoint'lari bu sessiyaga, oshpazning profili bor-yo'qligidan qat'i nazar, 403 `cook_preview` qaytaradi: buyurtma berib bo'lmaydi, onboarding yo'q va oshpaz uchun `cook_customers` qatori yaratilmaydi

Bot mijozga shaxsiy xabar yuboradi: buyurtma qabul qilinganda (6-qadam), yo'lga chiqqanda va yetkazilganda (13-qadam, kuryer bilan), va karta cheki qabul qilinganda yoki rad etilganda (16-qadam). Haftalik qarz eslatmasi va hisob-kitob xabari yo'q (nasiya bilan birga olib tashlandi, egasi 2026-12-07). Deadline'dan 15 daqiqa oldin eslatma faqat mijoz uni yoqib qo'ygan bo'lsa yuboriladi (sozlama 6-qadamda, yuborish DeadlineReminders bilan 7-qadamda). Bot faqat `cook_customers.can_message` bo'lsa yozadi: mijoz botga yozganda yoki `requestWriteAccess`ga ruxsat berganda (`write_access_allowed` yoki Mini App'dagi "allowed") yoqiladi, shaxsiy xabar 403 bilan rad etilsa (mijoz botni bloklagan) o'chadi.

Qoidalar:

- Buyurtma faqat deadline'gacha qabul qilinadi, vaqtni server tekshiradi.
- Istisno (7-qadam): oshpaz yopilgan, lekin hali yetkazilmagan menyuga kech buyurtma qo'sha oladi (telefon buyurtmasi). Kech buyurtma darhol "tayyorlanmoqda" bo'ladi va uning ledger yozuvi shu tranzaksiyada yoziladi. Butun xulosa qayta yuborilmaydi: oshpazga o'z botidan qisqa "Qo'shimcha buyurtma" xabari ketadi ("Oshpazga xabarlar qaysi botdan") (kim, qaysi manzil, nima va yangilangan oshxona jami). Oshpaz yopilgan menyudagi buyurtmani bekor qila oladi: porsiyalar bo'shatiladi, ledger'ga +total `adjustment` yoziladi, mijozga oshpaz botidan xabar ketadi (`can_message` bo'lsa). Buyurtmaga to'langan bo'lsa (to'liq yoki qisman), shu summa mijozga qaytariladi: shu tranzaksiyada `refund` yozuvi (10-qadam; mijoz krediti yo'q). Mijoz yopilgan menyudagi buyurtmasini bekor qila olmaydi. Deadline o'tgan, lekin job menyuni hali yopmagan oraliqda (bir daqiqagacha) mijoz buyurtmasi rad etiladi; oshpazning telefon buyurtmasi yoki bekor qilishi esa avval menyuni job bilan bir xil yo'l bilan yopadi, keyin yopilgandan keyingi amal sifatida bajariladi. Oshpaz yopilgan menyudagi buyurtmani tahrirlay oladi (10-qadam): taomlar, soni, to'lov usuli va izoh o'zgaradi, manzil o'zgarmaydi (`order_address_locked`; marshrut rejalangan). Yetkazish haqi va buyurtma turi (yetkazish, taksi, olib ketish; `order_fulfillment_locked`) saqlanadi, chegirma faqat kamayishi mumkin (yangi summadan oshmaydi); ledger'ga `eski − yangi` farqi `adjustment` sifatida yoziladi, eski yozuv o'zgarmaydi. To'langan buyurtma summasi oshsa, u yana "to'lanmagan" bo'ladi; to'langan summadan kamaysa, ortig'i mijozga qaytariladi (`refund` yozuvi, shu tranzaksiyada) va buyurtma "to'landi" bo'lib qoladi. Mijozga oshpaz botidan "o'zgartirildi" xabari ketadi (`can_message` bo'lsa). "Bugun" ekranida deadline'ni 15 daqiqaga uzaytirish tugmasi bor: menyu ochiq va deadline o'tmagan bo'lsagina ishlaydi (menyu `FOR UPDATE` bilan qulflanadi). (7-qadam)
- Yopilgan menyu qancha vaqt o'zgaradi (audit, 2026-12-22): oshpaz unga buyurtmani menyu sanasidan keyingi kun oxirigacha qo'shadi, buyurtmalarini 7-kun oxirigacha o'zgartiradi yoki bekor qiladi (Toshkent kuni); keyin 409 `menu_finished`, panelda bu tugmalar ko'rinmaydi (`canAddOrder`, `canChange`). Oshpaz nomidan kirgan admin uchun ham shu qoida. To'lov, chek va kuryer naqdini yozish muddat bilan cheklanmaydi.
- Porsiya tugasa, taom "Tugadi" bo'ladi. Oxirgi porsiyani ikki kishi bir vaqtda olsa, faqat bittasiniki o'tadi. Set bilan: set tarkibidagi taomning porsiyasi ham kamayadi, birortasi yetmasa set "Tugadi" bo'ladi ("Setlar" → "Porsiya hisobi").
- Bir mijoz bitta menyuga bitta buyurtma beradi va uni deadline'gacha tahrirlay oladi.
- Buyurtmani faqat deadline'gacha tahrirlash yoki bekor qilish mumkin. Tahrirda `sold_count` farq bo'yicha o'zgaradi: kamaygan taomlar porsiyasi bo'shatiladi, ko'payganlari limit bilan bitta atomik UPDATE orqali olinadi; hammasi bitta tranzaksiyada. Birorta taomga porsiya yetmasa, butun tahrir rad etiladi va hech narsa o'zgarmaydi. Buyurtma bekor qilinganda ham porsiyalar bo'shatiladi.
- Mijozning shu menyuda bekor qilinmagan buyurtmasi bor bo'lsa: so'rov xuddi shu `client_request_id` bilan kelsa, 200 va o'sha buyurtma qaytadi; boshqa `client_request_id` bilan kelsa, 409 va mavjud buyurtmaning id'si qaytadi. Bunda Mini App yangi buyurtma yaratmaydi, mavjudini tahrirlash ekranini ochadi. Oshpaz mijoz nomidan buyurtma qo'shganda ham shu qoida amal qiladi.
- Mijoz bir nechta oshpazdan buyurtma berishi mumkin, balans har bir oshpaz bo'yicha alohida yuritiladi.

## Oshpaz paneli

Oshpaz paneli ham Mini App ichida (oshpaz rejimi), chunki uy oshpazlari telefondan ishlaydi. Botdagi menyu tugmasi oshpazga panelni ochadi.

1. **Ro'yxatdan o'tish**: /start → "Men oshpazman" → ism, telefon, tuman, rasm → sinov davri boshlanadi → "Botimni yaratish" (oshpazning o'z boti yaratiladi va sozlanadi) → "Botni guruhga qo'shish" tugmasi (`startgroup` deep link) → bot guruhni shu oshpazga bog'laydi.
2. **Bugun** (bosh ekran): bugun uchun menyu bo'lmasa, eng yaqin keyingi menyu kartasi ("Ertaga, 08.12", holati, deadline, buyurtmalar soni va summasi; bekor qilinganlar hisobga olinmaydi; `GET /api/cook/today` javobidagi `next`), "Menyu yo'q" va "Yangi menyu" tugmasi faqat hech qaysi kun uchun menyu bo'lmaganda (katalogda faol taom bo'lmasa ular o'rniga "Avval taom qo'shing" kartasi, "4. Kunlik menyu"ga qarang); bugungi menyu holati, buyurtmalar soni va summasi, deadline taymeri, umumiy manzillar bo'yicha buyurtmalar soni, olib ketish va taksi soni (19-qadam), "Qabulni hozir yopish" tugmasi. Ekran ochiq turganda buyurtmalar soni va summasi 10 soniyada o'zi yangilanadi ("Buyurtmalar" kabi); Mini App fonda, yig'ilgan yoki yopiq bo'lsa so'rov ketmaydi (15-qadam). Bugungi menyu ostida "Kelgusi menyular" (e'lon qilingan va qoralama kunlar, 14 tagacha: sana, holat, deadline yoki e'lon vaqti, buyurtmalar soni va summasi, "Menyu" va "Buyurtmalar"), tepada "Hali ochiq menyular" (deadline'i yarim tundan o'tib uzaytirilgan oldingi kun; egasi, 2026-12-09). Botdagi /today va /summary ham bugundan boshqa qabul ochiq kunlarni "Qabul ochiq boshqa kunlar:" ro'yxatida beradi.
3. **Taomlar katalogi**: nom, tarkib, narx, rasm, kategoriya, standart porsiya limiti, faol yoki arxivda. Taom bir marta kiritiladi va har kuni qayta ishlatiladi. Shu ekranda "Setlar" bo'limi (17-qadam): bir nechta taomdan bitta narxli set tuziladi ("Setlar" bo'limiga qarang).
4. **Kunlik menyu**
   - Katalogdan taom tanlash, shu kun uchun narx va limitni o'zgartirish
   - Sotuv usuli (17-qadam): "Alohida" (standart), "Faqat set" yoki "Aralash"; usulga qarab katalogdan setlar ham tanlanadi (narx va limit shu kun uchun). Usul e'londan keyin o'zgarmaydi ("Setlar" bo'limiga qarang)
   - Deadline, yetkazish vaqti oralig'i, menyu chiqadigan guruhlar
   - "Kechagi menyuni nusxalash" va rejalashtirilgan e'lon (masalan, ertalab 08:00). Nusxa oshpazning shu sanadan oldingi oxirgi bekor qilinmagan menyusidan olinadi (dushanba juma menyusini oladi): taomlar, narx va limitlar, deadline va yetkazish soatlari; arxivdagi taomlar tushib qoladi
   - Taomsiz menyu tuzilmaydi (egasi 2026-12-16; `docs/superpowers/specs/2026-12-16-menu-requires-dishes.md`). Katalogda faol (arxivda bo'lmagan) taom bo'lmasa "Menyu" tabida, "Bugun"da va "Yangi menyu"da nusxalash va yangi menyu o'rniga "Avval taom qo'shing" kartasi va "Taom qo'shish" tugmasi chiqadi (hammasi arxivda bo'lsa matnda shu aytiladi); eski menyular ro'yxati ochilaveradi. Bo'sh qoralama saqlanmaydi: menyu kamida bitta taom yoki set sotishi kerak (faqat yashirin tarkib qatori yetmaydi). API: yaratish va nusxalash `400 no_dishes` (faol taom yo'q) yoki `400 no_items`, qoralamani `PUT` bilan bo'shatish `400 no_items`; e'londa faqat sotsa bo'ladigani hisoblanadi (arxivdagi taom, arxivdagi set yoki tarkibida arxivdagi taom bor set hisobga olinmaydi). E'lon qilishda, rejalashtirishda va rejalashtirilgan menyu ochilayotganda (bitta qoida, o'sha tranzaksiyada) o'zi arxivdagi taom va set qatorlari menyudan olib tashlanadi: set tarkibi, bonuslari va faqat unga kerak yashirin qatorlar bilan; menyudagi set tarkibida turgan arxivdagi taom alohida sotilmaydi, yashirin qator bo'lib qoladi; faol setning arxivdagi taomi setda qoladi. E'lon rad etilsa qoralama o'zgarmaydi. Oxirgi taomi o'chirilgan qoralamada "Menyuda taom yo'q" ogohlantirishi chiqadi; qoralamadagi arxivlangan taom yoki set qatori "Arxivda" belgisi bilan ko'rinadi (API: menyu qatorida `archived`, e'lon tekshiruvi bilan bitta qoida), hammasi arxivda bo'lsa ogohlantirish arxivni aytadi
   - Doiradan tashqari (backlog): yangi menyu formasida bugungi sana tanlanib deadline o'tgan bo'lsa saqlashda ogohlantirish (hozir xato faqat e'londa `409 deadline_passed`); arxivlangan taomni mavjud qoralamalardan o'zi olib tashlash va eski bo'sh qoralamalarni tozalash
   - Bir oshpazda bir kunda bitta menyu (bekor qilingan menyu hisobga olinmaydi). Bir kunda bir nechta menyu, masalan nonushta va tushlik (backlog: birinchi oshpazlar talabiga qarab)
   - Rejalashtirilgan e'lon vaqti deadline'dan oldin bo'lishi kerak (rejalashtirishda ham, rejalashtirilgan menyuni tahrirlashda ham tekshiriladi: `400 publish_after_deadline`)
   - E'londan keyin taom qo'shish yoki "tugadi" deb belgilash; limitni o'zgartirish mumkin, lekin sotilgan porsiyadan pastga emas; narx e'londan keyin o'zgarmaydi, e'lon bilan bir vaqtda kelgan o'zgarishda ham (taom yozuvlari menyuni qulflaydi; 15-qadam, "Texnik talablar" → "Menyu taomiga yozuv")
   - E'lon qilingan (ochiq yoki rejalashtirilgan) menyuni yana guruhlarga chiqarish mumkin (`POST /api/cook/menus/{id}/groups`): posti yo'q har bir guruhga bitta post, posti borlari o'tkazib yuboriladi; qabul yopilgan yoki deadline o'tgan bo'lsa 409 `menu_closed`
5. **Buyurtmalar** (jonli): tepada kun almashtirgich (bugun, hali ochiq oldingi kun va e'lon qilingan keyingi kunlar — qabul ochiq, yopilgan yoki yetkazilgan; qoralama va rejalashtirilganlar yo'q; har birida buyurtmalar soni; egasi, 2026-12-09), bugun menyu bo'lmasa birinchi qabul ochiq kun ochiladi; ro'yxat, taom bo'yicha jami, manzil bo'yicha guruhlash. Telefon orqali kelgan buyurtmani mijoz nomidan qo'lda qo'shish, tahrirlash va bekor qilish. Telegram'dan foydalanmaydigan mijozni oshpaz ism va telefon bilan qo'shadi ("Rollar, kirish va xavfsizlik" → "Mijoz profillari"). Qabul yopilgach (7-qadam): har bir buyurtmani "To'landi" (naqd yoki karta) deb belgilash, "Xulosa" ekranida manzil bo'yicha "Hammasi to'landi" (to'lanmagan naqd buyurtmalar; kuryer naqdni olib kelgach). Karta cheki (16-qadam): ro'yxatdagi buyurtma qatorida chek holati belgisi ("Chek yuborildi", "To'langan", "Chek rad etildi"), "Chekni ko'rish" tugmasi chek ekranini ochadi: rasm, urinishlar tarixi, "To'lov qabul qilindi" (ikki bosqichli tasdiq) va "Rad etish" (ixtiyoriy sabab). Qo'lda "To'landi: karta" tugmasi qoladi (chek bo'lmasa).
6. **Deadline xulosasi** (avtomatik, oshpazning o'z botiga ham keladi; Mini App'da "Xulosa" ekrani `GET /api/cook/menus/{id}/summary`; 7-qadam). Qabul yopilguncha xuddi shu ro'yxatlar "joriy holat" sifatida ko'rinadi
   - Oshxona ro'yxati: taom × soni; setlar bo'lsa, "Sotilgan setlar" va setlar ichidagi taomlar qo'shilgan "Pishirish uchun jami" (17-qadam)
   - Qadoqlash ro'yxati: manzil → mijoz → taomlar va izoh (set bitta qator va tarkibi bilan; 17-qadam)
   - Yetkazish ro'yxati: avval umumiy manzillar (nomi bo'yicha), keyin shaxsiy manzillar (mijoz ismi bo'yicha); manzil matni, kirish, qavat, xonadon yoki xona, mo'ljal, izoh, telefon (umumiy manzilda mas'ul shaxs, shaxsiy manzilda mijoz), yig'iladigan naqd summa (naqd buyurtmalarning qoldig'i: jami − shu buyurtmaga to'langan qism). Hammasi buyurtmadagi manzil nusxasidan. Mini App'dagi "Xulosa" ekranida yetkazish nuqtalari xaritada ham ko'rinadi (9-qadam)
   - Har bir ro'yxat alohida xabar; 4096 belgidan oshsa, qatorlar bo'yicha bo'linadi
   - Kuryer uchun havola (13-qadam)
7. **Manzillar** (9-qadam; 5-qadamda "Ofislar"): oshpazning umumiy manzillari xaritada va ro'yxatda. Har birida nom, xaritadagi nuqta (xaritadan yoki "Hozirgi joylashuvim" bilan), manzil matni, kirish, qavat, xonadon yoki xona, mo'ljal, izoh, mas'ul shaxs va telefoni, bog'langan guruhlar (manzilning o'z narxi yo'q: narx oshpazning yetkazish shartlaridan, 19-qadam). Mijozlarning shaxsiy manzillari bu ro'yxatda yo'q: ular buyurtmada, xulosada va mijoz kartasida ko'rinadi. Bog'langan guruhlar guruh ekranida belgilanadi.
8. **Mijozlar** (10-qadam; "Ko'proq"dagi birinchi qator): ro'yxat (to'lanmaganlar birinchi, qidiruv, "Faqat to'lanmaganlar"; 200 tagacha), mijoz kartasi: to'lanmagan summa (yopilgan buyurtmalardan), to'lanmagan buyurtmalar qoldig'i bilan, umumiy summa bilan to'lov (naqd yoki karta, izoh), shaxsiy manzillar va oxirgi 20 ta to'lov. Nasiya limiti, hisob-kitob xabari va haftalik eslatma yo'q (nasiya bilan birga olib tashlandi, egasi 2026-12-07).
9. **Hisobotlar** (12-qadam; "Ko'proq"dagi ikkinchi qator, `GET /api/cook/reports?granularity=day|week|month&anchor=yyyy-MM-dd`): kun (oxirgi 14), hafta (dushanba–yakshanba, oxirgi 8) va oy (oxirgi 12) bo'yicha ikki raqam yonma-yon — **Sotuv** (bekor qilinmagan buyurtmalar summasi, menyu sanasi bo'yicha, admin GMV'si bilan bir xil) va **Tushum** (olingan pul − qaytarilgan pul, pul olingan Toshkent kuni bo'yicha; refund kuni manfiy bo'lishi mumkin va shunday ko'rsatiladi). Tanlangan davr uchun: buyurtmalar soni, o'rtacha chek, "Olingan / qaytarilgan" (qaytarilgan bo'lsa), eng ko'p sotilgan 10 taom (soni va summasi), manzillar reytingi (umumiy manzillar buyurtmalar soni, keyin summa bo'yicha; barcha shaxsiy manzillar bitta "Shaxsiy manzillar" qatorida, nomsiz). **To'lanmagan summa** — hozir to'lanmagan summa (`CustomerDebt`, "Mijozlar" bilan bir xil), bosilsa shu ekranga o'tadi. Grafik — CSS ustunlar, bosilmaydi; davr ostidagi 44 px qatorlardan tanlanadi. Hisobot ochilganda view yangilanadi (jarayon bo'yicha 30 soniyada ko'pi bilan bir marta, `Reports:RefreshInterval`). Hisobot eksporti va botda haftalik hisobot yo'q (backlog: birinchi oshpazlar talabiga qarab).
10. **Sozlamalar**: bot profili (nom, tavsif, rasm), ish kunlari, standart deadline va yetkazish vaqti, "Yetkazish shartlari" qatori (hozirgi usul bir qatorda, alohida ekranga o'tadi; 19-qadam), to'lov ma'lumotlari (mijozga ko'rsatiladigan bitta karta: raqam 4-4-4-4 maskada, egasining ismi, ixtiyoriy bank nomi; ikkinchi karta yo'q; 16-qadam; keyinroq Click/Payme), til, "har bir yangi buyurtma haqida xabar" (`cooks.notify_each_order`, standart: faqat xulosa), obuna holati va tarif.

## Setlar (17-qadam)

Set — bir nechta taom (masalan palov, salat, non va choy) bitta narxda. Oshpaz setni katalogda bir marta tuzadi va menyuga taom kabi qo'shadi. Menyu uch usuldan birida sotadi: faqat alohida taomlar (hozirgidek), faqat setlar yoki aralash. Reja: `docs/superpowers/plans/2026-12-07-step-17-sets.md`; dizayn (11 ekran) va qarorlarni egasi 2026-12-07 da tasdiqlagan: `/workspace/sets-design/screens/`. 17-qadam 16-qadamdan (karta cheki) keyin quriladi: buyurtma, savat, yopish va tahrirga ikkalasi ham tegadi.

**Sotuv usuli** (`daily_menus.sell_mode`)

| Usul | Mijoz nimani ko'radi | Menyuga nima qo'shiladi |
| --- | --- | --- |
| `separate` (standart) | Faqat taomlar: hozirgi menyu | Faqat taom; set qo'shilsa 400 `sets_not_allowed` |
| `sets` | Faqat setlar; taomlar alohida sotilmaydi va mijozga ko'rinmaydi, faqat set tarkibida. Tarkibidagi taomlarning menyu qatorlari porsiya hovuzi uchun saqlanadi (pastda) | Kamida bitta set; oshpaz alohida sotiladigan taom qo'shsa 400 `dishes_not_allowed`. Tarkibdagi taomlarning yashirin qatorlari saqlashda o'zi yoziladi |
| `mixed` | Tepada setlar, pastda alohida taomlar (yashirin hovuz qatorlari ko'rinmaydi) | Kamida bitta set va kamida bitta *alohida sotiladigan* taom (`listed`; aks holda 400 `mixed_needs_both`). Tarkibda bo'lib, alohida belgilanmagan taomlarning yashirin qatorlari saqlashda o'zi yoziladi |

- Usul faqat menyu e'lon qilinishidan oldin (qoralama yoki rejalashtirilgan menyuning `PUT`i) tanlanadi va o'zgaradi: `PUT` taomlar ro'yxatini usulga qarshi tekshiradi. E'londan keyin usulni o'zgartirib bo'lmaydi (409 `mode_locked`).
- E'londan keyin (taom bilan bir xil qoida, "Texnik talablar" → "Menyu taomiga yozuv"): set qo'shish, limitni o'zgartirish (sotilgandan pastga emas) va "tugadi" belgilash mumkin; set narxini o'zgartirib va setni o'chirib bo'lmaydi. `mixed` menyuga e'londan keyin ham taom va set qo'shish mumkin (yangi set tarkibidagi, hali qatori yo'q taom uchun yashirin qator o'zi yoziladi; allaqachon yashirin qatori bor taomni alohida sotishga qo'yish — o'sha qator `listed = true` bo'ladi, dublikat yo'q); `sets` menyuga faqat set (yashirin qatorlar o'zi yoziladi; limit va "tugadi" o'zgaradi, narx emas; alohida sotiladigan taom 400 `dishes_not_allowed`), `separate` menyuga faqat taom.
- Nusxalash ("Kechagi menyuni nusxalash"): usul, setlar (narx va limit bilan) va taomlar ko'chadi, yashirin tarkib qatorlari ham (`listed = false`, limitlari bilan; sotilgan soni va "tugadi" ko'chmaydi). Tarkibida arxivdagi taom bor set yoki arxivdagi set tushib qoladi, arxivdagi taom ham (hozirgi qoida). Nusxada sotiladigan hech narsa qolmasa nusxa yaratilmaydi (`400 no_items`, faol taom umuman yo'q bo'lsa `400 no_dishes`; 2026-12-16). Natija sotadi-yu usulga mos kelmasa (masalan `mixed`da faqat setlar qoldi), qoralama shunday saqlanadi va e'longa `mixed_needs_both` to'sadi.

**Set katalogi** (Taomlar ekranida "Taomlar | Setlar" bo'limi)

- Maydonlar: nom (1–80 belgi), tavsif (≤ 200, ixtiyoriy), rasm (ixtiyoriy, taom rasmi bilan bir xil qoidalar), narx (so'm, ≥ 1), standart limit (ixtiyoriy, > 0), arxiv.
- Tarkib: 1–10 xil taom, har biridan 1–9 ta (masalan, 2 ta non); bir taom tarkibda bir marta, soni bilan. Jami kamida 2 porsiya (bitta taomni arzonroq sotish set emas: u menyudagi narx bilan hal qilinadi). Arxivdagi taom tarkibga qo'shilmaydi (400 `dish_archived`).
- **Tejash** hisoblanadi, saqlanmaydi: alohida narxlar yig'indisi (taom katalog narxi × soni) − set narxi. Musbat bo'lsa "N so'm tejaysiz · P%" ko'rsatiladi. Set narxi yig'indidan yuqori bo'lsa, formada ogohlantirish chiqadi, lekin saqlash taqiqlanmaydi.
- Taom keyin arxivga o'tsa: set katalogda qoladi va "Tarkibida arxivdagi taom" belgisi chiqadi; uni yangi menyuga qo'shib bo'lmaydi (400 `set_has_archived_dish`). Mavjud menyular va buyurtmalarga ta'sir qilmaydi. Setning o'zi istalgan vaqtda arxivga o'tadi va qaytariladi. Bir setni bir vaqtda ikki marta saqlash (`PUT`, qo'sh bosish yoki ikki qurilma) navbat bilan bajariladi (set qatori `FOR UPDATE`): 5xx ham, aralash tarkib ham chiqmaydi.
- Yangi kategoriya: "Non va boshqa" (`other`, ro'yxatda oxirgi; ru: "Хлеб и прочее"). U non, qo'shimcha va boshqa setga kiradigan taomlar uchun; mijoz menyusida alohida taom bo'lib sotilsa shu nom bilan chiqadi.

**Menyudagi set**

- Set menyuda `daily_menu_items` qatori: `set_id` to'ldirilgan, `dish_id` NULL (ikkalasidan aniq bittasi to'ladi, CHECK). Narx, limit, `sold_count`, `sold_out` taomnikidek: set narxi va limiti shu kun uchun o'zgartiriladi (standart: katalogdagi narx va standart limit). Buyurtma qatori ham, savat ham, narx tekshiruvi ham shu `menu_item_id` bilan ishlaydi.
- **Tarkib nusxasi**: qator yozilgan paytda (`POST`/`PUT`, e'londan keyin qo'shilganda) katalogdagi tarkib `daily_menu_set_items`ga ko'chadi (menu\_item\_id, dish\_id, qty). Katalogdagi setni keyin o'zgartirish menyudagi nusxaga ta'sir qilmaydi, e'londan keyin menyu qatori o'zgarmaydi, shuning uchun buyurtma bergan paytdagi tarkib hamisha o'sha qoladi (buyurtma qatorida alohida nusxa yo'q). Qoralamadagi setni yangilash uchun menyu qayta saqlanadi (`PUT` hamma qatorlarni qayta yozadi).
- Mijoz set ichidagi taomni almashtira olmaydi va olib tashlay olmaydi. Boshqacha kerak bo'lsa, taomlarni alohida oladi (`mixed` menyuda).

**Yashirin porsiya qatorlari** (`sets` va `mixed`)

- Tanlangan setlar tarkibidagi har bir noyob taom uchun `daily_menu_items` qatori saqlashda o'zi yoziladi (`dish_id` to'lgan, `set_id` NULL — oddiy taom qatori; unique `(menu_id, dish_id)` dublikatni to'sadi). Alohida sotilmaydiganlari `listed = false`: mijozga ko'rinmaydi, alohida sotilmaydi, guruh postidagi "Alohida taomlar"ga va hisobotdagi "eng ko'p sotilgan taom" ro'yxatiga kirmaydi. `sets`da tarkibdagi hamma taom qatorlari `listed = false`. `mixed`da oshpaz alohida belgilaganlari `listed = true` (mijoz ko'radi), qolgan tarkib taomlari `listed = false`.
- **`listed` ustuni:** `daily_menu_items.listed` (boolean, NOT NULL, standart `true` — mavjud qatorlar alohida sotiladigan bo'lib qoladi). Set qatorlarida (`set_id` to'lgan) qiymat ishlatilmaydi (standart `true` qoladi). Yashirinligi endi `sell_mode`dan kelmaydi, chunki `mixed`da bir menyuda ham ko'rinadigan, ham yashirin taom qatorlari bo'ladi.
- **Alohida sotishga qo'yish (dublikat yo'q):** qoralamada oshpaz taomni belgilasa, yoki e'londan keyin `mixed`da `POST /items` bilan qo'shsa, mavjud yashirin qator `listed = true` bo'ladi — yangi qator yozilmaydi, `sold_count` va limit saqlanadi, narx allaqachon yozilgan katalog narxi (e'londan keyin narx o'zgarmaydi). E'londan keyin alohida sotiladigan qatorni yashiringa qaytarish yoki o'chirish 409 (`menu_published`), hozirgi "taomni o'chirib bo'lmaydi" qoidasi kabi. Qoralamada belgini olsangiz va taom hali set tarkibida bo'lsa, qator `listed = false` qoladi; endi hech qaysi setda ham yo'q bo'lsa, qator o'chadi.
- **Narx (`price` NULL emas):** mavjud CHECK (`price >= 0`) saqlanadi. Yashirin qatorga taomning katalog narxi yoziladi (qator yaratilgan paytda). Oshpaz uni "Porsiya limitlari"da ko'rmaydi va o'zgartirmaydi; `listed = false` bo'lganda mijoz jamisiga kirmaydi. Qator alohida sotishga o'tganda shu narx "bugungi narx" bo'ladi (qoralamada o'zgartirish mumkin). `price`ni NULL qilmaymiz: CHECK oddiy qoladi va alohida sotishga o'tishda narx yetishmay qolmaydi.
- **Oshpaz formasi:** setlar tanuvidan keyin ixcham "Porsiya limitlari" bo'limi — `sets`da tarkibdagi hamma taomlar, `mixed`da faqat alohida belgilanmagan tarkib taomlari. Har birida ixtiyoriy limit (narx maydoni yo'q). Izoh: "Shu limit setlar o'rtasida umumiy: masalan Palov 20 bo'lsa, ikkala set ham shu 20 tadan oladi." E'londan keyin shu bo'limda limit va "tugadi" o'zgaradi, narx yo'q. Tarkibda yo'q taomni bu bo'limga qo'lda qo'shib bo'lmaydi; qoralamada set olib tashlanganda endi hech qaysi setda yo'q *va* alohida belgilanmagan taom qatori o'chadi. `mixed`da alohida belgilanadigan taomlar avvalgidek "Taomlar" ro'yxatida (narx va limit bilan).
- Qoralamada usul `sets` ↔ `mixed`: tarkib qatorlari o'chmaydi. `sets`ga o'tilsa, hammasi `listed = false` (alohida sotiladigan, lekin endi hech qaysi setda yo'q taomlar tushadi). `mixed`ga o'tilsa, qatorlar yashirin qoladi, oshpaz keraklisini "Taomlar"da belgilaydi (`listed = true`).

**Porsiya hisobi** (yagona hovuz; mavjud mexanizm: bitta atomik UPDATE)

- Set sotilganda uning o'z `sold_count`i va tarkibidagi taomlarning porsiyasi birga kamayadi: tarkibdagi har taomning menyuda qatori bor (`listed` true yoki false — farqi yo'q), uning `sold_count`i `qty × taomning set ichidagi soni` ga oshadi. Shunda "Palov: 20" ikkala usulda ham setlar (va `mixed`da, u alohida sotilsa) o'rtasida umumiy hisoblanadi.
- Bitta buyurtma o'zgarishidagi barcha o'zgarishlar (set qatori, uning taomlari, alohida taomlar) `menu_item_id` bo'yicha qo'shiladi va id tartibida, har biri mavjud UPDATE bilan olinadi: `UPDATE daily_menu_items SET sold_count = sold_count + @qty WHERE id = @id AND NOT sold_out AND (portion_limit IS NULL OR sold_count + @qty <= portion_limit)`. Birortasi 0 qator o'zgartirsa, butun tranzaksiya bekor bo'ladi va hech narsa o'zgarmaydi (hozirgi "Birorta taomga porsiya yetmasa..." qoidasi). Qulf tartibi o'zgarmaydi: mijoz qulfi → menyu `FOR SHARE` → buyurtma `FOR UPDATE` → menyu qatorlari id tartibida; set va taom qatorlari bitta jadvalda va bitta tartibda, shuning uchun o'zaro qulflanish (deadlock) bo'lmaydi.
- Bo'shatish (tahrir, bekor qilish, kechiktirilgan tahrir) xuddi shu yig'indi bo'yicha, menyudagi tarkib nusxasidan: `sold_count >= x` sharti saqlanadi.
- Qoldiq (mijozga ko'rinadigan): `min(setning limiti − sotilgan, har bir hovuzli taom uchun ⌊(limit − sotilgan) / soni⌋)`; hammasi cheksiz bo'lsa — cheksiz. Set "Tugadi": `sold_out` belgisi, qoldiq 0 yoki tarkibdagi hovuzli taom `sold_out` yoki qoldig'i setga yetmaydi. Javobda sabab bor (`soldOutReason`: `set` yoki tugagan taomning nomi, masalan "Lag'mon tugadi") — ikkala usulda (`sets` va `mixed`) bir xil, taom nomi ko'rinadi. Oshpaz tarkibdagi taomni "tugadi" desa, uni o'z ichiga olgan setlar ham o'zi "Tugadi" bo'ladi.
- Savatda set qatori bor, keyin porsiya yetmay qolsa, buyurtma rad etiladi: `sold_out` javobi shu set qatorining id'sini (va sababini) qaytaradi.
- E'londan keyin menyuga taom qo'shilsa: setlar tarkibidagi har bir taomning menyuda qatori bor (listed yoki yashirin), shuning uchun *yangi* qator faqat hech qaysi setda yo'q taomga yoziladi va `sold_count`i 0 dan boshlanadi. Setlar allaqachon porsiya olgan taom esa hamisha yashirin qatori bilan turadi: uni alohida sotishga qo'yishda qator o'zgarmaydi, `sold_count` saqlanadi, yangi limit sotilganidan past bo'lsa 409 `limit_below_sold` (xuddi `PATCH`dagidek).

**Buyurtma**

- `order_items` o'zgarmaydi: set qatori — `menu_item_id` set qatoriga, `qty` set soni, `unit_price` menyudagi set narxi, `line_total = qty × unit_price`. Jami, yetkazish haqi, chegirma, `ledger_entries`, to'lov, `payment_receipts` (16-qadam), kuryer va `MenuCloser` buyurtma jamisi bilan ishlaydi, shuning uchun o'zgarmaydi. Set bitta qator hisoblanadi (30 qator chegarasi, qator 99 tagacha).
- Yetkazish shartidagi porsiya soni: set bitta qator, uning `qty`si hisoblanadi (19-qadam).
- Buyurtma ekranida va tarixda set qatori nomi, soni va tarkibi bilan ("Tarkibi: palov, achichuk, non, choy"; bir xil taom bir nechta bo'lsa "2 non"). Javobdagi qator: `kind` (`dish`/`set`), `setId`, `components` (bitta set uchun taom nomi va soni).
- Tahrir va bekor qilish: mijoz deadline'gacha, oshpaz yopilgandan keyin ham, set qatori boshqa qator kabi o'zgaradi; porsiyalar (set va tarkibidagi taomlar) birga olinadi yoki qaytariladi; ledger farqi, `refund` va to'lov holati jami summa bo'yicha, mavjud qoidalar (10- va 16-qadamlar) bilan.
- "Takrorlash": o'tgan buyurtmadagi set bugungi menyuda `set_id` bo'yicha qidiriladi; tarkibi o'zgargan bo'lsa ham bugungi menyudagi set qo'shiladi (narx bugungisi).

**API**

- Oshpaz: `GET /api/cook/sets?archived=` (ro'yxat: id, nom, tavsif, rasm, narx, standart limit, arxiv, tarkib [taom id, nom, soni, arxivda], alohida yig'indi, tejash, `hasArchivedDish`), `GET /api/cook/sets/{id}`, `POST /api/cook/sets`, `PUT /api/cook/sets/{id}` (tarkib to'liq almashadi), `POST /api/cook/sets/{id}/archive` va `/restore`, `PUT` va `DELETE /api/cook/sets/{id}/photo` (taom bilan bir xil).
- Menyu: `sellMode` (`MenuRequest`, `MenuResponse`); `MenuItemRequest` ga `setId` (yoki `dishId`, ikkalasi emas; 400 `item_kind`); menyu qatori javobida `kind`, `setId`, `listed`, `components`, `remaining`, `soldOutReason`; oshpaz javobida yashirin taom qatorlari ham bor (`listed = false`: limit, `sold_count`, `sold_out`; narx o'qiladi, lekin "Porsiya limitlari"da ko'rinmaydi). `POST /api/cook/menus/{id}/items` set yoki (`mixed`da) taom qo'shadi; yangi set tarkibidagi, qatori yo'q taom uchun yashirin qator o'zi yoziladi; `mixed`da yashirin qatori bor taomni qo'shish o'sha qatorni `listed = true` qiladi (409 emas, dublikat yo'q); `sets`ga alohida sotiladigan taom `POST` qilinsa 400 `dishes_not_allowed`. Set qatorining `PATCH`ida narx kamida 1 so'm (0 — 400, qoralamada ham, katalog va `PUT` bilan bir xil). Yashirin qatorning `PATCH`ida faqat limit va `sold_out` (narx 409 `price_locked`; `listed`ni `false`ga qaytarish e'londan keyin 409 `menu_published`). Yangi xato kodlari: `sets_not_allowed`, `dishes_not_allowed`, `mixed_needs_both`, `mode_locked`, `dish_archived`, `set_has_archived_dish`, `item_kind`; uz va ru matni bor (`ErrorCodeTranslationsTests`).
- Mijoz: `GET /api/customer/menus/{id}` va `today` — `sellMode`; faqat `listed = true` taomlar va setlar; qatorlarda `kind`, `setId`, `components` (nom va soni), `separateSum` (alohida yig'indi), `saving` (musbat bo'lsa), `remaining`, `soldOut`, `soldOutReason`, `photoUrl` (set rasmi, bo'lmasa `null`). Yashirin qatorlar (`listed = false`) qaytmaydi (`sets`da taom qatori umuman yo'q). Mijoz buyurtma API'lari (`orders`) o'zgarmaydi: qator hamon `{menuItemId, qty}`; yashirin taom qatorining `menuItemId`si bilan buyurtma 400 `item_not_on_menu`.

**Xulosa va ro'yxatlar** ("Oshpaz paneli" 6)

- Oshxona ro'yxati endi ikki qismdan: "Sotilgan setlar" (set × soni) va "Pishirish uchun jami" (har taom: set ichidagilari va alohida buyurtmalar qo'shilgan jami). Har taom qatorida manbasi: "Tushlik set: 5 · alohida: 4". Jami taom bo'yicha (`dishId`), menyu qatori bo'yicha emas (set va alohida buyurtmalar qo'shiladi; yashirin qatorlar ham shu `dishId`da). Soni = `Σ order_items.qty × taomning set ichidagi soni` (menyudagi tarkib nusxasidan) + alohida buyurtmalar.
- Qadoqlash ro'yxati: har mijozda set bitta qator va tarkibi ("Tushlik set × 1" va ostida "palov, achichuk, non, choy"), keyin alohida taomlar.
- Hamma joyda bir xil: Mini App "Xulosa", platforma yoki oshpaz botidagi xulosa xabarlari, "Qo'shimcha buyurtma" xabari, `/summary`, buyurtmalar ro'yxati va oshpaz telefon buyurtmasi formasi (set tanlanadi). Yangi bot matnlari `DefaultTemplates`da (uz va ru): `cook.summary.sets`, `cook.summary.kitchen_total`, `cook.summary.set_line`. 4096 belgidan oshsa, qatorlar bo'yicha bo'linadi (hozirgidek).
- Kuryer sahifasi o'zgarmaydi (u taomlarni ko'rsatmaydi).

**Menyu posti**

- `mixed`: "Setlar:" bo'limi (set qatori `• Tushlik set — 42 000 so'm (qoldi 12)` va ostida `↳ palov, achichuk, non, choy`), keyin "Alohida taomlar:" — faqat `listed = true` taomlar; yashirin tarkib qatorlari kirmaydi. `sets`: sarlavhasiz, faqat set qatorlari (yashirin taomlar yo'q, "Alohida taomlar" bo'limi yo'q). `separate`: hozirgidek. Tugagan set "— tugadi" bilan (sabab postda yozilmaydi). "(qoldi N)" yuqoridagi qoldiq bo'yicha. Yangi matnlar `menu_post.sets_header`, `menu_post.dishes_header`, `menu_post.set_items` (uz va ru).
- Kollaj rasmlari menyu tartibida: set rasmi (bo'lmasa tarkibidagi birinchi rasmli taom rasmi), keyin taom rasmlari; takrorlanmaydi, ko'pi bilan 4 ta. Post yuborilgandan keyin faqat izoh yangilanadi (hozirgi qoida).
- 1024 belgidan oshsa tushish tartibi: avval set tarkibi (`↳`) qatorlari, keyin oxirgi qatorlar "…" bilan (ro'yxat setlardan boshlanadi, shuning uchun avval alohida taomlar tushadi). Sarlavha va deadline doim qoladi. Matnli postda (4096) shu tartib.

**Hisobotlar** ("Oshpaz paneli" 9)

- "Eng ko'p sotilgan 10" ro'yxatida set alohida qator (nomi, "Set" belgisi, soni va summasi), taom qatorlari faqat alohida sotuvdan hisoblanadi (setdagi taom taomning qatoriga qo'shilmaydi). Sotuv, tushum va to'lanmagan summa buyurtma jamisidan: o'zgarmaydi. Setlar `set_id` bo'yicha guruhlanadi (katalogdagi hozirgi nomi).

**Rollar va ma'lumot**

- Setlar va ularning tarkibi oshpaz doirasida (`cook_id`, global filtr), boshqa oshpaz ko'rmaydi. Oshpaz nomidan kirgan admin hammasini oshpaz kabi ko'radi. Mijoz faqat o'sha menyudagi setlarni ko'radi.
- Admin buyurtmalar jadvalida set qatori set nomi bilan chiqadi.

## Bonuslar (har bir taomga, 2026-12-16)

Bonus — porsiya bilan tekin beriladigan narsa (non, salat, qahva). Alohida sotilmaydi, narx, summa, yetkazish narxi va porsiya limitiga ta'sir qilmaydi. Reja: `docs/superpowers/specs/2026-12-16-cook-bonus.md`; dizaynni egasi 2026-12-16 da tasdiqlagan.

- **Katalog** (Taomlar → "Taomlar | Setlar | Bonuslar"): nom (1–30 belgi, oshpaz ichida harf registrisiz yagona, arxivdagilar ham), ixtiyoriy rasm (taom rasmi kabi: 800 px WebP, R2 `cooks/{cookId}/bonuses/…`), arxivlash/tiklash, o'chirish yo'q; oshpazda ko'pi bilan 30 ta (arxivdagilar ham sanaladi).
- **Menyu formasi**: har bir belgilangan taom va set ostida bonus chiplari (ko'pi bilan 5 ta), "Hammasiga qo'llash". Yangi qatorga oxirgi oldingi menyudagi tanlov (`GET /api/cook/bonus-defaults?date=`) qo'yiladi, oshpaz o'zgartira oladi. Yashirin porsiya qatorida bonus yo'q. Qoralamadagi arxivlangan bonus "Arxivda" bilan ko'rinadi va e'lon qilishda olib tashlanadi. E'lon qilingandan keyin bonuslar narx kabi qotadi (`PATCH` ularni o'zgartirmaydi); ochiq menyuga qo'shilgan qator oxirgi tanlovni oladi.
- **Buyurtma nusxasi**: buyurtma yozilganda har qator bonuslari nomi bilan `order_item_bonuses`ga ko'chiriladi. Keyingi qayta nomlash, arxivlash yoki menyu o'zgarishi eski buyurtmaga ta'sir qilmaydi; tahrirda qolgan qator nusxasini saqlaydi, yangi qator o'sha paytdagi bonusni oladi.
- **Mijoz**: kartada narx ostida "+ Non, Salat"; hamma qatorlar (setlar ham) bir xil bo'sh bo'lmagan bonusli bo'lsa, tepada "Har bir porsiyaga: Non, Salat". Savat va buyurtma ekranida qator ostida "+ …" va "Bonuslar: Non × 2, Salat × 2". Mijozga faqat matn (rasm yo'q).
- **Oshpaz**: menyu ekranida qator ostida "+ …"; "Buyurtmalar"da va buyurtma formasida "Non × 2"; "Xulosa"da oshxona ro'yxati oxirida "Bonuslar: Non × 9, …" va qadoqlashda har buyurtma ostida "+ Non × 2, …" (olib ketish ham). Bot xulosasi va `cook.new_order`/`cook.late_order` xabarlari ham shu qatorlarni oladi (shablonlar `cook.summary.bonuses`, `cook.order.bonuses`).
- **Guruh posti**: hamma qatorlar bir xil bonusli bo'lsa, sarlavha ostida "Har bir porsiyaga: …" (`menu_post.portion_bonus`, kesilmaydi); aks holda har qator ostida "  + …". 1024 belgi chegarasida avval bonus qatorlari va set tarkibi tashlanadi.

## Kuryer

Kuryerga akkaunt ham, ilova ham kerak emas: oshpaz unga shu kungi yetkazish ro'yxatining havolasini yuboradi (13-qadam). Kuryer oshpazning o'zi, oila a'zosi yoki yollangan odam bo'lishi mumkin.

1. Qabul yopilgach, oshpaz panelda "Kuryerga havola" tugmasini bosadi. Kerak bo'lsa, manzillarni tanlaydi: ikki kuryer bo'lsa, manzillar ikkita havolaga bo'linadi.
2. Tizim havola yaratadi: `https://app.<domen>/c/<token>`. U faqat shu menyu va tanlangan manzillar uchun, 24 soat amal qiladi. Oshpaz havolani Telegram orqali kuryerga yuboradi.
3. Kuryer havolani telefonda ochadi: tepada havoladagi barcha nuqtalar xaritasi, pastda manzillar ro'yxati ("Manzillar va xarita"). Har bir manzilda: manzil matni, kirish, qavat, xonadon yoki xona, mo'ljal, izoh; "Yandex Navigator'da ochish" va "Google Maps'da ochish" havolalari (nuqtasiz manzilda: manzil matni bo'yicha "Xaritada qidirish", Yandex va Google); telefon (bosib qo'ng'iroq qilish: umumiy manzilda mas'ul shaxsniki, shaxsiy manzilda mijozniki); har bir mijozning ismi va taomlari; shu manzildan olinadigan naqd summa.
4. "Yo'lga chiqdim" bosilganda shu manzillardagi buyurtmalar "yo'lda" bo'ladi va mijozlarga bot xabari ketadi.
5. Kuryer har bir buyurtmani yoki butun manzilni "Yetkazildi" deb belgilaydi, mijozga xabar ketadi. Buyurtma ledger'ga qabul yopilganda yozilgan (7-qadam qarori), yetkazish uni qayta yozmaydi.
6. Naqd pul olganda kuryer summani kiritadi. Bu tasdiqlanmagan to'lov bo'ladi va oshpaz pulni kuryerdan olgach, panelda tasdiqlaydi.
7. Kun oxirida oshpaz solishtirmani ko'radi, masalan: "olinishi kerak 420 000 so'm, kuryer belgilagan 380 000 so'm".

Kuryer telefon va shaxsiy manzilni faqat o'sha kungi havola ichida ko'radi: umumiy manzilda mas'ul shaxsning telefoni, shaxsiy manzilda shu manzil egasi mijozning telefoni. Umumiy manzildagi mijozlarning raqamlari unga ko'rsatilmaydi. Havola eskirgach yoki bekor qilingach, hech biri ochilmaydi. Oshpaz o'zi yetkazsa, xuddi shu sahifani o'zi ochadi.

**13-qadam aniqliklari** (reja: `docs/superpowers/plans/2026-12-05-step-13-courier.md`, 18 ta qaror egasi tomonidan 2026-12-05 da tasdiqlangan):

- **Sahifa.** Kuryer sahifasi — Mini App SPA'sidagi oddiy veb-sahifa `<Telegram:MiniAppUrl>/c/<token>`, Telegram'siz va kirishsiz ochiladi (alohida lazy chunk). Hosting `/c/*` yo'lini `index.html`ga qaytarmasa, zaxira shakl `?c=<token>` ham ishlaydi. Sahifa standart holda oshpazning tilida. Sarlavhada "O'z / Рус" almashtirgichi bor (15-qadam, 44 px): tanlov shu qurilmada eslab qolinadi (`localStorage`) va oshpaz tilidan ustun turadi; brauzer xotirasi ishlamasa ham sahifa ishlaydi. Faqat sahifa matnlari almashadi: mijozlarga bot xabarlari mijoz tilida qoladi, serverga hech narsa yuborilmaydi.
- **Token.** 32 belgi (24 bayt, base64url), bazada ochiq. Sahifa uni URL'dan oladi, API'ga faqat `X-Courier-Token` sarlavhasida yuboradi (yo'lda emas: Sentry va loglar yo'lni yozadi). Noma'lum, muddati o'tgan va bekor qilingan token — bitta javob: 404 `courier_link_unavailable`, sabab aytilmaydi. Javoblar `Cache-Control: no-store`, `Referrer-Policy: no-referrer`. Tezlik chegarasi token xeshi bo'yicha (`Courier:PermitsPerMinute`, 60); noma'lum tokenlar umumiy chelakda (`Courier:UnknownTokenPermitsPerMinute`, 30). Token logga, xato javobiga va `audit_log`ga yozilmaydi (faqat `courier_link_id`).
- **Doira.** Havola faqat yopilgan menyu uchun. Oshpaz manzillarni aniq tanlaydi ("Hammasi" — hozirgi manzillar). Ro'yxatda faqat kuryer olib boradigan (bekor qilinmagan, taksi va olib ketish emas) buyurtmasi bor manzillar chiqadi, buyurtmalar soni va naqd ham faqat shular bo'yicha; havola yaratish va "O'zim yetkazaman" ham shu bitta qoida bilan ishlaydi. Bir manzil bir vaqtda faqat bitta faol havolada (kesishsa 409 `address_already_assigned`). Kech qo'shilgan buyurtmaning manzili hech bir havolada bo'lmasa, oshpaz ekranida ogohlantirish chiqadi. Havola yaratilgandan 24 soat amal qiladi, uzaytirilmaydi: oshpaz eskisini bekor qilib yangisini beradi. Kuryer DTO'si oq ro'yxat: manzil maydonlari, nuqta, mijoz ismi, taom va soni, holat, naqd qoldiq, telefon (umumiy manzilda mas'ul shaxsniki, shaxsiy manzilda egasiniki). Buyurtma izohi, sovg'a matni, narxlar, to'lanmagan summa va karta ko'rsatilmaydi; naqd bo'lmagan buyurtmada "Naqd yo'q".
- **Holatlar.** "Yo'lga chiqdim": `preparing` buyurtmalar `on_the_way` bo'ladi (bekor qilingan va yetkazilgan o'zgarmaydi), havolada `started_at`. "Yetkazildi": `preparing`/`on_the_way` → `delivered`, bitta buyurtma yoki butun manzil (tasdiqlash oynasi bilan). Menyu holati `closed` qoladi. Ikkinchi bosish ikkinchi xabar bermaydi. Xato "Yetkazildi"ni qaytarish yo'q (backlog: birinchi oshpazlar talabiga qarab).
- **Bot xabari.** Har bir mijozga bitta xabar (bir nechta buyurtmasi bo'lsa ham), faqat `can_message` va Telegram'i bor mijozga: `bot.order_on_the_way`, `bot.order_delivered` (uz/ru `message_templates`), manzil nomi va telefon yo'q.
- **Naqd.** Kuryer summani **buyurtma bo'yicha** kiritadi (standart qiymat — qoldiq; "Manzildagi hammasini oldim" har naqd buyurtmaga to'liq qoldiqni yuboradi): `0 < summa ≤ qoldiq`, `client_request_id` bilan idempotent. Bu `payments` qatori: `status = pending`, `method = cash`, `courier_link_id`, `order_id`; buyurtmaga bitta pending (qayta kiritish uni yangilaydi). Pending ledger'ga va oshpazning to'lanmagan summasiga kirmaydi; mijoz ekranida esa u to'langan hisoblanadi (egasi, 2026-12-08): mijozning "To'lanmagan" summasi pending summaga kamayadi, qoldig'ini to'liq qoplagan buyurtma mijozga "to'landi" ko'rinadi; rad etilsa yana to'lanmagan. Oshpaz pending'ni kiritilgancha tasdiqlaydi (`payment` ledger yozuvi shu buyurtmaga, qarz aynan shu summaga kamayadi) yoki rad etadi (qator o'chadi, audit'da qoladi); summani o'zgartirib tasdiqlash yo'q, "Hammasini tasdiqlash" bor. Qoldiq oraliqda kamaygan bo'lsa — 409 `courier_payment_exceeds_debt` (`maxAmount` bilan), oshpaz rad etib qo'lda kiritadi. Pending bor manzilda "Hammasi to'landi" — 409 `pending_courier_payments`. Buyurtma bekor qilinsa pending o'chadi (audit `courier_payment_dropped`). Havola muddati o'tgach ham pending tasdiqlanadi.
- **Solishtirma** (oshpazning "Kuryer" ekrani, har havola bo'yicha): Olinishi kerak = havola manzillaridagi bekor qilinmagan naqd buyurtmalar qoldig'i (ledger bo'yicha) + shu havola orqali tasdiqlangan summa; Kuryer belgilagan = pending + tasdiqlangan; Farq = Olinishi kerak − Kuryer belgilagan. Alohida: Tasdiqlangan, Kutilmoqda, "O'zingiz belgilagan" (kuryersiz to'lov). Karta kirmaydi. Bot eslatmasi yo'q.
- **"O'zim yetkazaman"** oshpaz ismi bilan oddiy havola yaratadi (tanlangan yoki barcha bo'sh manzillar) va uni darhol ochadi; audit'da `actor_type = courier`.
- **Audit.** `courier_departed`, `courier_delivered`, `courier_cash_entered` — `actor_type = courier`, `courier_link_id` bilan; tasdiqlash va rad etish — `actor_type = cook`.

## Manzillar va xarita

Buyurtma ofisga ham, uyga ham yetkaziladi, shuning uchun platformada yagona tushuncha — manzil (9-qadam). Interfeysda (o'zbek va rus i18n matnlari, `message_templates`dagi bot matnlari) "ofis" so'zi qolmaydi. Kodda `offices` va unga bog'liq hamma narsa (jadval, ustunlar, entity'lar, endpoint'lar, rate limit nomlari) `addresses`ga bitta migratsiya bilan qayta nomlanadi: production'da hali foydalanuvchi yo'q, shuning uchun bir martada qilinadi.

**Ikki tur**

| Tur | Kim yaratadi | Kim ko'radi | Xususiyati |
| --- | --- | --- | --- |
| Umumiy manzil (`shared`): ofis, bino, tashkilot | Oshpaz, panelda | Oshpaz; mijoz faqat shu manzil bog'langan guruhdan kelganda yoki uni standart manzil qilib tanlagan bo'lsa | Guruhlarga bog'lanadi (`group_addresses`): guruhdan kelgan mijoz shulardan tanlaydi; mas'ul shaxs va telefoni |
| Shaxsiy manzil (`personal`): uy, ish joyi | Mijoz o'zi, Mini App'da. Telefon mijozi Mini App'ga kirmaydi, uning manzilini oshpaz kiritadi (nuqta ixtiyoriy, quyida) | Faqat shu mijoz, oshpaz va yetkazish kuni kuryer (o'z havolasi ichida) | Yetkazish narxi hamma manzilda bir xil: oshpazning yetkazish shartlaridan (19-qadam) |

- Support va owner shaxsiy manzilni ko'rmaydi: admin panel va owner-bot faqat ularning sonini ko'rsatadi; oshpaz nomidan kirishda (14-qadam) ham shaxsiy manzil matni va nuqtasi yashiriladi.
- Shaxsiy manzil oshpazga tegishli jadvalda (`cook_id` bilan), telefon tasdig'i kabi har bir oshpazda alohida: A oshpazdagi "Uy" B oshpazga ko'rinmaydi.
- Mijoz sessiyasida `addresses` ham `CustomerFilter` bilan toraytiriladi: mijoz boshqa mijozning shaxsiy manzilini ko'rmaydi (id bilan so'ralsa 404). Umumiy manzil mijozga faqat imzolangan guruh havolasi yoki o'zining standart manzili orqali ko'rinadi.
- Koordinata va manzil matni loglarga, Sentry'ga va `events`ga yozilmaydi.

**Maydonlar**

- Xaritadagi nuqta (`lat`, `lng`), manzil matni, kirish (podyezd), qavat, xonadon yoki xona, mo'ljal, izoh. Nuqta majburiy, bitta istisno bilan: oshpaz telefon mijozi uchun kiritgan shaxsiy manzilda u ixtiyoriy (oshpaz aniq joyni bilmasligi mumkin), bunda manzil matni majburiy. Nuqtasiz manzil xaritalarda ko'rinmaydi, faqat ro'yxatda turadi.
- Umumiy manzilda yana: nom, mas'ul shaxs, uning telefoni. Shaxsiy manzilda nom mijoz bergan yorliq ("Uy", "Ish").
- Mijozda bir nechta shaxsiy manzil bo'lishi mumkin, ulardan biri standart (`cook_customers.default_address_id`; guruhdan tanlangan umumiy manzil ham standart bo'la oladi). Standart manzil savatda oldindan tanlanadi.
- Manzil o'chirilmaydi, faol emas qilinadi (`active = false`): eski buyurtmalar unga ishora qiladi. Faol emas manzilga yangi buyurtma berilmaydi.

**Buyurtmadagi nusxa**

Buyurtma berilganda (va tahrirda manzil almashsa) manzil maydonlari `orders.address_snapshot`ga nusxalanadi: tur, nom, nuqta, manzil matni, kirish, qavat, xonadon yoki xona, mo'ljal, izoh, umumiy manzilda mas'ul shaxs va telefoni. Xulosa, qadoqlash va yetkazish ro'yxatlari, kuryer sahifasi va buyurtmalar tarixi shu nusxadan o'qiydi: manzil keyin tahrirlansa yoki faol emas qilinsa ham eski buyurtma o'zgarmaydi. `orders.address_id` guruhlash uchun qoladi (olib ketishda null, 19-qadam). Mijozning telefoni nusxaga kirmaydi: kuryerga `users.phone` ko'rsatiladi.

**Manzil tafsilotlari qanday ko'rsatiladi (15-qadam)**

Kirish, qavat va xonadon bot xabarlarida (deadline xulosasi, yetkazish ro'yxati) va Mini App'da bitta qoida bilan: qiymat faqat raqam bo'lsa yorliq qo'shiladi — "kirish 2", "4-qavat", "xonadon 17" (ru: "подъезд 2", "4 этаж", "кв. 17"); aks holda qiymat o'zgarishsiz ("3-qavat" → "3-qavat", "2-kirish" → "2-kirish"); bo'sh qiymat chiqmaydi. Mo'ljal erkin matn, har doim "mo'ljal: …" bilan. Qoida C#da (`AddressDetailFormat`) va Mini App'da (`ui/address.ts`) bitta JSON fixture bilan tekshiriladi (`tests/fixtures/address-details.json`). Botdagi yorliqlar `cook.summary.entrance`, `cook.summary.floor`, `cook.summary.apartment` shablonlarida; yangi standart matnlar migratsiya bilan faqat tegilmagan umumiy qatorga yozildi (owner tahrirlagani saqlanadi).

**Mijoz manzili qanday tanlanadi**

- Onboarding: mijoz guruhdan kelgan va guruhga umumiy manzil bog'langan bo'lsa, o'sha manzillar taklif qilinadi; bitta bo'lsa, avtomatik tanlanadi. Aks holda (guruh konteksti yo'q yoki guruhga manzil bog'lanmagan) mijoz xaritada nuqta tanlab, shaxsiy manzil yaratadi.
- Server buyurtma manzilini tekshiradi. Ruxsat etilgani: mijozning o'z faol shaxsiy manzili, uning standart umumiy manzili yoki so'rovdagi imzolangan guruh havolasiga bog'langan faol umumiy manzil. Boshqasi 404 qaytaradi (boshqa mijozning shaxsiy manzili ham, boshqa guruhning umumiy manzili ham).
- Oshpazning umumiy manzillari mijozga hech qachon to'liq ro'yxat bo'lib ko'rinmaydi.

**Joylashuv va xarita**

- Joylashuv asosan Telegram orqali olinadi: manzil ekranida "Hozirgi joylashuvim" tugmasi Telegram LocationManager'ni chaqiradi. Mijoz ruxsat bermasa yoki Telegram klienti LocationManager'ni qo'llamasa, nuqta xaritadan qo'lda tanlanadi.
- Xarita: MapLibre GL JS va OpenFreeMap. Style URL sozlamada turadi (API: `Maps:StyleUrl`, standart `https://tiles.openfreemap.org/styles/liberty`; Mini App uni API'dan oladi), kodda qattiq yozilmaydi: kerak bo'lsa provayder qayta build'siz almashtiriladi. tile.openstreetmap.org'dan to'g'ridan-to'g'ri foydalanilmaydi, bu OSM tile usage policy'siga zid. Xaritada OSM attribution doim ko'rinib turadi (yig'ib qo'yilmaydi).
- Mijoz: olingan nuqta xaritada pin bilan ko'rsatiladi. Mijoz pin'ni surib aniqlashtirishi yoki xaritadan boshqa joyni tanlashi mumkin.
- Geokoder (koordinatadan manzil matni) yo'q. Manzil matni, kirish, qavat, xonadon yoki xona va mo'ljalni mijoz o'zi yozadi.
- Yandex Maps API ishlatilmaydi.
- MapLibre alohida lazy chunk: faqat manzil yoki xarita ekrani ochilganda yuklanadi; menyu, savat va buyurtmalar ekranlari uni yuklamaydi. Asosiy Mini App bundle'i 250 KB gzip chegarasida qoladi. Build tekshiruvi (`scripts/bundle-size.mjs`) asosiy bundle'ni xarita chunk'isiz o'lchaydi, xarita chunk'ini alohida chegara bilan (300 KB gzip) o'lchaydi va MapLibre kirish (entry) chunk'iga tushib qolsa yiqiladi. Xarita chunk'ida MapLibre'ning BSD litsenziya banneri saqlanadi (build `comments.legal`), tekshiruv buni ham talab qiladi. MapLibre faqat `web/miniapp/src/map/loadMap.ts`dan dinamik import qilinadi. `GET /api/maps/config` anonim (faqat `styleUrl`; 13-qadamdagi kuryer sahifasi ham ishlatadi).

**Zaxira yo'l: joylashuv bot orqali**

WebGL yo'q bo'lsa yoki xarita yuklanmasa (style yoki tile xatosi, 10 soniyada yuklanmadi), Mini App xarita o'rniga "Joylashuvni bot orqali yuborish" tugmasini ko'rsatadi. Sxema telefonni tasdiqlash bilan bir xil:

1. Mini App `POST /api/customer/location-request` chaqiradi. Server kutilayotgan so'rov yozadi (`location_requests`, 10 daqiqa) va oshpaz boti mijozning shaxsiy chatiga `request_location` tugmali xabar yuboradi (outbox). Bot mijozga yoza olmasa (`can_message` yo'q), Mini App avval `requestWriteAccess` so'raydi.
2. Mini App botning chatini ochadi. Mijoz tugmani bosadi, Telegram joylashuvni botga yuboradi.
3. `/tg/{botId}` webhook'iga shaxsiy chatda `location` xabari keladi. Shu foydalanuvchida (`from.id`) shu bot uchun muddati o'tmagan so'rov bo'lsa, nuqta so'rovga yoziladi. So'rovsiz, muddati o'tgan yoki guruhdan kelgan joylashuv e'tiborsiz qoldiriladi. Bot tugmali klaviaturani olib tashlab, Mini App'ga qaytish tugmasi bilan javob beradi (web\_app tugmasi shaxsiy chatda ishlaydi).
4. Mini App so'rov holatini tekshirib turadi (`GET .../location-request`: `none`, `pending`, `received` nuqta bilan, `expired`). Nuqta kelgach, uni xaritasiz ko'rsatadi ("Joylashuv olindi"), mijoz qolgan maydonlarni yozib manzilni saqlaydi. Botning "Mini App'ga qaytish" tugmasi mijozni manzil formasiga (`?p=location`) olib keladi, kelgan nuqta darhol olinadi.

Oshpazda ham xarita ishlamasa xuddi shu yo'l ishlaydi (`POST`/`GET /api/cook/location-request`, oshpazning o'z boti orqali): umumiy manzilda nuqta majburiy, eski telefonli oshpaz aks holda manzil saqlay olmaydi.

**Oshpaz paneli va kuryer**

- Oshpaz panelida manzillar xaritada ko'rinadi: "Manzillar" ekrani (umumiy manzillar; yangi manzil nuqtasi xaritadan yoki "Hozirgi joylashuvim" bilan) va "Xulosa"dagi yetkazish ro'yxati (shu menyuning barcha manzillari, umumiy va shaxsiy).
- Kuryer sahifasida (13-qadam) havoladagi barcha nuqtalar xaritasi va har bir nuqta uchun ikki havola bo'ladi: "Yandex Navigator'da ochish" (`yandexnavi://build_route_on_map?lat_to=<lat>&lon_to=<lng>`) va "Google Maps'da ochish" (`https://www.google.com/maps/dir/?api=1&destination=<lat>%2C<lng>`, hujjat bo'yicha vergul kodlanadi). Bu API emas, faqat ilovani koordinata bilan ochadi. 13-qadam qarori 5: Yandex hujjati production uchun `client` va `signature` (kirish kaliti) qo'shishni talab qiladi; havola hozircha kalitsiz, qo'lda sinov Navigator'da cheklov ko'rsatsa, egasi kalit oladi va imzo qo'shiladi (yoki zaxira `https://yandex.ru/maps/?rtext=~<lat>,<lng>&rtt=auto`). Koordinata 6 xonagacha, oraliq tekshiriladi.
- Nuqtasiz manzilda (oshpaz kiritgan) kuryer manzil matnini va shu matn bo'yicha "Xaritada qidirish" havolalarini ko'radi: Yandex (`https://yandex.ru/maps/?text=<manzil matni>&ll=69.240562,41.311081&z=12`; 13-qadam qarori 6: hujjatlashtirilgan domen va parametrlar, `ll` — Toshkent markazi, aks holda Yandex avvalgi seans joyida qidiradi) va Google (`https://www.google.com/maps/search/?api=1&query=<manzil matni>`), matn (manzil matni va mo'ljal) URL-kodlanadi, havola 2048 belgidan oshmaydi.
- Kuryer umumiy manzilda ofis mas'ulining telefonini, shaxsiy manzilda mijozning telefonini ko'radi, ikkalasini ham faqat o'sha kungi havola ichida.

**9-qadam qarorlari** (reja: `docs/superpowers/plans/2026-12-05-step-9-addresses.md`, 12 ta qaror egasi tomonidan tasdiqlangan):

- Oshpaz shaxsiy manzilni faqat telefon mijozi (Telegram'siz) uchun kiritadi va tahrirlaydi (`/api/cook/customers/{id}/addresses`); Telegram mijozining manzillarini oshpaz faqat ko'radi va buyurtmada tanlaydi.
- Mijoz va oshpaz manzil yaratishi idempotent: `addresses.client_request_id` (unique (cook\_id, client\_request\_id)); ikki marta bosish ikkita manzil yaratmaydi.
- Faol emas yoki ruxsatsiz manzilga buyurtma — 404 `address_not_found` (alohida kod mavjudlik haqida ma'lumot bermaydi); Mini App manzilni qayta tanlashni so'raydi.
- (19-qadam) `cooks.default_delivery_fee` va `addresses.delivery_fee` olib tashlandi: narx oshpazning `delivery_terms` jadvalidan, hamma manzilga bir xil. "Boshlash" ro'yxatidagi band endi "Yetkazish shartlarini belgilang" (`delivery_terms.configured_at`); eski oshpazlar migratsiyada `fixed` (hozirgi narx) yoki 0 ni ataylab saqlaganlar `free` bo'ldi, hech qachon kiritmaganlarda band ochiq qoladi.
- Qavat hamma joyda bitta formatlovchi orqali ko'rsatiladi (`ui/address.ts`): faqat raqam bo'lsa "4-qavat" (ru: "4 этаж"), oshpaz erkin matn yozgan bo'lsa ("3-qavat") o'zgarishsiz. Shaxsiy manzil sarlavhasida yalang'och raqam chiqmaydi. 15-qadamda qoida kirish va xonadonga, bot xabarlariga ham kengaydi ("Manzil tafsilotlari qanday ko'rsatiladi").
- Savatdagi manzil qatorida narx emas, masofa chiqadi (`distanceKm`, faqat `distance` rejimida va nuqtasi bor manzilda; oshxona nuqtasi mijozga hech qachon berilmaydi; 19-qadam).
- Xarita ochilmasa botga o'tishdan oldin manzil formasi saqlanadi (`sessionStorage` va `localStorage` nusxasi, 30 daqiqa) va qaytganda bir marta tiklanadi; oshpazning `?p=location` havolasi manzil formasini ochadi.
- O'lchamlar tizimi (`web/miniapp/src/ui/tokens.ts`): input, select va tugma balandligi 44 px, bitta radius, qator oralig'i 8 px; maydonlar yonma-yon bo'lsa `FieldRow`, maydon va tugma bir qatorda bo'lsa `InlineRow`.
- `floor_note` `note`ga ko'chirildi va o'chirildi. Umumiy manzilda nuqta DB CHECK bilan majburiy (`ck_addresses_shared_point`); nuqtasiz eski dev qatorlari bo'lsa lokal baza qayta yaratiladi.
- `message_templates` kalitlari va placeholder'lari ham qayta nomlandi (`{office}` → `{address}`), oshpaz o'zgartirgan nusxalar bilan birga.
- Shaxsiy manzil DTO'si bitta mapper'dan (`AddressView.ForCook`); admin API'da shaxsiy manzil matni va nuqtasi umuman yo'q (meta test). Oshpaz nomidan kirishdagi yashirish (sessiya belgisi va UI) — **14-qadam**.
- `/api/cook/*` uchun meta izolyatsiya testi: har bir route'da B oshpaz probe'i bo'lmasa test yiqiladi.
- Mijoz manzilini tahrirlash `PUT /api/customer/addresses/{id}` (to'liq maydonlar), faol emas qilish `POST .../{id}/deactivate`, standart qilish `PATCH /api/customer/profile` (`addressId` + guruh havolasi).
- Xulosada shaxsiy manzil mijoz ismi bilan ("Aziz (Uy)") chiqadi; bir nechta buyurtmali manzilning nusxasi eng birinchi buyurtmadan olinadi. Shaxsiy buyurtmalar kechki hisobotda bitta "shaxsiy N" bilan, "Bugun"da "Shaxsiy manzillarga: N ta" bilan sanaladi.

**Ta'sir qiladigan joylar (9-qadam)**: onboarding, profil va savat; buyurtma API'si (manzil tekshiruvi va nusxa); xulosa (qadoqlash va yetkazish ro'yxatlari endi manzil bo'yicha); "To'landi" manzil bo'yicha; `/today`, kechki hisobot va admin statistikasi; i18n fayllar va `message_templates`; testlar (`CustomerIsolationTests`ga manzil endpoint'lari, i18n va `message_templates`da "ofis" so'zi qolmaganini tekshiradigan test).

## Telegram bot

Platformada ikki turdagi bot bor: bitta platforma boti va har bir oshpazning o'z boti. Guruhdagi post va mijozga keladigan xabarlar oshpazning nomi va rasmi bilan chiqadi.

| Bot | Egasi | Nima qiladi |
| --- | --- | --- |
| Platforma boti | Siz | Oshpazni ro'yxatdan o'tkazadi, uning botini yaratadi va boshqaradi (manager bot), billing (sinov, hisob-faktura, to'lov eslatmalari), owner-bot va support. Oshpazning kundalik ish xabarlari bu yerdan ketmaydi (zaxira yo'li bundan mustasno) |
| Oshpaz boti | Oshpaz (managed bot) | Guruhga menyu chiqaradi, mijozlarga xabar yuboradi, Mini App'ni ochadi. Oshpazning o'ziga ham kundalik ish xabarlarini yuboradi (xulosa, bildirishnomalar, `/today`, `/summary`): bot yaratilgandan keyin oshpazning to'liq ish boti shu (2026-12-07 qarori, 7-qadamdagi "oshpaz boti faqat mijozlar uchun" qarorini almashtiradi). Mijoz bu ma'lumotlarning hech birini ko'rmaydi |

**Oshpaz botini yaratish** (Managed Bots, Bot API 9.6, aprel 2026, [changelog](https://core.telegram.org/bots/api-changelog))

1. Platforma boti manager bot bo'lishi kerak: `getMe` javobida `can_manage_bots: true`. Bu BotFather'da qanday yoqilishini test botda tekshiring.
2. Oshpaz ro'yxatdan o'tgach, platforma boti "Botimni yaratish" tugmasini yuboradi. Tugma `https://t.me/newbot/<platforma_bot>/<taklif_username>?name=<oshpaz nomi>` havolasini ochadi, masalan `malika_oshxona_x7k2q9_bot` (username'da tasodifiy qism bor, oshpaz ID'si yo'q). Havola kimga berilsa (oshpazga va har bir owner'ga), o'sha odam uchun `bot_creation_requests`da 24 soatlik kutilayotgan so'rov yoziladi.
3. Oshpaz Telegram'da yaratishni tasdiqlaydi. Bot oshpazning mulki bo'ladi, platforma uni boshqaradi.
4. Platforma `managed_bot` update'ini oladi va tokenni `getManagedBotToken` bilan oladi. Bot faqat yaratuvchisi muddati o'tmagan so'rov egasi bo'lsa bog'lanadi; yaratuvchida bir nechta oshpaz uchun so'rov bo'lsa, taklif qilingan username bo'yicha tanlanadi. Aks holda bot bog'lanmaydi va owner'ga ogohlantirish ketadi: username o'zi hech narsani isbotlamaydi, uni istalgan odam band qilishi mumkin. 429 kelsa `retry_after` kutib qayta uriniladi; boshqa 4xx yakuniy.
5. Platforma botni API orqali sozlaydi: avval `setWebhook` (`/tg/{botId}`, alohida `secret_token` bilan), keyin `setMyName`, `setMyDescription`, `setMyShortDescription`, `setMyProfilePhoto` (oshpaz rasmi R2'dan, JPEG'ga o'girilib; ro'yxatdan o'tishda yuborilgan rasm avval R2'ga 800 px WebP bo'lib ko'chiriladi, `cooks.photo_key`), `setMyCommands`, `setChatMenuButton` (Mini App) va `setMySettings` (privacy mode). Har bir qadamning holati `cook_bot_setup_steps`da alohida; qadamlar bir-biriga bog'liq emas, muvaffaqiyatsizi job orqali o'sib boruvchi kutish bilan qayta uriniladi. `profile_synced_at` hammasi bajarilganda qo'yiladi. Telegram va R2 javobi kutilayotganda tranzaksiya ham, qulf ham ochiq turmaydi: qadam qisqa tranzaksiyada 2 daqiqaga band qilinadi, natijasi boshqasida yoziladi. Shu orada qayta ochilgan qadam (oshpaz nomni o'zgartirdi, yangi token keldi) ochiq qoladi va yangi qiymat bilan yana bajariladi.
6. Oshpaz panelda nom, tavsif yoki rasmni o'zgartirsa, o'zgarish shu metodlar bilan botga qo'llanadi. Uzunlik kiritish paytida Telegram limitlari bo'yicha tekshiriladi: nom 64, tavsif 512, qisqa tavsif 120 belgi (`PATCH /api/cook/bot-profile`). Rasm panelda almashtirilsa (`PUT /api/cook/photo`), u R2'ga yoziladi va botning rasm qadami qayta ochiladi: bot rasmi R2'dan qayta qo'yiladi.
7. Token almashsa, `managed_bot` update'i keladi: platforma yangi tokenni oladi va webhook'ni qayta o'rnatadi. Bitta bot bo'yicha yozuvlar (sozlash, token yangilanishi, profil o'zgarishi) Postgres advisory lock bilan navbatma-navbat bajariladi, Telegram javobi esa qulfdan tashqarida kutiladi; `cook_bots`da `xmin` concurrency token.
8. Bot ulangach, platforma boti oshpazga "Botingiz tayyor" xabarini yuboradi. Xabarda ikki tugma: "Botni ochish" (`https://t.me/<oshpaz_bot>?start=cook`) va "Guruhga qo'shish". Oshpaz Start bosgach, bot uni taniydi va shu paytdan boshlab kundalik ish xabarlari shu botdan keladi ("Oshpazga xabarlar qaysi botdan").
9. **Ishlamay qolgan token.** Telegram botning tokenini rad etsa (401; masalan, oshpaz botni BotFather'da o'chirgan yoki tokenni almashtirgan), platforma bazadagi joriy token bilan `getMe`ni qayta so'raydi: u ham 401 bo'lsa bot `token_revoked` bo'ladi va owner'ga bir marta `owner.token_revoked` ketadi (birinchi 401 eski token bilan ketgan so'rovniki bo'lishi mumkin). `token_revoked` botga sozlash qadami, menyu posti va post tahriri yuborilmaydi; `managed_bot` yangi token keltirsa yoki owner "Tokenni yangilash"ni bossa, u qayta `active` bo'ladi.
10. **Botni uzish** (owner; oshpaz kartasining "Bot" tabi, `POST /api/admin/cooks/{id}/bot/unlink`, sabab 3–500 belgi, audit `bot.unlink`): bot butunlay yo'qolgan bo'lsa (yangi token hech qachon kelmaydi), oshpaz undan ajratiladi. Faqat `token_revoked` bot uchun; ishlab turgan bot uzilmaydi (409 `bot_active`). Uzilgan bot (`disabled`) hamma joyda "bot yo'q" degani: guruhlari "bot chiqarilgan" bo'ladi, mijozlarga yozish o'chadi, oshpazga platforma botidan `platform.bot_unlinked` xabari "Botimni yaratish" tugmasi bilan boradi. Oshpaz yaratgan yangi bot o'sha `cook_bots` qatorini egallaydi; guruhlarga o'sha havola bilan qo'shilgach, ular manzillari bilan birga qaytadi. Mijozlar, buyurtmalar va menyularga tegilmaydi.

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

- Oshpaz o'z botini `t.me/<oshpaz_bot>?startgroup=g_<token>` havolasi orqali guruhga qo'shadi. Telegram guruhga `/start@<bot> g_<token>` yuboradi va guruh token egasi bo'lgan oshpazga bog'lanadi, botni kim qo'shganidan qat'i nazar. Token oshpazga tegishli (`group_link_tokens`), bir nechta guruhda ishlaydi va bekor qilinadi (`POST /api/cook/group-link/rotate`). Noma'lum, bekor qilingan yoki boshqa oshpazning tokeni guruhni bog'lamaydi va bot guruhdan chiqadi, lekin faqat hali bog'lanmagan guruhdan: guruhda buyruqni istalgan a'zo yozishi mumkin, shuning uchun bog'langan guruhda noto'g'ri token hech narsani o'zgartirmaydi, boshqa botga yozilgan buyruq (`/start@<boshqa_bot> …`) esa e'tiborsiz qoladi. Tokensiz qo'shilgan bot guruhni bog'lamaydi. `my_chat_member` bog'langan guruhdagi bot holatini kuzatadi.
- Privacy mode yoqilgan: bot guruh xabarlarini o'qimaydi, faqat o'zi post qiladi.
- Bot guruhdan chiqarilsa, `bot_removed_at` yoziladi, oshpaz va owner ogohlantiriladi.
- Bitta guruhda (masalan, ofis guruhida) bir nechta oshpazning boti bo'lishi mumkin.

**Menyu posti**

- Post oshpaz botidan chiqadi: rasm va matn (taomlar, narxlar, deadline, yetkazish vaqti).
- Tugma url turida: Main Mini App havolasi `t.me/<oshpaz_bot>?startapp=m_<menuId>_g_<groupId>_<imzo>` yoki yuqoridagi ikki bosishli yo'l (`start=` xuddi shu parametr bilan; bot javobidagi Mini App tugmasi `m` va `g`ni uzatadi, imzosi noto'g'ri `g` tashlab yuboriladi). web\_app turidagi inline tugma guruhda ishlamaydi, faqat shaxsiy chatda ishlaydi ([Bot API](https://core.telegram.org/bots/api)).
- Post rasmi: `sendPhoto` bitta rasm oladi, shuning uchun menyudagi rasmi bor taomlar (menyu tartibida, ko'pi bilan 4 ta) bitta kollajga yig'iladi: 1 ta rasm bo'lsa o'zi, 2 ta yonma-yon, 3 ta (chapda bitta katta, o'ngda ikkitasi ustma-ust), 4 ta (2×2); rasmlar markazdan kesiladi (cover), orasida ingichka oq chiziq, 1280 px kenglikda JPEG (`PhotoCollage`). R2'da topilmagan yoki o'qilmagan rasm kollajga kirmaydi; bitta qolsa o'zi yuboriladi. Rasmi bor taom bo'lmasa oshpaz rasmi, u ham bo'lmasa matnli xabar. Telegram'ga JPEG yuboriladi (R2'dagi WebP'dan o'giriladi). Post yuborilgandan keyin faqat izoh (matn) yangilanadi, kollaj o'zgarmaydi: keyin qo'shilgan taom rasmi kollajga kirmaydi. Matn rasm izohining 1024 belgilik chegarasidan oshsa, rasm o'rniga matnli xabar (4096 belgigacha) yuboriladi.
- Post tili guruhniki: `tg_groups.language`, guruh ulanganda oshpazning tili qo'yiladi; oshpaz uni panelda har bir guruh uchun o'zgartiradi.
- Guruhga umumiy manzillar biriktiriladi (`group_addresses`): oshpaz panelda har bir guruhga bir yoki bir nechta umumiy manzilni bog'laydi. Guruhdan kelgan mijoz faqat shu guruhga bog'langan umumiy manzillardan tanlaydi; boshqa kompaniyalarning manzillari ko'rinmaydi. Guruh postida manzil qatorlari yo'q (bonus progressi 19-qadamda olib tashlandi). Qolgan porsiyalar va "tugadi" belgisi hamma postlarda bir xil.
- Setlar (17-qadam): post matni, kollaj rasmlari va 1024 belgi chegarasida tushish tartibi o'zgaradi ("Setlar" → "Menyu posti").
- Post jonli yangilanadi (`editMessageCaption`, matnli postda `editMessageText`): ko'pi bilan 30 soniyada bir marta va faqat matn o'zgargan bo'lsa (`menu_posts.last_text`). Rasmli post izohi 1024 belgidan oshsa, oxirgi taomlar ("…") tushib qoladi. Bot chiqarilgan guruhdagi postlar tahrirlanmaydi; tahrir doimiy rad etilsa (xabar o'chirilgan, huquq yo'q), shu post boshqa tahrirlanmaydi (`menu_posts.edits_stopped_at`).
- Yuborish: post `message_id` javob kelishi bilan darhol saqlanadi. Vaqtinchalik xato (429, 5xx, javob kelmadi) bo'lsa post `pending` qoladi va o'sib boruvchi kutish bilan qayta yuboriladi (`menu_posts.attempts`, `next_attempt_at`); 5 urinishdan keyin yoki doimiy xatoda `failed` bo'ladi. Guruh a'zolarga rasm yuborishni taqiqlasa (`sendPhoto` 400), post matn bilan yuboriladi. Doimiy xato Telegram'ning description'i bo'yicha ajratiladi: 403 yoki "bot was kicked", "not enough rights", "have no rights" va shu kabilar — bot guruhda yo'q yoki yozish taqiqlangan; "chat not found" — guruh topilmadi; "group chat was upgraded to a supergroup" — botni qaytadan ulash kerak. Bular oshpazga tushunarli matn bilan boradi. Qolgan 400 (va 401, 404) bizning xatomiz: Sentry'ga (Error log) va owner'ga yoziladi, oshpazga esa "texnik xato, tekshiryapmiz" ko'rsatiladi. Post `failed` bo'lsa, oshpazga platforma boti orqali (outbox) xabar ketadi: qaysi guruhga va nima sababdan chiqmadi. Panelda "Qayta yuborish" tugmasi postni yana `pending` qiladi.
- Rejalashtirilgan menyu `publish_at` kelganda ochiladi (`scheduled` → `open`) va postlari yuboriladi. Shu paytda deadline allaqachon o'tgan bo'lsa (masalan, server ishlamay qolgan) yoki menyuda sotiladigan narsa yetarli qolmagan bo'lsa (kutish paytida arxivlangan yoki o'chirilgan; e'lon tekshiruvi bilan bitta qoida), menyu ochilmaydi, qoralamaga qaytadi va oshpazga xabar ketadi.
- Deadline kelganda post "Qabul yopildi" deb o'zgaradi va tugma olib tashlanadi (7-qadam): menyu yopilishi updater'ni darhol uyg'otadi, u yopilgan menyuning postini bir marta tahrirlaydi (`menu_posts.closed_shown_at`). Yopilgan menyuning `pending` postlari yuborilmaydi.

**Buyruqlar**

| Buyruq | Qaysi bot | Kim uchun | Nima qiladi |
| --- | --- | --- | --- |
| /start | Platforma | Oshpaz, admin | Ro'yxatdan o'tish va "Botimni yaratish" tugmasi. Parametrlar: `c_` oshpaz taklifi, `i_` admin taklifi, src\_ oshpaz qayerdan kelgani |
| /start | Oshpaz boti | Mijoz | Salomlashish va Mini App tugmasi. `m_` parametri menyuni ochadi |
| /start | Oshpaz boti | Oshpaz (botning egasi) | "Tayyor, xabarlar shu yerga keladi" va Mini App tugmasi; xabar olish ruxsatini yozadi (`cook_bots.cook_chat_access`). Boshqa odamning `/start`i (`cook` parametri bilan ham) oddiy mijoz salomlashuvi |
| /menu | Oshpaz boti | Mijoz | Bugungi menyu |
| /orders | Oshpaz boti | Mijoz | Mening buyurtmalarim |
| /language | Ikkalasi | Hamma | "O'zbekcha / Русский" tugmalari; tanlov `users.language`ga yoziladi va keyingi barcha bot xabarlari shu tilda keladi ("Texnik qoidalar" → til; 15-qadam qo'shimchasi) |
| /today | Oshpaz boti | Faqat oshpaz | Bugungi holat qisqacha: menyu holati, buyurtmalar soni va summasi, manzillar bo'yicha (7-qadam). Boshqa odam yozsa, bot javob bermaydi; buyruq faqat oshpazning chatida menyuda ko'rinadi. Platforma botida: oshpazning boti ishlayotgan bo'lsa bir qatorli havola, bo'lmasa shu javobning o'zi (zaxira) |
| /summary | Oshpaz boti | Faqat oshpaz | Bugungi xulosa hozir: qabul yopilgan bo'lsa yakuniy, aks holda joriy holat (7-qadam). Qoidalar `/today` bilan bir xil |
| /stats, /cook, /errors, /trials | Platforma | Owner | "Owner-bot" bo'limiga qarang |
| /help | Ikkalasi | Hamma | Yordam va support kontakti (`settings.support_contact`, bo'lmasa platforma boti) |

**Oshpazga xabarlar qaysi botdan** (egasi 2026-12-07 da qaror qilgan; 7-qadamdagi "oshpaz boti faqat mijozlar uchun" qarorini almashtiradi)

Sabab: oshpaz o'z botini yaratgandan keyin ish xabarlari boshqa botga kelsa, chalkash. Qoida: oshpazning kundalik ish xabarlari uning o'z botidan, pul va ro'yxatdan o'tish ishlari platforma botidan keladi.

| Xabar | Qaysi botdan | Izoh |
| --- | --- | --- |
| Deadline xulosasi (oshxona, qadoqlash, yetkazish) | Oshpaz boti | `CloseDeadlines`, "Qabulni hozir yopish" va `DueMenus` bitta yo'ldan o'tadi |
| Deadline'dan 30 daqiqa oldin holat | Oshpaz boti | `DeadlineReminders` |
| "Qo'shimcha buyurtma" (kech buyurtma), "Yangi buyurtma" (`notify_each_order`) | Oshpaz boti | |
| `/today`, `/summary` va "bugun menyu yo'q" javobi | Oshpaz boti | Faqat oshpazga |
| Menyu guruhga chiqmadi (`cook.menu_post_failed.*`), menyu e'lon qilinmadi (server to'xtagan: `cook.menu_not_published`; sotiladigan taom yoki set yetarli emas: `cook.menu_not_published_no_items`) | Oshpaz boti | |
| Bot guruhga ulandi, guruhdan chiqarildi | Oshpaz boti | Owner'ga ketadigan `owner.bot_removed` o'zgarmaydi |
| To'lov cheki keldi (`cook.receipt_uploaded`) | Oshpaz boti | Shu yuboruvchi orqali |
| Ro'yxatdan o'tish, "Botimni yaratish", "Botingiz tayyor" (Start tugmasi bilan), `/start` holat xabari | Platforma boti | Bot hali yo'q yoki oshpaz uni hali ochmagan |
| Sinov tugaydi, hisob-faktura, to'lov muddati, `past_due`, hisob-faktura to'langan | Platforma boti | Billing (11-qadam) |
| Owner xabarnomasi (admin panel), `/help`, `/language` | Platforma boti | |
| Menyu suspend sabab e'lon qilinmadi (`cook.menu_not_published_suspended`) | Platforma boti | Hisob holati, billing bilan bog'liq |
| Owner'ga: kechki hisobot, `/stats` va boshqa owner buyruqlari, barcha `owner.*` ogohlantirishlar, webhook va token xatolari | Platforma boti | Oshpazga emas, egasiga |
| Mijozga ketadigan hamma xabar | Oshpaz boti | O'zgarmaydi |

**Telegram cheklovi** ([Bots intro](https://core.telegram.org/bots#how-are-bots-different-from-users): "Bots can't start conversations with users. A user must either add them to a group or send them a message first"; [Bot features](https://core.telegram.org/bots/features), deep linking). Botni yaratgan odam botning egasi bo'ladi ([BotAccessSettings](https://core.telegram.org/bots/api#botaccesssettings): "The bot's owner can always access it"), lekin hujjatlarning hech bir joyida egaga bot avtomatik yozish ruxsati berilishi aytilmagan. Shuning uchun oshpaz botini bir marta ochib Start bosmaguncha bot unga yoza oladi deb hisoblanmaydi. Istisno: `https://t.me/botinvite/<bot_username>` (Bot API 10.5) botning egasi boshqa odamlarni (10 tagacha) taklif qilishi uchun; oshpazning o'zi uchun emas, ishlatilmaydi.

- **Ruxsatni yozish.** `cook_bots.cook_chat_access` (boshida `false`) `true` bo'ladi, qachonki oshpazning o'z botida shaxsiy chatda: istalgan xabar (`/start` ham), `write_access_allowed`, callback tugma bosilsa, yoki `my_chat_member` (shaxsiy chat: Telegram uni faqat bot bloklanganda yoki blokdan chiqarilganda yuboradi, [Update](https://core.telegram.org/bots/api#update)) yangi holati `member`. `kicked` kelsa yoki yuborishda 403 chiqsa, `false` bo'ladi.
- **Oshpazni tanish.** Oshpaz = `cooks.owner_user_id`ning `users.telegram_user_id`si. Oshpaz botining webhook'i `from.Id` shu qiymatga teng, `from.IsBot` yolg'on va chat shaxsiy bo'lsagina oshpaz deb biladi. Boshqa odamning `/today` yoki `/summary`si e'tiborsiz qoladi (javob ham, oshpaz ma'lumoti ham yo'q, oddiy noma'lum buyruqdek). `/today` va `/summary` buyruqlari menyusi faqat oshpazning chatiga (`setMyCommands`, `BotCommandScopeChat`) qo'yiladi: `cook_chat_access` yoqilganda outbox qatori bilan (oshpaz tilini o'zgartirsa qayta). `cook_bot_setup_steps` qadami emas: oshpaz Start bosmaguncha u yiqilib, `profile_synced_at`ni to'sib qo'yardi.
- **Yo'nalish tanlash.** Barcha oshpaz xabarlari bitta yuboruvchi orqali (`CookMessenger`) ketadi, outbox'ga o'zgarish bilan bitta tranzaksiyada yoziladi. Bot `active`, `cook_chat_access = true` bo'lsa xabar oshpaz botiga yoziladi va qatorda zaxira (`outbox_messages.fallback_bot_id` = platforma boti) belgilanadi. Aks holda to'g'ridan-to'g'ri platforma botiga yoziladi.
- **Zaxira.** Oshpaz botidan yuborishda 403 (bloklagan yoki hali Start bosmagan), 400 `chat not found` (oshpaz botni hech ochmagan) yoki 401 (token yaroqsiz) kelsa: 403 va 400 da `cook_chat_access` o'chadi (401 da u o'zgarmaydi va bot holatini outbox o'zgartirmaydi: holatni mavjud mexanizmlar (token yangilash, webhook tekshiruvi) yuritadi; shuning uchun har xabar avval oshpaz botiga uriniladi va 401 olib platformaga ko'chadi, kunlik maslahat esa "Botingiz ishlamayapti" bo'ladi). Shu qatorning o'zi (yangisi emas, shuning uchun takror yuborilmaydi) platforma botiga ko'chiriladi, urinishlar nolga qaytadi va qator o'sha tranzaksiyada qayta navbatga turadi. Oshpaz botining shu chatdagi navbatida turgan qolgan zaxirali qatorlar (xulosaning keyingi qismlari, keyingi xabarlar) ham o'sha tranzaksiyada birga ko'chadi: aks holda ular platformaga to'g'ridan-to'g'ri yozilgan yangi xabardan yoki maslahatdan keyin ketib qolardi. Zaxirasiz qatorlar (oshpazning buyruqlar menyusi, oshpazga mijoz sifatida javoblar) ko'chmaydi. Mijozga ketadigan qatorlarda zaxira yo'q: mijoz botni bloklasa (403) yoki 400/401 olsa, bu oshpazga yetib bo'lmaydi degani emas, `cook_chat_access` tegilmaydi va xabar platforma botiga o'tmaydi. 5xx, javob kelmasi va 429 da odatdagi qayta urinish oshpaz botida qoladi; 10 urinishdan keyin (taxminan 8 daqiqa) qator yo'qolmaydi, platforma botiga ko'chadi (`cook_chat_access` o'zgarmaydi, maslahat "Botingiz ishlamayapti"). Egasiga "yuborilmadi" ogohlantirishi ko'chishda ketmaydi. Zaxira ham yakuniy xato bersa, oldingi qoida: `failure_alert` bo'lsa owner'ga xabar.
- **Maslahat.** Platforma botidan kelgan zaxira xabardan keyin alohida bir qatorli maslahat yuboriladi, "Botni ochish" tugmasi bilan (`t.me/<oshpaz_bot>?start=cook`): "Xabarlar endi botingizdan keladi. Botni oching va Start bosing." Bot ishlamasa (`token_revoked`): "Botingiz hozir ishlamayapti, yordam: ...". Maslahat kuniga ko'pi bilan bir marta (`cook_bots.cook_start_hint_at`), shovqin bo'lmasligi uchun. Bot umuman yo'q yoki uzilgan (`disabled`) bo'lsa, maslahat yo'q.
- **Tezlik.** Oshpaz xabarlari o'z botining navbatida va cheklovida ketadi (soniyasiga 25 tagacha); 429 da `retry_after` kutiladi, bir chatga xabarlar tartib bilan, update va outbox idempotentligi o'zgarmaydi. Deadline paytida hamma oshpazning xulosasi bitta platforma botini to'sib qo'ymaydi.
- **Mavjud oshpazlar.** Joriy botlarda `cook_chat_access = false`: Start bosmaguncha xabarlar platformada qoladi va maslahat bilan keladi. Egasi bir marta admin paneldagi "Xabarnoma" orqali oshpazlarga "Start bosing" deb yozadi (kod emas, qo'lda).

**Texnik qoidalar**

- Har bir bot o'z webhook manzili (`/tg/{botId}`) va alohida `secret_token`ga ega. `X-Telegram-Bot-Api-Secret-Token` sarlavhasi shu botning siri bilan tekshiriladi.
- Tokenlar `cook_bots` jadvalida AES-GCM bilan shifrlanadi, kalit environment o'zgaruvchisida turadi. Token panelda ham, loglarda ham ko'rinmaydi.
- `TelegramBotClient` har bir token uchun bir marta yaratiladi va keshda saqlanadi.
- Har bir bot uchun alohida yuborish navbati bor. Taxminiy cheklovlar har bir bot uchun: soniyasiga 25 tadan, bitta guruhga daqiqasiga 20 tadan kam. 429 kelsa, `retry_after` kutiladi.
- Har bir update (bot ID, `update_id`) juftligi bo'yicha faqat bir marta qayta ishlanadi. Update bandi handler'ning o'zgarishlari bilan bitta tranzaksiyada commit qilinadi: handler o'rtasida xato yoki jarayon o'lsa, Telegram qayta yuborgan update qaytadan ishlanadi.
- Telegram'ga yuboriladigan xabarlar va ogohlantirishlar (transactional outbox, `outbox_messages`) o'zgarish bilan bitta tranzaksiyada yoziladi; ularni alohida sender yuboradi va xato bo'lsa qayta urinadi. Bitta chatga xabarlar tartib bilan, turli chatlarga parallel ketadi: bir vaqtda 64 tagacha chaqiruv, bitta botdan 8 tagacha, shuning uchun bitta bot yoki chatning sekinligi boshqalarni to'xtatmaydi.
- Telegram javobi kutilayotganda bazaga ulanish band bo'lmaydi. Sender qatorni qisqa so'rov bilan 5 daqiqaga band qiladi, chaqiruvni ulanishsiz qiladi va natijani alohida tranzaksiyada yozadi (kamida bir marta yuborish: natijani yozishdan oldin jarayon o'lsa, xabar qayta ketadi). Webhook tranzaksiyasi ichida ham Telegram kutilmaydi: kerakli chaqiruv (yangi token olish) tranzaksiyadan oldin, javobi shart bo'lmagani (tugma bosilganiga javob) commit'dan keyin bajariladi.
- Telegram qabul qilmayotgan xabar (javob yo'q, 5xx, 429) yozilganidan 12 soat o'tguncha qayta uriniladi; keyingi xatoda voz kechiladi va owner'ga `owner.outbox_expired` ketadi. Boshqa 4xx (403, 400) yakuniy.
- Vaqti o'tsa keraksiz bo'ladigan xabarda `expires_at` bor: 30 daqiqalik holat va mijoz eslatmasi (menyu deadline'i), joylashuv so'rovi (10 daqiqa), kuryerning "yo'lda" xabari (2 soat). Muddati o'tgani yuborilmaydi va ogohlantirish bermaydi.
- Oshpazga ketadigan 4096 belgidan uzun matn (`/today`, `/summary`, 30 daqiqalik holat) satrlar bo'yicha bo'linib, bir nechta xabar bo'lib ketadi; tugmalar oxirgisida.
- Bir qatorli maydonlar (ism, buyurtma izohi, manzil va olib ketish joyi maydonlari) saqlanishda bir qatorga keltiriladi: satr tashlash va boshqaruv belgilari o'rniga bo'sh joy. Aks holda izoh orqali bot xabarida soxta qator yasash mumkin edi.
- Xatolar `bot_errors`ga bot ID bilan yoziladi va 90 kun saqlanadi.
- Matnlar ikki tilda (o'zbek lotin, rus), shablon sifatida bazada saqlanadi.
- **Til** (15-qadam qo'shimchasi, test serveri sinovidan): bot xabarlari foydalanuvchining `users.language`ida keladi, ikkala botda ham. Yozuv birinchi marta yaratilganda Telegram tilidan olinadi (`ru` bo'lsa, `ru-RU` kabi mintaqa bilan ham, rus, aks holda o'zbek); bazada yozuvi yo'q odamga Telegram tili ishlatiladi. Saqlangan til Telegram tilidan ustun turadi. Til uch joyda almashadi va hammasi shu bitta maydonni o'zgartiradi: `/language` (ikkala botda; yozuvi yo'q odam uchun yozuv tanlangan til bilan yaratiladi), Mini App profili (mijoz) va sozlamalari (oshpaz). Platforma botida bazada yozuvi yo'q odamning Telegram tili o'zbek ham, rus ham bo'lmasa, `/start` avval faqat "Tilni tanlang / Выберите язык" savolini til tugmalari bilan beradi; tanlangach, tasdiq va salomlashuv tanlangan tilda keladi (oshpaz qayerdan kelgani, `src_`, saqlanadi). Tilni bir marta tanlagan odam keyingi `/start`da qayta so'ralmaydi. Ro'yxatdan o'tish o'rtasida til almashsa, joriy savol yangi tilda qaytariladi. Buyruq yangi qo'shilsa, mavjud oshpaz botlarining buyruqlar menyusi bir marta qayta o'rnatiladi.
- **Ingliz tili** (18-qadam): uchinchi til `en`. Telegram tili `en` bo'lgan yangi odamga ham avtomatik o'zbekcha qo'yiladi (ko'p o'zbeklar Telegram'ni inglizcha ishlatadi; egasining qarori 2026-12-08). Ingliz tilini odamning o'zi tanlaydi: `/language` (uchta tugma), platforma `/start`dagi til savoli ("Tilni tanlang / Выберите язык / Choose a language", uchta tugma), Mini App profili va sozlamalari, kuryer sahifasidagi almashtirgich. Har umumiy shablonning `en` matni bor; oshpazning o'z shabloni yoki `en` matni topilmasa o'zbekchasi ishlatiladi. Inglizcha xabarlarda pul `72,000 UZS`. Bot tavsifi, qisqa tavsifi, buyruqlar menyusi va menyu tugmasi Telegram'ga faqat standart (o'zbek) va `ru` til kodi bilan o'rnatiladi: inglizcha Telegram'da ular o'zbekcha ko'rinadi (backlog: ingliz tilini tanlagan odamning chati uchun `BotCommandScopeChat` bilan inglizcha buyruqlar).

## Yetkazish shartlari va olib ketish (19-qadam)

Reja va to'liq checklist: `docs/superpowers/specs/2026-12-09-step-19-delivery-terms.md` (egasi 2026-12-09 da tasdiqlagan). Manzil bo'yicha narx va bonuslar (tekin yetkazish, sovg'a, chegirma chegaralari) **olib tashlandi**: oshpazning shartlari hamma manzilga bir xil.

- Oshpaz usuli (`delivery_terms.mode`): **bepul** / **bitta narx** (`fixed_fee`) / **masofaga qarab** (`base_fee + per_km_fee × km`, 100 so'mga yaxlitlanadi, o'rtasi yuqoriga; ixtiyoriy eng uzoq masofa `max_radius_km`) / **taksi narxida** (oshpaz taksi chaqiradi, mijoz haydovchiga o'zi to'laydi; taksi puli jami, to'lanmagan summa, chek va hisobotlarga kirmaydi).
- Bepullik sharti (istalgan biri yetarli): summa `free_from_subtotal`dan, porsiya `free_from_portions`dan (savat qatorlari `qty` yig'indisi, set = 1 qator) yoki `free_within_km` ichida. Taksida shart bajarilsa, mijoz uchun bepul (taksini oshpaz to'laydi).
- Masofa: oshxona nuqtasidan to'g'ri chiziq (haversine), 0,1 km ga yaxlitlanadi; oshxona nuqtasi faqat serverda (mijozga faqat `distanceKm`). Radius faqat masofa rejimida; undan uzoq manzilga buyurtma rad etiladi (`outside_radius`), savatda "Olib ketishni tanlash" taklif qilinadi.
- Narx **faqat serverda** hisoblanadi va buyurtmada qotadi (`orders.delivery_fee`, `delivery_km`, `fulfillment`, `customer_pays_driver`). Yopilishdan oldin manzil, tur, qatorlar yoki oshpaz qo'lda kiritgan narx o'zgarsa qayta hisoblanadi; faqat izoh yoki to'lov usuli o'zgarsa qotib turadi; yopilgandan keyin hech qachon. Oshpaz shartlarini o'zgartirsa eski buyurtmalar o'zgarmaydi. Mini App'dagi `quote()` faqat ko'rsatish uchun; ikkalasi `tests/fixtures/delivery-quote.json` vektorlari bilan tekshiriladi.
- Nuqtasiz manzil (oshpaz telefon mijozi uchun kiritgan) va masofa rejimi: oshpaz buyurtma formasida narxni qo'lda kiritadi (`delivery_point_required`) va qabul yopilguncha faqat shu narxning o'zini ham tuzata oladi. Boshqa usulda yoki nuqtasi bor manzilda kiritilgan narx hisobga olinmaydi.
- **Olib ketish** (oshpaz yoqsa, hamma mijozga): manzilsiz (`orders.address_id` null), narx 0; `address_snapshot`ga olib ketish joyi yoziladi (nom = olib ketish matni, mo'ljal, izoh, ixtiyoriy nuqta; oshxona nuqtasidan alohida, ommaviy). Olib ketish yoqilgan bo'lsa, mijoz onboarding'da manzilsiz o'tadi ("Olib ketaman"); o'chiq bo'lsa manzil majburiy. Oshpaz "Tayyor" desa mijozga bot xabari (`bot.order_ready_pickup`, bir marta), "Berildi" buyurtmani yetkazilgan qiladi; taksida ham "Berildi".
- Oshpaz ekranlari: "Yetkazish shartlari" (usul kartalari, maydonlar, xarita, bepullik shartlari, olib ketish, jonli "Mijoz shunday ko'radi" kartasi); buyurtma kartasida "Olib ketish" / "Yetkazish: taksi" belgilari; "Bugun"da "Olib ketish: N", "Taksi: N"; "Xulosa"da alohida "Olib ketish" bloki; "Hisobotlar"da olib ketish alohida qator. Kuryer havolasiga faqat yetkazish buyurtmalari kiradi.
- `bonus_rules`/`bonus_applications` bir release `legacy_bonus_*` nomi bilan saqlanadi (hech kim o'qimaydi), keyingi migratsiyada o'chiriladi. `orders.discount` tarix uchun qoladi, yangi buyurtmalarda 0.

## To'lov va to'lanmagan summa

Platforma pulni o'zi orqali o'tkazmaydi: pul doim to'g'ridan-to'g'ri oshpazga tushadi. Yopilganda buyurtmalar "qabul qilindi"dan "tayyorlanmoqda"ga o'tadi (7-qadam qarori); summalar buyurtma berilganda qotgan (19-qadam), yopish ularni o'zgartirmaydi.

**To'lov**

- MVP: mijoz naqd yoki karta o'tkazmasi bilan to'laydi, oshpaz buyurtmani "to'landi" deb belgilaydi (7-qadam, minimal shakl): bitta buyurtma (naqd yoki karta) yoki manzilning barcha to'lanmagan naqd buyurtmalari. Har bir buyurtma uchun bitta tranzaksiyada `payments` (confirmed), ledger'da `payment` (+total), buyurtma "to'landi" va `audit_log` (`actor_type = cook`). Faqat yopilgan menyudagi buyurtma belgilanadi (undan oldin ledger'da qarz yo'q); yagona istisno: karta cheki oshpaz tomonidan oldindan tasdiqlanishi ("Karta cheki", 1–2-bandlar). Ikki marta bosilsa, ikkinchi to'lov yaratilmaydi (buyurtma `FOR UPDATE`, ledger'da buyurtma bo'yicha unique indeks).
- Umumiy summa bilan to'lov (10-qadam, mijoz kartasida): bitta tranzaksiyada mijoz qulfi (advisory lock) olinadi, summa yopilgan, bekor qilinmagan buyurtmalarga eng eskisidan (menyu sanasi, keyin id) taqsimlanadi. Har buyurtma uchun ledger'da alohida `payment` yozuvi (`payment_id`, `order_id`), to'liq qoplangan buyurtma "to'landi", oxirgisi qisman qoplansa "to'lanmagan" bo'lib qoladi. Buyurtma qoldig'i = `total − Σ shu buyurtmaning payment va refund yozuvlari` (alohida ustun yo'q). Summa `min(ledger qarzi, Σ qoldiqlar)` dan katta bo'lsa rad etiladi (409 `payment_exceeds_debt`, `maxAmount` bilan), ortiqcha to'lov qabul qilinmaydi. `client_request_id` takrorni to'xtatadi (ikkinchi javob birinchisi bilan bir xil). Har to'lov `audit_log`ga yoziladi.
- 3-bosqich: Click va Payme to'lov havolasi oshpazning o'z merchant hisobiga ochiladi, webhook kelganda buyurtma avtomatik "to'landi" bo'ladi.

**Karta cheki (16-qadam)** (reja: `docs/superpowers/plans/2026-12-07-step-16-card-receipt.md`; qarorlarni egasi 2026-12-07 da tasdiqlagan)

Karta bilan to'lagan mijoz o'tkazma chekining rasmini yuboradi, oshpaz uni ko'rib to'lovni tasdiqlaydi. Platforma pulni o'zi o'tkazmaydi, kartani va chekning haqiqiyligini tekshirmaydi, chekdagi summani o'qimaydi: hammasini oshpaz ko'z bilan baholaydi.

- **Oshpazning kartasi.** Bitta karta: `cooks.payment_details` = `{"card_number", "card_holder", "card_bank"}` (`card_bank` yangi, ixtiyoriy, ≤ 32 belgi). Saqlashda raqam 16 raqam bo'lishi (bo'shliqlar olib tashlanadi, Mini App 4-4-4-4 ko'rsatadi) va Luhn tekshiruvidan o'tishi shart (aks holda 400 `card_invalid`); raqam o'zgarmagan bo'lsa Luhn qayta tekshirilmaydi (eski saqlangan qiymat saqlashni to'smasin). Egasi va bank faqat raqam bilan birga saqlanadi. Mijozga karta to'liq ko'rinadi (aks holda u o'tkaza olmaydi; "Qarzni to'lash" ekrani ham shunday).
- **Chek = urinish.** `payment_receipts`da har yuklash alohida qator (urinishlar tarixi saqlanadi). Holatlar: `pending` (oshpaz ko'rishini kutyapti), `confirmed`, `rejected`. Buyurtmada bir vaqtda ko'pi bilan bitta `pending` yoki `confirmed` bo'ladi (qisman unique indeks); `rejected` qatorlari qoladi. Yuklash sharti: mijozning o'z buyurtmasi, `payment_method = card`, bekor qilinmagan, `pending`/`confirmed` chek yo'q va buyurtmada 5 tadan kam urinish (409 `receipt_attempts_exceeded`). Menyu ochiq, yopilgan yoki yetkazilgan bo'lsa ham mumkin (mijoz keyin to'lashi mumkin). Chek ixtiyoriy: buyurtma chek siz ham beriladi. "Mijoz ko'rinishi" (preview) sessiyasi 403 `cook_preview`. Telegram'siz (telefon) mijoz Mini App'ga kirmaydi: oshpaz uning uchun "To'landi: karta"ni qo'lda bosadi.
- **Rasm.** `POST /api/customer/orders/{id}/receipts` (`multipart/form-data`: `file`, `clientRequestId` UUID; takroriy so'rov o'sha chekni qaytaradi, parallel ham). Kirish: 10 MB gacha, JPEG, PNG yoki WebP, piksel chegaralari "Texnik talablar" → "Rasmlar" kabi. Mini App rasmni yuborishdan oldin telefonning o'zida kichraytiradi (`shrinkPhoto`): brauzer dekodlay olgan rasm eng uzun tomoni 1600 px JPEG (sifat 0.9) bo'lib ketadi, EXIF orientation qo'llanadi va EXIF/GPS telefondan chiqmaydi; kichik rasm JPEG'da kattalashsa o'zi yuboriladi, dekodlab bo'lmasa (yoki `createImageBitmap` yo'q bo'lsa) asl fayl. 10 MB tekshiruvi kichraytirilgandan keyin: 12 MB kamera rasmi ham o'tadi. Server baribir qayta kodlaydi va o'z chegaralarini tekshiradi (mijozga ishonilmaydi). So'rov tanasi xotirada ushlanadi (11 MB gacha; ASP.NET Core 64 KB dan kattasini vaqtincha faylga yozardi, ochiq rasm serverning diskiga tushmasin). Qayta kodlanadi: EXIF orientation piksellarga qo'llanadi, EXIF/GPS, XMP, IPTC, ICC to'liq o'chiriladi, eng uzun tomoni 1600 px (chekdagi matn o'qilishi uchun; taom rasmidagi 800 px yetmaydi) WebP. Saqlash: qayta kodlangan rasm serverda AES-256-GCM bilan shifrlanadi (har fayl uchun yangi tasodifiy nonce; obyekt kaliti autentifikatsiya qilinadigan qo'shimcha ma'lumot, shuning uchun bitta obyektni boshqasining o'rniga qo'yib bo'lmaydi; obyekt boshida kalit versiyasi turadi, kalitni almashtirganda eski cheklar oldingi kalit bilan ochiladi) va Cloudflare R2'ning alohida yopiq bucket'iga (`R2_RECEIPTS_BUCKET`, taom rasmlari bucket'idan boshqa, ommaviy domeni yo'q) yuklanadi; bazada faqat obyekt kaliti, kalit versiyasi va hajmi. Kalit va bucket sozlanmagan bo'lsa yoki R2 xato bersa, yuklash va o'qish 503 `receipts_unavailable`. Cheklar R2'si bir urinishga 20 soniya va bitta qayta urinish bilan chegaralangan (Cloudflare'ning 100 soniyalik chegarasidan ancha past), Mini App yuklashni 90 soniyada to'xtatib "qayta urinish"ni beradi (o'sha `clientRequestId` bilan). R2 xatosi logga bucket turi (`receipts`), amal va S3 kodi bilan yoziladi; ochilmagan chek (kalit yo'qolgan yoki obyekt o'zgargan) Error darajasida, faqat chek va kalit id bilan. Rasmning ommaviy havolasi yo'q, R2'ga to'g'ridan-to'g'ri havola ham berilmaydi: API obyektni o'qiydi, ochadi va faqat faqat `GET /api/customer/orders/{id}/receipts/{receiptId}/image` (mijoz) va `GET /api/cook/orders/{id}/receipts/{receiptId}/image` (oshpaz) orqali, JWT bilan beradi; `Cache-Control: private, no-store`, `X-Content-Type-Options: nosniff`. Boshqa oshpaz yoki boshqa mijozning cheki — 404 (mavjudligi ham bildirilmaydi).
- **1. Tasdiqlash menyu yopilishidan oldin.** Oshpaz `POST /api/cook/orders/{id}/receipts/{receiptId}/confirm` (Mini App'da ikki bosqichli tasdiq): chek `confirmed`, buyurtma `paid_status = paid`, `confirmed_amount` = buyurtmaning shu paytdagi jami summasi (qisman qabul yo'q). `payments` va `ledger_entries`ga hech narsa yozilmaydi: qarz yozuvi baribir faqat yopilganda yoziladi. Mijoz bu buyurtmani tahrirlay yoki bekor qila olmaydi (409 `receipt_confirmed`); oshpaz o'z yo'li bilan tahrirlay va bekor qila oladi.
- **2. Yopilganda.** `MenuCloser` shu tranzaksiyada `order_charge`dan keyin tasdiqlangan chekli har bir bekor qilinmagan, summasi > 0 buyurtma uchun `payments` (method `card`, `confirmed`, `created_by` = tasdiqlagan oshpaz) va ledger `payment` yozadi: mijoz o'tkazgan `confirmed_amount`; `payment_receipts.payment_id` qo'yiladi. `confirmed_amount > total` (oshpaz tasdiqdan keyin buyurtmani kamaytirgan) bo'lsa, ortig'iga shu tranzaksiyada `refund` (manfiy) yoziladi: qarz 0 bo'ladi, mijoz krediti paydo bo'lmaydi, ortig'ini oshpaz qo'lda qaytaradi (mavjud qoida). `total > confirmed_amount` bo'lsa buyurtma yana "to'lanmagan" bo'ladi va farq qarz bo'lib qoladi. Menyu bir marta yopiladi, shuning uchun to'lov ham bir marta yoziladi.
- **3. Tasdiqlash yopilgandan keyin.** Shu `confirm` bitta tranzaksiyada mavjud `OrderPayments` mantig'ini (karta) bajaradi: `payments` + ledger `payment` (buyurtma qoldig'iga, 10-qadamdagi qisman to'lov hisobga olinadi), buyurtma `paid`, `payment_id`, `audit_log`, `payment_marked` event. U "To'landi: karta" o'rnini bosadi, lekin qo'lda tugma qoladi (chek yuborilmagan, masalan telefonda aytilgan to'lov uchun).
- **4. Takror to'lov bo'lmaydi.** Buyurtma allaqachon `paid` bo'lsa (oshpaz avval qo'lda "To'landi: karta" bosgan yoki chekni ikki marta tasdiqlagan), chek `confirmed` bo'ladi, yangi `payments` yozilmaydi (`payment_id` bo'sh qoladi); ikkinchi tasdiqlash 200 va o'sha natija. Teskari tartib ham: tasdiqdan keyin qo'lda tugma buyurtmani o'tkazib yuboradi (mavjud qoida). Qulf tartibi: `CustomerLock` → menyu `FOR SHARE` → buyurtma `FOR UPDATE` → chek `FOR UPDATE`; parallel `confirm` va qo'lda tugma bitta `payments` qatori yaratadi.
- **5. Rad etish.** `POST .../reject` (`reason` ixtiyoriy, ≤ 200 belgi, oddiy matn): faqat `pending` chek; `confirmed` rad etilmaydi (409 `receipt_confirmed`; qo'lda "To'landi" kabi qaytarish yo'q, shuning uchun tasdiq ikki bosqichli). Rad etilgach mijoz qayta yuboradi; eski urinishlar tarixda ko'rinadi (oshpaz uchun ham, mijoz uchun ham).
- **Chekdan keyin buyurtma o'zgarsa.** Tizim rad etgan chek (`decided_by` bo'sh) API'da `rejectedBySystem` bilan keladi: mijoz va oshpaz "oshpaz rad etdi" emas, "buyurtma bekor qilingani yoki to'lov usuli o'zgargani uchun ko'rib chiqilmadi" matnini ko'radi (2026-12-08). Kutilayotgan (`pending`) chekli buyurtmani mijoz deadline'gacha tahrirlashi mumkin: chek `pending` qoladi, oshpaz ekranida "Summa o'zgargan: 72 000 → 80 000" ogohlantirishi turadi (`amount_at_upload` va joriy summa), tasdiq esa har doim joriy summaga. Mijoz `pending` chekli buyurtmani bekor qilsa yoki to'lov usulini kartadan boshqasiga o'zgartirsa (yopilgandan keyin oshpaz o'zgartirganda ham), chek o'zi `rejected` bo'ladi (sababsiz, xabarsiz): naqd buyurtmani chek orqali "karta bilan" to'langan qilib bo'lmaydi. Tasdiqlangan, hali ledger'ga yozilmagan chekli buyurtmani oshpaz bekor qilsa: ledger'ga hech narsa yozilmaydi (to'lov hech qachon yozilmagan), lekin oshpazga bekor qilishdan oldin "X so'm mijozga qaytariladi" tasdig'i ko'rsatiladi (buyurtma javobidagi `receiptPaid`) va mijozga mavjud `bot.order_refunded` qatori bilan xabar ketadi, `audit_log`da summa saqlanadi. Yopilgandan keyin hamma narsa mavjud qoida bilan: bekor qilish va kamaytirish `refund` yozadi, oshganda buyurtma "to'lanmagan" bo'ladi. Menyu bekor qilinsa (`cancelled`) buyurtmalari bekor qilingan hisoblanadi: yuqoridagi qoida.
- **Oshpaz kartasi chek yuborilgandan keyin o'zgarsa.** Chek qatori yuborilgan paytdagi kartaning oxirgi 4 raqamini va egasini saqlaydi (`card_last4`, `card_holder`): mijoz kutilayotgan chek yonida shu kartani ko'radi, oshpaz ekranida karta o'zgargani ogohlantiriladi ("Chek eski karta •••• 1234 uchun"). Chek o'zi avtomatik rad etilmaydi: qarorni oshpaz qiladi. Chek yuklanmagan buyurtmada mijoz har doim joriy kartani ko'radi; kutilayotgan chek bor buyurtmada joriy karta bloki o'rniga "Chek shu kartaga o'tkazma uchun yuborilgan: •••• 1234" turadi.
- **Maxfiylik va saqlash muddati.** Chek rasmi shaxsiy moliyaviy ma'lumot: faqat shu oshpaz va shu mijoz ko'radi (`cook_id` global filtri + mijoz uchun `CustomerFilter`; izolyatsiya meta testlari). R2'da faqat shifrlangan holda turadi ("Ma'lumotlar qayerda saqlanadi"dagi yagona istisno); ochiq rasm logga, Sentry'ga, `audit_log`ga va javob keshiga tushmaydi. Owner va support (oshpaz nomidan kirish, faqat ko'rish ham) rasmni ko'rmaydi: `GET .../image` impersonation tokenida 403 `impersonation_not_allowed`; admin API chek rasmini qaytarmaydi. Oshpaz nomidan kirgan support oshpazning karta raqamini faqat niqoblangan ko'radi (`8600 **** **** 0007`: Sozlamalar va chek ekrani; owner to'liq, 2026-12-08). `PurgeExpiredReceipts` job'i yuklangandan 90 kun o'tgan cheklarni o'chiradi: qator bazadan o'chadi, R2 obyekti esa `receipt_deletions` navbati orqali (outbox kabi: bir xil tranzaksiyada navbatga yoziladi, keyin o'chiriladi, xatoda oshib boruvchi kutish bilan qayta uriniladi; R2'da obyekt allaqachon yo'q bo'lsa ham muvaffaqiyat). To'lov (`payments`, ledger) qoladi. Mijoz ma'lumoti o'chirilsa (anonimlashtirish), uning cheklari shu yo'l bilan darhol o'chiriladi (`ReceiptRetention.ForgetCustomerAsync`; anonimlashtirish oqimining o'zi hali yo'q, u qurilganda shu metodni chaqiradi). Yuklashda R2'ga yozilgan, lekin bazaga tushmagan obyekt (parallel takror, xato) ham shu navbatga qo'yiladi. Saqlash xato bersa, avval alohida ulanishda chek qatori bor-yo'qligi tekshiriladi: commit o'tib, javobi yetib kelmagan bo'lishi mumkin; qatori bor obyekt navbatga qo'yilmaydi va navbatdan ham o'chirilmaydi. Cheklar R2'da turgani uchun NightlyBackup'ga kirmaydi: dump'da faqat `payment_receipts` qatorlari (obyekt kaliti, holat, summalar) bo'ladi. Shifrlash kaliti yo'qolsa cheklar ochilmaydi: egasi kalitning nusxasini serverdan tashqarida (oflayn) saqlaydi.
- **Xabarlar** (outbox, o'zgarish bilan bitta tranzaksiyada; matnlar `message_templates`da, uz va ru). Oshpazga o'z botidan (`CookMessenger`; bot ochilmagan yoki ishlamasa platforma + kuniga bir maslahat), chek kelganda: `cook.receipt_uploaded` ("Aziz: #1842 buyurtma uchun to'lov cheki keldi: 72 000 so'm. Mini App → Buyurtmalar"); har bir yuklash bitta xabar, tezlik va 429 outbox qoidasi bilan (`retry_after` kutiladi), oshpazning Telegram'i yo'q bo'lsa xabar ketmaydi. Mijozga oshpaz botidan, faqat `can_message` bo'lsa: `bot.receipt_confirmed` ("{cook}: to'lovingiz qabul qilindi: {amount} so'm. Rahmat!") va `bot.receipt_rejected` ("{cook} chekingizni qabul qilmadi. Mini App'da to'g'ri chekni qayta yuboring." + sabab bo'lsa `bot.receipt_reason` qatori). Sabab oshpazning erkin matni: Telegram'ga `parse_mode`siz, oddiy matn bo'lib ketadi. Takroriy tasdiq yoki rad (ikkinchi bosish) ikkinchi xabar bermaydi: xabar faqat holat o'tishida yoziladi. Qayta yuklash oshpazga yangi xabar beradi. Tasdiq va rad etish `audit_log`ga (`receipt.confirm`, `receipt.reject`; oldingi va keyingi holat, summa) yoziladi; analitika event'lari: `receipt_uploaded`, `receipt_confirmed`, `receipt_rejected`.
- **Chegaralar.** Yuklash `RateLimits.Receipts` (bir foydalanuvchidan daqiqasiga 10 tagacha). Hisobot formulalari o'zgarmaydi: tushum faqat ledger `payment` yozilgan kunda hisoblanadi (oldindan tasdiqlangan chek uchun — menyu yopilgan kuni). Qarz to'lovi ("Qarzni to'lash") uchun chek, Click/Payme, chek summasini avtomatik o'qish va ikkinchi karta bu qadamda yo'q.

**To'lanmagan summa (balans)**

Nasiya (qarzga sotish) yo'q (egasi qarori, 2026-12-07: "hech kim qarzga ishlamaydi"): to'lov usuli faqat naqd yoki karta, nasiya limiti, haftalik qarz eslatmasi (DebtReminders) va hisob-kitob xabari olib tashlandi (`RemoveCredit` migratsiyasi: eski `credit` buyurtmalar `cash` bo'ldi). Daftar qoladi: u endi faqat hali to'lanmagan pulni (naqd pul hali olinmagan, karta o'tkazmasi tasdiqlanmagan) va qaytarilgan pulni hisoblaydi. Foydalanuvchiga ko'rinadigan matnlarda "qarz" so'zi yo'q, "to'lanmagan" ishlatiladi; ichki nomlar (`CustomerDebt`, `/debt`, `payment_exceeds_debt`) o'zgarmagan.

- Har bir oshpaz va mijoz juftligi uchun yozuvlar daftari (`ledger_entries`) yuritiladi: yopilgan menyudagi buyurtma — to'lanishi kerak, to'lov — kirim. Balans shu yozuvlar yig'indisi. Buyurtma yozuvi menyu yopilganda (CloseDeadlines) barcha to'lov usullari uchun yoziladi: naqd buyurtma ham oshpaz "to'landi" deguncha to'lanmagan bo'lib turadi (7-qadam qarori). Kech buyurtma yozuvi u qo'shilganda yoziladi.
- Buyurtma yozuvi manfiy, to'lov musbat summa bilan yoziladi. 0 so'mlik buyurtma uchun ledger yozuvi umuman yaratilmaydi.
- To'lov belgilanganda buyurtmalar eng eskisidan boshlab "to'landi" bo'ladi (umumiy summa bilan to'lov; "To'lov" bandi). Buyurtma bo'yicha "To'landi" (7-qadam) faqat qolgan qoldiqni yozadi.
- Oshpaz ro'yxati, mijoz kartasi va hisobot bitta formuladan (`CustomerDebt`): `max(0, −ledger)`. Mijozning o'z "To'lanmagan" summasi shu formuladan kuryer olgan, oshpaz hali tasdiqlamagan naqdni (`payments` pending) ayiradi (`CustomerDebt.ForCustomerAsync`, egasi 2026-12-08; "Kuryer" → "Naqd"). Mijoz krediti yo'q (egasi qarori, 2026-12-05): ledger hech qachon musbat bo'lmaydi va buyurtmaga to'langan summa uning summasidan oshmaydi. Yopilgan menyudagi to'langan buyurtma bekor qilinsa yoki to'langanidan kamaytirilsa, ortig'i shu tranzaksiyada `refund` yozuvi (manfiy, buyurtmaga bog'langan) bilan mijozga qaytariladi. Oshpaz buni oldindan ko'radi ("X so'm mijozga qaytariladi" tasdig'i), mijoz xabarida qaytarilgan summa yoziladi. Pulni qo'lda qaytarish oshpazning ishi; tizim faqat yozib qo'yadi. Takroriy bekor qilish yoki tahrir ikkinchi refund yozmaydi (holat qulf ostida qayta hisoblanadi). 12-qadam hisobotlari tushumdan refund'larni ayiradi.

**Oshpazlarning huquqiy maqomi.** 2026-yildan qandolat mahsulotlari hamda salat va gazak tayyorlash o'zini o'zi band qilganlar ro'yxatidan chiqarilgan ([spot.uz](https://www.spot.uz/oz/2025/03/26/self-employment/)). Soliq qo'mitasi bunday holda faoliyat turini almashtirish yoki YaTT sifatida ro'yxatdan o'tishni tavsiya qiladi ([soliq.uz](https://gov.uz/oz/soliq/news/view/112855)). Click/Payme merchant odatda rasmiy maqomni talab qiladi, shuning uchun 3-bosqichdagi to'lov integratsiyasi YaTT bo'lgan oshpazlar uchun bo'ladi.

## Super-admin panel

Panel kompyuter uchun alohida veb-ilova (`/web/admin`). U uchta savolga javob beradi: oshpazlar ishlatyaptimi, kim to'layapti va nima buzildi.

8-qadamda: dashboard, oshpazlar ro'yxati, oshpaz kartasining "Umumiy" va "Faollik" tablari, Hangfire dashboard'i (owner). Qolgani 11-qadamda (billing) va 14-qadamda (quyida belgilangan). Support hamma narsani ko'radi (telefonlar qisman), o'zgartirishlar faqat owner'da va har biri `audit_log`ga oldingi va keyingi qiymati bilan yoziladi. Panel tili brauzer tilidan: brauzer ruscha bo'lsa ruscha, aks holda o'zbekcha. 18-qadamdan: panel sarlavhasida uz / ru / en almashtirgichi, tanlov brauzerda (`localStorage`) saqlanadi va brauzer tilidan ustun; inglizcha brauzer o'zi inglizcha qilmaydi. Shablonlar sahifasida uchinchi `en` tanlovi.

1. **Dashboard**
   - KPI kartalari: faol oshpazlar (bugun va 7 kunda), bugungi buyurtmalar, bugungi GMV, MRR, sinovdagilar, muddati o'tgan to'lovlar
   - Grafik: 30 kunlik buyurtmalar va faol oshpazlar
   - "E'tibor talab qiladi" ro'yxati: 2+ ish kuni menyu chiqarmaganlar, sinovi 3 kun ichida tugaydiganlar, to'lovi kechikkanlar, bot guruhdan chiqarilganlar (oxirgi 7 kun), 24 soatda 5+ xato bo'lganlar
   - Raqamlar `v_cook_daily_stats`dan (5 daqiqada yangilanadi), "Metrikalar ta'riflari" formulalari bilan; "muddati o'tgan to'lov" — `due_at`i o'tgan `pending` hisob-faktura (hisob-fakturalar 11-qadamda yaratiladi)
2. **Oshpazlar ro'yxati**
   - Ustunlar: ism, telefon, tuman, holat, tarif, sinov tugashi, 7 kunlik buyurtmalar, oxirgi faollik, ketma-ket faol kunlar, platformaga qarz
   - Filtr (holat, tarif, faollik: haftalik faol, ketib qolish xavfi, faol emas; manba), qidiruv (ism, telefon; support telefon bo'yicha qidira olmaydi, aks holda yashirin raqamlarni topib olardi), saralash, CSV eksport (`audit_log`ga yoziladi; support uchun telefonlar qisman)
   - "Oshpaz taklif qilish": bir martalik taklif havolasini yaratadi; ishlatilmagan taklifni Sozlamalardagi "Faol takliflar"da bekor qilish mumkin (15-qadam)
   - "Oshpaz yaratish" va "Oshpazga topshirish" (oshpazni oldindan sozlab topshirish, `docs/superpowers/specs/2026-12-10-cook-handover.md`): owner egasiz va botsiz oshpaz yaratadi, "Oshpaz nomidan kirish → O'zgartirish bilan" orqali tayyorlaydi, keyin oshpaz kartasidagi "Topshirish" kartasidan bir martalik `h_` havola beradi (7 kun, bir oshpazga bitta ochiq havola, yangisi eskisini bekor qiladi, havola faqat yaratilganda bir marta ko'rinadi; ixtiyoriy "Oshpaz telefoni": berilsa, faqat shu raqam egasi qabul qiladi). Oshpaz platforma botida Start bosib o'z telefon kontaktini yuboradi va egasi bo'ladi: sinov shu paytda sozlamadagi kun bilan boshlanadi, "Botimni yaratish" tugmasi faqat unga beriladi, owner'larga "Oshpaz topshirib olindi" xabari boradi. Boshqa oshpazi bor odam rad etiladi, havola ochiq qoladi. Bot yaratish so'rovi hech qachon owner'larga yozilmaydi (oddiy ro'yxatdan o'tishda ham): owner yaratgan bot owner akkauntida qolardi
   - "Egasini bo'shatish" (owner, sabab majburiy): oshpaz egasidan ajratiladi, eski egasining telefoni va to'lov kartasi o'chiriladi (mijozlar unga pul o'tkazmasin; yangi egasi o'zinikini kiritadi), ochiq kuryer havolalari bekor qilinadi; bot, guruhlar, mijozlar, buyurtmalar, menyular, holat va sinov qoladi; eski egasi oshpaz panelidan darhol chiqadi (har so'rovda egalik tekshiriladi) va bot unga oshpaz xabarlarini yubormaydi. Keyin oshpaz oddiy topshirish havolasi bilan yangi egaga beriladi; boti bor bo'lsa, yangi egasi o'sha botda Start bosadi. Telegram'da botning o'z egasi (BotFather) o'zgarmaydi. Topshirilgan oshpazning hisob-fakturasi yangi egasi olgan kundan (Toshkent) boshlab hisoblanadi: shu kundan oldingi menyular (admin tayyorlagani, eski egasi davri) unga yozilmaydi, oy shu kundan oldin tugagan bo'lsa hisob-faktura yo'q
3. **Oshpaz kartasi** (tablar)
   - Umumiy: profil, holatni o'zgartirish, sinovni uzaytirish, tarif, manba (OLX, tanish), ichki izohlar
   - Faollik: 30 kunlik grafik, menyular, o'rtacha chek, unikal mijozlar, eng ko'p sotilgan taomlar
   - Bot va guruhlar: oshpaz boti (username, webhook holati, tokenni yangilash, ishlamay qolgan botni uzish), ulangan guruhlar, oxirgi post, a'zolar soni (14-qadam)
   - Manzillar: har bir umumiy manzilning buyurtmalari; shaxsiy manzillar faqat soni bilan (14-qadam; bonus ustunlari 19-qadamda olib tashlandi)
   - Billing (11-qadam), Xatolar, Audit (14-qadam)
   - Tugmalar: "Oshpaz nomidan kirish", "Bloklash", "Telegram'da yozish" (14-qadam)
   - "Umumiy"da holat `suspended` qilinsa, oshpazning rejalashtirilgan menyulari qoralamaga qaytadi va yangi menyu e'lon qilinmaydi (409 `cook_suspended`) (8-qadam)
4. **Buyurtmalar**: barcha buyurtmalar jadvali (sana, oshpaz, manzil turi va umumiy manzil nomi, mijoz, summa, holat, to'lov), filtrlar bilan. Shaxsiy manzil matni ko'rsatilmaydi. Faqat ko'rish uchun. (14-qadam)
5. **Billing** (11-qadam)
   - Tariflar: nom, oylik narx, buyurtma boshiga narx, sinov kunlari
   - Har oy 1-sanasida hisob-faktura avtomatik yaratiladi
   - Hisob-fakturalar ro'yxati, "to'landi" belgisi (naqd, karta, Click, Payme), eslatma yuborish; ilova orqali to'langanda (19c-qadam) usul (Click, Payme, Uzum, Alif, Paylov, UzQR) o'zi yoziladi
   - Daromad hisoboti: oy bo'yicha tushum, kutilayotgan summa, qarzdorlik
   - **11-qadam qarorlari** (egasi 2026-12-05 da tasdiqlagan): hisob-faktura o'tgan Toshkent kalendar oyi uchun; summa = oylik narx + buyurtma narxi × oydagi buyurtmalar (bekor qilinmagan, menyu ochiq/yopilgan/yetkazilgan, menyu sanasi bo'yicha), yaratilganda tarkibi bilan qotiriladi, 0 so'm bo'lsa yaratilmaydi; sinov qisman tushgan oy bepul; tarifsiz oshpazga hisob-faktura yo'q (egasiga oyiga bir xabar); to'lov muddati — yaratilgandan `settings.invoice_due_days` kun (standart 7, 1–60); "to'landi" faqat to'liq summa, qisman to'lov va kredit yo'q, qo'lda hisob-faktura yaratish yo'q, xato hisob-faktura sabab bilan bekor qilinadi (o'sha oy kechiriladi); qo'lda eslatma — hisob-faktura va kun uchun bitta; platforma kartasi va to'lov muddati "Billing → To'lov rekvizitlari"da (`settings.platform_payment_details`, faqat owner, auditda niqoblangan; karta yo'q bo'lsa xabarda support aloqasi); tarif chegaralari: oylik ≤ 10 000 000, buyurtma ≤ 100 000, sinov 0–90 kun; tarif o'chirilmaydi, faolsizlantiriladi; narxlar kodda yo'q, egasi kiritadi. Tushum — `paid_at` Toshkent oyi bo'yicha; kutilayotgan — muddati o'tmagan `pending`; qarzdorlik — muddati o'tgan `pending` (Dashboard'dagi "muddati o'tgan to'lov" bilan bitta ta'rif). Oshpaz billingni faqat platforma boti xabarlaridan oladi (Mini App'da ekran yo'q).
   - **19c-qadam qarorlari** (egasi 2026-12-18 da tasdiqlagan; dizayn `docs/superpowers/specs/2026-12-18-wlcm-invoice-payment-design.md`): oshpaz oylik hisob-fakturani to'lov ilovasi orqali to'lay oladi (WLCM). Yoqilgan ilovalar `Wlcm:Providers`da (standart `click,payme`); Uzum, Alif va Paylov production'da har biri bitta haqiqiy to'lovdan keyin qo'shiladi, UzQR standartda yo'q.
     - Faqat havola orqali: karta bog'lash va avtomatik yechish yo'q, karta ma'lumoti Preppa'ga hech qachon kelmaydi. Kartaga o'tkazish va owner'ning "To'landi" tugmasi avvalgidek qoladi.
     - Har billing xabarida (hisob-faktura, eslatma, muddati o'tdi, `past_due`) yoqilgan har ilova uchun URL tugma (qatorda ikkita, nomi tarjima qilinmaydi) va karta qismidan keyin `bot.invoice.apps` qatori. `bot.invoice_paid`da tugma yo'q.
     - Tugma `{Telegram:WebhookBaseUrl}/pay/{ref}/{ilova}`ni ochadi: `ref` = `<invoiceId>_<16 hex>` (HMAC-SHA256, kalit JWT kalitidan HKDF `preppa/invoice-pay/v1`), muddatsiz, faqat shu hisob-fakturani to'laydi va summa bilan davrni ko'rsatadi. `/pay` anonim, hisob-faktura bo'yicha daqiqasiga 20 so'rov (`Wlcm:PayPermitsPerMinute`); xato va holat sahifalari oshpaz tilida.
     - Bitta hisob-fakturaga bitta jonli WLCM buyurtmasi (`invoice_payment_orders`), birinchi bosishda yaratiladi; hamma ilova shu buyurtmaning havolasini oladi, havola har bosishda yangidan olinadi. Buyurtma tavsifi shaxsiy ma'lumotsiz (`Preppa obunasi <davr>`), qaytish `https://t.me/<platforma boti>`.
     - WLCM chaqiruvi tranzaksiya ichida emas. To'lov faqat qayta so'ralgan holat bilan yoziladi (webhook imzosi, keyin `GetStatusAsync`): `state = 2`, bekor qilinmagan va summa aynan teng. Yozuv "To'landi" bilan bitta yadro (cook `FOR UPDATE`, compare-and-set, holat tiklanishi, `bot.invoice_paid`), audit `invoice.paid_online` (`system`).
     - Qo'llab bo'lmaydigan pul (hisob-faktura allaqachon to'langan yoki bekor qilingan, summa mos emas, shu buyurtmaga ikkinchi to'lov): hisob-faktura o'zgarmaydi, owner'larga `owner.wlcm_payment_unapplied` bir marta (sababi va qo'lda yopilgan bo'lsa usuli bilan); pulni owner WLCM kabinetidan qaytaradi. To'langandan keyin qaytarilsa `owner.wlcm_refunded`, hisob-faktura avtomatik qayta ochilmaydi.
     - Webhook majburiy emas: `wlcm-reconcile` har 10 daqiqada ochiq buyurtmalarni tekshiradi. Kalitlarsiz yoki `Telegram:WebhookBaseUrl` bo'sh bo'lsa tugma, `/pay`, webhook va job yo'q, billing avvalgidek.
6. **Texnik monitoring**: bot xatolari jadvali, webhook holati (`getWebhookInfo`: kutayotgan update'lar, oxirgi xato), xabarlar navbati (kutayotganlari soni va eng eskisi, oxirgi 24 soatda voz kechilganlari; eng eskisi 15 daqiqadan oshsa ogohlantirish rangida), Hangfire job'lari holati (14-qadam) va dashboard'iga havola (8-qadam; dashboard faqat owner'ga ochiq: `/api/admin/hangfire`, `POST /api/admin/hangfire-session` beradigan 15 daqiqalik HttpOnly cookie bilan — Secure, SameSite=Strict, faqat shu yo'l uchun; bearer token sifatida qabul qilinmaydi).
7. **Xabarnoma**: oshpazlarga xabar (auditoriya: hamma, faol, sinovdagi, qarzdor), avval o'zingizga test yuborish, natija: yuborildi va xato soni. (14-qadam)
8. **Sozlamalar**: admin foydalanuvchilar (owner, support), standart sinov muddati (14 kun), to'lov muddati, kechki hisobot vaqti, matn shablonlari ("Standartga qaytarish" bilan, 15-qadam), ish kunlari, faol takliflar va ularni bekor qilish (15-qadam). (14-qadam; kechki hisobot vaqti hozir `settings.nightly_report_time`da, `"HH:mm"`, standart 21:00)
9. **Audit log**: kim, qachon, nimani o'zgartirdi; filtr bilan. (14-qadam)

**14-qadam qarorlari** (egasi 2026-12-05 da 17 qarorni "hammasi tavsiya bo'yicha" tasdiqlagan; amalga oshirishda qabul qilingan aniqlashlar pastda alohida):

1. **Oshpaz nomidan kirish** — haqiqiy Mini App oshpaz rejimi brauzerning yangi tabida (mexanizm: "Rollar, kirish va xavfsizlik" → "Oshpaz nomidan kirish"). Admin panelda oshpaz ko'rinishi alohida qayta yozilmagan.
2. **"Owner alohida tasdiqlaydi"** = rejim kirishda tanlanadi. Support uchun faqat "Faqat ko'rish"; owner "O'zgartirish bilan"ni tanlasa, ogohlantirish va belgi bilan alohida tasdiq so'raladi. Support so'rov yuborib owner tasdiqlaydigan ikki kishilik oqim yo'q.
3. **O'zgartirish rejimida ham taqiqlangan amallar** (403 `impersonation_not_allowed`): joylashuv so'rovi, "Mijoz ko'rinishi", oshpazning guruh havolasini olish va almashtirish, mijozning shaxsiy manzilini yaratish, tahrirlash va faolsizlantirish. Kuryer havolasini yaratish ("O'zim yetkazaman" ham) va bekor qilish ham shu ro'yxatda (13-qadam bilan integratsiyada qo'shildi: havola tokeni shaxsiy manzil va telefonlarni ochadi; kuryer ekrani va naqdni tasdiqlash qoladi, havola manzili berilmaydi). Qolgan hamma yozuv ruxsat, har biri auditda.
4. **Yashirish**: shaxsiy manzilning hamma maydoni (yorlig'i ham) yo'q, o'rniga "Shaxsiy manzil"; xaritada ko'rinmaydi. Support sessiyasida mijoz telefonlari `PhoneMask` bilan qisman, owner to'liq.
5. **`impersonation_sessions` jadvali**: bir martalik kod xeshi, muddat, tugash vaqti. Har so'rovda tekshiriladi: admin o'chirilsa, uning roli o'zgarsa (sessiya boshlangandagi rol `impersonation_sessions.admin_role`da saqlanadi, kodni almashtirishdan oldin o'zgarsa ham), "Chiqish" bosilsa yoki 30 daqiqa o'tsa sessiya darhol tugaydi.
6. **Bloklash** = holat `suspended`, sabab majburiy, tasdiq dialogi, faqat owner. "Blokdan chiqarish" `audit_log`dagi oldingi holatni qaytaradi (yozuv yo'q bo'lsa: sinov muddati o'tmagan bo'lsa `trial`, aks holda `active`), keyin unga to'lovdagi tiklanish qoidasi qo'llanadi (`CookStatusRecovery`, "to'landi" bilan bitta): `past_due` va muddati o'tgan hisob-faktura qolmagan bo'lsa — `active`; `trial` va to'langan hisob-faktura bor bo'lsa — `active`. Blok paytida qarz to'langan oshpaz `past_due`da qolib ketmaydi (kunlik job `past_due`ni tiklamaydi). `cook.unblock` auditidagi `after.status` — yakuniy holat. Oshpazga avtomatik xabar yuborilmaydi.
7. **"Telegram'da yozish"**: username bo'lsa `t.me/<username>`; bo'lmasa owner uchun `t.me/+<telefon>`, support uchun tugma o'chiq ("Username yo'q"): havola to'liq raqamni ochib qo'yardi.
8. **"Manzillar" tabi**: oxirgi 30 kun, menyu sanasi bo'yicha ("Faollik" bilan bir xil). Shaxsiy manzillar faqat soni (`personalCount`, `personalOrders`).
9. **Webhook holati**: WebhookHealthCheck (5 daqiqada) har bot natijasini `webhook_checks`ga yozadi; karta va monitoring shundan o'qiydi ("N daqiqa oldin tekshirilgan").
10. **Tokenni yangilash** (owner): platforma boti `getManagedBotToken` bilan joriy tokenni qayta oladi va botning `Webhook` qadamini qayta ochadi (`BotSetup.LockAsync` + `OpenAsync`); auditda `bot.token_refresh`, token hech qayerda yo'q.
11. **Xatolar** tabi faqat ko'rish uchun; "hal qilindi" tugmasi yo'q (`resolved_at` ishlatilmaydi).
12. **Audit supportga**: support billing yozuvlarini ko'rmaydi (11-qadam: support billingni ko'rmaydi); qolgani hammaga.
13. **Xabarnoma auditoriyasi**: "hamma" = trial, active, past\_due (suspended va churned yo'q); "faol" = `active`; "sinovdagi" = `trial`; "qarzdor" = muddati o'tgan `pending` hisob-fakturasi bor (`BillingRules.IsOverdue`). Bitta matn (til bo'yicha emas), oddiy matn, ≤ 4096 belgi. Test o'zingizga yuborilmaguncha server "Yuborish"ni rad etadi; matn yoki auditoriya testdan keyin o'zgarsa, test bekor bo'ladi va yangidan yuborish kerak.
14. **Sozlamalar**: `settings.trial_days` 1–90 (faqat yangi oshpazlarga; 11-qadamdan qolgan 90 dan katta qiymat 90 deb o'qiladi, buzilgan yoki 0 — 14); to'lov muddati `settings.invoice_due_days` shu sahifaga ko'chdi ("Billing → To'lov rekvizitlari"da faqat karta qoldi); `settings.default_work_days` — yangi oshpazning standart `work_days`i (standart dushanba–juma; mavjudlar o'zgarmaydi); `settings.nightly_report_time`. Shablonlar: faqat umumiy matnlar (`cook_id` NULL), placeholder'lar to'plami joriy matndagidek, 9-qadamdagi taqiqlangan so'z rad, `bot.description` va `bot.short_description`da `BotProfileLimits`, ≤ 4096; "standartga qaytarish" yo'q (oldingi matn auditda; 15-qadamda qo'shildi, pastda). Adminlar: ro'yxat, rolni o'zgartirish, o'chirish; o'zini va oxirgi owner'ni o'chirish yoki pasaytirish yo'q; admin taklif tugmasi (doim support) shu sahifada, taklifni bekor qilish yo'q (7 kunda eskiradi; 15-qadamda qo'shildi, pastda).
15. **Buyurtmalar sahifasi**: standart davr — bugun va oldingi 6 kun (menyu sanasi); filtrlar: davr, oshpaz, holat, to'lov holati, manzil turi (umumiy, shaxsiy, olib ketish); 50 tadan sahifa; mijoz faqat ismi (telefon yo'q); shaxsiy manzil — "Shaxsiy". Support ham ko'radi.
16. **Monitoring supportga ochiq** (faqat ko'rish); Hangfire dashboard havolasi faqat owner'da.
17. **Telefon ekrani**: 390 va 360 px da sahifa gorizontal aylanmaydi, jadvallar o'z konteynerida aylanadi, navigatsiya Astryx `AppShell`ning mobil menyusi; brauzerda 390 va 360 px da tekshirilgan (admin va oshpaz nomidan kirish bannerli Mini App).

**14-qadamda amalga oshirishda qabul qilingan aniqlashlar** (har biri testlangan):

- Sessiya rolga bog'langan: admin roli har qanday o'zgarsa (owner → support ham, support → owner ham, faqat-ko'rish sessiyasida ham) sessiya tugaydi; keyingi so'rov 401 `impersonation_ended`. O'zgartirish sessiyasida admin owner bo'lib qolishi shart.
- Support sessiyasida mijozlar qidiruvi faqat ism bo'yicha (telefon bo'yicha qidirish yashirin raqamni ochib qo'yardi); `/api/cook` javoblarida mijoz va mas'ul shaxs telefonlari niqoblanadi.
- O'zgartirish rejimidagi har muvaffaqiyatli yozuv `audit_log`ga `impersonation.write` (owner, `reason` = sessiya sababi, `after.session_id`) bilan tushadi; to'lov va "to'landi" yozuvlarining o'z auditida ham sabab bor, ledger va `payments.created_by` esa adminning `users.id`si.
- Audit: support `invoice.`, `plan.`, `billing.` bilan boshlanadigan yozuvlarni ko'rmaydi (ro'yxatda ham, jamida ham); `cook.status_auto` yozuvida `reason`ni ko'rmaydi (sabab hisob-faktura bo'lishi mumkin); `reason` ustunidagi va `before`/`after`dagi telefonlar `PhoneMask` bilan niqoblanadi: butun qiymat, uzun matn ichidagi raqam (`+`/`00` bilan, 9 xonali mahalliy yoki `998` bilan 12 xonali; bo'sh joy, `-`, qavslar bilan) va JSON'dagi `998…` 12 xonali son. Sana, summa, id va Telegram id niqoblanmaydi. Owner xom qiymatlarni ko'radi.
- Buyurtmalar: `sum` = bekor qilinmagan buyurtmalar yig'indisi (GMV, `CookMetrics`); davr menyu sanasi bo'yicha, chegaralari kiritilgan holda `to − from + 1 ≤ 92` kun; manzil maydonlari `orders.address_snapshot`dan (shaxsiy manzilda nomi null).
- Xabarnoma: qoralama (`PUT /api/admin/broadcasts/{id}`) faqat yuborilmagan holda tahrirlanadi; qabul qiluvchi = auditoriyadagi oshpazlardan Telegram id'si bor egasi (platforma botida shaxsiy chat), bir chatga bitta xabar; natija (`sent_count`, `failed_count`) `outbox_messages`dan olinadi, "yuborilmoqda" holati ro'yxat ochilganda (kutayotgan qator qolmaganda) "yuborildi"ga o'tadi va sanoqlar yoziladi; auditda `broadcast.create`, `broadcast.update`, `broadcast.send` (o'ziga test yuborish auditga yozilmaydi). "Yuborish" matn yoki auditoriya testdan keyin o'zgargan, takror yoki parallel bo'lsa 409.
- Admin o'chirilganda `admin_users` qatori butunlay o'chadi (barcha token tekshiruvlari shu jadvaldan o'qiydi): uning `impersonation_sessions` qatorlari ham o'chadi (izi `audit_log`da qoladi), `broadcasts.created_by` NULL bo'ladi. Oxirgi owner'ni pasaytirish yoki o'chirish tekshiruvi barcha owner qatorlarini `FOR UPDATE` qilib sanaydi, shuning uchun ikki owner bir-birini bir vaqtda pasaytirib, panelni egasiz qoldira olmaydi.
- Tokenni yangilash faqat `token_revoked` botni qayta `active` qiladi; uzilgan (`disabled`) bot uchun 404: oshpaz yangi bot yaratadi.
- Monitoring: Hangfire job'lari holati `JobStorage`dan o'qiladi; Hangfire shu jarayonda ishlamasa `available = false`. WebhookHealthCheck bir botning natijasini yoza olmasa, qolgan botlar tekshiruvi to'xtamaydi.
- Panelning har yangi GET route'i `AdminPersonalAddressPrivacyTests`ga avtomatik tushadi; yozuvchi admin route'lari `Policies.Owner` bilan (yagona istisno — `POST /api/admin/cooks/{id}/impersonation`, support faqat ko'rish rejimida).
- Bu qadamda qilinmaydi: support → owner tasdiq oqimi, oshpazga "admin panelingizga kirdi" xabari, bot xatosini "hal qilindi" belgilash. Admin taklifini bekor qilish va shablonni standartga qaytarish 15-qadamda qilindi (pastda).

**15-qadam qo'shimchalari** (reja: `docs/superpowers/plans/2026-12-06-step-15-backlog-ru.md`, egasi 2026-12-06 da "tavsiya bo'yicha" tasdiqlagan):

- **Taklifni bekor qilish.** Sozlamalarda (faqat owner) "Faol takliflar" kartasi: ishlatilmagan va muddati o'tmagan oshpaz va admin takliflari — tur, kim yaratgan, qachon, qachongacha; havolaning o'zi qayta ko'rsatilmaydi. "Bekor qilish" tasdiqlash oynasi bilan. API: `GET /api/admin/invites`, `DELETE /api/admin/invites/{id}` (Owner; support 403). Bekor qilish — bitta shartli `DELETE … WHERE id = @id AND used_at IS NULL` (migratsiya yo'q); ishlatilgan yoki noma'lum taklif 404; `audit_log`da `invite_revoked` (tur va muddat; token yo'q). Taklifni qabul qilish ham `used_at IS NULL` shartli yozuv, shuning uchun bekor qilish va qabul poygasida faqat bittasi o'tadi. Bekor qilingan havola botda eskirgan havoladagi javobni beradi (`platform.invite_invalid`); ro'yxatdan o'tish o'rtasida bekor qilinsa, oshpaz ham admin ham qo'shilmaydi.
- **Shablonni standartga qaytarish.** Standart matnlar kod katalogida: `src/Domain/Platform/DefaultTemplates.cs` (kalit → uz va ru; DB'ga ustun qo'shilmadi). Test katalogni toza migratsiya qilingan bazadagi umumiy shablonlar bilan ikki tomonlama solishtiradi, shuning uchun umumiy shablon qo'shadigan yoki matnini o'zgartiradigan har migratsiya katalogni ham o'zgartiradi. `GET /api/admin/templates` har qatorda `defaultText` va `isDefault`ni beradi: ro'yxatda tahrirlangan matn yonida "O'zgartirilgan" belgisi, tahrir oynasida "Standartga qaytarish" faqat o'zgartirilgan matnda, tasdiqlash oynasi standart matnni ko'rsatadi. `POST /api/admin/templates/reset {key, lang}` (Owner; support 403) katalog matnini yozadi, `audit_log`da `template.reset` (oldin/keyin); matn allaqachon standart bo'lsa 200, audit yozilmaydi; katalogda yo'q kalit 404.
- **Umumiy matnni o'zgartiradigan migratsiya** uni faqat joriy matn eski standart bilan aynan teng bo'lsa almashtiradi (`UPDATE … WHERE text = <eski standart>`): owner tahrirlagan matn saqlanadi, API ishga tushib migratsiyalarni qo'llaganda u log'ga yoziladi (kalit va migratsiya, matnsiz).

**Oshpaz holatlari**

| Holat | Qachon | Nima bo'ladi |
| --- | --- | --- |
| trial | Ro'yxatdan o'tganda | Hamma funksiya ochiq, sinov tugashiga 3 kun qolganda eslatma |
| active | Birinchi to'lovdan keyin | Odatdagi ish |
| past\_due | Hisob-faktura muddatidan 7 kun o'tsa | Ishlayveradi, oshpazga va owner'ga eslatma |
| suspended | Faqat owner qo'lda qo'yadi | Yangi menyu chiqarib bo'lmaydi (ochiq menyu yangi guruhga ham chiqmaydi), ma'lumotlar saqlanadi |
| churned | Owner belgilaydi yoki 30 kun faolliksiz | Statistikada alohida |

8-qadamda holatni owner paneldan qo'lda o'zgartiradi (`suspended` 8-qadamda ishlaydi). Avtomatik o'tishlar (sinov eslatmasi, `past_due`, 30 kun faolliksiz `churned`) TrialAndDueChecks bilan 11-qadamda.

11-qadam qarorlari: `trial` → `active` birinchi to'lovda; `past_due` → `active` muddati o'tgan hamma hisob-faktura to'langanda yoki bekor qilinganda, avtomatik; sinov tugaganda holat o'zgarmaydi va bloklanmaydi, owner'ga bir marta xabar; "30 kun faolliksiz" = `max(last_active_at, oxirgi menyu e'loni, ro'yxatdan o'tgan payt)` 30 kundan oldin, `trial/active/past_due` uchun, `churned`dan avtomatik qaytish yo'q (owner qo'lda); bir kunda ikkala shart bo'lsa avval `past_due`, keyin `churned`. `suspended` va `churned`ga job tegmaydi. Har o'tish `audit_log`ga (`cook.status_auto`, `actor_type = system`). Eslatmalar: sinov tugashiga ≤ 3 kun — bir sana uchun bir marta (uzaytirilsa yangi sanaga yana bir marta); muddati o'tdi — muddat kuni, keyin haftada bir, oshpazga va owner'ga.

## Owner-bot va bildirishnomalar

Owner-bot alohida bot emas, platforma botining owner rejimi: `admin_users` jadvalidagi Telegram ID'lar uchun ishlaydi. Sinov davrida eng foydali narsa kechki hisobot: "0 buyurtma"ni ko'rsangiz, ertasi kuni ertalab oshpazga qo'ng'iroq qilasiz.

**Kechki hisobot** (har kuni 21:00, sozlanadi: `settings.nightly_report_time`). Har bir owner'ga, sana bo'yicha bir marta (`alert_key = nightly:<sana>`). Job daqiqada bir tekshiradi: server 21:00 da ishlamay qolgan bo'lsa, shu kechqurun qaytganda yuboradi. Ro'yxatda trial, active va past\_due oshpazlar: `[OK]` — bugun faol (ikki va undan ko'p manzil bo'lsa, umumiy manzillar nomi bilan, shaxsiy manzillar bitta "shaxsiy" soni bilan), `[!]` — ish kuni, lekin faol emas (menyusiz ish kunlari soni bilan), `[-]` — dam olish kuni. Namuna:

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
| Bot webhook'i boshqa manzilga qaragan ekan, qaytarib qo'yildi (`owner.webhook_moved`) | Owner | 6 soatda ko'pi bilan bir marta, bot bo'yicha (`webhook_moved:<botId>`) |
| Bot tokeni ishlamay qoldi (`owner.token_revoked`) | Owner | Bir marta, yangi token kelguncha |
| Telegram 12 soat qabul qilmagan xabarlardan voz kechildi (`owner.outbox_expired`) | Owner | 6 soatda ko'pi bilan bir marta |
| Sinov 3 kundan keyin tugaydi (11-qadam) | Oshpaz | Kuniga bir marta |
| Hisob-faktura muddati o'tdi (11-qadam) | Oshpaz va owner | Bir marta, keyin haftada bir |

**Oshpazga bildirishnomalar**: yangi buyurtma (har biri yoki faqat xulosa, `cooks.notify_each_order`; 7-qadam, xulosa bilan birga; bugundan boshqa kun menyusiga buyurtma bo'lsa xabar oxirida kun yoziladi: "(10.12.2026)"), deadline'dan 30 daqiqa oldin joriy holat (7-qadam), qo'shimcha (kech) buyurtma (7-qadam), "Mening ofisim yo'q" so'rovi (6-qadam; 9-qadamda olib tashlanadi). Nasiya limiti xabari yo'q (nasiya olib tashlandi, egasi 2026-12-07). Hammasi oshpazning o'z botidan (outbox; "Oshpazga xabarlar qaysi botdan"); bot hali ochilmagan yoki ishlamasa platforma botidan, maslahat bilan.

## Landing page

Landing page oshpazlarni jalb qiladi va bitta harakatga chaqiradi: platforma botiga yozish. Dizayn manbasi: [Preppa — landing page](https://claude.ai/artifact/FFA4EgVeCkwpRrgbn45Ja4).

| Bo'lim | Mazmuni |
| --- | --- |
| Sarlavha | Suzuvchi kapsula (2026-12-14, Foodoo uslubida): ekran tepasida qoladi (`sticky`, sahifa siljimaydi), aylantirilganda soya oladi, keng ekranda torayadi; logo to'liq qoladi (ikonkaga almashmaydi, egasi 2026-12-14). Ichida logo, bo'limlarga havolalar, `UZ`/`RU`/`EN` almashtirgich, "Bepul boshlash" tugmasi. Telefonda: logo, almashtirgich va "Menyu" tugmasi (4 bo'lim; havola, Escape yoki tashqariga bosish yopadi); CTA telefonda faqat pastki yopishqoq panelda |
| Bosh qism | Sarlavha, qisqa tavsif, bitta tugma ("Telegram'da bepul boshlash"), qisqa ro'yxat (sinov davri bepul + narx, komissiya yo'q, mijozlar hech narsa yuklamaydi), ikkita telefonda haqiqiy Mini App ekranlari |
| Taom rasmlari | Osh, somsa, shashlik (hozircha vaqtinchalik Pexels rasmlari, `web/landing/CREDITS.md`) |
| Hozir va platforma bilan | Qo'lda sanash va daftar o'rniga avtomatik hisob |
| Qanday ishlaydi | 3 qadam: menyu, buyurtma, tayyor ro'yxatlar |
| Telefoningizda shunday ko'rinadi | Uch haqiqiy ekran (oshpaz xulosasi, mijoz savati, to'lovlar hisobi) |
| Yana nimalar bor | 8 ta karta (ikonka, sarlavha, bir qator; `#imkoniyatlar`; 2026-12-14 "Yana:" ro'yxati o'rniga): o'z bot, yetkazish shartlari ("bepul, bitta narx, masofaga qarab yoki taksi narxida; olib ketish ham boʻladi"; 19-qadam), qabul o'zi yopiladi va "Tugadi", kuryer havolasi, hisobotlar, setlar, karta cheki, 3 til |
| Preppa nima qilmaydi | Qora ishonch bloki (`#ishonch`, 2026-12-14): komissiya olmaydi va pul Preppa orqali o'tmaydi; mijozga ilova yuklatmaydi; mijozlar ro'yxati faqat oshpazniki (boshqa oshpazlar ko'rmaydi, ism va telefonlar O'zbekistondagi serverda) |
| Narx | Bitta tarif kartasi, markazda (narx faqat `PUBLIC_PRICE_MONTHLY`dan); "komissiya yo'q" ishonch blokining birinchi bandi |
| Oshpazlar aytadi | Hozir sahifada yo'q: komponent bor, lekin `src/data/stories.ts` bo'sh. Oshpaz roziligi (`approved: true`) bilan haqiqiy gap qo'shilgandagina chiqadi |
| Savollar | 10 ta (2026-12-14): narx, sinov tugashi, ilova yuklash, pul kimga tushadi, botni kim yaratadi, bir nechta guruh, telefon buyurtmalari, qabul yopilishi, kuryer, rus va ingliz tili; `PUBLIC_PAYMENT_APPS` bo'lsa sinovdan keyin "Obunani qanday to'layman?" (19c-qadam); birinchi ikkitasi ochiq. Kompyuterda sarlavha chapda, savollar o'ngda; `PUBLIC_CONTACT_TELEGRAM` bo'lsa sarlavha ostida "Javob topmadingizmi?" havolasi |
| Yakuniy chaqiruv | "Telegram'da bepul boshlash" tugmasi; telefonda ekran pastida yopishqoq tugma (bosh qismdagi tugma ko'rinmay qolgach chiqadi, yakuniy blokda va undan keyin, footer'da, yo'qoladi): ikki qator, tepada "Sinov davri bepul", ostida narx (narx bo'lsa) |
| Footer | Logo va bir qatorli tavsif, bo'limlar, uchala til (har havola o'z tilida), aloqa (bo'sh bo'lsa yo'q), © |

- Tugmalar `t.me/<platforma_bot>?start=src_landing` havolasini ochadi. `src_` parametri `cooks.source`ga yoziladi, shunda oshpaz qayerdan kelgani ko'rinadi.
- Landing platformada hali yo'q imkoniyatni va'da qilmaydi (8-qadam qarori): 1-bosqichda yo'q narsa "Tez orada" belgisi bilan chiqadi. "To'lovlar hisobi"dagi mijozlar ro'yxati 10-qadamda (haftalik eslatma nasiya bilan birga olib tashlandi, 2026-12-07), "Hisobotlar" 12-qadamda chiqdi, belgilari olindi; hozir sahifada "Tez orada" yo'q (dizayn yangilanishida `SoonBadge` komponenti olib tashlandi; kerak bo'lsa qaytariladi).
- Build paytidagi o'zgaruvchilar (`web/landing/.env.example`): `PUBLIC_PLATFORM_BOT_USERNAME` (majburiy, bo'lmasa build to'xtaydi), `PUBLIC_PRICE_MONTHLY` (narx faqat shu yerda, kodda narx yo'q: bo'sh bo'lsa bosh qism, narx kartasi, yopishqoq tugma va FAQ'da narx jumlasi umuman chiqmaydi, "Sinov davri bepul" qoladi; `tests/build/price.test.ts` ikkala holatni build qilib tekshiradi), `PUBLIC_CONTACT_PHONE`, `PUBLIC_CONTACT_TELEGRAM` (bo'sh bo'lsa ko'rinmaydi), `PUBLIC_CF_ANALYTICS_TOKEN`, `PUBLIC_SITE_URL`, `PUBLIC_PAYMENT_APPS` (19c-qadam: obunani to'lash mumkin bo'lgan ilovalar, vergul bilan, `click`, `payme`, `uzum`, `alif`dan (Paylov landing'da ko'rsatilmaydi, egasi 2026-12-18); noma'lum nom build'ni to'xtatadi. Narx kartasida CTA ustida "Obunani to'lash:" va logolar (`public/pay/<ilova>.svg`: fintechlogo.com/uz katalogidan (egasi 2026-12-18); WLCM jamoasi 2026-12-17 da ruxsat bergan), FAQ'da "Obunani qanday to'layman?". Bo'sh bo'lsa ikkalasi ham yo'q. Production'da API'ning `WLCM_PROVIDERS` bilan bir xil to'ldiriladi: biri build, biri runtime sozlamasi; `tests/build/payment-apps.test.ts` ikkala holatni tekshiradi).
- Rasmlar: Mini App ekranlari va taom rasmlari `web/landing/public`da WebP, 2x o'lchamda, bosh qismdan tashqari hammasi `loading=lazy`. Ekranlardagi telefon raqamlari xiralashtirilgan. `/ru/` sahifada ruscha Mini App ekranlari (`shots/ru`). Vazn testlari: `tests/unit/assets.test.ts` va e2e.
- Sahifa shaxsiy ma'lumot yig'maydi: forma yo'q, faqat Telegram havolasi.
- Harakat (2026-12-14): pastga aylantirganda bo'lim sarlavhalari, kartalar, ishonch bloki, narx kartasi, savollar va yakuniy blok bir marta yumshoq chiqadi (`Reveal.astro`). Faqat `prefers-reduced-motion: no-preference`da, faqat sahifa ochilganda birinchi ekrandan pastdagilar (ekrandagi hech narsa yashirilmaydi), faqat opacity va transform (CLS yo'q); skript ishlamasa hech narsa yashirin qolmaydi.
- Texnik: statik sayt (Astro), Cloudflare Pages'da, o'z domeni va HTTPS bilan.
- SEO va ulashish: title, description, favicon va Open Graph rasmi, havola Telegram'da ulashilganda chiroyli ko'rinishi uchun.
- Analitika: tashriflar Cloudflare Web Analytics'da, tugmani bosib kelgan oshpazlar esa botdagi `src_landing` orqali sanaladi.
- Til: o'zbekcha `/`, ruscha `/ru/` (15-qadam), inglizcha `/en/` (18-qadam; `hreflang` en, `og:locale` `en_US`, `og-en.png`, `shots/en`). Brauzer tili bo'yicha avtomatik yo'naltirish yo'q (statik sayt: JS yo'naltirish LCP va SEO'ga zarar). Sarlavhadagi almashtirgich ikkinchi sahifaga o'tkazadi; har sahifada o'z canonical'i, `hreflang` (uz, ru, x-default → `/`; hammasi absolyut) va `og:locale`. Narx, bot username va kontaktlar ikkala sahifaga bitta konfiguratsiyadan, faqat matnlar tilga qarab.
- Brend (egasi 2026-12-14): landing "Preppa" nomi bilan chiqadi. Sarlavha va footer'da Preppa logotipi (`Wordmark.astro`, manbasi `docs/brand/preppa/logo/`, qoidalari o'sha yerdagi `README.md`), favicon (`.ico`, `.svg`, `apple-touch-icon.png`), `og:site_name` va OG rasmlar ham Preppa; uch tildagi matnlarda "Preppa" yo'q (e2e). Bot, Mini App va admin hozircha Preppa nomida (alohida qadam).
- To'ldirish kerak: sayt manzili (`PUBLIC_SITE_URL`; 15-qadamdan majburiy, bo'lmasa build to'xtaydi: canonical, `hreflang` va OG rasm absolyut manzil shundan), narx, bot username, telefon va Telegram kontaktlari.

## Rollar, kirish va xavfsizlik

Hech qayerda parol yo'q: kirish Telegram orqali tasdiqlanadi, server esa rollar va `cook_id` bo'yicha har bir so'rovni cheklaydi.

**Kirish**

- Mini App: frontend `initData`ni API'ga yuboradi. Server uni Mini App havolasidagi bot ID bo'yicha o'sha botning tokeni bilan HMAC-SHA256 orqali tekshiradi, `auth_date` 24 soatdan eski bo'lsa rad etadi, keyin rollari yozilgan 12 soatlik JWT beradi: oshpaz o'z botining Mini App'ida faqat `cook` roli bilan kiradi (o'z oshxonasida mijoz emas), boshqa oshpazning Mini App'ida va har qanday boshqa foydalanuvchi `customer` roli bilan. Oshpazning "Mijoz ko'rinishi" alohida, faqat o'qish uchun sessiya ("Mijoz Mini App'i" 7).
- Admin panel: Telegram Login Widget. Server hash'ni tekshiradi, `auth_date` 10 daqiqadan eski bo'lsa rad etadi va Telegram ID `admin_users`da bo'lsa, 8 soatlik JWT beradi.
- Kuryer havolasi: tasodifiy 32 belgili token, faqat bitta menyu va uning tanlangan manzillari uchun, 24 soatda eskiradi. Ruxsat: ko'rish, "Yo'lga chiqdim", "Yetkazildi" va tasdiqlanmagan naqd summa kiritish; boshqa hech narsa. Token API'ga `X-Courier-Token` sarlavhasida boradi; kuryer tokeni `/api/cook/*`, `/api/customer/*`, `/api/admin/*`ni ochmaydi, JWT esa `/api/courier/*`ni ochmaydi (13-qadam).

**Ruxsatlar**

| Harakat | Mijoz | Oshpaz | Kuryer | Support | Owner |
| --- | --- | --- | --- | --- | --- |
| Buyurtma berish | Ha | Mijoz nomidan | — | — | — |
| Oshpaz ma'lumotlari (menyu, umumiy manzillar, mijozlar) | — | O'ziniki | — | Ko'rish | Ha |
| Shaxsiy manzil | O'ziniki | O'z mijozlariniki | O'z havolasida, yetkazish kuni | — (faqat soni) | — (faqat soni) |
| Chek rasmi (16-qadam) | O'ziniki | O'z mijozlariniki | — | — | — |
| Yetkazish ro'yxati | — | Ha | O'z havolasi | Ko'rish | Ha |
| Barcha oshpazlar va statistika | — | — | — | Ha | Ha |
| Oshpaz nomidan kirish | — | — | — | Faqat ko'rish | Ha |
| Billing, bloklash, xabarnoma | — | — | — | — | Ha |
| Sozlamalar va adminlar | — | — | — | — | Ha |

**Oshpazlar ma'lumotini ajratish**: oshpazga tegishli har bir jadvalda `cook_id` bor. API'da EF Core global query filter har bir so'rovni JWT'dagi `cook_id` bilan cheklaydi. Integratsion test A oshpaz B oshpazning birorta ham ma'lumotini ololmasligini tekshiradi.

**Mijoz profillari**

- `cook_customers.user_id` o'zgarmas: oshpaz API uni hech qachon o'zgartirmaydi va mavjud foydalanuvchining `user_id`sini ko'rsatib profil yarata olmaydi.
- Yangi profilni yo mijozning o'z sessiyasi (Mini App, `initData`) yaratadi, yo oshpaz telefon mijozini qo'shganda yangi foydalanuvchi bilan birga yaratiladi.
- Telefon mijozi: oshpaz uni ism va telefon bilan qo'shadi, `users.telegram_user_id` NULL bo'ladi. Bunday foydalanuvchi faqat shu oshpazga ko'rinadi va bot unga xabar yubormaydi. Bir oshpazda bitta telefon bitta profil: takror (bir vaqtda kelgani ham) 409 `customer_exists` va mavjud mijozning id'sini oladi.
- Shu odam keyin shu oshpazning Mini App'ini ochib telefonini tasdiqlasa, tizim shu oshpazdagi telefon profilini uning Telegram profiliga birlashtiradi. Birlashtirish faqat contact kelgan botning oshpazi doirasida: A oshpazning botida tasdiqlash B oshpaz qo'shgan telefon profiliga tegmaydi; u shu odam telefonini B'ning botida tasdiqlaganda birlashadi (6-qadam qarori: telefon har bir oshpazda alohida tasdiqlanadi). Tasdiq faqat bot webhook'idan keladi: Mini App `requestContact` chaqirganda "kontakt kutilmoqda" holati (`phone_verification_requests`, 10 daqiqa) yoziladi; oshpaz botiga shaxsiy chatda contact xabari kelib, `contact.user_id` yuboruvchining `from.id`siga teng bo'lsa, telefon tasdiqlangan hisoblanadi. Mini App callback'ining o'zi hech narsani birlashtirmaydi.
- Mijoz sessiyasida (Mini App, `initData`) mijoz faqat o'z qatorlarini ko'radi: `cook_customers`, `orders`, `order_items`, `ledger_entries`, `payments`, `payment_receipts` (16-qadam) va `addresses`da (shaxsiy manzillar; 9-qadam) `cook_id` filtridan tashqari mijoz filtri (`CustomerFilter`) ham bor, shuning uchun biror endpoint'da filtr unutilsa ham boshqa mijozning ma'lumoti chiqmaydi. Boshqa mijozning buyurtmasi 404 qaytaradi. Faqat oshpazning o'z hisobotlari (xulosa, oshpaz xabarlari) shu filtrni aylanib o'tadi va qator qaytarmaydi.
- Telefon mijozning shu oshpazdagi profili yaratilishidan oldin tasdiqlanadi. Aks holda oshpaz qo'shgan telefon profili (buyurtmalari va balansi bilan) birlashtirilmay qoladi, chunki bir oshpazda bitta odamning ikkita profili bo'lmaydi. Bu `user_id` o'zgaradigan yagona holat: uni faqat shu tizim jarayoni bajaradi, oshpaz API hech qachon.

**Oshpaz nomidan kirish**

- Sabab yozish majburiy, sessiya 30 daqiqa davom etadi.
- Ekranda sariq banner turadi: "Siz Malika opa nomidan ko'ryapsiz".
- Standart rejim faqat ko'rish uchun. O'zgartirish uchun owner alohida tasdiqlaydi.
- Kirish va har bir o'zgarish `audit_log`ga yoziladi.

**Mexanizm (14-qadam)**

1. Admin panel `POST /api/admin/cooks/{id}/impersonation` ni chaqiradi (sabab 3–500 belgi; rejim: faqat ko'rish yoki o'zgartirish; o'zgartirish faqat owner uchun, support uchun 403). Server `impersonation_sessions` qatori va bir martalik kod yaratadi: 32 tasodifiy bayt, bazada faqat SHA-256 xeshi, 60 soniya amal qiladi. Kod va token logga yozilmaydi.
2. Panel yangi tabda `<MiniAppUrl>#imp=<kod>` ni ochadi (kod URL fragmentida, serverga ketmaydi; Mini App uni o'qishi bilan manzildan olib tashlaydi).
3. Mini App kodni `POST /api/auth/impersonation/exchange` ga almashtiradi (anonim; bitta compare-and-set: ikkinchi marta ishlatilgan yoki muddati o'tgan kod — 400 `invalid_code`).
4. Javobda `miniapp` JWT: `role = cook`, `cook_id`, `sub` = adminning `users.id`, `imp` (sessiya id), `imp_write`, `imp_role` (kirishdagi admin roli); muddati `min(30 daqiqa, sessiya)`.
5. Token har so'rovda qayta tekshiriladi (`AdminTokenRevalidation`): sessiya almashilgan va tugamagan, muddati o'tmagan, admin qatori bor, roli `imp_role` bilan bir xil, o'zgartirish sessiyasida admin owner. Aks holda 401 `impersonation_ended`; Mini App "Sessiya tugadi"ni ko'rsatadi (har qanday 401 sessiyani tugatadi).
6. `/api/cook*` hamma guruhlari `RequireCookTenant()` darvozasidan o'tadi. Impersonation tokenida tartib: (1) taqiqlangan ro'yxat (qaror 3; noma'lum route ham) → 403 `impersonation_not_allowed`; (2) faqat-ko'rish sessiyasida GET/HEAD'dan boshqasi → 403 `impersonation_read_only`; (3) `SetCook`; (4) muvaffaqiyatli yozuvdan keyin `audit_log`ga `impersonation.write` (sabab va `session_id` bilan; handler'lar o'z tranzaksiyasini o'zi ochgani uchun audit undan keyin alohida yoziladi — u yiqilsa o'zgarish baribir saqlangan, javob handler'niki qoladi, 500 emas, xato `Error` darajasida log'ga tushadi); (5) `last_active_at` yangilanmaydi. Yangi `/api/cook` yozuvchi route o'zi shu darvozaga tushadi; meta test har yozuvchi route faqat-ko'rish sessiyasida 403 olishini va ma'lumot o'zgarmasligini tekshiradi. Taqiqlangan ro'yxatda kuryer havolasi ham bor (13-qadam bilan integratsiya): havola yaratish ("O'zim yetkazaman" ham) va bekor qilish o'zgartirish rejimida ham 403 `impersonation_not_allowed`, chunki havola tokeni shaxsiy manzillar va telefonlarni ochadi; kuryer ekranining ro'yxati (solishtirish, naqdni tasdiqlash/rad etish) qoladi, lekin havola `url`i hech bir impersonation rejimida qaytmaydi va Mini App yangi havola, ulashish, nusxalash va bekor qilish tugmalarini ko'rsatmaydi. Naqdni tasdiqlash/rad etish faqat o'zgartirish sessiyasida, auditda owner nomi va sessiya sababi bilan.
7. Sessiya `POST /api/auth/impersonation/end` ("Chiqish") yoki 30 daqiqa o'tishi bilan tugaydi; kirish (`impersonation.start`) va chiqish (`impersonation.end`) ham auditda. "Mijoz ko'rinishi" tokeni impersonation tokeni bilan olinmaydi (403 `impersonation_not_allowed`).

**Xato kodlari**: `impersonation_read_only`, `impersonation_not_allowed`, `impersonation_ended`, `invalid_code` (uz va ru Mini App matnlari bilan).

**Maxfiylik (`CookViewer`)**: so'rov doirasidagi servis; impersonation tokenida shaxsiy manzillarni yashiradi (id va faollik qoladi; nom, yorliq, matn, kirish, qavat, xonadon, mo'ljal, izoh, nuqta — hammasi `null`, `hidden = true`) va support uchun telefonlarni `PhoneMask` bilan niqoblaydi; boshqa rolda va so'rovdan tashqarida (bot, job) hech narsa yashirmaydi. Oshpaz DTO'lari faqat `AddressView.ForCook(address, viewer)` va `CookAddressView.Of(...)` (buyurtma manzili, xulosa) orqali quriladi; kuryer ekranidagi yashirin shaxsiy nuqta faqat mijoz ismi bilan ("Aziz (Shaxsiy manzil)"). Meta test hamma GET `/api/cook*` route'ni impersonation tokeni bilan chaqiradi: javobda sentinel manzil va koordinata yo'q, support uchun to'liq telefon yo'q. Chek rasmi (16-qadam) `GET /api/cook/orders/{id}/receipts/{receiptId}/image` impersonation tokenida (faqat ko'rish ham, o'zgartirish ham) 403 `impersonation_not_allowed`; chek holati va summalari ko'rinadi, rasm ko'rinmaydi; `confirm` va `reject` faqat o'zgartirish sessiyasida va `audit_log`da owner nomi bilan.

**Mini App**: oshpaz ekranlari o'sha `CookApp`, ustida sariq banner ("Siz {oshpaz} nomidan ko'ryapsiz", rejim, qolgan daqiqa, "Chiqish"); faqat-ko'rishda yozuvlar so'rovsiz rad etiladi; taqiqlangan amallar (guruh havolasi, joylashuv so'rovi, hisob-kitob yuborish, "Mijoz ko'rinishi", mijoz uchun shaxsiy manzil qo'shish) yashiriladi; Telegram'ning "Orqaga" tugmasi bo'lmasa, ekranda "Orqaga". Oshpazning o'z sessiyasi o'zgarmaydi.

**Boshqa qoidalar**

- `audit_log`ga admin harakatlari va pulga oid har bir o'zgarish (to'lov, balans tuzatish) oldingi va keyingi qiymati bilan yoziladi. Har yozuvda kim qilgani turadi: `actor_type` (owner, support, cook, courier, system); owner, support va oshpaz uchun `actor_user_id`, kuryer uchun `courier_link_id`. Oshpaz ma'lumotiga oid yozuvda `cook_id` bor va `audit_log` shu `cook_id` bo'yicha filtrlanadi. Oshpaz uchun audit endpoint yo'q.
- Rate limit: buyurtma API'siga bir foydalanuvchidan daqiqasiga 30 tagacha so'rov.
- CORS yo'q: har bir frontend domeni `/api`ni Caddy orqali backend'ga proxy qiladi. Maxfiy kalitlar environment o'zgaruvchilarida saqlanadi.
- Support telefon raqamlarni qisman ko'radi (+998 90 \*\*\* \*\* 12), owner to'liq ko'radi. CSV eksport audit'ga yoziladi.
- Mijoz ma'lumotini o'chirishni so'rasa, profil anonimlashtiriladi, buyurtmalar tarixi summalar bilan qoladi; chek rasmlari darhol o'chiriladi (16-qadam).

## Ma'lumotlar modeli

Model 41 ta jadvaldan iborat (nasiya olib tashlangach, 2026-12-07: `debt_notices` va nasiya/eslatma ustunlari o'chirildi; 16-qadamdan keyin: `payment_receipts` va `receipt_deletions` qo'shildi; 14-qadamdan keyin: `impersonation_sessions` va `webhook_checks` qo'shildi; 15-qadam jadval qo'shmadi, faqat `cook_customers.debt_reminders_enabled` ustunini; 13-qadam yangi jadval qo'shmadi — kuryer mavjud `courier_links`dan va `payments.order_id`dan foydalanadi; `debt_notices` 10-qadamda qo'shilgan; `offices` → `addresses` va unga bog'liq ustunlar 9-qadamda qayta nomlangan). Pul `bigint`da butun so'm bilan saqlanadi, vaqt `timestamptz`da (UTC), ekranda esa Asia/Tashkent vaqtida ko'rsatiladi.

Bonuslar (2026-12-16) yana 3 ta jadval qo'shadi: `bonus_items`, `menu_item_bonuses`, `order_item_bonuses`.

17-qadam modelga 3 ta jadval qo'shadi (`dish_sets`, `dish_set_items`, `daily_menu_set_items`) va `dishes.category`, `daily_menus.sell_mode`, `daily_menu_items.set_id` (`dish_id` NULL bo'la oladi), `daily_menu_items.listed` ustunlarini; u 16-qadamdan keyin quriladi, shuning uchun jami 16-qadamdagi sondan 3 ta ko'p.

| Jadval | Asosiy maydonlar | Izoh |
| --- | --- | --- |
| users | telegram\_user\_id (unique; telefon mijozida NULL), first\_name, username, phone (telegram\_user\_id NULL bo'lsa majburiy), language, deleted\_at | Har qanday Telegram foydalanuvchi yoki oshpaz qo'shgan telefon mijozi |
| admin\_users | user\_id, role (owner, support) | Panelga kira oladiganlar |
| cooks | owner\_user\_id, display\_name, photo\_key (R2), phone, district, status, trial\_ends\_at, plan\_id, source, work\_days, default\_deadline, payment\_details (jsonb), last\_active\_at, notes, photo\_file\_id (ro'yxatdan o'tishdagi rasmning Telegram file\_id'si; botni sozlashda R2'ga ko'chiriladi), default\_delivery\_from, default\_delivery\_to (Toshkent soati); payment\_details: `{"card_number", "card_holder", "card_bank"}` | Oshpaz (tenant) |
| cook\_bots | cook\_id, bot\_id (unique), username, token\_encrypted, webhook\_secret, status (active, token\_revoked, disabled = uzilgan), profile\_synced\_at, has\_main\_web\_app, cook\_chat\_access (boshida false), cook\_chat\_access\_at, cook\_start\_hint\_at; unique (cook\_id) | Oshpazning managed boti |
| cook\_customers | cook\_id, user\_id (o'zgarmas), default\_address\_id (standart manzil: o'zining shaxsiy yoki umumiy manzil), reminders\_enabled (deadline eslatmasi), can\_message; unique (cook\_id, user\_id) | Mijozning shu oshpazdagi profili |
| invites | type (cook, admin), token (unique), created\_by, used\_by, expires\_at, used\_at | Taklif havolalari; bekor qilingan (15-qadam) va eskirgan ishlatilmagan qator o'chiriladi |
| tg\_groups | cook\_id, cook\_bot\_id, chat\_id, title, member\_count, bot\_status, bot\_removed\_at, linked\_at, language (post tili; standart oshpazning tili); unique (cook\_bot\_id, chat\_id) | Ulangan guruhlar |
| group\_addresses | cook\_id, group\_id, address\_id (faqat umumiy manzil); unique (group\_id, address\_id) | Guruhga biriktirilgan umumiy manzillar: guruhdan kelgan mijoz shulardan tanlaydi |
| addresses | cook\_id, kind (shared, personal), client\_request\_id (idempotentlik; unique (cook\_id, client\_request\_id) NULL bo'lmaganda), cook\_customer\_id (faqat personal'da, majburiy; shared'da NULL), name (umumiy manzil nomi yoki "Uy", "Ish" yorlig'i), lat, lng (NULL faqat oshpaz kiritgan shaxsiy manzilda; unda address\_text majburiy), address\_text, entrance, floor, apartment (xonadon yoki xona), landmark (mo'ljal), note, contact\_name, contact\_phone, delivery\_fee (uchalasi faqat shared'da), active | Yetkazish manzillari: umumiy (oshpazniki) va shaxsiy (mijozniki) |
| dishes | cook\_id, name, description, category (first\_course, second\_course, salad, drink, dessert, other — "Non va boshqa", 17-qadam), price, photo\_key (R2), default\_limit, archived | Taomlar katalogi |
| dish\_sets | cook\_id, name (1–80), description (≤ 200), price (≥ 1), photo\_key (R2), default\_limit (> 0), archived; (id, cook\_id) alternate key | Setlar katalogi (17-qadam) |
| dish\_set\_items | cook\_id, set\_id, dish\_id, qty (1–9); unique (set\_id, dish\_id) | Set tarkibi katalogda (17-qadam) |
| daily\_menus | cook\_id, date (bekor qilinmaganlar orasida unique (cook\_id, date): kuniga bitta menyu), deadline\_at, delivery\_from, delivery\_to, status (draft, scheduled, open, closed, delivered, cancelled), sell\_mode (separate, sets, mixed; standart separate; 17-qadam), publish\_at, closed\_at, close\_failures (ketma-ket yopilmagan urinishlar), last\_close\_error | Kunlik menyu |
| daily\_menu\_items | menu\_id, dish\_id, set\_id (17-qadam: ikkalasidan aniq bittasi to'lgan, CHECK; `dish_id` NULL bo'lishi mumkin), listed (boolean, standart true; `false` — yashirin porsiya qatori, 17-qadam), price, portion\_limit, sold\_count, sold\_out; unique (menu\_id, dish\_id) va unique (menu\_id, set\_id), ikkalasi qisman indeks | Menyudagi taom yoki set |
| daily\_menu\_set\_items | cook\_id, menu\_item\_id (set qatori), dish\_id, qty; unique (menu\_item\_id, dish\_id) | Set tarkibining menyudagi nusxasi: qator yozilganda katalogdan ko'chadi va o'zgarmaydi (17-qadam) |
| menu\_posts | cook\_id, menu\_id, group\_id, status (pending, posted, failed), message\_id (posted bo'lganda), posted\_at, error, last\_edited\_at, attempts, next\_attempt\_at, last\_text, has\_photo, edits\_stopped\_at; unique (menu\_id, group\_id) | Menyuning guruhdagi posti: e'lon nishoni va yuborilgan xabar |
| orders | cook\_id, menu\_id, cook\_customer\_id, address\_id, address\_snapshot (jsonb: buyurtma paytidagi manzil maydonlari), status, subtotal, delivery\_fee, discount, total, payment\_method (cash, card), paid\_status, comment, delivered\_at, created\_by, client\_request\_id (unique) | Buyurtma |
| order\_items | order\_id, menu\_item\_id, qty, unit\_price, line\_total | Buyurtma qatorlari (menyu qatori taom yoki set bo'lishi mumkin; set tarkibi `daily_menu_set_items`dan o'qiladi) |
| delivery\_terms | cook\_id (unique), mode (free/fixed/distance/taxi), fixed\_fee, base\_fee, per\_km\_fee, max\_radius\_km numeric(4,1), kitchen\_lat/lng, free\_from\_subtotal, free\_from\_portions, free\_within\_km, pickup\_enabled, pickup\_text, pickup\_landmark, pickup\_note, pickup\_lat/lng, configured\_at, created\_at, updated\_at | Oshpazning yetkazish shartlari (19-qadam); `orders`ga `fulfillment`, `delivery_km`, `customer_pays_driver`, `ready_at`, `address_id` null (olib ketish) |
| legacy\_bonus\_rules, legacy\_bonus\_applications | (eski `bonus_*`, EF'da yo'q) | 19-qadamgacha bo'lgan bonus tarixi; keyingi release'da o'chiriladi |
| ledger\_entries | cook\_id, cook\_customer\_id, type (order\_charge, payment, adjustment, refund — manfiy, faqat buyurtmaga; 10-qadam), amount, order\_id, payment\_id, created\_by; unique (order\_id) type = order\_charge; unique (payment\_id, order\_id) type = payment (10-qadam; buyurtmaga bir nechta qisman to'lov) | To'lovlar daftari (to'lanmagan summa); faqat qo'shiladi |
| payments | cook\_id, cook\_customer\_id, amount, method (cash, card, click, payme), external\_id, status (confirmed, pending), courier\_link\_id, order\_id (13-qadam: kuryer naqdi shu buyurtmaga; pending faqat kuryerniki — `courier_link_id` va `order_id` bilan, buyurtmaga bitta pending), note, created\_by, client\_request\_id (10-qadam; unique (cook\_id, client\_request\_id) NULL bo'lmasa); indeks (cook\_customer\_id, created\_at) | Mijoz to'lovlari |
| payment\_receipts | cook\_id, cook\_customer\_id, order\_id, status (pending, confirmed, rejected), amount\_at\_upload (buyurtma summasi yuklangan paytda), confirmed\_amount (tasdiq paytidagi buyurtma summasi; NULL — tasdiqlanmagan), card\_last4, card\_holder (yuborilgan paytdagi oshpaz kartasi), reject\_reason (≤ 200), decided\_at, decided\_by (`users`), payment\_id (yopilganda yoki yopilgandan keyin tasdiqlanganda yozilgan `payments`; takror to'lov bo'lmaganda NULL), object\_key (R2 yopiq bucket'idagi shifrlangan obyekt), key\_id (shifrlash kaliti versiyasi), size\_bytes, uploaded\_by, client\_request\_id (unique (cook\_id, client\_request\_id)), created\_at; qisman unique (order\_id) status in (pending, confirmed); indeks (order\_id), (created\_at) | Karta chekining urinishlari (16-qadam); rasm baytlari bazada yo'q; 90 kundan keyin qator o'chadi |
| receipt\_deletions | object\_key (unique), created\_at, attempts, next\_attempt\_at, last\_error | R2'dan o'chirilishi kerak bo'lgan chek obyektlari navbati (16-qadam; platforma jadvali, `cook_id` yo'q, kalitda shaxsiy ma'lumot yo'q) |
| plans | name, monthly\_price, per\_order\_price, trial\_days, active | Platforma tariflari |
| invoices | cook\_id, period\_start, period\_end, amount, status, due\_at, paid\_at, method (cash, card, click, payme, uzum, alif, paylov, uzqr); unique (cook\_id, period\_start) | Oshpazga hisob-faktura |
| invoice\_payment\_orders | cook\_id, invoice\_id, attempt, external\_id (unique, `<prefiks>-inv-<id>[-r<n>]`), wlcm\_order\_id (unique), amount, status (creating, open, paid, unapplied, cancelled, failed, unknown), last\_provider, provider, payment\_id, paid\_at; bitta hisob-fakturaga bitta jonli (`creating`/`open`) qator | Hisob-fakturaning WLCM buyurtmasi (19c-qadam) |
| courier\_links | cook\_id, menu\_id, courier\_name, address\_ids (null = hammasi), token (unique; bekor qilinganda NULL), expires\_at, started\_at, revoked\_at | Kuryer havolalari; o'chirilmaydi |
| events | cook\_id, user\_id, type, payload (jsonb) | Analitika hodisalari |
| bot\_errors | cook\_id, bot\_id, chat\_id, method, error\_code, description, resolved\_at | Telegram xatolari; 90 kun turadi |
| audit\_log | actor\_type (owner, support, cook, courier, system), actor\_user\_id, courier\_link\_id, cook\_id, impersonating\_cook\_id, action, entity, entity\_id, before, after, reason | Admin harakatlari va pulga oid o'zgarishlar |
| broadcasts | text, audience (jsonb: hamma, faol, sinovdagi, qarzdor), status (draft, sending, sent; standart draft), tested\_at, tested\_text\_hash (SHA-256: test aynan shu matn uchun), started\_at, recipient\_count (yuborishda qotiriladi), sent\_count, failed\_count, created\_by (NULL bo'lishi mumkin: admin o'chirilsa NULL, `ON DELETE SET NULL`) | Oshpazlarga xabarnoma (14-qadam) |
| message\_templates | key, lang, text, cook\_id (null = umumiy) | Bot matnlari; umumiy matnlarning standarti kod katalogida (`DefaultTemplates`, 15-qadam) |
| settings | key, value (jsonb) | Platforma sozlamalari |
| phone\_verification\_requests | user\_id, bot\_id, expires\_at, verified\_at; unique (user\_id, bot\_id) | Telefon tasdig'ini kutish holati (10 daqiqa); tasdiq bot webhook'idagi contact xabaridan |
| location\_requests | user\_id, bot\_id, expires\_at, lat, lng, received\_at, created\_at; unique (user\_id, bot\_id) | Joylashuvni bot orqali yuborishni kutish holati (10 daqiqa; xarita ishlamaganda zaxira yo'l, mijoz va oshpaz uchun; platforma jadvali, `cook_id`siz; eskirganlari tozalanadi; 9-qadam) |
| cook\_registrations | user\_id (unique), step (name, phone, district, photo), source, invite\_token, display\_name, phone (E.164), district | Platforma botida davom etayotgan oshpaz ro'yxatdan o'tishi |
| bot\_creation\_requests | cook\_id, creator\_telegram\_id, suggested\_username, expires\_at, used\_at | "Botimni yaratish" havolasi berilgan odam; bot faqat shu orqali bog'lanadi |
| cook\_bot\_setup\_steps | cook\_id, cook\_bot\_id, kind (webhook, name, description, short\_description, photo, commands, menu\_button, settings), done\_at, attempts, next\_attempt\_at, last\_error; unique (cook\_bot\_id, kind) | Botni sozlash qadamlari |
| group\_link\_tokens | cook\_id, token (unique), revoked\_at | `startgroup=g_<token>` havolasi tokeni |
| outbox\_messages | bot\_id, chat\_id, method, payload (jsonb), attempts, next\_attempt\_at, sent\_at, failed\_at, last\_error, fallback\_bot\_id (oshpaz xabari: 403 yoki 401 da shu botga ko'chadi; ko'chgach NULL), failure\_alert, alert\_key, expires\_at (shundan keyin yuborilmaydi) | Telegram'ga yuboriladigan chaqiruvlar (transactional outbox); `next_attempt_at` yuborilayotgan qatorda sender ijarasining oxiri; tugagan qatorlar 30 kun turadi, `alert_key`lilari o'chirilmaydi (bir marta yuborish izi) |
| telegram\_updates | bot\_id, update\_id (birgalikda PK), kind, created\_at | Qabul qilingan update'lar: har biri bir marta ishlanadi; tanasi saqlanmaydi, 7 kun turadi |
| impersonation\_sessions | admin\_user\_id (`admin_users`; `ON DELETE CASCADE`), cook\_id, reason (3–500 belgi), can\_write, code\_hash (SHA-256, unique), code\_expires\_at (60 soniya), code\_used\_at, expires\_at (30 daqiqa), ended\_at, created\_at | Oshpaz nomidan kirish sessiyasi; platforma jadvali (tenant filtrsiz); kodning o'zi saqlanmaydi (14-qadam) |
| webhook\_checks | bot\_id (PK), cook\_id (platforma boti uchun NULL), checked\_at, pending\_update\_count, last\_error\_at, last\_error\_message, url\_matches, check\_error | WebhookHealthCheck'ning har bot bo'yicha oxirgi natijasi; karta va monitoring shundan o'qiydi; platforma jadvali (14-qadam) |
| alert\_throttles | key (PK, masalan `webhook:<botId>`), sent\_at | Ma'lum oraliqda bir martadan ko'p yuborilmaydigan owner ogohlantirishlari (8-qadam) |

`orders`da (menu\_id, cook\_customer\_id) juftligi bekor qilinmagan buyurtmalar orasida unique bo'ladi. 14-qadamda `audit_log (created_at)` va `bot_errors (created_at)` indekslari qo'shildi. Yangi tashqi kalitlarning o'chirish qoidasi: `impersonation_sessions.admin_user_id` — CASCADE, `broadcasts.created_by` — SET NULL (modeldagi qolgan hamma tashqi kalit `Restrict`; `ModelConventionTests` shu ikki istisnoni sanaydi). `settings` kalitlari (14-qadam, "Sozlamalar" sahifasida): `trial_days` (1–90, standart 14; kattasi 90 deb o'qiladi), `default_work_days` (standart dushanba–juma), `nightly_report_time` (`"HH:mm"`, standart 21:00) va `invoice_due_days` (1–60, standart 7; 11-qadamda "Billing"da edi).

`events.type` qiymatlari: menu\_published, order\_created, order\_cancelled, menu\_closed, summary\_sent, payment\_marked, receipt\_uploaded, receipt\_confirmed, receipt\_rejected, cook\_registered, group\_linked, group\_unlinked.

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
| O'rtacha chek | GMV / buyurtmalar soni, butun so'mga pastga; buyurtma 0 bo'lsa 0 |
| Sotuv (oshpaz hisoboti) | GMV, menyu sanasi bo'yicha (`v_cook_daily_stats`); refund sotuvdan ayirilmaydi — bekor qilingan buyurtma o'zi chiqib ketadi (12-qadam) |
| Tushum (oshpaz hisoboti) | Σ `payment` − Σ qaytarilgan (`refund` yozuvlari manfiy, ya'ni Σ `payment` + Σ `refund`), ledger yozuvi yozilgan Toshkent kuni bo'yicha; `order_charge` va `adjustment` pul emas (12-qadam) |
| Qaytarilgan | Davrdagi `refund` yozuvlari summasi (musbat ko'rsatiladi) |
| To'lanmagan summa | Oshpaz mijozlari `CustomerDebt.Total` yig'indisi (`max(0, −ledger)`), hozirgi holat |
| Hafta | Dushanba 00:00 – yakshanba 23:59 Toshkent; oy — kalendar oyi |
| Unikal mijozlar | Davr ichidagi turli `cook_customer_id`lar soni |
| MRR | active va past\_due oshpazlar bo'yicha: monthly\_price + per\_order\_price × oxirgi 30 kun buyurtmalari |
| Ketib qolish xavfi | trial yoki active oshpaz 2 ketma-ket ish kuni menyu chiqarmagan |
| Sinovdan to'lovga o'tish | Oy ichida sinovi tugab active bo'lgan oshpazlar / shu oyda sinovi tugagan oshpazlar |

MVP muvaffaqiyat mezoni: 2 hafta ichida kamida 2–3 oshpaz haftalik faol bo'lsa va kamida bittasi to'lashga rozi bo'lsa.

## Background job'lar va texnik talablar

Platformaning yuragi — deadline'ni yopadigan job. U har daqiqada ishlaydi va har bir menyu uchun alohida tranzaksiyada menyuni yopadi, ledger'ga buyurtma yozuvlarini (`order_charge`) yaratadi.

| Job | Qachon | Nima qiladi | Takrorlanmaslik |
| --- | --- | --- | --- |
| PublishScheduledMenus | Har 5 soniya (BackgroundService, e'londa darhol) | `publish_at` vaqti kelgan menyularni ochadi va `pending` postlarni guruhlarga yuboradi | Faqat `pending` qator yuboriladi; (menu\_id, group\_id) unique |
| CloseDeadlines | Har daqiqa (Hangfire) | Deadline o'tgan menyuni yopadi, ledger yozadi, xulosani oshpazga yuboradi (oshpaz boti, zaxira: platforma boti), postni yangilaydi | `FOR UPDATE SKIP LOCKED`, holat open → closed bir marta; ledger uchun unique indekslar |
| UpdateMenuPosts | Har 30 soniya (BackgroundService; menyu yopilganda darhol) | O'zgargan menyular postidagi hisoblagichni yangilaydi; yopilgan menyu postini "Qabul yopildi" qiladi; har aylanish davomiyligi o'lchanadi (15-qadam, pastda) | Faqat o'zgarish bo'lsa; yopilish bir marta (`closed_shown_at`) |
| NightlyOwnerReport | Har kuni 21:00 (`settings.nightly_report_time`; Hangfire har daqiqa tekshiradi) | Owner-botga hisobot | Sana bo'yicha bir marta (`alert_key`) |
| GenerateInvoices (11-qadam) | Har kuni 03:00 (o'tgan oy uchun; amalda 1-sanada yaratadi, tushib qolsa keyingi kuni) | Oshpazlarga hisob-faktura | unique (cook\_id, period\_start) |
| TrialAndDueChecks (11-qadam) | Har kuni 09:00 | Sinov va to'lov muddatlari, holat o'tishlari | Har bir o'tish bir marta |
| WebhookHealthCheck | Har 5 daqiqa | `getWebhookInfo`, platforma boti va har bir faol oshpaz boti bo'yicha, natijani `webhook_checks`ga yozadi (14-qadam), muammo bo'lsa ogohlantirish. Topganini tuzatadi: boshqa manzilga qaragan webhook qayta o'rnatiladi, rad etilgan token bilan bot `token_revoked` bo'ladi, `has_main_web_app` qayta o'qiladi (oshpaz Main Mini App'ni BotFather'da keyin yoqqan bo'lishi mumkin) | Bot bo'yicha 30 daqiqada, boshqa manzilga qaragan webhook uchun 6 soatda bir marta (`alert_throttles`) |
| RefreshStatsView | Har 5 daqiqa | `REFRESH MATERIALIZED VIEW CONCURRENTLY` | — |
| CleanupExpiredLinks | Har kuni 04:00 | Eskirgan taklif havolalarini o'chiradi; eskirgan kuryer havolasini o'chirmaydi, tokenini bekor qiladi (`token` = NULL, `revoked_at`) | — |
| CleanupBotHistory | Har kuni 04:15 | Bot tarixini o'chiradi: tugagan `outbox_messages` 30 kundan keyin (`alert_key`lilari qoladi), `bot_errors` 90 kundan, `telegram_updates` 7 kundan keyin; 5000 tadan bo'lib | Qayta ishga tushirsa ham zarar yo'q |
| PurgeExpiredReceipts (16-qadam) | Har kuni 04:30; navbat har 10 daqiqada | Yuklangandan 90 kun o'tgan `payment_receipts` qatorlarini o'chiradi va obyekt kalitlarini shu tranzaksiyada `receipt_deletions`ga qo'yadi (500 tadan bo'lib); keyin navbatdagi R2 obyektlarini o'chiradi | Qayta ishga tushirsa ham zarar yo'q: o'chgan qator qayta topilmaydi, R2'da yo'q obyekt muvaffaqiyat; xatoda navbat qatori oshib boruvchi kutish bilan qoladi |
| ReceiptStoreCheck (16-qadam follow-up, 2026-12-08) | Har 10 daqiqa | Cheklar bucket'iga kichik sinov obyektini yozadi, o'qiydi va o'chiradi (`_probe/`); `receipt_deletions`da bir kundan eski qator bormi, tekshiradi. Muammo bo'lsa owner'larga `owner.receipts_unavailable` (sabab: amal va S3 kodi, masalan `Put: AccessDenied`; bucket nomi va kalit yo'q) va job "Failed" bo'ladi (Monitoring sahifasida sababi bilan). Cheklar sozlanmagan bo'lsa hech narsa qilmaydi | Ogohlantirish 6 soatda bir marta (`alert_throttles`, `receipts:store`) |
| WlcmReconcile (19c-qadam) | Har 10 daqiqa (faqat WLCM yoqilgan bo'lsa) | Ochiq WLCM buyurtmalarini tekshiradi: webhook'i kelmagan to'lovni yozadi, qo'lda yopilgan hisob-fakturaning buyurtmasini WLCM'da bekor qiladi, WLCM bekor qilganini yopadi, eski `creating` qatorni `unknown` qiladi. WLCM hamma chaqiruvni rad etsa yoki 401/403 bersa run fail bo'ladi va owner'larga ko'pi bilan 6 soatda bir `owner.wlcm_unavailable` | To'lov yozuvi compare-and-set; owner ogohlantirishlari `alert_key` va `alert_throttles` bilan |
| DeadlineReminders | Har daqiqa (Hangfire) | 30 daqiqa qolganda oshpazga joriy holat (oshpaz boti, zaxira: platforma boti), 15 daqiqa qolganda eslatmani yoqqan, `can_message` va shu menyuda buyurtmasi yo'q mijozlarga oshpaz botidan xabar | Menyu va xabar turi bo'yicha bir marta (`daily_menus.cook_reminder_sent_at`, `customer_reminder_sent_at`) |
| NightlyBackup (Production deploy) | Har kuni 03:30 | pg\_dump → age bilan shifrlash (serverda faqat recipient) → serverdagi zaxira papkasi (`Backup:Directory`); 7 kundan eskilari o'chiriladi (eng oxirgisi hech qachon); `Backup:Mirror:Target` berilgan bo'lsa ikkinchi joyga rsync (SSH, faqat yozish); `Backup:Offsite:Bucket` berilgan bo'lsa R2'dagi yopiq zaxira bucket'iga yuklanadi (fayl nomi bilan; eskilarini bucket'ning lifecycle qoidasi o'chiradi). Muvaffaqiyatsiz bo'lsa owner'ga `owner.backup_failed` (sana bo'yicha bir marta), ikkinchi joyga yetmasa `owner.backup_mirror_failed`, R2'ga yuklanmasa `owner.backup_offsite_failed` (har biri 6 soatda bir marta; biri ikkinchisini to'xtatmaydi), job "Failed". Deploy oldidan xuddi shu zaxira `backup` CLI buyrug'i bilan olinadi va R2'ga yuklanadi (yuklanmasa faqat ogohlantirish: deploy to'xtamaydi). Karta cheklarining rasmlari (16-qadam) bazada yo'q: zaxiraga kirmaydi | Sana bo'yicha bitta fayl |
| ResourceCheck (Production deploy) | Har 5 daqiqa (faqat `Monitoring:Resources:Enabled`) | Server RAM'i (`/proc/meminfo`, `MemAvailable`) yoki diski 80% dan oshsa owner'ga ogohlantirish; oxirgi zaxira 26 soatdan eski bo'lsa ham | Har biri 6 soatda bir marta (`alert_throttles`: `resources:ram`, `resources:disk`, `backup:stale`) |

Hangfire'da eng qisqa takrorlanish 1 daqiqa, shuning uchun UpdateMenuPosts va PublishScheduledMenus oddiy `BackgroundService` bo'ladi. Hangfire jadvallari PostgreSQL'ning `hangfire` sxemasida; cron UTC'da (Toshkent doimiy +05:00), scheduler 5 soniyada bir tekshiradi. "Qabulni hozir yopish" menyuni shu so'rovning o'zida, job bilan bir xil yo'l bilan yopadi.

**Menyu e'loni.** Menyu e'lon qilinganda (darhol yoki `publish_at` bo'yicha) tanlangan har bir guruh uchun `menu_posts`da `pending` qator yaratiladi. PublishScheduledMenus shu qatorlarni yuboradi: muvaffaqiyatli bo'lsa `posted` (`message_id`, `posted_at`), xato bo'lsa `failed` va `error`. E'londan keyin qo'shilgan guruhga ham shu yo'l bilan: qulflar e'londagidek (oshpaz `FOR SHARE` → menyu `FOR UPDATE`), menyu ochiq bo'lsa post darhol, rejalashtirilgan bo'lsa ochilganda ketadi.

**UpdateMenuPosts kuzatuvi (15-qadam; postlarni parallel yangilash o'rniga).** Har aylanish davomiyligi log'ga yoziladi: postli aylanish Information (postlar soni va millisekund), bo'sh yoki xato bergan aylanish Debug (aks holda kuniga 2880 ta bo'sh qator), 20 soniyadan (`MenuPosts:SlowCycleWarning`) uzun aylanish Warning. Ketma-ket 3 ta sekin aylanishdan keyin Sentry'ga bitta ogohlantirish ketadi (Warning, doimiy matn, faqat raqamlar: postlar soni, davomiylik, chegara, ketma-ket aylanishlar; post, chat yoki menyu id'si yo'q) va oddiy aylanish bo'lmaguncha boshqasi ketmaydi (jarayon xotirasida). DSN bo'lmasa faqat log qoladi. Maqsad: postlarni parallel yangilash (backlog: birinchi oshpazlar talabiga qarab) qachon kerakligini raqam bilan bilish.

**CloseDeadlines xatolari.** Har bir menyu alohida tranzaksiyada yopiladi: bitta menyuning xatosi qolganlarini to'xtatmaydi. Xato Sentry'ga yoziladi, menyuning `close_failures` hisoblagichi oshadi va `last_close_error` saqlanadi; muvaffaqiyatli yopilganda hisoblagich nolga qaytadi. Bitta menyu 3 marta ketma-ket yopilmasa, owner'ga bir marta ogohlantirish ketadi. Xato bergan menyu shu aylanishda qayta olinmaydi, keyingi daqiqada qayta uriniladi. Buyurtma tranzaksiyasi menyuni `FOR SHARE` bilan ushlab turgan bo'lsa, job uni o'tkazib yuboradi (SKIP LOCKED) va keyingi aylanishda yopadi.

**Kuryer havolalari** o'chirilmaydi: naqd pulni qaysi kuryer olgani `payments.courier_link_id` orqali tarixda qoladi. Eskirgan havolaning faqat tokeni bekor qilinadi.

**Texnik talablar**

- **Vaqt**: hamma hisob Asia/Tashkent (UTC+5) bo'yicha.
- **Pul**: butun so'm, `bigint`; kasr sonlar ishlatilmaydi.
- **Takroriy so'rov**: buyurtma `client_request_id` (UUID) bilan yuboriladi, takroriy so'rov o'sha buyurtmani qaytaradi (parallel kelgan takroriy so'rov ham; oxirgi porsiyani birinchi so'rov olgan bo'lsa ham "tugadi" emas, o'sha buyurtma). Shu mijozning shu menyudagi boshqa `client_request_id` bilan kelgan ikkinchi buyurtmasi 409 oladi ("Mijoz Mini App'i" → "Qoidalar").
- **Bir vaqtda ikki saqlash** (qo'sh bosish, ikki qurilma): yetkazish shartlari, guruh sozlamasi va bot matni birinchi marta parallel saqlansa ham ikkala so'rov o'tadi; qator bitta, keyingisining qiymatlari qoladi.
- **Buzuq so'rov**: JSON ro'yxatidagi `null` element va matndagi NUL belgisi (`\u0000`) hamma endpoint'da 400 oladi, 500 emas: qoida bitta joyda, JSON o'qilganda.
- **Porsiya limiti** bitta atomik so'rov bilan: `UPDATE daily_menu_items SET sold_count = sold_count + @qty WHERE id = @id AND (portion_limit IS NULL OR sold_count + @qty <= portion_limit)`. 0 qator o'zgarsa, taom "tugadi". Set sotilganda bitta buyurtma o'zgarishining hamma qatorlari (set, uning taomlari, alohida taomlar) `menu_item_id` bo'yicha qo'shilib, id tartibida shu so'rov bilan olinadi ("Setlar" → "Porsiya hisobi").
- **Deadline** serverda tekshiriladi; Mini App'dagi taymer faqat ko'rsatish uchun.
- **Tranzaksiyalar**: buyurtma, uning qatorlari va `sold_count` bitta tranzaksiyada; deadline yopish va ledger ham bitta tranzaksiyada (har bir menyu uchun alohida).
- **Menyu taomiga yozuv** (15-qadam): taom qo'shish, `PATCH`, o'chirish va qoralama yoki rejalashtirilgan menyuning `PUT`i bitta tranzaksiyada: `lock_timeout` 5 soniya → menyu `FOR UPDATE` → holat qulfdan keyin tekshiriladi → taom. E'lon menyuni qulflab turganda kelgan yozuv kutadi va e'londan keyin 409 oladi (`price_locked`, `menu_published`, yopilgan menyuda `menu_closed`); qulf 5 soniyadan uzoq ushlansa 409 `menu_busy` (Mini App matni bilan), 500 emas. E'lon: oshpaz `FOR SHARE` → menyu `FOR UPDATE`; e'lon tranzaksiyasida Telegram'ga tarmoq so'rovi yo'q (`menu_posts` `pending` → commit → yuboruvchi).
- **Indekslar**: orders (cook\_id, created\_at), orders (menu\_id), daily\_menus (status, deadline\_at), events (cook\_id, created\_at), ledger\_entries (cook\_customer\_id), payment\_receipts (order\_id) qisman unique va (created\_at) — saqlash muddati job'i uchun.
- **Tezlik**: Mini App 4G'da 2 soniyadan tez ochiladi, asosiy JS bundle gzip'da 250 KB dan kichik (lazy xarita chunk'i alohida, 300 KB gacha; "Manzillar va xarita"), API javoblarining p95 qiymati 300 ms dan past.
- **Rasmlar**: yuklash 10 MB gacha; faqat JPEG, PNG, WebP (Mini App fayl tanlashda shularni so'raydi, iPhone HEIC'ni JPEG'ga o'giradi); piksel chegarasi sarlavhadan, dekodlashdan oldin: oddiy (baseline) JPEG va WebP 100 MP (kichik o'lchamda dekodlanadi), PNG va progressive JPEG 40 MP (to'liq o'lchamda dekodlanadi); EXIF orientation piksellarga qo'llanadi; EXIF/GPS, XMP, IPTC, ICC to'liq o'chiriladi; eng uzun tomoni 800 px WebP; bir vaqtda ko'pi bilan 2 ta rasmga ishlov beriladi. Telegram'ga R2'dagi WebP'dan JPEG qilib yuboriladi. Karta cheklari alohida yo'ldan o'tadi (16-qadam): chegaralar va EXIF qoidasi bir xil, lekin eng uzun tomoni 1600 px, rasm R2'ning alohida yopiq bucket'iga faqat AES-256-GCM bilan shifrlanib yoziladi (`IReceiptStore`, `ReceiptCipher`; testlarda xotiradagi soxta saqlagich) va xatoda kod 503 `receipts_unavailable`. Testlarda R2 o'rniga soxta saqlagich; dev uchun alohida `preppa-dev` bucket, unga qarshi bitta integratsion test (kalit bo'lmasa, masalan CI'da, skip); MinIO ishlatilmaydi. R2 sozlanmagan bo'lsa ham, R2 chaqiruvi xato bersa ham (S3 xatosi, tarmoq, timeout) rasm yuklash 503 `images_unavailable` qaytaradi, 500 emas, bazadagi rasm o'zgarmaydi; botni sozlashdagi rasm qadami R2 xatosida o'tkazib yuborilmaydi, keyinroq qayta uriniladi (15-qadam).
- **Til**: o'zbek (lotin), rus va ingliz (18-qadam); interfeys matnlari i18n fayllarda, bot matnlari `message_templates`da. Rus tarjimasining to'liqligi testlar bilan himoyalangan (15-qadam): Mini App va admin'da ruscha qiymat o'zbekcha bilan bir xil bo'lsa — faqat ruxsat ro'yxatidagi nomlar; komponentlarda `so'm`/`сум` qo'lda yozilmaydi; har umumiy bot shablonining uz va ru matni bor ("Qabul mezonlari" → "Rus tili va backlog"). Inglizcha lug'at va shablonlar ham xuddi shunday himoyalangan ("Qabul mezonlari" → "Ingliz tili"): o'zbekcha bilan bir xil qiymat faqat ruxsat ro'yxatidan, Cyrillic yo'q, komponentlarda `UZS` qo'lda yozilmaydi.
- **Loglar**: har bir so'rovda correlation id, koordinata va manzil matni loglarga yozilmaydi, xatolar Sentry'da, Telegram update'larining izi (tanasisiz) debug uchun 7 kun saqlanadi.
- **Zaxira**: har kecha va har deploy'dan oldin pg\_dump (age bilan shifrlangan), serverda 7 kun saqlanadi, oyiga bir marta egasining kompyuterida tiklab sinaladi (`docs/deploy/DEPLOY.md`).
- **Migratsiyalar**: EF Core migrations, deploy paytida qo'llanadi (production'da `update.sh` alohida `migrate` buyrug'i bilan, eski API ishlab turganda; lokal va test serverida API ishga tushganda). Migratsiyalar orqaga mos: ustunni o'chirish yoki nomini o'zgartirish ikki alohida deploy'da.
- **Muhitlar**: dev (lokal, webhook uchun cloudflared tunnel, alohida test bot) va prod.

## Qabul mezonlari

AI yozgan kodni shu ro'yxat bo'yicha tekshiring: har bir band avtomatik test yoki qo'lda sinov bo'ladi.

**Mijoz**

- [ ] Guruhdagi tugma Mini App'ni shu menyu bilan ochadi (iOS, Android, Desktop).
- [ ] Yangi mijoz telefon va manzilni kiritib, 1 daqiqadan kam vaqtda buyurtma beradi.
- [ ] Deadline'dan 1 soniya keyin yuborilgan buyurtma rad etiladi. (buyurtma servisi 5-qadam; mijoz API'si 6-qadam)
- [ ] Limit 5 porsiya bo'lib, 6 kishi bir vaqtda buyurtma bersa: 5 tasi o'tadi, 1 tasiga "tugadi" deyiladi. (buyurtma servisi 5-qadam; mijoz API'si 6-qadam)
- [ ] Bir xil `client_request_id` bilan ikki marta yuborilgan so'rov bitta buyurtma yaratadi. (buyurtma servisi 5-qadam; mijoz API'si 6-qadam)
- [ ] Oxirgi porsiyaga parallel kelgan takroriy so'rov "tugadi" emas, o'sha buyurtmani oladi; shu mijozning boshqa `client_request_id`li so'rovi 409 va mavjud buyurtma id'sini, boshqa mijoz "tugadi"ni oladi. (audit, 2026-12-22)
- [ ] Buyurtmadan keyin 30 soniya ichida guruh postidagi qolgan porsiyalar yangilanadi (bonus progressi 19-qadamda olib tashlandi). (oshpaz qo'shgan buyurtma bilan 5-qadam; mijoz buyurtmasi bilan 6-qadam)
- [ ] Oshpaz telefon orqali qo'shgan profil, shu odam shu oshpazning Mini App'ini ochib telefonini tasdiqlagach, uning Mini App'dagi profili bilan birlashtiriladi. Tasdiq faqat shu oshpaz botining webhook'iga kelgan contact xabaridan (`contact.user_id` = `from.id`); soxta Mini App callback'i birlashtirmaydi. Boshqa oshpazning botida tasdiqlash bu profilni birlashtirmaydi: A'da tasdiqlansa faqat A'dagi profil birlashadi, B'dagisi B'da tasdiqlangandagina. (3-qadam; oshpaz doirasi 6-qadamda)
- [ ] Yangi mijoz onboarding'ida telefon shu oshpazdagi profil yaratilishidan oldin tasdiqlanadi: oshpaz telefon orqali qo'shgan odam Mini App'ni birinchi marta ochganda uning buyurtmalari va balansi shu profilda qoladi, ikkinchi profil yaratilmaydi. (6-qadam)

**Oshpaz**

- [ ] Bot guruhga qo'shilgandan keyin 1 daqiqa ichida guruh oshpaz panelida ko'rinadi. (4-qadam)
- [ ] Oshpazning o'z botida (u Start bosgan bo'lsa) `/today` bugungi holatni qisqacha, `/summary` joriy xulosani hozir yuboradi; boshqa foydalanuvchining shu buyruqlariga bot javob bermaydi va oshpaz ma'lumoti chiqmaydi; buyruqlar menyusi faqat oshpazning chatida. Platforma botida oshpaz uchun ular bir qatorli havola beradi (oshpaz boti ishlayotgan bo'lsa) yoki zaxira sifatida javobning o'zini beradi. (7-qadam; 2026-12-07 qarori: ish xabarlari oshpazning o'z botida)
- [ ] Oshpaz botini ochib Start bosgach (`/start`, `/start cook`, istalgan xabar, `write_access_allowed`, blokdan chiqarish) `cook_chat_access` yoqiladi va keyingi xulosa, 30 daqiqalik holat, kech va yangi buyurtma xabari, menyu e'lon qilinmagani va guruh xabarlari shu botdan keladi, platforma botidan emas. Boshqa odamning `/start cook`i oshpazga ruxsat bermaydi. (2026-12-07 qarori)
- [ ] Oshpaz botni hali ochmagan bo'lsa, bloklagan bo'lsa (403 yoki `kicked`) yoki token yaroqsiz bo'lsa (401, `token_revoked`), oshpaz xabarlari yo'qolmaydi: platforma botidan keladi, o'sha qatorning o'zi ko'chadi (ikki marta yuborilmaydi), egasiga "yuborilmadi" ogohlantirishi ketmaydi; kuniga bir marta "Botni ochish" tugmali bir qatorli maslahat qo'shiladi. 5xx da odatdagi qayta urinish. 429 da `retry_after` kutiladi, xabarlar tartib bilan. (2026-12-07 qarori)
- [ ] Billing (sinov, hisob-faktura, to'lov muddati, `past_due`), ro'yxatdan o'tish, "Botingiz tayyor" xabari, owner xabarnomasi va owner hisobotlari platforma botidan keladi; ular oshpaz botiga o'tmaydi. (2026-12-07 qarori)
- [ ] "Kechagi menyuni nusxalash" va e'lon qilish birgalikda 1 daqiqadan kam vaqt oladi. (5-qadam)
- [ ] Deadline'dan keyin 1 daqiqa ichida oshpazga (o'z botidan) oshxona, qadoqlash va yetkazish ro'yxatlari keladi. (7-qadam; ishlab turgan Hangfire bilan CI compose smoke testida ham tekshiriladi)
- [ ] Menyu yopilganda buyurtmalarning yetkazish haqi, chegirma va jami o'zgarmaydi (buyurtma berilganda qotgan; 19-qadam). (7-qadam)
- [ ] To'lov belgilansa, balans darhol yangilanadi va buyurtmalar eng eskisidan boshlab "to'landi" bo'ladi. (7-qadam: buyurtma va manzil bo'yicha; 10-qadam: umumiy summa bilan)
- [ ] Umumiy summa bilan to'lov buyurtmalarni eng eskisidan (menyu sanasi, keyin id) boshlab "to'landi" qiladi; summa oxirgi buyurtmani to'liq qoplamasa, u "to'lanmagan" bo'lib qoladi va qoldig'i ko'rinadi; ledger yig'indisi to'lov summasiga oshadi. (10-qadam)
- [ ] Joriy to'lanmagan summadan katta summa rad etiladi (`payment_exceeds_debt`), hech narsa yozilmaydi. (10-qadam)
- [ ] Bir xil `client_request_id` bilan ikki marta (parallel ham) yuborilgan to'lov bitta `payments` qatori va bitta taqsimot yaratadi; ikkinchi javob birinchisi bilan bir xil. (10-qadam)
- [ ] Oshpaz ro'yxati, mijoz kartasi va hisobot bir xil to'lanmagan summani ko'rsatadi (`max(0, −ledger)`); mijozning "To'lanmagan"i undan faqat kuryer kiritgan, oshpaz hali tasdiqlamagan naqdni ayiradi. (10-qadam; 2026-12-07/08)
- [ ] Yopilgan menyudagi buyurtma tahrirlansa: ledger'ga `eski − yangi` farqi adjustment sifatida yoziladi, eski yozuv o'zgarmaydi, buyurtmaning chegirma/yetkazish haqi va turi saqlanadi, manzil o'zgarmaydi, mijozga (agar `can_message`) xabar ketadi. To'langan buyurtma ko'paysa — yana "to'lanmagan" bo'ladi; to'langanidan kamaysa — ortig'i `refund` bilan qaytariladi. (10-qadam)
- [ ] Yopilgan menyuga buyurtma menyu sanasidan keyingi kun oxirigacha qo'shiladi, buyurtmalari 7-kun oxirigacha o'zgaradi va bekor qilinadi (Toshkent kuni); keyin 409 `menu_finished`, panelda tugma yo'q, to'lov esa yoziladi. Takrorlangan `client_request_id` va takroriy bekor qilish muddatdan keyin ham avvalgi natijani qaytaradi. (audit, 2026-12-22)
- [ ] Oshpaz bitta telefonni bir vaqtda bir necha marta qo'shsa (qo'sh bosish, ikki qurilma) bitta mijoz profili yaratiladi, qolgan so'rovlar 409 `customer_exists` va o'sha mijozning id'sini oladi. (audit, 2026-12-22)
- [ ] Yetkazish shartlari, guruh manzillari yoki bot matni bir vaqtda ikki marta saqlansa, ikkala so'rov ham o'tadi va bitta qator qoladi. (audit, 2026-12-22)
- [ ] Telegram 429 (`retry_after`) bo'lsa xabar shu muddatdan keyin qayta uriniladi va bir marta yetib boradi; 403 bo'lsa `can_message` o'chadi va qayta yuborilmaydi. (10-qadam)
- [ ] Yopilgan menyudagi to'langan (to'liq yoki qisman) buyurtma bekor qilinsa yoki to'langanidan kamaytirilsa, ortig'i shu tranzaksiyada `refund` bilan mijozga qaytariladi; oshpaz tasdiqda "X so'm mijozga qaytariladi"ni ko'radi, mijoz xabarida summa bor; takroriy bekor qilish ikkinchi refund yozmaydi. (10-qadam)
- [ ] Tasodifiy to'lov, tahrir va bekor qilish ketma-ketligidan keyin: ledger yig'indisi = −Σ(faol buyurtma summalari) + Σ(to'lovlar) + Σ(refund'lar); mijoz balansi hech qachon musbat emas (kredit yo'q); har buyurtmada 0 ≤ to'langan ≤ summa, bekor qilinganida to'langan = 0; to'lanmagan buyurtmalar qoldiqlari yig'indisi = ledger qarzi. (10-qadam, invariant testi)
- [ ] Mini App'da oshpaz "Mijozlar"ni 390 va 360 px da gorizontal aylanishsiz ochadi; kontrollar 44 px. (10-qadam)
- [ ] Hisobotdagi bugungi va 7 kunlik sotuv va buyurtmalar admin panelning shu oshpaz uchun raqamlari bilan bir xil (bitta view). (12-qadam)
- [ ] Tushum faqat `payment` va `refund` yozuvlaridan, pul olingan Toshkent kuni bo'yicha (19:00 UTC — ertasi kun; yakshanba 23:59 — o'tgan hafta; oy almashuvi); to'langan buyurtma bekor qilinsa: sotuvdan chiqadi, refund kuni tushum manfiy, haftasi 0. (12-qadam)
- [ ] Faqat yopilgan menyular bo'lsa: Σ sotuv − Σ tushum = −Σ ledger; taomlar summasi = buyurtmalar subtotal'i, manzillar summasi = sotuv; to'lanmagan summa = mijozlar ro'yxatidagi jami (tasodifiy ketma-ketlik invarianti). (12-qadam)
- [ ] Hisobotda boshqa oshpazning taomi, manzili yoki mijozi ko'rinmaydi; shaxsiy manzillar faqat bitta nomsiz qatorda. (12-qadam)
- [ ] "Hisobotlar" 390 va 360 px da gorizontal aylanishsiz; davr qatorlari va Kun/Hafta/Oy 44 px. (12-qadam)
- [ ] Menyu e'lon qilinganda tanlangan har bir guruh uchun `menu_posts`da `pending` qator yaratiladi. (4–5-qadam)
- [ ] E'lon qilingan menyuga guruh qo'shilsa, post faqat posti yo'q guruhga chiqadi: takroriy va parallel so'rov ikkinchi post yozmaydi; qabul yopilgan menyuda 409 `menu_closed`, bot yo'q yoki begona guruhda (bo'sh ro'yxatda ham) 400 `invalid_groups`, bloklangan oshpazda 409 `cook_suspended`. (audit, 2026-12-22)

**Setlar (17-qadam)**

- [ ] Oshpaz set tuzadi (nom, 2+ porsiyali tarkib, taom soni 1–9, narx); tejash alohida yig'indidan hisoblanadi va saqlanmaydi; narx yig'indidan yuqori bo'lsa formada ogohlantirish, saqlash o'tadi. Arxivdagi taom tarkibga qo'shilmaydi (`dish_archived`).
- [ ] Setlar boshqa oshpazga ko'rinmaydi (izolyatsiya testlari: katalog, menyu qatori, tarkib nusxasi, `GET/PUT` boshqa oshpazning id'si bilan 404).
- [ ] "Non va boshqa" (`other`) kategoriyali taom saqlanadi, mijoz menyusida kategoriyalarning oxirida turadi; uz va ru matni bor, bazadagi CHECK uni qabul qiladi.
- [ ] `separate` menyu setni rad etadi; `sets` menyuga alohida sotiladigan taom qo'shilsa 400 `dishes_not_allowed`, lekin tarkibidagi taomlarning yashirin qatorlari (`listed = false`) saqlashda o'zi yoziladi (katalog narxi, ixtiyoriy limit); `mixed`da ham alohida belgilanmagan tarkib taomlari yashirin qator oladi; `mixed` e'loni kamida bitta set va kamida bitta `listed` taomni talab qiladi (`mixed_needs_both`; yashirin qator yetarli emas); xato kodlari (`sets_not_allowed`, `dishes_not_allowed`, `mixed_needs_both`) uz va ru matni bilan.
- [ ] Sotuv usuli faqat qoralama va rejalashtirilgan menyuda o'zgaradi; e'londan keyin `PUT` usulni o'zgartirsa 409 `mode_locked`. E'londan keyin set qo'shish, set va yashirin taom limitini (sotilgandan pastga emas) o'zgartirish va "tugadi" belgilash mumkin; set narxini, yashirin taom narxini o'zgartirish, setni o'chirish va `listed`ni `false`ga qaytarish 409.
- [ ] Menyuga qo'shilgan setning tarkibi qator yozilgan paytdagi nusxa: katalogda set keyin o'zgartirilsa yoki tarkibdagi taom arxivlansa, e'lon qilingan menyu va undagi buyurtmalar o'zgarmaydi; tarkibida arxivdagi taom bor setni yangi menyuga qo'shish 400 `set_has_archived_dish`.
- [ ] `mixed` menyuda palov limiti 20 bo'lib, 12 ta set (har birida 1 palov) va 8 ta alohida palov bir vaqtda buyurtma qilinsa, hammasi o'tadi; 21-porsiya (set bo'lsa ham, alohida bo'lsa ham) rad etiladi va hech narsa o'zgarmaydi (`sold_count` hech qayerda oshmaydi).
- [ ] `sets` menyuda palov limiti 20, ikkita set (har birida 1 palov) bo'lsa, ikkalasidan jami 20 ta o'tadi, 21-chisi rad etiladi va hech narsa o'zgarmaydi. `mixed`da palov faqat set tarkibida (alohida belgilanmagan, `listed = false`, limiti 20) bo'lsa ham xuddi shunday: ikki setdan jami 20, mijoz menyusida va postda palov alohida yo'q. Mijoz API'si va post yashirin qatorni qaytarmaydi.
- [ ] `mixed` qoralamada (yoki e'londan keyin `POST items` bilan) yashirin palovni alohida sotishga qo'yish o'sha qatorni `listed = true` qiladi, ikkinchi qator yozilmaydi (`unique (menu_id, dish_id)`), `sold_count` va limit saqlanadi, narx — yashirin qatordagi katalog narxi. Mijoz endi palovni alohida ko'radi.
- [ ] Oxirgi palov porsiyasini bir vaqtda biri set bilan, biri alohida olsa (`mixed`), yoki ikkita turli set bilan olsa (`sets`), faqat bittasi o'tadi; ikkinchisiga "tugadi" deyiladi, javobda set qatori va sababi bor. Parallel yuk ostida `sold_count` limitdan oshmaydi, qulflanish (deadlock) bo'lmaydi.
- [ ] Tarkibdagi hovuzli taom tugagan yoki oshpaz "tugadi" deb belgilagan bo'lsa, uni o'z ichiga olgan set o'zi "Tugadi" bo'ladi va mijoz menyusida sabab ("Lag'mon tugadi") ko'rinadi — `sets` va `mixed`da bir xil; taom qaytsa set ham qaytadi. Setning o'z limiti tugasa, "Tugadi" sababi `set`.
- [ ] Qoldiq `min(set limiti, har bir hovuzli taom ⌊qoldiq / soni⌋)`; `sets` va `mixed`da tarkibdagi har taomning qatori bor (`listed` true yoki false), shuning uchun hovuz har doim ishlaydi.
- [ ] E'londan keyin yashirin qatori bor taomni alohida sotishga qo'yishda `sold_count` o'zgarmaydi; limit sotilganidan past bo'lsa 409 `limit_below_sold`. Yangi (qatori yo'q, hech qaysi setda yo'q) taom 0 dan boshlanadi.
- [ ] Buyurtma tahririda va bekor qilishda set va tarkibidagi taomlarning porsiyalari birga qaytadi (mijoz deadline'gacha, oshpaz yopilgandan keyin ham); bitta qatorga porsiya yetmasa, butun tahrir rad etiladi. Jami, yetkazish haqi, ledger, `refund` va to'lov holati set bor buyurtmada ham o'zgarishsiz: buyurtma jami bo'yicha.
- [ ] `MenuCloser` set bor buyurtmalar uchun `order_charge`ni jami bo'yicha bir marta yozadi (takror ishga tushganda ikkinchi yozuv yo'q); 16-qadamdagi chek bilan to'langan, set bor buyurtmaning "Summa o'zgargan" ogohlantirishi jami o'zgarganda chiqadi.
- [ ] Mijoz API'si setda `kind`, `components`, `separateSum`, `saving`, `remaining`, `soldOutReason`, menyuda `sellMode` qaytaradi; `listed = false` qatorlar (`sets` va `mixed`) qaytmaydi; yashirin qatorning `menuItemId`si bilan buyurtma 400 `item_not_on_menu`; mijoz buyurtma qatori hamon `{menuItemId, qty}`; "Takrorlash" setni `set_id` bo'yicha bugungi menyudan topadi.
- [ ] Mijoz Mini App'i: `mixed`da tepada Setlar, pastda faqat `listed` taomlar; `sets`da faqat setlar (alohida taomlar yo'q), "Tugadi" sababi taom nomi bilan ("Lag'mon tugadi"); set ekrani; savatda set qatori tarkibi va "Setdan tejadingiz"; buyurtma ekranida tarkib; 390 va 360 px da gorizontal aylanish yo'q, 44 px, uz va ru, yangi ekranlar bundle chegarasida.
- [ ] Oshpaz Mini App'i: Taomlar ekranida "Taomlar | Setlar", set formasi (taom soni stepper, tejash hisobi), menyu formasida sotuv usuli va setlar tanlovi; "Porsiya limitlari" `sets`da (tarkibning hammasi) va `mixed`da (faqat alohida belgilanmagan tarkib taomlari) — ixtiyoriy limit, narx yo'q; e'londan keyin usul tanlovi yo'q, yashirin taomlarda limit va "tugadi" o'zgaradi; telefon buyurtmasida set tanlanadi.
- [ ] Xulosa (Mini App, bot xabari, `/summary`, "Qo'shimcha buyurtma"): "Sotilgan setlar" va "Pishirish uchun jami"; jami = setdagi taomlar + alohida (masalan, 5 Tushlik set va 4 alohida palov → "Palov × 9: Tushlik set 5 · alohida 4"); yashirin qatorli taom (non) ham jamiga kiradi; qadoqlashda set bitta qator va tarkibi bilan.
- [ ] Menyu posti: `mixed`da "Setlar:" va "Alohida taomlar:" (faqat `listed` taomlar; yashirin tarkib kirmaydi), `sets`da faqat setlar ("Alohida taomlar" yo'q), `separate` o'zgarishsiz; set qatori narx, "(qoldi N)" va "— tugadi" bilan, ostida `↳` tarkib qatori; kollaj set rasmidan boshlanadi (yo'q bo'lsa tarkibidagi rasmli taomdan), takrorlanmaydi, 4 tadan ko'p emas; 1024 belgidan oshsa avval tarkib qatorlari, keyin oxirgi qatorlar "…" bilan tushadi, sarlavha va deadline qoladi; matn faqat o'zgarganda tahrirlanadi.
- [ ] "Kechagi menyuni nusxalash" usulni, setlarni (menyudagi narx va limit bilan) va taomlarni ko'chiradi (yashirin tarkib qatorlari ham, `listed = false` va limitlari bilan, `sets` va `mixed`da); arxivdagi set yoki tarkibida arxivdagi taomi bor set tushib qoladi; sotilgan soni va "tugadi" ko'chmaydi.
- [ ] Hisobotlarda "Eng ko'p sotilgan 10"da set alohida qator ("Set" belgisi), taom qatorlari faqat alohida sotuvdan (`listed = false` yashirin qatorlar kirmaydi); sotuv, tushum va to'lanmagan summa o'zgarishsiz.
- [ ] `ModelConventionTests`, `TenantFilterCoverageTests`, `SchemaTests` yangi jadvallarni qamraydi; `dish_id` NULL bo'la oladigan menyu qatorini o'qiydigan hamma joy (buyurtma, xulosa, hisobot, post, admin jadvali, mijoz API'si) set qatori bilan testlangan.

**Platforma va xavfsizlik**

- [ ] A oshpaz tokeni bilan B oshpazning menyusi, buyurtmasi yoki mijozini so'rash 404 qaytaradi. Taom, manzil, yetkazish shartlari va guruh uchun ham (5-qadam; 19-qadam). Mijoz kartasi, to'lovi, limiti va hisob-kitobi uchun ham; mijoz sessiyasi bilan oshpaz endpoint'lari rad etiladi (10-qadam).
- [ ] A oshpaz B mijozining `user_id`si bilan profil yarata ham, profil `user_id`sini o'zgartira ham olmaydi.
- [ ] Mijoz boshqa mijozning (shu yoki boshqa oshpazdagi) buyurtmasini, to'lanmagan summasini va profilini hech bir `/api/customer` endpoint'i orqali ko'ra ham, o'zgartira ham olmaydi: id bilan so'ralsa 404. Yangi endpoint ham shu testga avtomatik tushadi. (6-qadam)
- [ ] Mijoz onboarding'da va profilda faqat Mini App ochilgan guruhga bog'langan umumiy manzillarni ko'radi; boshqa guruhning manzili, mas'ul shaxs va telefon ko'rinmaydi; imzosi soxta guruh havolasi ro'yxat bermaydi. (6-qadam)
- [ ] Soxta `initData` bilan kelgan so'rov 401 qaytaradi.
- [ ] Support roli hisob-fakturani o'zgartira olmaydi (403).
- [ ] Oshpaz nomidan kirish 30 daqiqadan keyin tugaydi (keyingi so'rov 401 `impersonation_ended`), `audit_log`da sababi bilan yozuv qoladi; admin o'chirilsa, roli o'zgarsa yoki "Chiqish" bosilsa ham sessiya darhol tugaydi. (14-qadam)
- [ ] Bir martalik kod ikkinchi marta yoki 60 soniyadan keyin ishlatilsa 400 `invalid_code`, token berilmaydi; ikki parallel almashtirishdan bittasi token oladi. (14-qadam)
- [ ] Faqat-ko'rish sessiyasi har yozuvchi `/api/cook` route'da 403 `impersonation_read_only` oladi va ma'lumot o'zgarmaydi; yangi route ham testga avtomatik tushadi. Taqiqlangan amallar o'zgartirish rejimida ham 403 `impersonation_not_allowed`. (14-qadam)
- [ ] O'zgartirish rejimidagi har muvaffaqiyatli yozuv `audit_log`da `impersonation.write` (sabab va sessiya id bilan) bo'lib qoladi; `last_active_at` o'zgarmaydi. (14-qadam)
- [ ] Oshpaz nomidan kirishda hech bir `/api/cook` javobida shaxsiy manzil matni, nomi va nuqtasi yo'q; support sessiyasida mijoz va mas'ul shaxs telefoni qisman, telefon bo'yicha qidiruv ishlamaydi. Oshpazning o'z sessiyasi o'zgarmaydi. (14-qadam)
- [ ] Oshpaz nomidan kirishda kuryer havolasi yaratilmaydi va bekor qilinmaydi (o'zgartirish rejimida ham 403 `impersonation_not_allowed`), kuryer ekranida havola manzili yo'q, Mini App bu tugmalarni ko'rsatmaydi; kuryer naqdini tasdiqlash/rad etish faqat o'zgartirish rejimida, `audit_log`da owner nomi va sabab bilan. (14-qadam, 13-qadam bilan integratsiya)
- [ ] Bot guruhdan chiqarilsa, 1 daqiqa ichida owner va oshpaz xabar oladi, xabar yuborilmasa qayta uriniladi (4-qadam); dashboard'da ko'rinadi (8-qadam).
- [ ] Kechki hisobot 21:00 da keladi, 0 buyurtmali oshpazlar alohida belgilangan. (8-qadam)
- [ ] GenerateInvoices ikki marta ishga tushsa, dublikat hisob-faktura yaratilmaydi. (11-qadam)
- [ ] Bitta buzilgan menyu boshqa menyularni yopishga xalaqit bermaydi; 3 marta ketma-ket yopilmagan menyu haqida owner ogohlantiriladi. (7-qadam)
- [ ] Ro'yxatida `null` yoki matnida NUL belgisi bor so'rov (oshpaz va mijoz API'si) 400 oladi, 500 emas; yangi so'rov turi ham testga avtomatik tushadi. (audit, 2026-12-22)
- [ ] Buyurtma o'z menyusining sanasi hisobiga tushadi; `created_at`ga asoslangan hisoblar (masalan, to'lovlar) Toshkent kuni bo'yicha.

**Super-admin panel** (14-qadam)

- [ ] Support o'zgartirish rejimini ocha olmaydi, bloklay olmaydi, xabarnoma yubora olmaydi, sozlamalarni ko'rmaydi (403); buyurtmalar, monitoring va audit sahifalarini ko'radi. (14-qadam)
- [ ] Bloklash sabab bilan `suspended` qiladi, blokdan chiqarish oldingi holatni qaytaradi (blok paytida platformaga qarz to'langan bo'lsa — `active`); ikkalasi `audit_log`da. (14-qadam)
- [ ] Support auditda `invoice.`, `plan.`, `billing.` yozuvlarini va `cook.status_auto` sababini ko'rmaydi; sabab matnidagi, JSON ichidagi va raqam ko'rinishidagi telefonlar niqoblangan, sanalar va summalar emas. (14-qadam)
- [ ] Oshpaz kartasining "Bot", "Manzillar", "Xatolar" va "Audit" tablari ishlaydi; shaxsiy manzil faqat soni; admin hech bir javobida shaxsiy manzil matni va nuqtasi yo'q (`AdminPersonalAddressPrivacyTests` yangi GET'larni avtomatik chaqiradi). (14-qadam)
- [ ] Buyurtmalar sahifasi: davr ≤ 92 kun, summa bekor qilinmaganlardan, telefon va shaxsiy manzil yo'q. (14-qadam)
- [ ] Xabarnoma test yuborilmaguncha (yoki matn yoki auditoriya o'zgargandan keyin) jo'natilmaydi; ikki marta yoki parallel "Yuborish" bosilsa ham har oshpaz bitta xabar oladi, ikkinchi javob 409. (14-qadam)
- [ ] Placeholder'lari o'zgargan, taqiqlangan so'z (9-qadam qoidasi) bor yoki chegaradan uzun shablon saqlanmaydi; oxirgi owner o'chirilmaydi va support qilinmaydi. (14-qadam)
- [ ] Sozlamalardagi sinov muddati, ish kunlari, to'lov muddati va kechki hisobot vaqti ishlaydi (yangi oshpaz, hisob-faktura, hisobot). (14-qadam)
- [ ] Admin panel 390 va 360 px da sahifa bo'yicha gorizontal aylanmaydi. (14-qadam)
- [ ] Admin panelda sahifa fayli yuklanmasa yoki chizishda xato bo'lsa oq ekran qolmaydi: "Qayta yuklash" tugmasi chiqadi (panel tilida), navigatsiya joyida turadi va boshqa sahifaga o'tish xatoni tozalaydi; yo'qolgan fayl uchun sahifa bir marta o'zi qayta yuklanadi; xato serverga shaxsiy ma'lumotsiz xabar qilinadi. (audit, 2026-12-22)
- [ ] Oshpaz kartasini saqlash faqat o'zgartirilgan maydonlarni yuboradi: ochiq turgan forma blok, to'lov yoki fon ishi o'zgartirgan holat, tarif yoki sinov muddatini ustidan yozmaydi; qiymat shu orada o'zgargan bo'lsa server 409 qaytaradi, forma yangisini ko'rsatadi va yozilgan matn saqlanadi. (audit, 2026-12-22)
- [ ] Admin rolini o'zgartirish (owner qilish ham, support qilish ham) avval odamning ismi va natijasi yozilgan tasdiq oynasini ko'rsatadi; bekor qilinsa hech narsa o'zgarmaydi. (audit, 2026-12-22)
- [ ] Admin paneldagi pul maydonlari faqat raqam oladi (bo'sh joy, nuqta, vergul, apostrof ajratgich sifatida tashlanadi: "99.000" = 99000), maydon ostida formatlangan summa ko'rinadi, bo'sh narx saqlanmaydi. (audit, 2026-12-22)
- [ ] Admin paneldagi sana maydonlari va taqvim o'zbekcha panelda o'zbekcha oy va kun nomlarini ko'rsatadi (Chrome'da o'zbek lokali bo'lmasa ham); hafta uchala tilda dushanbadan boshlanadi. (audit, 2026-12-22)
- [ ] Fondagi yangilash xato bersa, admin paneldagi sahifa va formalar o'chib ketmaydi: ma'lumot bor bo'lsa "yangilanmadi" yozuvi va qayta urinish tugmasi chiqadi, yozilgan matn saqlanadi; xato ekrani faqat ma'lumot umuman bo'lmaganda. (audit, 2026-12-22)
- [ ] Admin panelda Buyurtmalar, Audit va oshpazlar ro'yxati filtrlari URL'da: orqaga qaytish, qayta yuklash va nusxalangan havola ularni saqlaydi, noma'lum qiymat e'tiborga olinmaydi; olib ketish buyurtmasi "Olib ketish" deb ko'rinadi va manzil turi filtrida alohida qiymat; sahifa sarlavhasi sahifaga mos; til almashganda ustun nomlari darhol o'zgaradi; tarifdagi oshpazlar soni eskirmaydi; job nomi va holati hamda server rad javobi panel tilida (texnik tafsilot yonida qolishi mumkin). (audit, 2026-12-22)
- [ ] Admin panelda: "Oshpazga topshirish" tugmasi har qaysi tabdan "Umumiy"ni ochib telefon maydoniga o'tadi; xabarnoma qoralamasi "Davom ettirish" bilan matni va auditoriyasi bilan qayta ochiladi (o'zgarsa yana sinov kerak); "N daqiqa oldin tekshirilgan" sahifa ochiq turganda yangilanadi; oshpaz qidiruvida yozilgan bo'sh joy yo'qolmaydi; 390 px da xabarnoma tugmalari kesilmaydi. (audit, 2026-12-22)
- [ ] Admin panel build birinchi ekran JS hajmi chegarasini tekshiradi; chegaradan oshsa build to'xtaydi (audit, 2026-12-22)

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
- [ ] Landing page 360, 375 va 390 px kenglikda gorizontal scroll'siz ochiladi, tugmalar 44 px dan kichik emas. (8-qadam, Playwright; dizayn yangilanishida 360 va 390 qo'shildi)
- [ ] Landing'dagi tugma platforma botini `src_landing` bilan ochadi (8-qadam) va oshpaz `cooks.source = landing` bilan yoziladi (bot tomoni 4-qadam).
- [ ] Landing `/ru` 375 px kenglikda gorizontal scroll'siz, tugmalar 44 px dan kichik emas; `<html lang>` mos; ikkala sahifada `hreflang` (uz, ru, x-default) va bir-biriga almashtirgich; ruscha sahifadagi tugmalar ham platforma botini `src_landing` bilan ochadi. (15-qadam, Playwright)
- [ ] Ro'yxatdan o'tishda yuborilgan oshpaz rasmi R2'ga 800 px WebP bo'lib ko'chiriladi va panelda almashtiriladi. (5-qadam)

**Manzillar va xarita** (9-qadam)

- [ ] Guruhdan kelgan yangi mijozga shu guruhga bog'langan umumiy manzillar taklif qilinadi, bitta bo'lsa avtomatik tanlanadi; guruh konteksti yoki bog'langan manzil bo'lmasa, mijoz xaritada nuqta tanlab shaxsiy manzil yaratadi va buyurtma beradi.
- [ ] Mijozda bir nechta shaxsiy manzil bo'ladi, bittasi standart; standart manzil savatda oldindan tanlanadi.
- [ ] Mijoz yaratgan manzil nuqtasiz saqlanmaydi; oshpaz telefon mijozi uchun manzilni nuqtasiz, faqat manzil matni bilan saqlay oladi, bunday manzil xaritada chiqmaydi.
- [ ] Buyurtma manzil nusxasini saqlaydi: manzil keyin tahrirlansa yoki faol emas qilinsa, eski buyurtma, xulosa va yetkazish ro'yxati buyurtma paytidagi manzilni ko'rsatadi.
- [ ] Shaxsiy manzilni boshqa mijoz (shu yoki boshqa oshpazda) va boshqa oshpaz ko'ra olmaydi, unga buyurtma bera olmaydi: id bilan so'ralsa 404. Admin panel va owner-bot shaxsiy manzil matni va nuqtasini qaytarmaydi.
- [ ] Guruhdan kelgan mijoz faqat shu guruhga bog'langan umumiy manzillarni ko'radi; guruh postida manzil progressi yo'q (19-qadam).
- [ ] "Hozirgi joylashuvim" Telegram LocationManager nuqtasini xaritada pin qilib ko'rsatadi; pin surilsa yoki xaritaning boshqa joyi tanlansa, saqlanadigan nuqta o'zgaradi.
- [ ] WebGL yo'q bo'lsa yoki xarita yuklanmasa, joylashuv oshpaz botining chatidagi `request_location` tugmasi orqali olinadi: webhook'iga kelgan joylashuv faqat shu foydalanuvchining muddati o'tmagan so'rovi bo'lsa qabul qilinadi; so'rovsiz, muddati o'tgan yoki guruhdan kelgan joylashuv e'tiborsiz qoladi.
- [ ] MapLibre faqat manzil yoki xarita ekrani ochilganda yuklanadi; asosiy bundle 250 KB gzip'dan kichik, xarita chunk'i 300 KB dan kichik; MapLibre asosiy bundle'ga tushsa build yiqiladi.
- [ ] Xarita style URL'i sozlamadan olinadi, kodda `tile.openstreetmap.org` yo'q, xaritada OSM attribution ko'rinadi.
- [ ] Mini App va admin i18n fayllarida (uz, ru) va `message_templates`da "ofis" so'zi qolmagan; `offices` jadvali `addresses` bo'lib qayta nomlangan.
- [ ] Oshpaz panelidagi "Manzillar" va "Xulosa" ekranlarida manzillar xaritada ko'rinadi.

**Kuryer va zaxira**

- [ ] Kuryer havolasi 24 soatdan keyin ochilmaydi va faqat tanlangan manzillarni ko'rsatadi. (13-qadam)
- [ ] Kuryer umumiy manzilda mas'ul shaxsning, shaxsiy manzilda mijozning telefonini ko'radi, faqat havola amal qilgan vaqtda; umumiy manzildagi mijozlarning telefoni ko'rinmaydi. Har bir nuqtada Yandex Navigator va Google Maps havolalari shu nuqtaning koordinatasi bilan; nuqtasiz manzilda manzil matni va shu matn bo'yicha Yandex va Google "Xaritada qidirish" havolalari. (13-qadam)
- [ ] CleanupExpiredLinks kuryer havolasini o'chirmaydi, faqat tokenini bekor qiladi; naqd pulni qaysi kuryer olgani saqlanadi. (7-qadam)
- [ ] "Yetkazildi" belgisidan keyin 1 daqiqa ichida mijozga bot xabari keladi. (13-qadam)
- [ ] Kuryer kiritgan naqd summa oshpaz tasdiqlamaguncha ledger'ni va oshpazdagi to'lanmagan summani o'zgartirmaydi; tasdiqlangach to'lanmagan summa aynan shu summaga kamayadi, rad etilsa o'zgarmaydi. Mijoz ekranida esa kiritilgan summa darhol to'langan hisoblanadi ("To'lanmagan" kamayadi; qoldiqni to'liq qoplasa buyurtma "to'landi"), rad etilsa qaytadi (2026-12-08). Qoldiqdan ko'p summa rad etiladi; bir `client_request_id` ikki marta yuborilsa bitta to'lov. (13-qadam)
- [ ] Kuryer sahifasi `/c/<token>` Telegram'siz ochiladi; token faqat `X-Courier-Token` sarlavhasida, log, xato javobi va `audit_log`da yo'q; noma'lum, muddati o'tgan va bekor qilingan havola — bir xil 404. Kuryer tokeni boshqa oshpaz, menyu yoki havolada bo'lmagan manzilni ochmaydi; har `/api/courier/*` route izolyatsiya probe'iga ega. (13-qadam)
- [ ] "Yo'lga chiqdim" faqat `preparing` buyurtmalarni "yo'lda" qiladi; ikkinchi bosish mijozga ikkinchi xabar bermaydi; har mijozga bitta xabar, faqat `can_message` bo'lsa. (13-qadam)
- [ ] Pending bor manzilda "Hammasi to'landi" 409 qaytaradi; kuryer va oshpaz parallel ishlaganda bir buyurtma ikki marta yopilmaydi. (13-qadam)
- [ ] Oshpazning "Kuryer" ekranidagi solishtirma: Olinishi kerak − Kuryer belgilagan = Farq; tasdiqlashdan oldin va keyin "Olinishi kerak" o'zgarmaydi. (13-qadam)
- [ ] Qisman to'langan naqd buyurtmadan faqat qoldig'i yig'iladi: "Xulosa" ekrani, `/summary` xabari, oshpazning "Kuryer" ekrani, kuryer sahifasi va solishtirma bir xil summani ko'rsatadi. (audit, 2026-12-22)
- [ ] Oshpazning "Kuryer" ekranida faqat kuryer olib boradigan buyurtmasi bor manzillar chiqadi (taksi va olib ketish sanalmaydi), shuning uchun "O'zim yetkazaman" taksi buyurtmasi bor kunda ham ishlaydi. (audit, 2026-12-22)
- [ ] Kechagi zaxira serverda age bilan shifrlangan holda turadi va undan bazani tiklash mumkin. (Production deploy; CI: zaxira → ochish → toza bazaga `pg_restore` → migratsiyalar va qatorlar soni bir xil)
- [ ] `Backup:Offsite:Bucket` berilganda kechki va deploy oldidagi zaxira R2'dagi yopiq bucket'ga xuddi shu shifrlangan fayl bo'lib yuklanadi; yuklanmasa serverdagi nusxa qoladi, owner'ga 6 soatda ko'pi bilan bir marta xabar, kechki job "Failed", deploy esa to'xtamaydi; bucket rasmlarnikidan alohida bo'lmasa yoki R2 sozlanmagan bo'lsa API ishga tushmaydi. (egasi 2026-12-16; test)

**Production deploy**

- [ ] Image'lar faqat GitHub Actions'da yig'iladi (`master` push'ida, `:<sha>` tegi bilan GHCR'ga); serverda build yo'q.
- [ ] `update.sh <sha>`: pull → zaxira (xato bo'lsa to'xtaydi) → migratsiya → ishga tushirish → `/health/ready` va platforma botining webhook'i; xato bo'lsa oldingi versiyaga qaytadi; faqat joriy va oldingi image qoladi. 08:00–14:00 (Toshkent) `--force`siz rad etiladi. (CI: lokal registry bilan yaxshi → buzilgan → qaytish)
- [ ] Deploy SSH kaliti faqat `update.sh`ni ishga tushiradi va faqat 40 belgili hex sha'ni qabul qiladi; boshqa buyruq rad etilib log'ga yoziladi. (test)
- [ ] Production compose'da hech bir port tashqariga ochilmaydi; `mem_limit`: api 700M, postgres 600M, caddy 128M, cloudflared 128M; API'da `DOTNET_gcServer=0`; Postgres sozlamalari `shared_buffers=256MB`, `effective_cache_size=768MB`, `work_mem=4MB`, `maintenance_work_mem=64MB`, `max_connections=40`. (CI: `compose config` tekshiruvi)
- [ ] Ulanishlar 40 dan oshmaydi: API pool 16, Hangfire 8, `migrate`/`backup`/`check-webhook` buyruqlari 2 tadan (Hangfire va hosted service'larsiz) + pg_dump 1, superuser zaxirasi 3. (test)
- [ ] Server RAM'i yoki diski 80% dan oshsa owner'ga xabar, 6 soatda ko'pi bilan bir marta; oxirgi zaxira 26 soatdan eski bo'lsa ham. (test)
- [ ] Rasm qayta ishlash bir vaqtda ko'pi bilan 2 ta (`ImageGate`, taom rasmlari va cheklar). (test)

**Ingliz tili** (18-qadam)

- [ ] Har bir umumiy bot shablonining `en` matni bor, bo'sh emas, placeholder'lari uz bilan bir xil, Cyrillic yo'q, o'zbekcha bilan bir xil emas (ruxsat ro'yxatidan tashqari); `DefaultTemplates` toza migratsiya qilingan baza bilan ikki tomonlama bir xil. (18-qadam)
- [ ] `en` tilidagi odamga bot xabarlari inglizcha keladi, summalar `72,000 UZS`; `lang:en` tugmasi `users.language`ni `en` qiladi; Telegram tili `en` bo'lgan yangi odam o'zbekcha oladi. (18-qadam)
- [ ] Mini App va admin'ning inglizcha lug'atida `uz`ning hamma kaliti bor; o'zbekcha bilan bir xil qiymat faqat ruxsat ro'yxatidan; Cyrillic va placeholder farqi yo'q; inglizcha matnlarda "office", "debt", "credit", "loan" yo'q (Mini App, admin, shablonlar). (18-qadam)
- [ ] Mini App ingliz tilida (mijoz: menyu → savat → buyurtma; oshpaz: "Today") 390 va 360 px kenglikda maket shartnomasini buzmaydi (Playwright, WebKit va Chromium). (18-qadam)
- [ ] Admin panelda til almashtirgich: saqlangan til brauzer tilidan ustun, saqlanmagan bo'lsa `ru*` → rus, qolgani o'zbek. (18-qadam)
- [ ] Landing `/en/` 375 px kenglikda gorizontal scroll'siz, tugmalar ≥ 44 px, `<html lang="en">`, uchala sahifada `hreflang` (uz, ru, en, x-default → `/`), tugmalar platforma botini `src_landing` bilan ochadi. (18-qadam, Playwright)

**Rus tili va backlog** (15-qadam)

- [ ] Har bir umumiy bot shabloni uz va ru tilida bor, bo'sh emas, placeholder'lari bir xil; ruscha matnda Cyrillic bor (ruxsat ro'yxatidan tashqari); kod katalogi (`DefaultTemplates`) toza migratsiya qilingan bazadagi umumiy shablonlar bilan aynan bir xil (ikki tomonlama). Mini App va admin'ning ruscha lug'atida o'zbekcha bilan bir xil qiymat faqat ruxsat ro'yxatidan; komponentlarda `so'm`/`сум` qo'lda yozilmagan. (15-qadam)
- [ ] "Standartga qaytarish" shu kalit va tilning katalogdagi matnini tiklaydi, `audit_log`da `template.reset` (oldin/keyin); matn allaqachon standart bo'lsa audit yozilmaydi; support 403; katalogda yo'q kalit 404. (15-qadam)
- [ ] Bekor qilingan taklif havolasi botda "havola yaroqsiz" javobini beradi, oshpaz ham admin ham qo'shilmaydi (ro'yxatdan o'tish o'rtasida bekor qilinsa ham); bekor qilish va qabul qilish bir vaqtda bo'lsa faqat bittasi o'tadi; ishlatilgan taklifni bekor qilib bo'lmaydi (404); `audit_log`da `invite_revoked`; support 403. (15-qadam)
- [ ] R2'ga yozish xatosida rasm yuklash 503 `images_unavailable` qaytaradi, bazadagi rasm o'zgarmaydi; botni sozlashdagi rasm qadami o'tkazib yuborilmaydi, qayta uriniladi. (15-qadam)
- [ ] E'lon tranzaksiyasi menyuni qulflab turganda kelgan taom `PATCH`i kutadi va e'londan keyin 409 `price_locked` oladi, narx o'zgarmaydi; taom qo'shish, o'chirish va qoralama yoki rejalashtirilgan menyuning `PUT`i ham kutadi va 409 oladi, hech narsa o'zgarmaydi; qulf 5 soniyadan uzoq ushlansa 409 `menu_busy`; parallel e'lon va `PATCH` hech qachon 500 yoki deadlock bermaydi. E'lon tranzaksiyasida Telegram'ga tarmoq so'rovi yo'q. (15-qadam)
- [ ] `GET /api/cook/menus` ro'yxat elementi faqat `id`, `date`, `deadlineAt`, `status` (bitta so'rov, har menyu uchun alohida so'rov yo'q); menyular ekrani avvalgidek ko'rinadi (sana, deadline vaqti, holat). (15-qadam)
- [ ] "Bugun" ekrani buyurtmalar soni va summasini 10 soniyada yangilaydi; Mini App fonda, yig'ilgan yoki yopiq bo'lsa so'rov ketmaydi (Telegram `visibility_changed` signali va sahifa ko'rinishi bo'yicha). (15-qadam)
- [ ] Bot xulosasidagi va Mini App'dagi manzil tafsilotlari bitta qoida bilan (bitta JSON fixture): kirish, qavat va xonadon faqat raqam bo'lsa yorliq oladi ("kirish 2", "4-qavat", "xonadon 17"; "подъезд 2", "4 этаж", "кв. 17"), aks holda o'zgarishsiz ("3-qavat" → "3-qavat"). Matn migratsiyasi owner tahrirlagan shablonga tegmaydi va uni log'ga yozadi. (15-qadam)
- [ ] Kuryer sahifasi standart holda oshpaz tilida; almashtirgich bilan tanlangan til shu qurilmada eslab qolinadi; brauzer xotirasi ishlamasa ham sahifa ishlaydi. (15-qadam)
- [ ] Ikkala botda `/language` "O'zbekcha / Русский" tugmalarini beradi; tanlov `users.language`ga yoziladi (yozuvi yo'q odamga yaratiladi), tasdiq yangi tilda keladi va keyingi bot xabarlari (`/start`, `/help`, ro'yxatdan o'tish savollari) shu tilda; saqlangan til Telegram tilidan ustun; noma'lum qiymatli tugma hech narsani o'zgartirmaydi. Platforma botida yangi odamning Telegram tili `uz`/`ru` bo'lmasa, `/start` salomlashuvdan oldin tilni so'raydi, tanlangach salomlashuv shu tilda keladi (manba saqlanadi) va keyingi `/start`da qayta so'ralmaydi; `uz`/`ru` bo'lsa salomlashuv darhol shu tilda keladi. Ikkala botning buyruqlar menyusida uz va ru tilida `/language` bor; mavjud oshpaz botlarining menyusi bir marta qayta o'rnatiladi. (15-qadam qo'shimchasi)
- [ ] Postlarni yangilash aylanishining davomiyligi log'da; ketma-ket 3 aylanish 20 soniyadan oshsa bitta Sentry ogohlantirishi ketadi (faqat raqamlar), oddiy aylanishdan keyin qayta qurollanadi. (15-qadam)

**Nasiyani olib tashlash (2026-12-07)**

- [ ] To'lov usuli faqat naqd yoki karta: API `paymentMethod: "credit"`ni 400 bilan rad etadi; bazada `credit` qiymati yo'q (CHECK), migratsiya eski `credit` buyurtmalarni `cash` qiladi; Mini App savatida va oshpazning buyurtma formasida faqat naqd va karta.
- [ ] Nasiya limiti, hisob-kitob xabari va haftalik qarz eslatmasi yo'q: `PATCH /api/cook/customers/{id}` va `.../statement` route'lari yo'q, `debt-reminders` Hangfire job'i start'da o'chiriladi, javoblarda `creditAllowed`, `creditBlock`, `creditLimit`, `openCreditOrders`, `debtRemindersEnabled`, `creditLimitExceeded` maydonlari yo'q; `debt_notices` jadvali va nasiya/eslatma ustunlari o'chirilgan.
- [ ] Mini App uz/ru matnlarida va `message_templates`da "qarz", "nasiya", "долг", "кредит" so'zlari yo'q (testlar bilan); landing'da nasiya va "qarz daftari" yo'q. Admin panelning billing'dagi "Platformaga qarz"/"Qarzdorlik" (oshpazning platformaga to'lovi) qoladi.
- [ ] Platforma salomlashuvi "bonus va to'lovlar" deydi (19-qadamdan: "buyurtmalar, yetkazish narxi va to'lovlar"); egasi tahrirlagan matn o'zgarmaydi (ogohlantirish log'da); o'chirilgan bot matnlari `Down` bilan qaytadi.

**Karta cheki (16-qadam)**

- [ ] Oshpaz sozlamada bitta karta saqlaydi: 16 raqam va Luhn (aks holda 400 `card_invalid`), egasi, ixtiyoriy bank; raqam o'zgarmagan bo'lsa eski qiymat saqlanadi; mijoz API'si to'liq raqam, egasi va bankni qaytaradi; Mini App raqamni 4-4-4-4 ko'rsatadi, ikkinchi karta maydoni yo'q.
- [ ] Savatda faqat "Karta" tanlanganda karta bloki va nusxalash tugmasi ko'rinadi; oshpaz karta kiritmagan bo'lsa "Karta" varianti yo'q; chek buyurtma berishni to'sib qo'ymaydi.
- [ ] Mijoz o'z karta buyurtmasiga chek yuklaydi: JPEG, PNG, WebP; 10 MB dan katta, rasm bo'lmagan va piksel chegarasidan oshgan fayl rad etiladi; saqlangan rasmda EXIF/GPS yo'q, eng uzun tomoni ≤ 1600 px; naqd buyurtmaga, bekor qilinganiga, `pending`/`confirmed` chek bor buyurtmaga va 6-urinishga yuklab bo'lmaydi (aniq xato kodlari); oshpaz "Mijoz ko'rinishi"da 403 `cook_preview`. Bir xil `clientRequestId` bitta chek yaratadi (parallel ham).
- [ ] Chek rasmini faqat shu buyurtmaning mijozi va shu oshpaz ko'radi; boshqa mijoz, boshqa oshpaz — 404; tokensiz 401; impersonation tokenida (faqat ko'rish ham, o'zgartirish ham) 403 `impersonation_not_allowed`; rasm javobida `Cache-Control: private, no-store`; izolyatsiya meta testlari yangi route'larni qamraydi.
- [ ] Menyu yopilishidan oldin tasdiqlash buyurtmani `paid` qiladi, `payments` va ledger'ga hech narsa yozmaydi; mijoz buyurtmani tahrirlay va bekor qila olmaydi (409 `receipt_confirmed`). Yopilganda bitta `payments` (card) va ledger `payment` yoziladi: qarz 0; tasdiqdan keyin summa kamaygan bo'lsa ortig'iga `refund`, oshgan bo'lsa buyurtma "to'lanmagan" va farq qarzda; bekor qilingan va 0 so'mlik buyurtmaga hech narsa yozilmaydi. Σ sotuv − Σ tushum = −Σ ledger invarianti saqlanadi.
- [ ] Yopilgandan keyin tasdiqlash bitta `payments` va ledger `payment` yozadi; qo'lda "To'landi: karta" bilan birga (har ikki tartibda va parallel) ikkinchi to'lov yaratilmaydi; ikki marta tasdiqlash bitta to'lov; qisman to'langan buyurtmada faqat qoldiq yoziladi.
- [ ] Rad etish faqat `pending` chekni (sabab ixtiyoriy, ≤ 200 belgi); tasdiqlangan chek rad etilmaydi (409); rad etilgach mijoz qayta yuklaydi va urinishlar tarixi ikkala tomonda ko'rinadi; kutilayotgan chekli buyurtmani mijoz bekor qilsa chek `rejected` bo'ladi; kutilayotgan chekli buyurtma summasi o'zgarsa oshpazga ogohlantirish ko'rinadi va tasdiq joriy summaga bo'ladi.
- [ ] Oshpaz tasdiqlangan, ledger'ga yozilmagan chekli buyurtmani bekor qilsa, "X so'm qaytariladi" tasdig'i ko'rinadi, mijozga `bot.order_refunded` qatorli xabar ketadi, ledger'ga hech narsa yozilmaydi; karta o'zgarsa, chek yuborilgan paytdagi karta (`card_last4`) ko'rinadi va chek avtomatik rad etilmaydi.
- [ ] Chek kelganda oshpazga platforma botidan bitta xabar ketadi (har yuklashga bitta); tasdiq va rad etishda mijozga (`can_message` bo'lsa) oshpaz botidan bitta xabar ketadi; takroriy bosish ikkinchi xabar bermaydi; rad sababi `parse_mode`siz oddiy matn; barcha matnlar uz va ru'da.
- [ ] `PurgeExpiredReceipts` 90 kun + 1 soniyadan oshgan chekni (qator va R2 obyekti) o'chiradi, 90 kundan oldingisiga tegmaydi; to'lov va ledger qoladi; ikkinchi ishga tushish hech narsani o'zgartirmaydi; R2 o'chirish xatosida navbat qatori qoladi va keyinroq qayta uriniladi, R2'da yo'q obyekt muvaffaqiyat hisoblanadi; `ForgetCustomerAsync` mijozning barcha cheklarini darhol o'chiradi; o'chgan chekning `GET .../image` 404.
- [ ] Chekni saqlash xato bersa-yu, qator bazaga tushgan bo'lsa (commit o'tgan, javobi yo'qolgan), rasm R2'da qoladi; qator tushmagan bo'lsa obyekt o'chirish navbatiga qo'yiladi. (audit, 2026-12-22)
- [ ] R2'ga faqat shifrlangan chek tushadi (soxta saqlagichdagi baytlarda WebP sarlavhasi yo'q, boshqa kalit bilan yoki o'zgartirilgan bayt bilan ochilmaydi, boshqa obyekt kaliti ostiga ko'chirilgan obyekt ochilmaydi); eski kalit versiyasi bilan yozilgan chek kalit almashgandan keyin ham ochiladi; sozlanmagan saqlagich yoki R2 xatosi 503 `receipts_unavailable`.
- [ ] Mini App: 390 va 360 px da gorizontal aylanish yo'q, tugmalar 44 px, rang faqat `tg-*`, chek ekranlari lazy chunk (asosiy bundle ≤ 250 KB), uz va ru paritet testi o'tadi; Playwright e2e (WebKit va Chromium): yuklash → tasdiq, yuklash → rad → qayta yuklash → tasdiq. (16-qadam)

**Yetkazish shartlari va olib ketish (19-qadam)**

- [ ] Oshpaz to'rt usuldan birini saqlaydi (bepul, bitta narx, masofaga qarab, taksi narxida); validatsiya 400; birinchi saqlash "Boshlash" bandini yopadi; A oshpaz B ning shartlarini ko'rmaydi va yozmaydi (404).
- [ ] Narx serverda hisoblanadi va qotadi; mijoz yuborgan narx e'tiborsiz; masofa 0,1 km, narx 100 so'mga (16 450 → 16 500); bepullik sharti (summa, porsiya, km) istalgan biri bilan; radiusdan uzoq — `outside_radius`; olib ketish o'chiq bo'lsa `pickup_unavailable`.
- [ ] Oshxona nuqtasi hech qanday mijoz javobida yo'q; mijoz faqat `distanceKm` ko'radi.
- [ ] Taksi buyurtmasida yetkazish haqi 0, `customer_pays_driver` (shart bajarilsa false); taksi puli jami, to'lanmagan summa va hisobotlarda yo'q.
- [ ] Olib ketish buyurtmasi manzilsiz, narxi 0; snapshot'da olib ketish joyi; "Tayyor" mijozga bir marta xabar yuboradi; "Berildi" yetkazilgan qiladi; kuryer havolasida olib ketish va taksi yo'q; hisobotda olib ketish alohida qator, manzil qatorlari jami sotuvga teng.
- [ ] Olib ketish yoqilgan oshpazda mijoz manzilsiz onboarding'dan o'tib buyurtma beradi; o'chiq bo'lsa manzil majburiy.
- [ ] Yopilgandan keyin tur almashmaydi (`order_fulfillment_locked`), narx qayta hisoblanmaydi.
- [ ] Nuqtasiz manzilda (masofa rejimi) oshpaz faqat yetkazish narxini tuzatib saqlasa, yangi narx va jami saqlanadi; narx o'zgarmagan bo'lsa, usul boshqa bo'lsa yoki manzilning nuqtasi bo'lsa qotgan narx qoladi. (audit, 2026-12-22)
- [ ] Bonus UI, API (`/api/cook/bonus-rules` 404), post qatorlari, admin ustunlari va landing'dagi jamoaviy bonus yo'q; eski buyurtmalarning summalari migratsiyada o'zgarmaydi.

**Taomsiz menyu yo'q (2026-12-16)**

- [ ] Faol taomi yo'q oshpaz "Menyu", "Bugun" va "Yangi menyu"da nusxalash va yangi menyu o'rniga "Avval taom qo'shing" kartasini ko'radi, tugmasi yangi taom formasini ochadi; hamma taom arxivda bo'lsa matn shuni aytadi, eski menyular ochiladi.
- [ ] Yaratish va nusxalash faol taomsiz `400 no_dishes`, sotiladigan qatorsiz `400 no_items` qaytaradi va hech narsa yozmaydi; `PUT` bilan bo'shatish `400 no_items`; boshqa oshpazning taomlari hisobga olinmaydi; impersonatsiyada yozish sessiyasi shu qoidalarga bo'ysunadi, faqat o'qish sessiyasi 403.
- [ ] E'londa arxivdagi taom, arxivdagi set va tarkibida arxivdagi taom bor set hisoblanmaydi (`no_items`).
- [ ] E'lon qilishda, rejalashtirishda va rejalashtirilgan menyu ochilganda o'zi arxivdagi taom va set qatorlari (tarkibi, bonuslari va faqat unga kerak yashirin qatorlar bilan) menyudan ketadi, mijoz ularni ko'rmaydi; faol set arxivdagi taomi bilan qoladi; rad etilgan e'londan keyin qoralama o'zgarmaydi. (audit, 2026-12-22)
- [ ] Rejalashtirilgan menyuda ochilish vaqtida sotiladigan narsa yetarli bo'lmasa u ochilmaydi va post chiqmaydi: qoralamaga qaytadi, oshpaz o'z botidan xabar oladi; rejalashtirilgan menyuni usuliga yetmaydigan qilib saqlash `400 mixed_needs_both`. (audit, 2026-12-22)
- [ ] Rejalashtirilgan menyuning deadline'ini e'lon vaqtiga teng yoki undan oldin qilib saqlash `400 publish_after_deadline` qaytaradi va menyu o'zgarmaydi. (audit, 2026-12-22)
- [ ] Hech narsa belgilanmagan formada "Saqlash" so'rov yubormaydi, "Menyuga kamida bitta taom yoki set qo'shing" ko'rinadi; sotadigan narsasi yo'q qoralamada "Menyuda taom yo'q" ogohlantirishi.
- [ ] Qoralamadagi arxivlangan taom yoki set (tarkibida arxivdagi taom bor set ham) "Arxivda" belgisi bilan ko'rinadi (`archived`, e'lon tekshiruvi bilan bitta qoida); hamma qatori arxivda bo'lsa "Menyuda taom yo'q" ogohlantirishi arxivni aytadi.

**Obunani ilova orqali to'lash (19c-qadam)**

- [ ] WLCM yoqilgan bo'lsa to'rt billing xabarida (hisob-faktura, eslatma, muddati o'tdi, `past_due`) yoqilgan ilovalar tugmasi va `bot.invoice.apps` qatori bor, URL'lar imzolangan; o'chiq bo'lsa tugma ham, qator ham yo'q.
- [ ] `/pay`: noto'g'ri `ref`, boshqa hisob-faktura id'si bilan eski imzo yoki yoqilmagan ilova → 404; limitdan oshsa → 429 sahifa.
- [ ] `/pay`: birinchi bosishda bitta WLCM buyurtmasi yaratiladi, ikkinchi ilova o'sha buyurtmani oladi (yaratish chaqiruvi 1 marta), javob 302 WLCM havolasiga; parallel ikki bosish → WLCM'da bitta buyurtma.
- [ ] `/pay`: WLCM 409 → o'sha so'rovda `-r1` bilan yaratiladi; natijasi noma'lum chaqiruv → keyingi bosish yangisini yaratadi; WLCM xatosi → 502 sahifa, oshpaz tilida; so'rov uzilsa ham buyurtma natijasi yoziladi, qator `creating`da qolmaydi.
- [ ] `/pay`: to'langan yoki bekor qilingan hisob-faktura → tegishli sahifa, WLCM'ga chaqiruv yo'q; WLCM'da bekor qilingan buyurtma → qator `cancelled`, keyingi bosishda yangisi.
- [ ] To'g'ri webhook → hisob-faktura `paid`, `method` = ilova, audit `invoice.paid_online` (`system`), `trial`/`past_due` → `active`, oshpazga `bot.invoice_paid`; o'sha webhook takrori hech narsani o'zgartirmaydi, xabar bitta.
- [ ] Shu buyurtmaga boshqa `payment_id` bilan ikkinchi to'lov, summa mos emasligi yoki allaqachon qo'lda to'langan/bekor qilingan hisob-faktura → hisob-faktura o'zgarmaydi, qator `unapplied`, owner'larga `owner.wlcm_payment_unapplied` bir marta (qo'lda yopilgani va usuli bilan).
- [ ] Webhook imzosi noto'g'ri → 401; holat `state ≠ 2`, `is_paid = false` yoki bekor qilingan → hisob-faktura `pending` qoladi; `GetStatusAsync` xatosi → 500, hech narsa o'zgarmaydi; eski `cancelled` qatorga kech to'lov 500 emas.
- [ ] To'langandan keyin qaytarish (`-2`) → `owner.wlcm_refunded`, hisob-faktura `paid` qoladi.
- [ ] Noma'lum WLCM buyurtmasi: shu muhit prefiksi va to'langan → owner ogohlantirishi bir marta; boshqa prefiks → 200, hech narsa.
- [ ] `wlcm-reconcile`: webhook kelmagan to'lov → `paid`; qo'lda yopilgan hisob-fakturaning ochiq buyurtmasi WLCM'da bekor qilinadi; WLCM bekor qilgani → `cancelled`; eski `creating` → `unknown`; doimiy rad (401/403) → run fail va owner xabari 6 soatda bir.
- [ ] Webhook start'da bir marta ro'yxatdan o'tadi; URL yoki maxfiy kalit almashsa faqat saqlangan `id` o'chirilib yangisi yaratiladi, boshqa muhitlarning webhook'lari qoladi; WLCM xatosi start'ni to'xtatmaydi.
- [ ] `Wlcm` kalitlari qisman to'ldirilsa yoki ilova nomi noma'lum bo'lsa API start'da to'xtaydi; kalitsiz hammasi o'chiq.
- [ ] Yangi shablonlar uch tilda (`DefaultTemplatesTests`), `InvoicePaymentMethod` admin nomlari, audit yorlig'i, "qarz" so'zi yo'q, ulanish byudjeti va yangi tashqi kalit `Restrict` (mavjud meta testlar).
- [ ] Landing: `PUBLIC_PAYMENT_APPS` bo'lsa narx kartasida logolar (ilova nomi `alt` bilan) va FAQ savoli uch tilda, 360 va 390 px'da gorizontal scroll yo'q; bo'sh bo'lsa ikkalasi ham yo'q; noma'lum nom build'ni to'xtatadi.

## Qurish tartibi va AI bilan ishlash

AI'ga hujjatni bir yo'la bermang: bo'limma-bo'lim qurdiring va har qadamdan keyin qabul mezonlari bo'yicha tekshiring. 8-qadamdan keyin 1-bosqich tayyor bo'ladi. 9–16-qadamlar 2-bosqich: kuryer va karta cheki ham shu bosqichda quriladi. 2-bosqich va xavfsiz deploy (NightlyBackup, update.sh) birinchi oshpazlar ulanishidan oldin quriladi; ular 15-qadam va deploy'dan keyin ishlay boshlaydi, ularning fikri 3-bosqich rejasiga ta'sir qiladi (`docs/BOSHLASH-2.md`, "Birinchi oshpazlar fikri").

1. **Skelet**: repozitoriy tuzilmasi, Docker Compose (api, postgres, caddy), CI. AI'ga "Texnologiyalar" bo'limini bering.
2. **Ma'lumotlar modeli**: EF Core entity'lari, migratsiyalar, `cook_id` global filtri.
3. **Kirish**: `initData` tekshiruvi, Telegram Login Widget, JWT, rollar va oshpazlar orasidagi izolyatsiya testlari.
4. **Bot**: platforma boti, oshpaz botini yaratish (managed bot), har bir bot uchun webhook, guruhga ulash, menyu posti.
5. **Oshpaz rejimi**: taomlar katalogi, kunlik menyu, jonli buyurtmalar.
6. **Mijoz rejimi**: menyu, savat, buyurtma, porsiya limiti.
7. **CloseDeadlines job**: ledger, xulosa (bonus 19-qadamgacha). Eng muhim qism, shuning uchun testlari bilan birga yozilsin.
8. **Owner-bot va oddiy super-admin**: kechki hisobot, oshpazlar ro'yxati va faollik. Landing page ham shu qadamda chiqadi.
9. **Manzillar**: "Ofis" o'rniga yagona "Manzil" (umumiy va shaxsiy), `offices` → `addresses` migratsiyasi, buyurtmada manzil nusxasi, xarita (MapLibre + OpenFreeMap, lazy chunk), joylashuv (LocationManager, bot orqali zaxira yo'l), oshpaz panelida xarita. AI'ga "Manzillar va xarita" bo'limini bering.
10. **Qarzlar** (bajarildi; nasiya, limit, haftalik eslatma va hisob-kitob xabari 2026-12-07 da olib tashlandi, ekran endi "Mijozlar"): "Mijozlar va qarzlar" ekrani, mijoz balansi, umumiy summa bilan to'lov (eng eskisidan), yopilgan menyudagi buyurtmani tahrirlash (ledger tuzatishi bilan), haftalik qarz eslatmasi (DebtReminders).
11. **Billing**: tariflar, GenerateInvoices, TrialAndDueChecks (sinov eslatmasi, `past_due`, `churned`), hisob-faktura ogohlantirishlari, admin "Billing" bo'limi va oshpaz kartasining "Billing" tabi.
12. **Hisobotlar** (bajarildi): oshpaz hisobotlari (kunlik, haftalik, oylik sotuv va tushum, eng ko'p sotilgan taomlar, umumiy manzillar reytingi, to'lanmagan summa).
13. **Kuryer**: kuryer havolasi, xarita va navigator havolalari, "Yo'lga chiqdim" va "Yetkazildi", mijozga bot xabarlari, naqd summa va solishtirma.
14. **To'liq admin panel**: oshpaz kartasining qolgan tablari (bot va guruhlar, manzillar, xatolar, audit), buyurtmalar jadvali, texnik monitoring, xabarnoma, sozlamalar, audit log, oshpaz nomidan kirish, bloklash.
15. **Backlog va rus tili** (reja: `docs/superpowers/plans/2026-12-06-step-15-backlog-ru.md`; tanlovni egasi 2026-12-06 da bergan): rus tili (landing'ning rus versiyasi, Mini App, admin va bot matnlarining rus tarjimasi to'liq). Mini App, admin va bot matnlari — bajarildi: ruscha yetishmagan matn topilmadi, qo'lda yozilgan `so'm` i18n kalitiga o'tdi, to'liqlik testlar bilan himoyalangan ("Qabul mezonlari" → "Rus tili va backlog"). Backlog (5-qadam review'idan, mayda kamchiliklar):
   - R2'ga yozishda xato bo'lsa (`AmazonS3Exception`, tarmoq) rasm yuklash 500 emas, 503 `images_unavailable` qaytarsin. (bajarildi)
   - Menyu taomini o'zgartirish (`PATCH /api/cook/menus/{id}/items/{itemId}`) bitta tranzaksiyada, menyu `FOR UPDATE` bilan bo'lsin: e'lon bilan bir vaqtda narx o'zgarib qolmasin. (bajarildi; taom qo'shish, o'chirish va qoralama yoki rejalashtirilgan menyuning `PUT`i ham: "Texnik talablar" → "Menyu taomiga yozuv")
   - `GET /api/cook/menus` har menyu uchun alohida so'rov qilmasin (N+1): ro'yxatga faqat sana, holat va deadline kerak. (bajarildi)
   - "Bugun" ekrani o'zi yangilansin (buyurtmalar soni va summasi), "Buyurtmalar" kabi. (bajarildi)
   - Postlarni yangilash oralig'i aylanish boshidan hisoblansin (hozir 30 s + aylanish vaqti); postlar ko'p bo'lsa botlar parallel ishlansin. (backlog: birinchi oshpazlar talabiga qarab; o'rniga 15-qadamda aylanish davomiyligi kuzatiladi: "Background job'lar" → "UpdateMenuPosts kuzatuvi")
   Backlog (14-qadamdan): admin taklifini bekor qilish (bajarildi); matn shablonini standartga qaytarish (bajarildi; standart matnlar kod katalogida). "Super-admin panel" → "15-qadam qo'shimchalari".
   9–13-qadamlardan qolganlar: bot xulosasidagi manzil tafsilotlari Mini App qoidasi bilan (bajarildi; "Manzillar va xarita" → "Manzil tafsilotlari qanday ko'rsatiladi"); kuryer sahifasida til almashtirgich (bajarildi); mijoz haftalik qarz eslatmasini o'zi o'chiradi (bajarildi; 2026-12-07 da eslatma nasiya bilan birga olib tashlandi); xato "Yetkazildi"ni qaytarish, hisobot eksporti va botda haftalik hisobot (backlog: birinchi oshpazlar talabiga qarab).
   Backlog (manzillar qaroridan):
   - Xarita tile'lari o'z serverimiz orqali (Caddy proxy yoki kesh): tashqi xizmat mijozning IP manzilini va qaysi hududni ko'rganini bilmasin. Style URL sozlamada bo'lgani uchun Mini App kodi o'zgarmaydi. (Production deploy qadamidan keyin alohida PR, domen olingach: OpenFreeMap style JSON'idagi absolyut URL'lar qayta yoziladi; egasi 2026-12-12) OpenFreeMap'ni self-host qilish — qilinmaydi.
   - Sodiqlik bonusi: har 10-tushlik tekin (mijoz va oshpaz juftligi bo'yicha hisoblagich; manzil bonuslaridan boshqa narsa, ular 19-qadamda olib tashlandi). (backlog: birinchi oshpazlar talabiga qarab)
   Boshqa tanlanmaganlar: admin panelda til almashtirgich va bir kunda bir nechta menyu (backlog: birinchi oshpazlar talabiga qarab). MapLibre 6.x 15-qadamda qayta ko'rildi: 5.24.1 qoladi.
16. **Karta cheki** (reja: `docs/superpowers/plans/2026-12-07-step-16-card-receipt.md`; dizayn va qarorlarni egasi 2026-12-07 da tasdiqlagan): oshpazning bitta kartasi (Luhn, bank), mijozning chek rasmi (ixtiyoriy, R2'ning yopiq bucket'ida AES-256-GCM bilan shifrlangan, 90 kun), oshpazning tasdiq/rad etishi, yopilishda va yopilgandan keyin ledger'ga bitta to'lov, bot xabarlari, `PurgeExpiredReceipts`. AI'ga "To'lov va to'lanmagan summa" → "Karta cheki" bo'limini bering.
17. **Setlar** (reja: `docs/superpowers/plans/2026-12-07-step-17-sets.md`; dizayn va qarorlarni egasi 2026-12-07 da tasdiqlagan; 16-qadamdan keyin quriladi): taomlardan bitta narxli set, menyu sotuv usuli (alohida, faqat set, aralash), umumiy porsiya hovuzi, set bilan buyurtma, oshxona jami, post, hisobot, "Non va boshqa" kategoriyasi. AI'ga "Setlar" bo'limini bering. Kod: PR #28 (`step-17-sets`, 2026-12-07; 16-qadam va `cook-bot-routing`dan keyin rebase qilinadi).
18a. **Nasiyani olib tashlash** (reja: `docs/superpowers/plans/2026-12-07-remove-credit.md`; egasi 2026-12-07 da "hech kim qarzga ishlamaydi" deb qaror qilgan, 2026-12-08 da kuryer naqdi mijoz uchun darhol to'langan bo'lishini qo'shgan): nasiya to'lov usuli, nasiya limiti, haftalik qarz eslatmasi va hisob-kitob xabari olib tashlandi; "qarz" o'rniga "to'lanmagan"; daftar, umumiy summa bilan to'lov, kuryer naqdi va hisobotlar qoladi. "Qabul mezonlari" → "Nasiyani olib tashlash".
18. **Ingliz tili** (reja: `docs/superpowers/plans/2026-12-08-step-18-english.md`; egasi 2026-12-08 da "hammasi uchun" deb so'ragan va uchta qarorni tasdiqlagan): Mini App (mijoz, oshpaz, kuryer), bot matnlari, admin panel va landing ingliz tilida. Telegram `en` avtomatik inglizcha qilmaydi; admin panelda til almashtirgich; pul `72,000 UZS`. "Qabul mezonlari" → "Ingliz tili".
19. **Yetkazish shartlari va olib ketish** (SPEC: `docs/superpowers/specs/2026-12-09-step-19-delivery-terms.md`; egasi 2026-12-09 da tasdiqlagan): manzil narxi va bonuslar o'rniga oshpazning yagona shartlari (bepul, bitta narx, masofaga qarab, taksi narxida; bepullik shartlari; radius), olib ketish (manzilsiz buyurtma va onboarding, "Tayyor"/"Berildi"), narx serverda qotadi.
19b. **Production deploy** (branch `prod-deploy`; reja va egasining qarorlari 2026-12-12, `docs/superpowers/plans/2026-12-12-production-deploy.md`): Eskiz VPS (Toshkent, 2 vCPU, 2 GB RAM), image'lar GitHub Actions'da (GHCR), `deploy/update.sh` (pull, zaxira, migratsiya, tekshiruv, qaytish), NightlyBackup (serverda, 7 kun, ikkinchi joy sozlama bilan), RAM va disk ogohlantirishi, `docs/deploy/server-setup.md` va `docs/deploy/DEPLOY.md`. "Qabul mezonlari" → "Production deploy". Domen tanlangach to'ldiriladiganlar — `docs/deploy/DEPLOY.md`. Xarita tile'larini o'z serverimiz orqali o'tkazish — alohida PR (domen olingach).
19c. **Obunani ilova orqali to'lash (WLCM)** (dizayn `docs/superpowers/specs/2026-12-18-wlcm-invoice-payment-design.md`, reja `docs/superpowers/plans/2026-12-18-step-19c-wlcm-billing.md`; egasi 2026-12-18 da tasdiqlagan): billing xabarlarida ilova tugmalari, `/pay` → WLCM checkout, imzolangan webhook, `wlcm-reconcile`, webhook'ni start'da ro'yxatdan o'tkazish, landing'da to'lov ilovalari. Paket `Wlcm.Client` (nuget.org). Karta bog'lash va avtomatik yechish, Mini App'da billing ekrani, qisman yoki ortiqcha to'lov va fiskal chek bu qadamda yo'q ("Billing" → "19c-qadam qarorlari").
20. **3-bosqich**: Click/Payme, ulgurji rejim, kompaniya hisoblari (umumiy summa to'lovi uchun chek ham shu yerda ko'riladi).

**AI bilan ishlash**

- Hujjatni Markdown'ga eksport qilib, repozitoriyga `docs/SPEC.md` qilib qo'ying. Har qadamda AI'ga kerakli bo'limni ko'rsating.
- Har qadam oxirida AI'dan shu qadamga tegishli qabul mezonlarini test qilib yozishni so'rang.
- Pul, deadline va porsiya limiti kodini o'zingiz o'qib chiqing: eng qimmat xatolar shu joylarda bo'ladi.
- 2-bosqich birinchi oshpazlar ulanishidan oldin quriladi; 3-bosqichni birinchi oshpazlarning fikriga qarab o'zgartiring (`docs/FEEDBACK.md`).
