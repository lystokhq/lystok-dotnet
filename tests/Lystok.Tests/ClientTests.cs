using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Lystok.Tests;

/// <summary>Answers each request with the next scripted answer and records what came.</summary>
internal sealed class FakeApi : HttpMessageHandler
{
    public sealed record Call(string Method, string Url, Dictionary<string, string> Headers, string? Body);

    private readonly Queue<Func<CancellationToken, Task<HttpResponseMessage>>> _answers = new();

    public List<Call> Calls { get; } = [];

    public FakeApi Answer(int status, object? body = null, Dictionary<string, string>? headers = null)
    {
        _answers.Enqueue(_ =>
        {
            var res = new HttpResponseMessage((HttpStatusCode)status);
            if (body is not null)
                res.Content = new StringContent(body as string ?? JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            foreach (var (k, v) in headers ?? [])
                res.Headers.TryAddWithoutValidation(k, v);
            return Task.FromResult(res);
        });
        return this;
    }

    public FakeApi Fail(Exception error)
    {
        _answers.Enqueue(_ => Task.FromException<HttpResponseMessage>(error));
        return this;
    }

    public FakeApi Hang()
    {
        _answers.Enqueue(async ct =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException();
        });
        return this;
    }

    public LystokClient Client(int maxRetries = 2, TimeSpan? timeout = null) =>
        new(new HttpClient(this), "lk_live_test", new LystokClientOptions
        {
            BaseUrl = "https://api.test/",
            MaxRetries = maxRetries,
            Timeout = timeout ?? TimeSpan.FromSeconds(30),
        });

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = request.Headers.Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
            .ToDictionary(h => h.Key, h => string.Join(", ", h.Value));
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Calls.Add(new Call(request.Method.Method, request.RequestUri!.AbsoluteUri, headers, body));
        var answer = _answers.Count > 0 ? _answers.Dequeue() : _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") });
        return await answer(cancellationToken);
    }
}

public class ClientTests
{
    private static object ApiError(string code, string message = "x") => new { error = new { code, message, requestId = "req_1" } };

    private static SendEmailParams Email() => new() { From = "a@x.example", To = "b@x.example", Text = "t" };

    [Fact]
    public void NeedsAnApiKey()
    {
        var before = Environment.GetEnvironmentVariable("LYSTOK_API_KEY");
        try
        {
            Environment.SetEnvironmentVariable("LYSTOK_API_KEY", null);
            Assert.Throws<ArgumentException>(() => new LystokClient());
            Environment.SetEnvironmentVariable("LYSTOK_API_KEY", "lk_live_from_env");
            using var lystok = new LystokClient();
        }
        finally
        {
            Environment.SetEnvironmentVariable("LYSTOK_API_KEY", before);
        }
    }

