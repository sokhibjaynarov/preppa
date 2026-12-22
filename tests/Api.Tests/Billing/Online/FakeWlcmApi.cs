using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Preppa.Api.Tests.Billing.Online;

/// <summary>
/// The WLCM partner API in memory (step 19c): orders with their status, payment links, cancel, webhooks. Every host's
/// WLCM <c>HttpClient</c> talks to its own instance, so the package's request signing, JSON and error mapping run for
/// real. Shared by every test of a host: tests tell their orders apart by external id (invoice ids are unique).
/// </summary>
public sealed class FakeWlcmApi : HttpMessageHandler
{
    public const string CheckoutBase = "https://checkout.wlcm.test";

    private readonly Lock _lock = new();
    private readonly List<RecordedRequest> _requests = [];
    private readonly Dictionary<long, FakeOrder> _orders = [];
    private readonly Dictionary<long, FakeWebhook> _webhooks = [];
    private readonly ConcurrentQueue<Scripted> _scripted = new();
    // Random starts: hosts share one database, and wlcm_order_id is unique there (one WLCM per environment).
    private long _nextOrderId = Random.Shared.NextInt64(1_000_000, 1_000_000_000_000);
    private long _nextWebhookId = Random.Shared.NextInt64(1_000, 1_000_000_000);

    public sealed record RecordedRequest(string Method, string Path, string Body);

    public sealed class FakeOrder
    {
        public required long OrderId { get; init; }

        public required string ExternalId { get; init; }

        /// <summary>Whole so'm.</summary>
        public required long Amount { get; init; }

        public string Status { get; set; } = "created";

        public int State { get; set; }

        public long? PaymentId { get; set; }

        public string? Gateway { get; set; }

        /// <summary>Overrides the status amount (whole so'm), e.g. a provider fee on top.</summary>
        public long? PaidAmount { get; set; }

        public bool IsPaid { get; set; }

        public bool IsCancelled { get; set; }

        /// <summary>Answer to the next cancel call.</summary>
        public bool CancelAnswer { get; set; } = true;
    }

    public sealed record FakeWebhook(long Id, string Url, string SecretKey);

    private sealed record Scripted(string PathPrefix, HttpStatusCode? Status, bool Drop, TimeSpan Delay, string? Body, HttpMethod? Method = null);

    public IReadOnlyList<RecordedRequest> Requests
    {
        get
        {
            lock (_lock)
            {
                return [.. _requests];
            }
        }
    }

    public FakeOrder? Order(long orderId)
    {
        lock (_lock)
        {
            return _orders.GetValueOrDefault(orderId);
        }
    }

    public IReadOnlyList<FakeOrder> OrdersWithExternalPrefix(string prefix)
    {
        lock (_lock)
        {
            return [.. _orders.Values.Where(order => order.ExternalId.StartsWith(prefix, StringComparison.Ordinal)).OrderBy(order => order.OrderId)];
        }
    }

    public IReadOnlyList<FakeWebhook> Webhooks
    {
        get
        {
            lock (_lock)
            {
                return [.. _webhooks.Values.OrderBy(webhook => webhook.Id)];
            }
        }
    }

    /// <summary>An order created at WLCM by someone else (another database or environment).</summary>
    public long AddOrder(string externalId, long amount)
    {
        lock (_lock)
        {
            var id = ++_nextOrderId;
            _orders[id] = new FakeOrder { OrderId = id, ExternalId = externalId, Amount = amount };
            return id;
        }
    }

    public FakeWebhook AddWebhook(string url, string secret)
    {
        lock (_lock)
        {
            var webhook = new FakeWebhook(++_nextWebhookId, url, secret);
            _webhooks[webhook.Id] = webhook;
            return webhook;
        }
    }

    /// <summary>Forgets every registered webhook (a test that counts them starts from none).</summary>
    public void ClearWebhooks()
    {
        lock (_lock)
        {
            _webhooks.Clear();
        }
    }

    /// <summary>The payer pays the order through <paramref name="gateway"/>.</summary>
    public void Pay(long orderId, string gateway, long paymentId, long? amount = null)
    {
        lock (_lock)
        {
            var order = _orders[orderId];
            order.Status = "paid";
            order.State = 2;
            order.IsPaid = true;
            order.Gateway = gateway;
            order.PaymentId = paymentId;
            order.PaidAmount = amount;
        }
    }

    /// <summary>WLCM cancels the order (expired, or cancelled in the dashboard); a paid one becomes refunded.</summary>
    public void CancelInWlcm(long orderId)
    {
        lock (_lock)
        {
            var order = _orders[orderId];
            order.Status = "cancelled";
            order.State = order.IsPaid ? -2 : -1;
            order.IsCancelled = true;
        }
    }

