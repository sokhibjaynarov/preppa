# 19c-qadam: obunani ilova orqali to'lash (WLCM) — dizayn

**Holat:** loyiha, Sokhib tasdig'ini kutmoqda (2026-12-18). Yo'l: A (har ilovaga alohida tugma, Preppa havolasi orqali).
**Ko'rib chiqish:** mustaqil review'ning 2 blocker va 7 should-fix topilmasi shu versiyaga kiritilgan.
**Asos:** `staging` `d1a823e`. Branch: `step-19c-wlcm-billing` (`staging`dan), PR → `staging`.
**Paket:** `Wlcm.Client` + `Wlcm.Client.AspNetCore` `0.1.0-rc.1` (nuget.org). Sinov muvaffaqiyatli bo'lsa, `0.1.0` chiqariladi va Preppa unga o'tadi.

Talab (Sokhib, 2026-12-18): "Preppada ishlatib tekshiraylik, o'xshasa keyin 0.1.0'ni chiqaramiz, landingga oshpaz qaysi applar orqali to'lov qila olishini ham chiqarsak"; "Hamma ilova bilan ishlaydi, hali prod kalitlarini olmadim, yaxshilab tekshiraylik".

## 0. Hozirgi holat (kod bo'yicha)

- `GenerateInvoices` har kuni 03:00 da o'tgan oy uchun `invoices` qatorini yaratadi. Summa yaratilganda qotadi.
- Oshpaz billingni faqat platforma boti xabarlaridan oladi. Xabar turlari:
  - `bot.invoice_issued`: `InvoiceGenerator.cs:191`;
  - `bot.invoice_reminder`: `InvoiceActions.RemindAsync`;
  - `bot.invoice_overdue` va `bot.cook_past_due`: `TrialAndDueChecks.cs:130,144`.
- Xabarlardagi `{card}` o'rniga platforma kartasi (`settings.platform_payment_details`) yoki support aloqasi qo'yiladi.
- Oshpaz kartaga pul o'tkazadi, owner "To'landi" bosadi: `InvoiceActions.MarkPaidAsync`. U cook qatorini `FOR UPDATE` bilan qulflaydi, `pending`dan compare-and-set qiladi, audit `invoice.mark_paid` yozadi, `CookStatusRecovery` ishlaydi va `bot.invoice_paid` yuboriladi.
- `PaymentMethod` (`cash`, `card`, `click`, `payme`) hisob-faktura bilan mijoz to'lovlari (`payments`) uchun umumiy: `ck_invoices_method` va `ck_payments_method` ikkalasi shu enum'dan.
- Inline URL tugmalar `BotOutbox.Send(..., markup)` orqali yuboriladi (`PlatformAlerts.SendText` markup oladi, `SendKeyed` olmaydi).
- SPEC 20-qadam ("3-bosqich: Click/Payme") boshqa narsa haqida: mijoz oshpazga uning o'z merchanti orqali to'laydi. Bu qadam oshpazning platformaga obuna to'lovi. 20-qadam o'zgarmaydi.

## 1. Qarorlar

1. **Faqat havola orqali to'lov.** Kartani bog'lab avtomatik yechish yo'q: WLCM karta kiritish web view'ini hali hujjatlashtirmagan. Karta ma'lumoti Preppa'ga hech qachon kelmaydi.
2. **Har billing xabarida ilova tugmalari.** `invoice_issued`, `invoice_reminder`, `invoice_overdue`, `cook_past_due` xabarlarining har biriga yoqilgan har ilova uchun bitta URL tugma qo'shiladi, qatorda ikkitadan.
   - Tugma nomi ilova nomi (Click, Payme…), tarjima qilinmaydi.
   - `{card}` qismidan keyin yangi `bot.invoice.apps` qatori turadi ("Yoki pastdagi ilovalardan biri orqali to'lang"). Mavjud shablon matnlari o'zgarmaydi.
   - `bot.invoice_paid` xabarida tugma yo'q.
3. **Tugma Preppa havolasini ochadi:** `{Telegram:WebhookBaseUrl}/pay/{ref}/{provider}`. `ref` = `<invoiceId>_<16 hex>`, HMAC-SHA256: kalit JWT kalitidan HKDF bilan olinadi (`preppa/invoice-pay/v1`), `GroupRefs` usulida. Servisda `TryRead` bo'ladi, `TryParse` emas.
   - Havolada muddat yo'q: hisob-faktura `pending` ekan, u ishlaydi.
   - Havolani bilgan kishi faqat shu hisob-fakturani to'lay oladi va summa bilan davrni ko'radi. Shuning uchun `ref` path'da turishi (log, Sentry) xavfli emas: kuryer tokenidan farqi shu.
