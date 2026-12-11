# Lystok for .NET

The official library for the [Lystok](https://lystok.voloshyn.space) email API: send transactional email,
keep contacts in step and check webhooks. No dependencies beyond .NET itself; .NET 8+.

```sh
dotnet add package Lystok
```

## Send an email

Create an API key in Lystok → Settings → For developers, and verify your sender domain.

```csharp
using Lystok;

using var lystok = new LystokClient(Environment.GetEnvironmentVariable("LYSTOK_API_KEY")!);

var email = await lystok.Emails.SendAsync(new SendEmailParams
{
    From = "Shop <orders@shop.example>",
    To = "olena@example.com",
    Subject = "Your order #1042",
    Html = "<p>Thank you! We are packing your order.</p>",
});
Console.WriteLine(email.Id);
```

The client takes the key as its first argument; the library never reads the environment itself,
so keep the key wherever you like (an environment variable of any name, `appsettings.json`, user
secrets, Key Vault). Make one client and keep it: it is safe to share between threads. Keys belong
on your server: never put one in a browser or a mobile app.

### With ASP.NET Core and `IHttpClientFactory`

```csharp
builder.Services.AddHttpClient("lystok");
builder.Services.AddSingleton(sp => new LystokClient(
    sp.GetRequiredService<IHttpClientFactory>().CreateClient("lystok"),
    builder.Configuration["Lystok:ApiKey"] ?? throw new InvalidOperationException("Set Lystok:ApiKey")));
```

### With a template

```csharp
await lystok.Emails.SendAsync(new SendEmailParams
{
    From = "Shop <orders@shop.example>",
    To = "olena@example.com",
    TemplateId = "019ab3f2-…", // Templates → ⋯ → Copy ID
    Data = new { first_name = "Olena", order = new { number = 1042 } },
    Locale = "uk",
});
```

`Data` takes a dictionary or any object and is sent as it is: the names you write are the names
the template sees.

### Attachments, tags, tracking

```csharp
await lystok.Emails.SendAsync(new SendEmailParams
{
    From = "Shop <orders@shop.example>",
    To = "olena@example.com",
    Subject = "Invoice #1042",
    Html = "<p>Your invoice is attached.</p>",
    Attachments = [Attachment.FromBytes("invoice-1042.pdf", await File.ReadAllBytesAsync("invoice-1042.pdf"))],
    Tags = new Dictionary<string, string> { ["type"] = "invoice" },
    Tracking = new EmailTracking { Opens = true, Clicks = true },
});
```

### Many at once, and what happened

```csharp
var res = await lystok.Emails.SendBatchAsync([
    new SendEmailParams { From = "Shop <orders@shop.example>", To = "olena@example.com", TemplateId = "…", Data = new { first_name = "Olena" } },
    new SendEmailParams { From = "Shop <orders@shop.example>", To = "taras@example.com", TemplateId = "…", Data = new { first_name = "Taras" } },
]); // up to 100; ids in the same order

var email = await lystok.Emails.GetAsync(res.Data[0].Id);
email.State; // "queued" | "sent" | "delivered" | "bounced" | "complained" | "failed" | "suppressed"
```

## Sending once

Every send carries an `Idempotency-Key`, so the library's own retries never send an email twice.
To be safe across your own retries too (a crashed job, a repeated webhook), pass your own key —
the same key within 24 hours gets the first answer back:

```csharp
await lystok.Emails.SendAsync(email, idempotencyKey: $"order-{order.Id}");
```

## Contacts

Needs a key with full access.

```csharp
var contact = await lystok.Contacts.UpsertAsync(new UpsertContactParams
{
    Email = "olena@example.com",
    FirstName = "Olena",
    Lists = ["Customers"],
    Tags = ["bought-online"],
    ConsentSource = "Newsletter checkbox at checkout", // required for a new contact
});

await lystok.Contacts.GetAsync("olena@example.com"); // by address or by id
await lystok.Contacts.UpdateAsync("olena@example.com", new UpdateContactParams
{
    RemoveTags = ["bought-online"],
    Fields = new Dictionary<string, object?> { ["city"] = "Lviv" }, // null removes a field
});
await lystok.Contacts.UpdateAsync("olena@example.com", new UpdateContactParams { Status = "unsubscribed" });
await lystok.Contacts.DeleteAsync(contact.Id);
```

Only what you set is changed. Setting `Locale = null` clears the language.

## Errors

Every failure is a `LystokException`:

```csharp
try
{
    await lystok.Emails.SendAsync(email);
}
catch (LystokException e)
{
    e.Status;    // 400, 401, 403, 404, 409, 429, 5xx — or 0 when no answer came
    e.Code;      // "validation", "not_found", "plan_limit", "access_ended", "timeout", "connection_error", …
    e.Message;   // for people
    e.Issues;    // [ValidationIssue { Path = "to", Message = "…" }] for validation errors
    e.RequestId; // quote it when you write to support
}
```

## Retries and timeouts

Network errors, timeouts, `429` and `5xx` are tried again twice, waiting a little longer each time
(or as long as `Retry-After` says). Each try may take 30 seconds. Every method takes a
`CancellationToken` too.

```csharp
var lystok = new LystokClient(apiKey, new LystokClientOptions { MaxRetries = 4, Timeout = TimeSpan.FromSeconds(10) });
await lystok.Emails.GetAsync(id, cancellationToken);
```

## Webhooks

Lystok signs every webhook ([Standard Webhooks](https://www.standardwebhooks.com)). Check the
**raw body** before parsing it; `Webhook.Verify` returns the event or throws
`WebhookVerificationException`. The secret (`whsec_…`) is in the webhook's menu → Signing secret.

ASP.NET Core minimal API:

```csharp
app.MapPost("/webhooks/lystok", async (HttpRequest request, IConfiguration config) =>
{
    var body = await new StreamReader(request.Body).ReadToEndAsync();
    WebhookEvent ev;
    try
    {
        ev = Webhook.Verify(body, request.Headers, config["Lystok:WebhookSecret"]!);
    }
    catch (WebhookVerificationException)
    {
        return Results.Unauthorized();
    }
    if (ev.Type == "email.bounced")
    {
        var to = ev.Data.GetProperty("to").GetString();
        // … answer within 10 seconds: hand slow work to a queue
    }
    return Results.Ok();
});
```

`Webhook.Verify` takes `request.Headers`, a `Dictionary<string, string>`, `HttpHeaders` or any
name/value pairs. `ev.Data` is a `JsonElement`.

The same event can arrive twice: skip ones you have handled by the `webhook-id` header.

## Development

```sh
dotnet test
LYSTOK_LIVE=1 LYSTOK_API_KEY=lk_… LYSTOK_TEST_FROM=… LYSTOK_TEST_TO=… dotnet test   # also against the real API
```

`tests/Lystok.Tests/fixtures/webhooks.json` holds webhook signatures made by the Lystok platform
itself; the same file is checked by every Lystok library.

## License

[MIT](LICENSE)
