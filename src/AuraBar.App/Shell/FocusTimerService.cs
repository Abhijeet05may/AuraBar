using AuraBar.Core.Abstractions;
using AuraBar.Core.Models;
using Microsoft.UI.Dispatching;

namespace AuraBar.App.Shell;

/// <summary>
/// The focus timer, alive for the whole run of the app so it keeps going while the panel is
/// closed. It costs nothing while it runs: the time left is computed from the start time whenever
/// someone looks (the Today tab, the notch), and the only wake-up it schedules itself is one
/// single timer aimed at the moment the run ends.
/// </summary>
internal sealed class FocusTimerService(IAppLogger logger)
{
    private readonly FocusTimer _timer = new();
    private DispatcherQueueTimer? _finish;

    /// <summary>Raised (on the UI thread) when the timer starts, pauses, resumes, resets or changes length.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised (on the UI thread) when a run reaches zero, with the length of that run.</summary>
    public event EventHandler<TimeSpan>? Finished;

    /// <summary>The length of the run, as chosen with the presets.</summary>
    public TimeSpan Total => _timer.Total;

    public bool IsRunning => _timer.IsRunning;

    public bool IsPaused => _timer.IsPaused;

    /// <summary>When the running timer ends; <c>null</c> when it is not running.</summary>
    public DateTimeOffset? EndsAt => _timer.EndsAt;

    /// <summary>Time left right now.</summary>
    public TimeSpan Remaining => _timer.Remaining(DateTimeOffset.Now);

    /// <summary>Share of the run still ahead, 1 down to 0.</summary>
    public double RemainingShare => _timer.RemainingShare(DateTimeOffset.Now);

    /// <summary>Chooses the length (only while idle).</summary>
    public void SetTotal(TimeSpan total)
    {
        _timer.SetTotal(total);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Starts, pauses or resumes — whatever the one big button means right now.</summary>
    public void Toggle()
    {
        var now = DateTimeOffset.Now;
        if (_timer.IsRunning)
            _timer.Pause(now);
        else if (_timer.IsPaused)
            _timer.Resume(now);
        else
            _timer.Start(now);

        Arm();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Back to idle.</summary>
    public void Reset()
    {
        _timer.Reset();
        Arm();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Aims the one-shot timer at the end of the run, or cancels it when nothing is running.</summary>
    private void Arm()
    {
        _finish?.Stop();
        if (_timer.EndsAt is not { } endsAt)
            return;

        if (_finish is null)
        {
            _finish = DispatcherQueue.GetForCurrentThread().CreateTimer();
            _finish.IsRepeating = false;
            _finish.Tick += (_, _) => OnFinishTick();
        }

        var left = endsAt - DateTimeOffset.Now;
        _finish.Interval = left > TimeSpan.Zero ? left + TimeSpan.FromMilliseconds(30) : TimeSpan.FromMilliseconds(1);
        _finish.Start();
        logger.Debug("Timer started: focus finish (one-shot).");
    }

    private void OnFinishTick()
    {
        if (!_timer.IsFinished(DateTimeOffset.Now))
        {
            Arm(); // woken a touch early (or the PC slept): aim again
            return;
        }

        var length = _timer.Total;
        _timer.Reset();
        logger.Info($"Focus timer finished ({length.TotalMinutes:0.#} min).");
        Finished?.Invoke(this, length);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
