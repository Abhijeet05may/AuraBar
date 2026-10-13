namespace AuraBar.Core.Abstractions;

/// <summary>Minimal application logger. Never pass secrets (API keys, request bodies) to it.</summary>
public interface IAppLogger
{
    /// <summary>Writes an informational line.</summary>
    void Info(string message);

    /// <summary>Writes a warning line.</summary>
    void Warn(string message, Exception? exception = null);

    /// <summary>Writes an error line.</summary>
    void Error(string message, Exception? exception = null);
}
