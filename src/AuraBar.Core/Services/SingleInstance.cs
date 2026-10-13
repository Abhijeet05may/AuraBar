using AuraBar.Core.Interop;

namespace AuraBar.Core.Services;

/// <summary>
/// Makes the app single-instance per user session. The first process holds a named mutex and
/// listens on a named event; a later process signals that event and exits, which the first one
/// turns into "show the panel". Waiting on the event costs no CPU.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _activate;
    private RegisteredWaitHandle? _registration;

    private SingleInstance(Mutex mutex, EventWaitHandle activate)
    {
        _mutex = mutex;
        _activate = activate;
    }

    /// <summary>
    /// Claims the instance <paramref name="name"/>. Returns <c>null</c> when another process
    /// already owns it — that process has then been asked to activate itself.
    /// </summary>
    public static SingleInstance? TryAcquire(string name)
    {
        var mutex = new Mutex(initiallyOwned: false, $@"Local\{name}.Instance", out var isFirst);
        var activate = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{name}.Activate");
        if (isFirst)
            return new SingleInstance(mutex, activate);

        // Let the running instance take the foreground: Windows only allows that if the
        // process that currently may (this one, just launched by the user) passes the right on.
        NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);
        activate.Set();
        activate.Dispose();
        mutex.Dispose();
        return null;
    }

    /// <summary>
    /// Calls <paramref name="onActivated"/> (on a thread-pool thread) every time another launch
    /// hands over to this instance.
    /// </summary>
    public void Listen(Action onActivated)
    {
        ArgumentNullException.ThrowIfNull(onActivated);
        if (_registration is not null)
            throw new InvalidOperationException("Already listening.");
        _registration = ThreadPool.RegisterWaitForSingleObject(
            _activate, (_, _) => onActivated(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _registration?.Unregister(null);
        _registration = null;
        _activate.Dispose();
        _mutex.Dispose();
    }
}
