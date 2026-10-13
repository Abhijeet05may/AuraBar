using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using AuraBar.Core.Abstractions;
using AuraBar.Core.Json;
using AuraBar.Core.Models;
using Microsoft.Win32;

namespace AuraBar.Core.Services;

/// <summary>
/// The Today tab's small files under <c>%LOCALAPPDATA%\AuraBar</c>: <c>todos.json</c>,
/// <c>events.json</c> and <c>weather.json</c>. Each is read when the tab opens and written (to a
/// temporary file, then swapped in) when something changes.
/// </summary>
public sealed class TodayStore(IAppLogger? logger = null, string? directory = null)
{
    private readonly string _directory = directory ?? AppPaths.DataDirectory;

    /// <summary>The to-do list, in the user's order.</summary>
    public List<TodoItem> LoadTodos() => Load("todos.json", AppJsonContext.Default.ListTodoItem) ?? [];

    /// <inheritdoc cref="LoadTodos"/>
    public void SaveTodos(List<TodoItem> todos) => Save("todos.json", todos, AppJsonContext.Default.ListTodoItem);

    /// <summary>The local calendar.</summary>
    public List<CalendarEvent> LoadEvents() => Load("events.json", AppJsonContext.Default.ListCalendarEvent) ?? [];

    /// <inheritdoc cref="LoadEvents"/>
    public void SaveEvents(List<CalendarEvent> events) => Save("events.json", events, AppJsonContext.Default.ListCalendarEvent);

    /// <summary>The weather city, unit and last reading.</summary>
    public WeatherState LoadWeather() => Load("weather.json", AppJsonContext.Default.WeatherState) ?? new WeatherState();

    /// <inheritdoc cref="LoadWeather"/>
    public void SaveWeather(WeatherState weather) => Save("weather.json", weather, AppJsonContext.Default.WeatherState);

    private T? Load<T>(string name, JsonTypeInfo<T> info)
        where T : class
    {
        var path = Path.Combine(_directory, name);
        try
        {
            if (!File.Exists(path))
                return null;
            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize(stream, info);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Unreadable: start empty, but keep the file so nothing the user wrote is lost silently.
            logger?.Warn($"{name} could not be read; starting empty.", ex);
            try
            {
                File.Copy(path, path + ".bad", overwrite: true);
            }
            catch (Exception copy) when (copy is IOException or UnauthorizedAccessException)
            {
                // Nothing more to do.
            }

            return null;
        }
    }

    private void Save<T>(string name, T value, JsonTypeInfo<T> info)
    {
        var path = Path.Combine(_directory, name);
        try
        {
            Directory.CreateDirectory(_directory);
            var temp = path + ".tmp";
            using (var stream = File.Create(temp))
            using (var writer = new Utf8JsonWriter(stream, AppJsonContext.ReadableWriterOptions))
                JsonSerializer.Serialize(writer, value, info);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger?.Error($"{name} could not be saved.", ex);
        }
    }
}

/// <summary>
/// Current weather from Open-Meteo (https://open-meteo.com — free, no API key). Two requests exist:
/// finding a city's coordinates once, and the current conditions for those coordinates. The caller
/// keeps the reading for 30 minutes (<see cref="WeatherReading.IsFresh"/>) and asks again only then.
/// </summary>
public sealed class WeatherService(HttpClient? http = null)
{
    private static readonly Uri Geocoding = new("https://geocoding-api.open-meteo.com/v1/search");
    private static readonly Uri Forecast = new("https://api.open-meteo.com/v1/forecast");

    private readonly HttpClient _http = http ?? new HttpClient(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    })
    {
        Timeout = TimeSpan.FromSeconds(10),
    };

    /// <summary>Looks a city up by name. Returns <c>null</c> when nothing matches or the service cannot be reached.</summary>
    public async Task<WeatherLocation?> FindCityAsync(string name, CancellationToken cancellationToken = default)
    {
        name = name.Trim();
        if (name.Length == 0)
            return null;

        var uri = new Uri($"{Geocoding}?name={Uri.EscapeDataString(name)}&count=1&language=en&format=json");
        return await GetAsync(uri, ParseCity, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The current conditions at <paramref name="location"/>, or <c>null</c> when they cannot be fetched.</summary>
    public async Task<WeatherReading?> GetCurrentAsync(WeatherLocation location, CancellationToken cancellationToken = default)
    {
        var uri = new Uri(string.Create(
            CultureInfo.InvariantCulture,
            $"{Forecast}?latitude={location.Latitude:0.####}&longitude={location.Longitude:0.####}&current=temperature_2m,weather_code,is_day"));
        return await GetAsync(uri, root => ParseCurrent(root, DateTimeOffset.Now), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the geocoder's answer: <c>{"results":[{"name":…,"latitude":…,"longitude":…}]}</c>.</summary>
    public static WeatherLocation? ParseCity(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("results", out var results)
            || results.ValueKind != JsonValueKind.Array
            || results.GetArrayLength() == 0)
        {
            return null;
        }

        var first = results[0];
        return first.TryGetProperty("name", out var name)
            && first.TryGetProperty("latitude", out var latitude)
            && first.TryGetProperty("longitude", out var longitude)
            && latitude.TryGetDouble(out var lat)
            && longitude.TryGetDouble(out var lon)
                ? new WeatherLocation(name.GetString() ?? "", lat, lon)
                : null;
    }

    /// <summary>Reads the forecast's answer: <c>{"current":{"temperature_2m":…,"weather_code":…,"is_day":…}}</c>.</summary>
    public static WeatherReading? ParseCurrent(JsonElement root, DateTimeOffset fetchedAt)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("current", out var current)
            || !current.TryGetProperty("temperature_2m", out var temperature)
            || !temperature.TryGetDouble(out var celsius))
        {
            return null;
        }

        var code = current.TryGetProperty("weather_code", out var c) && c.TryGetInt32(out var value) ? value : -1;
        var isDay = !current.TryGetProperty("is_day", out var d) || !d.TryGetInt32(out var day) || day != 0;
        return new WeatherReading(celsius, code, isDay, fetchedAt);
    }

    private async Task<T?> GetAsync<T>(Uri uri, Func<JsonElement, T?> parse, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            return parse(document.RootElement);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or IOException)
        {
            return null; // offline, slow or an answer that is not JSON: the tile keeps what it had
        }
    }
}

/// <summary>Windows' regional preferences that the app's fixed (invariant) formatting does not pick up by itself.</summary>
public static class RegionalSettings
{
    /// <summary>Whether Windows is set to a 24-hour clock (Settings → Time &amp; language → Region).</summary>
    public static bool Uses24HourClock
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\International");
                // iTime: "0" = 12-hour (AM/PM), "1" = 24-hour.
                return key?.GetValue("iTime") as string != "0";
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                return true;
            }
        }
    }
}
