using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Lystok;

/// <summary>Settings of a <see cref="LystokClient"/>.</summary>
public sealed class LystokClientOptions
{
    /// <summary>Default <c>https://lystok-api.voloshyn.space</c>.</summary>
    public string BaseUrl { get; set; } = "https://lystok-api.voloshyn.space";

    /// <summary>How long one attempt may wait for the API. Default 30 seconds.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How many times to try again after a network error, a timeout, 429 or 5xx. Default 2.
    /// Safe for emails too: every send carries an <c>Idempotency-Key</c>.
    /// </summary>
    public int MaxRetries { get; set; } = 2;
}

/// <summary>
/// The Lystok API client. Make one and keep it: it is safe to share between threads.
/// <code>
/// using var lystok = new LystokClient(Environment.GetEnvironmentVariable("LYSTOK_API_KEY")!);
/// var email = await lystok.Emails.SendAsync(new SendEmailParams
/// {
///     From = "Shop &lt;orders@shop.example&gt;",
///     To = "olena@example.com",
///     Subject = "Your order #1042",
///     Html = "&lt;p&gt;Thank you!&lt;/p&gt;",
/// });
/// </code>
/// </summary>
public sealed class LystokClient : IDisposable
{
    /// <summary>This library's version.</summary>
    public const string Version = "0.1.0";

    private static readonly HashSet<int> RetryStatuses = [408, 429, 500, 502, 503, 504];

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly string _apiKey;
    private readonly string _baseUrl;
    private readonly TimeSpan _timeout;
    private readonly int _maxRetries;

