using System.Globalization;
using System.Windows.Data;

namespace Latte;

/// <summary>Half of a number: used to size the gloss on buttons to their top half.</summary>
public sealed class HalfConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is double d ? d / 2 : 0.0;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
