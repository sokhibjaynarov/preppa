namespace Preppa.Api.ClientErrors;

/// <summary>What the apps send (<c>web/*/src/errors/report.ts</c>); more fields are ignored.</summary>
public sealed record ClientErrorRequest(string? App, string? Kind, string? Message, string? Stack, string? Route)
{
    /// <summary>The cleaned report, or null when the app, the kind or the message is missing or unknown.</summary>
    public ClientErrorReport? ToReport() =>
        App is "miniapp" or "courier" or "admin"
        && Kind is "render" or "chunk" or "error" or "unhandledrejection"
        && Message is not null
            ? new ClientErrorReport(
                App,
                Kind,
                ClientErrorScrubber.Clean(Message, 300),
                Clean(Stack, 4000),
                Clean(Route, 100))
            : null;

    private static string? Clean(string? text, int maxLength) =>
        text is not null && ClientErrorScrubber.Clean(text, maxLength) is { Length: > 0 } clean ? clean : null;
}

/// <summary>An error in somebody's browser, cleaned (<see cref="ClientErrorScrubber"/>): all that is kept of the request.</summary>
public sealed record ClientErrorReport(string App, string Kind, string Message, string? Stack, string? Route)
{
    /// <summary>A screen did not open: an error in the log, and a message to the owners.</summary>
    public bool IsBrokenScreen => Kind is "render" or "chunk";
}
