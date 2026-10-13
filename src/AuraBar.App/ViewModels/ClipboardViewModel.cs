using System.Collections.ObjectModel;
using AuraBar.App.Shell;
using AuraBar.Core.Abstractions;
using AuraBar.Core.Models;
using AuraBar.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Media;

namespace AuraBar.App.ViewModels;

/// <summary>A line of the clipboard list: either a section header or an entry.</summary>
public sealed partial class ClipRow : ObservableObject
{
    private ClipRow(ClipItem? item, string title, string age, string icon)
    {
        Item = item;
        Title = title;
        Age = age;
        Icon = icon;
    }

    /// <summary>The entry; <c>null</c> for a header.</summary>
    public ClipItem? Item { get; }

    /// <summary>The header's word, or the entry's one-line summary.</summary>
    public string Title { get; }

    /// <summary>"now", "4m"…</summary>
    public string Age { get; }

    public string Icon { get; }

    public bool IsHeader => Item is null;

    public bool IsEntry => Item is not null;

    /// <summary>The entry shown in the preview (drawn highlighted).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPlainEntry))]
    public partial bool IsSelected { get; set; }

    public bool IsPlainEntry => IsEntry && !IsSelected;

    public static ClipRow Header(ClipGroup group) => new(null, group.ToString(), "", "");

    public static ClipRow Entry(ClipItem item, DateTimeOffset now) => new(
        item,
        ClipMath.Title(item),
        item.Pinned ? "" : ClipMath.Age(item.CopiedAt, now),
        item.Pinned ? "pin" : IconOf(item.Kind));

    private static string IconOf(ClipKind kind) => kind switch
    {
        ClipKind.Link => "link",
        ClipKind.Code => "code",
        ClipKind.Image => "img",
        ClipKind.Files => "file",
        _ => "text",
    };
}

/// <summary>
/// Clipboard tab: the history with search and type filters, a preview, and paste / pin / remove.
/// The list is built when the tab becomes visible and let go when it is hidden; nothing here runs
/// on a timer.
/// </summary>
public sealed partial class ClipboardViewModel : ObservableObject
{
    // Images are decoded at the preview's width, never at their own size.
    private const int PreviewPixels = 800;

    private static readonly ClipKind?[] Filters = [null, ClipKind.Text, ClipKind.Image, ClipKind.Link, ClipKind.Code];

    private readonly ClipboardHistory _history;
    private readonly ClipboardWatcher _watcher;
    private readonly ISettingsService _settings;
    private readonly ChatViewModel _chat;
    private readonly PanelHost _host;
    private ClipRow? _selected;
    private bool _active;
    private bool _clearArmed;

    internal ClipboardViewModel(
        ClipboardHistory history,
        ClipboardWatcher watcher,
        ISettingsService settings,
        ChatViewModel chat,
        PanelHost host)
    {
        _history = history;
        _watcher = watcher;
        _settings = settings;
        _chat = chat;
        _host = host;
    }

    /// <summary>Headers and entries, as shown.</summary>
    public ObservableCollection<ClipRow> Rows { get; } = [];

    /// <summary>Raised each time the tab becomes visible, so the page can put the keyboard in the search box.</summary>
    public event EventHandler? Shown;

    /// <summary>Asks the page to scroll the selected row into view.</summary>
    public event EventHandler<ClipRow>? SelectionMoved;

    /// <summary>Whether copies are being recorded.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOff), nameof(CaptureLabel))]
    public partial bool IsOn { get; set; }

    public bool IsOff => !IsOn;

    public string CaptureLabel => IsOn ? Loc.T("Recording: on") : Loc.T("Recording: off");

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    /// <summary>"Search 23 items…"</summary>
    [ObservableProperty]
    public partial string SearchHint { get; set; } = Loc.T("Search…");

    /// <summary>0 All, 1 Text, 2 Images, 3 Links, 4 Code.</summary>
    [ObservableProperty]
    public partial int FilterIndex { get; set; }

    /// <summary>"Nothing copied yet" / "Nothing matches"; empty while the list has rows.</summary>
    [ObservableProperty]
    public partial string EmptyText { get; set; } = "";

    [ObservableProperty]
    public partial bool IsSettingsOpen { get; set; }

    [ObservableProperty]
    public partial string NotchLabel { get; set; } = "";

    /// <summary>"Stored encrypted on this PC · unpinned items are deleted after 7 days".</summary>
    [ObservableProperty]
    public partial string RetentionText { get; set; } = "";

