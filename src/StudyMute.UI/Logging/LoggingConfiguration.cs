using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace StudyMute.UI.Logging;

/// <summary>
/// Configures Serilog with file rolling and a UI sink.
/// Must be called before any other service is constructed.
/// </summary>
public static class LoggingConfiguration
{
    public static void Initialise(UiLogSink uiSink)
    {
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.File(
                path: "logs/studymute-.log",
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7,
                outputTemplate: "{Timestamp:HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
            .WriteTo.Sink(uiSink, LogEventLevel.Information)
            .CreateLogger();
    }
}
