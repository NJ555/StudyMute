namespace StudyMute.Core.Models;

public enum InterpolationMode { Linear, EaseInOut }

/// <summary>Configuration for a smooth volume fade transition.</summary>
public sealed record FadeSettings(
    float             TargetVolumePercent,          // 0.0 – 1.0
    int               DurationMs        = 500,
    InterpolationMode Mode              = InterpolationMode.EaseInOut);
