using System.Windows.Threading;
using Serilog.Core;
using Serilog.Events;

namespace StudyMute.UI.Logging;

/// <summary>
/// Serilog sink that forwards log events to the UI thread
/// and notifies subscribers (MainViewModel) safely.
/// </summary>
public sealed class UiLogSink : ILogEventSink
{
    public event Action<string>? LogEmitted;

    private readonly Dispatcher _dispatcher;

    public UiLogSink(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public void Emit(LogEvent logEvent)
    {
        string message = $"[{logEvent.Timestamp:HH:mm:ss}] [{logEvent.Level.ToString()[..3].ToUpper()}] " +
                         logEvent.RenderMessage();
        if (logEvent.Exception != null)
            message += $"\n  {logEvent.Exception.Message}";

        _dispatcher.InvokeAsync(() => LogEmitted?.Invoke(message), DispatcherPriority.Background);
    }
}
