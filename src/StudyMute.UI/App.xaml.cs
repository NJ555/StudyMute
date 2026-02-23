using System.Threading;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using StudyMute.Core.Interfaces;
using StudyMute.Infrastructure.Audio;
using StudyMute.Infrastructure.Detection;
using StudyMute.Infrastructure.Services;
using StudyMute.UI.Logging;
using StudyMute.UI.ViewModels;

namespace StudyMute.UI;

public partial class App : Application
{
    private const string MutexName = "StudyMute_SingleInstance_v1";
    private Mutex? _mutex;
    private IServiceProvider? _services;

    protected override void OnStartup(StartupEventArgs e)
    {
        // A7: Single-instance guard
        _mutex = new Mutex(true, MutexName, out bool isFirstInstance);
        if (!isFirstInstance)
        {
            MessageBox.Show("StudyMute is already running.", "StudyMute", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        // Logging bootstrap (before anything else)
        var uiSink = new UiLogSink(Dispatcher);
        LoggingConfiguration.Initialise(uiSink);
        Log.Information("StudyMute starting up");

        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

        // DI container
        var services = new ServiceCollection();
        services.AddSingleton(uiSink);
        services.AddSingleton<CoreAudioSessionResolver>();
        services.AddSingleton<IAudioSessionMonitor, AudioSessionMonitor>();
        services.AddSingleton<IVolumeControlService, VolumeControlService>();
        services.AddSingleton<IAudioActivityDetector, PeakMeterActivityDetector>();
        services.AddSingleton<IActivityEngine, ActivityEngine>();
        services.AddSingleton<AudioCoordinatorService>();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<MainViewModel>();
        _services = services.BuildServiceProvider();

        // System sleep/resume handling
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;

        // Show main window
        var vm = _services.GetRequiredService<MainViewModel>();
        var win = new MainWindow { DataContext = vm };
        MainWindow = win;
        win.Show();

        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.Information("StudyMute shutting down gracefully via OnExit");
        // Restore volumes on exit
        if (_services != null)
        {
            try
            {
                var vm = _services.GetService<MainViewModel>();
                vm?.Dispose();
            }
            catch (Exception ex) { Log.Warning(ex, "Dispose error on exit"); }
        }
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        Log.CloseAndFlush();
        _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        base.OnExit(e);
    }

    private void OnPowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode == Microsoft.Win32.PowerModes.Resume)
        {
            Log.Information("System resumed from sleep – reinitialising audio monitor");
            // ViewModel will restart if the user clicks Start again.
            // If monitoring was active, coordinator will be stopped here for safety.
            var vm = _services?.GetService<MainViewModel>();
            // stop & leave UI in Idle so user explicitly restarts
            // (avoids stale COM session handles after resume)
            Dispatcher.InvokeAsync(() => vm?.StopMonitoringCommand.Execute(null));
        }
    }

    private void OnProcessExit(object? sender, EventArgs e)
    {
        Log.Information("ProcessExit caught: attempting best-effort volume restore");
        AttemptEmergencyRestore();
    }

    private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        Log.Fatal(e.ExceptionObject as Exception, "UnhandledException caught: attempting best-effort volume restore");
        AttemptEmergencyRestore();
    }

    private void AttemptEmergencyRestore()
    {
        try
        {
            if (_services != null)
            {
                var coordinator = _services.GetService<AudioCoordinatorService>();
                coordinator?.Stop(); // Triggers RestoreAllOriginalVolumes internally
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Emergency restore failed");
        }
    }
}
