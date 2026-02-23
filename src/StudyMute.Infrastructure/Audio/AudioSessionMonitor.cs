using System.Collections.Concurrent;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using Serilog;
using StudyMute.Core.Interfaces;
using StudyMute.Core.Models;

namespace StudyMute.Infrastructure.Audio;

/// <summary>
/// Event-driven audio session monitor using NAudio's public API:
/// - AudioSessionManager.OnSessionCreated event for new sessions
/// - AudioSessionManager.Sessions (SessionCollection) for initial enumeration
/// - IMMNotificationClient for default device changes
/// - IAudioSessionEventsHandler for per-session expiry detection
/// </summary>
public sealed class AudioSessionMonitor : IAudioSessionMonitor
{
    public event EventHandler<AudioSession>? SessionStarted;
    public event EventHandler<AudioSession>? SessionEnded;
    public event EventHandler<SessionPeakLevelArgs>? PeakLevelUpdated;
    public event EventHandler<SessionVolumeArgs>? VolumeChanged;

    private readonly CoreAudioSessionResolver _resolver;
    private readonly ConcurrentDictionary<string, AudioSession> _activeSessions = new();
    
    // Strong references to prevent GC collection of MTA COM callbacks
    private readonly ConcurrentDictionary<string, SessionEventsHandler> _eventHandlers = new();
    private readonly ConcurrentDictionary<string, AudioSessionControl> _sessionControls = new();

    private MMDeviceEnumerator?        _enumerator;
    private MMDevice?                  _device;
    private AudioSessionManager?       _sessionManager;
    private DeviceChangedNotification? _deviceNotification;

    private CancellationToken _ct;
    private bool _disposed;
    private volatile bool _isResetting;

    private readonly SemaphoreSlim _initSemaphore = new(1, 1);
    private CancellationTokenSource? _debounceCts;
    private string? _currentDeviceId;

    private bool _isDeviceNotificationRegistered;
    private Task? _monitorTask;
    private readonly object _lifecycleLock = new();

    public AudioSessionMonitor(CoreAudioSessionResolver resolver)
    {
        _resolver = resolver;
        _enumerator = new MMDeviceEnumerator();
        _deviceNotification = new DeviceChangedNotification(OnDeviceChanged);
    }



    public async Task StartAsync(CancellationToken ct)
    {
        // Prevent ghost loops by waiting for the old one to die asynchronously 
        // without blocking UI threads.
        var previousTask = _monitorTask;
        if (previousTask != null && !previousTask.IsCompleted)
        {
            try { await previousTask.ConfigureAwait(false); } catch { }
        }

        lock (_lifecycleLock)
        {
            _ct = ct;
            
            if (!_isDeviceNotificationRegistered && _enumerator != null && _deviceNotification != null)
            {
                try
                {
                    _enumerator.RegisterEndpointNotificationCallback(_deviceNotification);
                    _isDeviceNotificationRegistered = true;
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "AudioSessionMonitor: failed to register endpoint notification");
                }
            }

            // Start self-healing peak monitoring loop
            _monitorTask = Task.Run(() => MonitoringLoopAsync());
        }

