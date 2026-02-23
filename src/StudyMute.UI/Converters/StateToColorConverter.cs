using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using StudyMute.UI.ViewModels;

namespace StudyMute.UI.Converters;

[ValueConversion(typeof(MonitoringDisplayState), typeof(Brush))]
public sealed class StateToColorConverter : IValueConverter
{
    // Idle = cool grey, Monitoring = accent blue, SpeechDetected = alert red
    private static readonly SolidColorBrush Idle     = new(Color.FromRgb(0x6B, 0x72, 0x80)); // #6B7280
    private static readonly SolidColorBrush Watching = new(Color.FromRgb(0x3B, 0x82, 0xF6)); // #3B82F6
    private static readonly SolidColorBrush Active   = new(Color.FromRgb(0xE9, 0x45, 0x60)); // #E94560

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value switch
        {
            MonitoringDisplayState.Monitoring       => Watching,
            MonitoringDisplayState.StudyAudioActive => Active,
            _                                       => Idle
        };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
