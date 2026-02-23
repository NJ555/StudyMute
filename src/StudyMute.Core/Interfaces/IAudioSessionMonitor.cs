using StudyMute.Core.Models;

namespace StudyMute.Core.Interfaces;

public sealed record LiveAudioSession(
    int ProcessId,
    string ProcessName,
    string DisplayName,
    float VolumePercent,
    bool IsPlaying,
    float PeakLevel = 0f);

public sealed class SessionPeakLevelArgs : EventArgs
{
    public int ProcessId { get; }
    public string SessionId { get; }
    public float PeakLevel { get; }
    public SessionPlaybackState State { get; }

    public SessionPeakLevelArgs(string sessionId, int processId, float peakLevel, SessionPlaybackState state)
    {
        SessionId = sessionId;
        ProcessId = processId;
        PeakLevel = peakLevel;
        State = state;
    }
}

public sealed class SessionVolumeArgs : EventArgs
{
    public string SessionId { get; }
    public float Volume { get; }

    public SessionVolumeArgs(string sessionId, float volume)
    {
        SessionId = sessionId;
        Volume = volume;
    }
}

/// <summary>
/// Monitors Windows audio sessions in an event-driven manner.
/// Push-model only. No polling allowed from consumers.
/// </summary>
public interface IAudioSessionMonitor : IDisposable
{
    event EventHandler<AudioSession>? SessionStarted;
    event EventHandler<AudioSession>? SessionEnded;
    event EventHandler<SessionPeakLevelArgs>? PeakLevelUpdated;
    event EventHandler<SessionVolumeArgs>? VolumeChanged;

    Task StartAsync(CancellationToken ct);
    void Stop();
}
