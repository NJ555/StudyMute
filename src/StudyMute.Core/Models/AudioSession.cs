namespace StudyMute.Core.Models;

/// <summary>Represents a live Windows audio session snapshot.</summary>
public sealed record AudioSession(
    int    ProcessId,
    string SessionIdentifier,
    string ProcessName,
    string FriendlyName,
    float  InitialVolume)
{
    public float CurrentVolume { get; set; } = InitialVolume;
}