4. **Bitta hisob-fakturaga bitta jonli WLCM buyurtmasi**, oshpaz birinchi bosganda yaratiladi.
   - Hamma ilovalar shu buyurtmaning havolasini oladi (`GenerateLinkAsync(orderId, provider)`). Havola har bosishda yangidan olinadi: muddati noma'lum, kesh yo'q.
   - WLCM to'langan buyurtmani ikkinchi marta qabul qilmasligi kerak. Bu tekshirilmagan (sandbox, §13), shuning uchun Preppa ikkinchi to'lovni o'zi aniqlaydi: boshqa `payment_id` bilan kelgan `state=2` owner'ga ogohlantirish beradi (§4).
5. **Tarmoq chaqiruvi tranzaksiya ichida emas.** WLCM chaqiruvlari qisqa DB yozuvlari orasida bo'ladi: ochiq tranzaksiya ham, qulf ham ushlanmaydi (§3–§5).
6. **To'lov faqat qayta tekshirilgan holat bilan yoziladi.** Webhook imzosini paket tekshiradi, keyin holat `GetStatusAsync` bilan qayta so'raladi (imzosiz maydonlarga ishonilmaydi).
   - Shart: `State == Success` va `!IsCancelled` va `Amount` = buyurtma summasi. Faqat `is_paid`ga qaralmaydi: qaytarilgan buyurtmada u `true` qolishi mumkin.
   - Shart bajarilsa, hisob-faktura `paid` bo'ladi. Bu `MarkPaidAsync` bilan bitta yadro orqali o'tadi: cook `FOR UPDATE`, compare-and-set, `CookStatusRecovery`, `bot.invoice_paid`.
   - Audit: `invoice.paid_online`, `actor_type = system`. `cook.status_auto` ham `system`. Hozirgi kodda actor `Owner` deb qattiq yozilgan, unga parametr qo'shiladi.
7. **Qo'llab bo'lmaydigan pul.** Uch holat: (a) hisob-faktura allaqachon `paid` (qo'lda yoki boshqa to'lov bilan) yoki `cancelled`; (b) summa mos emas; (c) shu buyurtmaga ikkinchi `payment_id` keldi.
   - Uchalasida hisob-faktura o'zgarmaydi va owner'larga bir marta `owner.wlcm_payment_unapplied` boradi (kalit `payment_id` bo'yicha).
   - Matnda oshpaz, summa, ilova va hisob-fakturaning holati bo'ladi; qo'lda yopilgan bo'lsa, usuli ham. Bu owner yagona haqiqiy to'lovni qaytarib yubormasligi uchun.
   - Pulni owner WLCM kabinetidan qaytaradi.
8. **Qaytarish.** To'langandan keyin `-2` kelsa, `owner.wlcm_refunded` boradi. Hisob-faktura avtomatik qayta ochilmaydi.
9. **Webhook majburiy emas.** `wlcm-reconcile` job har 10 daqiqada ochiq buyurtmalarni tekshiradi (§5). Webhook kelmasa ham to'lov ko'pi bilan 10 daqiqada yoziladi.
10. **Karta qoladi.** Kartaga o'tkazish va owner'ning "To'landi" tugmasi avvalgidek ishlaydi.
11. **Kalitlarsiz o'chiq.** `Wlcm` sozlamalari bo'sh bo'lsa (yoki `Telegram:WebhookBaseUrl` bo'sh bo'lsa) tugma ham, `bot.invoice.apps` qatori ham chiqmaydi. `/pay` 404 beradi, webhook endpoint xaritalanmaydi, job hech narsa qilmaydi. Production prod kalitlari kelguncha hozirgidek ishlaydi.
12. **Ilovalar ro'yxati sozlamada:** `Wlcm:Providers`, standart `click,payme` (sandbox faqat shularni qamraydi).
    - Uzum, Paylov va Alif WLCM README'si bo'yicha faqat production'da ishlaydi. Production'da har biri bitta haqiqiy to'lovdan keyin ro'yxatga qo'shiladi (`WLCM_PROVIDERS`).
    - UzQR standartda yo'q: u QR kod beradi, o'sha telefonda foydasiz.
13. **Qaytish:** `return_url` = `https://t.me/<platforma boti>` (`PlatformBot.GetUsernameAsync`).
14. **WLCM buyurtma tavsifi** shaxsiy ma'lumotsiz: `Preppa obunasi 01.11.2026 – 30.11.2026` (oshpaz nomi va telefoni yo'q).

