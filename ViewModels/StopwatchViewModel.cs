using System;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlashNotes.Services;
using FlashNotes.Services.Localization;

namespace FlashNotes.ViewModels;

/// <summary>
/// The stopwatch behind the clock in the header. Stores a start time plus the time of earlier
/// runs (in settings.json) instead of counting itself – so it keeps running correctly while the
/// window is hidden, across a restart of FlashNotes and through sleep. The ticker only drives
/// the display.
/// </summary>
public sealed partial class StopwatchViewModel : ObservableObject, IHeaderMenuViewModel
{
    private readonly SettingsStore settingsStore;
    private readonly DispatcherTimer ticker = new() { Interval = TimeSpan.FromMilliseconds(100) };

    public StopwatchViewModel(SettingsStore settingsStore)
    {
        this.settingsStore = settingsStore;
        ticker.Tick += (_, _) => RaiseTimeChanged();

        if (IsRunning)
            ticker.Start();

        Loc.Instance.LanguageChanged += RaiseStateChanged;
    }

    private DateTimeOffset? StartedUtc => settingsStore.Settings.StopwatchStartedUtc;

    private TimeSpan Accumulated => TimeSpan.FromMilliseconds(Math.Max(0, settingsStore.Settings.StopwatchElapsedMs));

    public TimeSpan Elapsed
    {
        get
        {
            var running = StartedUtc is { } started ? DateTimeOffset.UtcNow - started : TimeSpan.Zero;
            return Accumulated + (running > TimeSpan.Zero ? running : TimeSpan.Zero);
        }
    }

    public bool IsRunning => StartedUtc is not null;

    /// <summary>Running or paused with time on the clock: the header then shows the time next to the icon.</summary>
    public bool HasTime => IsRunning || Accumulated > TimeSpan.Zero;

    /// <summary>"0:42", "12:34", "1:02:03" – for the header.</summary>
    public string ElapsedText => Format(Elapsed);

    /// <summary>Tenths of a second, only in the big display of the menu.</summary>
    public string TenthsText =>
        "," + (Elapsed.Milliseconds / 100).ToString(CultureInfo.InvariantCulture);

    public string ToggleText => Loc.T(IsRunning ? "Stopwatch.Pause" : HasTime ? "Stopwatch.Resume" : "Stopwatch.Start");

    public string HeaderTip => Loc.T(IsRunning ? "Stopwatch.TipRunning" : "Stopwatch.Tip");

    public event Action? CloseRequested;

    /// <summary>"Insert into note": the text to write at the caret – the editor belongs to the view.</summary>
    public event Action<string>? InsertRequested;

    public void OnMenuOpening() => RaiseStateChanged();

    [RelayCommand(CanExecute = nameof(HasTime))]
    private void Insert()
    {
        InsertRequested?.Invoke("⏱ " + Format(Elapsed));
        CloseRequested?.Invoke();
    }

    [RelayCommand]
    private void Toggle()
    {
        var settings = settingsStore.Settings;
        if (IsRunning)
        {
            settings.StopwatchElapsedMs = (long)Elapsed.TotalMilliseconds;
            settings.StopwatchStartedUtc = null;
            ticker.Stop();
        }
        else
        {
            settings.StopwatchStartedUtc = DateTimeOffset.UtcNow;
            ticker.Start();
        }

        settingsStore.Save();
        RaiseStateChanged();
    }

    [RelayCommand(CanExecute = nameof(HasTime))]
    private void Reset()
    {
        var settings = settingsStore.Settings;
        settings.StopwatchElapsedMs = 0;
        settings.StopwatchStartedUtc = null;
        ticker.Stop();

        settingsStore.Save();
        RaiseStateChanged();
    }

    public static string Format(TimeSpan span)
    {
        var total = (long)span.TotalSeconds;
        var hours = total / 3600;
        var minutes = total / 60 % 60;
        var seconds = total % 60;
        return hours > 0
            ? $"{hours}:{minutes:00}:{seconds:00}"
            : $"{minutes}:{seconds:00}";
    }

    private void RaiseTimeChanged()
    {
        OnPropertyChanged(nameof(Elapsed));
        OnPropertyChanged(nameof(ElapsedText));
        OnPropertyChanged(nameof(TenthsText));
    }

    private void RaiseStateChanged()
    {
        RaiseTimeChanged();
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(HasTime));
        OnPropertyChanged(nameof(ToggleText));
        OnPropertyChanged(nameof(HeaderTip));
        ResetCommand.NotifyCanExecuteChanged();
        InsertCommand.NotifyCanExecuteChanged();
    }
}
