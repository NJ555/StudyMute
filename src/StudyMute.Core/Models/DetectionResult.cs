namespace StudyMute.Core.Models;

/// <summary>Output of the activity detection step.</summary>
/// <param name="IsSessionActive">True when the sample exceeds the activity threshold.</param>
/// <param name="PeakLevel">Raw IAudioMeterInformation peak value (0–1).</param>
public sealed record DetectionResult(
    bool  IsSessionActive,
    float PeakLevel,
    float Confidence = 1f);
