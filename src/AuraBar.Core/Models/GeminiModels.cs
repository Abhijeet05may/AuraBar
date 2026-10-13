using System.Text.Json;
using AuraBar.Core.Json;
using AuraBar.Core.Services;

namespace AuraBar.Core.Models;

/// <summary>One message of a conversation.</summary>
/// <param name="Role">"user" or "model".</param>
/// <param name="Text">The message text.</param>
public sealed record ChatTurn(string Role, string Text)
{
    /// <summary>Role of what the person typed.</summary>
    public const string User = "user";

    /// <summary>Role of the assistant's answers.</summary>
    public const string Model = "model";
}

/// <summary>Everything needed for one request to Gemini.</summary>
/// <param name="ApiKey">The plain API key. Sent in a header only; never logged.</param>
/// <param name="Model">Model id, e.g. "gemini-3.6-flash" — always the user's setting.</param>
/// <param name="Turns">The conversation so far, ending with the new user message.</param>
/// <param name="SystemPrompt">Instruction for the assistant; empty uses the built-in one.</param>
/// <param name="UseSearch">Ground the answer with Google Search.</param>
public sealed record GeminiPrompt(string ApiKey, string Model, IReadOnlyList<ChatTurn> Turns, string SystemPrompt, bool UseSearch);

/// <summary>A web page the answer was grounded on.</summary>
/// <param name="Title">Page or site title.</param>
/// <param name="Uri">Link to open.</param>
public sealed record GeminiSource(string Title, string Uri);

/// <summary>Something that happened while an answer streamed in.</summary>
public abstract record GeminiStreamEvent
{
    /// <summary>More text for the answer.</summary>
    public sealed record TextDelta(string Text) : GeminiStreamEvent;

    /// <summary>The sources of a grounded answer (sent once, near the end).</summary>
    public sealed record Sources(IReadOnlyList<GeminiSource> Items) : GeminiStreamEvent;

    /// <summary>The answer is complete. <paramref name="FinishReason"/> is "STOP" for a normal end.</summary>
    public sealed record Completed(string? FinishReason) : GeminiStreamEvent;
}

/// <summary>Why a Gemini call failed, in terms the chat can act on.</summary>
public enum GeminiErrorKind
{
    /// <summary>The key is missing, wrong or not allowed (401 / 403) — open Settings.</summary>
    InvalidKey,

    /// <summary>The model id does not exist or is not available to this key (404).</summary>
    ModelNotFound,

    /// <summary>Too many requests (429) — try again in a moment.</summary>
    RateLimited,

    /// <summary>The request was rejected (400).</summary>
    BadRequest,

    /// <summary>Google's side failed (5xx).</summary>
    Server,

    /// <summary>No connection or DNS failure.</summary>
    Network,

    /// <summary>The model was reached but did not start answering, or went silent mid-answer.</summary>
    Timeout,

    /// <summary>The prompt or the answer was blocked by a safety filter.</summary>
    Blocked,
}

/// <summary>A failed Gemini call. <see cref="Exception.Message"/> is safe to show to the user.</summary>
public sealed class GeminiException(GeminiErrorKind kind, string message, Exception? inner = null)
    : Exception(message, inner)
{
    /// <summary>What went wrong.</summary>
    public GeminiErrorKind Kind { get; } = kind;

    /// <summary>
    /// Google's own explanation, when it sent one (for a quota error it names the limit that was
    /// hit). It never contains the API key or the conversation, so it is safe to show and to log.
    /// </summary>
    public string Detail { get; init; } = "";

    /// <summary>
    /// For <see cref="GeminiErrorKind.RateLimited"/>: true when the key has no allowance at all
    /// for what was asked (a limit of zero), so waiting will not help.
    /// </summary>
    public bool IsQuotaZero { get; init; }

    /// <summary>Builds the exception for a non-success HTTP response.</summary>
    public static GeminiException FromResponse(int statusCode, string body)
    {
        string? detail = null;
        string? status = null;
        try
        {
            var envelope = JsonSerializer.Deserialize(body, GeminiJsonContext.Default.GeminiErrorEnvelope);
            detail = envelope?.Error?.Message;
            status = envelope?.Error?.Status;
        }
        catch (JsonException)
        {
            // Not JSON (a proxy's HTML page, for example); the status code is all we have.
        }

        var mentionsKey = detail?.Contains("API key", StringComparison.OrdinalIgnoreCase) == true;
        var kind = statusCode switch
        {
            401 or 403 => GeminiErrorKind.InvalidKey,
            400 when mentionsKey => GeminiErrorKind.InvalidKey,
            404 => GeminiErrorKind.ModelNotFound,
            429 => GeminiErrorKind.RateLimited,
            >= 500 => GeminiErrorKind.Server,
            _ => GeminiErrorKind.BadRequest,
        };

        // A 429 is either "slow down" or "this key has no quota for that" — very different advice.
        var quotaZero = kind == GeminiErrorKind.RateLimited && detail is not null
            && (detail.Contains("limit: 0", StringComparison.OrdinalIgnoreCase)
                || detail.Contains("free_tier", StringComparison.OrdinalIgnoreCase)
                || detail.Contains("free tier", StringComparison.OrdinalIgnoreCase));
        var mentionsQuota = detail?.Contains("quota", StringComparison.OrdinalIgnoreCase) == true;

        var message = kind switch
        {
            GeminiErrorKind.InvalidKey => Loc.T("The Gemini API key was not accepted. Check it in Settings."),
            GeminiErrorKind.ModelNotFound => Loc.T("That model is not available. Choose another model in Settings."),
            GeminiErrorKind.RateLimited when quotaZero =>
                Loc.T("Your API key has no free quota for this model. Choose another model in Settings (Test key lists them), or turn on billing for the key."),
            GeminiErrorKind.RateLimited when mentionsQuota =>
                Loc.T("Your API key's quota for this model is used up for now. Try again later, or choose another model in Settings."),
            GeminiErrorKind.RateLimited => Loc.T("Too many requests right now. Try again in a moment."),
            GeminiErrorKind.Server => Loc.T("Gemini is having trouble at the moment. Try again shortly."),
            _ => string.IsNullOrWhiteSpace(detail) ? $"Gemini rejected the request ({statusCode})." : detail!,
        };
        _ = status;
        return new GeminiException(kind, message) { Detail = Shorten(detail), IsQuotaZero = quotaZero };
    }

    // Google's quota messages run to several lines of links; the first sentence or two is the point.
    private static string Shorten(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail))
            return "";
        var text = detail.ReplaceLineEndings(" ").Trim();
        var cut = text.IndexOf(" For more information", StringComparison.OrdinalIgnoreCase);
        if (cut > 0)
            text = text[..cut];
        return text.Length > 400 ? text[..400] + "…" : text;
    }
}

