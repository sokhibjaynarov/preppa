using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Preppa.Infrastructure.Persistence;
using Preppa.Infrastructure.Persistence.Migrations;

namespace Preppa.Infrastructure.Tests.Migrations;

/// <summary>
/// The baseline (SPEC "Migratsiyalar"): the fifty migrations up to 2026-12-18 in one, under the
/// id of the last of them. A database that ran the fifty has nothing to do for it; a new one gets all of it.
/// </summary>
public sealed class BaselineTests(PostgresFixture fixture)
{
    /// <summary>What production and the test server have in <c>__EFMigrationsHistory</c> from before the baseline.</summary>
    private static readonly string[] OldHistory =
    [
        "20261203072413_InitialSchema", "20261203072616_CookDailyStatsView", "20261203083120_DataModelReviewFixes",
        "20261203100857_UserPhoneE164", "20261203115752_PhoneVerificationRequests", "20261203133947_BotProvisioning",
        "20261203143207_BotOutbox", "20261203144455_CookOnboarding", "20261203144949_BotSetupSteps",
        "20261203150026_HelpSupportContact", "20261203180107_MenuPerDay", "20261203181213_CookDefaultDelivery",
        "20261203183902_MenuPostDelivery", "20261203185106_MenuPostTexts", "20261204043101_MenuPostEditsStopped",
        "20261204043307_MenuPostFailureTexts", "20261204050522_CustomerTexts", "20261204053729_OrderCreditAlert",
        "20261204060648_DeadlineClose", "20261204061646_DeadlineTexts", "20261204070348_OutboxAlertKey",
        "20261204110605_OwnerBot", "20261205065824_Addresses", "20261205085026_DeliveryFeeSetAt",
        "20261205095923_DebtLedger", "20261205110129_Refunds", "20261205113134_Billing", "20261205125020_ReportIndexes",
        "20261205135146_CourierDelivery", "20261205175510_AdminPanel", "20261205193524_AddressDetailTexts",
        "20261205205642_CustomerDebtReminderOptOut", "20261206110443_RussianCountTexts", "20261206172805_BotLanguage",
        "20261207101440_CookChatAccess", "20261207112827_CardReceipts", "20261207115842_Sets", "20261207115855_SetTexts",
        "20261208071028_RemoveCredit", "20261208165800_ReceiptStoreAlert", "20261208174019_English",
        "20261209111626_OtherOpenDaysText", "20261209162859_DeliveryTermsAndPickup", "20261210145847_OwnerlessCook",
        "20261210170949_CookHandover", "20261210183631_ReleaseCookOwner", "20261212162116_ServerAlerts",
        "20261216070453_BackupOffsiteAlert", "20261216093424_BonusItems", "20261218060408_WlcmInvoicePayments",
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The id is spelled out here, not read from the class: with another one production, which has this one in its history,
    /// would run the baseline over its own tables. EF takes the id from the attribute, not from the class or file name.
    /// </summary>
    [Fact]
    public void Id_IsTheLastOneProductionRan_AndTheFirstOfAll()
    {
        const string id = "20261218060408_WlcmInvoicePayments";

        Assert.Equal(id, typeof(Baseline).GetCustomAttribute<MigrationAttribute>()?.Id);
        Assert.Equal(id, Baseline.Id);
        using var db = fixture.CreateContext(cookId: null);
        Assert.Equal(id, db.Database.GetMigrations().First());
    }

    /// <summary>Production and the test server: the old history with the baseline's id at its end, and the schema the fifty left.</summary>
    [Fact]
    public async Task ADatabaseOfTheOldMigrations_GetsOnlyTheLaterOnes_AndKeepsItsHistory()
    {
        await using var database = await MigrationDatabase.CreateAsync(fixture);
        await database.Services.ApplyMigrationsAsync(Ct, target: Baseline.Id);
        await database.ExecuteAsync(
            $"INSERT INTO \"__EFMigrationsHistory\" (migration_id, product_version) VALUES {string.Join(", ", OldHistory[..^1].Select(id => $"('{id}', '10.0.15')"))}");
        await database.ExecuteAsync("UPDATE message_templates SET text = 'Salom!' WHERE key = 'platform.welcome' AND lang = 'uz' AND cook_id IS NULL");
        Assert.Equal(OldHistory, await database.HistoryAsync());

        await database.Services.ApplyMigrationsAsync(Ct);

        using var db = fixture.CreateContext(cookId: null);
        var later = db.Database.GetMigrations().Where(id => string.CompareOrdinal(id, Baseline.Id) > 0);
        Assert.Equal(OldHistory.Concat(later), await database.HistoryAsync());
        Assert.Equal(["Salom!"], await database.ListAsync(
            "SELECT text FROM message_templates WHERE key = 'platform.welcome' AND lang = 'uz' AND cook_id IS NULL"));
    }

    [Fact]
    public void Down_IsRefused() => Assert.Throws<NotSupportedException>(() => new Baseline().DownOperations);

    /// <summary>
    /// A local or a forgotten database that ran only some of the fifty: the ones it still needs are not in this version, and
    /// the baseline is not for a database with tables. The error says what to do.
    /// </summary>
    [Fact]
    public async Task ADatabaseThatStoppedBetweenTheOldMigrations_IsRefused_AndNothingIsWritten()
    {
        await using var database = await MigrationDatabase.CreateAsync(fixture);
        await database.Services.ApplyMigrationsAsync(Ct, target: Baseline.Id);
        await database.ExecuteAsync($"""
            DELETE FROM "__EFMigrationsHistory";
            INSERT INTO "__EFMigrationsHistory" (migration_id, product_version) VALUES {string.Join(", ", OldHistory[..^1].Select(id => $"('{id}', '10.0.15')"))};
            """);
        var tables = await TablesAsync(database);

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => database.Services.ApplyMigrationsAsync(Ct));

        Assert.Contains("stops at 20261216093424_BonusItems", refused.Message, StringComparison.Ordinal);
        Assert.Contains("4b06e76", refused.Message, StringComparison.Ordinal); // the last commit with the fifty
        Assert.Contains("dotnet ef database drop --force --project src/Infrastructure", refused.Message, StringComparison.Ordinal);
        Assert.Equal(OldHistory[..^1], await database.HistoryAsync());
        Assert.Equal(tables, await TablesAsync(database));
    }

