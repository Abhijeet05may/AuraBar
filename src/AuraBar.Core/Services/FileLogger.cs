using System.Globalization;
using System.Text;
using AuraBar.Core.Abstractions;

namespace AuraBar.Core.Services;

/// <summary>
/// Tiny rolling file logger: appends to <c>aurabar.log</c> and, once the file passes the size cap,
/// moves it to <c>aurabar.log.1</c> (replacing the previous one). Logging never throws.
/// </summary>
public sealed class FileLogger : IAppLogger
{
    /// <summary>Default size cap (1 MB).</summary>
    public const long DefaultMaxBytes = 1024 * 1024;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Lock _gate = new();
    private readonly string _directory;
    private readonly long _maxBytes;

    /// <summary>Creates a logger writing into <paramref name="directory"/>.</summary>
    public FileLogger(string directory, long maxBytes = DefaultMaxBytes)
    {
        _directory = directory;
        _maxBytes = maxBytes;
        FilePath = Path.Combine(directory, "aurabar.log");
    }

    /// <summary>Full path of the active log file.</summary>
    public string FilePath { get; }

    /// <summary>Full path of the rolled-over log file.</summary>
    public string ArchivePath => FilePath + ".1";

    /// <inheritdoc />
    public void Info(string message) => Write("INF", message, null);

    /// <inheritdoc />
    public void Warn(string message, Exception? exception = null) => Write("WRN", message, exception);

    /// <inheritdoc />
    public void Error(string message, Exception? exception = null) => Write("ERR", message, exception);

    private void Write(string level, string message, Exception? exception)
    {
        var line = new StringBuilder(128)
            .Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture))
            .Append(" [").Append(level).Append("] ")
            .Append(message);
        if (exception is not null)
            line.AppendLine().Append(exception);
        line.AppendLine();

        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(_directory);
                var file = new FileInfo(FilePath);
                if (file.Exists && file.Length >= _maxBytes)
                    File.Move(FilePath, ArchivePath, overwrite: true);
                File.AppendAllText(FilePath, line.ToString(), Utf8NoBom);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A logger that cannot write must not take the app down with it.
            }
        }
    }
}
