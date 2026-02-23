using StudyMute.Core.Models;

namespace StudyMute.Core.Interfaces;

/// <summary>
/// Controls per-session volume with smooth fading via PeriodicTimer.
/// Original volumes are snapshotted once (TryAdd – no overwrite).
/// </summary>
public interface IVolumeControlService
{
    float GetCurrentVolume(string sessionId);

    /// <summary>Snapshot is a one-time operation per session – safe to call multiple times.</summary>
    void SnapshotOriginalVolume(string sessionId);

    void  SetVolume(string sessionId, float volume);
    Task  FadeAsync(string sessionId, float targetVolume, FadeSettings settings, CancellationToken ct);

    /// <summary>Restores the exact snapshotted original volume.</summary>
    void  RestoreOriginalVolume(string sessionId);
    void  RestoreAllOriginalVolumes();
}
