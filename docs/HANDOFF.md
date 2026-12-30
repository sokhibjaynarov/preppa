# Preppa — ishni topshirish

2026-yil 25-dekabr holatiga. Qoidalar va tuzoqlar `CLAUDE.md` fayllarida (ildizda umumiysi, har papkada o'ziniki), talablar `docs/SPEC.md`da, deploy `docs/deploy/DEPLOY.md`da. Bu faylda faqat hozir kerakli narsa turadi: holat, ochiq PR'lar, egasining ishlari, ochiq savollar, qo'lda sinovlar, keyingi qadamlar va qarorlar ro'yxati. Tugagan ish bu yerdan o'chiriladi.

2026-12-22 gacha bo'lgan to'liq matn (har qadamning tarixi, qarorlarning sababi, sinov natijalari): [`docs/handoff/2026-12.md`](handoff/2026-12.md).

## Holat

- **Production** (`preppa.uz`, `app.`, `admin.`, `api.`; Eskiz VPS): reliz #72 (`4b06e76`, 2026-12-18). WLCM **sandbox** kalitlari bilan ishlaydi (webhook id 165). Haqiqiy foydalanuvchi hali yo'q, demo oshpaz 2 bor.
- **Qurilgan:** SPEC "Qurish tartibi" bo'yicha 1–19c-qadamlar. 3-bosqich birinchi oshpazlar fikridan keyin.
- **Audit (2026-12-22):** butun loyiha tekshirildi, 91 ta topilma. 90 tasi tuzatildi va 2026-12-23 da `staging`ga kirdi (#73), production'da hali yo'q; bittasi egasida: repo va GHCR image'lari hammaga ochiq.
- **Test server** (egasining uy kompyuteri, `~/preppa-server`): 2026-12-30 da 21-qadam branch'i bilan, bo'sh bazada qayta ko'tarildi. Domenlari hozircha eski `*.neutron.uz` nomlari, boti ham eskisi (`deploy/.env`da). Oshpaz saytlari `*.preppa.uz`da ochiladi: `preppa-sinov-cloudflared-1` konteyneri `preppa-server_edge` tarmog'iga ulangan (`docker network connect`). Avtomatik deploy (`preppa-deploy.timer`) hali yo'q, yangi versiya qo'lda qo'yiladi. Eski nomdagi stack to'xtatilgan, volume'lari turibdi, timer'i o'chirilgan. **Production'da sayt yoqilishidan oldin** `*.preppa.uz` DNS yozuvi va `preppa-sinov` tunnel'i olib tashlanadi, aks holda saytlar test serverga boradi.
- **CI daqiqalari:** repo private bo'lsa Actions oyiga 2000 daqiqa bilan cheklangan; 2026-12-14 dan beri limit tugagan edi, public paytida CI bepul ishlaydi. Private'ga qaytgach CI ham, "Deploy production" tugmasi ham limit yangilanguncha to'xtashi mumkin. Unda: uy kompyuterida self-hosted runner (faqat private repo'da) yoki serverda `/opt/preppa/update.sh <sha>`.

## Ochiq PR'lar

- **21-qadam, 4-PR** (`step-21-cook-site-panel` → `staging`): "Saytim", admin "Sayt" tabi, ko'rsatkichlar. Egasining telefon sinovini kutadi.

2026-12-25 da egasining so'rovi bilan hammasi yopildi:

- `staging`ga kirdi: #74 (admin), #75 (Mini App), #63 (landing), #76 (NuGet: EF Core 10.0.16, Telegram.Bot, AWS SDK).
- Merge qilinmasdan yopildi: #2 (Npgsql 11: EF provider 11 bilan birga yuradi, u faqat .NET 11'da ishlaydi), #45 (MapLibre 6: xarita fayli 264 emas, 296 KB, chegara 300, ustiga alohida worker; `master`ga ochilgan edi; o'rniga 5.24.2), #44 (react-router 8: `master`ga ochilgan edi; o'rniga 7.18.8). `.github/dependabot.yml` bu uchtasining katta versiyasini endi taklif qilmaydi (relizdan keyin kuchga kiradi: Dependabot faylni `master`dan o'qiydi).

## Egasining ishlari

Reliz bilan bog'liq hammasi tartib bilan `docs/deploy/DEPLOY.md` 11-bo'limda. Qisqasi:

- [ ] Repo'ni private qilish, GHCR package'lari ko'rinishini hal qilish.
- [ ] Relizdan **oldin**: `/opt/preppa/.env`ga `WLCM_SANDBOX_COOK_IDS=2` (demo oshpaz bilan sinashda davom etish uchun; bo'sh bo'lsa sandbox tugmalarini hech kim ko'rmaydi). `POSTGRES_APP_PASSWORD` relizgacha bo'sh turadi. Serverdagi eski `ssh-deploy.sh`da bitta qator tuzatiladi (DEPLOY.md 11, "Deploy'dan oldin").
- [ ] Relizdan keyin: Cloudflare "Purge Everything", "Always Use HTTPS", TLS 1.2, `www.` hostname, DNS yozuvlari (SPF, DMARC, DKIM, CAA). Bir haftadan keyin CSP hisobotlari va `CSP_ENFORCE=true`, keyin cheklangan baza roli.
- [ ] Zaxirani o'z kaliti bilan tiklab sinash va natijani DEPLOY.md 5-bo'limdagi jadvalga yozish (hali biror marta qilinmagan).
- [ ] Tashqi kuzatuv: alohida bot va uy kompyuterida timer (`docs/deploy/server-setup.md` 6).
- [ ] WLCM production kalitlari va server IP'sining whitelist'i **2027-01-01 03:00 (Toshkent)**gacha: shu kechada birinchi oylik hisob-fakturalar chiqadi.
- [ ] Maxfiylik siyosati va shartlar loyihasini yurist bilan o'qish (savollar DEPLOY.md 6.2 oxirida), keyin `PROD_LANDING_LEGAL_OPERATOR`, `_TIN`, `_ADDRESS` (shusiz sahifalar chiqmaydi). Sahifalar chiqqach serverdagi `.env`ga `PRIVACY_URL` (DEPLOY.md 6.2): platforma boti telefon so'raganda ikkalasiga havola beradi.
- [ ] GitHub: `master` va `staging`ni himoyalash va secret scanning (qanday: `docs/deploy/server-setup.md` 5.6). Repo yopilsa branch qoidalari faqat GitHub Pro bilan qoladi, secret scanning esa yopiq repo'da Pro bilan ham yo'q (CI o'zi qidiradi).
- [ ] Serverdagi `.env`ning to'liq nusxasi parol menejerida, har o'zgarishdan keyin yangilanadi: zaxirada u yo'q (DEPLOY.md 3).
- [ ] Production serverda tekshirish: `SENTRY_DSN` (qanday: DEPLOY.md 11, 7-band), `BACKUP_MIRROR_TARGET`, `MAPS_STYLE_URL`, Docker log rotatsiyasi, R2 bucket'larining lifecycle qoidalari.
- [ ] Landing uchun haqiqiy taom rasmlari (`web/landing/CREDITS.md`).
- [ ] Eski nomdagi qoldiqlar: R2 dev bucket'lari, lokal Docker volume va image'lari, GHCR'dagi eski package'lar, uy kompyuteridagi eski server papkasi (ro'yxati arxivda, "Preppa nomiga o'tish").
- [ ] GitHub'dagi merge qilingan branch'lar (pastda).

## Ochiq savollar (egasiga)

- **Telefon profili:** birlashgandan keyin oshpaz mijozning Telegram'dagi ismini ko'radi, o'zi yozganini emas; tasdiqlangan telefon mijozning profili bor har bir oshpazga ko'rinadi. Shu ma'qulmi?
- **WLCM:** bitta buyurtmaga ikkinchi to'lovni rad etadimi; muddati o'tgan buyurtma qanday holatda qaytadi (sandbox'da sinaladi, pastda).
- **Landing narx kartasi:** "hammasi bitta oylik narxda" deydi. Buyurtma uchun narxi bor tarif ishlatilsa, karta to'liq bo'lmaydi.
- **Admin panelda** holat uchun ham `Badge` ishlatiladi (Astryx qoidasi: faqat sonlar uchun). Qoladimi?
- **Hisob-faktura kuni:** oylik hisob 1-sanada 03:00 da chiqadi. Oshpaz o'tgan oyning oxirgi menyusiga shu kuni soat 03:00 dan keyin qo'shgan buyurtma hech bir hisobga kirmaydi (muddat bir kun, `OrderChangeRules.AddDays`). Faqat buyurtma uchun narxi bor tarifda ahamiyatli. Hisobni 2-sanaga ko'chirish buni yopadi. Ko'chiramizmi?
- **Zaxira kuniga bir marta** (03:30) va har deploy'dan oldin olinadi: server butunlay yo'qolsa, bir kungacha bo'lgan buyurtma va to'lovlar yo'qolishi mumkin. Ko'proq oshpaz kelganda tez-tez qilamizmi (masalan, har 6 soatda)?

## Qo'lda sinov

### Audit relizi: test serverda, production'dan oldin

1. [ ] **Kirish.** Mini App'ni iPhone, Android, Telegram Desktop va Telegram Web'da to'rt yo'l bilan ochish: menyu tugmasi, shaxsiy chatdagi tugma, guruh postidagi tugma, bot profili. Kirmasa API logida sababi bor: "Mini App login rejected". Admin panelga kirish.
2. [ ] Mini App ranglari yorug', qorong'i va o'zgartirilgan mavzuda; mavzuni ilova ochiq turganda almashtirish. Telefon sozlamasida yozuvni kattalashtirib yoki shriftni almashtirib (Samsung, Xiaomi) ham ko'rish: tugma va pastki qator yozuvlari sig'adi.
3. [ ] Ekran o'qigich (VoiceOver, TalkBack): yangi ekranning sarlavhasi o'qiladi, tasdiqlash savoli xavfsiz tugmasida turadi, klaviatura o'zi ochilmaydi.
4. [ ] Internetsiz: ilova "Qaytadan urinish"ni ko'rsatadi; kuryer sahifasida manzillar va yozilgan summa qoladi.
5. [ ] Ilova 12 soatdan ortiq ochiq turgandan keyin ham ishlaydi, qayta kirish so'ramaydi.
6. [ ] Kechagi guruh postining tugmasi: yopilgan menyu va "Bugungi menyuga o'tish".
7. [ ] Oshpaz: xatosi bor forma (fokus xato maydonga o'tadi), narxga "25.000" yozish, xaritasiz yetkazish shartlari (nuqta bot orqali).
8. [ ] Oshpaz: qisman to'langan buyurtma "Xulosa", `/summary`, "Kuryer" va kuryer sahifasida faqat qoldig'i bilan; taksi buyurtmasi bor kunda "O'zim yetkazaman".
9. [ ] Oshpaz: telefon mijoziga buyurtma (yetkazish narxi va jami to'g'ri); cheki tasdiqlangan buyurtmadan taom olib tashlash (qaytadigan summa so'raladi). Ikki telefonda bitta buyurtmani ochib, birida o'zgartirib, ikkinchisida saqlash (rad etiladi va yangisi ko'rinadi); kuryer summani tuzatgandan keyin eskisini tasdiqlash (rad etiladi).
10. [ ] Oshpaz: rejalashtirilgan menyuning yagona taomini arxivlash: menyu ochilmaydi, bot sababini yozadi. Ochiq menyuga ikkinchi guruhni qo'shish: post faqat o'sha guruhga boradi.
11. [ ] Oshpazning test botini BotFather'da o'chirish: 5 daqiqada egasiga xabar, panelda "Botni uzish", oshpazga "Botimni yaratish", yangi bot eski guruhga ulanadi.
12. [ ] Mijoz: Profil → "Ma'lumotlarimni o'chirish" to'lanmagan buyurtma turganda (sabablari chiqadi) va hammasi yopilgach ("Ma'lumotlaringiz o'chirildi", qayta ochsa yangi mijoz). Oshpaz: telefon mijozining kartasida shu ish; eski buyurtmasi summasi bilan "O'chirilgan mijoz" nomida qoladi.
13. [ ] Admin: rol oynasi, telefonda sana maydonlari, oshpaz kartasi ochiq turganda bloklash, to'lanmagan hisob-fakturasi bor oshpazda "Egasini bo'shatish" (rad etiladi).
14. [ ] Ilova ochiq turganda deploy: keyingi ekran sahifani bir marta o'zi yangilaydi.
15. [ ] Oshpaz: bugungi menyuga "Belgilangan vaqtda" deb o'tib ketgan vaqtni yozish (rad etiladi, guruhga hech narsa chiqmaydi), ertaga 08:00 (rejalashtiriladi). "Buyurtmalar" va "Xulosa" ekranini muddat tugashigacha ochiq qoldirish: 10 soniyacha ichida yopilgan holat, "To'landi" tugmalari va yakuniy ro'yxat o'zi chiqadi.
16. [ ] Kuryer sahifasi ochiq turganda oshpaz naqd to'lanadigan buyurtmani bekor qiladi, kuryer "Naqd oldim"ni bosadi: sababi tepada, manzil ro'yxatdan ketadi.
17. [ ] Oshpaz: eski to'lanmagan buyurtmasi va hali ko'rilmagan cheki bor mijozning kartasi: to'lov formasi chekni aytadi va o'sha chekni ochadi. "Mijozlar"da menyusi hali ochiq mijoz "Menyu hali ochiq" bilan turadi, "To'langan"da emas (ruscha ham sig'adi).
18. [ ] Yomon aloqada (bosishi bilan parvoz rejimi): "+15 daqiqa", mijoz kartasida to'lov, yangi taom, admin panelda "Oshpaz yaratish". Aloqa qaytgach ekran serverdagini ko'rsatadi, qayta bosish ikkinchisini yaratmaydi.
19. [ ] Oshpaz: Sozlamalarda botning nomi ham pastdagi bitta "Saqlash" bilan saqlanadi. iPhone'da ilova to'liq ekranda ochilsa, menyu toifalari va qisqa xabarlar Telegram tugmalari ostida qolmaydi.
20. [ ] Admin, telefonda: Sozlamalar → bot matni oynasining uchta tugmasi kesilmagan (o'zbekcha, ruscha); Buyurtmalar → "Oshpaz ID"ga tez yozilgan raqam to'liq qoladi va ro'yxat o'sha oshpazniki; Xabarnoma → matn yozib turib panel tilini almashtirish (matn qoladi), qoralamada "Davom ettirish" (avval so'raydi), "Menga sinov", "Yuborish" (oxirgi savoldagi son hozirgi oshpazlar soni; sinovda "Yopish"); egasi yo'q oshpaz kartasini aloqasiz ochish ("Qayta urinish", keyin telefon maydoni); Audit log → "Sabab" so'z bilan. iPhone'dan "Oshpaz yaratish"ga galereyadagi rasm bilan.

Production relizidan keyin: `dc logs api | grep "without a public visitor address"` hech narsa chiqarmasligi, birinchi start logida WLCM sandbox kalitlari haqida ogohlantirish bo'lishi kerak. Avval egasidan bo'shatilgan oshpazlarning "Billing" tabida eski egasining to'lanmagan hisob-fakturasi qolmaganini ko'ring.

### WLCM (sandbox)

- [x] Click va Payme to'lovi oxirigacha (2026-12-18).
- [ ] Bitta buyurtmaning ikkala havolasida to'lash.
- [ ] Muddati o'tgan buyurtmaning holati.
- [ ] Qo'lda "to'landi" qilingan hisob-fakturaga keyin ilova to'lovi; qo'lda yopilganda WLCM'dagi buyurtma bekor bo'lishi.
- [ ] Webhook'siz to'lov: 10 daqiqada `wlcm-reconcile` yozadi.

### Oldingi qadamlar

Setlar, chek, ingliz tili, yetkazish shartlari, bonuslar, menyu qoidasi va landing sayqalining belgilanmagan sinovlari arxivda, "Ochiq PR'lar" bo'limida. Yuqoridagi ro'yxat o'tgach, ularning ko'pi shu yo'lda ko'riladi.

## Keyingi qadamlar

**21-qadam, oshpaz sayti** (dizayn `docs/superpowers/specs/2026-12-29-cook-site.md`):

- 0-PR sinovi: `*.preppa.uz` bitta tunnel hostname'i bilan ishlaydi, havola rasmi WebP'da chiqadi, iPhone'da Instagram (story, Direct) → Telegram ochiladi. **Android va profil havolasi sinalmagan**: 2-PR'dan oldin. Sinov sahifasi egasining kompyuterida `~/preppa-sinov`da ishlab turibdi; tugagach konteynerlar, `preppa-sinov` tunnel'i va `*`, `aniq` DNS yozuvlari o'chiriladi (reja, 6-bo'lim).
- 1-PR: API (`/api/store`, `/api/cook/site`), merge qilindi (#79).
- 3-PR: savat, bot, Mini App, merge qilindi (#81, 2026-12-30).
- Telefon sinovi: test serverda (yuqorida, "Holat"). Oldingi soxta oshpazli stack (`preppa-sayt-sinov`) to'xtatilgan. Sinov tugagach u, `preppa-sinov` tunnel'i va `*` hamda `aniq` DNS yozuvlari olib tashlanadi.
- 2-PR, merge qilindi (#80): sahifa (`StorePage`, `web/miniapp/src/store`), Caddy bloki, compose. Production'da sayt yo'q, `STORE_HOSTS` va `STORE_HOST_SUFFIX` qo'yilmaguncha (DEPLOY.md 6.3). Sayt yoqadigan ekran 4-PR'da: test serverda ungacha API yoki SQL bilan yoqiladi.
- 3-PR, branch `step-21-cook-site-cart`: saytda savat (`/savat`), `web_carts`, `cook_site_days`, `orders.source` (`WebCarts` migratsiyasi), bot `/start w_<token>`, Mini App `WebCartScreen`, oshpazda "Saytdan" belgisi. **Haqiqiy bot bilan sinalmagan**: buning uchun test server kerak.
- 4-PR: Sozlamalar → "Saytim", admin panelda oshpaz kartasi → "Sayt" (nom, yoqish/o'chirish, 30 kunlik ko'rsatkich), "Egasini bo'shatish" saytni o'chiradi, mezonlar SPEC'ga ko'chdi. Qo'lda qolgani SPEC'da `— qo'lda:` bilan.
- Qaror (Claude, egasi ko'rib chiqadi): owner o'chirgan saytni oshpaz o'zi qayta yoqa oladi; butunlay to'xtatish uchun oshpaz bloklanadi.

1. Egasining test serverdagi sinovi (yuqorida, "Audit relizi" va 21-qadam).
2. Reliz (`staging` → `master`), "Deploy production", DEPLOY.md 11.
3. WLCM production kalitlari, birinchi haqiqiy to'lov (DEPLOY.md 9).
4. Birinchi oshpazlar, fikrlari `docs/FEEDBACK.md`ga (`docs/BOSHLASH-2.md` 4-bo'lim).
5. Katta versiyalar, har biri alohida qadam: .NET 11 (EF Core 11 va Npgsql 11 bilan), admin panelda react-router 8.
6. 3-bosqich: SPEC "Qurish tartibi", "(backlog: birinchi oshpazlar talabiga qarab)" bandlari.

## Merge qilingan branch'lar

2026-12-25 da `staging`ga to'liq kirgan 53 ta branch. O'chirish egasining qarori; hammasini birdaniga:

```bash
git fetch --prune
git branch -r --merged origin/staging | sed 's# *origin/##' | grep -vE '^(staging|master|HEAD.*)$' | xargs -n 1 git push origin --delete
```

`audit-fixes`, `backup-r2`, `bot-language`, `bot-language-first`, `ci-caddy-retry`, `cook-bot-routing`, `deploy-test-server`, `docs-boshlash-2`, `ef-command-log-warning`, `feat/cook-bonus`, `feat/cook-handover`, `feat/customers-screen`, `feat/delivery-terms`, `feat/future-menus`, `feat/menu-requires-dishes`, `feat/ownerless-cook`, `feat/release-cook-owner`, `fix-adminpanel-test`, `fix-landing-logo-e2e`, `fix-tunnel-health-dns`, `handoff-notes`, `handoff-public-window`, `landing-cart-shot`, `landing-polish`, `landing-unpaid-assets`, `miniapp-redesign`, `miniapp-ui-fixes`, `prod-deploy`, `prod-r2-landing`, `prod-server-setup`, `receipt-cook-messenger`, `receipt-fixes`, `remove-credit`, `rename-preppa`, `sets-spec`, `spec-addresses`, `step-10-debts`, `step-11-billing`, `step-12-reports`, `step-13-courier`, `step-14-admin`, `step-15-backlog-ru`, `step-15-landing-ru`, `step-16-card-receipt`, `step-17-sets`, `step-18-english`, `step-19c-wlcm-billing`, `step-5-cook-mode`, `step-7-close-deadlines`, `step-8-owner-admin-landing`, `step-9-addresses`, `step14-followup`, `wlcm-client-0.1.0`.

Kirmaganlari (o'chirilmaydi yoki alohida qaraladi): `docs-paylov` (Paylov shartnomasi mazmuni), `card-receipt-payment`, `cook-bot-routing-spec`, `pr-assets/*` (eski PR'lardagi rasmlar), Dependabot'niki.

## Qarorlar

Bir qatordan; to'liq matni havolada. SPEC'da yozilgani SPEC'da o'qiladi.

**Mahsulot**
- Nasiya yo'q, faqat naqd va karta; foydalanuvchi matnida "to'lanmagan" (2026-12-07; SPEC, `docs/superpowers/plans/2026-12-07-remove-credit.md`).
- Mijozda avans bo'lmaydi: ortiqcha to'lov rad etiladi, ortig'i `refund` bilan qaytadi (2026-12-05; SPEC "To'lov").
- Kuryer kiritgan naqd mijozga darhol to'langan, oshpazga tasdiqdan keyin (2026-12-08; SPEC "Kuryer").
- "Ofis" emas, "manzil"; shaxsiy manzilni faqat mijoz, oshpaz va o'sha kungi kuryer ko'radi (2026-12-05; SPEC "Manzillar va xarita").
- Yetkazish shartlari hamma manzilga bitta, oshpazniki; olib ketish manzilsiz (2026-12-09; `docs/superpowers/specs/2026-12-09-step-19-delivery-terms.md`).
- Taomsiz menyu saqlanmaydi (2026-12-16; `docs/superpowers/specs/2026-12-16-menu-requires-dishes.md`). Menyu qatoriga 5 tagacha bonus (2026-12-16; `docs/superpowers/specs/2026-12-16-cook-bonus.md`).
- Ingliz tili faqat o'zi tanlasa (2026-12-08; `docs/superpowers/plans/2026-12-08-step-18-english.md`).
- Xarita: MapLibre 5.24.2 va OpenFreeMap; o'zimizda tile server yo'q (2026-12-05, 2026-12-06; SPEC).
- Support uchun "owner tasdig'i" oqimi, oshpazga "admin kirdi" xabari yo'q (2026-12-05; arxiv, 14-qadam qarorlari).

**Billing**
- Narx kodda emas, panelda; hisob-faktura o'tgan oy uchun, faqat to'liq to'lov (2026-12-05; SPEC "Billing").
- To'lov WLCM orqali, landing'da Click, Payme, Uzum, Alif, Paylov emas (2026-12-18; `docs/superpowers/specs/2026-12-18-wlcm-invoice-payment-design.md`).
- Oshpazni bo'shatish eski egasining telefoni va kartasini o'chiradi (2026-12-11; `docs/superpowers/specs/2026-12-10-cook-handover.md`).

**Ishlatish**
- Production Eskiz VPS'da, bo'sh bazadan boshlangan; shaxsiy ma'lumot O'zbekistonda (2026-12-12; `docs/superpowers/plans/2026-12-12-production-deploy.md`).
- `staging` = test server, `master` = production (2026-12-13; `CLAUDE.md`).
- Shifrlangan zaxira R2'da ham turadi (2026-12-16; DEPLOY.md 3.4). Cheklar ham, shifrlangan holda (2026-12-07; SPEC).
- Platforma nomi Preppa, logotip "Qalpoq" (2026-12-14; `docs/brand/preppa/logo/`). Hozirgi landing dizayni qoladi (2026-12-17).

**Audit (2026-12-22)**: egasi "qolgan hammasini to'g'irlash kerak" dedi, tanlovlarni Claude qildi; ma'qul bo'lmagani aytilsa, qaytariladi.
- Oshpaz menyu sanasidan keyingi kun oxirigacha buyurtma qo'shadi, 7 kun ichida o'zgartiradi yoki bekor qiladi, keyin 409 `menu_finished`; to'lov yozish cheklanmaydi.
- Eskirgan ekrandan saqlash rad etiladi: `order_changed` (buyurtma), `amount_changed` (tasdiqlanayotgan summa).
- To'lanmagan hisob-fakturasi bor oshpazning egasi bo'shatilmaydi (409 `open_invoices`).
- Production'da sandbox kalitlari faqat `WLCM_SANDBOX_COOK_IDS`dagi oshpazlarga ishlaydi.
- CSP avval faqat hisobot beradi, `CSP_ENFORCE=true` bilan majburiy bo'ladi. Admin panelda `'unsafe-eval'` qoladi (Telegram kirish vidjeti).
- Maxfiy kalitlarni CI'da `gitleaks` qidiradi (CodeQL emas); Dependabot Actions, Dockerfile va compose fayllarini oyda bir marta tekshiradi.
- 2026-12-18 gacha bo'lgan migratsiyalar bitta boshlang'ich migratsiyaga yig'ildi. Undan eski lokal baza qayta yaratiladi: API ishga tushmay, buyruqni o'zi aytadi.
- GitHub'da "branch'ni avtomatik o'chirish" yoqilmaydi: reliz PR'idan keyin `staging`ni ham o'chirib yuborardi. Qadam branch'i `gh pr merge <n> --merge --delete-branch` bilan o'chadi.
- Mezon #50 (qoralamadagi yashirin taomni sotuvga qo'yish) kodda emas, SPEC matnida to'g'rilandi: so'rovda narx ham, limit ham bor.
- Mijoz ma'lumotini o'chirish: Telegram mijoz hamma oshpazda birdaniga (Profil), telefon mijozni oshpaz o'z kartasidan. Tarix va summalar ismsiz qoladi. Topshirilmagan buyurtma, to'lanmagan summa, tasdiqlanmagan naqd yoki chek turganda o'chmaydi. Zaxiradan tiklash undan keyin o'chirilganlarni qaytaradi: ular qayta o'chirishi kerak bo'ladi.
- API kontrakti: C# so'rov va javob recordlari `web/contract/openapi.json`da, ikkala ilovaning TypeScript turlari build'da shu fayl bilan solishtiriladi. Eski ilova bilan moslik uchun yangi so'rov maydonlari (`expectedVersion`, `amount`, `payments`) ixtiyoriy.
- NuGet paketlari `packages.lock.json` bilan mahkamlangan; paket o'zgarsa `dotnet restore --force-evaluate` (DEPLOY.md 8.2). Dependabot lock fayllarni o'zi yangilaydi (#76 da ko'rildi).
- `src` ostidagi fayl 600 qatordan oshmaydi: `OrderService`, `CookMenuEndpoints`, `PlatformUpdateHandler`, `AdminCookEndpoints` vazifa bo'yicha bo'lindi (xatti-harakat o'zgarmagan).
- Javobi yo'qolgan so'rov: yangi taom, set, manzil va paneldagi oshpaz formaning o'z raqami (`client_request_id`) bilan saqlanadi, qayta bosish birinchisini yangilaydi (oshpazni o'zgartirmay ochadi). Telegram qabul qilib, javobi yetib kelmagan xabar yuborilgan hisoblanadi.
- Egasi qo'lda qaytargan oshpaz (`churned`, `suspended` → ishlayotgan) o'sha kundan 30 kun davomida faolligi yo'qligi uchun yana "ketgan" deb belgilanmaydi.
- Mini App'ning JS hajmi 248 KB (2026-12-29), chegara 250 KB: keyingi yangi ekrandan oldin shuni hisobga oling.
