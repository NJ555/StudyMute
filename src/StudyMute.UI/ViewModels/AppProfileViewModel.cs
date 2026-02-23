using System.ComponentModel;
using System.Runtime.CompilerServices;
using StudyMute.Core.Models;

namespace StudyMute.UI.ViewModels;

/// <summary>View model wrapping a single AppProfile for display in the app lists.</summary>
public sealed class AppProfileViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private string _friendlyName = string.Empty;
    private string _matchingValue = string.Empty;
    private MatchType _matchType = MatchType.ProcessName;
    private bool _isActive;
    private AppRole _role;

    public bool IsActive
    {
        get => _isActive;
        set { _isActive = value; OnPropertyChanged(); }
    }

    public string FriendlyName
    {
        get => _friendlyName;
        set { _friendlyName = value; OnPropertyChanged(); }
    }

    public string MatchingValue
    {
        get => _matchingValue;
        set { _matchingValue = value; OnPropertyChanged(); }
    }

    public MatchType MatchType
    {
        get => _matchType;
        set { _matchType = value; OnPropertyChanged(); }
    }

    public AppRole Role
    {
        get => _role;
        set { _role = value; OnPropertyChanged(); }
    }

    public AppProfile ToModel() => new()
    {
        FriendlyName       = FriendlyName,
        MatchingValue      = MatchingValue,
        MatchType          = MatchType,
        Role               = Role
    };

    public static AppProfileViewModel FromModel(AppProfile p) => new()
    {
        FriendlyName       = p.FriendlyName,
        MatchingValue      = p.MatchingValue,
        MatchType          = p.MatchType,
        Role               = p.Role
    };

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
