using System.Collections.ObjectModel;
using AuraBar.App.Shell;
using AuraBar.Core.Abstractions;
using AuraBar.Core.Models;
using AuraBar.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;

namespace AuraBar.App.ViewModels;

/// <summary>A line of the launcher: a section header, a result, or the "Ask AI" fallback.</summary>
public sealed partial class LauncherRow : ObservableObject
{
    private LauncherRow(string title, LauncherResult? result, bool isAsk)
    {
        Title = title;
        Result = result;
        IsAsk = isAsk;
        Letter = LauncherMath.Initial(title);
        ColorIndex = LauncherMath.ColorIndex(title, Tokens.Count("AppIcon.Count"));
    }

    /// <summary>The header's word, the result's name, or "Ask AI about “…”".</summary>
    public string Title { get; }

    /// <summary>The result; <c>null</c> for a header and for the Ask AI row.</summary>
    public LauncherResult? Result { get; }

    /// <summary>The last row: hand the typed text to the chat.</summary>
    public bool IsAsk { get; }

    /// <summary>The letter on the coloured square.</summary>
    public string Letter { get; }

    /// <summary>Which of the fixed tile colours this entry uses.</summary>
    public int ColorIndex { get; }

    public string Detail => Result?.Detail ?? "";

    public bool IsHeader => Result is null && !IsAsk;

    public bool IsResult => Result is not null;

    public bool IsStarred => Result?.IsStarred == true;

    /// <summary>Can be chosen: a result or the Ask AI row.</summary>
    public bool IsEntry => !IsHeader;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPlainResult), nameof(IsSelectedResult))]
    public partial bool IsSelected { get; set; }

    public bool IsPlainResult => IsResult && !IsSelected;

    public bool IsSelectedResult => IsResult && IsSelected;

    /// <summary>"Open", "Paste" — what Enter does for this result.</summary>
    public string EnterHint => Result?.Kind == LauncherKind.Snippet ? Loc.T("Paste") : Loc.T("Open");

    /// <summary>Only apps can be started elevated.</summary>
    public bool CanRunAsAdmin => Result?.Kind == LauncherKind.App;

    public static LauncherRow Header(string title) => new(title, null, isAsk: false);

    public static LauncherRow For(LauncherResult result) => new(result.Title, result, isAsk: false);

    public static LauncherRow Ask(string query) => new(Loc.T("Ask AI about “{0}”", query), null, isAsk: true);
}

/// <summary>
/// Apps tab: a launcher for installed apps, indexed files and folders, pinned folders and text
/// snippets. Apps are matched in memory on every keystroke; files are asked of Windows Search only
/// after a short pause in typing. Nothing runs while the tab is hidden.
/// </summary>
public sealed partial class AppsViewModel : ObservableObject
{
    private const int MaxApps = 6;
    private const int MaxFiles = 5;
    private const int MaxSuggested = 9;

    private readonly AppCatalog _catalog;
    private readonly FileSearchService _files;
    private readonly ISettingsService _settings;
    private readonly ClipboardWatcher _clipboard;
    private readonly ChatViewModel _chat;
    private readonly PanelHost _host;
    private readonly IAppLogger _logger;
    private readonly DispatcherQueueTimer _fileTimer;
    private IReadOnlyList<LauncherResult> _fileResults = [];
    private string _fileQuery = "";
    private CancellationTokenSource? _fileSearch;
    private LauncherRow? _selected;
    private bool _active;
    private int _session;

    internal AppsViewModel(
        AppCatalog catalog,
        FileSearchService files,
        ISettingsService settings,
        ClipboardWatcher clipboard,
        ChatViewModel chat,
        PanelHost host,
        IAppLogger logger)
    {
        _catalog = catalog;
        _files = files;
        _settings = settings;
        _clipboard = clipboard;
        _chat = chat;
        _host = host;
        _logger = logger;

        _fileTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _fileTimer.IsRepeating = false;
        _fileTimer.Interval = TimeSpan.FromMilliseconds(Tokens.Number("Apps.FileSearchDelayMs"));
        _fileTimer.Tick += (_, _) => _ = SearchFilesAsync();
    }

    public ObservableCollection<LauncherRow> Rows { get; } = [];

    public ObservableCollection<Snippet> Snippets { get; } = [];

    /// <summary>Raised each time the tab becomes visible, so the page can put the keyboard in the search box.</summary>
    public event EventHandler? Shown;

