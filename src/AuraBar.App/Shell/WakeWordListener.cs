using AuraBar.Core.Abstractions;
using Windows.Globalization;
using Windows.Media.SpeechRecognition;

namespace AuraBar.App.Shell;

/// <summary>
/// Listens for the word "Aura" so a voice conversation can start without a click. Recognition is
/// done by Windows on this PC (its English speech recognizer) — nothing leaves the machine until
/// the word is heard. It keeps the microphone open while it runs, so it exists only when the user
/// switched "Wake on Aura" on, and it steps aside for as long as a conversation is under way.
/// </summary>
internal sealed class WakeWordListener(IAppLogger logger) : IDisposable
{
    // What counts as the wake word. The last two are how the recognizer often hears "Aura".
    private static readonly string[] Phrases = ["Aura", "Hey Aura", "OK Aura", "Ora", "Hey Ora"];

    private SpeechRecognizer? _recognizer;
    private int _generation; // bumped on every start/stop, so a late callback of an old recognizer is ignored
    private bool _wanted;

    /// <summary>The wake word was heard. Raised on a background thread.</summary>
    public event Action? Heard;

    /// <summary>True while the microphone is being listened to.</summary>
    public bool IsListening => _recognizer is not null;

    /// <summary>Starts listening (does nothing if it already is).</summary>
    public async Task StartAsync()
    {
        _wanted = true;
        if (_recognizer is not null)
            return;

        var generation = ++_generation;
        SpeechRecognizer? recognizer = null;
        try
        {
            recognizer = new SpeechRecognizer(new Language("en-US"));
            recognizer.Constraints.Add(new SpeechRecognitionListConstraint(Phrases));
            var compiled = await recognizer.CompileConstraintsAsync();
            if (compiled.Status != SpeechRecognitionResultStatus.Success)
                throw new InvalidOperationException($"The wake word could not be prepared ({compiled.Status}).");

            // Stay on through silence; if Windows ends the session anyway, it is started again below.
            recognizer.ContinuousRecognitionSession.AutoStopSilenceTimeout = TimeSpan.FromDays(1);
            recognizer.ContinuousRecognitionSession.ResultGenerated += (_, e) =>
            {
                // Only ever one of the phrases above — never what else was said in the room.
                logger.Debug($"Wake word candidate: \"{e.Result.Text}\" ({e.Result.Confidence}, {e.Result.RawConfidence:0.00}).");
                if (generation == _generation
                    && e.Result.Confidence is SpeechRecognitionConfidence.High or SpeechRecognitionConfidence.Medium)
                {
                    Heard?.Invoke();
                }
            };
            recognizer.ContinuousRecognitionSession.Completed += (session, e) =>
            {
                if (generation != _generation)
                    return;
                logger.Debug($"Wake word session ended by Windows ({e.Status}).");
                _ = RestartAsync(generation);
            };

            if (generation != _generation || !_wanted)
            {
                recognizer.Dispose();
                return;
            }

            _recognizer = recognizer;
            await recognizer.ContinuousRecognitionSession.StartAsync();
            logger.Info("Wake word: listening for \"Aura\".");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // No recognizer for English, no microphone, or speech is switched off in Windows.
            logger.Warn($"Wake word could not start: {ex.Message}");
            if (ReferenceEquals(_recognizer, recognizer))
                _recognizer = null;
            recognizer?.Dispose();
        }
    }

    /// <summary>Stops listening and lets the microphone go.</summary>
    public void Stop()
    {
        _wanted = false;
        Release();
    }

    public void Dispose() => Stop();

    private async Task RestartAsync(int generation)
    {
        await Task.Delay(TimeSpan.FromSeconds(1));
        if (generation != _generation || !_wanted)
            return;
        Release();
        await StartAsync();
    }

    private void Release()
    {
        _generation++;
        var recognizer = _recognizer;
        _recognizer = null;
        if (recognizer is null)
            return;

        // Closing takes a moment; it must not hold up whoever asked.
        _ = Task.Run(async () =>
        {
            try
            {
                await recognizer.ContinuousRecognitionSession.CancelAsync();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Already stopped.
            }

            recognizer.Dispose();
        });
        logger.Debug("Wake word: stopped listening.");
    }
}
