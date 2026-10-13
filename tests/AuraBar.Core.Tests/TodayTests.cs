using System.Text.Json;
using AuraBar.Core.Models;
using AuraBar.Core.Services;

namespace AuraBar.Core.Tests;

public sealed class TodayTests
{
    private static readonly DateTime Now = new(2026, 10, 13, 20, 47, 0); // a Tuesday

    [Fact]
    public void Week_starts_on_monday_and_contains_the_day()
    {
        var week = TodayMath.WeekOf(Now);

        Assert.Equal(7, week.Count);
        Assert.Equal(new DateTime(2026, 10, 12), week[0]);
        Assert.Equal(DayOfWeek.Monday, week[0].DayOfWeek);
        Assert.Equal(new DateTime(2026, 10, 18), week[6]);
        Assert.Equal("Oct 12 – 18", TodayMath.WeekRange(week));

        // A Sunday belongs to the week that began the Monday before.
        Assert.Equal(new DateTime(2026, 10, 12), TodayMath.WeekOf(new DateTime(2026, 10, 18))[0]);
        Assert.Equal("Sep 28 – Oct 4", TodayMath.WeekRange(TodayMath.WeekOf(new DateTime(2026, 10, 1))));
    }

    [Fact]
    public void Next_event_is_the_first_one_still_ahead()
    {
        CalendarEvent[] events =
        [
            new() { Title = "Past", Start = Now.AddHours(-2) },
            new() { Title = "Viva", Start = new DateTime(2026, 10, 14, 11, 0, 0) },
            new() { Title = "Later", Start = new DateTime(2026, 10, 16, 9, 0, 0) },
        ];

        var next = TodayMath.NextEvent(events, Now);

        Assert.Equal("Viva", next?.Title);
        Assert.Equal("Tomorrow · 11:00 AM", TodayMath.WhenLabel(next!.Start, Now, use24Hour: false));
        Assert.Equal("Tomorrow · 11:00", TodayMath.WhenLabel(next.Start, Now, use24Hour: true));
        Assert.Equal("in 14 h", TodayMath.Relative(next.Start, Now));
        Assert.Null(TodayMath.NextEvent(events, Now.AddDays(30)));

        // A day's row prefers what is still to come, and falls back to what already happened.
        Assert.Equal("Later", TodayMath.EventOn(events, new DateTime(2026, 10, 16), Now)?.Title);
        Assert.Equal("Past", TodayMath.EventOn(events, Now, Now)?.Title);
        Assert.Null(TodayMath.EventOn(events, new DateTime(2026, 10, 15), Now));
    }

    [Theory]
    [InlineData(0, 0, "now")]
    [InlineData(0, 25, "in 25 min")]
    [InlineData(3, 0, "in 3 h")]
    [InlineData(72, 0, "in 3 d")]
    [InlineData(-5, 0, "earlier")]
    public void Relative_time_reads_naturally(int hours, int minutes, string expected) =>
        Assert.Equal(expected, TodayMath.Relative(Now.AddHours(hours).AddMinutes(minutes), Now));

    [Theory]
    [InlineData("11", 11, 0)]
    [InlineData("11:30", 11, 30)]
    [InlineData("1130", 11, 30)]
    [InlineData("9.15", 9, 15)]
    [InlineData("2pm", 14, 0)]
    [InlineData("11:30 PM", 23, 30)]
    [InlineData("12 am", 0, 0)]
    [InlineData("12pm", 12, 0)]
    [InlineData("23:00", 23, 0)]
    public void Times_are_read_as_people_type_them(string text, int hour, int minute)
    {
        Assert.True(TodayMath.TryParseTime(text, out var time));
        Assert.Equal(new TimeSpan(hour, minute, 0), time);
    }

    [Theory]
    [InlineData("")]
    [InlineData("soon")]
    [InlineData("25:00")]
    [InlineData("11:75")]
    [InlineData("13pm")]
    [InlineData("-3")]
    public void Nonsense_is_not_a_time(string text) => Assert.False(TodayMath.TryParseTime(text, out _));

    [Fact]
    public void Done_todos_sink_to_the_bottom_and_are_counted()
    {
        TodoItem[] todos =
        [
            new() { Text = "Submit OS assignment", Done = true },
            new() { Text = "Call Rahul" },
            new() { Text = "Buy printer ink" },
            new() { Text = "Old chore", Done = true },
        ];

        Assert.Equal(
            ["Call Rahul", "Buy printer ink", "Submit OS assignment", "Old chore"],
            TodayMath.Ordered(todos).Select(t => t.Text));
        Assert.Equal("2 / 4", TodayMath.Counter(todos));
    }

    [Fact]
    public void Focus_timer_is_computed_from_its_start_not_from_ticks()
    {
        var start = new DateTimeOffset(2026, 10, 13, 20, 0, 0, TimeSpan.Zero);
        var timer = new FocusTimer();
        timer.SetTotal(TimeSpan.FromMinutes(60));
        Assert.Equal(TimeSpan.FromMinutes(60), timer.Remaining(start)); // idle shows the whole length

        timer.Start(start);
        Assert.True(timer.IsRunning);
        Assert.Equal(start.AddMinutes(60), timer.EndsAt);

        // Looked at only once, an hour minus a second later: still exact.
        Assert.Equal(TimeSpan.FromSeconds(1), timer.Remaining(start.AddMinutes(60).AddSeconds(-1)));
        Assert.False(timer.IsFinished(start.AddMinutes(59)));
        Assert.True(timer.IsFinished(start.AddMinutes(60)));
        Assert.Equal(TimeSpan.Zero, timer.Remaining(start.AddHours(5)));
        Assert.Equal(0.5, timer.RemainingShare(start.AddMinutes(30)), 6);
    }

