using System;
using System.Threading;

namespace FlashNotes.Services;

/// <summary>
/// Ensures only one FlashNotes instance runs (two instances would fight over the global
/// hotkey). A second launch wakes up the running instance instead.
/// </summary>
public sealed class SingleInstanceGate : IDisposable
{
    private const string MutexName = @"Local\FlashNotes.Instance";
    private const string EventName = @"Local\FlashNotes.Activate";

    private readonly Mutex mutex;
    private readonly EventWaitHandle activate;
    private readonly ManualResetEventSlim stop = new(false);
    private Thread? listener;
    private bool ownsMutex;
    private bool disposed;

    public SingleInstanceGate()
    {
        mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        IsPrimary = createdNew;
        ownsMutex = createdNew;
        activate = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
    }

    /// <summary>false = an instance is already running.</summary>
    public bool IsPrimary { get; }

    /// <summary>Wakes up the already running instance (to be called by the second launch).</summary>
    public void SignalExistingInstance() => activate.Set();

    /// <summary>Listens for second launches in the background and then calls <paramref name="onActivate"/>.</summary>
    public void ListenForActivation(Action onActivate)
    {
        if (listener is not null)
            return;

        listener = new Thread(() =>
        {
            var handles = new WaitHandle[] { activate, stop.WaitHandle };
            while (WaitHandle.WaitAny(handles) == 0)
                onActivate();
        })
        {
            IsBackground = true,
            Name = "FlashNotes SingleInstance",
        };
        listener.Start();
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        stop.Set();
        listener?.Join(TimeSpan.FromSeconds(1));

        if (ownsMutex)
        {
            try
            {
                mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Not our thread – irrelevant at process exit anyway.
            }

            ownsMutex = false;
        }

        mutex.Dispose();
        activate.Dispose();
        stop.Dispose();
    }
}