    /// <summary>A client with its own connection pool.</summary>
    /// <param name="apiKey">An API key from Settings → For developers (<c>lk_live_…</c>). Read it from wherever you keep secrets.</param>
    /// <param name="options">Base URL, timeout and retries.</param>
    /// <exception cref="ArgumentException">The key is null or blank.</exception>
    public LystokClient(string apiKey, LystokClientOptions? options = null)
        : this(new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = System.Threading.Timeout.InfiniteTimeSpan }, true, apiKey, options)
    {
    }

    /// <summary>A client that sends through your <see cref="HttpClient"/>, e.g. one from <c>IHttpClientFactory</c>. It is not disposed with this client.</summary>
    /// <param name="httpClient">The HttpClient to send with.</param>
    /// <param name="apiKey">An API key from Settings → For developers (<c>lk_live_…</c>). Read it from wherever you keep secrets.</param>
    /// <param name="options">Base URL, timeout and retries.</param>
    /// <exception cref="ArgumentException">The key is null or blank.</exception>
    public LystokClient(HttpClient httpClient, string apiKey, LystokClientOptions? options = null)
        : this(httpClient ?? throw new ArgumentNullException(nameof(httpClient)), false, apiKey, options)
    {
    }

    private LystokClient(HttpClient http, bool ownsHttp, string? apiKey, LystokClientOptions? options)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            if (ownsHttp)
                http.Dispose();
            throw new ArgumentException("Missing API key: pass your Lystok API key (lk_live_…) to new LystokClient(apiKey)", nameof(apiKey));
        }
        var key = apiKey;
        options ??= new LystokClientOptions();
        _http = http;
        _ownsHttp = ownsHttp;
        _apiKey = key;
        _baseUrl = options.BaseUrl.TrimEnd('/');
        _timeout = options.Timeout;
        _maxRetries = Math.Max(0, options.MaxRetries);
        Emails = new EmailsResource(this);
        Contacts = new ContactsResource(this);
        Webhooks = new WebhooksResource();
    }

    /// <summary>Sending emails and reading what happened to them.</summary>
    public EmailsResource Emails { get; }

    /// <summary>Your contacts. Needs a key with full access.</summary>
    public ContactsResource Contacts { get; }

    /// <summary>Checking webhooks; the same as <see cref="Webhook"/>.</summary>
    public WebhooksResource Webhooks { get; }

    /// <summary>Closes the connection pool, unless the HttpClient was yours.</summary>
    public void Dispose()
    {
        if (_ownsHttp)
            _http.Dispose();
    }

    internal async Task<T?> RequestAsync<T>(HttpMethod method, string path, object? body, string? idempotencyKey, CancellationToken cancellationToken)
    {
        var url = $"{_baseUrl}/v1{path}";
        var data = body is null ? null : JsonSerializer.SerializeToUtf8Bytes(body, body.GetType(), LystokJson.Options);

        for (var attempt = 0; ; attempt++)
        {
            LystokException error;
            using var request = new HttpRequestMessage(method, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.TryAddWithoutValidation("User-Agent", $"lystok-dotnet/{Version}");
            if (idempotencyKey is not null)
                request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
            if (data is not null)
            {
                request.Content = new ByteArrayContent(data);
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            }

            using var attemptCancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attemptCancel.CancelAfter(_timeout);
            try
            {
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, attemptCancel.Token).ConfigureAwait(false);
                var raw = await response.Content.ReadAsByteArrayAsync(attemptCancel.Token).ConfigureAwait(false);
                var status = (int)response.StatusCode;
                if (response.IsSuccessStatusCode)
                    return raw.Length == 0 ? default : JsonSerializer.Deserialize<T>(raw, LystokJson.Options);
                // A DELETE whose first try went through before the network failed finds nothing.
                if (status == 404 && method == HttpMethod.Delete && attempt > 0)
                    return default;
                error = ErrorFrom(response, raw);
                var retry = RetryStatuses.Contains(status) || error.Code == "idempotency_in_progress";
                if (!retry || attempt >= _maxRetries)
                    throw error;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or TimeoutException)
            {
                var timedOut = ex is OperationCanceledException or TimeoutException;
                error = new LystokException(
                    0,
                    timedOut ? "timeout" : "connection_error",
                    timedOut ? $"No answer from the Lystok API within {_timeout.TotalSeconds} s" : $"Could not reach the Lystok API: {ex.Message}",
                    innerException: ex);
                if (attempt >= _maxRetries)
                    throw error;
            }

            var backoff = Math.Min(0.5 * Math.Pow(2, attempt), 8.0) * (0.75 + Random.Shared.NextDouble() / 2);
            var wait = error.RetryAfter is { } after ? Math.Min(after.TotalSeconds, 60.0) : backoff;
            await Task.Delay(TimeSpan.FromSeconds(wait), cancellationToken).ConfigureAwait(false);
        }
    }

    private static LystokException ErrorFrom(HttpResponseMessage response, byte[] raw)
    {
        var status = (int)response.StatusCode;
        ErrorBody? e = null;
        try
        {
            e = JsonSerializer.Deserialize<ErrorEnvelope>(raw, LystokJson.Options)?.Error;
        }
        catch (JsonException)
        {
        }
        TimeSpan? retryAfter = response.Headers.RetryAfter switch
        {
            { Delta: { } delta } when delta > TimeSpan.Zero => delta,
            { Date: { } date } when date > DateTimeOffset.UtcNow => date - DateTimeOffset.UtcNow,
            _ => null,
        };
        var requestId = e?.RequestId
            ?? (response.Headers.TryGetValues("X-Request-Id", out var ids) ? ids.FirstOrDefault() : null);
        return new LystokException(
            status,
            e?.Code ?? (status >= 500 ? "server_error" : "http_error"),
            e?.Message ?? $"The Lystok API answered {status}",
            e?.Params,
            e?.Issues,
            requestId,
            retryAfter);
    }

    private sealed record ErrorEnvelope([property: JsonPropertyName("error")] ErrorBody? Error);

    private sealed record ErrorBody(
        [property: JsonPropertyName("code")] string? Code,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("params")] Dictionary<string, JsonElement>? Params,
        [property: JsonPropertyName("issues")] List<ValidationIssue>? Issues,
        [property: JsonPropertyName("requestId")] string? RequestId);
}

internal static class LystokJson
{
    // No naming policy: every API name is set with [JsonPropertyName], and your own data is sent as it is.
    public static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}

