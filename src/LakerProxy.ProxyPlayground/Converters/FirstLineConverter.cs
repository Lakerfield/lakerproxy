using System;
using System.Windows.Data;

namespace LakerProxy.ProxyPlayground.Converters
{
  /// <summary>
  /// Shows only the first non-empty line of a multi line string, with "…" appended when more lines follow
  /// </summary>
  public class FirstLineConverter : IValueConverter
  {
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
    {
      var src = value as string;
      if (string.IsNullOrWhiteSpace(src))
        return string.Empty;

      var lines = src.Split(["\r\n", "\n\r", "\r", "\n"], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
      if (lines.Length == 0)
        return string.Empty;
      return lines.Length == 1 ? lines[0] : lines[0] + " …";
    }

    public object ConvertBack(object value, Type targetTypes, object parameter, System.Globalization.CultureInfo culture)
    {
      throw new NotImplementedException();
    }
  }

}
