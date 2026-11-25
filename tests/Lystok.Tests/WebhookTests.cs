using System.Text.Json;
using Xunit;

namespace Lystok.Tests;

public class WebhookTests
{
    public sealed record Case(string Name, string Secret, Dictionary<string, string> Headers, string Payload, long Now, bool Valid)
    {
        public override string ToString() => Name;
    }

    // Signed by the Lystok platform itself, so passing them means accepting exactly what it sends.
    private static readonly List<Case> Cases = LoadCases();

    private static List<Case> LoadCases()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "webhooks.json")));
        return doc.RootElement.GetProperty("cases").EnumerateArray().Select(c => new Case(
            c.GetProperty("name").GetString()!,
            c.GetProperty("secret").GetString()!,
            c.GetProperty("headers").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!),
            c.GetProperty("payload").GetString()!,
            c.GetProperty("now").GetInt64(),
            c.GetProperty("valid").GetBoolean())).ToList();
    }

    public static TheoryData<Case> AllCases()
    {
        var data = new TheoryData<Case>();
        foreach (var c in Cases)
            data.Add(c);
        return data;
    }

    private static Case Valid => Cases.Single(c => c.Name == "valid");

    private static DateTimeOffset At(long seconds) => DateTimeOffset.FromUnixTimeSeconds(seconds);

    [Theory]
    [MemberData(nameof(AllCases))]
    public void PlatformCase(Case c)
    {
        if (c.Valid)
        {
            var ev = Webhook.Verify(c.Payload, c.Headers, c.Secret, now: At(c.Now));
            using var original = JsonDocument.Parse(c.Payload);
            Assert.Equal(original.RootElement.GetProperty("type").GetString(), ev.Type);
            Assert.Equal(DateTimeOffset.Parse(original.RootElement.GetProperty("created_at").GetString()!), ev.CreatedAt);
            Assert.Equal(original.RootElement.GetProperty("data").GetRawText(), ev.Data.GetRawText());
        }
        else
        {
            Assert.Throws<WebhookVerificationException>(() => Webhook.Verify(c.Payload, c.Headers, c.Secret, now: At(c.Now)));
        }
    }

    [Fact]
    public void BytesBody()
    {
        var ev = Webhook.Verify(System.Text.Encoding.UTF8.GetBytes(Valid.Payload), Valid.Headers, Valid.Secret, now: At(Valid.Now));
        Assert.Equal("email.delivered", ev.Type);
        Assert.Equal("olena@example.com", ev.Data.GetProperty("to").GetString());
    }

    [Fact]
    public void HeaderNamesInAnyCaseAndListsOfValues()
    {
        var upper = Valid.Headers.ToDictionary(h => h.Key.ToUpperInvariant(), h => h.Value);
        var lists = Valid.Headers.Select(h => new KeyValuePair<string, IEnumerable<string>>(h.Key, [h.Value])); // like HttpHeaders, or StringValues
        Assert.Equal("email.delivered", Webhook.Verify(Valid.Payload, upper, Valid.Secret, now: At(Valid.Now)).Type);
        Assert.Equal("email.delivered", Webhook.Verify(Valid.Payload, lists, Valid.Secret, now: At(Valid.Now)).Type);

        using var request = new HttpRequestMessage();
        foreach (var (k, v) in Valid.Headers)
            request.Headers.TryAddWithoutValidation(k, v);
        Assert.Equal("email.delivered", Webhook.Verify(Valid.Payload, request.Headers, Valid.Secret, now: At(Valid.Now)).Type);
    }

    [Fact]
    public void SecretThatIsNotBase64()
    {
        Assert.Throws<WebhookVerificationException>(() => Webhook.Verify(Valid.Payload, Valid.Headers, "whsec_not base64!", now: At(Valid.Now)));
    }

    [Fact]
    public void SignatureWithOtherCharacters()
    {
        var headers = new Dictionary<string, string>(Valid.Headers) { ["webhook-signature"] = "v1,ïñvalid" };
        Assert.Throws<WebhookVerificationException>(() => Webhook.Verify(Valid.Payload, headers, Valid.Secret, now: At(Valid.Now)));
    }

    [Fact]
    public void OnTheClient()
    {
        using var lystok = new LystokClient("lk_test_x");
        Assert.Equal("email.delivered", lystok.Webhooks.Verify(Valid.Payload, Valid.Headers, Valid.Secret, now: At(Valid.Now)).Type);
    }
}
