using System.Collections.ObjectModel;
using System.Globalization;
using AuraBar.App.Shell;
using AuraBar.Core.Abstractions;
using AuraBar.Core.Models;
using AuraBar.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;

namespace AuraBar.App.ViewModels;

/// <summary>One day of the week strip.</summary>
/// <param name="Date">The day.</param>
/// <param name="Name">"Mon".</param>
/// <param name="Number">"12".</param>
/// <param name="IsToday">Drawn solid accent.</param>
/// <param name="IsSelected">The day the event row is showing (outlined).</param>
/// <param name="HasEvents">Shows a dot.</param>
public sealed record DayCell(DateTime Date, string Name, string Number, bool IsToday, bool IsSelected, bool HasEvents)
{
    /// <summary>Not today: the plain look.</summary>
    public bool IsPlain => !IsToday;

    /// <summary>"Monday 12 October" for screen readers.</summary>
    public string FullName => Date.ToString("dddd d MMMM", CultureInfo.InvariantCulture);
}

/// <summary>One line of the to-do list.</summary>
public sealed record TodoRow(string Id, string Text, bool Done)
{
    public bool IsOpen => !Done;
}

/// <summary>
/// Today tab: clock, weather, this week with the next event, the focus timer and the to-do list.
/// While the tab is visible it wakes once a minute for the clock and — only while the focus timer
/// runs — once a second for the ring. The weather is fetched when the tab opens and its last
/// reading is older than 30 minutes; never otherwise.
/// </summary>
public sealed partial class TodayViewModel : ObservableObject
{
    private readonly TodayStore _store;
    private readonly WeatherService _weatherService;
    private readonly FocusTimerService _focus;
    private readonly PanelHost _host;
    private readonly IAppLogger _logger;
    private readonly DispatcherQueueTimer _clockTimer;
    private readonly DispatcherQueueTimer _focusTimer;
    private List<TodoItem> _todos = [];
    private List<CalendarEvent> _events = [];
    private WeatherState _weather = new();
    private DateTime? _selectedDay;
    private bool _use24Hour = true;
    private bool _active;
    private int _session;

    internal TodayViewModel(
        TodayStore store,
        WeatherService weatherService,
        FocusTimerService focus,
        PanelHost host,
        IAppLogger logger)
    {
        _store = store;
        _weatherService = weatherService;
        _focus = focus;
        _host = host;
        _logger = logger;

        var dispatcher = DispatcherQueue.GetForCurrentThread();
        _clockTimer = dispatcher.CreateTimer();
        _clockTimer.IsRepeating = false;
        _clockTimer.Tick += (_, _) => UpdateClock();

        _focusTimer = dispatcher.CreateTimer();
        _focusTimer.Interval = TimeSpan.FromSeconds(1);
        _focusTimer.Tick += (_, _) => UpdateFocus();

        _focus.Changed += (_, _) =>
        {
            if (_active)
                UpdateFocus();
        };
    }

    public ObservableCollection<DayCell> Days { get; } = [];

    public ObservableCollection<TodoRow> Todos { get; } = [];

    // ── Clock ───────────────────────────────────────────────────────────────

    [ObservableProperty]
    public partial string HourText { get; set; } = "";

    [ObservableProperty]
    public partial string MinuteText { get; set; } = "";

    /// <summary>"Tue 13 Oct", or "PM · Tue 13 Oct" on a 12-hour clock.</summary>
    [ObservableProperty]
    public partial string DateText { get; set; } = "";

    // ── Weather ─────────────────────────────────────────────────────────────

    [ObservableProperty]
    public partial string WeatherIcon { get; set; } = "cloud";

    /// <summary>"29°C"; "—" until there is a reading.</summary>
    [ObservableProperty]
    public partial string TemperatureText { get; set; } = "—";

