using System;
using System.Collections;
using System.Linq;
using System.Windows.Data;

namespace LakerProxy.ProxyPlayground.Converters
{
  /// <summary>
  /// Shows the number of items of a collection, empty when there are none
  /// </summary>
  public class CountConverter : IValueConverter
  {
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
    {
      if (value is not IEnumerable src)
        return string.Empty;
      var count = src.Cast<object>().Count();
      return count == 0 ? string.Empty : count.ToString();
    }

    public object ConvertBack(object value, Type targetTypes, object parameter, System.Globalization.CultureInfo culture)
    {
      throw new NotImplementedException();
    }
  }

}
