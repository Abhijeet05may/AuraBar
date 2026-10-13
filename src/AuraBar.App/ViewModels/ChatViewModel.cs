using System.Collections.ObjectModel;
using System.Text;
using AuraBar.App.Shell;
using AuraBar.Core.Abstractions;
using AuraBar.Core.Models;
using AuraBar.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Windows.ApplicationModel.DataTransfer;

namespace AuraBar.App.ViewModels;

/// <summary>One bubble in the conversation.</summary>
public sealed partial class ChatMessageViewModel : ObservableObject
{
    private readonly ChatViewModel _owner;

    internal ChatMessageViewModel(ChatViewModel owner, bool isUser, string text)
    {
        _owner = owner;
        IsUser = isUser;
        Text = text;
    }

    /// <summary>True for what the person typed; false for the assistant.</summary>
    public bool IsUser { get; }

    public bool IsAssistant => !IsUser;

    /// <summary>The message (Markdown for answers). Grows while an answer streams in.</summary>
    [ObservableProperty]
    public partial string Text { get; set; }

    /// <summary>The answer is still arriving.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWaiting), nameof(ShowActions))]
    public partial bool IsStreaming { get; set; }

    /// <summary>The answer failed; <see cref="Text"/> holds the reason.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowActions), nameof(ShowAnswer))]
    public partial bool IsError { get; set; }

    /// <summary>The failure is fixed in Settings (bad key, unknown model).</summary>
    [ObservableProperty]
    public partial bool NeedsSettings { get; set; }

    /// <summary>
    /// A small remark under the message: Google's explanation of a failure, or that web search
    /// had to be skipped.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    public partial string Note { get; set; } = "";

    public bool HasNote => Note.Length > 0;

    /// <summary>Web pages the answer was grounded on.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSources))]
    public partial IReadOnlyList<GeminiSource> Sources { get; set; } = [];

    public bool HasSources => Sources.Count > 0;

    /// <summary>Streaming has started but nothing has arrived yet.</summary>
    public bool IsWaiting => IsStreaming && Text.Length == 0;

    public bool ShowAnswer => !IsError;

    /// <summary>Copy / regenerate appear once a real answer is complete.</summary>
    public bool ShowActions => IsAssistant && !IsStreaming && !IsError;

    partial void OnTextChanged(string value) => OnPropertyChanged(nameof(IsWaiting));

    [RelayCommand]
    private void Copy() => _owner.Copy(this);

    /// <summary>Asks the same question again (also the "Retry" of a failed answer).</summary>
    [RelayCommand]
    private Task RegenerateAsync() => _owner.RegenerateAsync(this);

    [RelayCommand]
    private void OpenSettings() => _owner.OpenSettings();
}

/// <summary>
/// Ask tab: a conversation with Gemini. Nothing runs unless the person sends something; a
/// streaming answer is pure network I/O and can be stopped at any moment.
/// </summary>
public sealed partial class ChatViewModel : ObservableObject
{
    // The answer is redrawn at most this often while it streams in.
    private static readonly TimeSpan RenderInterval = TimeSpan.FromMilliseconds(50);

    private readonly GeminiClient _gemini;
    private readonly ISettingsService _settings;
    private readonly PanelHost _host;
    private readonly IAppLogger _logger;
    private readonly GeminiModelFallback _fallback = new();
    private IReadOnlyList<string>? _models; // what the key may use; asked for only when a model fails
    private CancellationTokenSource? _stream;
    private bool _searchInitialised;

    internal ChatViewModel(GeminiClient gemini, ISettingsService settings, PanelHost host, IAppLogger logger)
    {
        _gemini = gemini;
        _settings = settings;
        _host = host;
        _logger = logger;
        Voice = new VoiceViewModel(gemini, settings, logger, AddVoiceTurn);
        Messages.CollectionChanged += (_, _) => UpdateState();
    }

    /// <summary>Voice mode: a spoken conversation, shown in place of the message list while it is on.</summary>
    public VoiceViewModel Voice { get; }

    /// <summary>The conversation, oldest first. Kept only in memory.</summary>
    public ObservableCollection<ChatMessageViewModel> Messages { get; } = [];

    /// <summary>Raised when the list should scroll to its end (new message, more text).</summary>
    public event EventHandler? ScrollToEndRequested;

