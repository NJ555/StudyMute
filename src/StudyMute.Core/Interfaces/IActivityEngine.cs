using System.Collections.Concurrent;
using StudyMute.Core.Models;

namespace StudyMute.Core.Interfaces;

/// <summary>
/// Maintains hysteresis state to smooth out momentary volume spikes or drops,
/// preventing rapid start/stop flickering.
/// </summary>
public interface IActivityEngine
{
    event EventHandler<bool>? GlobalStudyActivityChanged;

    bool IsStudyActive { get; }

    /// <summary>Processes a new peak level and state for a specific session.</summary>
    void ProcessPeakLevel(string sessionId, float peak, SessionPlaybackState state, bool isStudyProfile);

    /// <summary>Removes a session from tracking and re-evaluates global state.</summary>
    void RemoveSession(string sessionId);
    
    /// <summary>Clears all tracking.</summary>
    void Clear();
}

public sealed class ActivityEngine : IActivityEngine
{
    public event EventHandler<bool>? GlobalStudyActivityChanged;

    private readonly IAudioActivityDetector _detector;
    private readonly ConcurrentDictionary<string, ActivityState> _activityStates = new();

    private const int SilenceWindowMs = 600;

    public ActivityEngine(IAudioActivityDetector detector)
    {
        _detector = detector;
    }

    public bool IsStudyActive => _activityStates.Values.Any(s => s.IsActive);

    public void ProcessPeakLevel(string sessionId, float peak, SessionPlaybackState sessionState, bool isStudyProfile)
    {
        if (!isStudyProfile) return;

        bool wasGlobalActive = IsStudyActive;
        var detection = _detector.DetectActivity(peak);

        _activityStates.AddOrUpdate(
            sessionId,
            _ => new ActivityState 
            { 
                IsActive = detection.IsSessionActive,
                LastActiveTime = detection.IsSessionActive ? DateTime.UtcNow : DateTime.MinValue 
            },
            (_, state) =>
            {
                lock (state)
                {
                    if (detection.IsSessionActive)
                    {
                        state.LastActiveTime = DateTime.UtcNow;
                        state.IsActive = true;
                    }
                    else
                    {
                        // Check if we are in the silence window
                        var timeSinceLastActive = DateTime.UtcNow - state.LastActiveTime;
                        
                        // Hybrid Fallback: If peak is exactly 0, but the windows session state is 
                        // unequivocally 'Active' (meaning it is theoretically playing, but the 
                        // meter is malfunctioning or it's a very quiet passage), we extend the 
                        // grace period slightly over the core silence window to avoid drops.
                        int effectiveWindow = sessionState == SessionPlaybackState.Active 
                                              ? SilenceWindowMs + 400 
                                              : SilenceWindowMs;

                        if (timeSinceLastActive.TotalMilliseconds >= effectiveWindow)
                        {
                            state.IsActive = false;
                        }
                    }
                    return state;
                }
            });

        EvaluateGlobalStateChange(wasGlobalActive);
    }

    public void RemoveSession(string sessionId)
    {
        bool wasGlobalActive = IsStudyActive;
        
        if (_activityStates.TryRemove(sessionId, out _))
        {
            EvaluateGlobalStateChange(wasGlobalActive);
        }
    }

    public void Clear()
    {
        bool wasGlobalActive = IsStudyActive;
        _activityStates.Clear();
        EvaluateGlobalStateChange(wasGlobalActive);
    }

    private void EvaluateGlobalStateChange(bool wasGlobalActive)
    {
        bool isGlobalActiveNow = IsStudyActive;
        if (wasGlobalActive != isGlobalActiveNow)
        {
            GlobalStudyActivityChanged?.Invoke(this, isGlobalActiveNow);
        }
    }

    private class ActivityState
    {
        public bool IsActive { get; set; }
        public DateTime LastActiveTime { get; set; }
    }
}