        _ = Task.Run(() => InitialiseDeviceAsync());
    }

    private async Task MonitoringLoopAsync()
    {
        while (!_ct.IsCancellationRequested)
        {
            try
            {
                PollPeaks();
                await Task.Delay(120, _ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Log.Fatal(ex, "AudioSessionMonitor: Monitoring loop crashed. Attempting recovery next tick.");
                await Task.Delay(1000, CancellationToken.None); // Back off before retry
            }
        }
    }



    private void PollPeaks()
    {
        if (_isResetting) return;

        foreach (var sessionId in _activeSessions.Keys)
        {
            if (_sessionControls.TryGetValue(sessionId, out var ctrl))
            {
                try
                {
                    float peak = ctrl.AudioMeterInformation?.MasterPeakValue ?? 0f;
                    
                    int pid = (int)ctrl.GetProcessID;
                    var domainState = (SessionPlaybackState)ctrl.State;

                    PeakLevelUpdated?.Invoke(this, new SessionPeakLevelArgs(sessionId, pid, peak, domainState));
                }
                catch (System.Runtime.InteropServices.COMException ex)
                {
                    Log.Warning(ex, "AudioSessionMonitor: Transient session read failed for Session {SessionId}", sessionId);
                }
                catch (Exception)
                {
                    // Ignore transient deaths
                }
            }
        }
    }

    // ─── Device initialisation ────────────────────────────────────────────────

    private async Task InitialiseDeviceAsync()
    {
        // Ignore self-triggered or overlapping reinitialization attempts
        if (!await _initSemaphore.WaitAsync(0))
            return;

        try
        {
            if (_enumerator == null || _ct.IsCancellationRequested) return;

            var defaultDevice = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (defaultDevice == null) return;

            // Double-check ID inside the lock to filter out jitter
            if (defaultDevice.ID == _currentDeviceId)
            {
                // Discard the retrieved instance since we aren't using it
                defaultDevice.Dispose();
                return;
            }

            _isResetting = true;
            _currentDeviceId = defaultDevice.ID;
            Log.Information("AudioSessionMonitor: initialising on {Device}", defaultDevice.FriendlyName);

            // Signal termination for all currently tracked apps to ensure state machines clear out
            foreach(var sessionId in _activeSessions.Keys.ToList())
            {
                OnSessionExpired(sessionId); 
            }

            CleanupDevice();

            _activeSessions.Clear();
            _eventHandlers.Clear();

            _device = defaultDevice;
            _sessionManager = _device.AudioSessionManager;
            _sessionManager.OnSessionCreated += OnSessionCreated;

            var sessions = _sessionManager.Sessions;
            for (int i = 0; i < sessions.Count; i++)
                RegisterSession(sessions[i]);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "AudioSessionMonitor: failed to initialise audio device");
        }
        finally
        {
            _isResetting = false;
            _initSemaphore.Release();
        }
    }

    // ─── Session registration ─────────────────────────────────────────────────

    private void RegisterSession(AudioSessionControl ctrl)
    {
        try
        {
            int pid = (int)ctrl.GetProcessID;
            if (pid == 0) return; // skip system audio sessions

            string sessionId = ctrl.GetSessionIdentifier;
            string procName = TryGetProcessName(pid);
            float  volume   = ctrl.SimpleAudioVolume?.Volume ?? 1f;

            var session = new AudioSession(pid, sessionId, procName, ctrl.DisplayName, volume);
            _activeSessions[sessionId] = session;
            
            // Transfer ownership to Monitor dicts
            _sessionControls[sessionId] = ctrl;
            _resolver.AddOrUpdate(ctrl); // Demoted: resolver just listens

            // Create and persist strong reference to callback
            var handler = new SessionEventsHandler(sessionId, this);
            _eventHandlers[sessionId] = handler;

            ctrl.RegisterEventClient(handler);

            Log.Debug("AudioSessionMonitor: registered PID={Pid} Name={Name} SessionId={SessionId}", pid, procName, sessionId);
            SessionStarted?.Invoke(this, session);
        }
        catch (Exception ex)
        {
            // If registration fails, ensure we don't leak the wrapper
            ctrl.Dispose();
            Log.Warning(ex, "AudioSessionMonitor: failed to register session");
        }
    }

    // ─── Callbacks ────────────────────────────────────────────────────────────

    private void OnSessionCreated(object sender, IAudioSessionControl newSessionControl)
    {
        if (_ct.IsCancellationRequested || _isResetting) return;
        try
        {
            // Wrap the raw COM interface in NAudio's managed type
            var ctrl = new AudioSessionControl(newSessionControl);
            RegisterSession(ctrl);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "AudioSessionMonitor: OnSessionCreated error");
        }
    }

    internal void OnSessionExpired(string sessionId)
    {
        if (_isResetting && !_activeSessions.ContainsKey(sessionId)) return;

        if (_activeSessions.TryRemove(sessionId, out var session))
        {
            _resolver.Remove(sessionId);
            
            // Critical unregistration and Disposal flow
            if (_sessionControls.TryRemove(sessionId, out var ctrl))
            {
                if (_eventHandlers.TryRemove(sessionId, out var handler))
                {
                    try { ctrl.UnRegisterEventClient(handler); } catch { }
                }
                try { ctrl.Dispose(); } catch { }
            }

            Log.Debug("AudioSessionMonitor: session ended SessionId={SessionId}", sessionId);
            SessionEnded?.Invoke(this, session);
        }
    }

    internal void OnSessionVolumeChanged(string sessionId, float volume)
    {
        if (_isResetting) return;
        if (_activeSessions.TryGetValue(sessionId, out var session))
        {
            session.CurrentVolume = volume;
            VolumeChanged?.Invoke(this, new SessionVolumeArgs(sessionId, volume));
        }
    }

    private void OnDeviceChanged(string newDeviceId)
    {
        if (_disposed || _ct.IsCancellationRequested) return;

        _debounceCts?.Cancel();
        _debounceCts = new CancellationTokenSource();
        var token = _debounceCts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(500, token);
                await InitialiseDeviceAsync();
            }
            catch (OperationCanceledException) { }
        }, CancellationToken.None);
    }

    private static string TryGetProcessName(int pid)
    {
        try   { return System.Diagnostics.Process.GetProcessById(pid).ProcessName; }
        catch { return $"PID:{pid}"; }
    }

    public AudioSessionControl? GetSessionControl(string sessionId)
    {
        return _sessionControls.TryGetValue(sessionId, out var ctrl) ? ctrl : null;
    }

    public AudioSessionState GetSessionState(string sessionId)
    {
        if (_sessionControls.TryGetValue(sessionId, out var ctrl))
        {
            try { return ctrl.State; } catch { }
        }
        return AudioSessionState.AudioSessionStateExpired;
    }

    // ─── Cleanup ──────────────────────────────────────────────────────────────

    private void CleanupDevice()
    {
        if (_sessionManager != null)
        {
            try { _sessionManager.OnSessionCreated -= OnSessionCreated; } catch { }
            try { _sessionManager.Dispose(); } catch { }
            _sessionManager = null;
        }

        foreach (var sessionId in _sessionControls.Keys.ToList())
        {
            OnSessionExpired(sessionId);
        }

        if (_device != null)
        {
            try { _device.Dispose(); } catch { }
            _device = null;
        }

        _activeSessions.Clear();
    }

    public void Stop()
    {
        lock (_lifecycleLock)
        {
            _isResetting = true;
            
            try
            {
                CleanupDevice();
                if (_isDeviceNotificationRegistered && _enumerator != null && _deviceNotification != null)
                {
                    _enumerator.UnregisterEndpointNotificationCallback(_deviceNotification);
                    _isDeviceNotificationRegistered = false;
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "AudioSessionMonitor: error during Stop cleanup");
            }

            // Clear device identity so next Start does full init
            _currentDeviceId = string.Empty;

            // Notice we do NOT Wait() on _monitorTask here to avoid deadlocking the UI thread.
            // StartAsync safely awaits the dead loop before spawning a new one.

            _isResetting = false;
            Log.Information("AudioSessionMonitor: stopped and reset successfully");
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        
        try { _enumerator?.Dispose(); } catch { }
        _enumerator = null;
        _deviceNotification = null;
    }

    // ─── Per-session event handler ────────────────────────────────────────────

    private sealed class SessionEventsHandler : IAudioSessionEventsHandler
    {
        private readonly string _sessionId;
        private readonly AudioSessionMonitor _monitor;

        public SessionEventsHandler(string sessionId, AudioSessionMonitor monitor)
        {
            _sessionId = sessionId;
            _monitor = monitor;
        }

        public void OnSessionDisconnected(AudioSessionDisconnectReason disconnectReason)
            => _monitor.OnSessionExpired(_sessionId);

        public void OnStateChanged(AudioSessionState newState)
        {
            if (newState == AudioSessionState.AudioSessionStateExpired)
                _monitor.OnSessionExpired(_sessionId);
        }

        public void OnDisplayNameChanged(string newDisplayName)                                    { }
        public void OnIconPathChanged(string newIconPath)                                          { }
        public void OnSimpleVolumeChanged(float newVolume, bool newMute)                           { _monitor.OnSessionVolumeChanged(_sessionId, newVolume); }
        public void OnChannelVolumeChanged(uint channelCount, IntPtr newVolumes, uint changedCh)   { }
        public void OnGroupingParamChanged(ref Guid newGroupingParam)                              { }
        public void OnVolumeChanged(float volume, bool isMuted)                                    { }
    }

    // ─── Device change watcher ────────────────────────────────────────────────

    private sealed class DeviceChangedNotification : IMMNotificationClient
    {
        private readonly Action<string> _onChanged;

        public DeviceChangedNotification(Action<string> onChanged) => _onChanged = onChanged;

        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string deviceId)
        {
            if (flow == DataFlow.Render && role == Role.Multimedia)
                _onChanged(deviceId);
        }

        public void OnDeviceAdded(string pwstrDeviceId)                           { }
        public void OnDeviceRemoved(string deviceId)                              { }
        public void OnDeviceStateChanged(string deviceId, DeviceState newState)   { }
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }
}