## 2. Ma'lumotlar modeli (migratsiya `WlcmOrders`, orqaga mos)

Yangi `invoice_payment_orders` jadvali (oshpazga tegishli, tenant filtri bilan; platforma kodi `IgnoreQueryFilters([TenantFilter.Name])` ishlatadi):

| ustun | tur | izoh |
|---|---|---|
| id | bigint PK | |
| cook_id | bigint FK → cooks | qoida: oshpaz jadvalida `cook_id` bor |
| invoice_id | bigint FK → invoices (Restrict) | |
| attempt | int | 0, 1, 2… |
| external_id | text, unique | `<Wlcm:OrderPrefix>-inv-<invoiceId>` (`attempt` > 0 bo'lsa `-r<attempt>`) |
| wlcm_order_id | bigint null, unique | WLCM `order_id` |
| amount | bigint | butun so'm, hisob-faktura summasi |
| status | text, check | `creating`, `open`, `paid`, `unapplied`, `cancelled`, `failed`, `unknown` |
| last_provider | text null | oxirgi havola olingan ilova (`gateway` noma'lum bo'lsa `method` shundan) |
| provider | text null | to'lov kelgan ilova (`gateway`) |
| payment_id | bigint null | qo'llangan WLCM `payment_id` |
| created_at, updated_at, paid_at | timestamptz | |

- **Indeks:** partial unique `(invoice_id) WHERE status IN ('creating','open')`, ya'ni bitta hisob-fakturaga bitta jonli buyurtma. `paid` indeksda yo'q.
  - Kech kelgan to'lov eski (`cancelled`, `unknown`) qatorga ham yoziladi va indeksga urilmaydi.
  - `ApplyAsync` har qanday holatdagi qatorni qabul qiladi.
- **`Wlcm:OrderPrefix`:** standart `preppa`; test server `stg`, lokal `dev`. Bitta sandbox kaliti bir nechta bazada ishlatilsa ham `external_id`lar to'qnashmaydi.
- **Hisob-faktura uchun alohida enum `InvoicePaymentMethod`:** `cash`, `card`, `click`, `payme`, `uzum`, `alif`, `paylov`, `uzqr`.
  - `invoices.method` ustuni o'sha matn bo'lib qoladi, faqat `ck_invoices_method` kengayadi.
  - Mijoz to'lovlari (`payments`, `PaymentMethod`, `ck_payments_method`) o'zgarmaydi.
  - Admin `MarkInvoicePaidRequest` yangi enum'ga o'tadi, JSON nomlari bir xil.
- **Qaytishda moslik:** production kalitlari yoqilib, yangi qiymatli qator (`uzum`…) yozilgandan keyin 19c'dan oldingi release'ga qaytib bo'lmaydi (admin ro'yxati enum'ni o'qiy olmaydi). Prod kalitlari 19c'dan keyingi release'da yoqiladi; bu `docs/deploy/DEPLOY.md`ga yoziladi.
- **Yangi shablonlar** (uz, ru, en; `DefaultTemplates` va migratsiya, mavjud matnlar o'zgarmaydi): `bot.invoice.apps`, `owner.wlcm_payment_unapplied` va uning sabablari `owner.wlcm_reason.{invoice_paid,invoice_cancelled,amount_mismatch,second_payment}`, `owner.wlcm_refunded`, `owner.wlcm_orphan`, `owner.wlcm_unavailable`. Entity `InvoicePaymentOrder` (paketdagi `Wlcm.Orders.WlcmOrder` bilan nom to'qnashmasin).

## 3. `GET /pay/{ref}/{provider}` (anonim, `.AllowAnonymous()`)

