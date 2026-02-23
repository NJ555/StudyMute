using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Threading;
using System.Text.RegularExpressions;
using Serilog;
using StudyMute.Core.Interfaces;
using StudyMute.Core.Models;
using StudyMute.Infrastructure.Services;
using StudyMute.UI.Commands;
using StudyMute.UI.Logging;

namespace StudyMute.UI.ViewModels;

public enum MonitoringDisplayState { Idle, Monitoring, StudyAudioActive }

/// <summary>
/// Main ViewModel — drives all UI state.
/// Log entries capped at 500 (A6).
/// </summary>
public sealed class MainViewModel : INotifyPropertyChanged, IDisposable
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private readonly AudioCoordinatorService _coordinator;
    private readonly UiLogSink               _logSink;
    private readonly SettingsService         _settings;
    private readonly IAudioSessionMonitor    _monitor;
    private CancellationTokenSource?         _monitorCts;
    private bool _disposed;
    private readonly object _lifecycleLock = new();

    // ─── Observable state ─────────────────────────────────────────────────────

    private MonitoringDisplayState _state = MonitoringDisplayState.Idle;
    public MonitoringDisplayState State
    {
        get => _state;
        private set
        {
            _state = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsMonitoring));
            // Notify WPF that button enabled-states may have changed
            StartMonitoringCommand?.RaiseCanExecuteChanged();
            StopMonitoringCommand?.RaiseCanExecuteChanged();
        }
    }

    public bool IsMonitoring => State != MonitoringDisplayState.Idle;

    private double _volumeFadePercent = 20d;
    public double VolumeFadePercent
    {
        get => _volumeFadePercent;
        set
        {
            if (value == _volumeFadePercent) return;
            _volumeFadePercent = value;
            OnPropertyChanged();
            UpdateCoordinatorSettings();
            SaveSettings();
        }
    }

    private double _fadeDurationMs = 500d;
    public double FadeDurationMs
    {
        get => _fadeDurationMs;
        set
        {
            if (value == _fadeDurationMs) return;
            _fadeDurationMs = value;
            OnPropertyChanged();
            UpdateCoordinatorSettings();
            SaveSettings();
        }
    }

    private bool _isDarkMode;
    public bool IsDarkMode
    {
        get => _isDarkMode;
        set { _isDarkMode = value; OnPropertyChanged(); }
    }

    public ObservableCollection<AppProfileViewModel> MusicApps { get; } = new();
    public ObservableCollection<AppProfileViewModel> StudyApps { get; } = new();

    /// <summary>Live audio sessions for the inspector panel.</summary>
    public ObservableCollection<AudioSessionViewModel> ActiveSessions { get; } = new();

    /// <summary>Log entries – capped at 500 (A6).</summary>
    public ObservableCollection<string> LogEntries { get; } = new();

    // ─── Commands ─────────────────────────────────────────────────────────────

    public AsyncRelayCommand StartMonitoringCommand { get; }
    public RelayCommand      StopMonitoringCommand  { get; }
    public RelayCommand      AddMusicAppCommand     { get; }
    public RelayCommand      RemoveMusicAppCommand  { get; }
    public RelayCommand      AddStudyAppCommand     { get; }
    public RelayCommand      RemoveStudyAppCommand  { get; }

    public RelayCommand      UseAsMusicCommand { get; }
    public RelayCommand      UseAsStudyCommand { get; }

    public RelayCommand      ToggleThemeCommand     { get; }

    // ─── Constructor ──────────────────────────────────────────────────────────

    public MainViewModel(
        AudioCoordinatorService coordinator, 
        UiLogSink logSink, 
        SettingsService settings,
        IAudioSessionMonitor monitor)
    {
        _coordinator = coordinator;
        _logSink     = logSink;
        _settings    = settings;
        _monitor     = monitor;

        _logSink.LogEmitted += AppendLog;
        _coordinator.StateChanged += OnCoordinatorStateChanged;

        StartMonitoringCommand = new AsyncRelayCommand(StartMonitoringAsync, () => !IsMonitoring);
        StopMonitoringCommand  = new RelayCommand(_ => StopMonitoring(),     _ => IsMonitoring);
        AddMusicAppCommand     = new RelayCommand(_ => PromptAndAddApp(AppRole.Music));
        RemoveMusicAppCommand  = new RelayCommand(p  => RemoveApp(p, MusicApps));
        AddStudyAppCommand     = new RelayCommand(_ => PromptAndAddApp(AppRole.Study));
        RemoveStudyAppCommand  = new RelayCommand(p  => RemoveApp(p, StudyApps));

        UseAsMusicCommand = new RelayCommand(s => UseSessionAs(s, AppRole.Music));
        UseAsStudyCommand = new RelayCommand(s => UseSessionAs(s, AppRole.Study));

        ToggleThemeCommand = new RelayCommand(_ => ToggleTheme());

        LoadSettings();

        // Hook up save triggers after loading so we don't spam saves during load
        MusicApps.CollectionChanged += (_, _) => { SyncCoordinatorProfiles(); SaveSettings(); };
        StudyApps.CollectionChanged += (_, _) => { SyncCoordinatorProfiles(); SaveSettings(); };

        SyncCoordinatorProfiles();
        UpdateCoordinatorSettings();

        // Wire up async push events from hardware layer
        _monitor.SessionStarted += OnSessionStarted;
        _monitor.SessionEnded += OnSessionEnded;
        _monitor.PeakLevelUpdated += OnPeakLevelUpdated;
        _monitor.VolumeChanged += OnVolumeChanged;
    }

    private void OnSessionStarted(object? sender, AudioSession session)
    {
        Application.Current.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (ActiveSessions.Any(a => a.ProcessId == session.ProcessId)) return;

            ActiveSessions.Add(new AudioSessionViewModel
            {
                ProcessId   = session.ProcessId,
                SessionId   = session.SessionIdentifier,
                ProcessName = session.ProcessName,
                DisplayName = string.IsNullOrWhiteSpace(session.FriendlyName) ? session.ProcessName : session.FriendlyName,
                VolumePercent = session.CurrentVolume * 100f,
                IsPlaying   = false
            });
            UpdateProfileStatus();
        }));
    }

    private void OnSessionEnded(object? sender, AudioSession session)
    {
        Application.Current.Dispatcher.BeginInvoke(new Action(() =>
        {
            var existing = ActiveSessions.FirstOrDefault(a => a.ProcessId == session.ProcessId);
            if (existing != null)
            {
                ActiveSessions.Remove(existing);
                UpdateProfileStatus();
            }
        }));
    }

    private void OnPeakLevelUpdated(object? sender, SessionPeakLevelArgs args)
    {
        Application.Current.Dispatcher.BeginInvoke(new Action(() =>
        {
            var existing = ActiveSessions.FirstOrDefault(a => a.ProcessId == args.ProcessId);
            if (existing != null)
            {
                bool wasPlaying = existing.IsPlaying;
                existing.IsPlaying = args.PeakLevel > 0.001f;
                
                if (wasPlaying != existing.IsPlaying)
                {
                    UpdateProfileStatus();
                }
            }
        }));
    }

    private void OnVolumeChanged(object? sender, SessionVolumeArgs args)
    {
        Application.Current.Dispatcher.BeginInvoke(new Action(() =>
        {
            var existing = ActiveSessions.FirstOrDefault(a => a.SessionId == args.SessionId);
            if (existing != null)
            {
                existing.VolumePercent = args.Volume * 100f;
            }
        }));
    }

    // Evaluate live collections to toggle IsActive green status dots in the UI list
    private void UpdateProfileStatus()
    {
        void CheckProfiles(ObservableCollection<AppProfileViewModel> profiles)
        {
            foreach (var p in profiles)
            {
                bool isActive = false;
                if (!string.IsNullOrWhiteSpace(p.MatchingValue))
                {
                    foreach (var session in ActiveSessions)
                    {
                        if (p.MatchType == MatchType.ProcessName)
                        {
                            if (session.ProcessName.Equals(p.MatchingValue, StringComparison.OrdinalIgnoreCase))
                            {
                                if (session.IsPlaying) { isActive = true; break; }
                            }
                        }
                        else if (p.MatchType == MatchType.DisplayNameKeyword)
                        {
                            if (session.ProcessName.Contains(p.MatchingValue, StringComparison.OrdinalIgnoreCase) ||
                                session.DisplayName.Contains(p.MatchingValue, StringComparison.OrdinalIgnoreCase))
                            {
                                if (session.IsPlaying) { isActive = true; break; }
                            }
                        }
                    }
                }
                if (p.IsActive != isActive)
                    p.IsActive = isActive;
            }
        }

        CheckProfiles(MusicApps);
        CheckProfiles(StudyApps);
    }

    private void LoadSettings()
    {
        var cfg = _settings.LoadSettings();
        if (cfg != null)
        {
            _volumeFadePercent = cfg.VolumeFadePercent;
            _fadeDurationMs    = cfg.FadeDurationMs;
            _isDarkMode        = cfg.IsDarkMode;
            foreach (var p in cfg.MusicProfiles) MusicApps.Add(AppProfileViewModel.FromModel(p));
            foreach (var p in cfg.StudyProfiles) StudyApps.Add(AppProfileViewModel.FromModel(p));
            OnPropertyChanged(nameof(VolumeFadePercent));
            OnPropertyChanged(nameof(FadeDurationMs));
            OnPropertyChanged(nameof(IsDarkMode));
        }
        else
        {
            // First run defaults
            MusicApps.Add(new AppProfileViewModel { FriendlyName = "Spotify", MatchingValue = "spotify", MatchType = MatchType.ProcessName, Role = AppRole.Music });
            StudyApps.Add(new AppProfileViewModel { FriendlyName = "Browser", MatchingValue = "chrome",  MatchType = MatchType.ProcessName, Role = AppRole.Study });
            StudyApps.Add(new AppProfileViewModel { FriendlyName = "Teams",   MatchingValue = "teams",   MatchType = MatchType.ProcessName, Role = AppRole.Study });
        }
        ApplyTheme();
    }

    private void SaveSettings()
    {
        if (_disposed) return;
        _settings.SaveSettings(new AppSettings(
            MusicProfiles: MusicApps.Select(v => v.ToModel()).ToList(),
            StudyProfiles: StudyApps.Select(v => v.ToModel()).ToList(),
            VolumeFadePercent: VolumeFadePercent,
            FadeDurationMs: FadeDurationMs,
            IsDarkMode: IsDarkMode
        ));
    }

    private void ToggleTheme()
    {
        IsDarkMode = !IsDarkMode;
        ApplyTheme();
        SaveSettings();
    }

    private void ApplyTheme()
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            var dicts = Application.Current.Resources.MergedDictionaries;
            var themeDict = dicts.FirstOrDefault(d => d.Source != null && d.Source.OriginalString.Contains("Theme"));
            
            if (themeDict != null)
            {
                var newTheme = new ResourceDictionary { Source = new Uri(IsDarkMode ? "/Styles/ThemeDark.xaml" : "/Styles/ThemeColors.xaml", UriKind.Relative) };
                
                int index = dicts.IndexOf(themeDict);
                dicts.RemoveAt(index);
                dicts.Insert(index, newTheme);
            }
        });
    }

    private void SyncCoordinatorProfiles()
    {
        _coordinator.UpdateProfiles(
            MusicApps.Select(a => a.ToModel()).ToList(),
            StudyApps.Select(a => a.ToModel()).ToList()
        );
    }

    private void UpdateCoordinatorSettings()
    {
        _coordinator.FadeDownSettings = new FadeSettings((float)(VolumeFadePercent / 100.0), (int)FadeDurationMs);
        _coordinator.FadeUpSettings   = new FadeSettings(1.0f, (int)FadeDurationMs);
    }

    // ─── Monitoring control ───────────────────────────────────────────────────

    private async Task StartMonitoringAsync(CancellationToken _)
    {
        lock (_lifecycleLock)
        {
            if (IsMonitoring)
            {
                Log.Warning("MainViewModel: StartMonitoringAsync called but already monitoring");
                return;
            }
            State = MonitoringDisplayState.Monitoring;
        }

        SyncCoordinatorProfiles();
        UpdateCoordinatorSettings();

        // Clean up any stale tokens definitively
        try
        {
            _monitorCts?.Cancel();
        }
        catch (ObjectDisposedException) { }
        finally
        {
            _monitorCts?.Dispose();
            _monitorCts = new CancellationTokenSource();
        }

        Log.Information("MainViewModel: monitoring started");

        try
        {
            await _coordinator.StartAsync(_monitorCts.Token).ConfigureAwait(false);
            await _monitor.StartAsync(_monitorCts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "MainViewModel: StartMonitoring error");
            lock (_lifecycleLock)
            {
                State = MonitoringDisplayState.Idle;
            }
        }
    }

    private void StopMonitoring()
    {
        lock (_lifecycleLock)
        {
            if (!IsMonitoring)
            {
                return;
            }
            State = MonitoringDisplayState.Idle;
        }

        Log.Information("MainViewModel: stopping monitoring...");

        try
        {
            _monitorCts?.Cancel();
        }
        finally
        {
            _monitorCts?.Dispose();
            _monitorCts = null;
        }

        _monitor.Stop();
        _coordinator.Stop();

        Log.Information("MainViewModel: monitoring stopped");
    }

    // ─── App lists ────────────────────────────────────────────────────────────

    private void PromptAndAddApp(AppRole role)
    {
        // Simple input dialog (injected via dialog service in production; inline for MVP)
        var dialog = new Views.AddAppDialog(role)
        {
            // Centre dialog over the main window and block alt-tabbing to it separately
            Owner = System.Windows.Application.Current?.MainWindow
        };
        if (dialog.ShowDialog() == true && dialog.Result != null)
        {
            var collection = role == AppRole.Music ? MusicApps : StudyApps;
            collection.Add(dialog.Result);
        }
    }

    private void RemoveApp(object? param, ObservableCollection<AppProfileViewModel> collection)
    {
        if (param is AppProfileViewModel vm)
            collection.Remove(vm);
    }

    private void UseSessionAs(object? param, AppRole role)
    {
        var session = param as AudioSessionViewModel;
        if (session == null) return;
        
        // Auto-fill a new profile using the session's DisplayName (or ProcessName)
        var keyword = string.IsNullOrWhiteSpace(session.DisplayName) ? session.ProcessName : session.DisplayName;
        
        var profile = new AppProfileViewModel
        {
            FriendlyName  = session.ProcessName,
            MatchingValue = keyword,
            MatchType     = MatchType.DisplayNameKeyword,
            Role          = role
        };

        var collection = role == AppRole.Music ? MusicApps : StudyApps;
        collection.Add(profile);
    }


    // ─── Coordinator state callback ───────────────────────────────────────────

    private void OnCoordinatorStateChanged(object? sender, GlobalAudioState state)
    {
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            // If monitoring was stopped (_monitorCts cancelled), ignore this
            // callback — Stop() fires StateChanged(Idle) synchronously which
            // would otherwise race against State = Idle set in StopMonitoring.
            if (_monitorCts == null || _monitorCts.IsCancellationRequested) return;

            State = state == GlobalAudioState.StudyAudioActive
                ? MonitoringDisplayState.StudyAudioActive
                : MonitoringDisplayState.Monitoring;
        });
    }

    // ─── Log (A6: cap at 500) ─────────────────────────────────────────────────

    private void AppendLog(string entry)
    {
        if (LogEntries.Count >= 500)
            LogEntries.RemoveAt(0);
        LogEntries.Add(entry);
    }

    // ─── INotifyPropertyChanged ───────────────────────────────────────────────

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _logSink.LogEmitted -= AppendLog;
        _coordinator.StateChanged -= OnCoordinatorStateChanged;
        StopMonitoring();
        _monitorCts?.Dispose();
    }
}
