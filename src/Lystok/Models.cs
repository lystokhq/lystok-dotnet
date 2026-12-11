using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lystok;

// Shapes of the Lystok API v1, with the API's own snake_case names. Properties left null are not sent.
// Reference: https://lystok-api.voloshyn.space/docs

/// <summary>One email to send: either <c>Subject</c> with <c>Html</c> and/or <c>Text</c>, or a <c>TemplateId</c>.</summary>
public sealed class SendEmailParams
{
    /// <summary>The sender, on a verified domain: <c>"Shop &lt;orders@shop.example&gt;"</c>.</summary>
    [JsonPropertyName("from")] public required string From { get; set; }

    /// <summary>One recipient address.</summary>
    [JsonPropertyName("to")] public required string To { get; set; }

    /// <summary>The subject; taken from the template when one is used.</summary>
    [JsonPropertyName("subject")] public string? Subject { get; set; }

    /// <summary>The HTML body.</summary>
    [JsonPropertyName("html")] public string? Html { get; set; }

    /// <summary>The plain-text body.</summary>
    [JsonPropertyName("text")] public string? Text { get; set; }

    /// <summary>A template's id: Templates → ⋯ → Copy ID.</summary>
    [JsonPropertyName("template_id")] public string? TemplateId { get; set; }

    /// <summary>The template's variables: a dictionary or any object, sent as it is (names are not changed).</summary>
    [JsonPropertyName("data")] public object? Data { get; set; }

    /// <summary>Which language of the template: <c>uk</c>, <c>en</c>, <c>pl</c>, <c>de</c>, <c>es</c>, <c>fr</c> or <c>ru</c>.</summary>
    [JsonPropertyName("locale")] public string? Locale { get; set; }

    /// <summary>Where replies go.</summary>
    [JsonPropertyName("reply_to")] public string? ReplyTo { get; set; }

    /// <summary>Extra email headers.</summary>
    [JsonPropertyName("headers")] public IDictionary<string, string>? Headers { get; set; }

    /// <summary>Your own labels, returned with the email and in webhooks.</summary>
    [JsonPropertyName("tags")] public IDictionary<string, string>? Tags { get; set; }

    /// <summary>Whether to track opens and clicks.</summary>
    [JsonPropertyName("tracking")] public EmailTracking? Tracking { get; set; }

    /// <summary>Files to attach.</summary>
    [JsonPropertyName("attachments")] public IList<Attachment>? Attachments { get; set; }
}

/// <summary>Whether to track opens and clicks.</summary>
public sealed class EmailTracking
{
    /// <summary>Track opens.</summary>
    [JsonPropertyName("opens")] public bool? Opens { get; set; }

    /// <summary>Track clicks.</summary>
    [JsonPropertyName("clicks")] public bool? Clicks { get; set; }
}

/// <summary>A file attached to an email.</summary>
public sealed class Attachment
{
    /// <summary>The file name the recipient sees.</summary>
    [JsonPropertyName("filename")] public required string Filename { get; set; }

    /// <summary>The file, base64-encoded.</summary>
    [JsonPropertyName("content")] public required string Content { get; set; }

    /// <summary>The file's type; guessed from the name when not given.</summary>
    [JsonPropertyName("content_type")] public string? ContentType { get; set; }

    /// <summary>An attachment from the file's bytes.</summary>
    public static Attachment FromBytes(string filename, byte[] content, string? contentType = null) =>
        new() { Filename = filename, Content = Convert.ToBase64String(content), ContentType = contentType };
}

/// <summary>The answer to a sent email.</summary>
public sealed record EmailCreated([property: JsonPropertyName("id")] string Id);

/// <summary>The answer to a batch: ids in the same order as the emails.</summary>
public sealed record EmailBatchCreated([property: JsonPropertyName("data")] IReadOnlyList<EmailCreated> Data);

