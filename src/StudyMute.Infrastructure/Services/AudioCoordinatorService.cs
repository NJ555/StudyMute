using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Serilog;
using StudyMute.Core.Interfaces;
using StudyMute.Core.Models;
using StudyMute.Infrastructure.Audio;

namespace StudyMute.Infrastructure.Services;

public sealed class AudioCoordinatorService : IAudioCoordinator
{
    private readonly IAudioSessionMonitor        _monitor;
    private readonly IVolumeControlService       _volumeService;
    private readonly CoreAudioSessionResolver    _resolver;

    public IReadOnlyList<AppProfile> MusicProfiles { get; private set; } = new List<AppProfile>();
    public IReadOnlyList<AppProfile> StudyProfiles { get; private set; } = new List<AppProfile>();
    public FadeSettings FadeDownSettings { get; set; } = new(0.15f, 500);
    public FadeSettings FadeUpSettings   { get; set; } = new(1.00f, 500);

    public GlobalAudioState CurrentState { get; private set; } = GlobalAudioState.Idle;
    public event EventHandler<GlobalAudioState>? StateChanged;

    private readonly IActivityEngine _activityEngine;
    private readonly ConcurrentDictionary<string, AudioSession> _musicSessions = new();
    private readonly ConcurrentDictionary<string, AudioSession> _studySessions = new();
    private readonly ConcurrentDictionary<string, AudioSession> _allSessions = new();

    private CancellationTokenSource? _runningCts;
    private readonly object _lifecycleLock = new();
    public bool IsRunning => _runningCts != null;
    private bool _disposed;
    private bool _isStudyAudioActive = false;

    private const int SilenceWindowMs = 1000;
    private const int ConfirmTicks = 3;

    public AudioCoordinatorService(
        IAudioSessionMonitor monitor,
        IVolumeControlService volumeService,
        CoreAudioSessionResolver resolver,
        IActivityEngine activityEngine)
    {
        _monitor = monitor;
        _volumeService = volumeService;
        _resolver = resolver;
        _activityEngine = activityEngine;
    }

    public async Task StartAsync(CancellationToken externalCt)
    {
        lock (_lifecycleLock)
        {
            if (_runningCts != null)
            {
                Log.Warning("AudioCoordinatorService: StartAsync called while already running");
                return;
            }
            _runningCts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        }

        var ct = _runningCts.Token;

        _monitor.SessionStarted += OnSessionStarted;
        _monitor.SessionEnded += OnSessionEnded;
        _monitor.PeakLevelUpdated += OnPeakLevelUpdated;
        _activityEngine.GlobalStudyActivityChanged += OnGlobalStudyActivityChanged;

        Log.Information("AudioCoordinatorService: event subscriptions registered");
        await Task.CompletedTask; // Future proofing contract
    }

    public void Stop()
    {
        lock (_lifecycleLock)
        {
            if (_runningCts == null)
            {
                return;
            }

            // Strict Teardown Order:
            // 1. Unsubscribe to prevent new events from mutating state during shutdown
            _monitor.SessionStarted -= OnSessionStarted;
            _monitor.SessionEnded -= OnSessionEnded;
            _monitor.PeakLevelUpdated -= OnPeakLevelUpdated;
            _activityEngine.GlobalStudyActivityChanged -= OnGlobalStudyActivityChanged;

            // 2. Halt the detection loop & fade progressions
            try
            {
                _runningCts.Cancel();
            }
            finally
            {
                _runningCts.Dispose();
                _runningCts = null;
            }
        }
        
        // 3. Clear engine so no further triggers can occur
        _activityEngine.Clear();
        
        // 4. Restore Volumes safely
        _volumeService.RestoreAllOriginalVolumes();
        
        // 5. Wipe local reference caches safely
        _musicSessions.Clear();
        _studySessions.Clear();
        _allSessions.Clear();

        _isStudyAudioActive = false;

        TransitionTo(GlobalAudioState.Idle);
        
        Log.Information("AudioCoordinatorService: stopped subscriptions");
    }

    public void UpdateProfiles(IList<AppProfile> musicProfiles, IList<AppProfile> studyProfiles)
    {
        MusicProfiles = musicProfiles?.ToList() ?? new List<AppProfile>();
        StudyProfiles = studyProfiles?.ToList() ?? new List<AppProfile>();

        // Re-evaluate all currently active sessions against the new matchers
        foreach (var session in _allSessions.Values)
        {
            EvaluateSession(session);
        }
    }

    private void OnSessionStarted(object? sender, AudioSession session)
    {
        _allSessions[session.SessionIdentifier] = session;
        EvaluateSession(session);
    }

    private void OnSessionEnded(object? sender, AudioSession session)
    {
        string sessionId = session.SessionIdentifier;
        int pid = session.ProcessId;

        _allSessions.TryRemove(sessionId, out _);

        if (_musicSessions.TryRemove(sessionId, out _))
            _volumeService.RestoreOriginalVolume(sessionId);

        if (_studySessions.TryRemove(sessionId, out _))
            _activityEngine.RemoveSession(sessionId);
    }