/// <summary>Sending emails and reading what happened to them.</summary>
public sealed class EmailsResource
{
    private readonly LystokClient _client;

    internal EmailsResource(LystokClient client) => _client = client;

    /// <summary>Sends one email. It is queued and usually sent within a second.</summary>
    /// <param name="email">The email.</param>
    /// <param name="idempotencyKey">The same key within 24 hours gets the first answer back instead
    /// of a second email: use your order id, for example. Made up for you when not given, which
    /// protects this call's own retries.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public async Task<EmailCreated> SendAsync(SendEmailParams email, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(email);
        return (await _client.RequestAsync<EmailCreated>(HttpMethod.Post, "/emails", email, idempotencyKey ?? Guid.NewGuid().ToString(), cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>Sends up to 100 emails in one request; all are accepted or none. Ids come in the same order.</summary>
    /// <param name="emails">The emails.</param>
    /// <param name="idempotencyKey">As in <see cref="SendAsync"/>.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public async Task<EmailBatchCreated> SendBatchAsync(IEnumerable<SendEmailParams> emails, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(emails);
        return (await _client.RequestAsync<EmailBatchCreated>(HttpMethod.Post, "/emails/batch", emails.ToList(), idempotencyKey ?? Guid.NewGuid().ToString(), cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>What happened to an email.</summary>
    /// <param name="id">The email's id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public async Task<Email> GetAsync(string id, CancellationToken cancellationToken = default) =>
        (await _client.RequestAsync<Email>(HttpMethod.Get, $"/emails/{Uri.EscapeDataString(id)}", null, null, cancellationToken).ConfigureAwait(false))!;
}

/// <summary>Your contacts. Needs a key with full access.</summary>
public sealed class ContactsResource
{
    private static readonly HttpMethod Patch = new("PATCH");
    private readonly LystokClient _client;

    internal ContactsResource(LystokClient client) => _client = client;

    /// <summary>Adds a person, or updates them when the address is already there. Safe to repeat.</summary>
    /// <param name="contact">The person. <c>ConsentSource</c> is required for a new contact.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public async Task<Contact> UpsertAsync(UpsertContactParams contact, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(contact);
        return (await _client.RequestAsync<Contact>(HttpMethod.Post, "/contacts", contact, null, cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>A person, by id or by email address.</summary>
    /// <param name="idOrEmail">The contact's id or address.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public async Task<Contact> GetAsync(string idOrEmail, CancellationToken cancellationToken = default) =>
        (await _client.RequestAsync<Contact>(HttpMethod.Get, Path(idOrEmail), null, null, cancellationToken).ConfigureAwait(false))!;

    /// <summary>Changes a person, found by id or by email address.</summary>
    /// <param name="idOrEmail">The contact's id or address.</param>
    /// <param name="changes">What to change.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public async Task<Contact> UpdateAsync(string idOrEmail, UpdateContactParams changes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(changes);
        return (await _client.RequestAsync<Contact>(Patch, Path(idOrEmail), changes, null, cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>Deletes a person, found by id or by email address.</summary>
    /// <param name="idOrEmail">The contact's id or address.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public Task DeleteAsync(string idOrEmail, CancellationToken cancellationToken = default) =>
        _client.RequestAsync<JsonElement?>(HttpMethod.Delete, Path(idOrEmail), null, null, cancellationToken);

    private static string Path(string idOrEmail) => $"/contacts/{Uri.EscapeDataString(idOrEmail)}";
}

/// <summary>Checking webhooks; the same as <see cref="Webhook"/>.</summary>
public sealed class WebhooksResource
{
    internal WebhooksResource()
    {
    }

    /// <inheritdoc cref="Webhook.Verify{TValue}(string, IEnumerable{KeyValuePair{string, TValue}}, string, TimeSpan?, DateTimeOffset?)"/>
    public WebhookEvent Verify<TValue>(string payload, IEnumerable<KeyValuePair<string, TValue>> headers, string secret, TimeSpan? tolerance = null, DateTimeOffset? now = null) =>
        Webhook.Verify(payload, headers, secret, tolerance, now);
}