    /// <summary>WLCM stops knowing the order (404 for every call): another key or environment made it.</summary>
    public void Forget(long orderId)
    {
        lock (_lock)
        {
            _orders.Remove(orderId);
        }
    }

    public const string CreatePath = "/api/v1/integrations/orders";

    public const string LinkPath = "/api/v1/integrations/generate/link";

    public const string OrderPathPrefix = "/api/v1/integrations/orders/";

    public const string WebhooksPath = "/api/v1/partners/me/webhooks";

    /// <summary>The partner profile (<c>IWlcmPartner.GetMeAsync</c>).</summary>
    public const string PartnerPath = "/api/v1/partners/me";

    /// <summary>
    /// The next request to <paramref name="pathPrefix"/> gets <paramref name="status"/>. A path matches exactly; one ending
    /// in <c>/</c> matches every path under it (<see cref="OrderPathPrefix"/>: status and cancel of any order).
    /// </summary>
    public void FailNext(string pathPrefix, HttpStatusCode status, string? body = null) =>
        _scripted.Enqueue(new Scripted(pathPrefix, status, false, TimeSpan.Zero, body));

    /// <summary>Forgets scripted failures a previous test left unused (each WLCM test class calls it first).</summary>
    public void ClearScripted() => _scripted.Clear();

    /// <summary>
    /// The next matching request's connection drops after it was sent (a write becomes "outcome unknown"); with
    /// <paramref name="method"/> only a request of that method matches.
    /// </summary>
    public void DropNext(string pathPrefix, HttpMethod? method = null) =>
        _scripted.Enqueue(new Scripted(pathPrefix, null, true, TimeSpan.Zero, null, method));

    /// <summary>The next matching request is handled after <paramref name="delay"/>.</summary>
    public void DelayNext(string pathPrefix, TimeSpan delay) => _scripted.Enqueue(new Scripted(pathPrefix, null, false, delay, null));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(CancellationToken.None);
        lock (_lock)
        {
            _requests.Add(new RecordedRequest(request.Method.Method, path, body));
        }

        if (TakeScripted(request.Method, path) is { } scripted)
        {
            if (scripted.Delay > TimeSpan.Zero)
            {
                // The server keeps working when the client gives up: the order is created anyway.
                await Task.Delay(scripted.Delay, CancellationToken.None);
            }

            if (scripted.Drop)
            {
                _ = Handle(request.Method, path, body);
                throw new HttpRequestException("The connection was dropped (test).");
            }

            if (scripted.Status is { } status)
            {
                return Json(status, scripted.Body ?? $$"""{"error":"{{(status == HttpStatusCode.Conflict ? "conflict" : "test_error")}}"}""");
            }
        }