    /// <summary>"Clear · New Delhi", "Set your city", "Updating…"</summary>
    [ObservableProperty]
    public partial string WeatherCaption { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShowingWeather))]
    public partial bool IsEditingCity { get; set; }

    public bool IsShowingWeather => !IsEditingCity;

    [ObservableProperty]
    public partial string CityInput { get; set; } = "";

    /// <summary>"°C" or "°F" — the unit the toggle switches to is the other one.</summary>
    [ObservableProperty]
    public partial string UnitText { get; set; } = "°C";

    // ── Week ────────────────────────────────────────────────────────────────

    [ObservableProperty]
    public partial string WeekRangeText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEvent), nameof(ShowNoEvent))]
    public partial bool HasEvent { get; set; }

    [ObservableProperty]
    public partial string EventWhen { get; set; } = "";

    [ObservableProperty]
    public partial string EventTitle { get; set; } = "";

    [ObservableProperty]
    public partial string EventRelative { get; set; } = "";

    /// <summary>"No upcoming events" / "Nothing on Thu 15 Oct".</summary>
    [ObservableProperty]
    public partial string NoEventText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEvent), nameof(ShowNoEvent))]
    public partial bool IsAddingEvent { get; set; }

    public bool ShowEvent => HasEvent && !IsAddingEvent;

    public bool ShowNoEvent => !HasEvent && !IsAddingEvent;

    [ObservableProperty]
    public partial string EventTitleInput { get; set; } = "";

    [ObservableProperty]
    public partial string EventTimeInput { get; set; } = "";

    /// <summary>"Add to Wed 14 Oct" — which day the new event goes on.</summary>
    [ObservableProperty]
    public partial string AddEventHint { get; set; } = "";

    // ── Focus ───────────────────────────────────────────────────────────────

    /// <summary>"15:42".</summary>
    [ObservableProperty]
    public partial string FocusText { get; set; } = "";

    /// <summary>"Focus", "Paused" or "Ready".</summary>
    [ObservableProperty]
    public partial string FocusLabel { get; set; } = "";

    /// <summary>Share of the run still ahead (the ring), 1 down to 0.</summary>
    [ObservableProperty]
    public partial double FocusShare { get; set; } = 1;

    /// <summary>"Start", "Pause" or "Resume".</summary>
    [ObservableProperty]
    public partial string FocusAction { get; set; } = Loc.T("Start");

    /// <summary>The preset in effect, in minutes (0 when the length is not one of the presets).</summary>
    [ObservableProperty]
    public partial int FocusMinutes { get; set; }

    /// <summary>The presets can only be changed while the timer is idle.</summary>
    [ObservableProperty]
    public partial bool CanChooseLength { get; set; } = true;

    // ── To-do ───────────────────────────────────────────────────────────────

    /// <summary>"1 / 4".</summary>
    [ObservableProperty]
    public partial string CounterText { get; set; } = "";

    [ObservableProperty]
    public partial bool HasDone { get; set; }

    [ObservableProperty]
    public partial bool HasNoTodos { get; set; }

    [ObservableProperty]
    public partial string NewTodoText { get; set; } = "";

    // ── Lifetime ────────────────────────────────────────────────────────────

    /// <summary>The tab became visible.</summary>
    internal void Activate()
    {
        if (_active)
            return;
        _active = true;
        var session = ++_session;

        _use24Hour = RegionalSettings.Uses24HourClock;
        _todos = _store.LoadTodos();
        _events = _store.LoadEvents();
        _weather = _store.LoadWeather();
        _selectedDay = null;
        IsAddingEvent = false;
        IsEditingCity = false;

        UpdateClock();
        _logger.Debug("Timer started: today clock.");
        ShowTodos();
        ShowWeek();
        ShowWeather();
        UpdateFocus();
        _ = RefreshWeatherAsync(session);
    }

    /// <summary>The tab or the panel was hidden: stop both timers and forget the lists.</summary>
    internal void Deactivate()
    {
        if (!_active)
            return;
        _active = false;
        _session++;

        _clockTimer.Stop();
        _logger.Debug("Timer stopped: today clock.");
        StopFocusTimer();
        Days.Clear();
        Todos.Clear();
    }

    // ── Clock ───────────────────────────────────────────────────────────────

    private void UpdateClock()
    {
        var now = DateTime.Now;
        HourText = now.ToString(_use24Hour ? "HH" : "hh", CultureInfo.InvariantCulture);
        MinuteText = now.ToString("mm", CultureInfo.InvariantCulture);
        var date = Loc.Date(now, "ddd d MMM");
        DateText = _use24Hour ? date : $"{now.ToString("tt", CultureInfo.InvariantCulture)} · {date}";

        // At midnight the week strip and the "tomorrow" labels move on too.
        if (Days.Count > 0 && !Days.Any(d => d.IsToday && d.Date == now.Date))
            ShowWeek();
        else if (HasEvent)
            ShowEventRow();

        // One-shot timer aimed just past the next minute boundary: one wake-up per minute.
        _clockTimer.Interval = TimeSpan.FromSeconds(60 - now.Second) + TimeSpan.FromMilliseconds(50);
        _clockTimer.Start();
    }

    // ── Weather ─────────────────────────────────────────────────────────────

    [RelayCommand]
    private void EditCity()
    {
        CityInput = _weather.Location?.City ?? "";
        IsEditingCity = true;
    }

    [RelayCommand]
    private void CancelCity() => IsEditingCity = false;

    /// <summary>Looks the typed city up (one request to Open-Meteo's geocoder) and switches to it.</summary>
    [RelayCommand]
    private async Task SaveCityAsync()
    {
        var name = CityInput.Trim();
        if (name.Length == 0)
        {
            IsEditingCity = false;
            return;
        }

        var session = _session;
        WeatherCaption = Loc.T("Looking up…");
        IsEditingCity = false;
        var location = await _weatherService.FindCityAsync(name);
        if (session != _session)
            return;

        if (location is null)
        {
            _host.Toast(Loc.T("Could not find “{0}”", name));
            ShowWeather();
            return;
        }

        _weather = _weather with { Location = location, Reading = null };
        _store.SaveWeather(_weather);
        ShowWeather();
        await RefreshWeatherAsync(session);
    }

    [RelayCommand]
    private void ToggleUnit()
    {
        _weather = _weather with { Fahrenheit = !_weather.Fahrenheit };
        _store.SaveWeather(_weather);
        ShowWeather();
    }

    private async Task RefreshWeatherAsync(int session)
    {
        if (_weather.Location is not { } location || _weather.Reading?.IsFresh(DateTimeOffset.Now) == true)
            return; // nothing to ask for, or the last answer is recent enough: no request

        if (_weather.Reading is null)
            WeatherCaption = $"{Loc.T("Updating…")} · {location.City}";
        var reading = await _weatherService.GetCurrentAsync(location);
        if (session != _session || _weather.Location != location)
            return;

        if (reading is null)
        {
            _logger.Warn("The weather could not be fetched.");
            if (_weather.Reading is null)
                WeatherCaption = $"{Loc.T("No connection")} · {location.City}";
            return;
        }

        _weather = _weather with { Reading = reading };
        _store.SaveWeather(_weather);
        ShowWeather();
    }

    private void ShowWeather()
    {
        UnitText = _weather.Fahrenheit ? "°F" : "°C";
        if (_weather.Location is not { } location)
        {
            WeatherIcon = "cloud";
            TemperatureText = "—";
            WeatherCaption = Loc.T("Set your city");
            return;
        }

        if (_weather.Reading is not { } reading)
        {
            WeatherIcon = "cloud";
            TemperatureText = "—";
            WeatherCaption = location.City;
            return;
        }

        var (text, icon) = WeatherCodes.Describe(reading.Code, reading.IsDay);
        WeatherIcon = icon;
        TemperatureText = reading.Format(_weather.Fahrenheit);
        WeatherCaption = $"{text} · {location.City}";
    }

    // ── Week and events ─────────────────────────────────────────────────────

    /// <summary>A day of the strip was clicked: the row below shows that day (again: back to "next event").</summary>
    public void SelectDay(DayCell cell)
    {
        _selectedDay = _selectedDay == cell.Date ? null : cell.Date;
        ShowWeek();
    }

    [RelayCommand]
    private void BeginAddEvent()
    {
        EventTitleInput = "";
        EventTimeInput = "";
        var day = _selectedDay ?? DateTime.Today;
        AddEventHint = Loc.T("On {0}", day == DateTime.Today ? Loc.T("today") : Loc.Date(day, "ddd d MMM"));
        IsAddingEvent = true;
    }

    [RelayCommand]
    private void CancelAddEvent() => IsAddingEvent = false;

    [RelayCommand]
    private void AddEvent()
    {
        var title = EventTitleInput.Trim();
        if (title.Length == 0)
        {
            _host.Toast(Loc.T("Give the event a name"));
            return;
        }

        if (!TodayMath.TryParseTime(EventTimeInput, out var time))
        {
            _host.Toast(Loc.T("Type a time like 11:00 or 2pm"));
            return;
        }

        var day = _selectedDay ?? DateTime.Today;
        _events.Add(new CalendarEvent { Title = title, Start = day.Date + time });
        _store.SaveEvents(_events);
        IsAddingEvent = false;
        ShowWeek();
    }

    /// <summary>Removes the event the row is showing.</summary>
    [RelayCommand]
    private void DeleteEvent()
    {
        if (ShownEvent() is not { } shown)
            return;
        _events.RemoveAll(e => e.Id == shown.Id);
        _store.SaveEvents(_events);
        ShowWeek();
    }

    private CalendarEvent? ShownEvent() => _selectedDay is { } day
        ? TodayMath.EventOn(_events, day, DateTime.Now)
        : TodayMath.NextEvent(_events, DateTime.Now);

    private void ShowWeek()
    {
        var today = DateTime.Today;
        var week = TodayMath.WeekOf(today);
        WeekRangeText = TodayMath.WeekRange(week);
        if (_selectedDay is { } selected && !week.Contains(selected))
            _selectedDay = null;

        Days.Clear();
        foreach (var day in week)
        {
            Days.Add(new DayCell(
                day,
                Loc.Date(day, "ddd"),
                day.Day.ToString(CultureInfo.InvariantCulture),
                IsToday: day == today,
                IsSelected: day == _selectedDay,
                HasEvents: _events.Any(e => e.Start.Date == day)));
        }

        ShowEventRow();
    }

    private void ShowEventRow()
    {
        var now = DateTime.Now;
        var shown = ShownEvent();
        HasEvent = shown is not null;
        if (shown is not null)
        {
            EventWhen = TodayMath.WhenLabel(shown.Start, now, _use24Hour);
            EventTitle = shown.Title;
            EventRelative = TodayMath.Relative(shown.Start, now);
        }
        else
        {
            NoEventText = _selectedDay is { } day
                ? Loc.T("Nothing on {0}", Loc.Date(day, "ddd d MMM"))
                : Loc.T("No upcoming events");
        }
    }

    // ── Focus timer ─────────────────────────────────────────────────────────

    /// <summary>A preset chip was chosen.</summary>
    public void SetFocusMinutes(int minutes) => _focus.SetTotal(TimeSpan.FromMinutes(minutes));

    [RelayCommand]
    private void ToggleFocus() => _focus.Toggle();

    [RelayCommand]
    private void ResetFocus() => _focus.Reset();

    private void UpdateFocus()
    {
        FocusText = MediaTimeline.Format(_focus.Remaining);
        FocusShare = _focus.RemainingShare;
        FocusLabel = _focus.IsRunning ? Loc.T("Focus") : _focus.IsPaused ? Loc.T("Paused") : Loc.T("Ready");
        FocusAction = _focus.IsRunning ? Loc.T("Pause") : _focus.IsPaused ? Loc.T("Resume") : Loc.T("Start");
        CanChooseLength = !_focus.IsRunning && !_focus.IsPaused;
        var minutes = _focus.Total.TotalMinutes;
        FocusMinutes = Math.Abs(minutes - Math.Round(minutes)) < 0.001 ? (int)Math.Round(minutes) : 0;

        // The ring only needs redrawing every second while a run is actually counting down.
        if (_focus.IsRunning && _active)
        {
            if (!_focusTimer.IsRunning)
            {
                _focusTimer.Start();
                _logger.Debug("Timer started: today focus ring.");
            }
        }
        else
        {
            StopFocusTimer();
        }
    }

    private void StopFocusTimer()
    {
        if (!_focusTimer.IsRunning)
            return;
        _focusTimer.Stop();
        _logger.Debug("Timer stopped: today focus ring.");
    }

    // ── To-do ───────────────────────────────────────────────────────────────

    [RelayCommand]
    private void AddTodo()
    {
        var text = NewTodoText.Trim();
        if (text.Length == 0)
            return;
        _todos.Add(new TodoItem { Text = text });
        NewTodoText = "";
        SaveTodos();
    }

    /// <summary>Ticks a to-do off, or un-ticks it.</summary>
    public void ToggleTodo(TodoRow row)
    {
        var index = _todos.FindIndex(t => t.Id == row.Id);
        if (index < 0)
            return;
        _todos[index] = _todos[index] with { Done = !_todos[index].Done };
        SaveTodos();
    }

    public void DeleteTodo(TodoRow row)
    {
        _todos.RemoveAll(t => t.Id == row.Id);
        SaveTodos();
    }

    [RelayCommand]
    private void ClearDone()
    {
        _todos.RemoveAll(t => t.Done);
        SaveTodos();
    }

    private void SaveTodos()
    {
        _store.SaveTodos(_todos);
        ShowTodos();
    }

    private void ShowTodos()
    {
        Todos.Clear();
        foreach (var todo in TodayMath.Ordered(_todos))
            Todos.Add(new TodoRow(todo.Id, todo.Text, todo.Done));
        CounterText = TodayMath.Counter(_todos);
        HasDone = _todos.Any(t => t.Done);
        HasNoTodos = _todos.Count == 0;
    }
}
