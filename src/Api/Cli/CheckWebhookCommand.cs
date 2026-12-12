using System.Globalization;
using Oshpazim.Api.Telegram;
using Oshpazim.Infrastructure.Telegram.Bots;
using Telegram.Bot;

namespace Oshpazim.Api.Cli;

/// <summary>
/// <c>check-webhook [--wait-seconds N]</c> (deploy, after <c>/health/ready</c>): the platform bot's <c>getWebhookInfo</c>
/// is asked every <see cref="PollInterval"/> for N seconds (default 30). It passes when the last answer has the URL this
/// API registers (<c>Telegram:WebhookBaseUrl</c> + <c>/tg/&lt;botId&gt;</c>) and Telegram reported no delivery error
/// since the check began; an error before that (the seconds the API was being replaced) does not count. Without a
/// webhook base URL there is nothing to check (exit 0). Prints only the URL's match, the pending count and Telegram's
/// error text: never the token.
/// </summary>
public static class CheckWebhookCommand
{
    public const string Name = "check-webhook";

    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    public static async Task<int> RunAsync(IServiceProvider services, string[] args, CancellationToken cancellationToken)
    {
        var wait = TimeSpan.FromSeconds(30);
        if (args is ["--wait-seconds", var seconds])
        {
            if (!int.TryParse(seconds, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed > 600)
            {
                Console.Error.WriteLine("usage: check-webhook [--wait-seconds 0-600]");
                return 2;
            }

            wait = TimeSpan.FromSeconds(parsed);
        }
        else if (args.Length > 0)
        {
            Console.Error.WriteLine("usage: check-webhook [--wait-seconds 0-600]");
            return 2;
        }

        var platform = services.GetRequiredService<PlatformBot>();
        if (services.GetRequiredService<MiniAppLinks>().WebhookFor(platform.Id) is not { } expected)
        {
            Console.WriteLine("Telegram:WebhookBaseUrl is empty: no webhook to check");
            return 0;
        }

        var time = services.GetRequiredService<TimeProvider>();
        var gateway = services.GetRequiredService<BotGateway>();
        var since = time.GetUtcNow();
        var deadline = since + wait;
        string? problem;
        while (true)
        {
            var info = await gateway.CallAsync(
                platform.Target, null, "getWebhookInfo", (client, ct) => client.GetWebhookInfo(ct), cancellationToken);
            DateTimeOffset? errorAt = info.LastErrorDate is { } date ? new DateTimeOffset(date, TimeSpan.Zero) : null;
            problem = Problem(info.Url, errorAt, info.LastErrorMessage, expected, since);
            Console.WriteLine(
                $"webhook: url {(info.Url == expected ? "matches" : "differs")}, pending {info.PendingUpdateCount.ToString(CultureInfo.InvariantCulture)}"
                + (problem is null ? "" : $", {problem}"));
            if (problem is not null && problem.StartsWith("delivery error", StringComparison.Ordinal))
            {
                break; // a delivery error since the deploy: no later answer makes it right
            }

            if (time.GetUtcNow() + PollInterval > deadline)
            {
                break;
            }

            await Task.Delay(PollInterval, time, cancellationToken);
        }

        Console.WriteLine(problem is null ? "webhook ok" : "webhook check failed");
        return problem is null ? 0 : 1;
    }

    /// <summary>Why the webhook is not healthy, or null. Telegram's error time has whole seconds: one second of slack.</summary>
    public static string? Problem(string? url, DateTimeOffset? lastErrorAt, string? lastErrorMessage, string expected, DateTimeOffset since)
    {
        if (!string.Equals(url, expected, StringComparison.Ordinal))
        {
            return "url is not this API's";
        }

        if (lastErrorAt is { } errorAt && errorAt > since.AddSeconds(-1))
        {
            return $"delivery error since the check began: {lastErrorMessage ?? "?"}";
        }

        return null;
    }
}