1. **Tekshiruv.** `ref` va `provider` (`Wlcm:Providers`da bormi) tekshiriladi. Xato bo'lsa yoki WLCM o'chiq bo'lsa, 404 sahifa. Rate limit: hisob-faktura bo'yicha daqiqasiga 20 (IP proxy ortida ishonchsiz), oshsa 429 sahifa.
2. **Hisob-faktura.** U `pending` bo'lmasa, sahifa: "Bu hisob-faktura to'langan" yoki "bekor qilingan".
3. **Jonli buyurtmani olish yoki yaratish:**
   - `INSERT … SELECT … WHERE invoice.status = 'pending' ON CONFLICT DO NOTHING` (status `creating`), commit.
   - **Qator yozilgan bo'lsa (biz yaratyapmiz):** `Orders.CreateAsync` tranzaksiyadan tashqarida, `CancellationToken.None` bilan chaqiriladi. Oshpaz brauzerni yopsa ham natija yo'qolmaydi; keyingi DB yozuvi ham `None` bilan. Natija:
     - muvaffaqiyat: `UPDATE … SET wlcm_order_id, status='open' WHERE id=@id AND status='creating'`. 0 qator bo'lsa, `wlcm_order_id` baribir yoziladi (holat o'zgarmaydi) va redirect qilinmaydi: "bir oz kuting" sahifasi. Shunda webhook bu buyurtmani taniydi;
     - 409 (`external_id` avval ishlatilgan, masalan baza tiklangandan keyin): qator `unknown` bo'ladi va darhol `attempt+1` bilan yana uriniladi, ko'pi bilan 5 marta. Buyurtma yaratish pul o'tkazmaydi;
     - aniq rad (4xx, 409 emas): `failed`, xato sahifasi;
     - `OutcomeUnknown` yoki timeout: `unknown`. Buyurtma WLCM'da bo'lishi mumkin, lekin havolasi hech kimda yo'q.
   - **Qator yozilmagan bo'lsa (jonli qator bor):**
     - `open`: o'shani ishlatamiz;
     - 2 daqiqadan yosh `creating` (parallel bosish): ~5 s kutib qayta o'qiymiz, hali `creating` bo'lsa "bir oz kuting" sahifasi;
     - 2 daqiqadan eski `creating` (jarayon uzilgan): `unknown` qilinadi va yangi urinish boshlanadi (client timeout 30 s).
4. **Havola.** Redirect oldidan hisob-faktura yana o'qiladi: `pending` bo'lmasa, 2-banddagi sahifa. Keyin `last_provider` yoziladi va `Orders.GenerateLinkAsync(orderId, provider, returnUrl)` → `302` `checkout_url`ga.
5. **WLCM xatosi.** Havola olinmasa, `GetStatusAsync` bilan tekshiriladi:
   - buyurtma WLCM'da bekor qilingan yoki muddati o'tgan bo'lsa: qator `cancelled`, keyingi bosish yangisini yaratadi;
   - to'langan bo'lsa: `ApplyAsync` va "to'langan" sahifasi;
   - boshqa holatda sahifa: "To'lov xizmati hozir javob bermadi. Birozdan keyin urinib ko'ring yoki karta orqali to'lang." Status 502, log'da faqat `invoice_id`, `provider`, xato turi.

Sahifalar API'dagi kichik HTML (tashqi resurssiz, `Cache-Control: no-store`, `Referrer-Policy: no-referrer`, qat'iy CSP). Til: oshpaz egasining `users.language`. Matnlar kodda uz/ru/en, to'liqligi test bilan tekshiriladi: bu bot matni emas, `message_templates`ga kirmaydi.

## 4. Webhook `POST /wlcm/webhook`

- `MapWlcmWebhook<WlcmPaymentHandler>("/wlcm/webhook", sp => options.WebhookSecret)`: paket anonim kirish va imzoni o'zi qo'yadi. Faqat WLCM yoqilgan bo'lsa xaritalanadi.
- `HandlePaymentAsync(e)`:
  1. `State = 1` bo'lsa e'tibor berilmaydi.
  2. `Orders.GetStatusAsync(e.OrderId)` tranzaksiyadan tashqarida chaqiriladi. Xato bo'lsa throw → 500 → WLCM qayta yuboradi (yana reconcile ham bor).
  3. `invoice_payment_orders`dan `wlcm_order_id = e.OrderId` qidiriladi. Topilmasa: status `external_order_id` shu muhitning `<OrderPrefix>-` bilan boshlansa va to'langan bo'lsa, owner'larga bir marta ogohlantirish (kalit `wlcm-orphan:<orderId>:<paymentId>`). Boshqa holatda (boshqa baza yoki muhit) faqat log, 200.
  4. `OnlinePayments.ApplyAsync(row, e.PaymentId, status)` (job va `/pay` bilan bitta kod):
     - Bitta tranzaksiyada: cook `FOR UPDATE` → qator `FOR UPDATE`.
     - **To'lov** (§1.6 sharti):
       - qatorda `payment_id` yo'q va hisob-faktura `pending` bo'lsa: qator `paid` (`provider`, `payment_id`, `paid_at`), hisob-faktura compare-and-set bilan `paid`, audit, recovery, `bot.invoice_paid`;
       - qatorda shu `payment_id` bor: takror, hech narsa o'zgarmaydi;
       - boshqa hamma holat (hisob-faktura `pending` emas, summa mos emas, boshqa `payment_id`): qatorda `payment_id` yo'q bo'lsa `unapplied` + `payment_id`; keyin `owner.wlcm_payment_unapplied` bir marta (kalit `wlcm-unapplied:<paymentId>`).
     - **Bekor qilish:** to'lov qo'llanmagan qator `cancelled` bo'ladi. `paid` qator uchun `owner.wlcm_refunded` (kalit `wlcm-refunded:<orderId>`).
     - Commit, keyin `afterCommit.Run()`. Bot xabarlari outbox orqali commit bilan birga ketadi.
  5. Takrorlar: `(order_id, payment_id, state)` bo'yicha bir marta (paket README qoidasi). Qatorda saqlangan `payment_id` va kalitli owner xabarlari buni ta'minlaydi, alohida jadval kerak emas.
