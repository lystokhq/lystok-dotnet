// Against a real Lystok API; skipped unless LYSTOK_LIVE=1. Needs a full-access key and a sender on a
// verified domain of that account:
//
//   LYSTOK_LIVE=1 LYSTOK_API_KEY=lk_... LYSTOK_BASE_URL=http://localhost:3200 \
//   LYSTOK_TEST_FROM=hello@your-domain LYSTOK_TEST_TO=you@your-domain dotnet test

using Xunit;

namespace Lystok.Tests;

public sealed class LiveFactAttribute : FactAttribute
{
    public LiveFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("LYSTOK_LIVE") != "1")
            Skip = "set LYSTOK_LIVE=1 to run";
    }
}

public class LiveTests : IDisposable
{
    private readonly LystokClient _lystok = new(Environment.GetEnvironmentVariable("LYSTOK_API_KEY")!, new LystokClientOptions
    {
        BaseUrl = Environment.GetEnvironmentVariable("LYSTOK_BASE_URL") ?? "https://lystok-api.voloshyn.space",
    });

    private static string Sender => Environment.GetEnvironmentVariable("LYSTOK_TEST_FROM")!;
    private static string To => Environment.GetEnvironmentVariable("LYSTOK_TEST_TO")!;

    private static SendEmailParams Email(string subject) => new() { From = Sender, To = To, Subject = subject, Text = "lystok-dotnet live test" };

    public void Dispose() => _lystok.Dispose();

    [LiveFact]
    public async Task SendAndReadBack()
    {
        var email = Email("lystok-dotnet live test");
        email.Tags = new Dictionary<string, string> { ["sdk"] = "dotnet" };
        var sent = await _lystok.Emails.SendAsync(email);
        var got = await _lystok.Emails.GetAsync(sent.Id);
        Assert.Equal((sent.Id, To, "dotnet"), (got.Id, got.To, got.Tags["sdk"]));
    }

    [LiveFact]
    public async Task OncePerIdempotencyKey()
    {
        var key = $"lystok-dotnet-{Guid.NewGuid()}";
        var first = await _lystok.Emails.SendAsync(Email("lystok-dotnet idempotency"), key);
        var second = await _lystok.Emails.SendAsync(Email("lystok-dotnet idempotency"), key);
        Assert.Equal(first.Id, second.Id);
    }

    [LiveFact]
    public async Task Batch()
    {
        var res = await _lystok.Emails.SendBatchAsync([Email("lystok-dotnet batch 1"), Email("lystok-dotnet batch 2")]);
        Assert.Equal(2, res.Data.Count);
    }

    [LiveFact]
    public async Task AValidationError()
    {
        var err = await Assert.ThrowsAsync<LystokException>(() => _lystok.Emails.SendAsync(new SendEmailParams { From = Sender, To = "not-an-address", Subject = "s", Text = "t" }));
        Assert.Equal((400, "validation"), (err.Status, err.Code));
        Assert.False(string.IsNullOrEmpty(err.RequestId));
    }

    [LiveFact]
    public async Task AContact()
    {
        var address = $"lystok-dotnet-{Guid.NewGuid():N}@example.com";
        var made = await _lystok.Contacts.UpsertAsync(new UpsertContactParams { Email = address, FirstName = "Olena", Tags = ["sdk-test"], ConsentSource = "lystok-dotnet live test" });
        Assert.Equal("subscribed", made.Status);
        Assert.Equal(["sdk-test"], made.Tags);
        var changed = await _lystok.Contacts.UpdateAsync(address, new UpdateContactParams { LastName = "Shevchenko", RemoveTags = ["sdk-test"] });
        Assert.Equal("Shevchenko", changed.LastName);
        Assert.Empty(changed.Tags);
        Assert.Equal(address, (await _lystok.Contacts.GetAsync(made.Id)).Email);
        await _lystok.Contacts.DeleteAsync(made.Id);
        var err = await Assert.ThrowsAsync<LystokException>(() => _lystok.Contacts.GetAsync(address));
        Assert.Equal(404, err.Status);
    }
}
