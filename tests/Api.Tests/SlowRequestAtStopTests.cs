using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Preppa.Api.Telegram.Outbox;
using Preppa.Api.Tests.Seed;
using Preppa.Infrastructure.Persistence;
using Preppa.Tests.Shared;

namespace Preppa.Api.Tests;

/// <summary>
/// A deploy stops the API with SIGTERM and kills it ten seconds later (Docker). The web server waits for every open
/// request, so what else has to stop must not wait for the web server: at the kill, messages on their way to Telegram would
/// stay with the dead process for the whole <see cref="OutboxSender.Lease"/>.
/// </summary>
public sealed class SlowRequestAtStopTests(ApiPostgresFixture fixture)
{
    /// <summary>Less than Docker's ten seconds, more than the sender waits for its calls (four).</summary>
    private static readonly TimeSpan BeforeTheKill = TimeSpan.FromSeconds(8);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task MessagesOnTheirWay_AreGivenBack_WhileTheSlowRequestIsStillOpen()
    {
        var connectionString = await fixture.CreateDatabaseAsync("slowstop", Ct);
        SeededCook cook;
        await using (var seed = new ApiFactory(connectionString, new Dictionary<string, string?> { ["Database:ApplyMigrationsOnStartup"] = "true" }))
        {
            cook = await ApiSeed.SeedCookAsync(seed.Services);
            await using var scope = seed.Services.CreateAsyncScope();
            for (var i = 0; i < 3; i++)
            {
                scope.ServiceProvider.GetRequiredService<BotOutbox>().Send(cook.BotId, ApiSeed.NextTelegramId(), "Salom");
            }

            await scope.ServiceProvider.GetRequiredService<PreppaDbContext>().SaveChangesAsync(Ct);
        }

        var host = new ApiFactory(connectionString, botWorkers: true);
        for (var i = 0; i < 3; i++)
        {
            host.Telegram.Hold(cook.BotId, "sendMessage", _ => true);
        }

        host.UseKestrel(0);
        host.StartServer();
        await host.Telegram.WaitForAsync(call => call.Method == "sendMessage" && call.BotId == cook.BotId);
        Assert.True(await LeasedAsync(connectionString) > 0, "a message is on its way");

        using var phone = new TcpClient();
        await phone.ConnectAsync(host.ClientOptions.BaseAddress.Host, host.ClientOptions.BaseAddress.Port, Ct);
        using var hangUp = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var sending = SendSlowlyAsync(phone.GetStream(), hangUp.Token);
        await Task.Delay(500, Ct); // the request has begun

        var stopping = Task.Run(async () => await host.DisposeAsync(), Ct);
        using var atTheKill = new CancellationTokenSource(BeforeTheKill);
        while (await LeasedAsync(connectionString) > 0 && !atTheKill.IsCancellationRequested)
        {
            await Task.Delay(100, Ct);
        }

        var leased = await LeasedAsync(connectionString);
        var stoppedBefore = stopping.IsCompleted;
        await hangUp.CancelAsync();
        phone.Close();
        await sending;
        await stopping;
        Assert.False(stoppedBefore, "the slow request should have kept the web server");
        Assert.Equal(0, leased);
    }

    /// <summary>A photo over a slow line, in small: a body that comes just faster than the server's lower limit (240 bytes a second).</summary>
    private static async Task SendSlowlyAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        try
        {
            await stream.WriteAsync(
                Encoding.ASCII.GetBytes("POST /api/client-errors HTTP/1.1\r\nHost: api.preppa.test\r\nContent-Type: application/json\r\nContent-Length: 30000\r\n\r\n"),
                cancellationToken);
            while (true)
            {
                await stream.WriteAsync(Encoding.ASCII.GetBytes(new string(' ', 400)), cancellationToken);
                await Task.Delay(500, cancellationToken);
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException)
        {
            // The test is over, or the server has closed the connection.
        }
    }

    private static async Task<long> LeasedAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var count = new NpgsqlCommand(
            "SELECT count(*) FROM outbox_messages WHERE sent_at IS NULL AND failed_at IS NULL AND next_attempt_at > now() + interval '1 minute'", connection);
        return (long)(await count.ExecuteScalarAsync(Ct))!;
    }
}
