using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace LakerProxy.ProxyPlayground.Converters
{
  /// <summary>
  /// Resolves a resource key (string) from a view model to the application resource,
  /// for example an icon Geometry from Resources/Icons.xaml. Null or unknown keys give null.
  /// </summary>
  public class ResourceKeyConverter : IValueConverter
  {
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
      if (value is not string key || string.IsNullOrWhiteSpace(key))
        return null;
      return Application.Current?.TryFindResource(key);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
      throw new NotImplementedException();
    }
  }
}
