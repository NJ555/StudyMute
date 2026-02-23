namespace StudyMute.Core.Models;

public enum AppRole { Music, Study }

public enum MatchType { ProcessName, DisplayNameKeyword }

/// <summary>User-defined profile matching an application by exact process name or display title keyword.</summary>
public sealed class AppProfile
{
    public string    FriendlyName   { get; set; } = string.Empty;
    public string    MatchingValue  { get; set; } = string.Empty;
    public MatchType MatchType      { get; set; } = MatchType.ProcessName;
    public AppRole   Role           { get; set; }
}
