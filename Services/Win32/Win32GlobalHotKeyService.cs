using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Threading;
using FlashNotes.Services.Localization;

namespace FlashNotes.Services.Win32;

/// <summary>
/// Global hotkey via <c>RegisterHotKey</c>.
///
/// Important: <c>WM_HOTKEY</c> is only delivered to the thread that registered the hotkey.
/// That's why this service runs its own thread with an invisible "message-only window" and
/// its own message loop – independent of whether Avalonia's main window currently exists or
/// is hidden.
/// </summary>
public sealed class Win32GlobalHotKeyService : IGlobalHotKeyService
{
    private const int HotKeyId = 0x4C31;
    private const uint WmRebind = NativeMethods.WM_APP + 1;
    private const uint WmShutdown = NativeMethods.WM_APP + 2;

    private readonly Action<Action> dispatchToUi;
    private readonly string className = "FlashNotes.HotKeyWindow." + Guid.NewGuid().ToString("N");
    private readonly ManualResetEventSlim windowReady = new(false);
    private readonly ManualResetEventSlim bindFinished = new(false);
    private readonly object bindLock = new();

    // Must be kept in a field: the GC must not collect the delegate while Windows
    // still holds the function pointer.
    private NativeMethods.WndProcDelegate? wndProc;

    private Thread? thread;
    private IntPtr hwnd;
    private ushort classAtom;
    private HotKeyGesture? pendingGesture;
    private string? bindError;
    private bool disposed;

    public Win32GlobalHotKeyService(Action<Action> dispatchToUi)
    {
        this.dispatchToUi = dispatchToUi;
    }

    public event Action? Pressed;

    public HotKeyGesture? Current { get; private set; }

    public bool TryBind(HotKeyGesture gesture, [NotNullWhen(false)] out string? error)
    {
        if (disposed)
        {
            error = Loc.T("HotKey.Error.Stopped");
            return false;
        }

        EnsureThread();

        if (hwnd == IntPtr.Zero)
        {
            error = Loc.T("HotKey.Error.NoWindow");
            return false;
        }

        lock (bindLock)
        {
            pendingGesture = gesture;
            bindError = null;
            bindFinished.Reset();

            if (!NativeMethods.PostMessage(hwnd, WmRebind, IntPtr.Zero, IntPtr.Zero))
            {
                error = Loc.T("HotKey.Error.PostFailed", Marshal.GetLastWin32Error());
                return false;
            }

            if (!bindFinished.Wait(TimeSpan.FromSeconds(5)))
            {
                error = Loc.T("HotKey.Error.Timeout");
                return false;
            }

            error = bindError;
            if (error is null)
                Current = gesture;

            return error is null;
        }
    }

    private void EnsureThread()
    {
        if (thread is not null)
            return;

        thread = new Thread(ThreadMain)
        {
            IsBackground = true,
            Name = "FlashNotes HotKey",
        };
        thread.Start();
        windowReady.Wait(TimeSpan.FromSeconds(5));
    }

    private void ThreadMain()
    {
        try
        {
            wndProc = WndProc;
            var instance = NativeMethods.GetModuleHandle(null);

            var wndClass = new NativeMethods.WNDCLASSEX
            {
                cbSize = Marshal.SizeOf<NativeMethods.WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(wndProc),
                hInstance = instance,
                lpszClassName = className,
            };

            classAtom = NativeMethods.RegisterClassEx(ref wndClass);
            if (classAtom == 0)
                return;

            // Deliberately not "FlashNotes": the name must not collide with the real window.
            hwnd = NativeMethods.CreateWindowEx(
                0, className, "FlashNotes HotKey Sink", 0, 0, 0, 0, 0,
                NativeMethods.HWND_MESSAGE, IntPtr.Zero, instance, IntPtr.Zero);
        }
        finally
        {
            windowReady.Set();
        }

        if (hwnd == IntPtr.Zero)
            return;

        while (NativeMethods.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            NativeMethods.TranslateMessage(ref msg);
            NativeMethods.DispatchMessage(ref msg);
        }

        if (classAtom != 0)
            NativeMethods.UnregisterClass(className, NativeMethods.GetModuleHandle(null));
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case NativeMethods.WM_HOTKEY when wParam.ToInt32() == HotKeyId:
            {
                var handler = Pressed;
                if (handler is not null)
                    dispatchToUi(handler);
                return IntPtr.Zero;
            }

            case WmRebind:
                Bind();
                return IntPtr.Zero;

            case WmShutdown:
                NativeMethods.UnregisterHotKey(hWnd, HotKeyId);
                NativeMethods.DestroyWindow(hWnd);
                return IntPtr.Zero;

            case NativeMethods.WM_DESTROY:
                NativeMethods.PostQuitMessage(0);
                return IntPtr.Zero;
        }

        return NativeMethods.DefWindowProc(hWnd, msg, wParam, lParam);
    }

    /// <summary>Runs on the hotkey thread – RegisterHotKey may only be called here.</summary>
    private void Bind()
    {
        try
        {
            NativeMethods.UnregisterHotKey(hwnd, HotKeyId);

            var gesture = pendingGesture;
            if (gesture is null)
            {
                bindError = Loc.T("HotKey.Error.Missing");
                return;
            }

            // MOD_NOREPEAT: holding the keys down must not toggle the window at the keyboard repeat rate.
            var modifiers = (uint)gesture.Modifiers | NativeMethods.MOD_NOREPEAT;

            if (NativeMethods.RegisterHotKey(hwnd, HotKeyId, modifiers, gesture.VirtualKey))
            {
                bindError = null;
                return;
            }

            var code = Marshal.GetLastWin32Error();
            bindError = code == NativeMethods.ERROR_HOTKEY_ALREADY_REGISTERED
                ? Loc.T("HotKey.Error.Taken", gesture.Display)
                : Loc.T("HotKey.Error.Failed", gesture.Display, code);
        }
        finally
        {
            bindFinished.Set();
        }
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;

        if (hwnd != IntPtr.Zero)
            NativeMethods.PostMessage(hwnd, WmShutdown, IntPtr.Zero, IntPtr.Zero);

        thread?.Join(TimeSpan.FromSeconds(2));
        hwnd = IntPtr.Zero;
        wndProc = null;

        windowReady.Dispose();
        bindFinished.Dispose();
    }
}
