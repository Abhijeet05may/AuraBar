using System.Globalization;
using AuraBar.Core.Services;

namespace AuraBar.Core.Models;

/// <summary>One line of the to-do list (<c>todos.json</c>).</summary>
public sealed record TodoItem
{
    /// <summary>Stable id.</summary>
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    /// <summary>What to do.</summary>
    public string Text { get; init; } = "";

    /// <summary>Ticked off.</summary>
    public bool Done { get; init; }
}

/// <summary>A local calendar event (<c>events.json</c>).</summary>
public sealed record CalendarEvent
{
    /// <summary>Stable id.</summary>
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    /// <summary>What it is.</summary>
    public string Title { get; init; } = "";

    /// <summary>When it starts (local time).</summary>
    public DateTime Start { get; init; }
}

/// <summary>The place the weather is shown for.</summary>
/// <param name="City">Name as the geocoder returned it ("New Delhi").</param>
/// <param name="Latitude">Degrees north.</param>
/// <param name="Longitude">Degrees east.</param>
public sealed record WeatherLocation(string City, double Latitude, double Longitude);

/// <summary>Current weather at one moment.</summary>
/// <param name="Celsius">Air temperature in °C.</param>
/// <param name="Code">WMO weather code.</param>
/// <param name="IsDay">Whether the sun is up there.</param>
/// <param name="FetchedAt">When it was fetched, for the 30-minute cache.</param>
public sealed record WeatherReading(double Celsius, int Code, bool IsDay, DateTimeOffset FetchedAt)
{
    /// <summary>How long a reading is shown before a new one is fetched.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(30);

    /// <summary>Whether this reading is still recent enough at <paramref name="now"/> — then no request is made.</summary>
    public bool IsFresh(DateTimeOffset now) => now >= FetchedAt && now - FetchedAt < MaxAge;

    /// <summary>"29°C" or "84°F".</summary>
    public string Format(bool fahrenheit) => fahrenheit
        ? string.Create(CultureInfo.InvariantCulture, $"{Math.Round(Celsius * 9 / 5 + 32):0}°F")
        : string.Create(CultureInfo.InvariantCulture, $"{Math.Round(Celsius):0}°C");
}

/// <summary>What the weather tile remembers between runs (<c>weather.json</c>).</summary>
public sealed record WeatherState
{
    /// <summary>The chosen city; <c>null</c> until the user sets one.</summary>
    public WeatherLocation? Location { get; init; }

    /// <summary>The last reading for that city.</summary>
    public WeatherReading? Reading { get; init; }

    /// <summary>Show °F instead of °C.</summary>
    public bool Fahrenheit { get; init; }
}

/// <summary>WMO weather codes (as Open-Meteo reports them) as words and an icon.</summary>
public static class WeatherCodes
{
    /// <summary>"Clear" + "sun" / "moon", "Rain" + "rain"… Unknown codes read as "Cloudy".</summary>
    public static (string Text, string Icon) Describe(int code, bool isDay) => code switch
    {
        0 => (Loc.T("Clear"), isDay ? "sun" : "moon"),
        1 => (Loc.T("Mostly clear"), isDay ? "sun" : "moon"),
        2 => (Loc.T("Partly cloudy"), "cloud"),
        3 => (Loc.T("Overcast"), "cloud"),
        45 or 48 => (Loc.T("Fog"), "cloud"),
        >= 51 and <= 57 => (Loc.T("Drizzle"), "rain"),
        >= 61 and <= 67 => (Loc.T("Rain"), "rain"),
        >= 71 and <= 77 => (Loc.T("Snow"), "snow"),
        >= 80 and <= 82 => (Loc.T("Showers"), "rain"),
        85 or 86 => (Loc.T("Snow showers"), "snow"),
        >= 95 and <= 99 => (Loc.T("Thunderstorm"), "bolt"),
        _ => (Loc.T("Cloudy"), "cloud"),
    };
}