/// <summary>What happened to an email.</summary>
public sealed record Email
{
    /// <summary>The email's id.</summary>
    [JsonPropertyName("id")] public required string Id { get; init; }
    /// <summary>The sender.</summary>
    [JsonPropertyName("from")] public required string From { get; init; }
    /// <summary>The recipient.</summary>
    [JsonPropertyName("to")] public required string To { get; init; }
    /// <summary>The subject.</summary>
    [JsonPropertyName("subject")] public required string Subject { get; init; }
    /// <summary>The template, when one was used.</summary>
    [JsonPropertyName("template_id")] public string? TemplateId { get; init; }
    /// <summary><c>queued</c>, <c>sent</c>, <c>delivered</c>, <c>bounced</c>, <c>complained</c>, <c>failed</c> or <c>suppressed</c>.</summary>
    [JsonPropertyName("state")] public required string State { get; init; }
    /// <summary>Why it failed or bounced.</summary>
    [JsonPropertyName("error")] public string? Error { get; init; }
    /// <summary>Your labels.</summary>
    [JsonPropertyName("tags")] public IReadOnlyDictionary<string, string> Tags { get; init; } = new Dictionary<string, string>();
    /// <summary>When it was accepted.</summary>
    [JsonPropertyName("created_at")] public DateTimeOffset CreatedAt { get; init; }
    /// <summary>When it was handed to the mail server.</summary>
    [JsonPropertyName("sent_at")] public DateTimeOffset? SentAt { get; init; }
    /// <summary>When the recipient's server took it.</summary>
    [JsonPropertyName("delivered_at")] public DateTimeOffset? DeliveredAt { get; init; }
    /// <summary>When it bounced.</summary>
    [JsonPropertyName("bounced_at")] public DateTimeOffset? BouncedAt { get; init; }
    /// <summary>When the recipient marked it as spam.</summary>
    [JsonPropertyName("complained_at")] public DateTimeOffset? ComplainedAt { get; init; }
    /// <summary>When it was first opened (approximate).</summary>
    [JsonPropertyName("opened_at")] public DateTimeOffset? OpenedAt { get; init; }
    /// <summary>When a link was first clicked.</summary>
    [JsonPropertyName("clicked_at")] public DateTimeOffset? ClickedAt { get; init; }
}

/// <summary>A person in your contacts.</summary>
public sealed record Contact
{
    /// <summary>The contact's id.</summary>
    [JsonPropertyName("id")] public required string Id { get; init; }
    /// <summary>The address.</summary>
    [JsonPropertyName("email")] public required string Email { get; init; }
    /// <summary>First name.</summary>
    [JsonPropertyName("first_name")] public string? FirstName { get; init; }
    /// <summary>Last name.</summary>
    [JsonPropertyName("last_name")] public string? LastName { get; init; }
    /// <summary>Phone.</summary>
    [JsonPropertyName("phone")] public string? Phone { get; init; }
    /// <summary>The language for emails.</summary>
    [JsonPropertyName("locale")] public string? Locale { get; init; }
    /// <summary><c>subscribed</c>, <c>unsubscribed</c>, <c>bounced</c> or <c>complained</c>.</summary>
    [JsonPropertyName("status")] public required string Status { get; init; }
    /// <summary>Your own fields: strings, numbers or booleans.</summary>
    [JsonPropertyName("fields")] public IReadOnlyDictionary<string, JsonElement> Fields { get; init; } = new Dictionary<string, JsonElement>();
    /// <summary>The lists the person is on.</summary>
    [JsonPropertyName("lists")] public IReadOnlyList<string> Lists { get; init; } = [];
    /// <summary>The person's tags.</summary>
    [JsonPropertyName("tags")] public IReadOnlyList<string> Tags { get; init; } = [];
    /// <summary>Where the contact came from.</summary>
    [JsonPropertyName("source")] public string? Source { get; init; }
    /// <summary>How the person agreed to get your emails.</summary>
    [JsonPropertyName("consent_source")] public string? ConsentSource { get; init; }
    /// <summary>When the person agreed.</summary>
    [JsonPropertyName("consent_at")] public DateTimeOffset? ConsentAt { get; init; }
    /// <summary>When the contact was added.</summary>
    [JsonPropertyName("created_at")] public DateTimeOffset CreatedAt { get; init; }
    /// <summary>When the contact last changed.</summary>
    [JsonPropertyName("updated_at")] public DateTimeOffset UpdatedAt { get; init; }
}

/// <summary>Adds a person, or updates them when the address is already there.</summary>
public sealed class UpsertContactParams
{
    private string? _locale;
    private bool _localeSet;

    /// <summary>The address.</summary>
    [JsonPropertyName("email")] public required string Email { get; set; }
    /// <summary>First name.</summary>
    [JsonPropertyName("first_name")] public string? FirstName { get; set; }
    /// <summary>Last name.</summary>
    [JsonPropertyName("last_name")] public string? LastName { get; set; }
    /// <summary>Phone.</summary>
    [JsonPropertyName("phone")] public string? Phone { get; set; }