        return Handle(request.Method, path, body);
    }

    private Scripted? TakeScripted(HttpMethod method, string path)
    {
        // A tiny queue: re-enqueue what does not match (order among the rest is kept well enough for tests).
        var count = _scripted.Count;
        Scripted? found = null;
        for (var i = 0; i < count && _scripted.TryDequeue(out var item); i++)
        {
            if (found is null && (item.Method is null || item.Method == method) && Matches(path, item.PathPrefix))
            {
                found = item;
            }
            else
            {
                _scripted.Enqueue(item);
            }
        }

        return found;
    }

    private static bool Matches(string path, string pattern) =>
        path == pattern || (pattern.EndsWith('/') && path.StartsWith(pattern, StringComparison.Ordinal));

    private HttpResponseMessage Handle(HttpMethod method, string path, string body)
    {
        lock (_lock)
        {
            if (method == HttpMethod.Post && path == "/api/v1/integrations/orders")
            {
                var json = JsonNode.Parse(body)!;
                var externalId = json["external_id"]!.GetValue<string>();
                if (_orders.Values.Any(order => order.ExternalId == externalId))
                {
                    return Json(HttpStatusCode.Conflict, """{"error":"conflict"}""");
                }

                var id = ++_nextOrderId;
                var amount = json["amount"]!.GetValue<long>() / 100;
                _orders[id] = new FakeOrder { OrderId = id, ExternalId = externalId, Amount = amount };
                return Json(HttpStatusCode.OK, $$"""{"order_id":{{id}},"order_uuid":"{{Guid.NewGuid()}}","external_id":{{JsonSerializer.Serialize(externalId)}},"amount":{{amount * 100}},"status":"created"}""");
            }

            if (method == HttpMethod.Post && path == "/api/v1/integrations/generate/link")
            {
                var json = JsonNode.Parse(body)!;
                var id = json["order_id"]!.GetValue<long>();
                if (!_orders.TryGetValue(id, out var order))
                {
                    return Json(HttpStatusCode.NotFound, """{"error":"not_found"}""");
                }

                if (order.IsCancelled || order.IsPaid)
                {
                    return Json(HttpStatusCode.BadRequest, """{"error":"order_closed"}""");
                }

                var provider = json["payment_provider"]!.GetValue<string>();
                return Json(HttpStatusCode.OK, $$"""{"order_id":{{id}},"external_id":{{JsonSerializer.Serialize(order.ExternalId)}},"checkout_url":"{{CheckoutBase}}/{{provider}}/{{id}}"}""");
            }

            if (TryOrderAction(path, out var orderId, out var action) && _orders.TryGetValue(orderId, out var found))
            {
                if (method == HttpMethod.Get && action == "status")
                {
                    var amount = (found.PaidAmount ?? found.Amount).ToString(CultureInfo.InvariantCulture) + ".0";
                    var payment = found.PaymentId?.ToString(CultureInfo.InvariantCulture) ?? "null";
                    var gateway = found.Gateway is null ? "null" : JsonSerializer.Serialize(found.Gateway);
                    return Json(HttpStatusCode.OK, $$"""
                        {"order_id":{{found.OrderId}},"external_order_id":{{JsonSerializer.Serialize(found.ExternalId)}},"payment_id":{{payment}},
                         "amount":{{amount}},"status":"{{found.Status}}","state":{{found.State}},"gateway":{{gateway}},"transaction_id":null,
                         "is_paid":{{Bool(found.IsPaid)}},"is_pending":{{Bool(found.State is 0 or 1)}},"is_cancelled":{{Bool(found.IsCancelled)}},
                         "is_completed":{{Bool(found.IsPaid)}},"error_code":null,"error_message":null,"created_at":null,"updated_at":null,
                         "performed_at":null,"fiscal_url":null}
                        """);
                }

                if (method == HttpMethod.Post && action == "cancel")
                {
                    var canceled = found.CancelAnswer && !found.IsPaid;
                    if (canceled)
                    {
                        found.Status = "cancelled";
                        found.State = -1;
                        found.IsCancelled = true;
                    }

                    return Json(HttpStatusCode.OK, $$"""{"order_id":{{found.OrderId}},"canceled":{{Bool(canceled)}}}""");
                }
            }

            if (path == PartnerPath && method == HttpMethod.Get)
            {
                return Json(HttpStatusCode.OK, """{"id":1,"name":"Preppa test","is_active":true,"cancel_payment_enabled":false,"show_phone_number":false}""");
            }

            if (path == "/api/v1/partners/me/webhooks")
            {
                if (method == HttpMethod.Get)
                {
                    return Json(HttpStatusCode.OK, "[" + string.Join(",", _webhooks.Values.Select(WebhookJson)) + "]");
                }

                if (method == HttpMethod.Post)
                {
                    var json = JsonNode.Parse(body)!;
                    var webhook = new FakeWebhook(++_nextWebhookId, json["url"]!.GetValue<string>(), json["secret_key"]!.GetValue<string>());
                    _webhooks[webhook.Id] = webhook;
                    return Json(HttpStatusCode.Created, WebhookJson(webhook));
                }
            }

            if (method == HttpMethod.Delete && path.StartsWith("/api/v1/partners/me/webhooks/", StringComparison.Ordinal)
                && long.TryParse(path["/api/v1/partners/me/webhooks/".Length..].TrimEnd('/'), out var webhookId))
            {
                return _webhooks.Remove(webhookId)
                    ? new HttpResponseMessage(HttpStatusCode.NoContent)
                    : Json(HttpStatusCode.NotFound, """{"error":"not_found"}""");
            }

            return Json(HttpStatusCode.NotFound, """{"error":"not_found"}""");
        }
    }

    private static string WebhookJson(FakeWebhook webhook) =>
        $$"""{"id":{{webhook.Id}},"url":{{JsonSerializer.Serialize(webhook.Url)}},"events":[],"is_active":true,"last_triggered_at":null,"last_status_code":null,"created_at":null}""";

    private static bool TryOrderAction(string path, out long orderId, out string action)
    {
        const string prefix = "/api/v1/integrations/orders/";
        orderId = 0;
        action = "";
        if (!path.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var parts = path[prefix.Length..].Trim('/').Split('/');
        if (parts.Length != 2 || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out orderId))
        {
            return false;
        }

        action = parts[1];
        return true;
    }

    private static string Bool(bool value) => value ? "true" : "false";

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}