- Handler Telegram webhook konveyeriga kirmaydi, o'z qisqa tranzaksiyasini ochadi.

## 5. `wlcm-reconcile` job (Hangfire, har 10 daqiqa)

- **Qaysi qatorlar:** hamma `open` qatorlar, yosh chegarasi yo'q. Ular kam: har biri ochiq hisob-faktura yoki yaqinda yopilgan hisob-fakturaning buyurtmasi. Har biriga bitta `GetStatusAsync`:
  - to'langan: `ApplyAsync` (webhook kelmay qolgan holat);
  - WLCM'da bekor qilingan yoki muddati o'tgan: qator `cancelled`;
  - to'lanmagan, lekin hisob-faktura endi `pending` emas (owner qo'lda yopgan yoki bekor qilgan): `Orders.CancelAsync`.
    - `false` qaytsa, qator bekor qilinmaydi va holat qayta o'qiladi: shu orada to'langan bo'lishi mumkin.
    - Bekor qilingandan keyin holat yana o'qiladi. To'langan bo'lib chiqsa `ApplyAsync` (→ `unapplied`, owner xabari).
- **Eski `creating`:** 2 daqiqadan eskilari `unknown` bo'ladi.
- **Doimiy xato** (`403 ip_not_allowed`, kalit bekor qilingan, WLCM javob bermaydi): job run'i fail bo'ladi (Monitoring sahifasida ko'rinadi). Owner'larga `owner.wlcm_unavailable` ko'pi bilan 6 soatda bir boradi (`AlertThrottles`, `receipt-store-check` kabi).
- WLCM yoqilmagan bo'lsa, job darhol tugaydi.
- API testlari job'ni `RunOnceAsync([cookId])` bilan faqat o'z oshpazi uchun chaqiradi.

## 6. Webhook manzilini ro'yxatdan o'tkazish

`WlcmWebhookBootstrapper` (API ishga tushganda, `Jobs:RunServer` bo'lgan jarayonda; WLCM yoqilgan va `Telegram:WebhookBaseUrl` bor bo'lsa):
- `settings.wlcm_webhook`da `{id, url, sha256(secret)}` saqlanadi.
- URL yoki maxfiy kalit o'zgarsa, faqat saqlangan `id`dagi webhook o'chiriladi va yangisi yaratiladi. Boshqa muhitlarning webhook'lariga tegilmaydi: partnerda ko'pi bilan 3 ta, dev tunnel URL'i har safar o'zgaradi.
- Xato bo'lsa ogohlantirish log'i yoziladi, API ishga tushaveradi, keyingi start'da qayta uriniladi. To'lovlar baribir reconcile orqali yoziladi.
- Testlarda u standart o'chiq (`Wlcm:RegisterWebhook=false` `ApiFactory`da). Bitta alohida test o'z host'ida yoqadi.

## 7. Sozlamalar va deploy

- `Wlcm` bo'limi:
  - `Environment` (`Sandbox` | `Production`), `ApiKey`, `ApiSecret`, `WebhookSecret`;
  - `Providers` (standart `click,payme`), `OrderPrefix` (standart `preppa`), `RegisterWebhook` (standart `true`).
  - Kalitlar hammasi yoki hech biri: qisman to'ldirilsa, start'da xato beradi (R2 kabi). Noma'lum provider nomi ham start xatosi.
- Compose (`deploy/docker-compose.yml`, `deploy/prod/docker-compose.yml`, `.env.example`): `WLCM_ENVIRONMENT`, `WLCM_API_KEY`, `WLCM_API_SECRET`, `WLCM_WEBHOOK_SECRET`, `WLCM_PROVIDERS`, `WLCM_ORDER_PREFIX`, hammasi standart bo'sh. Yangi maxfiy kalit: `openssl rand -base64 32`.
- `AddWlcm(configuration.GetSection("Wlcm"))` faqat kalit bo'lsa chaqiriladi.
  - `HttpClient` `IHttpClientFactory`dan olinadi. WLCM URL'larida sir yo'q, imzo header'da, shuning uchun `TelegramHttp` cheklovi bu yerga tegishli emas.
  - Hedging handler qo'shilmaydi (paket qoidasi). Ulanish byudjeti o'zgarmaydi (yangi pool yo'q).
- **Production keyin:**
  - prod kalitlari;
  - Eskiz serverining statik IP'si WLCM whitelist'ida (aks holda `403 ip_not_allowed`);
  - `WLCM_ENVIRONMENT=Production`, `WLCM_ORDER_PREFIX=preppa`, `WLCM_PROVIDERS=click,payme`, keyin har ilova haqiqiy to'lovdan so'ng qo'shiladi;
  - qaytish qoidasi (§2).
  - Hammasi `docs/deploy/DEPLOY.md`ga yoziladi.
- **Test server:**
  - sandbox kalitlari, `WLCM_ORDER_PREFIX=stg`, webhook `https://preppa-api.neutron.uz/wlcm/webhook`;
  - kalitlarni `deploy/.env`ga Sokhib yozadi yoki ruxsat beradi.

## 8. Admin panel

- Hisob-faktura usuli nomlari: `method.uzum`, `method.alif`, `method.paylov`, `method.uzqr` (uz/ru/en). Enum xaritasi testi yangi qiymatlarni qamraydi.
- "To'landi" dialogidagi qo'lda tanlanadigan usullar o'zgarmaydi (naqd, karta, Click, Payme).
- Audit yorlig'i `audit.action.invoice.paid_online` (uz/ru/en). Support `invoice.` yozuvlarini avvalgidek ko'rmaydi.
- Yangi admin ekran yo'q: owner usulni, `paid_at`ni va auditni ko'radi.

## 9. Landing

- **Build o'zgaruvchisi** `PUBLIC_PAYMENT_APPS` (compose `LANDING_PAYMENT_APPS`, Caddy Dockerfile build arg, CI `vars.PROD_LANDING_PAYMENT_APPS`). Qiymati vergul bilan ro'yxat (`click,payme,…`). Noma'lum nom build'ni to'xtatadi.
  - Bo'sh bo'lsa blok ham, FAQ javobi ham yo'q ("landing bajarilmaganni va'da qilmaydi").
  - Production'da u prod to'lov ishlagan kuni `WLCM_PROVIDERS` bilan bir xil qilib to'ldiriladi. Ikkalasi alohida sozlanadi (biri build, biri runtime); bu `DEPLOY.md`da yoziladi.
- **Narx kartasi** (`Pricing.astro`): CTA ustida "Obunani to'lash:" va logolar qatori (har biri `alt` bilan, ilova nomi).
- **FAQ:** yangi savol "Obunani qanday to'layman?". Javob: hisob-faktura har oy botga keladi va uni ro'yxatdagi ilovalardan biri yoki karta orqali to'laysiz. Uch tilda.
- **Logolar:** har brendning rasmiy manbasidan, o'sha brendning qoidalari bilan; `web/landing/public/pay/*.svg`. WLCM jamoasining ruxsati (2026-12-17) Preppa saytida ko'rsatish haqida. Rasmiy SVG topilmasa, Sokhibdan so'rayman.
- **Matn:** "Pul Preppa orqali o'tmaydi" bloki mijoz pulini anglatadi va o'zgarmaydi. Yangi matn "obuna" deb aniq yozadi.
- **Testlar:** config unit (bo'sh, ro'yxat, noma'lum nom), build test (bor/yo'q), Playwright (logolar va FAQ faqat o'zgaruvchi bilan chiqadi; 390/360 px'da qatorga sig'adi).

## 10. Testlar (qabul mezonlari → test)

API testlari soxta WLCM bilan ishlaydi: `FakeWlcmApi` handler `ApiFactory`ning WLCM `HttpClient`iga beriladi, `FakeTelegramApi` kabi. Webhook testlari payload'ni test maxfiy kaliti bilan imzolaydi.

Test host'lari: umumiy host'da WLCM yoqilgan bo'ladi. Mavjud billing xabar testlari yangi qator va tugmalarga moslashtiriladi. "WLCM o'chiq" testi alohida host'da.

1. WLCM yoqilgan: 4 billing xabarida yoqilgan ilovalar tugmasi va `bot.invoice.apps` qatori bor, URL'lar imzolangan. O'chiq bo'lsa tugma ham, qator ham yo'q.
2. `/pay`: noto'g'ri `ref`, boshqa hisob-faktura id'si bilan eski imzo yoki yoqilmagan ilova → 404. Limitdan oshsa → 429.
3. `/pay`: birinchi bosishda bitta WLCM buyurtmasi yaratiladi, ikkinchi ilova o'sha `order_id`ni oladi (yaratish chaqiruvi 1 marta). `302` WLCM havolasiga.
4. `/pay`: parallel ikki bosish → WLCM'da bitta buyurtma.
5. `/pay`: 409 → o'sha so'rovda `-r1` bilan yaratiladi. `OutcomeUnknown` → keyingi bosish yangisini yaratadi. WLCM xatosi → 502 sahifa, oshpaz tilida.
6. `/pay`: so'rov uzilganda (`RequestAborted`) buyurtma natijasi baribir yoziladi, qator `creating`da qolmaydi.
7. `/pay`: to'langan yoki bekor qilingan hisob-faktura → tegishli sahifa, WLCM'ga chaqiruv yo'q. WLCM'da bekor qilingan buyurtma → qator `cancelled`, keyingi bosishda yangisi.
8. Webhook to'g'ri to'lov → hisob-faktura `paid`, `method` = ilova, audit `invoice.paid_online` (system), `trial` → `active` / `past_due` → `active`, oshpazga `bot.invoice_paid`.
9. O'sha webhook takrori → hech narsa o'zgarmaydi, xabar bitta.
10. Shu buyurtmaga boshqa `payment_id` bilan ikkinchi `state=2` → hisob-faktura o'zgarmaydi, owner'larga `owner.wlcm_payment_unapplied` bir marta.
11. Webhook imzosi noto'g'ri → 401, hech narsa o'zgarmaydi.
12. Status `is_paid = false`, yoki `is_paid = true` va `is_cancelled = true`, yoki `state ≠ 2` → hisob-faktura `pending` qoladi.
13. Summa mos emas → `pending` qoladi, qator `unapplied`, owner xabari bir marta.
14. Hisob-faktura allaqachon qo'lda `paid` yoki `cancelled` → o'zgarmaydi, owner xabarida qo'lda yopilgani va usuli bor.
15. Eski (`cancelled`) qatorga kech to'lov → 500 emas, `unapplied` yoki `paid` (hisob-faktura holatiga qarab).
16. To'langandan keyin `-2` → `owner.wlcm_refunded`, hisob-faktura `paid` qoladi.
17. Noma'lum `order_id`: shu prefiks va to'langan → owner ogohlantirishi bir marta; boshqa prefiks → 200, hech narsa.
18. `GetStatusAsync` xatosi → 500, hech narsa o'zgarmaydi.
19. Reconcile:
    - webhook kelmagan to'lov → `paid`;
    - qo'lda yopilgan hisob-fakturaning ochiq buyurtmasi → `CancelAsync`, `cancelled`;
    - `CancelAsync` `false` → qator `open` qoladi, holat qayta o'qiladi;
    - WLCM'da bekor qilingan → `cancelled`;
    - eski `creating` → `unknown`;
    - doimiy xato → run fail va owner xabari 6 soatda bir.
20. Bootstrapper: webhook bir marta ro'yxatdan o'tadi; URL yoki kalit almashsa, faqat saqlangan `id` o'chirilib yangisi yaratiladi; WLCM xatosi start'ni to'xtatmaydi.
21. Sozlamalar: kalitlar qisman to'ldirilsa start xatosi; noma'lum provider nomi xatosi.
22. Mavjud meta testlar:
    - `DefaultTemplatesTests` (yangi shablonlar uch tilda);
    - `AdminEnumMappingTests` (`InvoicePaymentMethod`);
    - audit yorlig'i testi;
    - `MessageTemplateWordingTests` ("qarz" yo'q);
    - `CliTests.ConnectionBudget`;
    - `ModelConventionTests` (yangi FK `Restrict`).
23. Landing testlari (§9).

**Sandbox tekshiruvi (test server, Sokhib bilan):**
- Click va Payme havolalari ochiladimi;
- sandbox'da to'lovni oxiriga yetkazib bo'ladimi;
- webhook keladimi va hisob-faktura o'zi yopiladimi;
- bitta buyurtmaning ikkala havolasini ochib, ikkalasida ham to'lab ko'rish (WLCM ikkinchisini rad etadimi; etmasa, 10-test holati);
- buyurtmani bekor qilish;
- webhook'siz to'lov (webhook vaqtincha o'chirilgan): reconcile yozadimi.

Test uchun hisob-faktura: test serverdagi mavjud `pending` hisob-faktura va admin "Eslatma yuborish". Bunday hisob-faktura bo'lmasa, `tools/dev-seed/seed-invoice.cs` qo'shiladi (faqat test bazasi uchun).

## 11. SPEC va hujjat o'zgarishlari (shu PR'da)

- SPEC "Billing" (11-qadam qarorlari yonida): ilova orqali to'lov qoidalari (§1), "to'landi belgisi" ro'yxatiga yangi usullar. "Oshpaz billingni faqat platforma boti xabarlaridan oladi" o'zgarmaydi.
- SPEC "Ma'lumotlar modeli": `invoice_payment_orders` qatori; "Background job'lar": `wlcm-reconcile`; "Landing page": to'lov ilovalari bloki va `PUBLIC_PAYMENT_APPS` qoidasi.
- SPEC "Qurish tartibi": yangi **19c. Obunani ilova orqali to'lash (WLCM)** (20-qadam o'zgarmaydi). "Qabul mezonlari"ga yangi "Obunani ilova orqali to'lash" bo'limi (§10 ro'yxati).
- `CLAUDE.md` Commands va Gotchas: `WLCM_*` va `LANDING_PAYMENT_APPS` kalitlari, `wlcm-reconcile`, "WLCM chaqiruvi tranzaksiya ichida emas", `/pay` anonim, `InvoicePaymentMethod` va `PaymentMethod` farqi.
- `docs/HANDOFF.md`, `docs/deploy/DEPLOY.md` (prod kalitlari, IP whitelist, provider'larni qo'shish tartibi, qaytish qoidasi), `docs/DEPLOY-TEST.md` (sandbox).

## 12. Bu qadamda yo'q

- Kartani bog'lash va avtomatik yechish (WLCM web view hujjati kelgach, alohida qadam).
- Mini App'da billing ekrani (B yo'li). Keyin backend o'zgarmasdan qo'shiladi, o'sha `/pay` havolasini ishlatadi.
- Qisman to'lov, ortiqcha to'lov, Preppa'dan avtomatik pul qaytarish (owner WLCM kabinetidan qaytaradi).
- Fiskal chek (`Fiscalization` paketda eksperimental).
- Mijozning oshpazga Click/Payme to'lovi (20-qadam).
- Monitoring sahifasiga yangi WLCM bloki (job holati Hangfire ro'yxatida ko'rinadi).

## 13. Ochiq savollar (sandbox'da aniqlanadi, kodni bloklamaydi)

1. **Bir buyurtma, turli ilovalar.** Bitta buyurtmaga turli ilova havolasini olib bo'ladimi? Bo'lmasa: ilova bo'yicha alohida buyurtma va "bitta jonli" qoidasi (boshqa ilovani bosganda oldingisi bekor qilinadi).
2. **Sandbox to'lovi.** Uni oxiriga qanday yetkaziladi (test karta yoki "simulate" tugmasi)?
3. **Komissiya.** Status `amount`ga ilova foizi (`UsePercent`/`Percent`) qo'shiladimi, komissiyani kim to'laydi?
   - Qo'shilsa, har to'lov "summa mos emas" yo'liga tushadi (xavfsiz, lekin ishlamaydi). Unda solishtirish `amount` emas, buyurtma summasi bo'yicha bo'ladi; qaysi maydon ekanini sandbox ko'rsatadi.
   - Aniq solishtirish qoladi: tiyin/so'm xatosi noto'g'ri `paid` emas, `unapplied` bo'ladi.
4. **Gateway nomi.** `GetStatusAsync` `gateway` maydoni ilova nomini qaysi ko'rinishda beradi (`click` yoki `Click`)? Noma'lum qiymat bo'lsa, `method` = `last_provider`.
5. **Ikkinchi to'lov.** WLCM to'langan buyurtmaga ikkinchi to'lovni rad etadimi (§10 sandbox tekshiruvi)?
