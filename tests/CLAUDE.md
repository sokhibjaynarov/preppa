# Backend tests

`dotnet test` needs Docker: `Infrastructure.Tests` and `Api.Tests` start their own PostgreSQL. One test: the root `CLAUDE.md`. All of `Api.Tests` shares one database and one host (`ApiFactory`), so a test looks only at its own cook, its own bot and its own messages.

# The shared host

- API tests: Bot API calls go to `ApiFactory.Telegram` (`tests/Shared/FakeTelegramApi.cs`). Only the shared fixture host runs the bot workers (`botWorkers: true`): a second host on the shared database would set up another test's bot or send another test's outbox. Script answers per bot (`Enqueue(botId, …)`, `On(botId, …)`); for the shared platform bot pass a `match` on the call. Messages leave through the outbox, so wait with `Outbox.MessagesAsync`/`Outbox.DrainedAsync` before asserting on them. Seed owners only in tests that check owner alerts: every owner gets every new-cook alert.
- API tests: the shared host relaxes `BotRateLimits` (500 per bot, 50 per private chat a second); the real pace is tested in `BotGatewayTests`. Owners with a Telegram id get every test's owner alerts: admin API tests use `StatsSeed.SilentAdminAsync` (no Telegram id); owner-bot tests that need a Telegram owner remove it when done, and jobs that broadcast take an owner list for tests (`NightlyOwnerReportJob`, `WebhookHealthCheckJob` `RunOnceAsync(..., onlyOwnerTelegramIds)`). A command reply is picked by its text, never "the last message".
- API tests run no Hangfire (`Jobs:Enabled=false` in `ApiFactory`): they call `CloseDeadlinesJob.RunOnceAsync([cookId])` / `DeadlineRemindersJob.RunOnceAsync([cookId])` for their own cook only; a run over every cook would close or remind other tests' menus.
- Owner alerts go to every owner in the database, so a test that scripts failures on an owner's chat must match its own alert text, not just the chat. An outbox message with `FailureAlert` (the deadline summary) alerts the owners when it fails for good, once per event (`alert_key`, e.g. `summary:<menuId>`, unique per chat), however many of its parts fail.
- `FakeTelegramApi.FileContent` is a real 1200×900 JPEG: the bot's photo step copies it to R2 and sets the bot photo from there.
- Global settings keys (`trial_days`, `default_work_days`, `nightly_report_time`, `invoice_due_days`, `platform_payment_details`): any test class that reads or writes them (registration with a trial, nightly report, invoices, settings tests) must be `[Collection(BillingCollection.Name)]` and put them back, or it races the other classes. Removing an admin cascades `impersonation_sessions` and nulls `broadcasts.created_by`; `ModelConventionTests.EveryForeignKey_IsRestrict` lists those two as the only exceptions, so a new foreign key with another behavior must be added there on purpose.

# Tools

- A test of a worker or a sender that must be alone uses `IsolatedApi` (own database, no bot workers).
- Race tests in `Api.Tests` use `HeldTransaction`: another session's open transaction, `WaitUntilBlockingAsync(request)`, then `CommitAsync`, so the order of two writers is decided, not hoped for.
- `RefusedInserts.IntoAsync(services, table, when)` (`tests/Api.Tests/Seed`) makes the database refuse matching inserts, for tests that a failed write leaves nothing behind.
- `MigrationDatabase.CreateAsync(fixture)` (`tests/Infrastructure.Tests`) is an empty database of its own for a test of migrations.
- R2 dev bucket: `R2_*` keys in `deploy/.env` (all five, or none). `R2ImageStoreTests` reads them (or `R2__*` env) and is skipped without them

# Tests that walk everything

They fail for a new route, field or action until somebody decides about it: add the probe or the reason, never weaken the walk.

- Every `/api/cook/*` route needs a probe in `CookIsolationTests` (meta test fails otherwise), like `CustomerIsolationTests` for `/api/customer`. This includes the step 10 routes under `/api/cook/customers/{id}` (`/debt`, `/payments`).
- Anonymous endpoints: `AnonymousEndpointTests` (a limit per visitor address, or a reason). Answers that may be cached: `ApiCacheHeaderTests`. Malformed bodies: `MalformedRequestTests`.
- Audit actions: every host of `Api.Tests` writes through `NamedAuditActions`, which throws on an action that has no name in the admin panel (`audit.action.<action>` in `web/admin/src/i18n`).
- What each impersonation mode may write and see: `ImpersonationTests`, `ImpersonationReadOnlyTests`, `ImpersonationPrivacyTests`; the customer preview: `CustomerPreviewTests`. Admin: `PolicyTests`, `BillingAuthorizationTests`, `AdminPersonalAddressPrivacyTests`, `AdminEnumMappingTests`. Courier: `CourierIsolationTests`.