    /// <summary>The language for emails; setting it to null clears it.</summary>
    [JsonIgnore]
    public string? Locale { get => _locale; set { _locale = value; _localeSet = true; } }

    [JsonInclude, JsonPropertyName("locale")]
    internal ExplicitValue? LocaleJson => _localeSet ? new ExplicitValue(_locale) : null;

    /// <summary>Your own fields by key; a null value removes it.</summary>
    [JsonPropertyName("fields")] public IDictionary<string, object?>? Fields { get; set; }
    /// <summary>Lists to put the person on, by name.</summary>
    [JsonPropertyName("lists")] public IList<string>? Lists { get; set; }
    /// <summary>Tags to add.</summary>
    [JsonPropertyName("tags")] public IList<string>? Tags { get; set; }
    /// <summary>How the person agreed to get your emails. Required for a new contact.</summary>
    [JsonPropertyName("consent_source")] public string? ConsentSource { get; set; }
}

/// <summary>Changes to a person. Only what you set is changed.</summary>
public sealed class UpdateContactParams
{
    private string? _locale;
    private bool _localeSet;

    /// <summary>A new address.</summary>
    [JsonPropertyName("email")] public string? Email { get; set; }
    /// <summary>First name.</summary>
    [JsonPropertyName("first_name")] public string? FirstName { get; set; }
    /// <summary>Last name.</summary>
    [JsonPropertyName("last_name")] public string? LastName { get; set; }
    /// <summary>Phone.</summary>
    [JsonPropertyName("phone")] public string? Phone { get; set; }

    /// <summary>The language for emails; setting it to null clears it.</summary>
    [JsonIgnore]
    public string? Locale { get => _locale; set { _locale = value; _localeSet = true; } }

    [JsonInclude, JsonPropertyName("locale")]
    internal ExplicitValue? LocaleJson => _localeSet ? new ExplicitValue(_locale) : null;

    /// <summary>Your own fields by key; a null value removes it.</summary>
    [JsonPropertyName("fields")] public IDictionary<string, object?>? Fields { get; set; }
    /// <summary>Lists to put the person on, by name.</summary>
    [JsonPropertyName("lists")] public IList<string>? Lists { get; set; }
    /// <summary>Tags to add.</summary>
    [JsonPropertyName("tags")] public IList<string>? Tags { get; set; }
    /// <summary>How the person agreed to get your emails.</summary>
    [JsonPropertyName("consent_source")] public string? ConsentSource { get; set; }
    /// <summary>Lists to take the person off, by name.</summary>
    [JsonPropertyName("remove_lists")] public IList<string>? RemoveLists { get; set; }
    /// <summary>Tags to remove.</summary>
    [JsonPropertyName("remove_tags")] public IList<string>? RemoveTags { get; set; }
    /// <summary><c>"unsubscribed"</c> unsubscribes the person from your newsletters.</summary>
    [JsonPropertyName("status")] public string? Status { get; set; }
}

/// <summary>A webhook from Lystok.</summary>
public sealed record WebhookEvent
{
    /// <summary>
    /// <c>email.sent</c>, <c>email.delivered</c>, <c>email.bounced</c>, <c>email.complained</c>,
    /// <c>email.failed</c>, <c>email.suppressed</c>, <c>email.opened</c>, <c>email.clicked</c> or
    /// <c>contact.unsubscribed</c>.
    /// </summary>
    [JsonPropertyName("type")] public required string Type { get; init; }
    /// <summary>When it happened.</summary>
    [JsonPropertyName("created_at")] public DateTimeOffset CreatedAt { get; init; }
    /// <summary>The event's details, such as <c>email_id</c>, <c>to</c> and <c>tags</c>.</summary>
    [JsonPropertyName("data")] public JsonElement Data { get; init; }
}

/// <summary>A value that is sent even when it is null (so null can clear it).</summary>
[JsonConverter(typeof(ExplicitValueConverter))]
internal sealed record ExplicitValue(string? Value);

internal sealed class ExplicitValueConverter : JsonConverter<ExplicitValue>
{
    public override ExplicitValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        new(reader.TokenType == JsonTokenType.Null ? null : reader.GetString());

    public override void Write(Utf8JsonWriter writer, ExplicitValue value, JsonSerializerOptions options)
    {
        if (value.Value is null)
            writer.WriteNullValue();
        else
            writer.WriteStringValue(value.Value);
    }
}
