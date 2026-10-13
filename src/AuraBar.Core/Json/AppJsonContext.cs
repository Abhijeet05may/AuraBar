using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AuraBar.Core.Models;

namespace AuraBar.Core.Json;

/// <summary>Source-generated serializer metadata — no reflection-based JSON anywhere in the app.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    WriteIndented = true,
    UseStringEnumConverter = true,
    ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(JsonObject))]
[JsonSerializable(typeof(List<TodoItem>))]
[JsonSerializable(typeof(List<CalendarEvent>))]
[JsonSerializable(typeof(WeatherState))]
[JsonSerializable(typeof(List<ClipItem>))]
[JsonSerializable(typeof(AppCache))]
public sealed partial class AppJsonContext : JsonSerializerContext
{
    /// <summary>
    /// Writer options for files a user may open and edit: indented, with characters such as '+'
    /// and non-ASCII paths written literally instead of as \uXXXX escapes.
    /// </summary>
    public static JsonWriterOptions ReadableWriterOptions { get; } = new()
    {
        Indented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}