    private void OnPeakLevelUpdated(object? sender, SessionPeakLevelArgs e)
    {
        bool isStudy = _studySessions.ContainsKey(e.SessionId);
        _activityEngine.ProcessPeakLevel(e.SessionId, e.PeakLevel, e.State, isStudy);
    }

    private void OnGlobalStudyActivityChanged(object? sender, bool isStudyActive)
    {
        // ActivityEngine handles the hysteresis (threshold > 3 ticks).
        // It tells us definitively: "Study audio has STARTED" or "Study audio has STOPPED".
        
        bool studyNowActive = _activityEngine.IsStudyActive;

        if (studyNowActive && !_isStudyAudioActive)
        {
            // Transition: Inactive -> Active
            _isStudyAudioActive = true;
            TransitionTo(GlobalAudioState.StudyAudioActive);
        }
        else if (!studyNowActive && _isStudyAudioActive)
        {
            // Transition: Active -> Inactive
            _isStudyAudioActive = false;
            TransitionTo(GlobalAudioState.Idle);
        }
    }

    private void EvaluateSession(AudioSession session)
    {
        int pid = session.ProcessId;
        string sessionId = session.SessionIdentifier;
        string name        = session.ProcessName;
        string displayName = session.FriendlyName ?? "";

        bool Matches(AppProfile p)
        {
            if (string.IsNullOrWhiteSpace(p.MatchingValue)) return false;

            if (p.MatchType == StudyMute.Core.Models.MatchType.ProcessName)
            {
                return name.Equals(p.MatchingValue, StringComparison.OrdinalIgnoreCase);
            }
            if (p.MatchType == StudyMute.Core.Models.MatchType.DisplayNameKeyword)
            {
                return displayName.Contains(p.MatchingValue, StringComparison.OrdinalIgnoreCase) ||
                       name.Contains(p.MatchingValue, StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }

        bool isStudy = StudyProfiles.Any(Matches);
        bool isMusic = MusicProfiles.Any(Matches) && !isStudy;

        bool wasMusic = _musicSessions.ContainsKey(sessionId);
        if (isMusic && !wasMusic)
        {
            _musicSessions[sessionId] = session;
            _volumeService.SnapshotOriginalVolume(sessionId);
            Log.Information("✓ Music session tracked: PID={Pid} Session={SessionId} \"{Name}\"", session.ProcessId, sessionId, session.ProcessName);

            if (CurrentState == GlobalAudioState.StudyAudioActive)
            {
                var ct = _runningCts?.Token ?? CancellationToken.None;
                _ = _volumeService.FadeAsync(sessionId, FadeDownSettings.TargetVolumePercent, FadeDownSettings, ct);
            }
        }
        else if (!isMusic && wasMusic)
        {
            if (_musicSessions.TryRemove(sessionId, out _))
            {
                _volumeService.RestoreOriginalVolume(sessionId);
                Log.Information("✗ Music session untracked: Session={SessionId}", sessionId);
            }
        }

        bool wasStudy = _studySessions.ContainsKey(sessionId);
        if (isStudy && !wasStudy)
        {
            _studySessions[sessionId] = session;
            Log.Information("✓ Study session tracked: PID={Pid} Session={SessionId} \"{Name}\"", session.ProcessId, sessionId, session.ProcessName);
            
            // User requested: "If i add this in study app then it should be 100%"
            // Force Study Apps to 100% volume to ensure they form the correct un-faded baseline.
            _volumeService.SetVolume(sessionId, 1.0f);
            
            // Recompute state immediately in case this new study app is already blasting audio
            OnGlobalStudyActivityChanged(this, _activityEngine.IsStudyActive);
        }
        else if (!isStudy && wasStudy)
        {
            if (_studySessions.TryRemove(sessionId, out _))
            {
                _activityEngine.RemoveSession(sessionId);
                Log.Information("✗ Study session untracked: Session={SessionId}", sessionId);
                
                // Crucial fix: recompute state IMMEDIATELY when a study app is removed
                // so we don't wait for the next polling tick to restore music.
                OnGlobalStudyActivityChanged(this, _activityEngine.IsStudyActive);
            }
        }
    }



    private void TransitionTo(GlobalAudioState next)
    {
        if (CurrentState == next)
            return;

        CurrentState = next;

        Log.Information("Coordinator: state → {State}", next);
        StateChanged?.Invoke(this, next);

        var ct = _runningCts?.Token ?? CancellationToken.None;

        if (next == GlobalAudioState.StudyAudioActive)
            FadeDownAllMusic(ct);
        else
            RestoreAllMusic();
    }

    private void FadeDownAllMusic(CancellationToken ct)
    {
        foreach (var (sessionId, _) in _musicSessions)
        {
            _ = _volumeService.FadeAsync(
                sessionId,
                FadeDownSettings.TargetVolumePercent,
                FadeDownSettings,
                ct);
        }
    }

    private void RestoreAllMusic()
    {
        foreach (var (sessionId, _) in _musicSessions)
            _volumeService.RestoreOriginalVolume(sessionId);
    }

    public void Dispose()
    {
        if (_disposed) return;

        _disposed = true;

        Stop();
        _runningCts?.Dispose();
        _monitor.Dispose();
    }
}
