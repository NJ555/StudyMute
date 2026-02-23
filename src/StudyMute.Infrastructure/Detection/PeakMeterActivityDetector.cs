using StudyMute.Core.Interfaces;
using StudyMute.Core.Models;

namespace StudyMute.Infrastructure.Detection;

/// <summary>
/// Activity detector using IAudioMeterInformation peak level only.
/// No PCM capture, no FFT, no loopback – just peak metering per session.
/// </summary>
public sealed class PeakMeterActivityDetector : IAudioActivityDetector
{
    /// <summary>
    /// Peak level at or above this threshold is classified as active.
    /// Default 0.02 (2% of full scale) filters absolute silence.
    /// </summary>
    public float ActivityThreshold { get; set; } = 0.02f;

    public bool IsAvailable => true;

    public DetectionResult DetectActivity(float peakSample)
    {
        bool isActive = peakSample >= ActivityThreshold;
        return new DetectionResult(isActive, peakSample);
    }
}
