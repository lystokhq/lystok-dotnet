using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lystok;

/// <summary>
/// Every failure of a Lystok API call. <see cref="Status"/> is the HTTP status, or 0 when no
/// answer came (<see cref="Code"/> is then <c>timeout</c> or <c>connection_error</c>).
/// </summary>
public sealed class LystokException : Exception
{
    /// <summary>Creates the exception; the library makes these for you.</summary>
    public LystokException(
        int status,
        string code,
        string message,
        IReadOnlyDictionary<string, JsonElement>? @params = null,
        IReadOnlyList<ValidationIssue>? issues = null,
        string? requestId = null,
        TimeSpan? retryAfter = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Status = status;
        Code = code;
        Params = @params;
        Issues = issues;
        RequestId = requestId;
        RetryAfter = retryAfter;
    }

    /// <summary>400, 401, 403, 404, 409, 429, 5xx — or 0 when no answer came.</summary>
    public int Status { get; }

    /// <summary><c>validation</c>, <c>not_found</c>, <c>plan_limit</c>, <c>access_ended</c>, <c>rate_limited</c>, <c>timeout</c>, <c>connection_error</c>, …</summary>
    public string Code { get; }

    /// <summary>Values behind the message, such as a limit.</summary>
    public IReadOnlyDictionary<string, JsonElement>? Params { get; }

    /// <summary>Field problems of a validation error.</summary>
    public IReadOnlyList<ValidationIssue>? Issues { get; }

    /// <summary>Quote it when you write to support.</summary>
    public string? RequestId { get; }

    /// <summary>How long the API asked to wait before trying again.</summary>
    public TimeSpan? RetryAfter { get; }
}

/// <summary>One field problem of a validation error.</summary>
public sealed record ValidationIssue(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("message")] string Message);

/// <summary>A webhook whose signature or timestamp is wrong: answer it with 401 and do not trust it.</summary>
public sealed class WebhookVerificationException : Exception
{
    /// <summary>Creates the exception.</summary>
    public WebhookVerificationException(string message) : base(message) { }
}