    /// <summary>Raised when an answer has fully arrived; the notch announces it if the panel is closed.</summary>
    public event EventHandler? AnswerCompleted;

    [ObservableProperty]
    public partial string Input { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SendIcon), nameof(SendLabel))]
    public partial bool IsStreaming { get; set; }

    /// <summary>Whether an API key is saved.</summary>
    [ObservableProperty]
    public partial bool HasKey { get; set; }

    /// <summary>"Search web": ground this conversation's answers with Google Search.</summary>
    [ObservableProperty]
    public partial bool SearchWeb { get; set; }

    [ObservableProperty]
    public partial string ModelName { get; set; } = "";

    /// <summary>No key yet: explain how to add one.</summary>
    [ObservableProperty]
    public partial bool ShowNoKey { get; set; }

    /// <summary>Key present, empty conversation: show the quick actions.</summary>
    [ObservableProperty]
    public partial bool ShowWelcome { get; set; }

    [ObservableProperty]
    public partial bool ShowMessages { get; set; }

    public string SendIcon => IsStreaming ? "stop" : "up";

    public string SendLabel => IsStreaming ? Loc.T("Stop") : Loc.T("Send");

    /// <summary>The tab became visible: pick up a key or model changed in Settings.</summary>
    internal void Activate()
    {
        var gemini = _settings.Current.Gemini;
        HasKey = gemini.ApiKeyProtected.Length > 0;
        ModelName = gemini.Model;
        _models = null; // the key may have changed in Settings
        Voice.SetBackground(false); // a conversation running in the notch shows here again
        if (!_searchInitialised)
        {
            SearchWeb = gemini.GroundingEnabled;
            _searchInitialised = true;
        }

        AddDemoConversation();
        UpdateState();
    }

    /// <summary>
    /// The tab was left. When it was for another tab, a voice conversation ends (nothing would
    /// show that the microphone is on); when the whole panel closed, it carries on in the notch.
    /// </summary>
    internal void Deactivate()
    {
        if (_host.IsPanelOpen)
            Voice.Stop();
        else
            Voice.SetBackground(true);
    }

    /// <summary>One spoken exchange, kept in the conversation as text.</summary>
    private void AddVoiceTurn(string heard, string said)
    {
        if (heard.Length > 0)
            Messages.Add(new ChatMessageViewModel(this, isUser: true, heard));
        if (said.Length > 0)
            Messages.Add(new ChatMessageViewModel(this, isUser: false, said));
    }

    /// <summary>
    /// Debug builds only: with AURABAR_CHAT_DEMO=1 the tab opens with a sample conversation, so
    /// bubbles and Markdown can be checked without a key or a network call.
    /// </summary>
    [System.Diagnostics.Conditional("DEBUG")]
    private void AddDemoConversation()
    {
        if (Messages.Count > 0 || Environment.GetEnvironmentVariable("AURABAR_CHAT_DEMO") != "1")
            return;

        HasKey = true;
        Messages.Add(new ChatMessageViewModel(this, isUser: true, "Best budget mechanical keyboard under ₹4000 for coding?"));
        Messages.Add(new ChatMessageViewModel(this, isUser: false, """
            For coding under ₹4000, three keyboards stand out:

            - **Keychron C1 / K2 (sale)** — hot-swap, Mac + Windows layouts
            - **Cosmic Byte CB-GK-26** — cheapest with *brown* switches
            - **Redragon Kumara K552** — tenkeyless, very durable

            Pick brown or red switches if you type long hours — quieter than blue. See [rtings](https://www.rtings.com/keyboard) and `Fn + Esc` for the lock.

            ```powershell
            Get-PnpDevice -Class Keyboard | Select-Object FriendlyName
            ```
            """)
        {
            Sources =
            [
                new GeminiSource("amazon.in", "https://www.amazon.in/"),
                new GeminiSource("rtings.com", "https://www.rtings.com/"),
                new GeminiSource("reddit.com", "https://www.reddit.com/"),
            ],
        });
        Messages.Add(new ChatMessageViewModel(this, isUser: true, "And for gaming?"));
        Messages.Add(new ChatMessageViewModel(this, isUser: false, "The Gemini API key was not accepted. Check it in Settings.")
        {
            IsError = true,
            NeedsSettings = true,
        });
    }

    // ── Commands ────────────────────────────────────────────────────────────

    /// <summary>Sends the typed message — or stops the answer that is streaming.</summary>
    [RelayCommand]
    private async Task SendAsync()
    {
        if (IsStreaming)
        {
            Stop();
            return;
        }

        var text = Input.Trim();
        if (text.Length == 0 || !HasKey)
            return;

        Input = "";
        Messages.Add(new ChatMessageViewModel(this, isUser: true, text));
        await AnswerAsync();
    }

    /// <summary>Stops the streaming answer; what has arrived so far is kept.</summary>
    public void Stop() => _stream?.Cancel();

    [RelayCommand]
    private void NewChat()
    {
        Stop();
        Messages.Clear();
    }

    /// <summary>One of the starter chips on an empty chat.</summary>
    [RelayCommand]
    private async Task QuickActionAsync(string action)
    {
        switch (action)
        {
            case "clipboard":
                var clip = await ReadClipboardTextAsync();
                if (clip.Length == 0)
                {
                    _host.Toast(Loc.T("The clipboard has no text"));
                    return;
                }

                Input = "Summarize this:\n\n" + clip;
                await SendAsync();
                break;
            case "error":
                Input = "Explain this error and how to fix it:\n\n";
                break;
            case "hindi":
                Input = "Translate to Hindi:\n\n";
                break;
        }
    }

    [RelayCommand]
    internal void OpenSettings() => _host.ShowSettings();

    internal void Copy(ChatMessageViewModel message)
    {
        var data = new DataPackage();
        data.SetText(message.Text);
        Clipboard.SetContent(data);
        _host.Toast(Loc.T("Copied"));
    }

    /// <summary>Replaces <paramref name="answer"/> (and anything after it) with a fresh answer.</summary>
    internal async Task RegenerateAsync(ChatMessageViewModel answer)
    {
        if (IsStreaming)
            return;
        var index = Messages.IndexOf(answer);
        if (index < 1 || answer.IsUser)
            return;
        while (Messages.Count > index)
            Messages.RemoveAt(Messages.Count - 1);
        await AnswerAsync();
    }

    // ── Streaming ───────────────────────────────────────────────────────────

    /// <summary>Asks Gemini to answer the conversation as it stands (it ends with a user message).</summary>
    private async Task AnswerAsync()
    {
        var gemini = _settings.Current.Gemini;
        var turns = Messages
            .Where(m => !m.IsError)
            .Select(m => new ChatTurn(m.IsUser ? ChatTurn.User : ChatTurn.Model, m.Text))
            .ToList();

        var answer = new ChatMessageViewModel(this, isUser: false, "") { IsStreaming = true };
        Messages.Add(answer);
        IsStreaming = true;
        ModelName = gemini.Model;

        var text = new StringBuilder();
        var lastRender = 0L;
        string? finishReason = null;
        var answered = false;
        _stream = new CancellationTokenSource();
        try
        {
            // The key exists in plain form only here, for the duration of the call.
            var key = SecretProtector.Unprotect(gemini.ApiKeyProtected)
                ?? throw new GeminiException(GeminiErrorKind.InvalidKey, Loc.T("The saved API key could not be read on this PC. Enter it again in Settings."));
            var useSearch = SearchWeb;
            // Normally the model chosen in Settings; a stand-in while that one is known to be failing.
            var model = _fallback.Start(gemini.Model, DateTimeOffset.UtcNow);
            var tried = new List<string>();
            var searchNote = "";
            var leftBecause = "";
            ModelName = model;
            while (true)
            {
                try
                {
                    var prompt = new GeminiPrompt(key, model, turns, gemini.SystemPrompt, useSearch);
                    await foreach (var item in _gemini.StreamAsync(prompt, _stream.Token))
                    {
                        switch (item)
                        {
                            case GeminiStreamEvent.TextDelta delta:
                                text.Append(delta.Text);
                                if (Environment.TickCount64 - lastRender >= RenderInterval.TotalMilliseconds)
                                {
                                    answer.Text = text.ToString();
                                    lastRender = Environment.TickCount64;
                                    ScrollToEndRequested?.Invoke(this, EventArgs.Empty);
                                }

                                break;
                            case GeminiStreamEvent.Sources sources:
                                answer.Sources = [.. sources.Items.Take(6)];
                                break;
                            case GeminiStreamEvent.Completed completed:
                                finishReason = completed.FinishReason;
                                break;
                        }
                    }

                    break;
                }
                catch (GeminiException ex) when (ex.Kind == GeminiErrorKind.RateLimited && useSearch && text.Length == 0)
                {
                    // Google Search grounding has its own, much smaller allowance than plain
                    // answers. When that is what ran out, answer without it instead of failing.
                    _logger.Warn($"Gemini search-grounded request was rate limited; retrying without search. {ex.Detail}");
                    useSearch = false;
                    SearchWeb = false; // so the next messages do not each waste a request finding this out again
                    searchNote = Loc.T("Answered without web search — your key's search quota is used up, so Search web was turned off.");
                }
                catch (GeminiException ex) when (text.Length == 0 && GeminiModelFallback.ShouldSwitch(ex))
                {
                    // The model is busy, over its quota or gone: carry on with another one the key
                    // may use rather than stopping the conversation.
                    tried.Add(model);
                    _models ??= await ListModelsAsync(key, _stream.Token);
                    var next = GeminiModelFallback.Next(gemini.Model, _models, tried);
                    if (next is null)
                        throw;

                    _logger.Warn($"Gemini model {model} failed ({ex.Kind}); trying {next}. {ex.Detail}");
                    if (string.Equals(model, gemini.Model, StringComparison.OrdinalIgnoreCase))
                        leftBecause = GeminiModelFallback.Reason(ex.Kind);
                    model = next;
                    ModelName = model;
                }
            }

            _fallback.Remember(gemini.Model, model, DateTimeOffset.UtcNow);
            var modelNote = string.Equals(model, gemini.Model, StringComparison.OrdinalIgnoreCase)
                ? ""
                : leftBecause.Length > 0
                    ? Loc.T("Answered by {0} — {1} {2} right now.", model, gemini.Model, leftBecause)
                    : Loc.T("Answered by {0} — {1} was failing a moment ago.", model, gemini.Model);
            answer.Note = string.Join(" ", new[] { searchNote, modelNote }.Where(n => n.Length > 0));

            answer.Text = text.ToString();
            answered = text.Length > 0;
            if (text.Length == 0)
            {
                answer.IsError = true;
                answer.Text = finishReason is null or "STOP"
                    ? Loc.T("Gemini returned an empty answer. Try again.")
                    : $"Gemini did not answer ({finishReason.ToLowerInvariant().Replace('_', ' ')}).";
            }
        }
        catch (OperationCanceledException)
        {
            answer.Text = text.ToString(); // stopped: keep what arrived
            if (text.Length == 0)
                Messages.Remove(answer);
        }
        catch (GeminiException ex)
        {
            // Logged: the kind and Google's own explanation — never the key or the conversation.
            _logger.Warn($"Gemini request failed: {ex.Kind}. {ex.Detail}");
            answer.IsError = true;
            answer.Note = ex.Detail;
            answer.NeedsSettings = ex.Kind is GeminiErrorKind.InvalidKey or GeminiErrorKind.ModelNotFound || ex.IsQuotaZero;
            answer.Text = text.Length > 0 ? $"{text}\n\n{ex.Message}" : ex.Message;
        }
        finally
        {
            answer.IsStreaming = false;
            IsStreaming = false;
            _stream.Dispose();
            _stream = null;
            ScrollToEndRequested?.Invoke(this, EventArgs.Empty);
        }

        if (answered)
            AnswerCompleted?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The models the key may use, for standing in; none when the list itself cannot be had.</summary>
    private async Task<IReadOnlyList<string>> ListModelsAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            return await _gemini.ListFlashModelsAsync(key, cancellationToken);
        }
        catch (GeminiException ex)
        {
            _logger.Warn($"Gemini model list could not be read: {ex.Kind}.");
            return [];
        }
    }

    private void UpdateState()
    {
        ShowNoKey = !HasKey;
        ShowWelcome = HasKey && Messages.Count == 0;
        ShowMessages = HasKey && Messages.Count > 0;
        if (Messages.Count > 0)
            ScrollToEndRequested?.Invoke(this, EventArgs.Empty);
    }

    private static async Task<string> ReadClipboardTextAsync()
    {
        try
        {
            var content = Clipboard.GetContent();
            return content.Contains(StandardDataFormats.Text) ? (await content.GetTextAsync()).Trim() : "";
        }
        catch (Exception)
        {
            return ""; // the clipboard is busy or holds something unreadable
        }
    }
}