    /// <summary>Asks the page to scroll the selected row into view.</summary>
    public event EventHandler<LauncherRow>? SelectionMoved;

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    /// <summary>"Reading your apps…" / "Nothing found"; empty while there are rows.</summary>
    [ObservableProperty]
    public partial string EmptyText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShowingSnippets))]
    public partial bool IsAddingSnippet { get; set; }

    public bool IsShowingSnippets => !IsAddingSnippet;

    [ObservableProperty]
    public partial string SnippetKeyInput { get; set; } = "";

    [ObservableProperty]
    public partial string SnippetTextInput { get; set; } = "";

    // ── Lifetime ────────────────────────────────────────────────────────────

    /// <summary>The tab became visible.</summary>
    internal async void Activate()
    {
        if (_active)
            return;
        _active = true;
        var session = ++_session;

        IsAddingSnippet = false;
        ShowSnippets();
        Build();
        Shown?.Invoke(this, EventArgs.Empty);

        // The list on screen comes from the cache; a stale cache is re-read in the background.
        if (await _catalog.RefreshIfStaleAsync() && session == _session)
            Build();
    }

    /// <summary>The tab or the panel was hidden: stop any search and let the lists go.</summary>
    internal void Deactivate()
    {
        if (!_active)
            return;
        _active = false;
        _session++;

        _fileTimer.Stop();
        _fileSearch?.Cancel();
        _fileResults = [];
        _fileQuery = "";
        Rows.Clear();
        _selected = null;
        SearchText = "";
        _catalog.Unload();
    }

    partial void OnSearchTextChanged(string value)
    {
        if (!_active)
            return;

        Build();

        // Files: only once typing pauses, and only for two characters or more.
        _fileTimer.Stop();
        _fileSearch?.Cancel();
        if (value.Trim().Length >= 2)
            _fileTimer.Start();
    }

    private async Task SearchFilesAsync()
    {
        var query = SearchText.Trim();
        var session = _session;
        _fileSearch?.Cancel();
        var search = _fileSearch = new CancellationTokenSource();
        try
        {
            var found = await _files.SearchAsync(query, MaxFiles, search.Token);
            if (session != _session || search.IsCancellationRequested || query != SearchText.Trim())
                return; // the user typed on, or left

            _fileResults = found;
            _fileQuery = query;
            Build();
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer search.
        }
        finally
        {
            search.Dispose();
            if (ReferenceEquals(_fileSearch, search))
                _fileSearch = null;
        }
    }

    // ── Results ─────────────────────────────────────────────────────────────

    /// <summary>Rebuilds the rows for what is typed right now.</summary>
    private void Build()
    {
        var keep = _selected?.Result?.Target;
        var query = SearchText.Trim();
        var options = _settings.Current.Launcher;
        var apps = _catalog.Apps;
        var sections = new List<(string Header, IReadOnlyList<LauncherResult> Results)>();

        if (query.Length == 0)
        {
            var suggested = LauncherMath.Suggest(apps, options.Starred, options.Launches, MaxSuggested);
            if (suggested.Count > 0)
                sections.Add((Loc.T("Starred and most used"), suggested));
            else
                sections.Add((Loc.T("Apps"), [.. apps.Take(MaxSuggested).Select(a => new LauncherResult(LauncherKind.App, a.Name, Loc.T("Application"), a.Id, 0))]));
        }
        else
        {
            var matchedApps = LauncherMath.RankApps(apps, query, options.Starred, options.Launches, MaxApps);
            var files = _fileQuery == query ? _fileResults : [];
            var places = LauncherMath.RankFolders(_settings.Current.Folders, query)
                .Concat(files)
                .DistinctBy(r => r.Target.TrimEnd('\\'), StringComparer.OrdinalIgnoreCase)
                .ToList();
            var snippets = LauncherMath.RankSnippets(options.Snippets, query, 3);

            // The single best match of any kind goes on top; an app wins a tie.
            var top = new[] { matchedApps.FirstOrDefault(), snippets.FirstOrDefault(), places.FirstOrDefault() }
                .Where(r => r is not null)
                .MaxBy(r => r!.Score);
            if (top is not null)
                sections.Add((Loc.T("Top hit"), [top]));
            sections.Add((Loc.T("Apps"), [.. matchedApps.Where(r => r != top)]));
            sections.Add((Loc.T("Files & folders"), [.. places.Where(r => r != top)]));
            sections.Add((Loc.T("Snippets"), [.. snippets.Where(r => r != top)]));
        }

        Rows.Clear();
        LauncherRow? first = null, selected = null;
        foreach (var (header, results) in sections)
        {
            if (results.Count == 0)
                continue;
            Rows.Add(LauncherRow.Header(header));
            foreach (var result in results)
            {
                var row = LauncherRow.For(result);
                Rows.Add(row);
                first ??= row;
                if (result.Target == keep)
                    selected = row;
            }
        }

        if (query.Length > 0)
        {
            var ask = LauncherRow.Ask(query);
            Rows.Add(ask);
            first ??= ask;
        }

        EmptyText = Rows.Count > 0 ? "" : apps.Count == 0 ? "Reading your apps…" : "";
        // Typing always puts the selection back on the best match; only a refresh keeps it.
        Select(query.Length > 0 ? first : selected ?? first);
    }

    public void Select(LauncherRow? row)
    {
        if (row is { IsHeader: true })
            return;
        if (_selected is not null)
            _selected.IsSelected = false;
        _selected = row;
        if (row is null)
            return;
        row.IsSelected = true;
        SelectionMoved?.Invoke(this, row);
    }

    /// <summary>Moves the selection up (−1) or down (+1), skipping headers.</summary>
    public void MoveSelection(int direction)
    {
        var entries = Rows.Where(r => r.IsEntry).ToList();
        if (entries.Count == 0)
            return;
        var index = _selected is null ? -1 : entries.IndexOf(_selected);
        Select(entries[Math.Clamp(index + direction, 0, entries.Count - 1)]);
    }

    // ── Actions ─────────────────────────────────────────────────────────────

    /// <summary>Enter: opens the selected row.</summary>
    /// <param name="asAdministrator">Ctrl+Enter: run an app elevated.</param>
    /// <param name="showLocation">Shift+Enter: show a file or folder in Explorer instead of opening it.</param>
    public async Task OpenSelectedAsync(bool asAdministrator = false, bool showLocation = false)
    {
        if (_selected is not { } row)
            return;
        if (row.IsAsk)
        {
            AskAi();
            return;
        }

        if (row.Result is not { } result)
            return;

        switch (result.Kind)
        {
            case LauncherKind.App:
                if (!LauncherActions.OpenApp(result.Target, asAdministrator))
                {
                    _host.Toast(asAdministrator ? Loc.T("This app cannot be started as administrator from here") : Loc.T("Windows could not start that app"));
                    return;
                }

                CountLaunch(result.Target);
                _host.Hide();
                break;

            case LauncherKind.Folder or LauncherKind.File:
                var opened = showLocation ? LauncherActions.ShowInExplorer(result.Target) : LauncherActions.OpenPath(result.Target);
                if (!opened)
                {
                    _host.Toast(Loc.T("Windows could not open that"));
                    return;
                }

                _host.Hide();
                break;

            case LauncherKind.Snippet:
                // Pastes into the window the user came from (and closes the panel).
                await _clipboard.PasteAsync(new ClipItem { Kind = ClipKind.Text, Text = result.Target });
                break;
        }
    }

    /// <summary>Ctrl+S: stars or un-stars the selected app.</summary>
    public void ToggleStar()
    {
        if (_selected?.Result is not { Kind: LauncherKind.App } result)
            return;

        _settings.Update(s =>
        {
            var starred = s.Launcher.Starred.ToList();
            if (!starred.Remove(result.Target))
                starred.Add(result.Target);
            return s with { Launcher = s.Launcher with { Starred = starred } };
        });
        Build();
    }

    /// <summary>Tab (or the last row): takes what was typed to the Ask tab.</summary>
    public void AskAi()
    {
        var query = SearchText.Trim();
        if (query.Length == 0)
            return;
        _chat.Input = query;
        _host.ShowTab("chat");
    }

    private void CountLaunch(string appId) => _settings.Update(s =>
    {
        var launches = new Dictionary<string, int>(s.Launcher.Launches);
        launches[appId] = launches.GetValueOrDefault(appId) + 1;
        return s with { Launcher = s.Launcher with { Launches = launches } };
    });

    // ── Snippets ────────────────────────────────────────────────────────────

    /// <summary>A snippet chip was clicked: paste it where the user was working.</summary>
    public Task PasteSnippetAsync(Snippet snippet) =>
        _clipboard.PasteAsync(new ClipItem { Kind = ClipKind.Text, Text = snippet.Text });

    [RelayCommand]
    private void BeginAddSnippet()
    {
        SnippetKeyInput = "@";
        SnippetTextInput = "";
        IsAddingSnippet = true;
    }

    [RelayCommand]
    private void CancelSnippet() => IsAddingSnippet = false;

    [RelayCommand]
    private void SaveSnippet()
    {
        var key = SnippetKeyInput.Trim();
        var text = SnippetTextInput;
        if (key.TrimStart('@').Length == 0 || string.IsNullOrWhiteSpace(text))
        {
            _host.Toast(Loc.T("Give the snippet a name and some text"));
            return;
        }

        _settings.Update(s =>
        {
            // Saving under an existing name replaces that snippet.
            var snippets = s.Launcher.Snippets.Where(x => !x.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).ToList();
            snippets.Add(new Snippet { Key = key, Text = text });
            return s with { Launcher = s.Launcher with { Snippets = snippets } };
        });
        _logger.Info("Snippet saved."); // never its name or text
        IsAddingSnippet = false;
        ShowSnippets();
    }

    public void RemoveSnippet(Snippet snippet)
    {
        _settings.Update(s => s with
        {
            Launcher = s.Launcher with { Snippets = [.. s.Launcher.Snippets.Where(x => x.Key != snippet.Key)] },
        });
        ShowSnippets();
        Build();
    }

    private void ShowSnippets()
    {
        Snippets.Clear();
        foreach (var snippet in _settings.Current.Launcher.Snippets)
            Snippets.Add(snippet);
    }
}