    /// <summary>"Clear all" — and, after the first click, "Click again to delete everything".</summary>
    [ObservableProperty]
    public partial string ClearLabel { get; set; } = Loc.T("Clear all");

    // ── Preview ─────────────────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoSelection))]
    public partial bool HasSelection { get; set; }

    public bool HasNoSelection => !HasSelection;

    [ObservableProperty]
    public partial string PreviewText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTextPreview), nameof(IsImagePreview))]
    public partial ImageSource? PreviewImage { get; set; }

    public bool IsImagePreview => PreviewImage is not null;

    public bool IsTextPreview => PreviewImage is null;

    [ObservableProperty]
    public partial string TypeText { get; set; } = "";

    [ObservableProperty]
    public partial string SizeText { get; set; } = "";

    [ObservableProperty]
    public partial string CopiedText { get; set; } = "";

    /// <summary>"Pin" or "Unpin".</summary>
    [ObservableProperty]
    public partial string PinLabel { get; set; } = Loc.T("Pin");

    /// <summary>Only text can be handed to the chat.</summary>
    [ObservableProperty]
    public partial bool CanAsk { get; set; }

    // ── Lifetime ────────────────────────────────────────────────────────────

    /// <summary>The tab became visible.</summary>
    internal void Activate()
    {
        if (_active)
            return;
        _active = true;

        _history.Changed += OnHistoryChanged;
        IsSettingsOpen = false;
        ShowSettings();
        Rebuild(keep: null);
        Shown?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The tab or the panel was hidden: let the list and the preview image go.</summary>
    internal void Deactivate()
    {
        if (!_active)
            return;
        _active = false;

        _history.Changed -= OnHistoryChanged;
        Rows.Clear();
        _selected = null;
        PreviewImage = null;
        HasSelection = false;
        SearchText = "";
        FilterIndex = 0;
        // While nothing is being recorded there is no reason to keep the history in memory.
        if (!_watcher.IsListening)
            _history.Unload();
    }

    private void OnHistoryChanged(object? sender, EventArgs e) => Rebuild(_selected?.Item?.Id);

    partial void OnSearchTextChanged(string value)
    {
        if (_active)
            Rebuild(_selected?.Item?.Id);
    }

    partial void OnFilterIndexChanged(int value)
    {
        if (_active)
            Rebuild(_selected?.Item?.Id);
    }

    // ── List ────────────────────────────────────────────────────────────────

    /// <summary>Rebuilds the rows from the history, the search text and the filter.</summary>
    private void Rebuild(string? keep)
    {
        var now = DateTimeOffset.Now;
        var all = _history.Items;
        SearchHint = all.Count == 0 ? Loc.T("Search…") : Loc.T(all.Count == 1 ? "Search {0} item…" : "Search {0} items…", all.Count);
        var filter = Filters[Math.Clamp(FilterIndex, 0, Filters.Length - 1)];
        var shown = all.Where(i => ClipMath.Matches(i, filter, SearchText)).ToList();

        Rows.Clear();
        ClipRow? selected = null;
        ClipRow? first = null;
        foreach (var group in Enum.GetValues<ClipGroup>())
        {
            var inGroup = shown.Where(i => ClipMath.GroupOf(i, now) == group).ToList();
            if (inGroup.Count == 0)
                continue;

            Rows.Add(ClipRow.Header(group));
            foreach (var item in inGroup)
            {
                var row = ClipRow.Entry(item, now);
                Rows.Add(row);
                first ??= row;
                if (item.Id == keep)
                    selected = row;
            }
        }

        EmptyText = shown.Count > 0 ? "" : all.Count == 0 ? Loc.T("Nothing copied yet") : Loc.T("Nothing matches");
        Select(selected ?? first);
    }

    /// <summary>Shows <paramref name="row"/> in the preview.</summary>
    public void Select(ClipRow? row)
    {
        if (row is { IsHeader: true })
            return;
        if (_selected is not null)
            _selected.IsSelected = false;
        _selected = row;

        if (row?.Item is not { } item)
        {
            HasSelection = false;
            PreviewImage = null;
            return;
        }

        row.IsSelected = true;
        HasSelection = true;
        TypeText = item.Kind switch
        {
            ClipKind.Link => Loc.T("Link"),
            ClipKind.Code => Loc.T("Code"),
            ClipKind.Image => Loc.T("Image"),
            ClipKind.Files => Loc.T("Files"),
            _ => Loc.T("Text"),
        };
        SizeText = ClipMath.SizeText(item);
        CopiedText = ClipMath.CopiedText(item, DateTimeOffset.Now, RegionalSettings.Uses24HourClock);
        PinLabel = item.Pinned ? Loc.T("Unpin") : Loc.T("Pin");
        CanAsk = item.Kind is ClipKind.Text or ClipKind.Link or ClipKind.Code;
        PreviewText = item.Kind == ClipKind.Image ? "" : item.Text;
        _ = ShowImageAsync(item);
        SelectionMoved?.Invoke(this, row);
    }

    private async Task ShowImageAsync(ClipItem item)
    {
        if (item.Kind != ClipKind.Image)
        {
            PreviewImage = null;
            return;
        }

        var image = await ArtDecoder.DecodeAsync(_history.LoadImage(item.Id), Math.Min(PreviewPixels, Math.Max(1, item.Width)));
        if (_selected?.Item?.Id == item.Id)
            PreviewImage = image;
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

    /// <summary>Tab: the next type filter, wrapping around.</summary>
    public void NextFilter() => FilterIndex = (FilterIndex + 1) % Filters.Length;

    // ── Actions on the selected entry ───────────────────────────────────────

    [RelayCommand]
    private Task PasteAsync() => _selected?.Item is { } item ? _watcher.PasteAsync(item) : Task.CompletedTask;

    [RelayCommand]
    private async Task CopyAsync()
    {
        if (_selected?.Item is { } item)
            _host.Toast(await _watcher.CopyAsync(item) ? Loc.T("Copied") : Loc.T("Could not copy that"));
    }

    [RelayCommand]
    private void TogglePin()
    {
        if (_selected?.Item is { } item)
            _history.TogglePin(item.Id);
    }

    [RelayCommand]
    private void Remove()
    {
        if (_selected?.Item is not { } item)
            return;

        // Keep the selection where it was: on the entry that slides into this place.
        var entries = Rows.Where(r => r.IsEntry).ToList();
        var index = entries.IndexOf(_selected);
        var next = index + 1 < entries.Count ? entries[index + 1] : index > 0 ? entries[index - 1] : null;
        _selected = next;
        _history.Remove(item.Id);
    }

    /// <summary>Opens the Ask tab with the entry in the message box, ready to send or edit.</summary>
    [RelayCommand]
    private void AskAi()
    {
        if (_selected?.Item is not { } item || !CanAsk)
            return;
        _chat.Input = $"Explain or summarize this:\n\n{item.Text}";
        _host.ShowTab("chat");
    }

    // ── Settings strip ──────────────────────────────────────────────────────

    [RelayCommand]
    private void ToggleSettings()
    {
        IsSettingsOpen = !IsSettingsOpen;
        ResetClear();
    }

    /// <summary>Switches recording on or off. Off keeps what is already there.</summary>
    [RelayCommand]
    private void ToggleCapture()
    {
        _settings.Update(s => s with { Clipboard = s.Clipboard with { Enabled = !s.Clipboard.Enabled } });
        ShowSettings();
    }

    [RelayCommand]
    private void ToggleNotch()
    {
        _settings.Update(s => s with { Clipboard = s.Clipboard with { NotchCopied = !s.Clipboard.NotchCopied } });
        ShowSettings();
    }

    /// <summary>Deletes the whole history — on the second click, so one stray click cannot do it.</summary>
    [RelayCommand]
    private void ClearAll()
    {
        if (!_clearArmed)
        {
            _clearArmed = true;
            ClearLabel = Loc.T("Click again to delete everything");
            return;
        }

        ResetClear();
        _history.Clear();
        _host.Toast(Loc.T("Clipboard history deleted"));
    }

    private void ResetClear()
    {
        _clearArmed = false;
        ClearLabel = Loc.T("Clear all");
    }

    private void ShowSettings()
    {
        var options = _settings.Current.Clipboard;
        IsOn = options.Enabled;
        RetentionText = options.KeepDays > 0
            ? Loc.T(options.KeepDays == 1 ? "Stored encrypted on this PC · unpinned items are deleted after {0} day" : "Stored encrypted on this PC · unpinned items are deleted after {0} days", options.KeepDays)
            : Loc.T("Stored encrypted on this PC · the newest {0} unpinned items are kept", options.MaxItems);
        NotchLabel = options.NotchCopied ? Loc.T("“Copied” in the notch: on") : Loc.T("“Copied” in the notch: off");
        ResetClear();
    }
}