/// <summary>Date and list logic of the Today tab, kept free of UI so it can be tested.</summary>
public static class TodayMath
{
    /// <summary>The seven days, Monday first, of the week <paramref name="day"/> is in.</summary>
    public static IReadOnlyList<DateTime> WeekOf(DateTime day)
    {
        var monday = day.Date.AddDays(-(((int)day.DayOfWeek + 6) % 7));
        return [.. Enumerable.Range(0, 7).Select(i => monday.AddDays(i))];
    }

    /// <summary>"Oct 12 – 18", or "Sep 29 – Oct 5" across a month end.</summary>
    public static string WeekRange(IReadOnlyList<DateTime> week)
    {
        var (first, last) = (week[0], week[^1]);
        return first.Month == last.Month
            ? string.Create(CultureInfo.InvariantCulture, $"{Loc.Date(first, "MMM d")} – {last:%d}")
            : $"{Loc.Date(first, "MMM d")} – {Loc.Date(last, "MMM d")}";
    }

    /// <summary>The first event that has not started yet, or <c>null</c>.</summary>
    public static CalendarEvent? NextEvent(IEnumerable<CalendarEvent> events, DateTime now) =>
        events.Where(e => e.Start >= now).OrderBy(e => e.Start).FirstOrDefault();

    /// <summary>The first event on <paramref name="day"/> — a coming one if there is one, else the last past one.</summary>
    public static CalendarEvent? EventOn(IEnumerable<CalendarEvent> events, DateTime day, DateTime now)
    {
        var onDay = events.Where(e => e.Start.Date == day.Date).OrderBy(e => e.Start).ToList();
        return onDay.FirstOrDefault(e => e.Start >= now) ?? onDay.LastOrDefault();
    }

    /// <summary>"Today · 11:00 AM", "Tomorrow · 23:00", "Thu 15 Oct · 9:30 AM".</summary>
    public static string WhenLabel(DateTime start, DateTime now, bool use24Hour)
    {
        var days = (start.Date - now.Date).Days;
        var day = days switch
        {
            0 => Loc.T("Today"),
            1 => Loc.T("Tomorrow"),
            -1 => Loc.T("Yesterday"),
            _ => Loc.Date(start, "ddd d MMM"),
        };
        return $"{day} · {FormatTime(start, use24Hour)}";
    }

    /// <summary>"11:00 AM" or "23:00".</summary>
    public static string FormatTime(DateTime time, bool use24Hour) =>
        time.ToString(use24Hour ? "HH:mm" : "h:mm tt", CultureInfo.InvariantCulture);

    /// <summary>"in 25 min", "in 14 h", "in 3 d", "now"; "earlier" for something already past.</summary>
    public static string Relative(DateTime start, DateTime now)
    {
        var left = start - now;
        if (left < TimeSpan.FromMinutes(-1))
            return "earlier";
        if (left < TimeSpan.FromMinutes(1))
            return "now";
        if (left < TimeSpan.FromHours(1))
            return string.Create(CultureInfo.InvariantCulture, $"in {Math.Round(left.TotalMinutes):0} min");
        if (left < TimeSpan.FromHours(48))
            return string.Create(CultureInfo.InvariantCulture, $"in {Math.Round(left.TotalHours):0} h");
        return string.Create(CultureInfo.InvariantCulture, $"in {Math.Round(left.TotalDays):0} d");
    }

    /// <summary>
    /// Reads a time as people type it: "11", "11:30", "1130", "9.15", "2pm", "11:30 PM", "23:00".
    /// </summary>
    public static bool TryParseTime(string? text, out TimeSpan time)
    {
        time = default;
        var s = (text ?? "").Trim().ToLowerInvariant().Replace(" ", "", StringComparison.Ordinal);
        if (s.Length == 0)
            return false;

        bool? pm = null;
        if (s.EndsWith("am", StringComparison.Ordinal) || s.EndsWith("pm", StringComparison.Ordinal))
        {
            pm = s[^2] == 'p';
            s = s[..^2];
        }

        s = s.Replace('.', ':');
        int hour, minute;
        var colon = s.IndexOf(':', StringComparison.Ordinal);
        if (colon >= 0)
        {
            if (!int.TryParse(s[..colon], NumberStyles.None, CultureInfo.InvariantCulture, out hour)
                || !int.TryParse(s[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out minute))
            {
                return false;
            }
        }
        else if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var digits))
        {
            return false;
        }
        else
        {
            // "9" and "11" are hours; "930" and "1130" are hour + minutes.
            (hour, minute) = s.Length <= 2 ? (digits, 0) : (digits / 100, digits % 100);
        }

