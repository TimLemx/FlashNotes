using System;
using Avalonia;
using FlashNotes.Services;

namespace FlashNotes;

internal static class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static int Main(string[] args)
    {
        var gate = new SingleInstanceGate();

        if (!gate.IsPrimary)
        {
            // An instance (which owns the hotkey) is already running – just bring it to the front.
            gate.SignalExistingInstance();
            gate.Dispose();
            return 0;
        }

        try
        {
            return BuildAvaloniaApp()
                .AfterSetup(builder =>
                {
                    if (builder.Instance is App app)
                        app.InstanceGate = gate;
                })
                .StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            gate.Dispose();
        }
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