    /// <summary>Tables without a history (a backup restored without it, tables made by hand): nobody knows what they have had.</summary>
    [Theory]
    [InlineData("""DROP TABLE "__EFMigrationsHistory";""")]
    [InlineData("""DELETE FROM "__EFMigrationsHistory";""")]
    public async Task TablesWithoutAHistory_AreRefused_AndNothingIsWritten(string loseTheHistory)
    {
        await using var database = await MigrationDatabase.CreateAsync(fixture);
        await database.Services.ApplyMigrationsAsync(Ct, target: Baseline.Id);
        await database.ExecuteAsync(loseTheHistory);
        var tables = await TablesAsync(database);

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => database.Services.ApplyMigrationsAsync(Ct));

        Assert.Contains("has tables but no migration history", refused.Message, StringComparison.Ordinal);
        Assert.Contains("dotnet ef database drop --force --project src/Infrastructure", refused.Message, StringComparison.Ordinal);
        Assert.Equal(tables, await TablesAsync(database));
    }

    /// <summary>
    /// Still a new database: a start that failed before its first migration leaves the history table empty, and Hangfire
    /// keeps its tables in a schema of its own.
    /// </summary>
    [Fact]
    public async Task AnEmptyHistoryAndTablesOfAnotherSchema_AreStillANewDatabase()
    {
        await using var database = await MigrationDatabase.CreateAsync(fixture);
        await database.ExecuteAsync("""
            CREATE TABLE "__EFMigrationsHistory" (migration_id character varying(150) PRIMARY KEY, product_version character varying(32) NOT NULL);
            CREATE SCHEMA hangfire;
            CREATE TABLE hangfire.job (id bigint PRIMARY KEY);
            """);

        await database.Services.ApplyMigrationsAsync(Ct);

        using var db = fixture.CreateContext(cookId: null);
        Assert.Equal(db.Database.GetMigrations(), await database.HistoryAsync());
    }

    /// <summary>After <c>dotnet ef database drop</c> the API's own start makes the database again, as it always did.</summary>
    [Fact]
    public async Task ADatabaseThatDoesNotExist_IsCreated()
    {
        await using var database = await MigrationDatabase.CreateAsync(fixture);
        await database.DropAsync();

        await database.Services.ApplyMigrationsAsync(Ct);

        using var db = fixture.CreateContext(cookId: null);
        Assert.Equal(db.Database.GetMigrations(), await database.HistoryAsync());
    }

    private static Task<List<string>> TablesAsync(MigrationDatabase database) =>
        database.ListAsync("SELECT tablename::text FROM pg_tables WHERE schemaname = 'public' ORDER BY tablename");
}