    [Fact]
    public async Task Send()
    {
        var api = new FakeApi().Answer(200, new { id = "019ab3f2" });
        var created = await api.Client().Emails.SendAsync(new SendEmailParams
        {
            From = "Пекарня <orders@shop.example>",
            To = "olena@example.com",
            Subject = "Замовлення",
            Html = "<p>Hi</p>",
            Data = new Dictionary<string, object?> { ["firstName"] = "Olena", ["order"] = new { number = 1042 } },
        });
        Assert.Equal("019ab3f2", created.Id);
        var call = Assert.Single(api.Calls);
        Assert.Equal(("POST", "https://api.test/v1/emails"), (call.Method, call.Url));
        Assert.Equal("""{"from":"Пекарня <orders@shop.example>","to":"olena@example.com","subject":"Замовлення","html":"<p>Hi</p>","data":{"firstName":"Olena","order":{"number":1042}}}""",
            JsonSerializer.Serialize(JsonDocument.Parse(call.Body!).RootElement, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Assert.Equal("Bearer lk_live_test", call.Headers["Authorization"]);
        Assert.Equal("application/json", call.Headers["Content-Type"]);
        Assert.Equal("application/json", call.Headers["Accept"]);
        Assert.Equal($"lystok-dotnet/{LystokClient.Version}", call.Headers["User-Agent"]);
        Assert.Matches("^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$", call.Headers["Idempotency-Key"]);
    }

    [Fact]
    public async Task BatchWithItsOwnIdempotencyKey()
    {
        var api = new FakeApi().Answer(200, new { data = new[] { new { id = "a" }, new { id = "b" } } });
        var res = await api.Client().Emails.SendBatchAsync([new SendEmailParams { From = "a@x.example", To = "b@x.example", TemplateId = "t" }], idempotencyKey: "order-1042");
        Assert.Equal(["a", "b"], res.Data.Select(e => e.Id));
        Assert.Equal("https://api.test/v1/emails/batch", api.Calls[0].Url);
        Assert.Equal("""[{"from":"a@x.example","to":"b@x.example","template_id":"t"}]""", api.Calls[0].Body);
        Assert.Equal("order-1042", api.Calls[0].Headers["Idempotency-Key"]);
    }

    [Fact]
    public async Task GetEmail()
    {
        var api = new FakeApi().Answer(200, new
        {
            id = "e1", from = "a@x.example", to = "b@x.example", subject = "s", template_id = (string?)null, state = "delivered",
            error = (string?)null, tags = new { sdk = "dotnet" }, created_at = "2026-11-24T10:15:00.002Z", delivered_at = "2026-11-24T10:15:02.120Z",
        });
        var email = await api.Client().Emails.GetAsync("e1");
        Assert.Equal(("delivered", "dotnet"), (email.State, email.Tags["sdk"]));
        Assert.Equal(new DateTimeOffset(2026, 11, 24, 10, 15, 2, 120, TimeSpan.Zero), email.DeliveredAt);
        Assert.Null(email.SentAt);
    }

    [Fact]
    public async Task Contacts()
    {
        var contact = new { id = "c1", email = "olena@example.com", status = "subscribed", fields = new { city = "Lviv", vip = true }, lists = Array.Empty<string>(), tags = new[] { "a" } };
        var api = new FakeApi().Answer(201, contact).Answer(200, contact).Answer(200, contact).Answer(204);
        using var lystok = api.Client();
        var made = await lystok.Contacts.UpsertAsync(new UpsertContactParams { Email = "olena@example.com", ConsentSource = "Checkout" });
        Assert.Equal(("c1", "Lviv", true), (made.Id, made.Fields["city"].GetString(), made.Fields["vip"].GetBoolean()));
        await lystok.Contacts.GetAsync("olena+shop@example.com");
        await lystok.Contacts.UpdateAsync("c1", new UpdateContactParams { RemoveTags = ["old"], Status = "unsubscribed", Locale = null, Fields = new Dictionary<string, object?> { ["city"] = null } });
        await lystok.Contacts.DeleteAsync("c1");
        Assert.Equal([
            "POST https://api.test/v1/contacts",
            "GET https://api.test/v1/contacts/olena%2Bshop%40example.com",
            "PATCH https://api.test/v1/contacts/c1",
            "DELETE https://api.test/v1/contacts/c1",
        ], api.Calls.Select(c => $"{c.Method} {c.Url}"));
        Assert.False(api.Calls[0].Headers.ContainsKey("Idempotency-Key"));
        Assert.Equal("""{"email":"olena@example.com","consent_source":"Checkout"}""", api.Calls[0].Body);
        // A locale set to null is sent, so it clears; one never set is not.
        Assert.Equal("""{"locale":null,"fields":{"city":null},"remove_tags":["old"],"status":"unsubscribed"}""", api.Calls[2].Body);
    }

    [Fact]
    public async Task AnErrorAnswer()
    {
        var api = new FakeApi().Answer(400, new
        {
            error = new
            {
                code = "validation",
                message = "The request is not valid. See `issues` for the fields.",
                issues = new[] { new { path = "to", message = "Invalid email" } },
                @params = new { limit = 100 },
                requestId = "req_1",
            },
        });
        var err = await Assert.ThrowsAsync<LystokException>(() => api.Client().Emails.SendAsync(new SendEmailParams { From = "a@x.example", To = "nope" }));
        Assert.Equal((400, "validation", "req_1"), (err.Status, err.Code, err.RequestId));
        Assert.Equal([new ValidationIssue("to", "Invalid email")], err.Issues!);
        Assert.Equal(100, err.Params!["limit"].GetInt32());
        Assert.Contains("not valid", err.Message);
        Assert.Single(api.Calls); // a refused request is not tried again
    }

    [Fact]
    public async Task AnAnswerThatIsNotJson()
    {
        var api = new FakeApi().Answer(502, "<html>Bad gateway</html>", new() { ["X-Request-Id"] = "req_9" });
        var err = await Assert.ThrowsAsync<LystokException>(() => api.Client(maxRetries: 0).Emails.GetAsync("e1"));
        Assert.Equal((502, "server_error", "req_9"), (err.Status, err.Code, err.RequestId));
    }

    [Fact]
    public async Task RetriesA503WithTheSameIdempotencyKey()
    {
        var api = new FakeApi().Answer(503, ApiError("unavailable")).Answer(200, new { id = "e1" });
        Assert.Equal("e1", (await api.Client().Emails.SendAsync(Email())).Id);
        Assert.Equal(2, api.Calls.Count);
        Assert.Equal(api.Calls[0].Headers["Idempotency-Key"], api.Calls[1].Headers["Idempotency-Key"]);
        Assert.Equal(api.Calls[0].Body, api.Calls[1].Body);
    }

    [Fact]
    public async Task A429WaitsAsLongAsRetryAfterSays()
    {
        var api = new FakeApi().Answer(429, ApiError("rate_limited"), new() { ["Retry-After"] = "1" }).Answer(200, new { id = "e1" });
        var clock = Stopwatch.StartNew();
        await api.Client().Emails.SendAsync(Email());
        Assert.True(clock.Elapsed >= TimeSpan.FromSeconds(0.95), $"waited {clock.Elapsed}");
    }

    [Fact]
    public async Task RetriesIdempotencyInProgress()
    {
        var api = new FakeApi().Answer(409, ApiError("idempotency_in_progress")).Answer(200, new { id = "e1" });
        Assert.Equal("e1", (await api.Client().Emails.SendAsync(Email())).Id);
    }

    [Fact]
    public async Task NotAfterIdempotencyMismatch()
    {
        var api = new FakeApi().Answer(409, ApiError("idempotency_mismatch"));
        var err = await Assert.ThrowsAsync<LystokException>(() => api.Client().Emails.SendAsync(Email()));
        Assert.Equal("idempotency_mismatch", err.Code);
        Assert.Single(api.Calls);
    }

    [Fact]
    public async Task ATimeout()
    {
        var api = new FakeApi().Hang().Hang();
        var err = await Assert.ThrowsAsync<LystokException>(() => api.Client(maxRetries: 1, timeout: TimeSpan.FromMilliseconds(100)).Emails.GetAsync("e1"));
        Assert.Equal((0, "timeout", 2), (err.Status, err.Code, api.Calls.Count));
    }

    [Fact]
    public async Task YourOwnCancellationIsNotATimeout()
    {
        var api = new FakeApi().Hang();
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => api.Client().Emails.GetAsync("e1", cancel.Token));
        Assert.Single(api.Calls);
    }

    [Fact]
    public async Task AConnectionError()
    {
        var api = new FakeApi().Fail(new HttpRequestException("refused")).Answer(200, new { id = "e1" });
        Assert.Equal("e1", (await api.Client().Emails.SendAsync(Email())).Id);

        using var real = new LystokClient("lk_live_test", new LystokClientOptions { BaseUrl = "http://127.0.0.1:9", MaxRetries = 0 });
        var err = await Assert.ThrowsAsync<LystokException>(() => real.Emails.GetAsync("e1"));
        Assert.Equal((0, "connection_error"), (err.Status, err.Code));
    }

    [Fact]
    public async Task ADeleteThatWentThroughBeforeAFailure()
    {
        var api = new FakeApi().Answer(503, ApiError("unavailable")).Answer(404, ApiError("not_found"));
        await api.Client().Contacts.DeleteAsync("c1");
        Assert.Equal(2, api.Calls.Count);
    }

    [Fact]
    public async Task A404OnTheFirstDeleteIsAnError()
    {
        var api = new FakeApi().Answer(404, ApiError("not_found"));
        var err = await Assert.ThrowsAsync<LystokException>(() => api.Client().Contacts.DeleteAsync("c1"));
        Assert.Equal(404, err.Status);
    }
}
