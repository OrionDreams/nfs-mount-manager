using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using NFSMountManager.Domain;

namespace NFSMountManager.App.Converters;

public sealed class MountStatusBrushConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            MountStatus.Enabled or MountStatus.Running => Brushes.LimeGreen,
            MountStatus.Created => Brushes.DarkGoldenrod,
            _ => Brushes.IndianRed
        };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
