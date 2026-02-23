using StudyMute.Core.Models;

namespace StudyMute.Core.Interfaces;

/// <summary>
/// Implemented by PeakMeterActivityDetector (peak-level heuristic).
/// </summary>
public interface IAudioActivityDetector
{
    bool IsAvailable { get; }

    /// <summary>
    /// Classify a raw peak-meter sample (0–1).
    /// </summary>
    DetectionResult DetectActivity(float peakSample);
}
