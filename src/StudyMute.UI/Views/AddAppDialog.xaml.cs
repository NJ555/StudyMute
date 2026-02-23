using System.Text.RegularExpressions;
using System.Windows;
using StudyMute.Core.Models;
using StudyMute.UI.ViewModels;

namespace StudyMute.UI.Views;

/// <summary>Simple input dialog to add an app profile.</summary>
public partial class AddAppDialog : Window
{
    public AppProfileViewModel? Result { get; private set; }
    private readonly AppRole _role;

    public AddAppDialog(AppRole role)
    {
        _role = role;
        InitializeComponent();
        Title = role == AppRole.Music ? "Add Music App" : "Add Study App";
    }

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        string name    = NameBox.Text.Trim();
        string rawPattern = PatternBox.Text.Trim();

        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(rawPattern))
        {
            MessageBox.Show("Please fill in both fields.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        MatchType matchType = MatchProcessRadio.IsChecked == true 
            ? MatchType.ProcessName 
            : MatchType.DisplayNameKeyword;

        Result = new AppProfileViewModel
        {
            FriendlyName  = name,
            MatchingValue = rawPattern, // Strictly literal now
            MatchType     = matchType,
            Role          = _role
        };
        DialogResult = true;
    }



    private void CancelButton_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
