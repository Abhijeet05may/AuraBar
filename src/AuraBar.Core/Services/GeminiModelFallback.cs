using AuraBar.Core.Models;

namespace AuraBar.Core.Services;

/// <summary>
/// Keeps a chat going when the chosen model cannot answer: decides which errors are worth trying
/// another model for, which model to try next (from the list the API gives for the key — no model
/// id is built in), and remembers the one that worked so the next messages start there instead of
/// failing first each time.
/// </summary>
public sealed class GeminiModelFallback
{
    /// <summary>How many models are tried for one message, the chosen one included.</summary>
    public const int MaxAttempts = 4;

    /// <summary>How long a stand-in model is used before the chosen one is given another chance.</summary>
    public static readonly TimeSpan StickFor = TimeSpan.FromMinutes(10);

    private string _chosen = "";
    private string _standIn = "";
    private DateTimeOffset _until;

    /// <summary>
    /// True when another model may well succeed where this one failed: the model is overloaded,
    /// not answering, over its quota, or gone. A bad key or no network would fail everywhere.
    /// </summary>
    public static bool ShouldSwitch(GeminiException error) =>
        error.Kind is GeminiErrorKind.Server or GeminiErrorKind.Timeout or GeminiErrorKind.RateLimited or GeminiErrorKind.ModelNotFound;

    /// <summary>"is busy" / "is not responding" / "is over its quota" / "is not available" — why a model was left.</summary>
    public static string Reason(GeminiErrorKind kind) => kind switch
    {
        GeminiErrorKind.RateLimited => Loc.T("is over its quota"),
        GeminiErrorKind.ModelNotFound => Loc.T("is not available"),
        GeminiErrorKind.Timeout => Loc.T("is not responding"),
        _ => Loc.T("is busy"),
    };

    /// <summary>
    /// The model to try after <paramref name="tried"/>: the chosen one if it has not had its turn,
    /// then the others the key may use — stable models before previews. <c>null</c> when there is
    /// nothing left or enough has been tried.
    /// </summary>
    public static string? Next(string chosen, IReadOnlyList<string> available, IReadOnlyCollection<string> tried)
    {
        if (tried.Count >= MaxAttempts)
            return null;

        var candidates = new[] { chosen }
            .Concat(available.Where(m => !IsPreview(m)))
            .Concat(available.Where(IsPreview));
        foreach (var candidate in candidates)
        {
            if (candidate.Length > 0 && !tried.Contains(candidate, StringComparer.OrdinalIgnoreCase))
                return candidate;
        }

        return null;
    }

    /// <summary>The model a new message starts with: the stand-in while it is fresh, else the chosen one.</summary>
    public string Start(string chosen, DateTimeOffset now) =>
        _standIn.Length > 0 && now < _until && string.Equals(chosen, _chosen, StringComparison.OrdinalIgnoreCase)
            ? _standIn
            : chosen;

    /// <summary>Records which model answered. The chosen one answering ends any stand-in.</summary>
    public void Remember(string chosen, string answeredBy, DateTimeOffset now)
    {
        if (string.Equals(chosen, answeredBy, StringComparison.OrdinalIgnoreCase))
        {
            _standIn = "";
            return;
        }

        // A stand-in already in use keeps its original deadline, so the chosen model is retried in time.
        if (!string.Equals(_standIn, answeredBy, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(_chosen, chosen, StringComparison.OrdinalIgnoreCase)
            || now >= _until)
        {
            _until = now + StickFor;
        }

        _chosen = chosen;
        _standIn = answeredBy;
    }

    private static bool IsPreview(string model) =>
        model.Contains("preview", StringComparison.OrdinalIgnoreCase)
        || model.Contains("exp", StringComparison.OrdinalIgnoreCase);
}
