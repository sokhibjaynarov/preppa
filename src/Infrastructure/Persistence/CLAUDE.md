# Database and migrations

Read `src/CLAUDE.md` first. That a migration must work under the previous release too, and in two deploys drops or renames, is in the root `CLAUDE.md` ("Conventions").

# Commands

- EF Core tools, first time: `dotnet tool restore` (dotnet-ef pinned in `dotnet-tools.json`)
- New migration: `dotnet ef migrations add <Name> --project src/Infrastructure --output-dir Persistence/Migrations`. The fifty migrations up to 2026-12-18 are joined into one, `20261218060408_Baseline.cs`. Its id is the last one's, `20261218060408_WlcmInvoicePayments`: production and the test server have it in their history, so it never runs there. Never edit that id, the baseline or any `__EFMigrationsHistory`. The old ones are in git up to `4b06e76`
- Apply migrations to the local database: `dotnet ef database update --project src/Infrastructure` (the API also applies them on startup when `Database:ApplyMigrationsOnStartup` is true: Development and docker-compose)
- Reset the local database (deletes all local data; use it when old rows break a migration, or when the API refuses a database older than the baseline: "The migration history of this database stops at …". `dotnet ef database update` on such a database fails with `relation "alert_throttles" already exists` and changes nothing. To keep its data, first run `dotnet ef database update --project src/Infrastructure` from commit `4b06e76`): stop whatever uses it (`docker compose -f deploy/docker-compose.yml stop api`, or the running `dotnet run`), then `dotnet ef database drop --force --project src/Infrastructure` and `dotnet ef database update --project src/Infrastructure`. Both target `localhost:5433` with the dev credentials, or `ConnectionStrings__Postgres` if set. There is no seed data yet: the migrations recreate the full schema

# Gotchas

- Connections: PostgreSQL has `max_connections = 40` in production; API pool 16 (`Maximum Pool Size` in the compose connection string), Hangfire its own pool `Jobs:MaxPoolSize` (8), deploy commands 2 (`Cli.PoolSize`). The API's statements end after 60 s (`statement_timeout` in the compose connection string); `migrate` has no such limit but waits at most 3 s for a table and tries 20 times. A new consumer of connections must fit the budget (`CliTests.ConnectionBudget_StaysUnderPostgresMaxConnections`).
- `v_cook_daily_stats` is a materialized view over `orders` and `daily_menus`. Its SQL is near the end of `Up` in `20261218060408_Baseline.cs`. A migration that changes a column it reads must drop and recreate the view; the newest migration that does so then holds its SQL. Refresh it only with `CookDailyStatsView.RefreshAsync` (a time limit of its own).
- With `POSTGRES_APP_PASSWORD` the production API logs in as `preppa_app`, which reads and writes rows and nothing else: only a migration or `migrate` may create or alter database objects. `migrate` grants the rights on new tables and views by itself.
- EF Core drops the plain index of a foreign key as soon as another index starts with the same column, also when that one is partial and so useless for the list: name the plain one too (`HasIndex(x => x.CookId)` in `DishConfiguration`).
- Every foreign key is Restrict (`ModelConventions`, `ModelConventionTests.EveryForeignKey_IsRestrict`): a key with another behavior is added to that test's exceptions on purpose.
- Changing a shared bot text in a migration: "Texts and languages" in `src/Api/Telegram/CLAUDE.md`.
