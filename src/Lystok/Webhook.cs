using System;
using System.Collections;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Lystok;

/// <summary>
/// Checking that a webhook came from Lystok (the Standard Webhooks scheme): the headers
/// <c>webhook-id</c>, <c>webhook-timestamp</c> and <c>webhook-signature</c> sign
/// <c>id.timestamp.body</c> with HMAC-SHA256.
/// </summary>
public static class Webhook
{
    private const string Prefix = "whsec_";

    /// <summary>How far the timestamp may be from now by default.</summary>
    public static readonly TimeSpan DefaultTolerance = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Checks a webhook and returns its event. Pass the <b>raw body</b>, exactly as received,
    /// before any JSON parsing.
    /// </summary>
    /// <param name="payload">The raw body.</param>
    /// <param name="headers">The request headers: ASP.NET Core's <c>Request.Headers</c>, a
    /// <c>Dictionary&lt;string, string&gt;</c>, <c>HttpHeaders</c> or any name/value pairs.
    /// Names may be in any case.</param>
    /// <param name="secret">The webhook's signing secret (<c>whsec_...</c>, from its menu → Signing secret).</param>
    /// <param name="tolerance">How far the timestamp may be from now; 5 minutes when not given.</param>
    /// <param name="now">The current time; for tests.</param>
    /// <exception cref="WebhookVerificationException">The signature or timestamp is wrong.</exception>
    public static WebhookEvent Verify<TValue>(
        string payload,
        IEnumerable<KeyValuePair<string, TValue>> headers,
        string secret,
        TimeSpan? tolerance = null,
        DateTimeOffset? now = null) =>
        Verify(Encoding.UTF8.GetBytes(payload), headers, secret, tolerance, now);

    /// <inheritdoc cref="Verify{TValue}(string, IEnumerable{KeyValuePair{string, TValue}}, string, TimeSpan?, DateTimeOffset?)"/>
    public static WebhookEvent Verify<TValue>(
        byte[] payload,
        IEnumerable<KeyValuePair<string, TValue>> headers,
        string secret,
        TimeSpan? tolerance = null,
        DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(secret);

        string? id = null, timestamp = null, signatures = null;
        foreach (var (name, value) in headers)
        {
            if (string.Equals(name, "webhook-id", StringComparison.OrdinalIgnoreCase))
                id = HeaderValue(value);
            else if (string.Equals(name, "webhook-timestamp", StringComparison.OrdinalIgnoreCase))
                timestamp = HeaderValue(value);
            else if (string.Equals(name, "webhook-signature", StringComparison.OrdinalIgnoreCase))
                signatures = HeaderValue(value);
        }
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(timestamp) || string.IsNullOrEmpty(signatures))
            throw new WebhookVerificationException("Missing webhook-id, webhook-timestamp or webhook-signature header");
        if (!IsDigits(timestamp) || !long.TryParse(timestamp, out var seconds))
            throw new WebhookVerificationException("Invalid webhook-timestamp header");
        var current = (now ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        if (Math.Abs(current - seconds) > (tolerance ?? DefaultTolerance).TotalSeconds)
            throw new WebhookVerificationException("Webhook timestamp is too far from now");

        var encoded = secret.StartsWith(Prefix, StringComparison.Ordinal) ? secret[Prefix.Length..] : secret;
        var key = new byte[encoded.Length];
        if (!Convert.TryFromBase64String(encoded, key, out var keyLength) || keyLength == 0)
            throw new WebhookVerificationException("Invalid webhook secret");

        var prefix = Encoding.UTF8.GetBytes($"{id}.{timestamp}.");
        var signed = new byte[prefix.Length + payload.Length];
        prefix.CopyTo(signed, 0);
        payload.CopyTo(signed, prefix.Length);
        var expected = Encoding.ASCII.GetBytes(Convert.ToBase64String(HMACSHA256.HashData(key.AsSpan(0, keyLength), signed)));

        foreach (var entry in signatures.Split(' '))
        {
            var comma = entry.IndexOf(',');
            if (comma < 0 || entry[..comma] != "v1" || comma == entry.Length - 1)
                continue;
            var given = Encoding.UTF8.GetBytes(entry[(comma + 1)..]);
            if (CryptographicOperations.FixedTimeEquals(expected, given))
                return Parse(payload);
        }
        throw new WebhookVerificationException("No matching webhook signature");
    }

    private static WebhookEvent Parse(byte[] payload)
    {
        try
        {
            return JsonSerializer.Deserialize<WebhookEvent>(payload, LystokJson.Options)
                ?? throw new WebhookVerificationException("The webhook body is not a JSON object");
        }
        catch (JsonException)
        {
            throw new WebhookVerificationException("The webhook body is not a valid event");
        }
    }

    // A string, ASP.NET's StringValues, or HttpHeaders' IEnumerable<string>: several values are joined by spaces.
    private static string? HeaderValue<TValue>(TValue value) => value switch
    {
        null => null,
        string s => s,
        IEnumerable values => string.Join(' ', Strings(values)),
        _ => value.ToString(),
    };

    private static IEnumerable<string> Strings(IEnumerable values)
    {
        foreach (var v in values)
        {
            if (v is not null)
                yield return v.ToString() ?? "";
        }
    }

    private static bool IsDigits(string s)
    {
        foreach (var c in s)
        {
            if (c is < '0' or > '9')
                return false;
        }
        return true;
    }
}
