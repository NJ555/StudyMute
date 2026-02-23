using System.Globalization;
using System.Windows.Data;
using StudyMute.UI.ViewModels;

namespace StudyMute.UI.Converters;

[ValueConversion(typeof(MonitoringDisplayState), typeof(string))]
public sealed class StateToStringConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value switch
        {
            MonitoringDisplayState.Monitoring       => "● Monitoring",
            MonitoringDisplayState.StudyAudioActive => "🔊 Study Audio",
            _                                       => "○ Idle"
        };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
