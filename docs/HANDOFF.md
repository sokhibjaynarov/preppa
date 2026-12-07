# Oshpazim — ishni topshirish

2026-yil 6-dekabr holatiga. Qoidalar va tuzoqlar `CLAUDE.md`da, mahsulot talablari `docs/SPEC.md`da, 2-bosqich jarayoni `docs/BOSHLASH-2.md`da. Bu faylda qolgan kontekst bor: holat, qabul qilingan qarorlar, ochiq savollar, keyingi qadamlar. Uni yangilab boring.

## Holat

- 1–8-qadamlar (1-bosqich, MVP) tayyor va `master`da. GitHub'dagi PR'lar: 5-qadam #1, 6-qadam #3, 7-qadam #4, 8-qadam #5. 1–4-qadamlar repo GitHub'ga chiqishidan oldin qurilgan.
- Mini App qayta bezatildi (Tailwind CSS v4), PR #6. Egasi bundle'ni 145.4 KB gzip holatida qabul qildi.
- SPEC'ga manzillar qarori yozildi, PR #7, 2026-12-05 merge qilindi. "Qurish tartibi" yangilandi: 9 manzillar, 10 qarzlar, 11 billing, 12 hisobotlar, 13 kuryer, 14 to'liq admin panel, 15 backlog va rus tili, 16 — 3-bosqich.
- 9-qadam (manzillar) `master`da: PR #10, 2026-12-05 merge qilingan.
- 10-qadam (qarzlar) `master`da: PR #11, 2026-12-05 merge qilingan. Admin oshpaz qidiruvidagi bug (harfli so'rovdagi raqamlar telefon bo'yicha qidirilardi, `AdminPanelTests` ba'zan yiqilardi) PR #12 bilan tuzatilib merge qilingan.
- 11-qadam (billing) `master`da: PR #13, 2026-12-05 merge qilingan.
- 12-qadam (hisobotlar) `master`da: PR #14, 2026-12-05 merge qilingan.
- 13-qadam (kuryer) `master`da: PR #16, 2026-12-05 merge qilingan. Reja va 18 ta qaror: `docs/superpowers/plans/2026-12-05-step-13-courier.md`.
- 14-qadam (to'liq admin panel) `master`da: PR #17, 2026-12-05 merge qilingan. 14-qadam follow-up PR #20 2026-12-06 da merge qilingan (`origin/master` 01d15b7). Reja va 17 qaror: `docs/superpowers/plans/2026-12-05-step-14-admin.md`. 13-qadam branch'ga merge bilan olingan; uchta 14-qadam migratsiyasi `CourierDelivery`dan keyin bitta `20261205175510_AdminPanel` qilib qayta yaratilgan. Integratsiya hisoboti: `.superpowers/sdd/2026-12-05-step-14-admin/integration-report.md`.
- **15-qadam (backlog va rus tili) jarayonda**: branch `step-15-backlog-ru` (`origin/master` 01d15b7, PR #20 merge'idan, Task 1–12 va Task 14 (hujjatlar) alohida commit'larda. PR #18 ochilgan (2026-12-06): final review va uning tuzatish to'lqini o'tgan, lokal tekshiruv yashil (`dotnet test` 1393/1393, Mini App 338, admin 138), maxfiy kalit skani toza. Merge — egasining qaroridan (pastdagi ochiq savollar) va qo'lda sinovdan keyin. Landing `/ru` (Task 13) alohida branch `step-15-landing-ru` va alohida PR #19 (egasi ruscha matnni merge'dan oldin o'qiydi); SPEC'dagi landing qatorlarini (qabul mezoni 1, "Landing page"dagi "Til", "Qurish tartibi" belgisi) o'sha PR qo'shadi. Reja: `docs/superpowers/plans/2026-12-06-step-15-backlog-ru.md`; SDD daftari: `.superpowers/sdd/2026-12-06-step-15-backlog-ru/progress.md`. Yangi migratsiyalar: `20261205193524_AddressDetailTexts` (manzil tafsilotlari matnlari), `20261205205642_CustomerDebtReminderOptOut` (`cook_customers.debt_reminders_enabled` va haftalik eslatma matnidagi o'chirish yo'li) va review'dagi `20261206110443_RussianCountTexts` (ruscha sonli bot matnlari); uchtasi umumiy shablon matnini faqat tegilmagan qatorda almashtiradi.
- **Lokal baza:** eski 14-qadam migratsiyalarini (`20261205141219_AdminPanel`, `20261205165113_AdminRemoval`, `20261205174424_ImpersonationSessionRole`) qo'llagan dev baza yangi `AdminPanel` bilan mos kelmaydi (`__EFMigrationsHistory`da eski nomlar qoladi, jadvallar allaqachon bor). Bunday bazani qayta yaratish kerak: `CLAUDE.md` → "Commands" → "Reset the local database" (barcha lokal ma'lumot o'chadi; buyruqni faqat egasi ishga tushiradi yoki ruxsat beradi).

## Ochiq PR'lar

- **#28 — Setlar (17-qadam)** (`step-17-sets` → `master`, 2026-12-07): set katalogi, menyu sotuv usuli (Alohida / Faqat set / Aralash), umumiy porsiya hovuzi (`PortionPool`, yashirin `listed = false` qatorlar), xulosa/post/hisobot/admin va Mini App (oshpaz va mijoz). #27 (16-qadam) va #26 (`cook-bot-routing`) bilan kutilgan konfliktlar; rebase'da `Sets`/`SetTexts` migratsiyalari va `ModelSnapshot` qayta yaratiladi (`master` snapshot'idan, `sell_mode` standarti `separate`). Merge — egasi, boshqa PR'lardan keyin rebase bilan.
  **Egasining qo'lda sinovi (17-qadam):**
  - [ ] Taomlar → Setlar: "Tushlik set" (palov + 2 non) tuzish; tejash va foiz to'g'ri, narx yig'indidan qimmat bo'lsa ogohlantirish chiqadi, saqlanadi.
  - [ ] Aralash menyu: set + alohida palov (limit 20) + "Porsiya limitlari"da non; e'lon qilish; guruh postida bo'limlar, `↳` tarkib va kollaj.
  - [ ] Mijoz iPhone'da: set kartasi (chiplar, chizilgan narx, "tejaysiz"), "Tarkibini ko'rish", savatda tarkib va "Setdan tejadingiz", buyurtma.
  - [ ] Hovuz: palovni set va alohida qilib limitgacha olish; oxirgisidan keyin set "Palov tugadi" bilan yopiladi.
  - [ ] E'londan keyin Aralash'da yashirin nonni "Alohida sotishga qo'yish": mijozda non alohida chiqadi, ikkinchi qator yo'q.
  - [ ] Faqat set menyu: mijozda alohida taom yo'q, "Bugun menyu faqat setlar bilan."; e'londan keyin usulni o'zgartirib bo'lmaydi.
  - [ ] Xulosa (Mini App va bot): "Sotilgan setlar", oshxona jami manbasi bilan, qadoqlashda tarkib.
  - [ ] Hisobotda set "Set" belgisi bilan bitta qator; "Takrorlash" setni qayta savatga soladi.
- **#25 — Til salomlashuvdan oldin so'raladi** (`bot-language-first` → `master`, 2026-12-07, egasining sinovidan): #23 (merge qilingan) ustidan. Platforma botida yangi odamning Telegram tili `uz`/`ru` bo'lmasa, `/start` avval faqat "Tilni tanlang / Выберите язык"ni beradi, tanlangach salomlashuv shu tilda keladi (`src_` saqlanadi), qayta so'ralmaydi; salomlashuv ostidagi til tugmalari olib tashlandi. `ru-RU` kabi kodlar endi rus (`TelegramLanguageCode`, Domain). Migratsiya yo'q. Merge — egasining Telegram sinovidan keyin.
- **#2 — Dependabot: Npgsql 10.0.4 → 11.0.0** (`dependabot/nuget/Npgsql-11.0.0`). CI'ning beshala job'i o'tgan, lekin 2026-12-04 dagi eski `master` ustida. PR faqat `Npgsql`ni ko'taradi, `Npgsql.EntityFrameworkCore.PostgreSQL` esa 10.0.4 da qoladi. EF provider 10 Npgsql 10 uchun chiqarilgan, shuning uchun major versiyalarning bunday aralashishi xavfli. Odatda EF provider 11 chiqishini kutish kerak. Merge qilinmagan: egasi qaror qiladi.

## Qabul qilingan qarorlar

**15-qadam qarorlari (2026-12-06, egasi tanlovni bergan va qarorlarni "tavsiya bo'yicha" tasdiqlagan, 8 ta aniqlik bilan; batafsil rejada, SPEC "Qurish tartibi" 15, "Super-admin panel" → "15-qadam qo'shimchalari", "Qabul mezonlari" → "Rus tili va backlog").**
- Tanlov: A1 landing `/ru` (alohida PR), A2 rus tili to'liqligi testlar bilan, B1 R2 xatosi 503, B2 menyu taomiga yozuv menyu qulfi bilan, B3 menyular ro'yxati bitta so'rovda, B4 "Bugun" o'zi yangilanadi, C1 taklifni bekor qilish, C2 shablonni standartga qaytarish, D1 bot xulosasidagi manzil tafsilotlari Mini App qoidasi bilan, D3 kuryer sahifasida til almashtirgich, D4 mijoz haftalik qarz eslatmasini o'zi o'chiradi. B5 (postlarni parallel yangilash) o'rniga kuzatuv: aylanish davomiyligi log'da, ketma-ket 3 sekin aylanishda bitta Sentry ogohlantirishi. E3: MapLibre 5.24.1 qoladi. E1 (tile'lar o'z serverimiz orqali) — deploy qadamida; E1b (OpenFreeMap self-host) — qilinmaydi. A3, B5, D2, D5, D6, E2, E4 — SPEC'da "(backlog: birinchi oshpazlar talabiga qarab)".
- Egasining 8 aniqligi: (1) umumiy shablon matnini o'zgartiradigan migratsiya qatorni faqat joriy matn eski standartga teng bo'lsa almashtiradi, tahrirlangan qator saqlanib log'ga yoziladi (`TemplateTextChanges`); (2) B2: e'lon tranzaksiyasida Telegram'ga tarmoq so'rovi yo'q (tekshirildi), taom yozuvlari `lock_timeout` 5 s, oshsa 409 `menu_busy`; (3) D1: bitta qoida — faqat raqamga yorliq (kirish, qavat, xonadon; C# va TS bitta JSON fixture'dan), mo'ljal doim "mo'ljal: …"; (4) B3: menyular ekrani avvalgidek (sana, deadline, holat); (5) B4: Mini App fonda yoki yopiq bo'lsa so'rov yo'q; (6) C1: bekor qilish ham, qabul ham bitta shartli so'rov; (7) A1: narx, bot va kontaktlar bitta `landing-config`dan, `hreflang` x-default → `/`, har sahifada o'z canonical'i, alohida PR; (8) "pilot" so'zi "birinchi oshpazlar" mazmuniga almashdi (umuman olib tashlanmadi): BOSHLASH-2 4-bo'limi "Birinchi oshpazlar fikri" — kuzatish ro'yxati, backlog bandlariga talab, javoblar `docs/FEEDBACK.md`da.
- Kontroller qarorlari: R1 — landing `/ru` backlog branch'ining final review'idan keyin alohida worktree va branch'da; R2 — SPEC'dagi landing qatorlarini landing PR'i qo'shadi; R3 — D1 qoidasi kirish, qavat va xonadonga, mo'ljal prefiksi doim qoladi.
- B2 kengaytmasi: qulf taom qo'shish, `PATCH` va o'chirish bilan birga qoralama yoki rejalashtirilgan menyuning `PUT`ini ham qamraydi (aks holda `PUT` e'lon qilingan menyuning taomlarini qayta yozishi va `PATCH` bilan deadlock bo'lishi mumkin edi). `PATCH` endi atomik: narx o'zgarib keyin `limit_below_sold` bo'lsa, narx ham saqlanmaydi. `menu_busy` paytidagi EF xato logi Sentry'ga tushishi qabul qilindi (menyu 5 s dan uzoq qulflanishi g'ayrioddiy).
- B4: fokus = sahifa ko'rinishi va Telegram'ning `visibility_changed` hodisasi (`@tma.js` orqali; ilova `telegram-web-app.js`ni yuklamaydi, `window.Telegram.WebApp` yo'q); eski klientda faqat sahifa ko'rinishi. Yig'ilgan Mini App'da to'xtashi — egasining haqiqiy telefondagi qo'lda sinovida.
- C2: standart matnlar kod katalogida (`src/Domain/Platform/DefaultTemplates.cs`, DB'ga ustun yo'q); katalog toza migratsiya qilingan baza bilan ikki tomonlama testlanadi. D4: yangi route yo'q (`PATCH /api/customer/profile`), kalit faqat oshpaz eslatmani yoqqanda ko'rinadi, oshpaz belgisi `GET /api/cook/customers/{id}` va `/debt`da, hisob-kitob xabari o'chmaydi, eslatma matniga o'chirish yo'li qo'shildi.

**14-qadam qarorlari (2026-12-05, egasi 17 qarorni "hammasi tavsiya bo'yicha" tasdiqlagan; batafsil SPEC "Super-admin panel" → "14-qadam qarorlari" va "Rollar, kirish va xavfsizlik" → "Oshpaz nomidan kirish").**
- Oshpaz nomidan kirish haqiqiy Mini App'da, brauzerning yangi tabida: bir martalik kod (32 bayt, bazada faqat SHA-256, 60 soniya) `#imp=<kod>` fragmentida, Mini App uni `exchange` bilan 30 daqiqalik tokenga almashtiradi (`sub` = adminning `users.id`, `imp`, `imp_write`, `imp_role`). Sabab majburiy; support faqat ko'rish, owner "O'zgartirish bilan"ni alohida tasdiq bilan tanlaydi. Token har so'rovda qayta tekshiriladi; yagona darvoza — `RequireCookTenant()`: taqiqlangan ro'yxat → faqat-ko'rish → `SetCook` → `impersonation.write` audit (sabab va sessiya id bilan) → `last_active_at` yangilanmaydi.
- Taqiqlangan amallar (o'zgartirish rejimida ham): joylashuv so'rovi, "Mijoz ko'rinishi", hisob-kitob xabari, guruh havolasini olish va almashtirish, shaxsiy manzil yozuvlari, kuryer havolasini yaratish ("O'zim yetkazaman" ham) va bekor qilish (13-qadam bilan integratsiyada qo'shildi; kuryer ekrani qoladi, havola `url`i berilmaydi).
- Maxfiylik bitta joyda — `CookViewer`: shaxsiy manzil (yorlig'i ham) yashiriladi, support uchun telefonlar niqoblanadi, support qidiruvi faqat ism bo'yicha.
- Amalga oshirishda qaror qilinganlar: har qanday rol o'zgarishi sessiyani tugatadi; yangi jadvallar `impersonation_sessions` va `webhook_checks`, `broadcasts`ga holat ustunlari; admin o'chirish — qatorni butunlay o'chirish (`impersonation_sessions` CASCADE, `broadcasts.created_by` SET NULL), oxirgi owner'ni pasaytirish/o'chirishdan owner qatorlarini `FOR UPDATE` bilan qulflab himoyalanadi; admin taklif tugmasi Sozlamalarda; support audit'da `invoice.`/`plan.`/`billing.` yozuvlarini va `cook.status_auto` sababini ko'rmaydi, telefonga o'xshash qiymatlar niqoblangan; buyurtmalar `sum` bekor qilinmaganlardan, davr ≤ 92 kun (chegaralari bilan); xabarnoma: qoralamani `PUT` bilan tahrirlash, auditda `broadcast.create|update|send`, qabul qiluvchi = Telegram id'si bor oshpaz egasi, sanoqlar ro'yxat o'qilganda yakunlanadi, `BroadcastRecipientScope` faqat test uchun; global sozlamalarga tegadigan hamma test klasslari `BillingCollection`da; admin jadvallari telefonda `withColumnFloor` bilan.
- 14-qadam review'idan keyingi tuzatishlar (PR #20, 2026-12-06 da merge): blokdan chiqarish to'lovdagi tiklanish qoidasini qo'llaydi (`CookStatusRecovery`, `InvoiceActions.RecoverAsync` bilan bitta; blok paytida qarz to'langan oshpaz `active` bo'ladi); support audit'da `reason` ustuni, matn ichidagi va JSON'dagi son ko'rinishidagi telefonlar ham niqoblanadi (avval `2026-12-05` kabi sanalar ham niqoblanib ketardi — endi yo'q); `impersonation.write` auditi yiqilsa saqlangan o'zgarish 500 bo'lmaydi, xato log'ga tushadi (bitta tranzaksiya imkonsiz — handler'lar tranzaksiyani o'zi ochadi); 90 dan katta `trial_days` 90 deb o'qiladi (avval 14 bo'lib qolardi); auditdagi "Amal" filtri ro'yxatdan tanlanadi; sana maydonlari va taqvim o'zbekcha.
- Admin taklifini bekor qilish va shablonni standartga qaytarish 15-qadamda qilindi. Qilinmaydi: support → owner tasdiq oqimi, oshpazga "admin kirdi" xabari, bot xatosini "hal qilindi" belgilash.
- Ledger'dagi kichik, keyinga qoldirilgan kamchiliklar (kod darajasi, SPEC talabi emas): `.superpowers/sdd/2026-12-05-step-14-admin/progress.md` (`minor (deferred)`); final review'da ko'rib chiqiladi. Beqaror test: `PlatformBotTests.SuggestedUsernames_HaveARandomPart_NotTheCookId` (tasodifiy qo'shimcha cook id raqamini o'z ichiga olishi mumkin).

**Manzillar (2026-12-05, egasi tasdiqlagan; batafsil SPEC "Manzillar va xarita").**
- "Ofis" o'rniga yagona tushuncha — manzil. Umumiy manzilni (ofis, bino, tashkilot) oshpaz yaratadi va guruhlarga bog'laydi, bonus chegaralari faqat shu manzillarda ishlaydi. Shaxsiy manzilni mijoz o'zi yaratadi. Uni faqat mijoz, oshpaz va yetkazish kuni kuryer (o'z havolasi ichida) ko'radi.
- UI'da (uz va ru i18n, `message_templates`) "ofis" so'zi qolmaydi. Kodda `offices` → `addresses` bitta migratsiya bilan qayta nomlanadi: production'da hali foydalanuvchi yo'q.
- Buyurtma manzilning nusxasini saqlaydi (`orders.address_snapshot`).
- Joylashuv Telegram LocationManager orqali olinadi. Xarita: MapLibre GL + OpenFreeMap, style URL sozlamada (`Maps:StyleUrl`), OSM attribution ko'rinadi. MapLibre lazy chunk bo'lib yuklanadi. Geokoder yo'q, Yandex Maps API yo'q. Zaxira yo'l: oshpaz botining chatida `request_location` tugmasi (telefon tasdig'i sxemasi bilan bir xil, `location_requests`).
- Egasi tasdiqlagan qo'shimchalar:
  - Build tekshiruvi ikkiga bo'linadi: asosiy bundle 250 KB, xarita chunk'i 300 KB.
  - Shaxsiy manzilga yetkazish narxi `cooks.default_delivery_fee`dan olinadi.
  - Shaxsiy manzil har bir oshpazda alohida turadi.
  - Telefon mijozining manzilini oshpaz kiritadi. Unda xaritadagi nuqta ixtiyoriy; nuqta bo'lmasa, kuryer manzil matnini va shu matn bo'yicha Yandex va Google'da "Xaritada qidirish" havolalarini ko'radi.
  - "Mening ofisim yo'q" so'rovi olib tashlanadi.
  - Support va owner shaxsiy manzilni ko'rmaydi (faqat sonini), oshpaz nomidan kirishda ham.
  - Mijoz bot orqali joylashuv yuborishi uchun bot unga yoza olmasa, avval `requestWriteAccess` so'raladi.
- Kuryer keyinga qoldirilmaydi: u 2-bosqichda, 13-qadamda quriladi.
- Landing matni "manzil"ga almashadi, lekin ofis misol sifatida qoladi. Masalan: "Jamoaviy bonus: bitta manzildan (masalan, ofisdan) 10 ta buyurtma bo'lsa, yetkazish tekin". Bu 9-qadamda qilinadi.
- 15-qadamda ko'rib chiqilganlar:
  - Xarita tile'larini o'z serverimiz orqali proxy yoki kesh qilish — deploy qadamida (Caddy va domen yakuniy sozlangach); OpenFreeMap'ni self-host qilish — qilinmaydi.
  - "Sodiqlik" bonusi — backlog (birinchi oshpazlar talabiga qarab).

**2-bosqich tartibi (2026-12-05, egasi tasdiqlagan; 2026-12-06 da "pilot" "birinchi oshpazlar"ga almashdi).**
- 2-bosqich (9–15-qadamlar) va xavfsiz deploy (NightlyBackup, `update.sh`) birinchi oshpazlar ulanishidan oldin quriladi. Birinchi oshpazlar 15-qadam va deploy'dan keyin ishlay boshlaydi, ularning fikri (`docs/FEEDBACK.md`) 3-bosqich rejasiga ta'sir qiladi. Jarayon: `docs/BOSHLASH-2.md` (4-bo'lim "Birinchi oshpazlar fikri").

**Test serveri B variant (2026-12-06, egasi tasdiqlagan).**
- Oracle o'rniga hozircha egasining uy kompyuteri (Ubuntu 26.04 desktop, 8 yadro, 14 GB): Cloudflare Tunnel, vaqtincha `neutron.uz` subdomenlari, avtomatik deploy pull usulida (fine-grained token: Contents + Actions read-only). O'zgarishlar PR #15'ga qo'shildi. Production — baribir O'zbekistondagi VPS.
- Sozlash holati (2026-12-06): Docker Engine, tunnel `oshpazim-test` va token, GitHub fine-grained token, server nusxasi `~/oshpazim-server` (`deploy-test-server` branch'ida, timer #15 merge'idan keyin), `deploy/.env` to'liq. Egasining qarorlari: test serverida Sentry yo'q (xatolar `deploy/compose.sh logs api`da), R2 dev bucket'i `oshpazim-dev` umumiy, landing ham shu stack'da (A variant, `oshpazim.neutron.uz`). 2026-12-06 kechqurun: `neutron.uz` Cloudflare'da (Eskiz'dagi apex A va MX qo'lda ko'chirildi), tunnel'da to'rtta route (`http://caddy:80`), stack ishlayapti (`347d6c6`, branch `deploy-test-server`): to'rtta domen 200, platforma boti webhook'i `oshpazim-api.neutron.uz`, `can_manage_bots` yoqildi. #15 (2026-12-06) va #22 (tunnel health DoH orqali) merge qilingan; server `master`da, timer yoqilgan (`5985fff` avtomatik deploy bo'lgan). Qoldi: BotFather `/setdomain` → `oshpazim-admin.neutron.uz`, egasining Telegram sinovi.
- Kompyuterda 2026-12-06 holatida Docker, .NET va Node o'rnatilmagan edi: egasi `docs/DEPLOY-TEST.md` 11.1-band bo'yicha o'rnatadi.

**Test serveri (2026-12-05, egasi tasdiqlagan).**
- Oracle Cloud Always Free (Arm A1.Flex, 2 OCPU / 12 GB, Ubuntu 24.04), faqat test ma'lumotlari va alohida test platforma boti. Render rad etildi (uxlaydi, Postgres 30 kunda o'chadi). Production — O'zbekistondagi VPS, alohida.
- Domen: egasining hozirgi domenining subdomenlari; yangi domen olinsa almashtiriladi (`docs/DEPLOY-TEST.md` 10-band).
- Deploy: image serverda yig'iladi, CI yashil bo'lgach SSH orqali (GHCR keyinroq, production uchun).

**Zaxira R2'da (2026-12-05, egasi tasdiqlagan).**
- R2'da faqat age bilan shifrlangan zaxira turadi; maxfiy kalit faqat owner'da; egasi 2026-12-05 da qaror qilgan.

**Telefon tasdig'i (2026-12-03).** `POST /api/customer/phone` faqat kutilayotgan so'rov yozadi (10 daqiqa). Telefon `/tg/{botId}` webhook'iga shaxsiy chatda `contact.user_id == from.id` bo'lgan contact xabari kelgandagina tasdiqlanadi. Onboarding telefonni `cook_customers` profili yaratilishidan oldin tasdiqlaydi, aks holda telefon profillarini birlashtirish o'tkazib yuboriladi. Bu SPEC'da ham, CLAUDE.md'da ham yozilgan.

**10-qadam qarorlari (2026-12-05, egasi tasdiqlagan 17 ta; batafsil rejada va SPEC "Bonuslar, to'lov va qarz hisobi").**
- Qisman to'lov: oxirgi qoplangan buyurtma qisman, "to'lanmagan" qoladi; qoldiq ledger'dan (`total − Σ payment yozuvlari`), alohida ustun yo'q.
- Ortiqcha to'lov rad etiladi (`payment_exceeds_debt`, `maxAmount`), avans yo'q. Chegara `min(ledger qarzi, Σ qoldiqlar)`.
- Hamma joyda qarz = `CustomerDebt.Total` (ledger qarzi + ochiq nasiya); ro'yxat uchun `ComputeManyAsync`.
- Haftalik eslatma oshpazda standart o'chiq; mijoz uni Mini App profilida o'zi o'chira oladi (15-qadamda qo'shildi). Faqat juma 16:00–20:00 Toshkent oynasida; bot faol bo'lmasa notice yozilmaydi (shu oynada bot qaytsa yuboriladi).
- Telefon mijozi uchun botdan xabar yo'q: "Matnni nusxalash".
- Yopilgan menyudagi tahrir: manzil qulflangan (`order_address_locked`), yetkazish haqi va bonus saqlanadi, chegirma faqat kamayadi; farq `adjustment`; to'langan buyurtma ko'paysa yana "to'lanmagan"; to'langanidan kamaysa yoki bekor qilinsa, ortig'i `refund` bilan mijozga qaytariladi (qaror 7 egasi tomonidan 2026-12-05 da o'zgartirildi: "kredit kerak emas, u bo'lmaydi"; oshpaz "X so'm mijozga qaytariladi" tasdig'ini ko'radi, mijoz xabarida summa bor); limit faqat ogohlantiradi; xabar faqat mijozga.
- Hisob-kitobda takror himoyasi faqat `client_request_id`; qulf — `pg_advisory_xact_lock` mijoz bo'yicha; ro'yxat 200 ta, qarzdorlar avval (`sort=debt`; buyurtma formasidagi tanlov ism bo'yicha qoldi); "Ko'proq"dagi birinchi qator; limit 0–100 000 000 yoki bo'sh, `audit_log`; to'lov usuli naqd/karta, izoh ≤ 200; landing'da faqat "Qarz daftari" belgisi olindi.

**11-qadam qarorlari (2026-12-05, egasi tasdiqlagan 16 ta; batafsil rejada va SPEC "Billing").**
- Kodda narx yo'q: tariflarni egasi panelda kiritadi, landing narxi (`PUBLIC_PRICE_MONTHLY`) ham egasida. Tarifsiz oshpazga hisob-faktura chiqmaydi, egasiga oyiga bir marta ro'yxat keladi.
- Hisob-faktura o'tgan Toshkent oyi uchun; job har kuni 03:00 Toshkentda (`0 22 * * *` UTC), shuning uchun tushib qolgan kun keyingi kuni to'ldiriladi (faqat o'tgan oy, eskilari emas). `ON CONFLICT (cook_id, period_start) DO NOTHING` va xabar faqat qator haqiqatan yaratilganda.
- Summa = oylik + buyurtma narxi × oy buyurtmalari (bekor qilinmagan, menyu ochiq/yopilgan/yetkazilgan, menyu sanasi bo'yicha); tarkibi bilan qotiriladi (`plan_id`, `monthly_price`, `per_order_price`, `order_count`). 0 so'm — yaratilmaydi. Bekor qilingan hisob-faktura shu oyni kechiradi (qayta yaratilmaydi).
- Sinov qisman tushgan oy bepul (proratsiya yo'q). To'lov muddati `settings.invoice_due_days` (standart 7, 1–60). Muddatdan 7 kun o'tsa `past_due`; muddati o'tgan hammasi to'langanda yoki bekor qilinganda avtomatik `active`; birinchi to'lov `trial` → `active`. 30 kun faolsiz (`max(last_active_at, oxirgi menyu e'loni, created_at)`) → `churned`, o'zi qaytmaydi. Sinov tugaganda bloklanmaydi, egasiga bir marta xabar.
- To'landi — faqat to'liq summa (usul: naqd, karta, Click, Payme), qisman to'lov ham kredit ham yo'q. Qo'lda hisob-faktura yaratish yo'q.
- Eslatmalar: sinov tugashiga ≤ 3 kun — bir sana uchun bir marta; muddati o'tdi — muddat kuni, keyin haftada bir (past_due xabari o'sha haftaniki o'rnida); qo'lda eslatma — hisob-faktura va kun uchun bitta (takror 409). Hammasi `outbox_messages.alert_key` bilan.
- Platforma kartasi `settings.platform_payment_details`da (faqat owner API, auditda niqoblangan); karta bo'lmasa xabarda support aloqasi. Tarif chegaralari: oylik ≤ 10 000 000, buyurtma ≤ 100 000, sinov 0–90.
- Oshpaz billingni faqat platforma boti xabarlaridan biladi (Mini App'da ekran yo'q, yangi `/api/cook/*` route yo'q). Support billingni ko'rmaydi (sahifa, tab va API 403), faqat tariflar ro'yxati (`GET /api/admin/plans`) support'ga ochiq: oshpazlar filtri shu ro'yxatni ishlatadi.

**13-qadam qarorlari (2026-12-05, egasi tasdiqlagan 18 ta; batafsil rejada va SPEC "Kuryer" → "13-qadam aniqliklari").**
- Sahifa — Mini App SPA'sida `/c/<token>`, Telegram'siz; hosting qaytarmasa `?c=<token>`. Token API'ga `X-Courier-Token` sarlavhasida; har qanday "yo'q" — bir xil 404. Sahifa standart holda oshpaz tilida (15-qadamda "O'z / Рус" almashtirgichi qo'shildi).
- Havola faqat yopilgan menyuga, manzillar aniq tanlanadi, bir manzil bitta faol havolada; 24 soat, uzaytirish yo'q. Menyu `closed` qoladi.
- Yandex Navigator kalitsiz (qo'lda sinov cheklov ko'rsatsa — kalit, qaror 5); Yandex qidiruv `yandex.ru/maps` + `ll` Toshkent (qaror 6).
- Naqd buyurtma bo'yicha (`payments.order_id`), pending ledger'ga kirmaydi; tasdiqlash kiritilgancha, rad etish o'chiradi; pending bor manzilda "Hammasi to'landi" 409. Har mijozga bitta bot xabari. "O'zim yetkazaman" havola yaratib ochadi. Landing o'zgarmadi.

**12-qadam qarorlari (2026-12-05, egasi tasdiqlagan 12 ta; batafsil rejada va SPEC "Oshpaz paneli" 9, "Metrikalar ta'riflari").**
- Ikki raqam yonma-yon: Sotuv (GMV, menyu sanasi) va Tushum (to'lovlar − qaytarilganlar, pul olingan Toshkent kuni). Refund faqat tushumdan ayiriladi.
- Hafta dushanba–yakshanba; oynalar: 14 kun, 8 hafta, 12 oy. Taomlar (top 10) va manzillar faqat tanlangan davr uchun; manzillar buyurtmalar soni, keyin summa bo'yicha; shaxsiy manzillar bitta nomsiz qatorda.
- O'rtacha chek bor, unikal mijozlar yo'q. Joy — "Ko'proq"dagi ikkinchi qator. Hisobot ochilganda view yangilanadi (30 soniyada ko'pi bilan bir marta). Manfiy tushum shundayligicha ko'rsatiladi. Eksport va botda haftalik hisobot yo'q (backlog: birinchi oshpazlar talabiga qarab). Landing: faqat belgi olindi, matn o'zgarmadi.

**9-qadam qarorlari (2026-12-05, egasi tasdiqlagan; SPEC "Manzillar va xarita" → "9-qadam qarorlari").** MapLibre 5.24.1 qotirilgan (15-qadamda qayta ko'rildi, qoladi); umumiy manzilda nuqta DB CHECK bilan majburiy; `floor_note` → `note`; manzil yaratish `client_request_id` bilan idempotent; `cooks.default_delivery_fee` standarti 0 va "Boshlash" ro'yxatida band; oshpaz faqat telefon mijozining manzilini kiritadi; oshpaz uchun ham bot orqali zaxira yo'l; `/api/maps/config` anonim; shaxsiy manzil DTO'si bitta mapper'dan, oshpaz nomidan kirishda yashirish — 14-qadam; faol emas manzil — 404; shablon kalitlari ham qayta nomlandi; `/api/cook/*` uchun meta izolyatsiya testi.

**9-qadam, birinchi kun UX tuzatishlari (2026-12-05, PR #10).** Qavat bitta formatlovchi orqali ("4-qavat" / "4 этаж"; 15-qadamda kirish, xonadon va bot xabarlari ham shu qoidaga o'tdi); profildagi o'chirish ixcham tugma (tasdiq dialogi saqlangan); savat manzil tanlovi vertikal qatorlar; bonus izohi faqat bonusli umumiy manzilda; "Boshlash"dagi yetkazish narxi bandi narxni 0 bo'lsa ham o'zi saqlaganda yopiladi (`default_delivery_fee_set_at`, yangi migratsiya `DeliveryFeeSetAt`); xarita zaxira yo'lida forma botga o'tishdan oldin saqlanadi; barcha ekranlar uchun o'lchamlar tizimi (`ui/tokens.ts`, `FieldRow`, `InlineRow`). Haqiqiy balandliklar brauzerda 390 va 360 px da tekshirildi (oshpazning 19 ekrani, mijozning 8 ekrani: yonma-yon input va tugmalar teng balandlikda, yorliq qirqilmaydi, gorizontal aylanish yo'q); `tokens.test.ts` esa o'lchamlar tizimini aylanib o'tishni (alohida balandlik, maydon bilan tugmali oddiy grid) tutadi, chunki happy-dom layout hisoblamaydi.

**Beqaror test tuzatildi.** `MenuPostTests.Updater_SkipsGroupsWithoutTheBot` butun suite'da (yuklama ostida) yiqilardi, alohida sinf sifatida o'tardi. Sabab haqiqiy poyga edi: yangilovchining davri postlarni ro'yxatga olgach, ularni birin-ketin tahrirlaydi; bot guruhdan chiqarilgani shu orada bo'lsa, davr o'sha guruhga baribir tahrir yuborardi. `MenuPostUpdater.UpdateAsync` endi tahrirdan oldin guruh holatini qayta tekshiradi (bot yo'q yoki `BotRemovedAt` bor bo'lsa o'tkazib yuboradi). Tuzatishdan keyin butun Api suite ketma-ket ikki marta toza o'tdi (oldin 3 urinishda 3 marta yiqilgan edi).

**Beqaror test tuzatildi (10-qadam).** `HangfireDashboardTests.Dashboard_OpensWithTheOwnerCookieAlone` butun Api suite'da ba'zan `ObjectDisposedException: LoggerFactory` bilan yiqilardi (taxminan 5 yurishdan 1 tasida). Sabab: Hangfire log provider va storage'ni process bo'yicha static'da (`GlobalConfiguration`) saqlaydi. Jobs yoqilgan ikkita test host (`JobsTests` va `HangfireDashboardTests`) parallel ishlaganda, biri ikkinchisining yopilgan `LoggerFactory`sini ishlatib qolardi. Ikkala klass `HangfireGlobalState` collection'iga o'tkazildi (`DisableParallelization`). Jobs yoqilgan host ochadigan har yangi test klassi ham shu collection'ga kirishi kerak.

## Ochiq savollar (egasiga)

- Lokal bazada nuqtasiz eski umumiy manzil (ofis) bo'lsa, `Addresses` migratsiyasi yiqiladi (`ck_addresses_shared_point`). Bunda lokal bazani qayta yaratish kerak (`CLAUDE.md` → "Commands" → "Reset the local database"); buyruqni faqat egasi ishga tushiradi yoki ruxsat beradi.

- Telefon profillari birlashgandan keyin oshpaz mijozning Telegram'dagi ismini ko'radi, o'zi yozgan ismni emas. Shu ma'qulmi?
- Tasdiqlangan telefon foydalanuvchining profili bor har bir oshpazga ko'rinadi. Shu ma'qulmi?
- Telefon tasdiqlangandan keyin oshpaz qo'shgan telefon mijozi, foydalanuvchi telefonini qayta tasdiqlamaguncha, hech qachon birlashmaydi. Shu ma'qulmi?
- PR #2 (Npgsql 11): merge qilinsinmi yoki EF provider 11 kutilsinmi?
- (15-qadam, merge'dan oldin) Haftalik eslatmadagi ko'rsatma qatori: uz "Bu eslatmani Mini App → Profil'da o'chirishingiz mumkin.", ru "Отключить это напоминание можно в Mini App → Профиль." Merge'dan keyin faqat yangi matn migratsiyasi bilan o'zgaradi. Tasdiqlansinmi?
- `web/admin/CLAUDE.md` "Badge = counts only" deydi, panelda esa 18 joyda holat uchun `Badge` bor (15-qadam faqat shablonlar kartasini moslashtirdi). Qoida yumshatilsinmi yoki 18 joy ko'chirilsinmi?
- Server validatsiya matnlarida (`ValidationProblem`, masalan `CookMenuEndpoints`, `CookDishEndpoints`) "so'm" so'zi bor va ular rus tiliga o'girilmaydi. Mini App ularni foydalanuvchiga to'g'ridan-to'g'ri ko'rsatsa, ruscha oshpaz o'zbekcha matn ko'radi. Keyingi qadamda tekshirilsinmi?

## Keyingi qadamlar

0. **14-qadam follow-up (PR #20):** 2026-12-06 da merge qilindi (`master` 01d15b7). Blokdan chiqarish to'lov tiklanishini qo'llaydi; support audit niqobi (sabab, matn ichidagi va raqamli telefon; sanalar ochiq); impersonation audit xatosi 500 emas; `trial_days` 90 ga qisiladi; auditdagi "Amal" filtri ro'yxatdan; sana maydonlari o'zbekcha.
1. **15-qadam (backlog PR #18):** CI yashil (5 job, compose smoke bilan). Landing `/ru` — PR #19 (`step-15-landing-ru`, `origin/master`dan). Deploy oldidan Cloudflare Pages'ga `PUBLIC_SITE_URL` qo'shiladi (endi majburiy). Merge — egasining qo'lda sinovi va "merge qil"dan keyin, merge commit bilan.
   **Egasining qo'lda sinovi (15-qadam, backlog PR):**
   - [ ] Admin'da shablonni o'zgartirib "Standartga qaytarish": ro'yxatda "O'zgartirilgan" belgisi, tasdiqlash oynasida standart matn, qaytargandan keyin belgi yo'qoladi va auditda `template.reset`.
   - [ ] Admin taklifini yaratib Sozlamalardagi "Faol takliflar"da bekor qilish, keyin havolani bosib ko'rish: botda "havola yaroqsiz", hech kim qo'shilmaydi.
   - [ ] Mini App mijoz profilida haftalik qarz eslatmasini o'chirish (kalit faqat oshpaz haftalik eslatmani yoqqan bo'lsa ko'rinadi) va oshpazning mijoz kartasida "Haftalik eslatmani o'chirgan" belgisini ko'rish.
   - [ ] Kuryer havolasini ochib tilni almashtirish; sahifani qayta ochganda tanlov saqlanadi. Sarlavhadagi til almashtirgichining ko'rinishini telefonda tekshirish (joylashuv, yozuv, 44 px).
   - [ ] "Bugun" ekrani ochiq turganda boshqa telefondan buyurtma berish: 10 soniyada yangilanadi.
   - [ ] Haqiqiy telefonda Mini App yig'ilganda (minimize) "Bugun" yangilanishi to'xtaydi (API log'ida `GET /api/cook/today` so'rovlari to'xtaydi) va qaytganda davom etadi.
   - [ ] Deadline xulosasida manzil qatori: "kirish 2, 4-qavat, xonadon 17" (raqam bo'lmagan qiymat o'zgarishsiz).
2. **15-qadamdan keyin, birinchi oshpazlardan oldin: NightlyBackup va `deploy/update.sh`** (`docs/BOSHLASH-2.md` 3-bo'limidagi prompt). Keyin birinchi oshpazlar ulanadi va ularning fikri yig'iladi (BOSHLASH-2 4-bo'lim, `docs/FEEDBACK.md`).
3. **Production'dan oldingi sozlamalar:** `Telegram:MiniAppUrl` (kuryer havolasi manzili; bo'sh bo'lsa havola yaratish 503 `mini_app_not_configured`), hosting `/c/*` yo'lini `index.html`ga qaytarishi (aks holda `?c=` zaxira shakliga o'tamiz), Navigator cheklov ko'rsatsa Yandex kaliti. Egasi tariflarni va platforma kartasini panelda kiritadi, `PUBLIC_PRICE_MONTHLY`ni landing'da to'ldiradi. Deploy qadamida: xarita tile'lari o'z serverimiz orqali (Caddy va domen yakuniy sozlangach). Tanlanmagan bandlar SPEC'da "(backlog: birinchi oshpazlar talabiga qarab)": admin panelda til almashtirgich, postlarni parallel yangilash, xato "Yetkazildi"ni qaytarish, hisobot eksporti, botda haftalik hisobot, sodiqlik bonusi, bir kunda bir nechta menyu.
4. 16-qadam (3-bosqich) — birinchi oshpazlar fikridan keyin, SPEC "Qurish tartibi" va BOSHLASH-2 4-bo'limidagi prompt bo'yicha.

## Lokal branch'lar

`step-1-skeleton` … `step-14-admin`, `fix-adminpanel-test` va `spec-addresses` allaqachon `master`ga kirgan. Ularni o'chirishdan oldin egasidan so'rang.