        if (pm is not null)
        {
            if (hour is < 1 or > 12)
                return false;
            hour = hour % 12 + (pm.Value ? 12 : 0);
        }

        if (hour is < 0 or > 23 || minute is < 0 or > 59)
            return false;
        time = new TimeSpan(hour, minute, 0);
        return true;
    }

    /// <summary>The list as shown: open items first, done ones at the bottom, each group in its own order.</summary>
    public static IReadOnlyList<TodoItem> Ordered(IEnumerable<TodoItem> todos)
    {
        var all = todos.ToList();
        return [.. all.Where(t => !t.Done), .. all.Where(t => t.Done)];
    }

    /// <summary>"1 / 4": done of all.</summary>
    public static string Counter(IReadOnlyCollection<TodoItem> todos) =>
        string.Create(CultureInfo.InvariantCulture, $"{todos.Count(t => t.Done)} / {todos.Count}");
}

/// <summary>
/// The focus timer's bookkeeping. It never counts ticks: what is left is always computed from the
/// moment it was started, so it stays exact however irregularly it is looked at.
/// </summary>
public sealed class FocusTimer
{
    private DateTimeOffset? _endsAt;      // set while running
    private TimeSpan _pausedRemaining;    // what was left when it was paused

    /// <summary>The length chosen for the current (or next) run.</summary>
    public TimeSpan Total { get; private set; } = TimeSpan.FromMinutes(25);

    /// <summary>Counting down right now.</summary>
    public bool IsRunning => _endsAt is not null;

    /// <summary>Stopped part-way; <see cref="Resume"/> continues it.</summary>
    public bool IsPaused => _endsAt is null && _pausedRemaining > TimeSpan.Zero;

    /// <summary>When a running timer reaches zero; <c>null</c> when it is not running.</summary>
    public DateTimeOffset? EndsAt => _endsAt;

    /// <summary>Chooses the length. Only while idle — a run in progress keeps its own.</summary>
    public void SetTotal(TimeSpan total)
    {
        if (!IsRunning && !IsPaused && total > TimeSpan.Zero)
            Total = total;
    }

    /// <summary>Starts a fresh run of <see cref="Total"/>.</summary>
    public void Start(DateTimeOffset now)
    {
        _pausedRemaining = TimeSpan.Zero;
        _endsAt = now + Total;
    }

    /// <summary>Stops the clock and remembers what was left.</summary>
    public void Pause(DateTimeOffset now)
    {
        if (!IsRunning)
            return;
        _pausedRemaining = Remaining(now);
        _endsAt = null;
    }

    /// <summary>Continues a paused run.</summary>
    public void Resume(DateTimeOffset now)
    {
        if (!IsPaused)
            return;
        _endsAt = now + _pausedRemaining;
        _pausedRemaining = TimeSpan.Zero;
    }

    /// <summary>Back to idle, ready for a fresh run.</summary>
    public void Reset()
    {
        _endsAt = null;
        _pausedRemaining = TimeSpan.Zero;
    }

    /// <summary>Time left at <paramref name="now"/>: the whole length while idle, never below zero.</summary>
    public TimeSpan Remaining(DateTimeOffset now)
    {
        if (_endsAt is { } endsAt)
            return endsAt > now ? endsAt - now : TimeSpan.Zero;
        return IsPaused ? _pausedRemaining : Total;
    }

    /// <summary>Share of the run still ahead, 1 (just started / idle) down to 0 (done).</summary>
    public double RemainingShare(DateTimeOffset now) =>
        Total > TimeSpan.Zero ? Math.Clamp(Remaining(now) / Total, 0, 1) : 0;

    /// <summary>A running timer that has reached zero.</summary>
    public bool IsFinished(DateTimeOffset now) => _endsAt is { } endsAt && now >= endsAt;
}
