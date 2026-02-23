namespace StudyMute.Core.Models;

/// <summary>
/// Domain representation of a Windows Audio Session State.
/// This decouples the Core project from NAudio.CoreAudioApi.AudioSessionState.
/// </summary>
public enum SessionPlaybackState
{
    Inactive = 0,
    Active = 1,
    Expired = 2
}