// ── Wire format (https://ai.google.dev/api/generate-content) ───────────────
// Property names are written in camelCase by GeminiJsonContext.

/// <summary>Body of <c>models/{model}:streamGenerateContent</c>.</summary>
internal sealed record GeminiRequest
{
    public GeminiContent? SystemInstruction { get; init; }

    public required IReadOnlyList<GeminiContent> Contents { get; init; }

    public IReadOnlyList<GeminiTool>? Tools { get; init; }
}

/// <summary>A message: a role and its parts.</summary>
internal sealed record GeminiContent
{
    public string? Role { get; init; }

    public IReadOnlyList<GeminiPart>? Parts { get; init; }
}

/// <summary>A piece of a message. Only text parts are used.</summary>
internal sealed record GeminiPart
{
    public string? Text { get; init; }

    /// <summary>True for the model's private reasoning, which is not shown.</summary>
    public bool? Thought { get; init; }
}

/// <summary>A tool the model may use; AuraBar only offers Google Search.</summary>
internal sealed record GeminiTool
{
    public GeminiGoogleSearch? GoogleSearch { get; init; }
}

/// <summary>Enables Grounding with Google Search (no options).</summary>
internal sealed record GeminiGoogleSearch;

/// <summary>One streamed <c>GenerateContentResponse</c>.</summary>
internal sealed record GeminiChunk
{
    public IReadOnlyList<GeminiCandidate>? Candidates { get; init; }

    public GeminiPromptFeedback? PromptFeedback { get; init; }

    public GeminiError? Error { get; init; }
}

internal sealed record GeminiCandidate
{
    public GeminiContent? Content { get; init; }

    public string? FinishReason { get; init; }

    public GeminiGroundingMetadata? GroundingMetadata { get; init; }
}

internal sealed record GeminiPromptFeedback
{
    public string? BlockReason { get; init; }
}

internal sealed record GeminiGroundingMetadata
{
    public IReadOnlyList<GeminiGroundingChunk>? GroundingChunks { get; init; }
}

internal sealed record GeminiGroundingChunk
{
    public GeminiWebSource? Web { get; init; }
}

internal sealed record GeminiWebSource
{
    public string? Uri { get; init; }

    public string? Title { get; init; }
}

internal sealed record GeminiErrorEnvelope
{
    public GeminiError? Error { get; init; }
}

internal sealed record GeminiError
{
    public int Code { get; init; }

    public string? Message { get; init; }

    public string? Status { get; init; }
}

/// <summary>Response of <c>GET /v1beta/models</c>.</summary>
internal sealed record GeminiModelList
{
    public IReadOnlyList<GeminiModelInfo>? Models { get; init; }

    public string? NextPageToken { get; init; }
}

internal sealed record GeminiModelInfo
{
    /// <summary>"models/gemini-3.6-flash".</summary>
    public string? Name { get; init; }

    public string? DisplayName { get; init; }

    public IReadOnlyList<string>? SupportedGenerationMethods { get; init; }
}
