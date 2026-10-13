using System.Diagnostics;

namespace AuraBar.Core.Abstractions;

/// <summary>Helpers on top of <see cref="IAppLogger"/>.</summary>
public static class AppLoggerExtensions
{
    /// <summary>
    /// Logs only in Debug builds (calls are compiled out of Release). Used for the
    /// "Timer started/stopped" trail that the performance checklist asks for.
    /// </summary>
    [Conditional("DEBUG")]
    public static void Debug(this IAppLogger logger, string message) => logger.Info("[debug] " + message);
}
