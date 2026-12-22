using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Preppa.Infrastructure.Persistence;

namespace Preppa.Api.Tests;

/// <summary>
/// Another session's transaction, held open after its writes: a request that needs one of its rows waits for it, so a
/// test decides the order of two parallel writers instead of hoping for it. Disposing rolls back what was not committed.
/// </summary>
internal sealed class HeldTransaction : IAsyncDisposable
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);

    private readonly IServiceProvider _services;
    private readonly AsyncServiceScope _scope;
    private readonly IDbContextTransaction _transaction;
    private readonly int _pid;

    private HeldTransaction(IServiceProvider services, AsyncServiceScope scope, IDbContextTransaction transaction, int pid)
    {
        _services = services;
        _scope = scope;
        _transaction = transaction;
        _pid = pid;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Saves what <paramref name="write"/> changes (platform context, no tenant) and keeps the transaction open.</summary>
    public static async Task<HeldTransaction> BeginAsync(IServiceProvider services, Func<PreppaDbContext, Task> write)
    {
        var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        var transaction = await db.Database.BeginTransactionAsync(Ct);
        var pid = await db.Database.SqlQuery<int>($"SELECT pg_backend_pid() AS \"Value\"").SingleAsync(Ct);
        await write(db);
        await db.SaveChangesAsync(Ct);
        return new HeldTransaction(services, scope, transaction, pid);
    }

    /// <summary>Returns once a session waits for this transaction; fails when <paramref name="request"/> answers first.</summary>
    public async Task WaitUntilBlockingAsync(Task<HttpResponseMessage> request)
    {
        await using var scope = _services.CreateAsyncScope();
        var probe = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < WaitLimit)
        {
            if (request.IsCompleted)
            {
                using var response = await request;
                Assert.Fail($"The request did not wait: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
            }

            if (await probe.Database.SqlQuery<long>(
                $"SELECT count(*) AS \"Value\" FROM pg_stat_activity WHERE {_pid} = ANY(pg_blocking_pids(pid))").SingleAsync(Ct) > 0)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20), Ct);
        }

        Assert.Fail($"No request waited within {WaitLimit.TotalSeconds} s.");
    }

    /// <summary>
    /// Returns once every one of <paramref name="requests"/> waits, for this transaction or for one that waits for it: the
    /// first of them stands still in the middle of its work, and the others have come to it.
    /// </summary>
    public async Task WaitUntilAllWaitAsync(params IReadOnlyCollection<Task> requests)
    {
        await using var scope = _services.CreateAsyncScope();
        var probe = scope.ServiceProvider.GetRequiredService<PreppaDbContext>();
        var waited = Stopwatch.StartNew();
        long waiting = 0;
        while (waited.Elapsed < WaitLimit)
        {
            Assert.DoesNotContain(requests, request => request.IsCompleted);
            waiting = await probe.Database.SqlQuery<long>(
                $"""
                WITH RECURSIVE waiting AS (
                    SELECT pid FROM pg_stat_activity WHERE {_pid} = ANY(pg_blocking_pids(pid))
                    UNION
                    SELECT other.pid FROM pg_stat_activity other JOIN waiting ON waiting.pid = ANY(pg_blocking_pids(other.pid)))
                SELECT count(*) AS "Value" FROM waiting
                """).SingleAsync(Ct);
            if (waiting >= requests.Count)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20), Ct);
        }

        Assert.Fail($"{waiting} of {requests.Count} requests waited within {WaitLimit.TotalSeconds} s.");
    }

    public Task CommitAsync() => _transaction.CommitAsync(Ct);

    public async ValueTask DisposeAsync()
    {
        await _transaction.DisposeAsync();
        await _scope.DisposeAsync();
    }
}
