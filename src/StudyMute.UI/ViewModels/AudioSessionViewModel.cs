using CommunityToolkit.Mvvm.ComponentModel;

namespace StudyMute.UI.ViewModels;

public sealed partial class AudioSessionViewModel : ObservableObject
{
    [ObservableProperty] private int _processId;
    [ObservableProperty] private string _sessionId = string.Empty;
    [ObservableProperty] private string _processName = string.Empty;
    [ObservableProperty] private string _displayName = string.Empty;
    [ObservableProperty] private float _volumePercent;
    [ObservableProperty] private bool _isPlaying;
    
    // Command bindings will map to MainViewModel methods
}