    [Fact]
    public void Focus_timer_pauses_resumes_and_resets()
    {
        var start = new DateTimeOffset(2026, 10, 13, 20, 0, 0, TimeSpan.Zero);
        var timer = new FocusTimer();
        timer.SetTotal(TimeSpan.FromMinutes(25));
        timer.Start(start);

        timer.Pause(start.AddMinutes(10));
        Assert.True(timer.IsPaused);
        Assert.Null(timer.EndsAt);
        Assert.Equal(TimeSpan.FromMinutes(15), timer.Remaining(start.AddHours(3))); // time does not pass while paused

        timer.SetTotal(TimeSpan.FromMinutes(5)); // ignored mid-run
        Assert.Equal(TimeSpan.FromMinutes(25), timer.Total);

        timer.Resume(start.AddHours(3));
        Assert.Equal(start.AddHours(3).AddMinutes(15), timer.EndsAt);

        timer.Reset();
        Assert.False(timer.IsRunning);
        Assert.False(timer.IsPaused);
        Assert.Equal(TimeSpan.FromMinutes(25), timer.Remaining(start));
    }

    [Fact]
    public void Open_meteo_answers_are_parsed()
    {
        // Recorded from the live API (trimmed).
        using var city = JsonDocument.Parse(
            """{"results":[{"id":1261481,"name":"New Delhi","latitude":28.62137,"longitude":77.2148,"country":"India"}],"generationtime_ms":0.77}""");
        using var current = JsonDocument.Parse(
            """{"latitude":28.6,"current_units":{"temperature_2m":"°C"},"current":{"time":"2026-10-12T23:45","interval":900,"temperature_2m":29.4,"weather_code":0,"is_day":0}}""");
        using var error = JsonDocument.Parse("""{"reason":"Latitude must be in range of -90 to 90°.","error":true}""");
        using var noMatch = JsonDocument.Parse("""{"generationtime_ms":0.2}""");
        var at = new DateTimeOffset(2026, 10, 13, 5, 15, 0, TimeSpan.Zero);

        Assert.Equal(new WeatherLocation("New Delhi", 28.62137, 77.2148), WeatherService.ParseCity(city.RootElement));
        Assert.Null(WeatherService.ParseCity(noMatch.RootElement));

        var reading = WeatherService.ParseCurrent(current.RootElement, at);
        Assert.Equal(new WeatherReading(29.4, 0, false, at), reading);
        Assert.Null(WeatherService.ParseCurrent(error.RootElement, at));

        Assert.Equal("29°C", reading!.Format(fahrenheit: false));
        Assert.Equal("85°F", reading.Format(fahrenheit: true));
        Assert.Equal(("Clear", "moon"), WeatherCodes.Describe(reading.Code, reading.IsDay));
        Assert.Equal(("Rain", "rain"), WeatherCodes.Describe(63, isDay: true));
        Assert.Equal(("Thunderstorm", "bolt"), WeatherCodes.Describe(95, isDay: true));
    }

    [Fact]
    public void Weather_is_reused_for_thirty_minutes()
    {
        var at = new DateTimeOffset(2026, 10, 13, 20, 0, 0, TimeSpan.Zero);
        var reading = new WeatherReading(29, 0, true, at);

        Assert.True(reading.IsFresh(at.AddMinutes(29)));
        Assert.False(reading.IsFresh(at.AddMinutes(30)));
        Assert.False(reading.IsFresh(at.AddMinutes(-5))); // the clock was set back: do not trust it
    }

    [Fact]
    public void Today_files_round_trip_and_survive_a_corrupt_file()
    {
        using var temp = new TempDirectory();
        var store = new TodayStore(directory: temp.Path);

        Assert.Empty(store.LoadTodos());
        store.SaveTodos([new TodoItem { Text = "Gym — leg day" }, new TodoItem { Text = "Done", Done = true }]);
        store.SaveEvents([new CalendarEvent { Title = "DBMS viva — Lab 3", Start = new DateTime(2026, 10, 14, 11, 0, 0) }]);
        store.SaveWeather(new WeatherState { Location = new WeatherLocation("New Delhi", 28.6, 77.2), Fahrenheit = true });

        var again = new TodayStore(directory: temp.Path);
        Assert.Equal(["Gym — leg day", "Done"], again.LoadTodos().Select(t => t.Text));
        Assert.Equal(new DateTime(2026, 10, 14, 11, 0, 0), again.LoadEvents().Single().Start);
        Assert.Equal("New Delhi", again.LoadWeather().Location?.City);
        Assert.True(again.LoadWeather().Fahrenheit);
        Assert.Contains("Gym — leg day", File.ReadAllText(Path.Combine(temp.Path, "todos.json"))); // written readably, not \u-escaped

        File.WriteAllText(Path.Combine(temp.Path, "todos.json"), "{ not json");
        Assert.Empty(again.LoadTodos());
        Assert.True(File.Exists(Path.Combine(temp.Path, "todos.json.bad")));
    }
}
