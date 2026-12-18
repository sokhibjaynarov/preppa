# 19c: obunani ilova orqali to'lash (WLCM) — implementatsiya rejasi

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Oshpaz oylik hisob-fakturani platforma botidagi ilova tugmasi orqali WLCM'da to'laydi va hisob-faktura o'zi yopiladi. Landing to'lov ilovalarini ko'rsatadi (o'zgaruvchi bilan).

**Architecture:**
- Billing xabarlaridagi URL tugma `GET /pay/{ref}/{provider}`ni ochadi. U hisob-fakturaga bitta jonli WLCM buyurtmasini `invoice_payment_orders` jadvali orqali yaratadi va WLCM checkout'iga redirect qiladi.
- To'lovni `OnlinePayments.ApplyAsync` yozadi. Uni uch joy chaqiradi: WLCM webhook'i, `wlcm-reconcile` job (har 10 daqiqa) va `/pay`. Har safar holat `GetStatusAsync` bilan qayta tekshiriladi.
- WLCM chaqiruvlari hech qachon DB tranzaksiyasi ichida bo'lmaydi.

**Tech Stack:** .NET 10, ASP.NET Core minimal API, EF Core + PostgreSQL, Hangfire, `Wlcm.Client` / `Wlcm.Client.AspNetCore` `0.1.0-rc.1`, Telegram.Bot inline tugmalar, Astro (landing), xUnit v3 + Testcontainers, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-18-wlcm-invoice-payment-design.md` (keyingi o'rinlarda "dizayn §N").

## Global Constraints

- Branch `step-19c-wlcm-billing` (`origin/staging`dan), PR → `staging`. `master` va `staging`ga to'g'ridan-to'g'ri push yo'q. Merge faqat Sokhib "merge qil" desa.
- Commit oxirida `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Push oldidan yangi tarix maxfiy kalitlarga tekshiriladi.
- Pul butun so'm `long`, float yo'q.
- WLCM chaqiruvi (`IWlcmClient`) DB tranzaksiyasi ichida emas. Tranzaksiya ichida faqat DB va `BotOutbox`, keyin `afterCommit.Run()`.
- Billing yozuvchisi avval cook qatorini `FOR UPDATE` qulflaydi, keyin hisob-faktura `pending`dan compare-and-set bilan o'tadi.
- Migratsiya orqaga mos: yangi jadval, check kengayadi, yangi shablonlar; mavjud ustun yoki matn o'zgarmaydi.
- Bot va owner matnlari `message_templates`da uz/ru/en, `DefaultTemplates`da bir xil. Inglizchada kirill yo'q va debt/credit/loan/owe/office so'zlari yo'q. "qarz", "nasiya", "ofis" yo'q.
- Kalitsiz (`Wlcm:ApiKey` bo'sh) yoki `Telegram:WebhookBaseUrl` bo'sh bo'lsa, xatti-harakat hozirgidek: tugma yo'q, `/pay` 404, webhook xaritalanmagan, job va bootstrapper hech narsa qilmaydi.
- Standart provider'lar: `click,payme`. Ruxsat etilganlar: `click`, `payme`, `uzum`, `alif`, `paylov`, `uzqr`.
- Hisob-faktura usuli alohida enum `InvoicePaymentMethod`. Mijoz to'lovlari (`PaymentMethod`, `ck_payments_method`) o'zgarmaydi.
- Log va xatolarda WLCM kalitlari, webhook kaliti va `ref` imzosi yozilmaydi. Faqat `invoice_id`, `wlcm_order_id`, provider, xato turi yoziladi.
- Testlar: billing global sozlamalariga tegadigan klasslar `[Collection(BillingCollection.Name)]`. Job'lar faqat o'z oshpazi bilan ishlatiladi (`onlyCookIds`). Owner ogohlantirishi oshpaz nomi bo'yicha tanlanadi.

## Review Focus

1. Oshpaz bitta tugmani tez-tez bosadi yoki ikki ilovani birin-ketin bosadi. Kutilgan: WLCM'da bitta buyurtma, ikkala havola o'sha `order_id`. Test: 5-vazifa `Pay_ParallelTaps_CreateOneOrder`, `Pay_SecondProvider_ReusesOrder`.
2. Owner hisob-fakturani qo'lda yopgan, oshpaz eski xabardagi tugmani bosadi. Kutilgan: "to'langan" sahifa, WLCM'ga chaqiruv yo'q. Ochiq buyurtmani reconcile bekor qiladi. Test: 5-vazifa `Pay_PaidInvoice_ShowsPaidPage_NoWlcmCall`, 7-vazifa `Reconcile_ClosedInvoice_CancelsOpenOrder`.
3. WLCM buyurtma yaratishga javob bermadi (timeout), oshpaz yana bosadi. Kutilgan: qator `creating`da qotib qolmaydi, ikkinchi bosish `-r1` bilan ishlaydi. Test: 5-vazifa `Pay_CreateOutcomeUnknown_NextTapRetriesWithNewExternalId`, `Pay_ClientAborts_RowDoesNotStayCreating`.
4. Webhook bir necha marta keladi yoki reconcile bilan bir vaqtda ishlaydi. Kutilgan: hisob-faktura bir marta `paid`, `bot.invoice_paid` bitta. Test: 4-vazifa `Apply_Twice_SecondIsDuplicate`, 6-vazifa `Webhook_Repeated_ChangesNothing`.
5. Hisob-faktura `past_due` oshpazniki, ilova orqali to'landi. Kutilgan: oshpaz `active` bo'ladi, audit `cook.status_auto` `system`. Test: 4-vazifa `Apply_PastDueCook_BecomesActive`.

---

### Task 1: Ma'lumotlar modeli, enum, shablonlar, admin nomlari

**Files:**
- Create: `src/Domain/Finance/InvoicePaymentMethod.cs`, `src/Domain/Finance/InvoicePaymentOrder.cs`
- Modify: `src/Domain/Finance/Invoice.cs` (`Method` → `InvoicePaymentMethod?`)
- Create: `src/Infrastructure/Persistence/Configurations/InvoicePaymentOrderConfiguration.cs`
- Modify: `src/Infrastructure/Persistence/PreppaDbContext.cs` (`DbSet<InvoicePaymentOrder> InvoicePaymentOrders`), `PreppaDbContext.Tenancy.cs` (tenant filtri, boshqa `ICookOwned` kabi)
- Create: migratsiya `WlcmInvoicePayments` (`dotnet ef migrations add WlcmInvoicePayments --project src/Infrastructure --output-dir Persistence/Migrations`) + shablon `InsertData` / `Down` `DELETE`
- Modify: `src/Domain/Platform/DefaultTemplates.cs`
- Modify: `src/Api/Admin/InvoiceEndpoints.cs` (`MarkInvoicePaidRequest(InvoicePaymentMethod? Method)`, ro'yxat DTO `InvoicePaymentMethod? Method`), `src/Api/Billing/InvoiceActions.cs` (imzo turi), `tests/Api.Tests/Billing/BillingSeed.cs`
- Modify: `web/admin/src/api/types.ts` (`INVOICE_METHODS = ['cash','card','click','payme','uzum','alif','paylov','uzqr']`, `InvoiceMethod` turi; `PAYMENT_METHODS` qo'lda tanlash uchun qoladi), `InvoiceListItem.method: InvoiceMethod | null`, i18n `web/admin/src/i18n/{uz,ru,en}.ts`
- Test: `tests/Infrastructure.Tests/Persistence/InvoicePaymentOrderSchemaTests.cs` (yangi), mavjud `DefaultTemplatesTests`, `ModelConventionTests`, `AdminEnumMappingTests`, admin `labels.test.ts` / i18n testlari

**Interfaces:**
- Produces:
  - `enum InvoicePaymentMethod { Cash, Card, Click, Payme, Uzum, Alif, Paylov, Uzqr }`. DB va JSON nomlari: `cash` … `uzqr`. `Uzqr` atayin shu yozuvda, `uz_qr` emas.
  - `enum InvoicePaymentOrderStatus { Creating, Open, Paid, Unapplied, Cancelled, Failed, Unknown }`.
  - `sealed class InvoicePaymentOrder : ICookOwned { long Id; long CookId; long InvoiceId; int Attempt; string ExternalId; long? WlcmOrderId; long Amount; InvoicePaymentOrderStatus Status; InvoicePaymentMethod? LastProvider; InvoicePaymentMethod? Provider; long? PaymentId; DateTimeOffset CreatedAt; DateTimeOffset UpdatedAt; DateTimeOffset? PaidAt; }`.
  - Jadval `invoice_payment_orders`:
    - unique `external_id`;
    - unique `wlcm_order_id` (null'dan tashqari);
    - partial unique `ux_invoice_payment_orders_live` `(invoice_id) WHERE status IN ('creating','open')`;
    - FK `cook_id`, `invoice_id` Restrict.
- Shablonlar (aniq matn; `{…}` uchala tilda bir xil):

| key | uz | ru | en |
|---|---|---|---|
| `bot.invoice.apps` | `\n\nYoki pastdagi ilovalardan biri orqali to'lang: to'lov o'zi qabul qilinadi.` | `\n\nИли оплатите через одно из приложений ниже: оплата зачтётся автоматически.` | `\n\nOr pay with one of the apps below: the payment is recorded automatically.` |
| `owner.wlcm_payment_unapplied` | `{cook}: {provider} orqali {amount} so'm keldi, lekin {period} hisob-fakturasiga yozilmadi: {reason}. Billing'da tekshiring; pul ortiqcha bo'lsa, WLCM kabinetidan qaytaring.` | `{cook}: через {provider} пришло {amount} сум, но оплата не зачтена в счёт за {period}: {reason}. Проверьте в разделе «Биллинг»; если оплата лишняя, верните её в кабинете WLCM.` | `{cook}: {amount} UZS arrived through {provider}, but it was not applied to the invoice for {period}: {reason}. Check Billing; if the payment is extra, refund it in the WLCM dashboard.` |
| `owner.wlcm_reason.invoice_paid` | `hisob-faktura {date} da allaqachon to'langan` | `счёт уже оплачен {date}` | `the invoice was already paid on {date}` |
| `owner.wlcm_reason.invoice_cancelled` | `hisob-faktura bekor qilingan` | `счёт отменён` | `the invoice is cancelled` |
| `owner.wlcm_reason.amount_mismatch` | `summa {expected} so'm bo'lishi kerak edi` | `сумма должна быть {expected} сум` | `the amount should be {expected} UZS` |
| `owner.wlcm_reason.second_payment` | `bu buyurtma allaqachon to'langan, bu ikkinchi to'lov` | `этот заказ уже оплачен, это второй платёж` | `this order was already paid; this is a second payment` |
| `owner.wlcm_refunded` | `{cook}: {period} hisob-fakturasi uchun {provider} orqali kelgan {amount} so'm WLCM'da qaytarildi. Hisob-faktura to'langan holicha qoldi; kerak bo'lsa, Billing'da tekshiring.` | `{cook}: оплата {amount} сум через {provider} за {period} возвращена в WLCM. Счёт остался оплаченным; при необходимости проверьте в разделе «Биллинг».` | `{cook}: the {amount} UZS payment through {provider} for {period} was refunded in WLCM. The invoice is still marked paid; check Billing if needed.` |
| `owner.wlcm_orphan` | `WLCM'da Preppa buyurtmasiga {amount} so'm to'lov keldi, lekin u bazada topilmadi (buyurtma {order}). WLCM kabinetida tekshiring.` | `В WLCM пришла оплата {amount} сум по заказу Preppa, но его нет в базе (заказ {order}). Проверьте в кабинете WLCM.` | `WLCM received a {amount} UZS payment for a Preppa order that is not in the database (order {order}). Check the WLCM dashboard.` |
| `owner.wlcm_unavailable` | `WLCM bilan ishlab bo'lmayapti: {problem}. Ilova orqali to'lovlar yozilmayapti; kalitlarni va server IP'sini tekshiring.` | `Не удаётся работать с WLCM: {problem}. Оплаты через приложения не зачитываются; проверьте ключи и IP сервера.` | `WLCM is not reachable: {problem}. App payments are not being recorded; check the keys and the server IP.` |

- Admin i18n (uz/ru/en):
  - `method.uzum` = Uzum, `method.alif` = Alif, `method.paylov` = Paylov, `method.uzqr` = UzQR (tarjima allow-list'iga qo'shiladi);
  - `audit.action.invoice.paid_online` = `To'landi (ilova orqali)` / `Оплачено (через приложение)` / `Paid (through an app)`.

- [ ] **Step 1: Failing testlarni yozish**

`InvoicePaymentOrderSchemaTests` (Testcontainers, migratsiyalangan baza):
```csharp
[Fact] public async Task InvoiceMethod_AcceptsAppNames_PaymentsMethodDoesNot()
// UPDATE invoices SET status='paid', paid_at=now(), method='uzum' → muvaffaqiyat;
// payments.method='uzum' bilan INSERT → PostgresException SqlState 23514, ConstraintName "ck_payments_method".
[Fact] public async Task LiveOrder_OnePerInvoice()
// shu invoice_id uchun ikkinchi 'open' INSERT → 23505 "ux_invoice_payment_orders_live";
// 'cancelled' + 'open' va 'paid' + 'open' → ruxsat.
```

- [ ] **Step 2: Ishlatib, xato bilan tushishini ko'rish**

Run: `dotnet test --project tests/Infrastructure.Tests --filter "FullyQualifiedName~InvoicePaymentOrderSchemaTests"`
Expected: FAIL (jadval yoki tur yo'q, build xatosi).

- [ ] **Step 3: Enum, entity, konfiguratsiya, DbSet, tenant filtri, migratsiya va `DefaultTemplates`ni qo'shish**

- `ck_invoices_method` `ModelConventions` orqali yangi enum'dan qayta yaratiladi. Migratsiyada `ck_payments_method` o'zgarmasligi tekshiriladi.
- Shablonlar `BackupOffsiteAlert` usulida `InsertData` bilan, `Down` = `DELETE … WHERE cook_id IS NULL AND key IN (…)`.

- [ ] **Step 4: Admin API turi va admin web'ni yangilash**

- `InvoiceEndpoints` va `InvoiceActions.MarkPaidAsync(long id, InvoicePaymentMethod method, long actorUserId, CancellationToken)`.
- `MarkPaidDialog` `PAYMENT_METHODS` bilan qoladi. Ro'yxat va karta `method.${method}` yorlig'ini `INVOICE_METHODS` turidan oladi.

- [ ] **Step 5: Testlarni ishlatish**

Run:
- `dotnet test --project tests/Infrastructure.Tests --filter "FullyQualifiedName~InvoicePaymentOrderSchemaTests|FullyQualifiedName~ModelConvention"`
- `dotnet test --project tests/Domain.Tests --filter "FullyQualifiedName~DefaultTemplates|FullyQualifiedName~MessageTemplateWording"`
- `dotnet test --project tests/Api.Tests --filter "FullyQualifiedName~AdminEnumMapping|FullyQualifiedName~InvoiceEndpoints|FullyQualifiedName~GenerateInvoices"`
- `npm --prefix web/admin run test` va `npm --prefix web/admin run build`

Expected: PASS. Test nomlari boshqa loyihada bo'lsa, `--filter` o'sha loyihada ishlatiladi; exit 8 = filtr hech narsa topmadi.

- [ ] **Step 6: Commit** — `feat(billing): invoice payment orders table, invoice payment methods, WLCM templates`

---

### Task 2: Paket, sozlamalar, DI, soxta WLCM

**Files:**
- Modify: `Directory.Packages.props` (`Wlcm.Client` va `Wlcm.Client.AspNetCore` `0.1.0-rc.1`), `src/Api/Preppa.Api.csproj`
- Create: `src/Api/Billing/Online/WlcmBillingOptions.cs`, `OnlineProviders.cs`, `OnlineBilling.cs`, `OnlineBillingServiceCollectionExtensions.cs`
- Modify: `src/Api/Program.cs` (`builder.Services.AddOnlineBilling(builder.Configuration);`)
- Modify: `deploy/docker-compose.yml`, `deploy/prod/docker-compose.yml` (`Wlcm__Environment: ${WLCM_ENVIRONMENT:-}`, `Wlcm__ApiKey`, `Wlcm__ApiSecret`, `Wlcm__WebhookSecret`, `Wlcm__Providers`, `Wlcm__OrderPrefix`, hammasi `:-` bo'sh), `deploy/.env.example` (izoh bilan)
- Create: `tests/Api.Tests/Billing/Online/FakeWlcmApi.cs`
- Modify: `tests/Api.Tests/ApiFactory.cs`, `tests/Api.Tests/TestSettings.cs` (`WlcmWebhookSecret`)
- Test: `tests/Api.Tests/Billing/Online/OnlineBillingOptionsTests.cs`

**Interfaces:**
- Consumes: `InvoicePaymentMethod` (Task 1).
- Produces:
  - `sealed class WlcmBillingOptions { const string SectionName = "Wlcm"; string ApiKey; string ApiSecret; string WebhookSecret; string Providers = "click,payme"; string OrderPrefix = "preppa"; bool RegisterWebhook = true; }`. Paket ham shu `Wlcm` bo'limidan `Environment`, `ApiKey`, `ApiSecret`, `Timeout`, `BaseAddress`ni o'qiydi; ortiqcha kalitlarga e'tibor bermaydi.
  - `static class OnlineProviders`:
    - `bool TryParse(string value, out InvoicePaymentMethod method)`: faqat 6 ilova, kichik harf, `cash` va `card` emas;
    - `WlcmProvider ToWlcm(InvoicePaymentMethod method)`;
    - `string Label(InvoicePaymentMethod method)`: `Click`, `Payme`, `Uzum`, `Alif`, `Paylov`, `UzQR`;
    - `string Name(InvoicePaymentMethod method)`: `click` …;
    - `InvoicePaymentMethod? FromGateway(string? gateway)`: katta-kichik harfga qaramaydi, noma'lum → null.
  - `sealed class OnlineBilling` (singleton) `{ bool IsEnabled; IReadOnlyList<InvoicePaymentMethod> Providers; string OrderPrefix; string PayBaseUrl; }`:
    - `IsEnabled` = `ApiKey` bor va `Telegram:WebhookBaseUrl` bor;
    - `PayBaseUrl` = `WebhookBaseUrl.TrimEnd('/') + "/pay"`.
  - `AddOnlineBilling(IServiceCollection, IConfiguration)`:
    - har doim `OnlineBilling`ni ro'yxatga oladi;
    - `ApiKey` bo'lsa `services.AddWlcm(configuration.GetSection("Wlcm"))` (hedging handler yo'q);
    - validator start'da tekshiradi: `ApiKey`, `ApiSecret`, `WebhookSecret` hammasi yoki hech biri; `Providers` bo'sh emas va har biri `TryParse`dan o'tadi; `OrderPrefix` `^[a-z0-9]{1,16}$`. Xato matnida qiymat yo'q.
  - `FakeWlcmApi : HttpMessageHandler` (test). In-memory buyurtmalar va webhook'lar, thread-safe. Yo'llar:
    - `POST /api/v1/integrations/orders`: takror `external_id` → 409 `{"error":"conflict"}`;
    - `POST /api/v1/integrations/generate/link` → `checkout_url` = `https://checkout.wlcm.test/{provider}/{orderId}`;
    - `GET …/orders/{id}/status`, `POST …/orders/{id}/cancel`;
    - `GET|POST /api/v1/partners/me/webhooks`, `DELETE …/webhooks/{id}`.
  - Boshqaruv:
    - `Pay(long orderId, string gateway, long paymentId, long? amountSom = null)`, `CancelInWlcm(long orderId)`;
    - `FailNext(string pathPrefix, HttpStatusCode status)`, `DropNext(string pathPrefix)` (ulanish uziladi → paket `OutcomeUnknown`), `DelayNext(string pathPrefix, TimeSpan)`;
    - `IReadOnlyList<(string Method, string Path, string Body)> Requests`, `Orders`, `Webhooks`.
  - `ApiFactory`:
    - `public FakeWlcmApi Wlcm { get; } = new();`
    - sozlamalar `Wlcm:ApiKey=test-key`, `Wlcm:ApiSecret=test-secret`, `Wlcm:WebhookSecret=TestSettings.WlcmWebhookSecret`, `Wlcm:Providers=click,payme`, `Wlcm:OrderPrefix=test`, `Wlcm:RegisterWebhook=false` (override'lar ularni almashtira oladi);
    - `ConfigureTestServices`da `services.AddHttpClient("Wlcm").ConfigurePrimaryHttpMessageHandler(() => Wlcm)`. `"Wlcm"` — paketdagi `internal` nom; izoh yoziladi va `SharedHost_TalksToFakeWlcm` testi nom o'zgarsa yiqiladi.

- [ ] **Step 1: Failing testlar** (`OnlineBillingOptionsTests`, alohida host'lar `new ApiFactory(fixture.ConnectionString, overrides)`):
```csharp
[Fact] SharedHost_IsEnabled_WithClickAndPayme      // Providers == [Click, Payme], PayBaseUrl == "https://api.preppa.test/pay"
[Fact] SharedHost_TalksToFakeWlcm                   // IWlcmClient.Orders.CreateAsync(...) → Wlcm.Requests[^1].Path == "/api/v1/integrations/orders"
[Fact] NoKeys_IsDisabled_AndNoWlcmClient           // Wlcm:ApiKey="" … → IsEnabled false; GetService<IWlcmClient>() null
[Fact] NoWebhookBaseUrl_IsDisabled                  // Telegram:WebhookBaseUrl="" → IsEnabled false
[Fact] PartialKeys_FailStartup                      // ApiKey bor, WebhookSecret "" → CreateClient() OptionsValidationException, xabarda "Wlcm" bor, "test-key" yo'q
[Theory, InlineData("click,foo"), InlineData(""), InlineData("cash")] BadProviders_FailStartup
```
- [ ] **Step 2:** Run `dotnet test --project tests/Api.Tests --filter "FullyQualifiedName~OnlineBillingOptionsTests"` → FAIL (build xatosi).
- [ ] **Step 3: Paket, options, `OnlineProviders`, `OnlineBilling`, DI, compose, `.env.example`ni qo'shish**
- [ ] **Step 4: `FakeWlcmApi` va `ApiFactory` ulanishini qo'shish**
- [ ] **Step 5:** Run o'sha filtr + `dotnet build` (warnings = errors) → PASS. `CliTests.ConnectionBudget` ham o'tadi (yangi pool yo'q).
- [ ] **Step 6: Commit** — `feat(billing): WLCM client configuration (off without keys)`

---

### Task 3: Imzolangan havola va billing xabarlaridagi tugmalar

**Files:**
- Create: `src/Api/Billing/Online/InvoicePayRefs.cs`, `src/Api/Billing/Online/InvoicePayLinks.cs`
- Modify: `src/Api/Billing/BillingMessages.cs` (`TextAsync` `{card}`dan keyin `bot.invoice.apps`ni qo'shadi, faqat `OnlineBilling.IsEnabled`da)
- Modify: `src/Api/Telegram/Platform/PlatformAlerts.cs` (`SendKeyed(long telegramUserId, string text, string alertKey, OutboxFailureAlert? failureAlert = null, ReplyMarkup? markup = null)`)
- Modify: `src/Api/Billing/InvoiceGenerator.cs:191`, `src/Api/Billing/InvoiceActions.cs` (`RemindAsync`), `src/Api/Billing/TrialAndDueChecks.cs:130,144`: markup = `payLinks.Markup(invoice.Id)`
- Test: `tests/Api.Tests/Billing/Online/InvoicePayButtonsTests.cs`, `tests/Api.Tests/Billing/Online/InvoicePayRefsTests.cs`, mavjud billing testlarini yangilash (`GenerateInvoicesTests`, `TrialAndDueChecksTests`, `InvoiceEndpointsTests`: matnda endi `bot.invoice.apps` qatori bor)

**Interfaces:**
- Consumes: `OnlineBilling`, `OnlineProviders` (Task 2).
- Produces:
  - `sealed class InvoicePayRefs(IOptions<AuthOptions>)`:
    - `string Create(long invoiceId)` → `<id>_<16 hex>`, HKDF info `preppa/invoice-pay/v1`, `GroupRefs` bilan bir xil sxema;
    - `bool TryRead(string? value, out long invoiceId)` (`TryParse` emas: minimal API binding gotcha).
  - `sealed class InvoicePayLinks(OnlineBilling, InvoicePayRefs)`:
    - `string Url(long invoiceId, InvoicePaymentMethod provider)` → `{PayBaseUrl}/{ref}/{name}`;
    - `InlineKeyboardMarkup? Markup(long invoiceId)`: o'chiq bo'lsa null; qatorda 2 tadan `InlineKeyboardButton.WithUrl(OnlineProviders.Label(p), Url(id, p))`.

- [ ] **Step 1: Failing testlar**
```csharp
// InvoicePayRefsTests (unit, DI'siz AuthOptions bilan)
[Fact] Create_ThenTryRead_RoundTrips
[Theory] TryRead_RejectsTampered  // "42_<sig of 43>", "42_", "0_…", "abc_…", 41 belgi, katta harfli hex
// InvoicePayButtonsTests [Collection(BillingCollection.Name)]
[Fact] Issued_HasAppButtonsAndAppsLine        // GenerateInvoicesJob.RunOnceAsync(onlyCookIds) → outbox xabari: matn "pastdagi ilovalardan" ni o'z ichiga oladi;
                                              // markup URL'lari == [".../pay/{ref}/click", ".../pay/{ref}/payme"], tugma matnlari ["Click","Payme"]
[Fact] Reminder_Overdue_PastDue_HaveAppButtons  // RemindAsync, TrialAndDueChecks.RunOnceAsync → 3 xabarning har biri 2 tugmali
[Fact] Paid_HasNoButtons
[Fact] Disabled_NoButtonsNoAppsLine           // alohida host Wlcm:ApiKey="" → xuddi o'sha 4 xabar: markup null, matnda apps qatori yo'q
```
Outbox xabarlarining markup'i `Outbox.MessagesAsync` orqali o'qiladi (u reply markup JSON'ini beradi; bermasa, yordamchi kengaytiriladi).
- [ ] **Step 2:** Run `dotnet test --project tests/Api.Tests --filter "FullyQualifiedName~InvoicePay"` → FAIL.
- [ ] **Step 3: `InvoicePayRefs`, `InvoicePayLinks`, `SendKeyed` markup parametri, 4 joyda markup va `BillingMessages` apps qatorini qo'shish**
- [ ] **Step 4:** Run `dotnet test --project tests/Api.Tests --filter "FullyQualifiedName~InvoicePay|FullyQualifiedName~Billing"` → PASS (mavjud billing testlari yangilangan matn bilan).
- [ ] **Step 5: Commit** — `feat(billing): pay-with-app buttons in billing messages`

---

### Task 4: To'lovni yozish yadrosi (`OnlinePayments.ApplyAsync`)

**Files:**
- Modify: `src/Api/Billing/InvoiceActions.cs`:
  - `ApplyPaidAsync` yadrosi ajratiladi;
  - `RecoverAsync` va `Audit`ga actor parametri qo'shiladi;
  - `MarkPaidAsync` xatti-harakati o'zgarmaydi.
- Create: `src/Api/Billing/Online/OnlinePayments.cs`, `src/Api/Billing/Online/OnlinePaymentAlerts.cs`
- Test: `tests/Api.Tests/Billing/Online/OnlinePaymentsTests.cs`

**Interfaces:**
- Consumes: `InvoicePaymentOrder` (Task 1), `OnlineProviders` (Task 2).
- Produces:
  - `InvoiceActions.ApplyPaidAsync(Invoice invoice, InvoicePaymentMethod method, AuditActorType actor, long? actorUserId, string action, IReadOnlyDictionary<string, object?>? auditExtra, CancellationToken ct) → Task<CookStatus?>`. Chaqiruvchining tranzaksiyasida, cook qulfi chaqiruvchida. CAS bajarilmasa null. Bajarilsa: audit, `RecoverAsync(actor)`, `bot.invoice_paid`.
  - `enum OnlinePaymentOutcome { Paid, Duplicate, Unapplied, Cancelled, RefundAlerted, Ignored }`.
  - `OnlinePayments.ApplyAsync(long orderRowId, long? eventPaymentId, WlcmOrderInfo status, CancellationToken ct) → Task<OnlinePaymentOutcome>`. Tartib:
    1. Tranzaksiya; cook `FOR UPDATE`; qator `FOR UPDATE`; hisob-faktura o'qiladi.
    2. `paymentId = status.PaymentId ?? eventPaymentId`.
    3. To'lov sharti: `status.State == WlcmPaymentState.Success && !status.IsCancelled && status.Amount == UzsAmount.FromSom(row.Amount)`. Shart bajarilmasa va `State` bekor qilingan (`-1`/`-2`) bo'lsa → 7-band. Aks holda `Ignored`.
    4. `row.PaymentId == paymentId` → `Duplicate`.
    5. `row.PaymentId is null` va `row.Status is Open or Creating or Cancelled or Unknown or Failed` va hisob-faktura `Pending`:
       - `ApplyPaidAsync(invoice, method = FromGateway(status.Gateway) ?? row.LastProvider ?? Click, System, null, "invoice.paid_online", {wlcm_order_id, payment_id, provider})`;
       - qator `Paid`, `Provider`, `PaymentId`, `PaidAt` → `Paid`.
    6. Qolgan to'lovlar: qator `PaymentId` bo'sh bo'lsa → `Unapplied` + `PaymentId`. `OnlinePaymentAlerts.UnappliedAsync(...)` (`NotifyOwnersOnceAsync`, kalit `wlcm-unapplied:<paymentId>`, `{reason}` egasining tilida reason shablonidan) → `Unapplied`.
    7. Bekor qilish: qator `Paid` → `owner.wlcm_refunded` (kalit `wlcm-refunded:<wlcmOrderId>`) → `RefundAlerted`. Qator `Open`/`Creating` → `Cancelled` → `Cancelled`.
    8. `SaveChanges`, commit, `afterCommit.Run()`.
  - Summa solishtiruvi: `status.Amount` so'mda, `row.Amount` butun so'm.

- [ ] **Step 1: Failing testlar** (`[Collection(BillingCollection.Name)]`; qator va hisob-faktura seed qilinadi; `WlcmOrderInfo` testda yasaladi):
```csharp
[Fact] Apply_Success_MarksInvoicePaid      // invoice Paid, Method Click, PaidAt bor; row Paid; audit "invoice.paid_online" ActorType System;
                                           // trial cook → Active; oshpazga bot.invoice_paid (Outbox.MessagesAsync, "to'lovingiz qabul qilindi")
[Fact] Apply_PastDueCook_BecomesActive     // cook.status_auto ActorType System, reason "invoice_paid"
[Fact] Apply_Twice_SecondIsDuplicate       // 2-chaqiruv → Duplicate; bot.invoice_paid xabari 1 ta
[Fact] Apply_OtherPaymentId_IsUnapplied_AlertsOnce  // qator Paid qoladi; owner xabari "ikkinchi to'lov", 2-marta chaqirilsa yana yo'q
[Fact] Apply_AmountMismatch_StaysPending   // status.Amount = row.Amount+1 → invoice Pending, row Unapplied, owner xabarida "bo'lishi kerak edi"
[Fact] Apply_InvoiceAlreadyPaidByHand_IsUnapplied   // owner matnida to'langan sana (dd.MM.yyyy)
[Fact] Apply_InvoiceCancelled_IsUnapplied
[Fact] Apply_LatePaymentOnCancelledRow_NoIndexError // row Cancelled + boshqa jonli Open qator bor → Paid (invoice pending bo'lsa), exception yo'q
[Fact] Apply_PaidAndCancelledFlag_DoesNotPay        // IsPaid=true, IsCancelled=true, State=-2 → invoice Pending
[Fact] Apply_NotSuccessState_Ignored               // State=1 → Ignored, hech narsa o'zgarmaydi
[Fact] Apply_RefundAfterPaid_AlertsOwners          // row Paid, State=-2 → RefundAlerted, invoice Paid qoladi
[Fact] Apply_UnknownGateway_UsesLastProvider       // Gateway "weird", LastProvider Payme → Method Payme
```
- [ ] **Step 2:** Run `dotnet test --project tests/Api.Tests --filter "FullyQualifiedName~OnlinePaymentsTests"` → FAIL.
- [ ] **Step 3: `InvoiceActions` refaktori (actor parametri, `ApplyPaidAsync`), `OnlinePayments`, `OnlinePaymentAlerts`, DI**
- [ ] **Step 4:** Run filtr + `FullyQualifiedName~InvoiceEndpoints` (qo'lda "to'landi" o'zgarmagan) → PASS.
- [ ] **Step 5: Commit** — `feat(billing): apply verified WLCM payments to invoices`

---

### Task 5: `GET /pay/{ref}/{provider}`

**Files:**
- Create: `src/Api/Billing/Online/InvoicePaymentOrders.cs` (holat mashinasi), `src/Api/Billing/Online/PayEndpoints.cs`, `src/Api/Billing/Online/PayPages.cs` (HTML + uz/ru/en matnlar)
- Modify: `src/Api/Auth/RateLimits.cs` (`InvoicePay` siyosati: `ref` bo'yicha partition, daqiqasiga 20, `QueueLimit = 0`), `src/Api/Program.cs` (`app.MapInvoicePayEndpoints();`)
- Test: `tests/Api.Tests/Billing/Online/PayEndpointTests.cs`, `tests/Api.Tests/Billing/Online/PayPagesTests.cs`

**Interfaces:**
- Consumes: `InvoicePayRefs`, `OnlineBilling`, `OnlineProviders` (Task 2–3), `OnlinePayments.ApplyAsync` (Task 4), `IWlcmClient`.
- Produces:
  - `abstract record PayLinkResult`: `Redirect(Uri Url)`, `InvoicePaid`, `InvoiceCancelled`, `Wait`, `Unavailable`.
  - `InvoicePaymentOrders.LinkAsync(long invoiceId, InvoicePaymentMethod provider, CancellationToken requestAborted) → Task<PayLinkResult>` (dizayn §3, aniq qadamlar):
    - **Jonli qator:** `INSERT … SELECT … FROM invoices WHERE id=@id AND status='pending' ON CONFLICT DO NOTHING RETURNING id`. Insert va tranzaksiya EF'siz, bitta SQL; `cook_id`, `amount` hisob-fakturadan.
    - **Yaratish:** `IWlcmClient.Orders.CreateAsync(new CreateOrderRequest(externalId, UzsAmount.FromSom(amount), returnUrl, description), CancellationToken.None)`.
      - `externalId` = `{prefix}-inv-{id}` + (`attempt > 0` bo'lsa `-r{attempt}`).
      - `description` = `Preppa obunasi {BillingMessages.Period(invoice)}`.
      - `returnUrl` = `https://t.me/{await platformBot.GetUsernameAsync()}`.
    - **Natijalar:** 409 → qator `Unknown` va darhol `attempt+1`, ko'pi bilan 5 urinish. `OutcomeUnknown` yoki `OperationCanceledException` → `Unknown`, `Unavailable`. Boshqa xato → `Failed`, `Unavailable`.
    - **Yakunlash:** `UPDATE … SET wlcm_order_id=@o, status='open' WHERE id=@id AND status='creating'`. 0 qator bo'lsa `wlcm_order_id` alohida yoziladi va natija `Wait`.
    - **`creating` qator:** 2 daqiqadan yosh bo'lsa 5 × 1 s qayta o'qiladi, keyin `Wait`. Eskisi `Unknown` qilinadi va yangi urinish boshlanadi.
    - **Redirect oldidan:** hisob-faktura qayta o'qiladi, `last_provider` yoziladi, `GenerateLinkAsync(orderId, ToWlcm(provider), returnUrl, requestAborted)`.
    - **Havola xatosi:** `GetStatusAsync`. Bekor qilingan → qator `Cancelled`, `Unavailable`. To'langan → `ApplyAsync`, `InvoicePaid`. Boshqasi → `Unavailable`.
  - `PayEndpoints.MapInvoicePayEndpoints()`: `GET /pay/{ref}/{provider}`, `.AllowAnonymous()`, `.RequireRateLimiting(RateLimits.InvoicePay)`, `.ExcludeFromDescription()`.
    - Javob turlari: `Redirect` → 302; `InvoicePaid` / `InvoiceCancelled` / `Wait` → 200 HTML; `Unavailable` → 502 HTML; noto'g'ri `ref`, provider yoki o'chiq → 404 HTML; limit → 429 HTML.
    - Header'lar: `Cache-Control: no-store`, `Referrer-Policy: no-referrer`, `Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'`.
  - `PayPages.Render(PayPageKind kind, Language language) → string`. `PayPageKind { NotFound, Paid, Cancelled, Wait, Unavailable, TooMany }`. Matnlar `PayPageTexts.For(kind, language)` (uz/ru/en). Til: hisob-faktura oshpazi egasining `users.language`, noma'lum bo'lsa uz.

PayPages matnlari (sarlavha / matn):

| kind | uz | ru | en |
|---|---|---|---|
| NotFound | Havola ishlamaydi / Bu to'lov havolasi noto'g'ri yoki eskirgan. Botdagi oxirgi xabardan foydalaning. | Ссылка не работает / Эта ссылка на оплату неверна или устарела. Воспользуйтесь последним сообщением бота. | Link not working / This payment link is wrong or out of date. Use the latest message from the bot. |
| Paid | To'langan / Bu hisob-faktura to'langan. Rahmat! | Оплачено / Этот счёт оплачен. Спасибо! | Paid / This invoice is paid. Thank you! |
| Cancelled | Bekor qilingan / Bu hisob-faktura bekor qilingan, uni to'lash shart emas. | Отменён / Этот счёт отменён, оплачивать его не нужно. | Cancelled / This invoice is cancelled; there is nothing to pay. |
| Wait | Bir oz kuting / To'lov tayyorlanmoqda. Bir necha soniyadan keyin tugmani yana bosing. | Подождите / Оплата готовится. Нажмите кнопку ещё раз через несколько секунд. | One moment / The payment is being prepared. Tap the button again in a few seconds. |
| Unavailable | To'lov xizmati javob bermadi / Birozdan keyin urinib ko'ring yoki karta orqali to'lang. | Платёжный сервис не ответил / Попробуйте чуть позже или оплатите картой. | The payment service did not respond / Try again a little later or pay by card. |
| TooMany | Juda ko'p urinish / Bir daqiqadan keyin yana urinib ko'ring. | Слишком много попыток / Попробуйте через минуту. | Too many attempts / Try again in a minute. |

- [ ] **Step 1: Failing testlar** (`PayEndpointTests`, `[Collection(BillingCollection.Name)]`, anonim `HttpClient` `AllowAutoRedirect = false`):
```csharp
[Fact] Pay_FirstTap_CreatesOrder_RedirectsToCheckout   // 302, Location "https://checkout.wlcm.test/click/{orderId}"; Wlcm.Orders: 1 ta, external_id "test-inv-{id}", amount = invoice.Amount
[Fact] Pay_SecondProvider_ReusesOrder                  // keyin /payme → 302 ".../payme/{o'sha orderId}"; create so'rovlari 1 ta
[Fact] Pay_ParallelTaps_CreateOneOrder                 // DelayNext(create, 1s); 5 parallel so'rov → hammasi 302 yoki 200 Wait; create so'rovlari 1 ta
[Fact] Pay_Conflict_RetriesWithSuffixAtOnce            // FailNext(create, 409) → 302; external_id'lar ["test-inv-{id}", "test-inv-{id}-r1"]
[Fact] Pay_CreateOutcomeUnknown_NextTapRetriesWithNewExternalId // DropNext(create) → 502 HTML; 2-bosish → 302, "-r1"
[Fact] Pay_ClientAborts_RowDoesNotStayCreating        // DelayNext(create, 2s), so'rov 200 ms da bekor → 3 s dan keyin qator Open, wlcm_order_id bor
[Fact] Pay_PaidInvoice_ShowsPaidPage_NoWlcmCall        // 200, "To'langan"; Wlcm.Requests o'zgarmagan
[Fact] Pay_CancelledInvoice_ShowsCancelledPage
[Fact] Pay_OrderCancelledInWlcm_NextTapCreatesNew      // CancelInWlcm + FailNext(link, 400) → 502; qator Cancelled; keyingi bosish yangi order
[Fact] Pay_LinkFailsButOrderPaid_AppliesPayment         // Pay(order) + FailNext(link, 500) → 200 "To'langan", invoice Paid
[Fact] Pay_BadRefOrProvider_404                        // buzilgan imzo, /pay/{ref}/uzum (yoqilmagan), /pay/{ref}/cash
[Fact] Pay_Disabled_404                                // alohida host Wlcm:ApiKey=""
[Fact] Pay_RateLimit_429                               // alohida host (limit sozlamasi: Wlcm:PayPermitsPerMinute=2) → 3-so'rov 429
[Fact] Pay_PageInCooksLanguage                         // egasi Ru → 502 sahifada "Платёжный сервис"; header'lar no-store, no-referrer, CSP
// PayPagesTests (unit)
[Fact] EveryKind_HasTextInEveryLanguage_NoCyrillicInEnglish
```
Rate limit testi uchun `WlcmBillingOptions.PayPermitsPerMinute` (standart 20) qo'shiladi.
- [ ] **Step 2:** Run `dotnet test --project tests/Api.Tests --filter "FullyQualifiedName~PayEndpointTests|FullyQualifiedName~PayPagesTests"` → FAIL.
- [ ] **Step 3: `PayPages`, `InvoicePaymentOrders`, `PayEndpoints`, rate limit, xaritalashni qo'shish**
- [ ] **Step 4:** Run filtr → PASS. `HealthEndpointTests` va `UnhandledExceptionTests` ham o'tadi (anonim yo'l yangi).
- [ ] **Step 5: Commit** — `feat(billing): /pay redirect to WLCM checkout`

---

### Task 6: WLCM webhook

**Files:**
- Create: `src/Api/Billing/Online/WlcmPaymentHandler.cs`, `src/Api/Billing/Online/WlcmWebhookEndpoints.cs`
- Modify: `src/Api/Program.cs` (`app.MapWlcmWebhookEndpoint();`: faqat `OnlineBilling.IsEnabled`da xaritalanadi)
- Create: `tests/Api.Tests/Billing/Online/WlcmWebhookSigner.cs` (HMAC-SHA256 lowercase hex, `{order_id}:{payment_id}:{state}:{timestamp}`, `payment_id` null bo'lsa `None`)
- Test: `tests/Api.Tests/Billing/Online/WlcmWebhookTests.cs`

**Interfaces:**
- Consumes: `OnlinePayments.ApplyAsync`, `OnlinePaymentAlerts` (Task 4), `IWlcmClient`.
- Produces:
  - `const string WlcmWebhookEndpoints.Path = "/wlcm/webhook"`.
  - `WlcmPaymentHandler : IWlcmWebhookHandler` (scoped, o'z turi ostida ro'yxatda). `HandlePaymentAsync` (dizayn §4):
    - `State == Pending` → return;
    - `GetStatusAsync(e.OrderId, ct)` (xato → throw);
    - qator topilmasa: `status.ExternalOrderId?.StartsWith(prefix + "-")` va to'langan → `OnlinePaymentAlerts.OrphanAsync(status)` (kalit `wlcm-orphan:<orderId>:<paymentId>`); aks holda log;
    - topilsa: `ApplyAsync(row.Id, e.PaymentId, status, ct)`.
  - `HandleSubscriptionAsync` → faqat log (bu qadamda obuna yo'q).

- [ ] **Step 1: Failing testlar** (`[Collection(BillingCollection.Name)]`; `/pay` orqali buyurtma ochiladi, keyin `Wlcm.Pay(...)` va imzolangan POST):
```csharp
[Fact] Webhook_Paid_ClosesInvoice              // 200; invoice Paid, Method Click; bot.invoice_paid
[Fact] Webhook_Repeated_ChangesNothing          // 2-POST 200; bot.invoice_paid xabari 1 ta
[Fact] Webhook_BadSignature_401                 // invoice Pending; Wlcm.Requests'da status so'rovi yo'q
[Fact] Webhook_StatusNotPaid_KeepsPending       // webhook state=2, lekin fake status state=1 (Pay chaqirilmagan) → 200, Pending
[Fact] Webhook_SecondPaymentId_AlertsOwners      // 1-to'lov qo'llangan; Pay(order, payme, boshqa paymentId) + webhook → owner "ikkinchi to'lov"
[Fact] Webhook_StatusCallFails_500_NoChange      // FailNext(status, 500) → 500; invoice Pending
[Fact] Webhook_UnknownOrderOurPrefix_AlertsOwners // fake'da "test-inv-999999" buyurtma, bazada yo'q → owner "bazada topilmadi"
[Fact] Webhook_UnknownOrderOtherPrefix_Ignored   // "stg-inv-1" → 200, owner xabari yo'q
[Fact] Webhook_Pending_Ignored                   // state=1 → 200, status so'rovi yo'q
[Fact] Webhook_NotMappedWhenDisabled             // alohida host Wlcm:ApiKey="" → POST /wlcm/webhook 401 (fallback JWT) yoki 404, invoice'ga tegilmaydi
```
Owner xabarlari testlari owner seed qiladi va matnni oshpaz nomi bilan tanlaydi (CLAUDE.md qoidasi).
- [ ] **Step 2:** Run `dotnet test --project tests/Api.Tests --filter "FullyQualifiedName~WlcmWebhookTests"` → FAIL.
- [ ] **Step 3: Handler, endpoint va signer'ni qo'shish**
- [ ] **Step 4:** Run filtr → PASS.
- [ ] **Step 5: Commit** — `feat(billing): WLCM payment webhook`

---

### Task 7: `wlcm-reconcile` job

**Files:**
- Create: `src/Api/Billing/Online/WlcmReconcileJob.cs`
- Modify: `src/Api/Deadlines/Jobs.cs` (DI + `jobs.AddOrUpdate<Billing.Online.WlcmReconcileJob>(WlcmReconcileJob.Id, job => job.RunAsync(CancellationToken.None), WlcmReconcileJob.Cron, utc)`)
- Test: `tests/Api.Tests/Billing/Online/WlcmReconcileJobTests.cs`

**Interfaces:**
- Consumes: `OnlinePayments.ApplyAsync`, `IWlcmClient`, `AlertThrottles.TryTakeAsync`, `OwnerBot.OwnersAsync`.
- Produces:
  - `sealed class WlcmReconcileJob`: `const string Id = "wlcm-reconcile"`, `const string Cron = "*/10 * * * *"`, `ThrottleKey = "wlcm:unavailable"`, `AlertInterval = 6 h`, `StaleCreating = 2 min`.
  - `[AutomaticRetry(Attempts = 0)] [DisableConcurrentExecution(120)] RunAsync(ct)`: muammo bo'lsa `WlcmUnavailableException` tashlaydi.
  - `RunOnceAsync(IReadOnlyCollection<long>? onlyCookIds, IReadOnlyCollection<long>? onlyOwnerTelegramIds, CancellationToken ct) → Task<string?>`: muammo matni (xato turi va HTTP kodi, kalitsiz) yoki null. Har `open` qator uchun dizayn §5:
    - to'langan → `ApplyAsync`;
    - WLCM'da bekor qilingan → `Cancelled`;
    - hisob-faktura `pending` emas → `CancelAsync`: `false` bo'lsa holat qayta o'qiladi; bekor qilingandan keyin ham qayta o'qiladi va to'langan bo'lsa `ApplyAsync`.
    - Eski `creating` → `Unknown`.
    - `WlcmApiException`lar yig'iladi. Hech bir chaqiruv o'tmagan bo'lsa yoki 401/403 bo'lsa, "doimiy xato": throttle bilan `owner.wlcm_unavailable`.

- [ ] **Step 1: Failing testlar** (`[Collection(BillingCollection.Name)]`, `RunOnceAsync([cookId], [ownerTgId])`):
```csharp
[Fact] Reconcile_MissedWebhook_PaysInvoice          // /pay → Wlcm.Pay → job → invoice Paid
[Fact] Reconcile_ClosedInvoice_CancelsOpenOrder     // /pay, owner MarkPaid → job → Wlcm cancel so'rovi, qator Cancelled
[Fact] Reconcile_CancelReturnsFalse_KeepsOpen       // fake cancel {"canceled":false} → qator Open
[Fact] Reconcile_CancelledInWlcm_MarksCancelled
[Fact] Reconcile_StaleCreating_BecomesUnknown       // qator Creating, CreatedAt = now − 3 min
[Fact] Reconcile_Forbidden_ReturnsProblem_AlertsOnce // FailNext(status, 403) 2 marta → 1-run problem != null va owner "WLCM bilan ishlab bo'lmayapti"; 2-run xabar yo'q
[Fact] Reconcile_Disabled_DoesNothing               // alohida host → null, Wlcm.Requests bo'sh
```
- [ ] **Step 2:** Run `dotnet test --project tests/Api.Tests --filter "FullyQualifiedName~WlcmReconcileJobTests"` → FAIL.
- [ ] **Step 3: Job va ro'yxatga olishni qo'shish**
- [ ] **Step 4:** Run filtr + `FullyQualifiedName~Monitoring` (job ro'yxati) → PASS.
- [ ] **Step 5: Commit** — `feat(billing): reconcile open WLCM orders every 10 minutes`

---

### Task 8: Webhook'ni ro'yxatdan o'tkazish (bootstrapper)

**Files:**
- Create: `src/Api/Billing/Online/WlcmWebhookBootstrapper.cs` (`IHostedService`; `OnlineBilling.IsEnabled && RegisterWebhook && Jobs:RunServer` bo'lsa ishlaydi)
- Modify: `OnlineBillingServiceCollectionExtensions.cs`
- Test: `tests/Api.Tests/Billing/Online/WlcmWebhookBootstrapperTests.cs`

**Interfaces:**
- Produces:
  - `const string SettingKey = "wlcm_webhook"`, qiymat JSON `{"Id":…, "Url":…, "SecretHash":"<sha256 hex>"}`.
  - `public Task EnsureAsync(CancellationToken ct)` (test uni to'g'ridan-to'g'ri chaqiradi):
    - saqlangani joriy `(url, hash)` bilan teng va `ListAsync`da o'sha `id` bor → hech narsa;
    - aks holda saqlangan `id` bo'lsa `DeleteAsync(id)` (404'ga e'tibor berilmaydi), keyin `CreateAsync(url, secret)` va saqlash;
    - har qanday `WlcmApiException` → `LogWarning` (kalitsiz), exception tashqariga chiqmaydi.
  - URL = `{WebhookBaseUrl}/wlcm/webhook`.

- [ ] **Step 1: Failing testlar** (`[Collection(BillingCollection.Name)]`: `settings` global; har test boshida `wlcm_webhook`ni o'chiradi va oxirida tiklaydi):
```csharp
[Fact] Ensure_RegistersOnce                 // 2 marta EnsureAsync → Wlcm.Webhooks 1 ta, url "https://api.preppa.test/wlcm/webhook"
[Fact] Ensure_SecretChanged_ReplacesOwnOnly // fake'da begona webhook (boshqa url) bor; secret almashgan host → o'zimizniki o'chirildi va yaratildi, begona qoldi
[Fact] Ensure_WlcmFails_DoesNotThrow        // FailNext(webhooks, 500) → exception yo'q, setting yozilmagan
```
- [ ] **Step 2:** Run `dotnet test --project tests/Api.Tests --filter "FullyQualifiedName~WlcmWebhookBootstrapperTests"` → FAIL.
- [ ] **Step 3: Bootstrapper'ni qo'shish**
- [ ] **Step 4:** Run filtr → PASS.
- [ ] **Step 5: Commit** — `feat(billing): register the WLCM webhook on startup`

---

### Task 9: Landing — to'lov ilovalari

**Files:**
- Modify: `web/landing/src/lib/landing-config.ts` (`paymentApps: PaymentApp[]`, `PAYMENT_APPS = ['click','payme','uzum','alif','paylov'] as const`; noma'lum nom → `LandingConfigError`), `src/config.ts`, `src/env.d.ts`, `.env.example`
- Modify: `web/landing/src/components/Pricing.astro` (CTA ustida `<p class="pay">{t(lang,'payTitle')}</p><ul class="pay-apps">…<img src="/pay/{id}.svg" alt="{Label}" width height>…</ul>`, faqat `paymentApps.length > 0`), `src/components/Faq.astro` (savol faqat ro'yxat bo'lsa)
- Modify: `web/landing/src/i18n/{uz,ru,en}.ts`: `payTitle`, `faqPayQ`, `faqPayA` (`{apps}` bilan)
- Create: `web/landing/public/pay/{click,payme,uzum,alif,paylov}.svg` (rasmiy brend manbalaridan; topilmasa, Sokhibdan so'raladi va vazifa shu joyda to'xtaydi)
- Modify: `deploy/caddy/Dockerfile` (`ARG LANDING_PAYMENT_APPS=""` → `PUBLIC_PAYMENT_APPS`), `deploy/docker-compose.yml` (build arg), `.github/workflows/ci.yml` (`LANDING_PAYMENT_APPS=${{ vars.PROD_LANDING_PAYMENT_APPS }}`), `deploy/.env.example`
- Test: `web/landing/tests/unit/config.test.ts`, `web/landing/tests/build/payment-apps.test.ts` (yangi, `price.test.ts` usulida), `web/landing/tests/landing.spec.ts`

Matnlar:
- `payTitle`: `Obunani to'lash:` / `Оплата подписки:` / `Pay for the subscription with:`.
- `faqPayQ`: `Obunani qanday to'layman?` / `Как оплатить подписку?` / `How do I pay for the subscription?`.
- `faqPayA`: `Hisob-faktura har oy botga keladi. Uni {apps} ilovasi yoki karta orqali to'laysiz.` / `Счёт приходит в бот каждый месяц. Оплатить можно через {apps} или картой.` / `The invoice comes to the bot every month. Pay it with {apps} or by card.`
- `{apps}` ilova nomlari, vergul bilan: `Click, Payme`.

- [ ] **Step 1: Failing testlar**
  - unit: bo'sh → `[]`; `' click , payme '` → `['click','payme']`; `'click,foo'` → throws (xabarda `foo`); takror nom bitta bo'ladi.
  - build: o'zgaruvchi bilan HTML'da 3 tilda `alt="Click"` va FAQ savoli bor; o'zgaruvchisiz `/pay/` va `faqPayQ` matni yo'q.
  - Playwright: `PUBLIC_PAYMENT_APPS` bo'lsa logolar narx kartasida, 360 va 390 px'da gorizontal scroll yo'q; bo'lmasa blok yo'q.
- [ ] **Step 2:** Run `npm --prefix web/landing run test` → FAIL.
- [ ] **Step 3: Config, komponentlar, matnlar, logolar, Dockerfile, compose, CI'ni qo'shish**
- [ ] **Step 4:** Run `npm --prefix web/landing run build` va `npm --prefix web/landing run test` (env: `PUBLIC_PLATFORM_BOT_USERNAME=preppa_test_bot PUBLIC_SITE_URL=https://preppa.example`) → PASS. `bash deploy/smoke/landing.sh` CI'da.
- [ ] **Step 5: Commit** — `feat(landing): payment apps for the subscription (off unless PUBLIC_PAYMENT_APPS)`

---

### Task 10: SPEC, hujjatlar, to'liq tekshiruv, PR

**Files:**
- Modify: `docs/SPEC.md`:
  - "Billing" bo'limi: 11-qadam qarorlaridan keyin "19c-qadam qarorlari" (dizayn §1 qisqa);
  - `invoices` qatori: `method` qiymatlari;
  - jadvallar ro'yxatiga `invoice_payment_orders`;
  - Background job'lar: `wlcm-reconcile`;
  - "Landing page": to'lov ilovalari va `PUBLIC_PAYMENT_APPS`;
  - "Qurish tartibi": `19c.`;
  - "Qabul mezonlari": yangi "Obunani ilova orqali to'lash" bo'limi, dizayn §10 1–23 bandlari `- [ ]` bilan.
- Modify: `CLAUDE.md`:
  - Commands: `WLCM_*`, `LANDING_PAYMENT_APPS`, `wlcm-reconcile` job ro'yxatida;
  - Gotchas: WLCM chaqiruvi tranzaksiyada emas, `ApplyAsync` yagona yo'l, `/pay` va `/wlcm/webhook` anonim, `InvoicePaymentMethod` va `PaymentMethod` farqi, testlarda `ApiFactory.Wlcm`.
- Modify: `docs/HANDOFF.md`, `docs/deploy/DEPLOY.md` (prod kalitlari, IP whitelist, `WLCM_PROVIDERS` tartibi, qaytish qoidasi, `LANDING_PAYMENT_APPS`), `docs/DEPLOY-TEST.md` (sandbox kalitlari, `WLCM_ORDER_PREFIX=stg`)
- Commit: dizayn va reja fayllari (`docs/superpowers/specs/2026-12-18-wlcm-invoice-payment-design.md`, `docs/superpowers/plans/2026-12-18-step-19c-wlcm-billing.md`)

- [ ] **Step 1: SPEC va hujjatlarni yozish**
- [ ] **Step 2: To'liq tekshiruv**

Run (har birining chiqishi hisobotga yoziladi):
- `dotnet build`
- `dotnet test`
- `npm --prefix web/admin run lint`, `npm --prefix web/admin run test`, `npm --prefix web/admin run build`
- `npm --prefix web/landing run test`
- `npm --prefix web/miniapp run test` (o'zgarmagan, regressiya uchun)

Expected: 0 warning, 0 failed.
- [ ] **Step 3: Maxfiy kalit tekshiruvi** — `git diff origin/staging...HEAD` da token, R2 yoki WLCM kalitlari, `deploy/.env` yo'q.
- [ ] **Step 4: Commit, push, PR** — `git push -u origin step-19c-wlcm-billing`; `gh pr create --base staging`. PR matni: nima o'zgardi, testlar, sandbox tekshiruv ro'yxati (dizayn §10), ochiq savollar (§13). Oxirida `🤖 Generated with [Claude Code](https://claude.com/claude-code)`.
- [ ] **Step 5: CI** — `gh pr checks <n> --watch`, natija Sokhibga.
- [ ] **Step 6: Sandbox (Sokhib bilan, test server):**
  - Sokhib test server `deploy/.env`ga sandbox kalitlarini yozadi: `WLCM_*`, `WLCM_ORDER_PREFIX=stg`, `WLCM_WEBHOOK_SECRET` (`openssl rand -base64 32`).
  - PR merge qilinmaguncha test server `staging`ni deploy qiladi, ya'ni sandbox sinovi merge'dan keyin bo'ladi. Merge qarori Sokhibniki: CI yashil bo'lgach, sandbox uchun `staging`ga merge qilishni so'rayman.
  - Dizayn §10 sandbox ro'yxati bo'yicha tekshiriladi, natijalar va §13 javoblari `HANDOFF`ga yoziladi.
  - Kamchilik topilsa, yangi branch va PR.
  - Hammasi o'xshasa: Sokhib so'zi bilan `wlcm-client`da `v0.1.0` tag, Preppa `Wlcm.Client 0.1.0`ga o'tadi (alohida kichik PR).
