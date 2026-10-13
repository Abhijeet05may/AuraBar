using System.Text.Json.Serialization;
using AuraBar.Core.Models;

namespace AuraBar.Core.Json;

/// <summary>Source-generated JSON metadata for the Gemini REST API (camelCase, nulls omitted).</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(GeminiRequest))]
[JsonSerializable(typeof(GeminiChunk))]
[JsonSerializable(typeof(GeminiErrorEnvelope))]
[JsonSerializable(typeof(GeminiModelList))]
internal sealed partial class GeminiJsonContext : JsonSerializerContext;
