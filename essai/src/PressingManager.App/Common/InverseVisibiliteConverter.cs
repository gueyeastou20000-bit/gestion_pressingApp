using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace PressingManager.App.Common;

/// <summary>Vrai → caché, faux → visible (message « rien de sélectionné », etc.).</summary>
public sealed class InverseVisibiliteConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is Visibility v && v != Visibility.Visible;
}
