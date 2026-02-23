using StudyMute.Core.Models;

namespace StudyMute.Core.Interfaces;

/// <summary>High-level orchestration contract; UI-independent.</summary>
public interface IAudioCoordinator : IDisposable
{
    GlobalAudioState CurrentState { get; }
    event EventHandler<GlobalAudioState>? StateChanged;

    Task StartAsync(CancellationToken ct);
    void Stop();
    
    void UpdateProfiles(IList<AppProfile> musicProfiles, IList<AppProfile> studyProfiles);
}
